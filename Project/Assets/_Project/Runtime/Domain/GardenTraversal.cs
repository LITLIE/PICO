using System;
using System.Collections.Generic;

namespace Jiangnan.Domain
{
    // Meter-space walking proxies. Selection and visibility intentionally use their own geometry.
    public struct TraversalBox
    {
        public PositionMeters Center;
        public PositionMeters Size;
        public TraversalBox(float x, float y, float z, float width, float height, float depth)
        {
            Center = new PositionMeters(x, y, z);
            Size = new PositionMeters(width, height, depth);
        }
    }

    public static class GardenTraversal
    {
        private static readonly Dictionary<AssetDefinition, IReadOnlyList<TraversalBox>> Cache =
            new Dictionary<AssetDefinition, IReadOnlyList<TraversalBox>>();

        public static IReadOnlyList<TraversalBox> LocalBoxes(AssetDefinition asset)
        {
            if (Cache.TryGetValue(asset, out IReadOnlyList<TraversalBox> value)) return value;
            List<TraversalBox> boxes = new List<TraversalBox>();
            float width = asset.HalfWidthMeters * 2f;
            float depth = asset.HalfDepthMeters * 2f;
            float height = asset.HeightMeters;
            if (asset.BlocksGroundTraversal)
            {
                if (StreetKit.HasInterior(asset.AssetId)) StreetKit.AddShopWalls(boxes);
                else if (asset.AssetId == StreetKit.Gate)
                {
                    for (int side = -1; side <= 1; side += 2)
                        foreach (float column in new[] { 2.65f, 4.15f })
                            boxes.Add(new TraversalBox(column * side, 2, 0, .65f, 4, .88f));
                    boxes.Add(new TraversalBox(0, 5.25f, 0, width, 3.5f, depth));
                }
                else if (asset.AssetId == StreetKit.Lamp || asset.AssetId == StreetKit.Tree)
                {
                    float size = asset.AssetId == StreetKit.Tree ? 1.15f : .45f;
                    boxes.Add(new TraversalBox(0, height / 2, 0, size, height, size));
                }
                else if (asset.AssetId == "builtin.yard.gazebo")
                {
                    // Four posts match the authored pavilion, leaving its interior accessible.
                    for (int x = -1; x <= 1; x += 2)
                        for (int z = -1; z <= 1; z += 2)
                            boxes.Add(new TraversalBox(x * width * 0.34f, height * 0.43f,
                                z * depth * 0.34f, width * 0.1f, height * 0.86f, depth * 0.1f));
                    boxes.Add(new TraversalBox(0f, height * 0.92f, 0f, width, height * 0.16f, depth));
                }
                else if (asset.AssetId == "builtin.yard.pine" || asset.AssetId == "builtin.yard.plum")
                {
                    // Protect the bent trunk and low branches without turning the entire crown into a wall.
                    boxes.Add(new TraversalBox(0f, 0.75f, 0f, 0.72f, 1.5f, 0.6f));
                    boxes.Add(new TraversalBox(0f, 1.75f, 0f, 1.45f, 0.65f, 1.45f));
                    const float canopyBase = 2.05f;
                    boxes.Add(new TraversalBox(0f, (canopyBase + height) * 0.5f, 0f, width, height - canopyBase, depth));
                }
                else if (asset.AssetId == "builtin.yard.moon-wall")
                {
                    // Conservative clear central corridor; upper arch remains solid to the visitor capsule.
                    float openingHalfWidth = width * 0.18f;
                    float sideWidth = width * 0.5f - openingHalfWidth;
                    boxes.Add(new TraversalBox(-(openingHalfWidth + sideWidth * 0.5f), height * 0.5f, 0f,
                        sideWidth, height, depth));
                    boxes.Add(new TraversalBox(openingHalfWidth + sideWidth * 0.5f, height * 0.5f, 0f,
                        sideWidth, height, depth));
                    boxes.Add(new TraversalBox(0f, height * 0.925f, 0f, openingHalfWidth * 2f, height * 0.15f, depth));
                }
                else boxes.Add(new TraversalBox(0f, height * 0.5f, 0f, width, height, depth));
            }
            value = boxes.AsReadOnly();
            Cache.Add(asset, value);
            return value;
        }

        public static bool IntersectsStandingBody(AssetDefinition asset, EntityTransform pose, PositionMeters feet)
        {
            double radians = pose.yawDegrees * Math.PI / 180d;
            double cosine = Math.Cos(radians);
            double sine = Math.Sin(radians);
            double offsetX = feet.x - pose.positionMeters.x;
            double offsetZ = feet.z - pose.positionMeters.z;
            double localX = (offsetX * cosine - offsetZ * sine) / pose.uniformScale;
            double localZ = (offsetX * sine + offsetZ * cosine) / pose.uniformScale;
            foreach (TraversalBox box in LocalBoxes(asset))
            {
                double bottom = pose.positionMeters.y + (box.Center.y - box.Size.y * 0.5f) * pose.uniformScale;
                double top = bottom + box.Size.y * pose.uniformScale;
                if (bottom >= feet.y + VisitorSafety.BodyHeightMeters || top <= feet.y) continue;
                double dx = Math.Max(0d, Math.Abs(localX - box.Center.x) - box.Size.x * 0.5f) * pose.uniformScale;
                double dz = Math.Max(0d, Math.Abs(localZ - box.Center.z) - box.Size.z * 0.5f) * pose.uniformScale;
                if (dx * dx + dz * dz <= VisitorSafety.BodyRadiusMeters * VisitorSafety.BodyRadiusMeters) return true;
            }
            return false;
        }

        // Bounded small steps supplement Unity's capsule sweep and protect tracked physical motion too.
        // A step is <= 2cm, far smaller than the 60cm protected body diameter.
        public static PositionMeters Slide(AssetCatalog catalog, IEnumerable<SceneEntity> entities,
            PositionMeters start, PositionMeters delta, out bool blocked, SpaceDocument world = null)
        {
            blocked = false;
            if (!AssetDefinition.IsFinite(delta.x) || !AssetDefinition.IsFinite(delta.z) ||
                Math.Abs(delta.y) > 0.0001f || Math.Abs(delta.x) > 5f || Math.Abs(delta.z) > 5f ||
                VisitorSafety.ValidateStandingPosition(catalog, entities, start, world) != null)
            {
                blocked = true;
                return start;
            }
            int steps = Math.Max(1, (int)Math.Ceiling(Math.Max(Math.Abs(delta.x), Math.Abs(delta.z)) / 0.02f));
            float dx = delta.x / steps;
            float dz = delta.z / steps;
            PositionMeters position = start;
            for (int step = 0; step < steps; step++)
            {
                PositionMeters candidate = new PositionMeters(position.x + dx, 0f, position.z + dz);
                if (VisitorSafety.ValidateStandingPosition(catalog, entities, candidate, world) == null) { position = candidate; continue; }
                blocked = true;
                candidate = new PositionMeters(position.x + dx, 0f, position.z);
                if (VisitorSafety.ValidateStandingPosition(catalog, entities, candidate, world) == null) position = candidate;
                candidate = new PositionMeters(position.x, 0f, position.z + dz);
                if (VisitorSafety.ValidateStandingPosition(catalog, entities, candidate, world) == null) position = candidate;
            }
            return position;
        }
    }
}
