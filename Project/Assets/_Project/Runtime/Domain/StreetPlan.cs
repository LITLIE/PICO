using System;
using System.Collections.Generic;

namespace Jiangnan.Domain
{
    // A version of zero requests creation. Existing members carry their observed version.
    [Serializable]
    public sealed class StreetPlan
    {
        public const int MaxChanges = 256;
        public const int MaxTiles = 256;
        public const float SectionLength = 8f;
        public List<SceneEntity> edits = new List<SceneEntity>();
        public List<string> copySources = new List<string>();
        public List<WorldTile> additions = new List<WorldTile>();
        public bool remove;

        public StreetPlan Clone() => new StreetPlan
        {
            edits = edits?.ConvertAll(entity => entity?.Clone()),
            copySources = copySources == null ? new List<string>() : new List<string>(copySources),
            additions = additions?.ConvertAll(tile => tile?.Clone()), remove = remove
        };

        public SceneEntity Place(string asset, float x, float z, float yaw = 0, string group = null, float scale = 1)
        {
            var entity = new SceneEntity
            {
                entityId = NewId(), assetId = asset, groupId = group, craft = Workshop.Default(asset),
                transform = new EntityTransform
                {
                    positionMeters = new PositionMeters(x, 0, z),
                    yawDegrees = GardenSpaceMapper.NormalizeYaw(yaw), uniformScale = scale
                }
            };
            edits.Add(entity);
            return entity;
        }

        public void Road(PositionMeters start, PositionMeters end, float width, string asset,
            string lining = null, float spacing = 8, int side = 0, string group = null)
        {
            float dx = end.x - start.x, dz = end.z - start.z;
            float length = (float)Math.Sqrt(dx * dx + dz * dz);
            if (!(length >= .5f && length <= MaxChanges * SectionLength) || !(width >= 2 && width <= 8) ||
                !StreetKit.IsRoad(asset) || !(spacing >= 1 && spacing <= 100))
                throw new ArgumentException("街道长度需在 0.5 至 2048 米，宽度 2 至 8 米，间距 1 至 100 米。");
            float yaw = (float)(Math.Atan2(dx, dz) * 180 / Math.PI);
            int sections = (int)Math.Ceiling(length / SectionLength);
            if (group == null) group = NewId();
            for (int i = 0; i < sections; ++i)
            {
                float t = (i + .5f) / sections;
                SceneEntity piece = Place(asset, start.x + t * dx, start.z + t * dz, yaw, group, width / StreetKit.RoadUnit);
                piece.transform.roadLength = length / sections;
            }
            if (string.IsNullOrEmpty(lining)) return;
            if (!EditorAssetLibrary.TryGet(lining, out GrayboxAssetSpec spec)) throw new ArgumentException("请重新选择沿街模型。");
            float offset = (width + spec.DepthMeters) / 2 + .65f;
            float pitch = Math.Max(spec.WidthMeters + .2f, spacing);
            int count = (int)Math.Floor(length / pitch);
            if (count < 1) throw new ArgumentException("道路短于沿街间距，请延长道路或调小间距。");
            if (edits.Count + count * (side == 0 ? 2 : 1) > MaxChanges) throw new ArgumentException("请分段建造，每批最多 256 件。");
            for (int i = 0; i < count; ++i)
            {
                float t = .5f + (i - (count - 1) * .5f) * pitch / length;
                for (int sign = -1; sign <= 1; sign += 2)
                {
                    if (side != 0 && side != sign) continue;
                    Place(lining, start.x + t * dx + dz / length * offset * sign,
                        start.z + t * dz - dx / length * offset * sign, yaw + 90 * sign, group);
                }
            }
        }

