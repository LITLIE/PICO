using System;
using System.Diagnostics;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Jiangnan.Domain;
using Jiangnan.Persistence;
using UnityEngine;

namespace Jiangnan.Networking
{
    public sealed class GrayboxRoomAdapter : MonoBehaviour
    {
        public const string CubeAssetId = "builtin.graybox.cube";
        private const string ApplicationVersion = "m6-visit-1";
        private const string CatalogVersion = EditorAssetLibrary.Version;
        private enum SessionMode { Offline, Host, Client, Disconnected }
        private readonly StopwatchClock clock = new StopwatchClock();
        private AssetCatalog catalog;
        private SpaceAuthority authority;
        private RoomProtocolCoordinator coordinator;
        private FramedTcpHost host;
        private FramedTcpPeer peer;
        private Task<FramedTcpPeer> connecting;
        private SpaceDocument snapshot;
        private SessionMode mode;
        private string clientId = "pc";
        private string remoteClientId;
        private string sessionId;
        private string status = "Initializing";
        private int ownerThreadId;
        private bool ready;
        private bool peerWelcomed;
        private bool notifying;
        private bool rejectingPeer;
        private readonly RoomUndoLedger undoLedger = new RoomUndoLedger();
        private double rejectionCloseAt;
        private double peerAcceptedAt;
        private double nextHeartbeat;
        private RoomWireMessage pendingChallengeRequest;
        private RoomWireMessage completedChallengeReply;
        private RoomModelSync modelSync;
        private RoomWireMessage pendingWelcome;
        private double lastModelActivity;
        public int ModelRevision { get; private set; }
        public string ModelStatus { get; private set; }
        public bool CanRefreshModels => CanControlWork && (peer == null || (peerWelcomed && modelSync != null && !modelSync.Busy));

        public bool CanUseAsset(string id)
        {
            if (!StaticModel.ValidId(id)) return true;
            if (mode == SessionMode.Client || (mode == SessionMode.Host && peerWelcomed)) return modelSync != null && modelSync.Shared(id);
            return RuntimeModels.Has(id);
        }

        public void RefreshModels()
        {
            EnsureOperation();
            if (!CanRefreshModels) throw new InvalidOperationException("等待模型同步完成，或用新版客户端重新连接。");
            ModelStatus = RuntimeModels.Refresh() ?? "请先使用 Import-Models.cmd 转换模型";
            ModelRevision++;
            if (peerWelcomed) OfferModels();
        }

        public event Action<SpaceDocument> SnapshotChanged;
        public event Action<RoomWireMessage> MessageReceived;
        public SpaceDocument CurrentSnapshot { get { EnsureMain(); return snapshot == null ? null : snapshot.Clone(); } }
        public bool IsReady { get { EnsureMain(); return ready; } }
        public bool IsHosting { get { EnsureMain(); return mode == SessionMode.Host; } }
        public bool IsJoining { get { EnsureMain(); return mode == SessionMode.Client && !ready && (connecting != null || peer != null); } }
        public bool IsConnected { get { EnsureMain(); return peer != null && !peer.IsClosed && peerWelcomed; } }
        public bool CanControlWork { get { EnsureMain(); return ready && mode != SessionMode.Client && mode != SessionMode.Disconnected; } }
        public string ClientId { get { EnsureMain(); return clientId; } }
        public string Status { get { EnsureMain(); return status; } }
        public bool HasKnownUndoTarget { get { EnsureMain(); return ready && undoLedger.HasKnownTarget; } }
        public RoomWireMessage LastCommandResult { get; private set; }

        private void Awake()
        {
            ownerThreadId = Thread.CurrentThread.ManagedThreadId;
            try { ModelStatus = RuntimeModels.Open(); }
            catch (Exception error) { ModelStatus = "模型库读取失败。" + error.Message; }
            catalog = EditorAssetLibrary.Catalog;
            authority = NewAuthority();
            SpaceDocument initial = authority.Snapshot();
            initial.entities.Add(new SceneEntity { entityId = Guid.NewGuid().ToString("N"), assetId = CubeAssetId, entityVersion = 1 });
            authority.ReplaceDocument(initial);
            snapshot = authority.Snapshot();
            sessionId = authority.SessionId;
            mode = SessionMode.Offline;
            ready = true;
            status = "Offline graybox";
        }

        public void Host(int port = 47777)
        {
            EnsureOperation();
            if (mode == SessionMode.Client || mode == SessionMode.Disconnected)
                throw new InvalidOperationException("Choose UseOfflineCopy before hosting a previously joined work.");
            CloseTransport();
            mode = SessionMode.Offline;
            ready = true;
            if (port < 1 || port > 65535) throw new ArgumentOutOfRangeException(nameof(port));
            try { host = new FramedTcpHost(IPAddress.Any, port); }
            catch (Exception exception) { status = "Could not host: " + exception.Message; throw; }
            coordinator = CreateCoordinator();
            host.RefusalMessage = JsonUtility.ToJson(new RoomWireMessage { kind = RoomMessageKind.Error, reason = "This room already has a VR participant." });
            mode = SessionMode.Host;
            clientId = "pc";
            ready = true;
            status = "Hosting on port " + host.Port;
        }

