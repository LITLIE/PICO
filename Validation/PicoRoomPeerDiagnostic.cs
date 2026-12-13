using System;
using System.Collections;
using System.Collections.Generic;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Jiangnan.Domain;
using Jiangnan.Networking;
using UnityEngine;
using Stopwatch = System.Diagnostics.Stopwatch;

namespace Jiangnan.Validation
{
    [DisallowMultipleComponent, RequireComponent(typeof(GrayboxRoomAdapter))]
    public sealed class PicoRoomPeerDiagnostic : MonoBehaviour
    {
        private const string Marker = "JIANGNAN_PEER_DIAG";
        private const int CommitsPerPeer = 20;
        private const int LastRevision = CommitsPerPeer * 2;
        private const double RunBudgetSeconds = 34d;
        private const int MaximumPayloadBytes = 16384;
        private const int ResultChunkCharacters = 480;

        [SerializeField] private string hostAddress = "127.0.0.1";
        [SerializeField] private int roomPort = 47886;

        private readonly Queue<SpaceDocument> snapshots = new Queue<SpaceDocument>();
        private readonly HashSet<string> acknowledgedCommands = new HashSet<string>(StringComparer.Ordinal);
        private readonly Result report = new Result();
        private GrayboxRoomAdapter adapter;
        private RoomWireMessage welcome;
        private RoomWireMessage leaseReply;
        private RoomWireMessage commandReply;
        private string participantId;
        private string leaseRequestId;
        private string callbackFailure;
        private long commandIssuedAt;
        private long commandAcknowledgedAt;
        private bool waitingForWelcome;
        private bool waitingForCommand;
        private double startedAt;

        public void Configure(string ipv4Address, int port)
        {
            if (!IPAddress.TryParse(ipv4Address, out IPAddress address) || address.AddressFamily != AddressFamily.InterNetwork ||
                port < 1 || port > ushort.MaxValue)
                throw new ArgumentException("The diagnostic requires a numeric IPv4 address and a valid TCP port.");
            hostAddress = address.ToString();
            roomPort = port;
        }

        private IEnumerator Start()
        {
            startedAt = Time.realtimeSinceStartupAsDouble;
            report.buildGuid = Application.buildGUID;
            report.applicationIdentifier = Application.identifier;
            report.unity = Application.unityVersion;
            report.startedUtc = DateTime.UtcNow.ToString("o");
            report.hostAddress = hostAddress;
            report.hostPort = roomPort;
            Debug.Log(Marker + " BEGIN " + report.buildGuid);

            Exception failure = null;
            IEnumerator exercise = Exercise();
            try
            {
                while (true)
                {
                    object yielded = null;
                    bool advance;
                    try
                    {
                        advance = exercise.MoveNext();
                        if (advance) yielded = exercise.Current;
                    }
                    catch (Exception exception)
                    {
                        failure = exception;
                        break;
                    }
                    if (!advance) break;
                    yield return yielded;
                }
            }
            finally
            {
                (exercise as IDisposable)?.Dispose();
                if (adapter != null)
                {
                    adapter.SnapshotChanged -= OnSnapshotChanged;
                    adapter.MessageReceived -= OnRoomMessage;
                    try { adapter.StopSession(); }
                    catch (Exception exception)
                    {
                        report.cleanupError = BoundedError(exception);
                        failure = failure ?? exception;
                    }
                }
            }

            report.status = failure == null ? "PASSED" : "FAILED";
            report.error = failure == null ? null : BoundedError(failure);
            report.finishedUtc = DateTime.UtcNow.ToString("o");
            report.elapsedSeconds = Time.realtimeSinceStartupAsDouble - startedAt;
            string payload = JsonUtility.ToJson(report);
            byte[] payloadBytes = Encoding.UTF8.GetBytes(payload);
            if (payloadBytes.Length > MaximumPayloadBytes)
            {
                report.status = "FAILED";
                report.error = "The diagnostic result exceeded its bounded payload budget.";
                payload = JsonUtility.ToJson(report);
                payloadBytes = Encoding.UTF8.GetBytes(payload);
            }
            EmitChunkedResult(payload, payloadBytes);
            if (failure != null) Debug.LogException(failure);
        }