        public static PositionMeters Snap(SpaceDocument world, PositionMeters point, out bool snapped)
        {
            PositionMeters best = point;
            double distance = 1.25 * 1.25;
            snapped = false;
            foreach (SceneEntity entity in world.entities)
            {
                if (!StreetKit.IsRoad(entity.assetId) && entity.assetId != StreetKit.Crossing) continue;
                EntityTransform pose = entity.transform;
                double angle = pose.yawDegrees * Math.PI / 180;
                double ux = Math.Sin(angle), uz = Math.Cos(angle);
                double half = entity.assetId == StreetKit.Crossing ? 0 : pose.DepthScale * StreetKit.RoadUnit / 2;
                double dx = point.x - pose.positionMeters.x, dz = point.z - pose.positionMeters.z;
                double t = Math.Min(half, Math.Max(-half, ux * dx + uz * dz));
                if (half - Math.Abs(t) < .6) t = t < 0 ? -half : half;
                double d = (dx - t * ux) * (dx - t * ux) + (dz - t * uz) * (dz - t * uz);
                if (d >= distance) continue;
                distance = d;
                best = new PositionMeters(pose.positionMeters.x + (float)(t * ux), 0, pose.positionMeters.z + (float)(t * uz));
                snapped = true;
            }
            return best;
        }

        public void AddIntersections(SpaceDocument world)
        {
            var junctions = new List<PositionMeters>();
            foreach (SceneEntity existing in world.entities)
                if (existing.assetId == StreetKit.Crossing) junctions.Add(existing.transform.positionMeters);
            int count = edits.Count;
            for (int i = 0; i < count; i++)
            {
                SceneEntity road = edits[i];
                if (!StreetKit.IsRoad(road.assetId)) continue;
                EntityTransform a = road.transform;
                double radians = a.yawDegrees * Math.PI / 180;
                double ax = Math.Sin(radians), az = Math.Cos(radians);
                foreach (SceneEntity existing in world.entities)
                {
                    if (!StreetKit.IsRoad(existing.assetId)) continue;
                    EntityTransform b = existing.transform;
                    double angle = b.yawDegrees * Math.PI / 180;
                    double bx = Math.Sin(angle), bz = Math.Cos(angle);
                    double determinant = ax * bz - az * bx;
                    if (Math.Abs(determinant) < .25) continue;
                    double dx = b.positionMeters.x - a.positionMeters.x, dz = b.positionMeters.z - a.positionMeters.z;
                    double t = (dx * bz - dz * bx) / determinant, u = (dx * az - dz * ax) / determinant;
                    if (Math.Abs(t) > a.DepthScale * StreetKit.RoadUnit / 2 + .01 ||
                        Math.Abs(u) > b.DepthScale * StreetKit.RoadUnit / 2 + .01) continue;
                    float x = a.positionMeters.x + (float)(t * ax), z = a.positionMeters.z + (float)(t * az);
                    if (junctions.Exists(p => Math.Abs(p.x - x) < 1 && Math.Abs(p.z - z) < 1)) continue;
                    junctions.Add(new PositionMeters(x, 0, z));
                    float width = Math.Max(a.uniformScale, b.uniformScale) * StreetKit.RoadUnit;
                    bool city = road.assetId == StreetKit.Avenue || existing.assetId == StreetKit.Avenue;
                    Place(city ? StreetKit.Crossing : StreetKit.Square, x, z, a.yawDegrees, road.groupId,
                        city ? Math.Max(.5f, width / 6) : Math.Max(.4f, width / 10));
                    if (edits.Count > MaxChanges) throw new ArgumentException("交叉口过多，请分段建造。");
                }
            }
        }

