using System;
using System.Collections.Generic;

namespace Jiangnan.Domain
{
    [Flags]
    public enum PlacementSurfaceMask
    {
        None = 0,
        Ground = 1,
        Stone = 2,
        Timber = 4,
        Masonry = 8,
        Roof = 16,
        Water = 32
    }

    public sealed class AssetDefinition
    {
        public string AssetId { get; }
        public float HalfWidthMeters { get; }
        public float HalfDepthMeters { get; }
        public float HeightMeters { get; }
        public float MinimumScale { get; }
        public float MaximumScale { get; }
        public PlacementSurfaceMask AllowedSupportSurfaces { get; }
        public PlacementSurfaceMask TopSupportSurface { get; }
        public bool BlocksGroundTraversal { get; }

        public AssetDefinition(string assetId, float halfWidthMeters, float halfDepthMeters, float minimumScale, float maximumScale)
            : this(assetId, halfWidthMeters, halfDepthMeters, 1f, minimumScale, maximumScale,
                PlacementSurfaceMask.Ground, PlacementSurfaceMask.None)
        {
        }

        public AssetDefinition(string assetId, float halfWidthMeters, float halfDepthMeters, float heightMeters,
            float minimumScale, float maximumScale, PlacementSurfaceMask allowedSupportSurfaces = PlacementSurfaceMask.Ground,
            PlacementSurfaceMask topSupportSurface = PlacementSurfaceMask.None, bool blocksGroundTraversal = true)
        {
            if (string.IsNullOrWhiteSpace(assetId) || assetId.Length > 128 ||
                !IsPositiveFinite(halfWidthMeters) || !IsPositiveFinite(halfDepthMeters) ||
                !IsPositiveFinite(heightMeters) ||
                !IsPositiveFinite(minimumScale) || !IsPositiveFinite(maximumScale) || maximumScale < minimumScale)
            {
                throw new ArgumentException("Asset dimensions and uniform scale range must be finite and positive.");
            }
            const PlacementSurfaceMask knownSurfaces = PlacementSurfaceMask.Ground | PlacementSurfaceMask.Stone |
                PlacementSurfaceMask.Timber | PlacementSurfaceMask.Masonry | PlacementSurfaceMask.Roof | PlacementSurfaceMask.Water;
            if (allowedSupportSurfaces == PlacementSurfaceMask.None || (allowedSupportSurfaces & ~knownSurfaces) != 0 ||
                (topSupportSurface & ~knownSurfaces) != 0 ||
                (topSupportSurface != PlacementSurfaceMask.None &&
                    (((int)topSupportSurface & ((int)topSupportSurface - 1)) != 0)))
            {
                throw new ArgumentException("Asset support surfaces must use declared non-empty placement categories.");
            }

            AssetId = assetId;
            HalfWidthMeters = halfWidthMeters;
            HalfDepthMeters = halfDepthMeters;
            HeightMeters = heightMeters;
            MinimumScale = minimumScale;
            MaximumScale = maximumScale;
            AllowedSupportSurfaces = allowedSupportSurfaces;
            TopSupportSurface = topSupportSurface;
            BlocksGroundTraversal = blocksGroundTraversal;
        }

        internal static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsPositiveFinite(float value)
        {
            return IsFinite(value) && value > 0f;
        }
    }

    public sealed class AssetCatalog
    {
        private readonly Dictionary<string, AssetDefinition> definitions = new Dictionary<string, AssetDefinition>(StringComparer.Ordinal);

        public string Version { get; }

        public AssetCatalog(string version, IEnumerable<AssetDefinition> assets)
        {
            if (string.IsNullOrWhiteSpace(version) || assets == null)
            {
                throw new ArgumentException("Catalog version and assets are required.");
            }

            Version = version;
            foreach (AssetDefinition definition in assets)
            {
                if (definition == null || definitions.ContainsKey(definition.AssetId))
                {
                    throw new ArgumentException("Asset IDs must be unique and definitions cannot be null.");
                }

                definitions.Add(definition.AssetId, definition);
            }
        }

        public bool TryGet(string assetId, out AssetDefinition definition)
        {
            if (assetId == null)
            {
                definition = null;
                return false;
            }

            return definitions.TryGetValue(assetId, out definition);
        }

        internal void AddModel(AssetDefinition definition) => definitions.Add(definition.AssetId, definition);
        internal void RemoveModel(string id) => definitions.Remove(id);
    }

