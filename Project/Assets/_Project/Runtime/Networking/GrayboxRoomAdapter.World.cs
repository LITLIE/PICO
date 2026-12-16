using System;
using System.Collections.Generic;
using Jiangnan.Domain;

namespace Jiangnan.Networking
{
    public sealed partial class GrayboxRoomAdapter
    {
        private RoomWorldSync.Sender worldSender;
        private RoomWorldSync.Receiver worldReceiver;
        private RoomWireMessage deferredBlock;
        private bool awaitingRepair;
        private bool libraryRequested;
        private PositionMeters lastFocus;
        private SpaceDocument streamingPreview;
        public int ReceivedWorldObjects { get; private set; }
        public int ReceivedWorldDeltas { get; private set; }
        internal bool ShowingWorldPreview => streamingPreview != null;
        internal event Action<SpaceDocument> WorldPreviewChanged;

        private void PublishWorldPreview(SpaceDocument preview)
        {
            streamingPreview = preview;
            NotifyViews(WorldPreviewChanged, preview ?? snapshot);
        }

        private void ClearWorldTransfer()
        {
            worldSender = null;
            worldReceiver = null;
            deferredBlock = null;
            awaitingRepair = false;
            libraryRequested = false;
            if (streamingPreview != null) PublishWorldPreview(null);
        }

        public void RequestModelLibrary()
        {
            EnsureOperation();
            if (!IsConnected || !WorldMap.IsOpen(snapshot) || modelSync == null) return;
            if (mode == SessionMode.Host)
            {
                libraryRequested = true;
                ResumeWorldTransfer();
            }
            else Send(Envelope(RoomMessageKind.ModelLibraryRequest, null));
        }

        private void SendState(RoomWireMessage state, SpaceDocument before)
        {
            if (!WorldMap.IsOpen(state.snapshot))
            {
                worldSender = null;
                deferredBlock = null;
                Send(state);
                return;
            }
            if (state.kind == RoomMessageKind.StateChanged)
            {
                // A snapshot in flight is immutable. Catch up from its acknowledged revision.
                if (worldSender != null) return;
                SpaceDocument delta = RoomWorldSync.Delta(before, state.snapshot);
                if (delta != null)
                {
                    state.kind = RoomMessageKind.WorldDelta;
                    state.worldProtocol = RoomWorldSync.Protocol;
                    state.snapshot = delta;
                    Send(state);
                    return;
                }
                state.kind = RoomMessageKind.WorldRepair;
            }
            state.modelProtocol = RoomModelSync.Protocol;
            worldSender = new RoomWorldSync.Sender(state.snapshot, state);
            deferredBlock = null;
            peerAcceptedAt = clock.Seconds;
            Send(worldSender.Index(0));
        }

        private void SendRepair()
        {
            RoomWireMessage repair = Envelope(RoomMessageKind.WorldRepair, null);
            repair.snapshot = snapshot;
            SendState(repair, null);
        }

        private void ResumeWorldTransfer()
        {
            if (modelSync == null || modelSync.Busy) return;
            if (deferredBlock != null)
            {
                var required = new HashSet<string>(StringComparer.Ordinal);
                foreach (SceneEntity entity in deferredBlock.snapshot.entities)
                {
                    if (StaticModel.ValidId(entity.assetId) && !modelSync.Shared(entity.assetId)) required.Add(entity.assetId);
                    if (!string.IsNullOrEmpty(entity.craft?.skin) && !modelSync.Shared(entity.craft.skin)) required.Add(entity.craft.skin);
                }
                if (required.Count > 0) { OfferModels(required); return; }
                Send(deferredBlock);
                deferredBlock = null;
                peerAcceptedAt = clock.Seconds;
            }
            if (libraryRequested && worldSender == null)
            {
                libraryRequested = false;
                OfferModels();
            }
        }