        public void Join(string ipv4Address, int port = 47777)
        {
            EnsureOperation();
            if (!IPAddress.TryParse(ipv4Address, out IPAddress address) ||
                address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || port < 1 || port > 65535)
                throw new ArgumentException("Enter a numeric IPv4 host address and a port between 1 and 65535.");
            undoLedger.Clear();
            LastCommandResult = null;
            CloseTransport();
            mode = SessionMode.Client;
            clientId = "vr-" + Guid.NewGuid().ToString("N");
            ready = false;
            status = "Connecting";
            connecting = Task.Run(() => FramedTcpPeer.Connect(ipv4Address, port));
        }

        public string AcquireEdit(string entityId) { return Lease(RoomMessageKind.AcquireEdit, entityId); }
        public string RenewEdit(string entityId) { return Lease(RoomMessageKind.RenewEdit, entityId); }
        public string ReleaseEdit(string entityId) { return Lease(RoomMessageKind.ReleaseEdit, entityId); }

        public CommandResult Submit(EditCommandType type, string entityId, EntityTransform transform, string assetId = null)
        {
            EnsureOperation();
            RequireReady();
            if (type == EditCommandType.Create && !CanUseAsset(assetId)) throw new InvalidOperationException("该模型尚未在双方就绪。");
            SceneEntity entity = FindEntity(entityId);
            EditCommand command = new EditCommand
            {
                sessionId = sessionId, documentEpoch = snapshot.documentEpoch, clientId = clientId,
                commandId = Guid.NewGuid().ToString("N"), type = type, entityId = entityId,
                assetId = assetId, expectedEntityVersion = type == EditCommandType.Create ? 0 : entity == null ? -1 : entity.entityVersion,
                transform = transform == null ? null : transform.Clone()
            };
            RoomWireMessage envelope = Envelope(RoomMessageKind.CommitCommand, entityId);
            envelope.commandId = command.commandId;
            envelope.command = command;
            envelope.commandType = type;
            if (mode == SessionMode.Client)
            {
                undoLedger.QueueCommand(command.commandId, entityId, type);
                try { Send(envelope); }
                catch
                {
                    undoLedger.ResolveCommand(command.commandId, false, false, false);
                    throw;
                }
                return null;
            }
            bool ownedLeaseBefore = (type == EditCommandType.SetTransform || type == EditCommandType.Delete) &&
                authority.TryGetLeaseOwner(entityId, out string previousOwner) && previousOwner == clientId;
            CommandResult result = authority.Apply(command);
            envelope.kind = RoomMessageKind.CommandResult;
            envelope.command = null;
            envelope.commandResult = result.Clone();
            envelope.accepted = result.accepted;
            envelope.reason = result.reason;
            envelope.revision = result.revision;
            envelope.authorClientId = clientId;
            envelope.commandType = type;
            if (result.accepted && !result.isReplay)
            {
                undoLedger.TrackCommitted(command.commandId, command.entityId, command.type);
                Publish(authority.Snapshot());
                NotifyMessage(envelope);
                if (mode == SessionMode.Host && (type == EditCommandType.SetTransform || type == EditCommandType.Delete))
                    SendLeaseState(entityId, clientId, RoomMessageKind.ReleaseEdit);
                SendSnapshot(RoomMessageKind.StateChanged);
            }
            else
            {
                NotifyMessage(envelope);
                if (!result.isReplay && ownedLeaseBefore && !authority.TryGetLeaseOwner(entityId, out _))
                    SendLeaseState(entityId, clientId, RoomMessageKind.ReleaseEdit);
            }
            return result;
        }

        public string UndoLatest()
        {
            EnsureOperation();
            RequireReady();
            if (!undoLedger.HasKnownTarget) return "本人操作尚未确认或当前没有可撤销的本人操作。";

            RoomUndoTarget target = undoLedger.LatestTarget;
            if (mode != SessionMode.Client)
            {
                if (!authority.TryGetUndoTarget(clientId, out string currentTop, out string entityId, out int entityVersion, out string reason)) return reason;
                if (currentTop != target.CommandId || entityId != target.EntityId) return "最近一次全局修改不是本人的可撤销操作。";
                EditCommand undo = CreateUndoCommand(entityId, entityVersion, target.CommandId);
                CommandResult result = authority.Apply(undo);
                LastCommandResult = ToCommandMessage(undo, result);
                if (result.accepted && !result.isReplay) undoLedger.PopLatest(target.CommandId);
                if (result.accepted && !result.isReplay)
                {
                    Publish(authority.Snapshot());
                    if (mode == SessionMode.Host) SendSnapshot(RoomMessageKind.StateChanged);
                }
                NotifyMessage(LastCommandResult);
                return result.accepted ? null : result.reason;
            }

            if (mode != SessionMode.Client) return "当前编辑模式不支持撤销。";
            int currentVersion = RoomUndoLedger.CurrentEntityVersion(snapshot, target.EntityId);
            EditCommand clientUndo = CreateUndoCommand(target.EntityId, currentVersion, target.CommandId);
            if (!undoLedger.BeginUndo(clientUndo.commandId, target.CommandId)) return "撤销请求已在等待确认，或最近操作已变化。";
            RoomWireMessage request = Envelope(RoomMessageKind.CommitCommand, clientUndo.entityId);
            request.commandId = clientUndo.commandId;
            request.command = clientUndo;
            request.commandType = EditCommandType.Undo;
            try { Send(request); }
            catch
            {
                undoLedger.ResolveUndo(clientUndo.commandId, false, false);
                throw;
            }
            return null;
        }

