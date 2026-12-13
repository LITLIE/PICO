using System;
using System.Collections.Generic;
using System.Threading;
using Jiangnan.Domain;

namespace Jiangnan.Networking
{
    public sealed class RoomProtocolCoordinator
    {
        public const double PreviewIntervalSeconds = 0.1;
        private const double MaximumPendingPreviewAgeSeconds = 0.5;

        private readonly SpaceAuthority authority;
        private readonly AssetCatalog catalog;
        private readonly IMonotonicClock clock;
        private readonly string applicationVersion;
        private readonly Func<SpaceDocument, RoomChallengeObservation, ThroughWindowEvaluation> challengeEvaluator;
        private readonly Func<string, int, bool> isSupportedTemplate;
        private readonly int ownerThreadId;
        private string currentDocumentEpoch;
        private readonly Dictionary<string, PendingPreview> latestPreviews = new Dictionary<string, PendingPreview>(StringComparer.Ordinal);
        private Action<RoomWireMessage> hostNotification;
        private string connectedClientId;
        private bool hasReadClock;
        private double lastClockSeconds;
        private bool hasDrainedPreview;
        private double lastPreviewDrainSeconds;
        private bool hasVisitorPosition;
        private PositionMeters visitorPosition;
        private double visitorReceivedAt;
        private string visitorDocumentEpoch;
        private string lastNotificationError;
        private bool notifyingHost;

        public event Action<RoomWireMessage> HostNotification
        {
            add
            {
                EnsureOwnerThread();
                hostNotification += value;
            }
            remove
            {
                EnsureOwnerThread();
                hostNotification -= value;
            }
        }

        public string LastNotificationError
        {
            get
            {
                EnsureOwnerThread();
                return lastNotificationError;
            }
        }

        public RoomProtocolCoordinator(SpaceAuthority authority, AssetCatalog catalog, IMonotonicClock clock, string applicationVersion,
            Func<SpaceDocument, RoomChallengeObservation, ThroughWindowEvaluation> challengeEvaluator = null,
            Func<string, int, bool> isSupportedTemplate = null)
        {
            if (authority == null || catalog == null || clock == null || string.IsNullOrWhiteSpace(applicationVersion))
            {
                throw new ArgumentException("Authority, catalog, monotonic clock, and application version are required.");
            }

            this.authority = authority;
            this.catalog = catalog;
            this.clock = clock;
            this.applicationVersion = applicationVersion;
            this.challengeEvaluator = challengeEvaluator;
            this.isSupportedTemplate = isSupportedTemplate;
            ownerThreadId = Thread.CurrentThread.ManagedThreadId;
            currentDocumentEpoch = authority.Snapshot().documentEpoch;
            ReadClock();
        }

