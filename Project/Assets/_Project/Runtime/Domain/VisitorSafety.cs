using System;
using System.Collections.Generic;

namespace Jiangnan.Domain
{
    public static class VisitorSafety
    {
        public const float BodyRadiusMeters = 0.3f;
        public const float BodyHeightMeters = 1.9f;
        public const float MaximumFloorCoordinateMeters = 5.45f;

        public static string ValidateFloorPosition(PositionMeters floorPosition, SpaceDocument world = null)
        {
            if (!AssetDefinition.IsFinite(floorPosition.x) || !AssetDefinition.IsFinite(floorPosition.y) ||
                !AssetDefinition.IsFinite(floorPosition.z) || Math.Abs(floorPosition.y) > 0.005f)
                return "Visitor feet must use finite ground-plane coordinates.";
            if (WorldMap.IsOpen(world)) return WorldMap.Covers(world, floorPosition, BodyRadiusMeters, BodyRadiusMeters)
                ? null : "落点超出已铺地块。";
            if (Math.Abs(floorPosition.x) > MaximumFloorCoordinateMeters ||
                Math.Abs(floorPosition.z) > MaximumFloorCoordinateMeters)
                return "Visitor standing volume must stay inside the courtyard boundary.";
            return null;
        }

        public static string ValidateStandingPosition(AssetCatalog catalog, IEnumerable<SceneEntity> entities,
            PositionMeters floorPosition, SpaceDocument world = null)
        {
            string error = ValidateFloorPosition(floorPosition, world);
            if (error != null) return error;
            if (catalog == null || entities == null) return "Current assets and committed entities are required for visitor safety.";
            foreach (SceneEntity entity in entities)
            {
                if (entity == null || entity.transform == null || !catalog.TryGet(entity.assetId, out AssetDefinition asset))
                    return "An unknown or invalid committed object prevents safe entry.";
                error = ValidatePlacement(catalog, entities, asset, entity.transform, floorPosition, world);
                if (error != null) return error;
            }
            return null;
        }

        public static string ValidatePlacement(AssetCatalog catalog, IEnumerable<SceneEntity> entities,
            AssetDefinition asset, EntityTransform transform, PositionMeters floorPosition, SpaceDocument world = null)
        {
            string error = ValidateFloorPosition(floorPosition, world);
            if (error != null) return error;
            if (catalog == null || entities == null || asset == null || transform == null ||
                !AssetDefinition.IsFinite(transform.positionMeters.x) || !AssetDefinition.IsFinite(transform.positionMeters.y) ||
                !AssetDefinition.IsFinite(transform.positionMeters.z) || !AssetDefinition.IsFinite(transform.yawDegrees) ||
                !AssetDefinition.IsFinite(transform.uniformScale) || transform.uniformScale <= 0f)
                return "A valid asset and transform are required for visitor safety.";
            if (!asset.BlocksGroundTraversal) return null;
            return GardenTraversal.IntersectsStandingBody(asset, transform, floorPosition)
                ? "The committed object footprint would intersect a visitor's protected standing volume."
                : null;
        }
    }
}