        public string Create(string assetId, EntityTransform transform)
        {
            EnsureOperation();
            RequireReady();
            if (!catalog.TryGet(assetId, out AssetDefinition definition)) throw new InvalidOperationException("The asset is not in the shared catalog.");
            string entityId = Guid.NewGuid().ToString("N");
            EntityTransform pose = transform == null ? new EntityTransform() : transform.Clone();
            CommandResult result = Submit(EditCommandType.Create, entityId, pose, definition.AssetId);
            if (result != null && !result.accepted) throw new InvalidOperationException(result.reason ?? "The host rejected the new object.");
            return entityId;
        }

        public CommandResult Delete(string entityId)
        {
            SceneEntity entity = FindEntity(entityId);
            if (entity == null) throw new InvalidOperationException("The object no longer exists.");
            return Submit(EditCommandType.Delete, entityId, null, entity.assetId);
        }

        public void PreviewTransform(string entityId, EntityTransform transform)
        {
            EnsureOperation();
            RequireReady();
            if (FindEntity(entityId) == null || transform == null) throw new ArgumentException("A current object and transform are required.");
            if (mode == SessionMode.Host)
            {
                if (coordinator == null || peer == null || !peerWelcomed) return;
                RoomWireMessage hostPreview = coordinator.CreateHostPreview(entityId, transform);
                hostPreview.applicationVersion = ApplicationVersion;
                hostPreview.catalogVersion = CatalogVersion;
                try { Send(hostPreview); }
                catch (InvalidOperationException exception) { status = "Preview not sent: " + exception.Message; }
                return;
            }

            if (mode != SessionMode.Client) return;
            RoomWireMessage preview = Envelope(RoomMessageKind.PreviewTransform, entityId);
            preview.transform = transform.Clone();
            Send(preview);
        }

        public void UpdateVisitorPose(bool active, PositionMeters floorPosition)
        {
            EnsureOperation();
            if (!ready) return;
            if (mode == SessionMode.Client)
            {
                RoomWireMessage message = Envelope(RoomMessageKind.VisitorPose, null);
                message.visitorActive = active;
                message.positionMeters = floorPosition;
                try { Send(message); }
                catch (InvalidOperationException exception) { status = "Visitor update not sent: " + exception.Message; }
                return;
            }
            string error = authority.UpdateVisitorPose(sessionId, snapshot.documentEpoch, clientId, active, floorPosition);
            if (error != null) status = "Visitor update rejected: " + error;
        }

        public string RequestChallenge(RoomChallengeObservation observation)
        {
            EnsureOperation();
            RequireReady();
            if (observation == null || !observation.IsValid()) throw new ArgumentException("当前观察位姿无效，请重新追踪后再检查。");
            if (mode == SessionMode.Client && !IsConnected) throw new InvalidOperationException("尚未连接 PC 主机。");
            RoomWireMessage request = Envelope(RoomMessageKind.ChallengeRequest, null);
            request.challengeObservation = observation.Clone();
            ClearChallengeRequest();
            pendingChallengeRequest = request;
            try
            {
                if (mode == SessionMode.Client) Send(request);
                else
                {
                    RoomWireMessage reply = (coordinator ?? CreateCoordinator()).HandleLocalChallenge(request);
                    if (!StoreChallengeReply(reply)) throw new InvalidOperationException(reply.reason ?? "本地权威没有返回有效的任务结果。");
                }
                return request.commandId;
            }
            catch
            {
                ClearChallengeRequest();
                throw;
            }
        }

        public RoomWireMessage TakeChallengeReply(string requestId)
        {
            EnsureOperation();
            if (!ready || mode == SessionMode.Client && !IsConnected || completedChallengeReply == null ||
                completedChallengeReply.commandId != requestId) return null;
            RoomWireMessage reply = completedChallengeReply;
            completedChallengeReply = null;
            return reply;
        }

        public void CancelChallengeRequest(string requestId)
        {
            EnsureOperation();
            if (!string.IsNullOrEmpty(requestId) &&
                (pendingChallengeRequest?.commandId == requestId || completedChallengeReply?.commandId == requestId)) ClearChallengeRequest();
        }

        public WorkSaveResult SaveCurrentWork(WorkStore store, string workId)
        {
            EnsureOperation();
            RequireReady();
            if (mode == SessionMode.Client) throw new InvalidOperationException("The PC host owns the networked work save.");
            if (store == null) throw new ArgumentNullException(nameof(store));
            return store.Save(workId, mode == SessionMode.Host ? authority.Snapshot() : snapshot);
        }