        public RoomJoinResult TryJoin(RoomWireMessage hello)
        {
            EnsureOperationThread();
            ReadClock();
            if (hello == null || hello.kind != RoomMessageKind.Hello)
            {
                return new RoomJoinResult(false, "A Hello message is required.", null);
            }

            if (hello.protocolVersion != 1)
            {
                return new RoomJoinResult(false, "Protocol version 1 is required.", null);
            }

            if (!ValidClientId(hello.clientId))
            {
                return new RoomJoinResult(false, "A valid non-host participant ID is required.", null);
            }

            if (!string.IsNullOrEmpty(hello.sessionId) && hello.sessionId != authority.SessionId)
            {
                return new RoomJoinResult(false, "The room session changed. Join the current host.", null);
            }

            if (hello.applicationVersion != applicationVersion)
            {
                return new RoomJoinResult(false, "The application version does not match this host.", null);
            }

            if (hello.catalogVersion != catalog.Version)
            {
                return new RoomJoinResult(false, "The asset catalog version does not match this host.", null);
            }

            if (connectedClientId != null)
            {
                return new RoomJoinResult(false, "This room already has a connected remote participant.", null);
            }

            SpaceDocument snapshot = authority.Snapshot();
            bool compatibleTemplate = isSupportedTemplate == null
                ? hello.templateId == snapshot.templateId && hello.templateVersion == snapshot.templateVersion
                : isSupportedTemplate(hello.templateId, hello.templateVersion) &&
                    isSupportedTemplate(snapshot.templateId, snapshot.templateVersion);
            if (!compatibleTemplate)
            {
                return new RoomJoinResult(false, "The room template or template version is not supported by this host.", null);
            }

            currentDocumentEpoch = snapshot.documentEpoch;
            connectedClientId = hello.clientId;
            RoomWireMessage welcome = new RoomWireMessage
            {
                protocolVersion = 1,
                kind = RoomMessageKind.Welcome,
                applicationVersion = applicationVersion,
                catalogVersion = catalog.Version,
                sessionId = authority.SessionId,
                documentEpoch = snapshot.documentEpoch,
                clientId = "pc",
                templateId = snapshot.templateId,
                templateVersion = snapshot.templateVersion,
                revision = snapshot.revision,
                snapshot = snapshot,
                accepted = true
            };
            return new RoomJoinResult(true, null, welcome);
        }

        public IReadOnlyList<RoomWireMessage> HandleRemote(RoomWireMessage message)
        {
            EnsureOperationThread();
            ReadClock();
            if (message == null)
            {
                return Single(ErrorMessage(null, "A room message is required."));
            }

            string contextError = ValidateRemoteContext(message);
            if (contextError != null)
            {
                return Single(ErrorMessage(message, contextError));
            }

            switch (message.kind)
            {
                case RoomMessageKind.AcquireEdit:
                    return HandleLease(message, authority.AcquireEdit(message.sessionId, message.documentEpoch, message.clientId, message.entityId));
                case RoomMessageKind.RenewEdit:
                    return HandleLease(message, authority.RenewEdit(message.sessionId, message.documentEpoch, message.clientId, message.entityId));
                case RoomMessageKind.ReleaseEdit:
                    LeaseResult releaseResult = authority.ReleaseEdit(message.sessionId, message.documentEpoch, message.clientId, message.entityId);
                    return HandleLease(message, releaseResult);
                case RoomMessageKind.PreviewTransform:
                    return HandlePreview(message);
                case RoomMessageKind.CommitCommand:
                    return HandleCommand(message);
                case RoomMessageKind.VisitorPose:
                    return HandleVisitorPose(message);
                case RoomMessageKind.ChallengeRequest:
                    return Single(HandleChallenge(message));
                case RoomMessageKind.Heartbeat:
                    return Single(new RoomWireMessage
                    {
                        protocolVersion = 1,
                        kind = RoomMessageKind.Heartbeat,
                        sessionId = authority.SessionId,
                        documentEpoch = currentDocumentEpoch,
                        clientId = "pc",
                        commandId = message.commandId,
                        revision = authority.Snapshot().revision,
                        accepted = true
                    });
                default:
                    return Single(ErrorMessage(message, "This room message kind is not accepted from a remote participant."));
            }
        }

        public RoomWireMessage HandleLocalChallenge(RoomWireMessage request)
        {
            EnsureOperationThread();
            if (request == null || request.kind != RoomMessageKind.ChallengeRequest || request.protocolVersion != 1 || request.clientId != "pc")
                return ErrorMessage(request, "The local authority requires a host challenge request.");
            if (!authority.ValidateRoomEpoch(request.sessionId, request.documentEpoch, request.clientId, out string reason))
                return ErrorMessage(request, reason);
            return HandleChallenge(request);
        }