        private void HandleWorldMessage(RoomWireMessage message)
        {
            if (message.protocolVersion != 1 || message.worldProtocol != RoomWorldSync.Protocol ||
                message.applicationVersion != ApplicationVersion || message.catalogVersion != CatalogVersion || !ValidId(message.sessionId))
                throw new InvalidOperationException("分区同步版本不兼容。");
            peerAcceptedAt = clock.Seconds;
            if (mode == SessionMode.Host)
            {
                if (!peerWelcomed || message.clientId != remoteClientId || message.sessionId != sessionId)
                    throw new InvalidOperationException("分区请求与已连接的参与者不符。");
                if (message.documentEpoch != snapshot.documentEpoch) return;
                if (message.kind == RoomMessageKind.ModelLibraryRequest) { RequestModelLibrary(); return; }
                if (message.kind == RoomMessageKind.WorldRepair)
                {
                    if (worldSender == null && WorldMap.IsOpen(snapshot)) SendRepair();
                    return;
                }
                if (worldSender == null || message.commandId != worldSender.Context.commandId) return;
                if (message.kind == RoomMessageKind.WorldReady)
                {
                    if (message.revision != worldSender.Source.revision) throw new InvalidOperationException("分区确认版本有误。");
                    SpaceDocument acknowledged = worldSender.Source;
                    worldSender = null;
                    if (snapshot.revision != message.revision) SendSnapshot(RoomMessageKind.StateChanged, acknowledged);
                    ResumeWorldTransfer();
                    return;
                }
                if (message.kind != RoomMessageKind.WorldRequest || deferredBlock != null)
                    throw new InvalidOperationException("分区请求顺序有误。");
                deferredBlock = worldSender.Respond(message);
                ResumeWorldTransfer();
                return;
            }

            if (message.clientId != "pc" || peerWelcomed && message.sessionId != sessionId)
                throw new InvalidOperationException("开放世界更新来源与当前房间不符。");
            if (message.kind == RoomMessageKind.WorldDelta)
            {
                if (!peerWelcomed || awaitingRepair || worldReceiver != null || message.documentEpoch != snapshot.documentEpoch ||
                    message.revision <= snapshot.revision) return;
                SpaceDocument applied = RoomWorldSync.ApplyDelta(snapshot, message.snapshot);
                if (applied == null)
                {
                    awaitingRepair = true;
                    ready = false;
                    Send(Envelope(RoomMessageKind.WorldRepair, null));
                    status = "正在补齐有变动的地块";
                    return;
                }
                message.kind = RoomMessageKind.StateChanged;
                message.snapshot = applied;
                ReceivedWorldDeltas++;
                HandleClient(message);
                return;
            }
            if (message.kind == RoomMessageKind.WorldIndex && message.worldOffset == 0)
            {
                if (message.worldPurpose != RoomMessageKind.Welcome && message.worldPurpose != RoomMessageKind.WorkReplaced &&
                    message.worldPurpose != RoomMessageKind.WorldRepair || (!peerWelcomed) != (message.worldPurpose == RoomMessageKind.Welcome) ||
                    message.worldPurpose == RoomMessageKind.WorldRepair && (message.documentEpoch != snapshot.documentEpoch || message.revision < snapshot.revision))
                    throw new InvalidOperationException("分区清单与当前作品不匹配。");
                if (modelSync == null) modelSync = CreateReceiver(message.sessionId);
                // A new room session must negotiate every referenced package again. The model
                // exchange verifies local SHA-256 copies without retransmitting their contents.
                worldReceiver = new RoomWorldSync.Receiver(message, peerWelcomed ? snapshot : null, lastFocus);
                ready = false;
                status = "正在加载地块与相关模型";
            }
            if (worldReceiver == null) throw new InvalidOperationException("接收物件前需要地块清单。");
            RoomWireMessage request = worldReceiver.Receive(message, clientId);
            if (request.kind == RoomMessageKind.WorldReady)
            {
                RoomWireMessage complete = worldReceiver.Context;
                ReceivedWorldObjects += worldReceiver.Downloaded;
                worldReceiver = null;
                awaitingRepair = false;
                if (complete.kind == RoomMessageKind.WorldRepair)
                {
                    ValidateSnapshotMessage(complete);
                    ready = true;
                    Publish(complete.snapshot);
                    complete.kind = RoomMessageKind.StateChanged;
                    NotifyMessage(complete);
                }
                else HandleClient(complete);
                status = "开放世界已同步 · r" + snapshot.revision;
            }
            else if (worldReceiver.Context.kind != RoomMessageKind.WorldRepair)
            {
                SpaceDocument near = worldReceiver.NearPreview();
                if (near != null && CanDisplayPreview(near)) PublishWorldPreview(near);
                if (streamingPreview != null)
                    status = $"沙盘预览 · 已就绪 {worldReceiver.ResidentTileCount}/{worldReceiver.TotalTileCount} 块";
            }
            Send(request);
        }

        private bool CanDisplayPreview(SpaceDocument near)
        {
            var rules = new SpaceRules(-6, 6, -6, 6, 60, catalog).ForDocument(near);
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (SceneEntity item in near.entities)
            {
                if (!ValidId(item.entityId) || !ids.Add(item.entityId) || item.entityVersion < 1 ||
                    !CanUseAsset(item.assetId) || !catalog.TryGet(item.assetId, out AssetDefinition asset) ||
                    !string.IsNullOrEmpty(item.craft?.skin) && !CanUseAsset(item.craft.skin) ||
                    Workshop.Validate(item, catalog.TryGet) != null) return false;
                // A dependent object may need a support in another batch. Wait for that batch.
                if (rules.ValidateTransform(asset, item.transform, near.entities, item.entityId) != null) return false;
            }
            return true;
        }
    }
}