        private void EmitChunkedResult(string payload, byte[] payloadBytes)
        {
            string encoded = Convert.ToBase64String(payloadBytes);
            string hash = ComputeSha256Lower(payloadBytes);
            int chunkCount = (encoded.Length + ResultChunkCharacters - 1) / ResultChunkCharacters;
            Debug.Log(Marker + " RESULT_BEGIN " + report.buildGuid + " " + chunkCount + " " + payloadBytes.Length + " " + hash);
            for (int index = 0; index < chunkCount; index++)
            {
                int start = index * ResultChunkCharacters;
                int length = Math.Min(ResultChunkCharacters, encoded.Length - start);
                Debug.Log(Marker + " RESULT_CHUNK " + index + " " + encoded.Substring(start, length));
            }
            Debug.Log(Marker + " RESULT_END " + hash);
        }

        private static string ComputeSha256Lower(byte[] bytes)
        {
            using (SHA256 sha256 = SHA256.Create())
            {
                byte[] hash = sha256.ComputeHash(bytes);
                StringBuilder text = new StringBuilder(hash.Length * 2);
                foreach (byte value in hash) text.Append(value.ToString("x2"));
                return text.ToString();
            }
        }

        private IEnumerator Exercise()
        {
            Require(Application.platform == RuntimePlatform.Android, "The diagnostic scene must run as an Android Player.");
            Configure(hostAddress, roomPort);
            adapter = GetComponent<GrayboxRoomAdapter>();
            Require(adapter != null, "The diagnostic scene is missing its production room adapter.");
            adapter.SnapshotChanged += OnSnapshotChanged;
            adapter.MessageReceived += OnRoomMessage;

            Progress("INITIAL_JOIN");
            BeginJoin();
            double deadline = Deadline(8d);
            while (welcome == null || snapshots.Count == 0)
            {
                CheckWaiting(deadline, false);
                yield return null;
            }
            RoomWireMessage firstWelcome = TakeWelcome();
            SpaceDocument initial = snapshots.Dequeue();
            Require(firstWelcome.revision == 0 && initial.revision == 0 && initial.entities != null && initial.entities.Count == 1 &&
                initial.entities[0] != null && IsGuid(initial.entities[0].entityId) && IsGuid(initial.documentId) && IsGuid(initial.documentEpoch),
                "The first full PC snapshot must hold one known cube at revision zero.");
            Require(firstWelcome.documentEpoch == initial.documentEpoch &&
                JsonUtility.ToJson(firstWelcome.snapshot) == JsonUtility.ToJson(initial), "The Welcome and published initial snapshot differ.");
            report.sessionId = firstWelcome.sessionId;
            report.documentId = initial.documentId;
            report.epoch = initial.documentEpoch;
            report.entityId = initial.entities[0].entityId;
            report.protocolVersion = firstWelcome.protocolVersion;
            report.applicationVersion = firstWelcome.applicationVersion;
            report.catalogVersion = firstWelcome.catalogVersion;
            report.firstParticipantId = participantId;
            ValidateSnapshot(initial, initial, 0, new EntityTransform());

            Progress("PC_COMMITS");
            deadline = Deadline(9d);
            for (int revision = 1; revision <= CommitsPerPeer; revision++)
            {
                while (snapshots.Count == 0)
                {
                    CheckWaiting(deadline, true);
                    yield return null;
                }
                CheckWaiting(deadline, true);
                ValidateSnapshot(snapshots.Dequeue(), initial, revision, CommitPose(false, revision - 1));
                report.pcRevisions.Add(revision);
                report.pcCommitCount++;
            }

            Progress("ANDROID_COMMITS");
            for (int index = 0; index < CommitsPerPeer; index++)
            {
                int nextRevision = CommitsPerPeer + index + 1;
                CheckWaiting(Deadline(3d), true);
                Require(snapshots.Count == 0 && adapter.CurrentSnapshot.revision == nextRevision - 1,
                    "Unexpected snapshot before Android revision " + nextRevision + ".");
                leaseReply = null;
                leaseRequestId = adapter.AcquireEdit(report.entityId);
                deadline = Deadline(3d);
                while (leaseReply == null)
                {
                    CheckWaiting(deadline, true);
                    yield return null;
                }
                CheckWaiting(deadline, true);
                ValidateLease(leaseReply, nextRevision - 1);
                leaseRequestId = null;
                report.leaseAcceptedCount++;

                EntityTransform pose = CommitPose(true, index);
                commandReply = null;
                commandAcknowledgedAt = 0;
                waitingForCommand = true;
                commandIssuedAt = Stopwatch.GetTimestamp();
                CommandResult immediate = adapter.Submit(EditCommandType.SetTransform, report.entityId, pose);
                Require(immediate == null, "The client committed locally instead of waiting for the PC authority.");
                deadline = Deadline(3d);
                while (commandReply == null || snapshots.Count == 0)
                {
                    if (commandReply != null && !commandReply.accepted) ValidateCommand(commandReply, nextRevision, pose);
                    CheckWaiting(deadline, true);
                    yield return null;
                }
                CheckWaiting(deadline, true);
                ValidateCommand(commandReply, nextRevision, pose);
                ValidateSnapshot(snapshots.Dequeue(), initial, nextRevision, pose);
                waitingForCommand = false;
                double milliseconds = (commandAcknowledgedAt - commandIssuedAt) * 1000d / Stopwatch.Frequency;
                Require(milliseconds >= 0d && milliseconds <= RunBudgetSeconds * 1000d, "The monotonic ACK measurement is invalid.");
                report.ackMilliseconds.Add(Math.Round(milliseconds, 3));
                report.clientRevisions.Add(nextRevision);
                report.clientCommitCount++;
            }

            Require(snapshots.Count == 0, "Unexpected additional edit snapshots at the end of 20+20 commits.");
            EntityTransform finalPose = CommitPose(true, CommitsPerPeer - 1);
            SpaceDocument confirmed = adapter.CurrentSnapshot;
            ValidateSnapshot(confirmed, initial, LastRevision, finalPose);
            report.finalState = confirmed;
            string confirmedJson = JsonUtility.ToJson(confirmed);

            Progress("DISCONNECT");
            adapter.StopSession();
            ValidateDisconnectedSnapshot(confirmedJson);
            yield return new WaitForSecondsRealtime(1.5f);
            ValidateDisconnectedSnapshot(confirmedJson);
            report.frozenWhileDisconnected = true;

            Progress("RECONNECT");
            BeginJoin();
            deadline = Deadline(6d);
            while (welcome == null || snapshots.Count == 0)
            {
                CheckWaiting(deadline, false);
                yield return null;
            }
            RoomWireMessage rejoined = TakeWelcome();
            SpaceDocument restored = snapshots.Dequeue();
            ValidateSnapshot(restored, initial, LastRevision, finalPose);
            Require(rejoined.sessionId == report.sessionId && rejoined.documentEpoch == report.epoch && rejoined.revision == LastRevision &&
                participantId != report.firstParticipantId && JsonUtility.ToJson(rejoined.snapshot) == confirmedJson &&
                JsonUtility.ToJson(restored) == confirmedJson && JsonUtility.ToJson(adapter.CurrentSnapshot) == confirmedJson,
                "The new client did not receive the same PC session, epoch, and complete revision-40 snapshot.");
            report.rejoinedParticipantId = participantId;
            report.reconnectMatched = true;

            Progress("HOST_RECORD_WAIT");
            double observedFrom = Time.realtimeSinceStartupAsDouble;
            yield return new WaitForSecondsRealtime(2f);
            report.rejoinObservationSeconds = Time.realtimeSinceStartupAsDouble - observedFrom;
            Require(report.rejoinObservationSeconds >= 2d && snapshots.Count == 0 && callbackFailure == null &&
                Time.realtimeSinceStartupAsDouble <= startedAt + RunBudgetSeconds && JsonUtility.ToJson(adapter.CurrentSnapshot) == confirmedJson,
                "The final snapshot changed or the rejoined observation could not complete within budget.");
            Progress("COMPLETE");
        }