        public WorkLoadResult LoadWork(WorkStore store, string workId)
        {
            EnsureOperation();
            RequireReady();
            if (mode == SessionMode.Client) throw new InvalidOperationException("Only the PC room host can load the shared work.");
            if (store == null) throw new ArgumentNullException(nameof(store));
            WorkLoadResult result = store.Load(workId);
            if (!result.Succeeded) return result;
            foreach (SceneEntity entity in result.Document.entities)
                if (!CanUseAsset(entity.assetId)) throw new InvalidOperationException("等待模型传输完成后再载入作品。");

            undoLedger.Clear();

            if (mode == SessionMode.Host && coordinator != null)
            {
                RoomWireMessage replacement = coordinator.ReplaceDocument(result.Document);
                Publish(replacement.snapshot);
                undoLedger.Clear();
                if (peer != null && peerWelcomed) Send(replacement);
            }
            else
            {
                authority.ReplaceDocument(result.Document);
                Publish(authority.Snapshot());
                undoLedger.Clear();
            }

            return result;
        }

        public void ResetWork()
        {
            EnsureOperation();
            RequireReady();
            if (mode == SessionMode.Client) throw new InvalidOperationException("Only the PC room host can reset the shared work.");
            SpaceDocument empty = new SpaceDocument
            {
                schemaVersion = 1,
                documentId = snapshot.documentId,
                documentEpoch = snapshot.documentEpoch,
                revision = snapshot.revision,
                templateId = snapshot.templateId,
                templateVersion = snapshot.templateVersion,
                environmentPreset = snapshot.environmentPreset,
                entities = new System.Collections.Generic.List<SceneEntity>()
            };
            undoLedger.Clear();
            if (mode == SessionMode.Host && coordinator != null)
            {
                RoomWireMessage replacement = coordinator.ReplaceDocument(empty);
                Publish(replacement.snapshot);
                undoLedger.Clear();
                if (peer != null && peerWelcomed) Send(replacement);
            }
            else
            {
                authority.ReplaceDocument(empty);
                Publish(authority.Snapshot());
                undoLedger.Clear();
            }
        }

        public void LoadCourtyardReference(bool includeOccludingRock)
        {
            EnsureOperation();
            RequireReady();
            if (mode == SessionMode.Client) throw new InvalidOperationException("Only the PC host can replace the shared garden template.");
            SpaceDocument replacement = JiangnanCourtyardTemplate.CreateReference(includeOccludingRock);
            undoLedger.Clear();
            if (mode == SessionMode.Host && coordinator != null)
            {
                RoomWireMessage message = coordinator.ReplaceDocument(replacement);
                Publish(message.snapshot);
                if (peer != null && peerWelcomed) Send(message);
            }
            else
            {
                authority.ReplaceDocument(replacement);
                Publish(authority.Snapshot());
            }
        }

        public void StopSession()
        {
            EnsureOperation();
            bool wasClient = mode == SessionMode.Client || mode == SessionMode.Disconnected;
            if (wasClient) undoLedger.Clear();
            CloseTransport();
            mode = wasClient ? SessionMode.Disconnected : SessionMode.Offline;
            ready = !wasClient;
            status = wasClient ? "Disconnected. Rejoin or explicitly use an offline copy." : "Offline graybox";
        }

        public void UseOfflineCopy()
        {
            EnsureOperation();
            if (snapshot == null) throw new InvalidOperationException("There is no confirmed work to copy.");
            SpaceDocument retained = snapshot.Clone();
            CloseTransport();
            authority = NewAuthority();
            authority.ReplaceDocument(retained);
            undoLedger.Clear();
            sessionId = authority.SessionId;
            clientId = "pc";
            mode = SessionMode.Offline;
            ready = true;
            status = "Independent offline copy; not merged into the former room";
            Publish(authority.Snapshot());
        }

        private void Update()
        {
            try
            {
                CompleteConnection();
                if (host != null && host.IsClosed) { string reason = host.LastError ?? "The host listener stopped."; StopSession(); status = reason; return; }
                if (host != null && peer == null && host.TryTakeAcceptedPeer(out FramedTcpPeer accepted))
                { peer = accepted; peerAcceptedAt = clock.Seconds; peerWelcomed = false; }
                int handled = 0;
                while (peer != null && handled++ < 128 && peer.TryReceive(out string json))
                {
                    if (rejectingPeer) break;
                    RoomWireMessage message = JsonUtility.FromJson<RoomWireMessage>(json);
                    if (message == null) throw new InvalidOperationException("The room sent an empty message.");
                    if (RoomModelSync.IsModelMessage(message.kind)) HandleModelMessage(message);
                    else if (mode == SessionMode.Host) HandleHost(message);
                    else HandleClient(message);
                }
                if (peer != null && peer.IsClosed) { HandlePeerClosed(); return; }
                if (rejectingPeer)
                {
                    if (clock.Seconds >= rejectionCloseAt) peer.Close(status);
                    return;
                }
                if (modelSync != null && modelSync.Busy && clock.Seconds - lastModelActivity > 20d)
                { peer.Close("模型传输超时，请重新加入。"); return; }
                if (peer != null && !peerWelcomed && !(modelSync?.Busy ?? false) && clock.Seconds - peerAcceptedAt > 5d)
                { peer.Close("The room handshake timed out."); return; }
                if (peerWelcomed && clock.Seconds >= nextHeartbeat)
                {
                    nextHeartbeat = clock.Seconds + 1d;
                    Send(Envelope(RoomMessageKind.Heartbeat, null));
                }
                if (mode == SessionMode.Host && coordinator != null)
                    foreach (RoomWireMessage preview in coordinator.DrainPreviews())
                    {
                        NotifyMessage(preview);
                        if (peer != null && peerWelcomed)
                        {
                            RoomWireMessage outgoing = preview.Clone();
                            outgoing.sourceClientId = preview.clientId;
                            outgoing.clientId = "pc";
                            outgoing.applicationVersion = ApplicationVersion;
                            outgoing.catalogVersion = CatalogVersion;
                            Send(outgoing);
                        }
                    }
            }
            catch (Exception exception)
            {
                string reason = "Room error: " + exception.Message;
                if (mode == SessionMode.Host) { peer?.Close(reason); HandlePeerClosed(); }
                else { undoLedger.Clear(); LastCommandResult = null; CloseTransport(); mode = SessionMode.Disconnected; ready = false; }
                status = reason;
            }
        }