        public IReadOnlyList<RoomWireMessage> DrainPreviews()
        {
            EnsureOperationThread();
            double now = ReadClock();
            if (latestPreviews.Count == 0)
            {
                return Empty();
            }

            if (hasDrainedPreview && now - lastPreviewDrainSeconds < PreviewIntervalSeconds)
            {
                return Empty();
            }

            List<RoomWireMessage> drained = new List<RoomWireMessage>();
            List<string> entityIds = new List<string>(latestPreviews.Keys);
            foreach (string entityId in entityIds)
            {
                PendingPreview pending = latestPreviews[entityId];
                RoomWireMessage preview = pending.Message;
                string reason;
                if (now - pending.ReceivedAtSeconds > MaximumPendingPreviewAgeSeconds)
                {
                    reason = "The pending preview is stale.";
                }
                else if (authority.ValidateRoomEpoch(preview.sessionId, preview.documentEpoch, preview.clientId, out reason))
                {
                    reason = authority.ValidateTransformPreview(preview.sessionId, preview.documentEpoch, preview.clientId, preview.entityId, preview.transform);
                }

                if (reason == null)
                {
                    drained.Add(preview.Clone());
                }

                latestPreviews.Remove(entityId);
            }

            if (drained.Count > 0)
            {
                hasDrainedPreview = true;
                lastPreviewDrainSeconds = now;
            }

            return drained;
        }

        public bool TryGetFreshVisitorPosition(double maximumAgeSeconds, out PositionMeters position)
        {
            EnsureOperationThread();
            position = new PositionMeters(0f, 0f, 0f);
            if (double.IsNaN(maximumAgeSeconds) || double.IsInfinity(maximumAgeSeconds) || maximumAgeSeconds < 0d)
            {
                return false;
            }

            if (!hasVisitorPosition || connectedClientId == null)
            {
                return false;
            }

            string reason;
            if (!authority.ValidateRoomEpoch(authority.SessionId, visitorDocumentEpoch, connectedClientId, out reason))
            {
                hasVisitorPosition = false;
                return false;
            }

            double age = ReadClock() - visitorReceivedAt;
            if (age < 0d || age > maximumAgeSeconds)
            {
                return false;
            }

            position = visitorPosition;
            return true;
        }

        public RoomWireMessage ReplaceDocument(SpaceDocument replacement)
        {
            EnsureOperationThread();
            authority.ReplaceDocument(replacement);
            ClearTransientState();
            SpaceDocument snapshot = authority.Snapshot();
            currentDocumentEpoch = snapshot.documentEpoch;
            return new RoomWireMessage
            {
                protocolVersion = 1,
                kind = RoomMessageKind.WorkReplaced,
                applicationVersion = applicationVersion,
                catalogVersion = catalog.Version,
                sessionId = authority.SessionId,
                documentEpoch = snapshot.documentEpoch,
                clientId = "pc",
                templateId = snapshot.templateId,
                templateVersion = snapshot.templateVersion,
                revision = snapshot.revision,
                snapshot = snapshot,
                accepted = true
            };
        }

        public RoomWireMessage CreateHostPreview(string entityId, EntityTransform transform)
        {
            EnsureOperationThread();
            SpaceDocument current = authority.Snapshot();
            EntityTransform normalized = authority.NormalizeTransformPreview(authority.SessionId, current.documentEpoch,
                "pc", entityId, transform, out string reason);
            if (reason != null) throw new InvalidOperationException(reason);
            return new RoomWireMessage
            {
                kind = RoomMessageKind.PreviewTransform,
                sessionId = authority.SessionId,
                documentEpoch = current.documentEpoch,
                clientId = "pc",
                entityId = entityId,
                transform = normalized
            };
        }

        public void Disconnect(string clientId)
        {
            EnsureOperationThread();
            if (connectedClientId == null || connectedClientId != clientId)
            {
                return;
            }

            authority.Disconnect(connectedClientId);
            connectedClientId = null;
            ClearTransientState();
        }

