using System;
using System.Collections.Generic;

namespace Jiangnan.Domain
{
    public sealed partial class SpaceAuthority
    {
        private readonly Dictionary<string, double> lastBeats = new Dictionary<string, double>(StringComparer.Ordinal);

        private void ReleaseWorkshops(string clientId, PositionMeters? feet = null)
        {
            foreach (SceneEntity entity in document.entities)
            {
                if (entity.craft?.owner != clientId || string.IsNullOrEmpty(clientId)) continue;
                if (feet.HasValue && Workshop.DistanceSquared(entity, feet.Value) <= entity.craft.Radius * entity.craft.Radius) continue;
                entity.craft.owner = null;
                lastBeats.Remove(entity.entityId);
                if (entity.entityVersion < int.MaxValue) entity.entityVersion++;
                WorldMap.Touch(document, entity.transform.positionMeters);
                if (document.revision < long.MaxValue) document.revision++;
            }
        }

        private CommandResult ApplyWorkshop(EditCommand request)
        {
            if (!entities.TryGetValue(request.entityId, out SceneEntity current) || current.craft == null ||
                current.entityVersion == int.MaxValue || request.expectedEntityVersion != current.entityVersion)
                return Reject(request, "工坊状态已更新，请按最新提示继续。");
            if (leases.ContainsKey(current.entityId)) return Reject(request, "工坊正在移动，请稍后再试。");
            SceneEntity next = current.Clone();
            WorkshopState state = next.craft;
            CraftAction action = request.craftAction;
            bool product = Workshop.IsProduct(next.assetId);
            bool planning = request.clientId == "pc" && (action == CraftAction.Hint || action == CraftAction.Skin ||
                action == CraftAction.Prompt || action == CraftAction.Range || action == CraftAction.Display ||
                action == CraftAction.StartMode || action == CraftAction.Pattern || action == CraftAction.Tempo ||
                action == CraftAction.Order || action == CraftAction.Route || action == CraftAction.Color || action == CraftAction.Theme);
            if (product && next.assetId != Workshop.Pot) return Reject(request, "可复制已完成的旗帜，或回到工坊制作新旗。");
            if (!string.IsNullOrEmpty(state.owner) && state.owner != request.clientId && !(planning && action == CraftAction.Hint))
                return Reject(request, "另一位参与者正在操作，请等待对方暂停交接。");
            if (action != CraftAction.Pause && !planning)
            {
                bool onSite = visitorPositions.TryGetValue(request.clientId, out PositionMeters feet);
                if ((!onSite && request.clientId != "pc") || onSite && Workshop.DistanceSquared(current, feet) > state.Radius * state.Radius)
                    return Reject(request, "请靠近互动点再操作。");
            }
            if (action != CraftAction.Start && action != CraftAction.Reset && !planning && state.owner != request.clientId)
                return Reject(request, "请先开始或继续练习。");
            if (state.done && !product && action != CraftAction.Reset && !planning) return Reject(request, "已制作成品，可重置后再体验。");
            if (action == CraftAction.Start)
            {
                if (!string.IsNullOrEmpty(state.owner)) return Reject(request, "已在操作该工坊。");
                foreach (SceneEntity item in document.entities)
                    if (item.craft?.owner == request.clientId) return Reject(request, "请先暂停当前操作，再切换工坊。");
                state.owner = request.clientId;
                if (product) state.done = false;
            }
            else if (action == CraftAction.Pause) state.owner = null;
            else if (action == CraftAction.Reset)
            {
                if (product) return Reject(request, "请在原工坊重置练习。");
                state.owner = null;
                state.done = false;
                state.trace = "";
                state.section = state.rotation = 0;
                state.contour = Workshop.Profiles[state.pattern];
            }
            else if (action == CraftAction.Finish)
            {
                if (!state.Complete) return Reject(request, "请按提示完成当前作品。");
                state.done = true;
                state.owner = null;
            }
            else
            {
                if ((action == CraftAction.Rotate && state.kind != 2) || state.kind != 3 &&
                    (action == CraftAction.Comfort || action == CraftAction.Route || action == CraftAction.Order ||
                    action == CraftAction.Tempo || action == CraftAction.Theme)) return Reject(request, "操作与工坊类型不符。");
                if ((action == CraftAction.Skin || action == CraftAction.Prompt || action == CraftAction.Display ||
                    action == CraftAction.Range || action == CraftAction.StartMode || action == CraftAction.Theme) && !planning)
                    return Reject(request, "请由主持端配置工坊。");
                if (action == CraftAction.Beat && lastBeats.TryGetValue(current.entityId, out double last) &&
                    ReadClock() - last < 60.0 / state.Bpm * .55) return Reject(request, "请跟随下一声鼓点。");
                string reason = Workshop.Apply(state, action, request.craftValue, request.craftText, request.craftPoint);
                if (reason != null) return Reject(request, reason);
            }
            string error = Workshop.Validate(next, catalog.TryGet);
            if (error != null) return Reject(request, error);
            next.entityVersion++;
            var changes = new PlanHistory();
            changes.Affected.Add(current.entityId);
            changes.Before.Add(current.Clone());
            var updates = new List<SceneEntity> { next };
            if (action == CraftAction.Finish && !product)
            {
                if (document.entities.Count >= rules.EntityLimit) return Reject(request, "请先腾出成品位置。");
                var result = new SceneEntity
                {
                    entityId = Guid.NewGuid().ToString("N"), assetId = Workshop.Product(state.kind), entityVersion = 1,
                    craft = state.Clone(), transform = new EntityTransform { positionMeters = Workshop.OutputLocation(next),
                        yawDegrees = current.transform.yawDegrees, uniformScale = state.kind == 2 ? .85f : 1f }
                };
                result.craft.skin = null;
                result.craft.hasDisplay = false;
                result.craft.autoStart = false;
                changes.Affected.Add(result.entityId);
                updates.Add(result);
            }
            if (updates.Count > 1)
            {
                error = CommitPlan(changes, updates, false);
                if (error != null) return Reject(request, error);
            }
            else
            {
                // A parameter-only edit cannot alter geometry, support or walking bounds.
                current.craft = next.craft;
                current.entityVersion = next.entityVersion;
                WorldMap.Touch(document, current.transform.positionMeters);
                document.revision++;
            }
            if (action == CraftAction.Beat) lastBeats[current.entityId] = ReadClock();
            if (action == CraftAction.Reset || action == CraftAction.Pause || action == CraftAction.Finish) lastBeats.Remove(current.entityId);
            history.Add(new HistoryEntry(request.commandId, request.clientId, request.entityId, null, null) { Plan = changes });
            if (history.Count > MaximumUndoHistory) history.RemoveAt(0);
            return Accept(request, next);
        }
    }
}