        private void CompleteConnection()
        {
            if (connecting == null || !connecting.IsCompleted) return;
            Task<FramedTcpPeer> completed = connecting;
            connecting = null;
            peer = completed.GetAwaiter().GetResult();
            peerAcceptedAt = clock.Seconds;
            RoomWireMessage hello = Envelope(RoomMessageKind.Hello, null);
            hello.sessionId = null;
            hello.modelProtocol = RoomModelSync.Protocol;
            hello.documentEpoch = null;
            hello.templateId = snapshot.templateId;
            hello.templateVersion = snapshot.templateVersion;
            Send(hello);
            status = "Checking room and receiving snapshot";
        }

        private void HandleHost(RoomWireMessage message)
        {
            if (!peerWelcomed)
            {
                if (pendingWelcome != null) throw new InvalidOperationException("模型就绪后才能提交编辑。");
                RoomJoinResult joined = coordinator.TryJoin(message);
                if (joined.Accepted) remoteClientId = message.clientId;
                if (!joined.Accepted || (RuntimeModels.Count > 0 && message.modelProtocol != RoomModelSync.Protocol))
                {
                    string rejection = joined.Accepted ? "该房间含自定义模型，请在两端安装支持模型同步的版本。" : joined.Reason;
                    Send(new RoomWireMessage { kind = RoomMessageKind.Error, sessionId = sessionId,
                        documentEpoch = snapshot.documentEpoch, clientId = "pc", sourceClientId = message.clientId,
                        applicationVersion = ApplicationVersion, catalogVersion = CatalogVersion, reason = rejection });
                    rejectingPeer = true;
                    rejectionCloseAt = clock.Seconds + 0.5d;
                    status = rejection;
                    return;
                }
                pendingWelcome = joined.Welcome;
                if (message.modelProtocol == RoomModelSync.Protocol)
                {
                    modelSync = new RoomModelSync(sessionId, "pc", RuntimeModels.GetBytes, null);
                    OfferModels();
                }
                if (modelSync == null || !modelSync.Busy) WelcomePeer();
                return;
            }
            if (message.clientId != remoteClientId) throw new InvalidOperationException("The transport participant identity changed.");
            if (message.command?.type == EditCommandType.Create && !CanUseAsset(message.command.assetId))
                throw new InvalidOperationException("不能创建尚未同步的模型。");
            System.Collections.Generic.IReadOnlyList<RoomWireMessage> responses = coordinator.HandleRemote(message);
            foreach (RoomWireMessage response in responses)
            {
                if (response.kind == RoomMessageKind.StateChanged && response.snapshot != null) Publish(response.snapshot);
                if (message.kind != RoomMessageKind.ChallengeRequest) NotifyMessage(response);
            }
            foreach (RoomWireMessage response in responses)
            {
                RoomWireMessage outgoing = response.Clone();
                outgoing.clientId = "pc";
                outgoing.applicationVersion = ApplicationVersion;
                outgoing.catalogVersion = CatalogVersion;
                Send(outgoing);
            }
        }

        private void OfferModels()
        {
            RoomWireMessage offer = modelSync.Offer(RuntimeModels.Ids);
            if (offer == null) return;
            lastModelActivity = clock.Seconds;
            status = "正在同步自定义模型";
            Send(offer);
        }

        private void HandleModelMessage(RoomWireMessage message)
        {
            bool hostSide = mode == SessionMode.Host;
            if (modelSync == null && !hostSide && !peerWelcomed && message.kind == RoomMessageKind.ModelOffer)
                modelSync = CreateReceiver(message.sessionId);
            if (modelSync == null) throw new InvalidOperationException("当前连接未启用模型同步。");
            int previousCount = modelSync.SharedCount;
            var response = modelSync.Handle(message, hostSide ? remoteClientId : "pc");
            if (response != null) Send(response);
            if (previousCount != modelSync.SharedCount) ModelRevision++;
            lastModelActivity = peerAcceptedAt = clock.Seconds;
            status = modelSync.Busy ? "正在同步自定义模型" : $"已同步 {modelSync.SharedCount} 件模型";
            if (hostSide && pendingWelcome != null && !modelSync.Busy) WelcomePeer();
        }

