using System;
using System.Collections.Generic;
using Jiangnan.Domain;

namespace Jiangnan.Networking
{
    public sealed class RoomUndoTarget
    {
        public string CommandId { get; }
        public string EntityId { get; }
        public EditCommandType Type { get; }

        public RoomUndoTarget(string commandId, string entityId, EditCommandType type)
        {
            CommandId = commandId;
            EntityId = entityId;
            Type = type;
        }
    }

    public sealed class RoomUndoLedger
    {
        public const int MaximumTargets = SpaceAuthority.MaximumUndoHistory;

        private readonly List<RoomUndoTarget> targets = new List<RoomUndoTarget>();
        private readonly Dictionary<string, RoomUndoTarget> pendingCommands = new Dictionary<string, RoomUndoTarget>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> pendingUndoCommands = new Dictionary<string, string>(StringComparer.Ordinal);

        public int TargetCount { get { return targets.Count; } }
        public int PendingCommandCount { get { return pendingCommands.Count; } }
        public int PendingUndoCount { get { return pendingUndoCommands.Count; } }
        public bool HasKnownTarget { get { return targets.Count > 0 && pendingCommands.Count == 0 && pendingUndoCommands.Count == 0; } }
        public RoomUndoTarget LatestTarget { get { return targets.Count == 0 ? null : targets[targets.Count - 1]; } }

        public void QueueCommand(string commandId, string entityId, EditCommandType type)
        {
            if (string.IsNullOrEmpty(commandId) || string.IsNullOrEmpty(entityId) || type == EditCommandType.Undo)
                throw new ArgumentException("A local formal command ID, entity ID, and non-undo type are required.");

            pendingCommands[commandId] = new RoomUndoTarget(commandId, entityId, type);
        }

        public void TrackCommitted(string commandId, string entityId, EditCommandType type)
        {
            if (type == EditCommandType.Undo || string.IsNullOrEmpty(commandId) || string.IsNullOrEmpty(entityId)) return;
            Push(new RoomUndoTarget(commandId, entityId, type));
        }

        public bool ResolveCommand(string commandId, bool accepted, bool isReplay, bool localAuthor)
        {
            if (!pendingCommands.TryGetValue(commandId, out RoomUndoTarget target)) return false;
            pendingCommands.Remove(commandId);
            if (accepted && !isReplay && localAuthor)
                Push(target);
            return true;
        }

        public bool BeginUndo(string commandId, string targetCommandId)
        {
            if (!HasKnownTarget || string.IsNullOrEmpty(commandId) || LatestTarget.CommandId != targetCommandId) return false;
            pendingUndoCommands.Add(commandId, targetCommandId);
            return true;
        }

        public bool ResolveUndo(string commandId, bool accepted, bool isReplay)
        {
            if (!pendingUndoCommands.TryGetValue(commandId, out string targetCommandId)) return false;
            pendingUndoCommands.Remove(commandId);
            if (accepted && !isReplay && LatestTarget != null && LatestTarget.CommandId == targetCommandId)
                targets.RemoveAt(targets.Count - 1);
            return true;
        }

        public void PopLatest(string expectedCommandId)
        {
            if (LatestTarget == null || LatestTarget.CommandId != expectedCommandId)
                throw new InvalidOperationException("The local undo target changed before confirmation.");
            targets.RemoveAt(targets.Count - 1);
        }

        public void Clear()
        {
            targets.Clear();
            pendingCommands.Clear();
            pendingUndoCommands.Clear();
        }

        public static int CurrentEntityVersion(SpaceDocument snapshot, string entityId)
        {
            if (snapshot == null || snapshot.entities == null || string.IsNullOrEmpty(entityId)) return 0;
            foreach (SceneEntity entity in snapshot.entities)
                if (entity != null && entity.entityId == entityId) return entity.entityVersion;
            return 0;
        }

        private void Push(RoomUndoTarget target)
        {
            targets.Add(target);
            if (targets.Count > MaximumTargets) targets.RemoveAt(0);
        }
    }
}