    public sealed class SpaceRules
    {
        private const double BoundaryToleranceMeters = 0.000001;
        private const double SupportToleranceMeters = 0.005;
        private readonly AssetCatalog catalog;
        private readonly SpaceDocument world;
        private readonly SpaceRules courtyardRules;
        public float MinimumX { get; }
        public float MaximumX { get; }
        public float MinimumZ { get; }
        public float MaximumZ { get; }
        public int EntityLimit { get; }

        public SpaceRules(float minimumX, float maximumX, float minimumZ, float maximumZ, int entityLimit, AssetCatalog catalog = null,
            SpaceDocument world = null, SpaceRules courtyardRules = null)
        {
            if (!AssetDefinition.IsFinite(minimumX) || !AssetDefinition.IsFinite(maximumX) ||
                !AssetDefinition.IsFinite(minimumZ) || !AssetDefinition.IsFinite(maximumZ) ||
                minimumX >= maximumX || minimumZ >= maximumZ || entityLimit < 1)
            {
                throw new ArgumentException("Valid space bounds and a positive object limit are required.");
            }

            MinimumX = minimumX;
            MaximumX = maximumX;
            MinimumZ = minimumZ;
            MaximumZ = maximumZ;
            EntityLimit = entityLimit;
            this.catalog = catalog;
            this.world = world;
            this.courtyardRules = courtyardRules ?? this;
        }

        public SpaceRules ForDocument(SpaceDocument document) => WorldMap.IsOpen(document)
            ? new SpaceRules(-float.MaxValue, float.MaxValue, -float.MaxValue, float.MaxValue, int.MaxValue, catalog, document, courtyardRules)
            : courtyardRules;

        public string ValidateTransform(AssetDefinition asset, EntityTransform transform)
        {
            return ValidateTransform(asset, transform, null, null);
        }

        public string ValidateTransform(AssetDefinition asset, EntityTransform transform, IEnumerable<SceneEntity> existingEntities,
            string ignoredEntityId)
        {
            if (asset == null || transform == null)
            {
                return "Asset and transform are required.";
            }

            PositionMeters position = transform.positionMeters;
            if (!AssetDefinition.IsFinite(position.x) || !AssetDefinition.IsFinite(position.y) ||
                !AssetDefinition.IsFinite(position.z) || !AssetDefinition.IsFinite(transform.yawDegrees) ||
                !AssetDefinition.IsFinite(transform.uniformScale))
            {
                return "Position, yaw, and scale must be finite numbers.";
            }

            if (position.y < -BoundaryToleranceMeters)
            {
                return "An object cannot be placed below the ground plane.";
            }

            if (transform.uniformScale < asset.MinimumScale || transform.uniformScale > asset.MaximumScale)
            {
                return "Uniform scale is outside this asset's allowed range.";
            }
            if (transform.roadLength != 0 && (!StreetKit.IsRoad(asset.AssetId) ||
                !(transform.roadLength >= 0.5f && transform.roadLength <= StreetPlan.SectionLength)))
                return "道路段长度超出范围。";

            float normalizedYaw = transform.yawDegrees % 360f;
            double angle = normalizedYaw * (Math.PI / 180.0);
            double cosine = Math.Abs(Math.Cos(angle));
            double sine = Math.Abs(Math.Sin(angle));
            double width = transform.uniformScale * asset.HalfWidthMeters * cosine + transform.DepthScale * asset.HalfDepthMeters * sine;
            double depth = transform.uniformScale * asset.HalfWidthMeters * sine + transform.DepthScale * asset.HalfDepthMeters * cosine;
            if (world != null && !WorldMap.Covers(world, position, width, depth)) return "物件跨入未铺设的地块，请先扩建。";
            if (position.x - width < MinimumX - BoundaryToleranceMeters || position.x + width > MaximumX + BoundaryToleranceMeters ||
                position.z - depth < MinimumZ - BoundaryToleranceMeters || position.z + depth > MaximumZ + BoundaryToleranceMeters)
            {
                return "The complete object footprint must stay within the space boundary.";
            }

            PlacementFootprint candidate = CreateFootprint(asset, transform);
            bool supported = Math.Abs(position.y) <= SupportToleranceMeters &&
                (asset.AllowedSupportSurfaces & PlacementSurfaceMask.Ground) != 0;
            if (existingEntities != null)
            {
                if (catalog == null)
                {
                    return "An asset catalog is required to validate object occupancy.";
                }
                if (supported) return null;

                foreach (SceneEntity entity in existingEntities)
                {
                    if (entity == null || entity.transform == null || entity.entityId == ignoredEntityId ||
                        !AssetDefinition.IsFinite(entity.transform.positionMeters.x) ||
                        !AssetDefinition.IsFinite(entity.transform.positionMeters.y) ||
                        !AssetDefinition.IsFinite(entity.transform.positionMeters.z) ||
                        !AssetDefinition.IsFinite(entity.transform.yawDegrees) ||
                        !AssetDefinition.IsFinite(entity.transform.uniformScale) || entity.transform.uniformScale <= 0f ||
                        !catalog.TryGet(entity.assetId, out AssetDefinition otherAsset))
                    {
                        continue;
                    }

                    PlacementFootprint other = CreateFootprint(otherAsset, entity.transform);
                    double candidateBottom = position.y;
                    double otherTop = entity.transform.positionMeters.y + otherAsset.HeightMeters * entity.transform.uniformScale;
                    if (Math.Abs(otherTop - candidateBottom) <= SupportToleranceMeters &&
                        (asset.AllowedSupportSurfaces & otherAsset.TopSupportSurface) != 0 &&
                        FootprintContains(other, candidate))
                    {
                        return null;
                    }
                }
            }

            if (!supported)
            {
                return "The object must rest on ground or a declared support surface.";
            }

            return null;
        }

