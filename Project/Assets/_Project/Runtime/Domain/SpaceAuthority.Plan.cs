using System;
using System.Collections.Generic;

namespace Jiangnan.Domain
{
    public sealed partial class SpaceAuthority
    {
        private sealed class PlanHistory
        {
            public readonly List<SceneEntity> Before = new List<SceneEntity>();
            public readonly List<string> Affected = new List<string>();
            public readonly HashSet<long> Added = new HashSet<long>();
        }

        private CommandResult ApplyPlan(EditCommand request)
        {
            StreetPlan plan = request.plan;
            bool copying = plan.copySources.Count > 0;
            bool singleCopy = copying && plan.edits.Count == 1 && plan.additions.Count == 0;
            if ((!WorldMap.IsOpen(document) && !singleCopy) || plan.edits.Count == 0 || usedEntityIds.Contains(request.entityId) ||
                (copying && (plan.remove || plan.copySources.Count != plan.edits.Count)) ||
                request.expectedEntityVersion != 0 || (plan.remove && plan.additions.Count > 0))
                return Reject(request, "街坊方案无效，请检查地图与选择。");
            string error = StreetPlan.CheckTiles(document, plan.additions);
            if (error != null) return Reject(request, error);

            var changes = new PlanHistory();
            var unique = new HashSet<string>(StringComparer.Ordinal);
            var updated = new List<SceneEntity>();
            foreach (SceneEntity item in plan.edits)
            {
                if (item == null || !ValidId(item.entityId) || item.entityId == request.entityId || !unique.Add(item.entityId) ||
                    !catalog.TryGet(item.assetId, out _) || (!string.IsNullOrEmpty(item.groupId) && !ValidId(item.groupId)))
                    return Reject(request, "街坊中有重复编号、未知资产或无效分组。");
                if (leases.ContainsKey(item.entityId) || !string.IsNullOrEmpty(item.craft?.owner)) return Reject(request, "街坊内有物件正在编辑，请先结束单件编辑。");
                SceneEntity source = null;
                if (entities.TryGetValue(item.entityId, out SceneEntity current))
                {
                    if (copying || item.assetId != current.assetId || item.entityVersion != current.entityVersion || current.entityVersion == int.MaxValue ||
                        !Workshop.Same(item.craft, current.craft))
                        return Reject(request, "街坊内的物件已经变化，请重新选择。");
                    source = current;
                    changes.Before.Add(current.Clone());
                }
                else if (plan.remove || item.entityVersion != 0 || usedEntityIds.Contains(item.entityId))
                    return Reject(request, "物件编号已使用或目标已被删除。");
                else if (copying)
                {
                    string sourceId = plan.copySources[updated.Count];
                    if (!ValidId(sourceId) || !entities.TryGetValue(sourceId, out source) || item.assetId != source.assetId ||
                        !string.IsNullOrEmpty(source.craft?.owner) ||
                        !Workshop.Same(item.craft, source.craft) || leases.ContainsKey(sourceId))
                        return Reject(request, "原件正在编辑或已经变化，请重新选择后复制。");
                }
                else if (Workshop.IsProduct(item.assetId) || item.craft != null && !Workshop.Same(item.craft, Workshop.Default(item.assetId)))
                    return Reject(request, "请从工坊制作成品或选择已有原件复制。");
                changes.Affected.Add(item.entityId);
                if (!plan.remove)
                {
                    SceneEntity next = item.Clone();
                    if (next.craft == null) next.craft = Workshop.Default(next.assetId);
                    if (source != null && next.transform != null) Workshop.MoveDisplay(source, next);
                    string craftError = Workshop.Validate(next, catalog.TryGet);
                    if (craftError != null) return Reject(request, craftError);
                    next.entityVersion++;
                    updated.Add(next);
                }
            }
            foreach (WorldTile tile in plan.additions) changes.Added.Add(WorldMap.Key(tile.x, tile.z));
            error = CommitPlan(changes, updated, false);
            if (error != null) return Reject(request, error);
            usedEntityIds.Add(request.entityId);
            history.Add(new HistoryEntry(request.commandId, request.clientId, request.entityId, null, null) { Plan = changes });
            if (history.Count > MaximumUndoHistory) history.RemoveAt(0);
            return Accept(request, null);
        }