        private RoomModelSync CreateReceiver(string roomId) => new RoomModelSync(roomId, clientId,
            id => RuntimeModels.Has(id) ? RuntimeModels.GetBytes(id) : null, RuntimeModels.Receive);

        private void WelcomePeer()
        {
            // Local edits may have committed while the client was receiving the model library.
            pendingWelcome.snapshot = snapshot.Clone();
            pendingWelcome.documentEpoch = snapshot.documentEpoch;
            pendingWelcome.revision = snapshot.revision;
            pendingWelcome.templateId = snapshot.templateId;
            pendingWelcome.templateVersion = snapshot.templateVersion;
            pendingWelcome.modelProtocol = modelSync == null ? 0 : RoomModelSync.Protocol;
            Send(pendingWelcome);
            pendingWelcome = null;
            peerWelcomed = true;
            status = "PC host and one remote ready";
        }

        private void HandleClient(RoomWireMessage message)
        {
            if (!peerWelcomed)
            {
                if (message.kind == RoomMessageKind.Error) throw new InvalidOperationException(message.reason);
                if (message.kind != RoomMessageKind.Welcome || message.clientId != "pc")
                    throw new InvalidOperationException("A valid Welcome must precede room changes.");
                if (modelSync != null && (modelSync.Busy || modelSync.Session != message.sessionId || message.modelProtocol != RoomModelSync.Protocol))
                    throw new InvalidOperationException("房间或模型同步状态发生变化，请重新加入。");
                if (modelSync == null && message.modelProtocol == RoomModelSync.Protocol) modelSync = CreateReceiver(message.sessionId);
                ValidateSnapshotMessage(message);
                undoLedger.Clear();
                LastCommandResult = null;
                sessionId = message.sessionId;
                peerWelcomed = true;
                ready = true;
                ModelRevision++;
                Publish(message.snapshot);
                status = "Joined PC authority";
                NotifyMessage(message);
                return;
            }
            if (message.protocolVersion != 1 || message.sessionId != sessionId)
                throw new InvalidOperationException("Room protocol or session mismatch; rejoin required.");
            if (message.clientId != "pc") throw new InvalidOperationException("The received room update did not come from the host.");
            if (message.kind == RoomMessageKind.ChallengeResult)
            {
                StoreChallengeReply(message);
                return;
            }
            if (message.kind == RoomMessageKind.WorkReplaced)
            {
                ValidateSnapshotMessage(message);
                if (message.documentEpoch == snapshot.documentEpoch) throw new InvalidOperationException("Replacement must start a new epoch.");
                undoLedger.Clear();
                LastCommandResult = null;
                Publish(message.snapshot);
            }
            else
            {
                if (message.documentEpoch != snapshot.documentEpoch) return;
                if (message.kind == RoomMessageKind.StateChanged)
                {
                    if (message.revision != snapshot.revision + 1) throw new InvalidOperationException("Snapshot revision gap; rejoin for a full snapshot.");
                    ValidateSnapshotMessage(message);
                    Publish(message.snapshot);
                }
                else if (message.kind == RoomMessageKind.CommandResult)
                {
                    CommandResult result = message.commandResult;
                    if (result == null || result.commandId != message.commandId ||
                        result.documentEpoch != snapshot.documentEpoch || result.revision != message.revision ||
                        result.accepted != message.accepted)
                        throw new InvalidOperationException("The host command acknowledgement is malformed.");
                    LastCommandResult = message.Clone();
                    if (!undoLedger.ResolveUndo(message.commandId, message.accepted, result.isReplay))
                        undoLedger.ResolveCommand(message.commandId, message.accepted, result.isReplay,
                            message.authorClientId == clientId);
                }
                else if (message.kind == RoomMessageKind.PreviewTransform)
                {
                    NotifyMessage(message);
                }
                else if (message.kind == RoomMessageKind.RoomClosed) throw new InvalidOperationException(message.reason ?? "The host closed the room.");
                else if (message.kind == RoomMessageKind.Error) status = message.reason;
            }
            NotifyMessage(message);
        }

        private string Lease(RoomMessageKind kind, string entityId)
        {
            EnsureOperation();
            RequireReady();
            RoomWireMessage message = Envelope(kind, entityId);
            message.leaseAction = kind;
            message.sourceClientId = clientId;
            if (mode == SessionMode.Client)
            {
                Send(message);
                return message.commandId;
            }
            LeaseResult result = kind == RoomMessageKind.AcquireEdit
                ? authority.AcquireEdit(sessionId, snapshot.documentEpoch, clientId, entityId)
                : kind == RoomMessageKind.RenewEdit
                    ? authority.RenewEdit(sessionId, snapshot.documentEpoch, clientId, entityId)
                    : authority.ReleaseEdit(sessionId, snapshot.documentEpoch, clientId, entityId);
            message.kind = RoomMessageKind.LeaseResult;
            message.sourceClientId = clientId;
            message.leaseAction = kind;
            message.accepted = result.Granted;
            message.reason = result.Reason;
            if (!result.Granted && kind == RoomMessageKind.AcquireEdit)
                authority.TryGetLeaseOwner(entityId, out message.leaseOwnerClientId);
            NotifyMessage(message);
            if (mode == SessionMode.Host && peer != null && peerWelcomed)
            {
                RoomWireMessage outgoing = message.Clone();
                outgoing.clientId = "pc";
                outgoing.applicationVersion = ApplicationVersion;
                outgoing.catalogVersion = CatalogVersion;
                try { Send(outgoing); }
                catch (InvalidOperationException exception) { status = "Lease state was applied locally; remote occupancy display needs reconnect: " + exception.Message; }
            }
            return message.commandId;
        }