        public string GetOverlapWarning(AssetDefinition asset, EntityTransform transform, IEnumerable<SceneEntity> existingEntities,
            string ignoredEntityId = null)
        {
            if (asset == null || transform == null || existingEntities == null || catalog == null ||
                !AssetDefinition.IsFinite(transform.uniformScale) || transform.uniformScale <= 0f ||
                !AssetDefinition.IsFinite(transform.yawDegrees) ||
                !AssetDefinition.IsFinite(transform.positionMeters.x) || !AssetDefinition.IsFinite(transform.positionMeters.y) ||
                !AssetDefinition.IsFinite(transform.positionMeters.z))
            {
                return null;
            }

            PlacementFootprint candidate = CreateFootprint(asset, transform);
            foreach (SceneEntity entity in existingEntities)
            {
                if (entity == null || entity.entityId == ignoredEntityId || entity.transform == null ||
                    !AssetDefinition.IsFinite(entity.transform.positionMeters.x) ||
                    !AssetDefinition.IsFinite(entity.transform.positionMeters.y) ||
                    !AssetDefinition.IsFinite(entity.transform.positionMeters.z) ||
                    !AssetDefinition.IsFinite(entity.transform.yawDegrees) ||
                    !AssetDefinition.IsFinite(entity.transform.uniformScale) || entity.transform.uniformScale <= 0f ||
                    string.IsNullOrEmpty(entity.entityId) || !catalog.TryGet(entity.assetId, out AssetDefinition otherAsset))
                {
                    continue;
                }

                double candidateBottom = transform.positionMeters.y;
                double candidateTop = candidateBottom + asset.HeightMeters * transform.uniformScale;
                double otherBottom = entity.transform.positionMeters.y;
                double otherTop = otherBottom + otherAsset.HeightMeters * entity.transform.uniformScale;
                if (StreetKit.IsRoad(otherAsset.AssetId) || otherAsset.AssetId == StreetKit.Square ||
                    otherAsset.AssetId == StreetKit.Crossing || StreetKit.IsPin(otherAsset.AssetId)) continue;
                if (StreetKit.HasInterior(otherAsset.AssetId) && Workshop.Kind(asset.AssetId) != 0) continue;
                if (candidateBottom < otherTop - BoundaryToleranceMeters && candidateTop > otherBottom + BoundaryToleranceMeters &&
                    FootprintsOverlap(candidate, CreateFootprint(otherAsset, entity.transform)))
                {
                    return "与物件 " + entity.entityId.Substring(0, Math.Min(8, entity.entityId.Length)) + " 的外框重叠，可检查位置后继续。";
                }
            }

            return null;
        }

