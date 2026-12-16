using System;

namespace Jiangnan.Domain
{
    public enum EditCommandType
    {
        Create = 1,
        SetTransform = 2,
        Delete = 3,
        Undo = 4,
        ExtendTile = 5,
        SetSky = 6,
        BuildPlan = 7,
        Workshop = 8
    }

    [Serializable]
    public sealed class EditCommand
    {
        public int protocolVersion = 1;
        public string sessionId;
        public string documentEpoch;
        public string clientId;
        public string commandId;
        public EditCommandType type;
        public string entityId;
        public string assetId;
        public string undoTargetCommandId;
        public int expectedEntityVersion;
        public int tileX, tileZ;
        public string sky;
        public EntityTransform transform;
        public StreetPlan plan;
        public CraftAction craftAction;
        public int craftValue;
        public string craftText;
        public PositionMeters craftPoint;

        public EditCommand Clone()
        {
            return new EditCommand
            {
                protocolVersion = protocolVersion,
                sessionId = sessionId,
                documentEpoch = documentEpoch,
                clientId = clientId,
                commandId = commandId,
                type = type,
                entityId = entityId,
                assetId = assetId,
                undoTargetCommandId = undoTargetCommandId,
                expectedEntityVersion = expectedEntityVersion,
                tileX = tileX, tileZ = tileZ, sky = sky,
                // Unity may materialize a null inline object as an empty object on the wire.
                plan = type == EditCommandType.BuildPlan ? plan?.Clone() : null,
                craftAction = craftAction, craftValue = craftValue, craftText = craftText, craftPoint = craftPoint,
                transform = transform == null ? null : transform.Clone()
            };
        }
    }

    [Serializable]
    public sealed class CommandResult
    {
        public string commandId;
        public string documentEpoch;
        public bool accepted;
        public string reason;
        public long revision;
        public bool isReplay;
        public SceneEntity entity;

        public CommandResult Clone()
        {
            return new CommandResult
            {
                commandId = commandId,
                documentEpoch = documentEpoch,
                accepted = accepted,
                reason = reason,
                revision = revision,
                isReplay = isReplay,
                entity = entity == null ? null : entity.Clone()
            };
        }
    }

    public sealed class LeaseResult
    {
        public bool Granted { get; }
        public string Reason { get; }

        public LeaseResult(bool granted, string reason)
        {
            Granted = granted;
            Reason = reason;
        }
    }

    public interface IMonotonicClock
    {
        double Seconds { get; }
    }
}