        private void SendSnapshot(RoomMessageKind kind)
        {
            if (peer == null || !peerWelcomed) return;
            RoomWireMessage message = Envelope(kind, null);
            message.snapshot = snapshot.Clone();
            message.revision = snapshot.revision;
            try { Send(message); }
            catch (InvalidOperationException exception) { status = "The edit committed locally; remote resynchronization is required: " + exception.Message; }
        }

        private void SendLeaseState(string entityId, string ownerClientId, RoomMessageKind action)
        {
            RoomWireMessage message = Envelope(RoomMessageKind.LeaseResult, entityId);
            message.sourceClientId = ownerClientId;
            message.leaseAction = action;
            message.accepted = true;
            NotifyMessage(message);
            if (peer == null || !peerWelcomed) return;
            message.clientId = "pc";
            message.applicationVersion = ApplicationVersion;
            message.catalogVersion = CatalogVersion;
            try { Send(message); }
            catch (InvalidOperationException exception) { status = "Edit committed, but remote occupancy state needs reconnect: " + exception.Message; }
        }

        private void Send(RoomWireMessage message)
        {
            if (peer == null) throw new InvalidOperationException("There is no connected peer.");
            if (!peer.TrySend(JsonUtility.ToJson(message), out string reason))
            {
                peer.Close(reason);
                throw new InvalidOperationException(reason);
            }
        }

        private RoomWireMessage Envelope(RoomMessageKind kind, string entityId)
        {
            return new RoomWireMessage
            {
                kind = kind, applicationVersion = ApplicationVersion, catalogVersion = CatalogVersion,
                sessionId = sessionId, documentEpoch = snapshot.documentEpoch, clientId = clientId,
                commandId = Guid.NewGuid().ToString("N"), entityId = entityId,
                templateId = snapshot.templateId, templateVersion = snapshot.templateVersion, revision = snapshot.revision
            };
        }

        private EditCommand CreateUndoCommand(string entityId, int expectedVersion, string targetCommandId)
        {
            return new EditCommand
            {
                protocolVersion = 1,
                sessionId = sessionId,
                documentEpoch = snapshot.documentEpoch,
                clientId = clientId,
                commandId = Guid.NewGuid().ToString("N"),
                type = EditCommandType.Undo,
                entityId = entityId,
                expectedEntityVersion = expectedVersion,
                undoTargetCommandId = targetCommandId
            };
        }

        private RoomWireMessage ToCommandMessage(EditCommand command, CommandResult result)
        {
            return new RoomWireMessage
            {
                kind = RoomMessageKind.CommandResult,
                sessionId = sessionId,
                documentEpoch = result.documentEpoch,
                clientId = clientId,
                authorClientId = clientId,
                commandType = EditCommandType.Undo,
                commandId = result.commandId,
                entityId = command.entityId,
                revision = result.revision,
                accepted = result.accepted,
                reason = result.reason,
                commandResult = result.Clone()
            };
        }

        private void ValidateSnapshotMessage(RoomWireMessage message)
        {
            SpaceDocument incoming = message.snapshot;
            if (message.protocolVersion != 1 || message.applicationVersion != ApplicationVersion || message.catalogVersion != CatalogVersion ||
                !ValidId(message.sessionId) || !ValidId(message.documentEpoch) || incoming == null || incoming.documentEpoch != message.documentEpoch ||
                incoming.revision != message.revision || incoming.revision < 0 || !IsKnownTemplate(incoming.templateId, incoming.templateVersion) ||
                ((message.kind == RoomMessageKind.Welcome || message.kind == RoomMessageKind.WorkReplaced) &&
                    (message.templateId != incoming.templateId || message.templateVersion != incoming.templateVersion)) || incoming.entities == null)
                throw new InvalidOperationException("The received snapshot metadata is invalid or incompatible.");
            foreach (SceneEntity entity in incoming.entities)
                if (entity == null || !CanUseAsset(entity.assetId) || entity.entityVersion < 1 || entity.transform == null ||
                    entity.transform.yawDegrees < 0f || entity.transform.yawDegrees >= 360f)
                    throw new InvalidOperationException("The snapshot contains an invalid version or noncanonical transform.");
            NewAuthority().ReplaceDocument(incoming);
        }