        private IReadOnlyList<RoomWireMessage> HandleLease(RoomWireMessage request, LeaseResult result)
        {
            if (request.entityId != null && (!result.Granted || request.kind != RoomMessageKind.RenewEdit))
            {
                latestPreviews.Remove(request.entityId);
            }

            string leaseOwnerClientId = null;
            if (!result.Granted && request.kind == RoomMessageKind.AcquireEdit)
                authority.TryGetLeaseOwner(request.entityId, out leaseOwnerClientId);

            return Single(new RoomWireMessage
            {
                protocolVersion = 1,
                kind = RoomMessageKind.LeaseResult,
                applicationVersion = applicationVersion,
                catalogVersion = catalog.Version,
                sessionId = request.sessionId,
                documentEpoch = request.documentEpoch,
                clientId = "pc",
                sourceClientId = request.clientId,
                leaseOwnerClientId = leaseOwnerClientId,
                leaseAction = request.kind,
                commandId = request.commandId,
                entityId = request.entityId,
                revision = authority.Snapshot().revision,
                accepted = result.Granted,
                reason = result.Reason
            });
        }

        private IReadOnlyList<RoomWireMessage> HandlePreview(RoomWireMessage message)
        {
            EntityTransform normalizedTransform = authority.NormalizeTransformPreview(message.sessionId, message.documentEpoch,
                message.clientId, message.entityId, message.transform, out string reason);
            if (reason != null)
            {
                if (message.entityId != null)
                {
                    latestPreviews.Remove(message.entityId);
                }

                return Single(ErrorMessage(message, reason));
            }

            RoomWireMessage normalizedPreview = message.Clone();
            normalizedPreview.transform = normalizedTransform;
            latestPreviews[message.entityId] = new PendingPreview(normalizedPreview, ReadClock());
            return Empty();
        }

        private IReadOnlyList<RoomWireMessage> HandleCommand(RoomWireMessage message)
        {
            EditCommand command = message.command;
            if (command == null || !ValidIdentifier(message.commandId) || !ValidIdentifier(message.entityId) ||
                command.protocolVersion != message.protocolVersion || command.sessionId != message.sessionId ||
                command.documentEpoch != message.documentEpoch || command.clientId != message.clientId ||
                message.commandId != command.commandId || message.entityId != command.entityId)
            {
                return Single(ErrorMessage(message, "The command's inner protocol and room context must match the outer message."));
            }

            string leaseOwnerBefore = null;
            bool commandOwnedLeaseBefore =
                (command.type == EditCommandType.SetTransform || command.type == EditCommandType.Delete) &&
                authority.TryGetLeaseOwner(command.entityId, out leaseOwnerBefore) && leaseOwnerBefore == command.clientId;
            CommandResult result = authority.Apply(command);
            if (!result.isReplay)
            {
                latestPreviews.Remove(command.entityId);
            }

            RoomWireMessage acknowledgement = new RoomWireMessage
            {
                protocolVersion = 1,
                kind = RoomMessageKind.CommandResult,
                applicationVersion = applicationVersion,
                catalogVersion = catalog.Version,
                sessionId = message.sessionId,
                documentEpoch = result.documentEpoch,
                clientId = "pc",
                authorClientId = command.clientId,
                commandType = command.type,
                commandId = result.commandId,
                entityId = command.entityId,
                revision = result.revision,
                commandResult = result.Clone(),
                accepted = result.accepted,
                reason = result.reason
            };
            List<RoomWireMessage> responses = new List<RoomWireMessage> { acknowledgement };
            if (result.accepted && !result.isReplay)
            {
                latestPreviews.Remove(command.entityId);
                SpaceDocument snapshot = authority.Snapshot();
                RoomWireMessage stateChanged = new RoomWireMessage
                {
                    protocolVersion = 1,
                    kind = RoomMessageKind.StateChanged,
                    applicationVersion = applicationVersion,
                    catalogVersion = catalog.Version,
                    sessionId = authority.SessionId,
                    documentEpoch = snapshot.documentEpoch,
                    clientId = "pc",
                    revision = snapshot.revision,
                    snapshot = snapshot,
                    accepted = true
                };
                responses.Add(stateChanged);
                NotifyHost(stateChanged);
            }
            else if (!result.accepted && !result.isReplay && commandOwnedLeaseBefore &&
                !authority.TryGetLeaseOwner(command.entityId, out _))
            {
                responses.Add(new RoomWireMessage
                {
                    protocolVersion = 1,
                    kind = RoomMessageKind.LeaseResult,
                    applicationVersion = applicationVersion,
                    catalogVersion = catalog.Version,
                    sessionId = authority.SessionId,
                    documentEpoch = result.documentEpoch,
                    clientId = "pc",
                    sourceClientId = leaseOwnerBefore,
                    leaseAction = RoomMessageKind.ReleaseEdit,
                    commandId = result.commandId,
                    entityId = command.entityId,
                    revision = result.revision,
                    accepted = true
                });
            }

            return responses;
        }

