using System;
using Jiangnan.Domain;

namespace Jiangnan.Networking
{
    public enum RoomMessageKind
    {
        Hello = 1,
        Welcome = 2,
        Error = 3,
        AcquireEdit = 4,
        RenewEdit = 5,
        ReleaseEdit = 6,
        LeaseResult = 7,
        PreviewTransform = 8,
        CommitCommand = 9,
        CommandResult = 10,
        StateChanged = 11,
        VisitorPose = 12,
        Heartbeat = 13,
        WorkReplaced = 14,
        RoomClosed = 15,
        ChallengeRequest = 16,
        ChallengeResult = 17,
        ModelOffer = 18,
        ModelRequest = 19,
        ModelChunk = 20,
        ModelReady = 21,
        WorldIndex = 22,
        WorldRequest = 23,
        WorldBlocks = 24,
        WorldDelta = 25,
        WorldRepair = 26,
        WorldReady = 27,
        ModelLibraryRequest = 28
    }

    [Serializable]
    public sealed class RoomWireMessage
    {
        public int protocolVersion = 1;
        public RoomMessageKind kind;
        public string applicationVersion;
        public string catalogVersion;
        public int modelProtocol;
        public int worldProtocol;
        public RoomMessageKind worldPurpose;
        public int worldOffset;
        public bool worldFinal;
        public string[] worldAssets;
        public string modelId;
        public int modelBytes;
        public int modelOffset;
        public string modelData;
        public string sessionId;
        public string documentEpoch;
        public string clientId;
        public string sourceClientId;
        public string authorClientId;
        public string leaseOwnerClientId;
        public RoomMessageKind leaseAction;
        public EditCommandType commandType;
        public string commandId;
        public string entityId;
        public string templateId;
        public int templateVersion;
        public long revision;
        public PositionMeters positionMeters;
        public bool visitorActive = true;
        public EntityTransform transform;
        public EditCommand command;
        public CommandResult commandResult;
        public SpaceDocument snapshot;
        public RoomChallengeObservation challengeObservation;
        public RoomChallengeOutcome challengeOutcome;
        public bool accepted;
        public string reason;

        public RoomWireMessage Clone()
        {
            return new RoomWireMessage
            {
                protocolVersion = protocolVersion,
                kind = kind,
                applicationVersion = applicationVersion,
                catalogVersion = catalogVersion,
                modelProtocol = modelProtocol,
                worldProtocol = worldProtocol,
                worldPurpose = worldPurpose,
                worldOffset = worldOffset,
                worldFinal = worldFinal,
                worldAssets = worldAssets == null ? null : (string[])worldAssets.Clone(),
                modelId = modelId,
                modelBytes = modelBytes,
                modelOffset = modelOffset,
                modelData = modelData,
                sessionId = sessionId,
                documentEpoch = documentEpoch,
                clientId = clientId,
                sourceClientId = sourceClientId,
                authorClientId = authorClientId,
                leaseOwnerClientId = leaseOwnerClientId,
                leaseAction = leaseAction,
                commandType = commandType,
                commandId = commandId,
                entityId = entityId,
                templateId = templateId,
                templateVersion = templateVersion,
                revision = revision,
                positionMeters = positionMeters,
                visitorActive = visitorActive,
                transform = transform == null ? null : transform.Clone(),
                command = command == null ? null : command.Clone(),
                commandResult = commandResult == null ? null : commandResult.Clone(),
                snapshot = snapshot == null ? null : snapshot.Clone(),
                challengeObservation = challengeObservation == null ? null : challengeObservation.Clone(),
                challengeOutcome = challengeOutcome == null ? null : challengeOutcome.Clone(),
                accepted = accepted,
                reason = reason
            };
        }

        public bool IsChallengeReplyTo(RoomWireMessage request)
        {
            if (request == null || kind != RoomMessageKind.ChallengeResult || request.kind != RoomMessageKind.ChallengeRequest ||
                protocolVersion != 1 || request.protocolVersion != protocolVersion || clientId != "pc" ||
                sourceClientId != request.clientId || string.IsNullOrWhiteSpace(commandId) || commandId != request.commandId ||
                sessionId != request.sessionId || documentEpoch != request.documentEpoch ||
                applicationVersion != request.applicationVersion || catalogVersion != request.catalogVersion ||
                templateId != request.templateId || templateVersion != request.templateVersion ||
                challengeObservation == null || !challengeObservation.Matches(request.challengeObservation) || revision < 0)
                return false;

            return accepted ? revision == request.revision && challengeOutcome != null && challengeOutcome.IsValid() :
                (challengeOutcome == null || challengeOutcome.totalSampleCount == 0) && RoomChallengeOutcome.ValidExplanation(reason);
        }
    }