        private void OnSnapshotChanged(SpaceDocument snapshot)
        {
            if (snapshots.Count < LastRevision + 2) snapshots.Enqueue(snapshot);
            else callbackFailure = "Snapshot observation exceeded the diagnostic's bounded queue.";
        }

        private void OnRoomMessage(RoomWireMessage message)
        {
            switch (message.kind)
            {
                case RoomMessageKind.Welcome:
                    if (waitingForWelcome && welcome == null) welcome = message;
                    else callbackFailure = "An unexpected or duplicate Welcome arrived.";
                    break;
                case RoomMessageKind.LeaseResult:
                    if (message.leaseAction != RoomMessageKind.AcquireEdit || message.sourceClientId != participantId) break;
                    if (leaseRequestId == message.commandId && leaseReply == null) leaseReply = message;
                    else callbackFailure = "An Android acquire response was uncorrelated or duplicated.";
                    break;
                case RoomMessageKind.CommandResult:
                    if (!waitingForCommand || commandReply != null)
                    {
                        callbackFailure = "An unexpected or duplicate formal command result arrived.";
                        break;
                    }
                    commandAcknowledgedAt = Stopwatch.GetTimestamp();
                    commandReply = message;
                    break;
                case RoomMessageKind.Error:
                    callbackFailure = "PC authority returned an error: " + message.reason;
                    break;
            }
        }