        public static StreetPlan Transform(IList<SceneEntity> members, PositionMeters pivot, PositionMeters destination,
            float degrees, bool copy, bool ungroup = false)
        {
            var result = new StreetPlan();
            string group = ungroup ? null : NewId();
            double angle = degrees * Math.PI / 180;
            float sine = (float)Math.Sin(angle), cosine = (float)Math.Cos(angle);
            foreach (SceneEntity source in members)
            {
                SceneEntity item = source.Clone();
                if (copy)
                {
                    result.copySources.Add(source.entityId);
                    item.entityId = NewId();
                    item.entityVersion = 0;
                    if (item.craft != null) item.craft.owner = null;
                }
                item.groupId = group;
                PositionMeters p = item.transform.positionMeters;
                float dx = p.x - pivot.x, dz = p.z - pivot.z;
                item.transform.positionMeters = new PositionMeters(destination.x + dx * cosine + dz * sine,
                    p.y, destination.z + dz * cosine - dx * sine);
                item.transform.yawDegrees = GardenSpaceMapper.NormalizeYaw(item.transform.yawDegrees + degrees);
                result.edits.Add(item);
            }
            return result;
        }

        public string PrepareTiles(SpaceDocument world)
        {
            additions.Clear();
            if (!WorldMap.IsOpen(world) || edits.Count == 0) return "请在扩建世界选择物件。";
            if (edits.Count > MaxChanges) return "请分段建造，每批最多 256 件。";
            var seen = new HashSet<long>();
            foreach (SceneEntity item in edits)
            {
                if (!EditorAssetLibrary.Catalog.TryGet(item.assetId, out AssetDefinition asset)) return "沿街模型未加载。";
                EntityTransform pose = item.transform;
                double angle = pose.yawDegrees * Math.PI / 180;
                double sine = Math.Abs(Math.Sin(angle)), cosine = Math.Abs(Math.Cos(angle));
                double dx = asset.HalfWidthMeters * pose.uniformScale, dz = asset.HalfDepthMeters * pose.DepthScale;
                double width = dx * cosine + dz * sine - .000001, depth = dz * cosine + dx * sine - .000001;
                PositionMeters p = pose.positionMeters;
                if (!(Math.Abs(p.x) + width < (int.MaxValue - 2d) * WorldMap.TileSize &&
                    Math.Abs(p.z) + depth < (int.MaxValue - 2d) * WorldMap.TileSize)) return "坐标超出地块范围。";
                for (int x = WorldMap.TileAt(p.x - width); x <= WorldMap.TileAt(p.x + width); x++)
                    for (int z = WorldMap.TileAt(p.z - depth); z <= WorldMap.TileAt(p.z + depth); z++)
                        if (world.Tile(x, z) == null && seen.Add(WorldMap.Key(x, z)))
                        {
                            additions.Add(new WorldTile { x = x, z = z });
                            if (additions.Count > MaxTiles) return "单批扩建最多 256 块，请分段铺设。";
                        }
            }
            return CheckTiles(world, additions);
        }

        internal static string CheckTiles(SpaceDocument world, List<WorldTile> tiles)
        {
            if (tiles == null || tiles.Count > MaxTiles) return "铺地清单无效。";
            if (tiles.Count == 0) return null;
            var remaining = new HashSet<long>();
            var frontier = new Queue<WorldTile>();
            foreach (WorldTile tile in tiles)
            {
                if (tile == null || tile.x == int.MinValue || tile.x == int.MaxValue || tile.z == int.MinValue ||
                    tile.z == int.MaxValue || world.Tile(tile.x, tile.z) != null || !remaining.Add(WorldMap.Key(tile.x, tile.z)))
                    return "地块清单已变化，请重新预览。";
                if (WorldMap.CanExtend(world, tile.x, tile.z)) frontier.Enqueue(tile);
            }
            while (frontier.Count > 0)
            {
                WorldTile tile = frontier.Dequeue();
                if (!remaining.Remove(WorldMap.Key(tile.x, tile.z))) continue;
                foreach (WorldTile next in tiles)
                    if (Math.Abs((long)tile.x - next.x) + Math.Abs((long)tile.z - next.z) == 1) frontier.Enqueue(next);
            }
            return remaining.Count == 0 ? null : "新增地块须与已铺地面连通，请先延伸道路。";
        }

        private static string NewId() => Guid.NewGuid().ToString("N");
    }
}