    [Serializable]
    public sealed class RoomChallengeObservation
    {
        private const float MaximumCoordinateMeters = 100f;

        public PositionMeters positionMeters;
        public float yawDegrees;
        public float pitchUpDegrees;

        public bool IsValid()
        {
            return Math.Abs(positionMeters.x) <= MaximumCoordinateMeters && Math.Abs(positionMeters.y) <= MaximumCoordinateMeters &&
                Math.Abs(positionMeters.z) <= MaximumCoordinateMeters && yawDegrees >= 0f && yawDegrees < 360f &&
                pitchUpDegrees >= -90f && pitchUpDegrees <= 90f;
        }

        public RoomChallengeObservation Clone()
        {
            return (RoomChallengeObservation)MemberwiseClone();
        }

        internal bool Matches(RoomChallengeObservation other)
        {
            return other != null && IsValid() && other.IsValid() && positionMeters.x == other.positionMeters.x &&
                positionMeters.y == other.positionMeters.y && positionMeters.z == other.positionMeters.z &&
                yawDegrees == other.yawDegrees && pitchUpDegrees == other.pitchUpDegrees;
        }
    }

    [Serializable]
    public sealed class RoomChallengeOutcome
    {
        private const int MaximumSampleCount = 64;

        public ThroughWindowResultKind kind;
        public int visibleSampleCount;
        public int totalSampleCount;
        public string mainOccluderEntityId;
        public string explanation;

        internal static RoomChallengeOutcome FromEvaluation(ThroughWindowEvaluation evaluation)
        {
            if (evaluation == null) return null;
            return new RoomChallengeOutcome
            {
                kind = evaluation.Kind,
                visibleSampleCount = evaluation.VisibleSampleCount,
                totalSampleCount = evaluation.TotalSampleCount,
                mainOccluderEntityId = evaluation.MainOccluderEntityId,
                explanation = evaluation.Explanation
            };
        }

        public ThroughWindowEvaluation ToEvaluation()
        {
            if (!IsValid()) throw new InvalidOperationException("The challenge result is malformed.");
            return new ThroughWindowEvaluation(kind, visibleSampleCount, totalSampleCount, mainOccluderEntityId, explanation);
        }

        internal bool IsValid()
        {
            if (totalSampleCount < 1 || totalSampleCount > MaximumSampleCount || visibleSampleCount < 0 ||
                visibleSampleCount > totalSampleCount || !ValidExplanation(explanation)) return false;
            bool hasOccluder = !string.IsNullOrEmpty(mainOccluderEntityId);
            if (hasOccluder && (mainOccluderEntityId.Length > 128 || !ValidExplanation(mainOccluderEntityId))) return false;
            switch (kind)
            {
                case ThroughWindowResultKind.OutsideObservationZone: return visibleSampleCount == 0 && !hasOccluder;
                case ThroughWindowResultKind.NotVisibleThroughOpening: return visibleSampleCount < totalSampleCount && !hasOccluder;
                case ThroughWindowResultKind.Occluded: return visibleSampleCount < totalSampleCount && hasOccluder;
                case ThroughWindowResultKind.Visible: return visibleSampleCount > 0 && (!hasOccluder || visibleSampleCount < totalSampleCount);
                default: return false;
            }
        }

        internal static bool ValidExplanation(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 512) return false;
            foreach (char character in value)
                if (char.IsControl(character)) return false;
            return true;
        }

        internal RoomChallengeOutcome Clone()
        {
            return (RoomChallengeOutcome)MemberwiseClone();
        }
    }

    public sealed class RoomJoinResult
    {
        public bool Accepted { get; }
        public string Reason { get; }
        public RoomWireMessage Welcome { get; }

        public RoomJoinResult(bool accepted, string reason, RoomWireMessage welcome)
        {
            Accepted = accepted;
            Reason = reason;
            Welcome = welcome == null ? null : welcome.Clone();
        }
    }
}