        private void BeginJoin()
        {
            waitingForWelcome = true;
            welcome = null;
            adapter.Join(hostAddress, roomPort);
            participantId = adapter.ClientId;
        }

        private RoomWireMessage TakeWelcome()
        {
            CheckWaiting(Deadline(1d), true);
            RoomWireMessage reply = welcome;
            Require(reply.accepted && reply.clientId == "pc" && reply.protocolVersion == 1 && IsGuid(reply.sessionId) &&
                reply.snapshot != null && !string.IsNullOrWhiteSpace(reply.applicationVersion) && reply.catalogVersion == EditorAssetLibrary.Version &&
                (report.applicationVersion == null || reply.applicationVersion == report.applicationVersion),
                "The production adapter did not receive a compatible accepted Welcome.");
            waitingForWelcome = false;
            welcome = null;
            report.welcomeCount++;
            return reply;
        }

        private void ValidateLease(RoomWireMessage reply, int currentRevision)
        {
            Require(HasHostContext(reply) && reply.kind == RoomMessageKind.LeaseResult && reply.leaseAction == RoomMessageKind.AcquireEdit &&
                reply.commandId == leaseRequestId && reply.sourceClientId == participantId && reply.entityId == report.entityId &&
                reply.revision == currentRevision && reply.accepted,
                "The PC did not grant the correlated current-version lease: " + reply.reason);
        }

        private void ValidateCommand(RoomWireMessage reply, int expectedRevision, EntityTransform pose)
        {
            CommandResult result = reply.commandResult;
            Require(HasHostContext(reply) && reply.kind == RoomMessageKind.CommandResult && reply.authorClientId == participantId &&
                reply.entityId == report.entityId && reply.commandType == EditCommandType.SetTransform && reply.accepted &&
                IsGuid(reply.commandId) && result != null && result.commandId == reply.commandId && result.documentEpoch == report.epoch &&
                reply.revision == expectedRevision && result.revision == expectedRevision && result.accepted && !result.isReplay &&
                EntityMatches(result.entity, expectedRevision, pose) && acknowledgedCommands.Add(reply.commandId),
                "The PC did not acknowledge the one in-flight Android transform exactly once at revision " + expectedRevision +
                ": " + (reply.reason ?? result?.reason));
        }

        private bool HasHostContext(RoomWireMessage message)
        {
            return message.clientId == "pc" && message.sessionId == report.sessionId && message.documentEpoch == report.epoch &&
                message.protocolVersion == report.protocolVersion && message.applicationVersion == report.applicationVersion &&
                message.catalogVersion == report.catalogVersion;
        }

        private void ValidateSnapshot(SpaceDocument actual, SpaceDocument initial, int expectedRevision, EntityTransform expectedPose)
        {
            Require(actual != null && actual.documentId == report.documentId && actual.documentEpoch == report.epoch &&
                actual.revision == expectedRevision && actual.schemaVersion == initial.schemaVersion &&
                actual.templateId == initial.templateId && actual.templateVersion == initial.templateVersion &&
                actual.environmentPreset == initial.environmentPreset && actual.entities != null && actual.entities.Count == 1 &&
                EntityMatches(actual.entities[0], expectedRevision, expectedPose),
                "The single-cube authority snapshot did not match expected revision " + expectedRevision + ".");
            report.revision = actual.revision;
            report.entityVersion = actual.entities[0].entityVersion;
        }