        public bool HasSupportedObjects(AssetDefinition supportAsset, EntityTransform supportTransform,
            IEnumerable<SceneEntity> existingEntities, string supportEntityId)
        {
            if (supportAsset == null || supportTransform == null || existingEntities == null || catalog == null ||
                supportAsset.TopSupportSurface == PlacementSurfaceMask.None ||
                !AssetDefinition.IsFinite(supportTransform.uniformScale) || supportTransform.uniformScale <= 0f)
            {
                return false;
            }

            double supportTop = supportTransform.positionMeters.y + supportAsset.HeightMeters * supportTransform.uniformScale;
            PlacementFootprint support = CreateFootprint(supportAsset, supportTransform);
            foreach (SceneEntity entity in existingEntities)
            {
                if (entity == null || entity.entityId == supportEntityId || entity.transform == null ||
                    !catalog.TryGet(entity.assetId, out AssetDefinition dependentAsset) ||
                    (dependentAsset.AllowedSupportSurfaces & supportAsset.TopSupportSurface) == 0)
                {
                    continue;
                }

                double dependentBottom = entity.transform.positionMeters.y;
                if (Math.Abs(dependentBottom - supportTop) > SupportToleranceMeters) continue;
                if (FootprintContains(support, CreateFootprint(dependentAsset, entity.transform))) return true;
            }

            return false;
        }

        private PlacementFootprint CreateFootprint(AssetDefinition asset, EntityTransform transform)
        {
            double yaw = (transform.yawDegrees % 360f) * (Math.PI / 180.0);
            double cosine = Math.Cos(yaw);
            double sine = Math.Sin(yaw);
            return new PlacementFootprint(transform.positionMeters.x, transform.positionMeters.z,
                asset.HalfWidthMeters * transform.uniformScale, asset.HalfDepthMeters * transform.DepthScale,
                cosine, sine);
        }

        private static bool FootprintsOverlap(PlacementFootprint first, PlacementFootprint second)
        {
            return !Separated(first, second, first.RightX, first.RightZ) &&
                !Separated(first, second, first.ForwardX, first.ForwardZ) &&
                !Separated(first, second, second.RightX, second.RightZ) &&
                !Separated(first, second, second.ForwardX, second.ForwardZ);
        }

        private static bool Separated(PlacementFootprint first, PlacementFootprint second, double axisX, double axisZ)
        {
            double centerDistance = Math.Abs((second.CenterX - first.CenterX) * axisX + (second.CenterZ - first.CenterZ) * axisZ);
            double firstRadius = first.HalfWidth * Math.Abs(axisX * first.RightX + axisZ * first.RightZ) +
                first.HalfDepth * Math.Abs(axisX * first.ForwardX + axisZ * first.ForwardZ);
            double secondRadius = second.HalfWidth * Math.Abs(axisX * second.RightX + axisZ * second.RightZ) +
                second.HalfDepth * Math.Abs(axisX * second.ForwardX + axisZ * second.ForwardZ);
            return centerDistance >= firstRadius + secondRadius - BoundaryToleranceMeters;
        }

        private static bool FootprintContains(PlacementFootprint container, PlacementFootprint contained)
        {
            for (int horizontalSign = -1; horizontalSign <= 1; horizontalSign += 2)
            {
                for (int depthSign = -1; depthSign <= 1; depthSign += 2)
                {
                    double cornerX = contained.CenterX + horizontalSign * contained.HalfWidth * contained.RightX +
                        depthSign * contained.HalfDepth * contained.ForwardX;
                    double cornerZ = contained.CenterZ + horizontalSign * contained.HalfWidth * contained.RightZ +
                        depthSign * contained.HalfDepth * contained.ForwardZ;
                    double localX = (cornerX - container.CenterX) * container.RightX + (cornerZ - container.CenterZ) * container.RightZ;
                    double localZ = (cornerX - container.CenterX) * container.ForwardX + (cornerZ - container.CenterZ) * container.ForwardZ;
                    if (Math.Abs(localX) > container.HalfWidth + SupportToleranceMeters ||
                        Math.Abs(localZ) > container.HalfDepth + SupportToleranceMeters)
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        private readonly struct PlacementFootprint
        {
            public PlacementFootprint(double centerX, double centerZ, double halfWidth, double halfDepth, double cosine, double sine)
            {
                CenterX = centerX;
                CenterZ = centerZ;
                HalfWidth = halfWidth;
                HalfDepth = halfDepth;
                RightX = cosine;
                RightZ = sine;
                ForwardX = -sine;
                ForwardZ = cosine;
            }

            public double CenterX { get; }
            public double CenterZ { get; }
            public double HalfWidth { get; }
            public double HalfDepth { get; }
            public double RightX { get; }
            public double RightZ { get; }
            public double ForwardX { get; }
            public double ForwardZ { get; }
        }
    }
}