        private CommandResult UndoPlan(EditCommand request, PlanHistory plan)
        {
            foreach (string id in plan.Affected)
                if (entities.TryGetValue(id, out SceneEntity item) && !string.IsNullOrEmpty(item.craft?.owner) && item.craft.owner != request.clientId)
                    return Reject(request, "请等另一位参与者暂停工坊后再撤销。");
            var restored = new List<SceneEntity>();
            foreach (SceneEntity original in plan.Before)
            {
                int version = entities.TryGetValue(original.entityId, out SceneEntity item) ? item.entityVersion : original.entityVersion;
                if (version == int.MaxValue) return Reject(request, "物件版本过高，请保存并重载。");
                SceneEntity previous = original.Clone();
                if (previous.craft != null) previous.craft.owner = null;
                previous.entityVersion = version + 1;
                restored.Add(previous);
            }
            string error = CommitPlan(plan, restored, true);
            if (error != null) return Reject(request, error);
            history.RemoveAt(history.Count - 1);
            return Accept(request, null);
        }

        private string CommitPlan(PlanHistory changes, List<SceneEntity> updated, bool undo)
        {
            // Stage a complete candidate. A road, its shops and new tiles share a single revision.
            SpaceDocument candidate = document.Clone();
            var affected = new HashSet<string>(changes.Affected, StringComparer.Ordinal);
            var touched = new HashSet<long>(changes.Added);
            foreach (string id in changes.Affected)
                if (entities.TryGetValue(id, out SceneEntity prior)) touched.Add(WorldMap.Key(prior.transform.positionMeters));
            candidate.entities.RemoveAll(item => affected.Contains(item.entityId));
            if (undo) candidate.tiles?.RemoveAll(tile => changes.Added.Contains(WorldMap.Key(tile.x, tile.z)));
            else foreach (long key in changes.Added) candidate.tiles.Add(new WorldTile { x = (int)(key >> 32), z = unchecked((int)key) });
            candidate.entities.AddRange(updated);
            SpaceRules nextRules = baseRules.ForDocument(candidate);
            if (candidate.entities.Count > nextRules.EntityLimit) return "作品物件数量已达上限。";
            foreach (SceneEntity item in candidate.entities)
            {
                if (!catalog.TryGet(item.assetId, out AssetDefinition asset)) return "方案依赖的模型已不可用。";
                string reason = nextRules.ValidateTransform(asset, item.transform, candidate.entities, item.entityId);
                if (reason != null) return reason;
                if (!affected.Contains(item.entityId)) continue;
                item.transform = CanonicalTransform(item.transform);
                touched.Add(WorldMap.Key(item.transform.positionMeters));
            }
            foreach (PositionMeters feet in visitorPositions.Values)
                if (VisitorSafety.ValidateStandingPosition(catalog, candidate.entities, feet, candidate) != null)
                    return "方案会阻挡游客或撤去脚下地块，请先移开。";
            if (WorldMap.IsOpen(candidate)) foreach (WorldTile tile in candidate.tiles)
                if (touched.Contains(WorldMap.Key(tile.x, tile.z)))
                {
                    tile.revision++;
                    tile.contentHash = null;
                }
            candidate.revision++;
            document = candidate;
            rules = nextRules;
            entities.Clear();
            foreach (SceneEntity entity in document.entities)
            {
                entities.Add(entity.entityId, entity);
                usedEntityIds.Add(entity.entityId);
            }
            return null;
        }

        private static bool PlansEqual(StreetPlan first, StreetPlan second)
        {
            if (first == null || second == null) return first == second;
            if (first.remove != second.remove || first.edits.Count != second.edits.Count || first.additions.Count != second.additions.Count ||
                first.copySources.Count != second.copySources.Count)
                return false;
            for (int i = 0; i < first.copySources.Count; ++i)
                if (first.copySources[i] != second.copySources[i]) return false;
            for (int i = 0; i < first.edits.Count; ++i)
            {
                SceneEntity a = first.edits[i], b = second.edits[i];
                if (a == null || b == null)
                {
                    if (a != b) return false;
                    continue;
                }
                if (a.entityId != b.entityId || a.assetId != b.assetId || a.entityVersion != b.entityVersion ||
                    a.groupId != b.groupId || !TransformsEqual(a.transform, b.transform) || !Workshop.Same(a.craft, b.craft)) return false;
            }
            for (int i = 0; i < first.additions.Count; ++i)
                if (first.additions[i]?.x != second.additions[i]?.x || first.additions[i]?.z != second.additions[i]?.z) return false;
            return true;
        }
    }
}