        private bool EntityMatches(SceneEntity entity, int revision, EntityTransform pose)
        {
            EntityTransform actual = entity?.transform;
            return entity != null && entity.entityId == report.entityId && entity.assetId == GrayboxRoomAdapter.CubeAssetId &&
                entity.entityVersion == revision + 1 && actual != null && Near(actual.positionMeters.x, pose.positionMeters.x) &&
                Near(actual.positionMeters.y, pose.positionMeters.y) && Near(actual.positionMeters.z, pose.positionMeters.z) &&
                Near(actual.yawDegrees, pose.yawDegrees) && Near(actual.uniformScale, pose.uniformScale);
        }

        private void ValidateDisconnectedSnapshot(string expectedJson)
        {
            Require(callbackFailure == null && !adapter.IsConnected && !adapter.IsReady && snapshots.Count == 0 &&
                JsonUtility.ToJson(adapter.CurrentSnapshot) == expectedJson, "Disconnect did not freeze the exact last confirmed snapshot.");
        }

        private void CheckWaiting(double deadline, bool connected)
        {
            if (callbackFailure != null) throw new InvalidOperationException(callbackFailure);
            if (Time.realtimeSinceStartupAsDouble > deadline) throw new TimeoutException(report.stage + " timed out: " + adapter.Status);
            if ((!adapter.IsConnected || !adapter.IsReady) && (connected || !adapter.IsJoining))
                throw new InvalidOperationException(report.stage + " lost the PC connection: " + adapter.Status);
        }

        private double Deadline(double seconds)
        {
            return Math.Min(startedAt + RunBudgetSeconds, Time.realtimeSinceStartupAsDouble + seconds);
        }

        private void Progress(string stage)
        {
            report.stage = stage;
            Debug.Log(Marker + " PROGRESS " + stage + " revision=" + report.revision);
        }

        private static EntityTransform CommitPose(bool guest, int index)
        {
            return new EntityTransform
            {
                positionMeters = new PositionMeters((guest ? -2f : -1f) + index * 0.1f, 0f, guest ? 1f : -1f),
                yawDegrees = index * 15f,
                uniformScale = 1f
            };
        }

        private static string BoundedError(Exception error)
        {
            string text = error.GetType().Name + ": " + error.Message;
            StringBuilder result = new StringBuilder(Math.Min(240, text.Length));
            foreach (char character in text)
            {
                if (result.Length >= 240) break;
                result.Append(char.IsControl(character) || char.IsSurrogate(character) ? ' ' : character);
            }
            return result.ToString();
        }

        private static bool IsGuid(string value) => Guid.TryParseExact(value, "N", out _);
        private static bool Near(float actual, float expected) => Math.Abs(actual - expected) < 0.001f;

        private static void Require(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
        }

        [Serializable]
        private sealed class Result
        {
            public string status = "FAILED";
            public string stage = "INITIALIZE";
            public string buildGuid;
            public string applicationIdentifier;
            public string unity;
            public string startedUtc;
            public string finishedUtc;
            public double elapsedSeconds;
            public string hostAddress;
            public int hostPort;
            public string sessionId;
            public string documentId;
            public string epoch;
            public string entityId;
            public int entityVersion;
            public long revision = -1;
            public int protocolVersion;
            public string applicationVersion;
            public string catalogVersion;
            public string firstParticipantId;
            public string rejoinedParticipantId;
            public int welcomeCount;
            public int pcCommitCount;
            public int clientCommitCount;
            public int leaseAcceptedCount;
            public bool frozenWhileDisconnected;
            public bool reconnectMatched;
            public double rejoinObservationSeconds;
            public List<int> pcRevisions = new List<int>();
            public List<int> clientRevisions = new List<int>();
            public List<double> ackMilliseconds = new List<double>();
            public SpaceDocument finalState;
            public string error;
            public string cleanupError;
        }
    }
}