        private IReadOnlyList<RoomWireMessage> HandleVisitorPose(RoomWireMessage message)
        {
            if (!IsFinite(message.positionMeters.x) || !IsFinite(message.positionMeters.y) || !IsFinite(message.positionMeters.z))
            {
                return Single(ErrorMessage(message, "Visitor position coordinates must be finite numbers."));
            }

            string error = authority.UpdateVisitorPose(message.sessionId, message.documentEpoch, message.clientId,
                message.visitorActive, message.positionMeters);
            if (error != null) return Single(ErrorMessage(message, error));
            if (!message.visitorActive)
            {
                hasVisitorPosition = false;
                return Empty();
            }

            visitorPosition = message.positionMeters;
            visitorReceivedAt = ReadClock();
            visitorDocumentEpoch = message.documentEpoch;
            hasVisitorPosition = true;
            return Empty();
        }

        private RoomWireMessage HandleChallenge(RoomWireMessage request)
        {
            if (!ValidIdentifier(request.commandId) || request.challengeObservation == null || !request.challengeObservation.IsValid() ||
                request.revision < 0 || request.applicationVersion != applicationVersion || request.catalogVersion != catalog.Version)
                return ErrorMessage(request, "The challenge request is invalid.");

            SpaceDocument committed = authority.Snapshot();
            RoomWireMessage reply = new RoomWireMessage
            {
                kind = RoomMessageKind.ChallengeResult,
                applicationVersion = applicationVersion,
                catalogVersion = catalog.Version,
                sessionId = authority.SessionId,
                documentEpoch = committed.documentEpoch,
                clientId = "pc",
                sourceClientId = request.clientId,
                commandId = request.commandId,
                templateId = committed.templateId,
                templateVersion = committed.templateVersion,
                revision = committed.revision,
                challengeObservation = request.challengeObservation.Clone()
            };
            if (request.templateId != committed.templateId || request.templateVersion != committed.templateVersion ||
                request.revision != committed.revision)
                reply.reason = "作品已更新，请按当前布局重新检查。";
            else if (challengeEvaluator == null)
                reply.reason = "当前房间没有可检查的任务。";
            else
            {
                try
                {
                    RoomChallengeOutcome outcome = RoomChallengeOutcome.FromEvaluation(challengeEvaluator(committed, reply.challengeObservation.Clone()));
                    if (outcome == null || !outcome.IsValid()) reply.reason = "当前任务无法生成有效的几何结果。";
                    else
                    {
                        reply.challengeOutcome = outcome;
                        reply.accepted = true;
                    }
                }
                catch (InvalidOperationException exception) { reply.reason = ChallengeRejection(exception); }
                catch (ArgumentException exception) { reply.reason = ChallengeRejection(exception); }
            }
            return reply;
        }

        private static string ChallengeRejection(Exception exception)
        {
            return RoomChallengeOutcome.ValidExplanation(exception.Message) ? exception.Message : "当前布局的任务几何不可用。";
        }