        private void HandlePeerClosed()
        {
            if (peer == null) return;
            ResetModelSync();
            string reason = peer.CloseReason ?? "The peer disconnected.";
            if (mode == SessionMode.Host)
            {
                if (remoteClientId != null) coordinator.Disconnect(remoteClientId);
                peer.Dispose(); peer = null; peerWelcomed = false; remoteClientId = null; rejectingPeer = false;
                host.ReleaseClosedPeer();
                Publish(authority.Snapshot());
                status = "Host active; " + reason;
            }
            else { undoLedger.Clear(); LastCommandResult = null; CloseTransport(); mode = SessionMode.Disconnected; ready = false; status = reason + " Rejoin or use an offline copy."; }
        }

        private void CloseTransport()
        {
            ResetModelSync();
            ClearChallengeRequest();
            if (connecting != null)
            {
                connecting.ContinueWith(task => { if (task.Status == TaskStatus.RanToCompletion) task.Result.Dispose(); else GC.KeepAlive(task.Exception); }, TaskScheduler.Default);
                connecting = null;
            }
            if (coordinator != null && remoteClientId != null) coordinator.Disconnect(remoteClientId);
            authority?.Disconnect("pc");
            peer?.Dispose(); host?.Dispose();
            peer = null; host = null; coordinator = null; remoteClientId = null; peerWelcomed = false; rejectingPeer = false;
        }

        private SpaceAuthority NewAuthority()
        {
            return new SpaceAuthority(catalog, new SpaceRules(-6f, 6f, -6f, 6f, 60, catalog), clock, Guid.NewGuid().ToString("N"));
        }

        private RoomProtocolCoordinator CreateCoordinator()
        {
            return new RoomProtocolCoordinator(authority, catalog, clock, ApplicationVersion, EvaluateCourtyardChallenge, IsKnownTemplate);
        }

        private static ThroughWindowEvaluation EvaluateCourtyardChallenge(SpaceDocument committed, RoomChallengeObservation observation)
        {
            return ThroughWindowChallengeEvaluator.Evaluate(JiangnanCourtyardTemplate.CreateChallengeConfig(committed),
                observation.positionMeters, observation.yawDegrees, observation.pitchUpDegrees,
                JiangnanCourtyardTemplate.CreateOcclusionProxies(committed));
        }

        private bool StoreChallengeReply(RoomWireMessage reply)
        {
            if (reply == null || reply.documentEpoch != snapshot.documentEpoch || !reply.IsChallengeReplyTo(pendingChallengeRequest)) return false;
            pendingChallengeRequest = null;
            completedChallengeReply = reply.Clone();
            return true;
        }

        private void ClearChallengeRequest()
        {
            pendingChallengeRequest = null;
            completedChallengeReply = null;
        }

        private SceneEntity FindEntity(string entityId)
        {
            foreach (SceneEntity entity in snapshot.entities) if (entity.entityId == entityId) return entity;
            return null;
        }

        private void Publish(SpaceDocument value)
        {
            if (snapshot != null && snapshot.documentEpoch != value.documentEpoch) ClearChallengeRequest();
            snapshot = value.Clone();
            if (SnapshotChanged == null) return;
            notifying = true;
            try { foreach (Action<SpaceDocument> subscriber in SnapshotChanged.GetInvocationList())
                try { subscriber(snapshot.Clone()); } catch (Exception exception) { status = "View notification failed: " + exception.Message; } }
            finally { notifying = false; }
        }

        private void NotifyMessage(RoomWireMessage message)
        {
            if (MessageReceived == null) return;
            notifying = true;
            try { foreach (Action<RoomWireMessage> subscriber in MessageReceived.GetInvocationList())
                try { subscriber(message.Clone()); } catch (Exception exception) { status = "Message notification failed: " + exception.Message; } }
            finally { notifying = false; }
        }

        private void RequireReady() { if (!ready) throw new InvalidOperationException("Wait for the authoritative snapshot or choose an offline copy."); }
        private void EnsureMain() { if (Thread.CurrentThread.ManagedThreadId != ownerThreadId) throw new InvalidOperationException("Use this adapter on Unity's main thread."); }
        private void EnsureOperation() { EnsureMain(); if (notifying) throw new InvalidOperationException("Defer edits until the next Unity frame rather than reentering a notification."); }
        private static bool ValidId(string value) { if (string.IsNullOrWhiteSpace(value) || value.Length > 128) return false; foreach (char character in value) if (char.IsControl(character)) return false; return true; }

        private static bool IsKnownTemplate(string templateId, int templateVersion)
        {
            return templateId == "graybox" && templateVersion == 1 ||
                templateId == JiangnanCourtyardTemplate.TemplateId && templateVersion == JiangnanCourtyardTemplate.TemplateVersion;
        }
        private void OnApplicationQuit() { CloseTransport(); }
        private void ResetModelSync()
        {
            pendingWelcome = null;
            modelSync = null;
            ModelRevision++;
        }

        private void OnDestroy() { CloseTransport(); RuntimeModels.Close(); }

        private sealed class StopwatchClock : IMonotonicClock
        {
            private readonly Stopwatch stopwatch = Stopwatch.StartNew();
            public double Seconds => stopwatch.Elapsed.TotalSeconds;
        }
    }
}