        private string ValidateRemoteContext(RoomWireMessage message)
        {
            if (message.protocolVersion != 1)
            {
                return "Protocol version 1 is required for every room message.";
            }

            if (!ValidClientId(message.clientId) || connectedClientId == null || message.clientId != connectedClientId)
            {
                return "The message participant does not match the connected remote participant.";
            }

            string reason;
            if (!authority.ValidateRoomEpoch(message.sessionId, message.documentEpoch, message.clientId, out reason))
            {
                return reason;
            }

            return null;
        }

        private RoomWireMessage ErrorMessage(RoomWireMessage request, string reason)
        {
            return new RoomWireMessage
            {
                protocolVersion = 1,
                kind = RoomMessageKind.Error,
                applicationVersion = applicationVersion,
                catalogVersion = catalog.Version,
                sessionId = authority.SessionId,
                documentEpoch = currentDocumentEpoch,
                clientId = "pc",
                sourceClientId = request == null ? null : request.clientId,
                commandId = request == null ? null : request.commandId,
                entityId = request == null ? null : request.entityId,
                accepted = false,
                reason = reason
            };
        }

        private void NotifyHost(RoomWireMessage message)
        {
            Action<RoomWireMessage> subscribers = hostNotification;
            if (subscribers == null)
            {
                return;
            }

            notifyingHost = true;
            try
            {
                foreach (Action<RoomWireMessage> subscriber in subscribers.GetInvocationList())
                {
                    try
                    {
                        subscriber(message.Clone());
                    }
                    catch (Exception exception)
                    {
                        lastNotificationError = exception.GetType().Name + ": " + exception.Message;
                    }
                }
            }
            finally
            {
                notifyingHost = false;
            }
        }

        private void ClearTransientState()
        {
            latestPreviews.Clear();
            hasVisitorPosition = false;
            visitorPosition = new PositionMeters(0f, 0f, 0f);
            visitorReceivedAt = 0d;
            visitorDocumentEpoch = null;
            hasDrainedPreview = false;
            lastPreviewDrainSeconds = 0d;
        }

        private double ReadClock()
        {
            double now = clock.Seconds;
            if (double.IsNaN(now) || double.IsInfinity(now))
            {
                throw new InvalidOperationException("The monotonic clock must provide finite time.");
            }

            if (hasReadClock && now < lastClockSeconds)
            {
                throw new InvalidOperationException("The monotonic clock moved backwards.");
            }

            hasReadClock = true;
            lastClockSeconds = now;
            return now;
        }

        private void EnsureOwnerThread()
        {
            if (Thread.CurrentThread.ManagedThreadId != ownerThreadId)
            {
                throw new InvalidOperationException("Process room protocol operations on their owning main thread.");
            }
        }

        private void EnsureOperationThread()
        {
            EnsureOwnerThread();
            if (notifyingHost)
            {
                throw new InvalidOperationException("Complete the current host notification before processing another room operation.");
            }
        }

        private static bool ValidClientId(string value)
        {
            return ValidIdentifier(value) && value != "pc";
        }

        private static bool ValidIdentifier(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 128)
            {
                return false;
            }

            foreach (char character in value)
            {
                if (char.IsControl(character))
                {
                    return false;
                }
            }

            return true;
        }


        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static IReadOnlyList<RoomWireMessage> Single(RoomWireMessage message)
        {
            return new List<RoomWireMessage> { message };
        }

        private static IReadOnlyList<RoomWireMessage> Empty()
        {
            return new List<RoomWireMessage>();
        }

        private sealed class PendingPreview
        {
            public RoomWireMessage Message { get; }
            public double ReceivedAtSeconds { get; }

            public PendingPreview(RoomWireMessage message, double receivedAtSeconds)
            {
                Message = message;
                ReceivedAtSeconds = receivedAtSeconds;
            }
        }
    }
}
