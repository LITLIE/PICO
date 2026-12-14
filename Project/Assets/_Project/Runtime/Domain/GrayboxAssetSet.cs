using System.Collections.Generic;

namespace Jiangnan.Domain
{
    public sealed class GrayboxAssetSpec
    {
        public string Id { get; }
        public string DisplayName { get; }
        public float WidthMeters { get; }
        public float DepthMeters { get; }
        public float HeightMeters { get; }
        public float MinimumScale { get; }
        public float MaximumScale { get; }

        public GrayboxAssetSpec(string id, string displayName, float widthMeters, float depthMeters, float heightMeters, float minimumScale, float maximumScale)
        {
            if (string.IsNullOrWhiteSpace(id) || id.Length > 128 || string.IsNullOrWhiteSpace(displayName) ||
                !AssetDefinition.IsFinite(widthMeters) || widthMeters <= 0f ||
                !AssetDefinition.IsFinite(depthMeters) || depthMeters <= 0f ||
                !AssetDefinition.IsFinite(heightMeters) || heightMeters <= 0f ||
                !AssetDefinition.IsFinite(minimumScale) || minimumScale <= 0f ||
                !AssetDefinition.IsFinite(maximumScale) || maximumScale < minimumScale)
            {
                throw new System.ArgumentException("Asset descriptions require a stable ID, name and finite positive dimensions and scale limits.");
            }

            Id = id;
            DisplayName = displayName;
            WidthMeters = widthMeters;
            DepthMeters = depthMeters;
            HeightMeters = heightMeters;
            MinimumScale = minimumScale;
            MaximumScale = maximumScale;
        }
    }

    public static class GrayboxAssetSet
    {
        public const float PondHeightMeters = 0.15f;

        private static readonly GrayboxAssetSpec[] Specs =
        {
            new GrayboxAssetSpec("builtin.graybox.cube", "方石", 1f, 1f, 1f, 0.5f, 2f),
            new GrayboxAssetSpec("builtin.yard.wall", "实墙", 4f, 0.5f, 2.4f, 0.8f, 1.2f),
            new GrayboxAssetSpec("builtin.yard.low-wall", "矮墙", 3f, 0.6f, 0.75f, 0.8f, 1.2f),
            new GrayboxAssetSpec("builtin.yard.moon-wall", "月洞门墙", 3.6f, 0.45f, 2.7f, 0.9f, 1.1f),
            new GrayboxAssetSpec("builtin.yard.lattice-wall", "漏窗墙", 3.2f, 0.4f, 2.5f, 0.9f, 1.1f),
            new GrayboxAssetSpec("builtin.yard.gazebo", "四柱亭", 2.4f, 2.4f, 2.8f, 0.9f, 1.1f),
            new GrayboxAssetSpec("builtin.yard.rock-a", "景石甲", 1.1f, 0.8f, 0.9f, 0.75f, 1.5f),
            new GrayboxAssetSpec("builtin.yard.rock-b", "景石乙", 1.3f, 0.9f, 1.1f, 0.75f, 1.5f),
            new GrayboxAssetSpec("builtin.yard.rock-c", "景石丙", 0.9f, 0.75f, 0.7f, 0.75f, 1.5f),
            new GrayboxAssetSpec("builtin.yard.bamboo-sparse", "疏竹", 1.2f, 1.2f, 3f, 0.75f, 1.5f),
            new GrayboxAssetSpec("builtin.yard.bamboo-dense", "密竹", 1.5f, 1.4f, 3.2f, 0.75f, 1.5f),
            new GrayboxAssetSpec("builtin.yard.pond", "池塘", 3f, 2f, PondHeightMeters, 0.8f, 1.2f),
            new GrayboxAssetSpec("builtin.yard.paving", "铺地", 2f, 2f, 0.1f, 0.75f, 1.5f),
            new GrayboxAssetSpec("builtin.yard.stepping-stone", "汀步", 0.5f, 0.35f, 0.08f, 0.75f, 1.5f),
            new GrayboxAssetSpec("builtin.yard.bench", "园凳", 1.4f, 0.45f, 0.55f, 0.8f, 1.2f),
            new GrayboxAssetSpec("builtin.yard.stone-lantern", "石灯笼", 0.9f, 0.9f, 1.65f, 0.8f, 1.25f),
            new GrayboxAssetSpec("builtin.yard.pine", "松树", 2.8f, 2.8f, 3.6f, 0.8f, 1.2f),
            new GrayboxAssetSpec("builtin.yard.plum", "梅树", 2.8f, 2.8f, 3.35f, 0.8f, 1.2f),
            new GrayboxAssetSpec("builtin.yard.lotus", "荷花组", 1.6f, 1.4f, 0.95f, 0.8f, 1.2f),
            new GrayboxAssetSpec("builtin.yard.vase", "釉陶花瓶", 0.8f, 0.8f, 1.15f, 0.8f, 1.25f),
            new GrayboxAssetSpec("builtin.yard.tea-table", "石桌茶具", 1.8f, 1.55f, 1f, 0.8f, 1.2f),
            new GrayboxAssetSpec("builtin.yard.taihu-rock", "太湖石", 1.5f, 1.35f, 1.45f, 0.8f, 1.25f),
            new GrayboxAssetSpec("builtin.yard.far-tower", "远塔", 1.62f, 1.62f, 5f, 0.9f, 1.1f)
        };

        private static readonly AssetDefinition[] Definitions = CreateDefinitions();
        private static readonly AssetCatalog CatalogValue = new AssetCatalog("graybox-2", Definitions);

        public static AssetCatalog Catalog => CatalogValue;
        public static IReadOnlyList<GrayboxAssetSpec> Items => Specs;

        public static bool TryGet(string assetId, out GrayboxAssetSpec spec)
        {
            foreach (GrayboxAssetSpec candidate in Specs)
            {
                if (candidate.Id == assetId)
                {
                    spec = candidate;
                    return true;
                }
            }

            spec = null;
            return false;
        }

        private static AssetDefinition[] CreateDefinitions()
        {
            AssetDefinition[] result = new AssetDefinition[Specs.Length];
            for (int index = 0; index < Specs.Length; index++)
            {
                GrayboxAssetSpec item = Specs[index];
                result[index] = new AssetDefinition(item.Id, item.WidthMeters * 0.5f, item.DepthMeters * 0.5f,
                    item.HeightMeters, item.MinimumScale, item.MaximumScale,
                    AllowedSupportFor(item.Id),
                    TopSupportFor(item.Id), item.Id != "builtin.yard.paving" && item.Id != "builtin.yard.stepping-stone");
            }

            return result;
        }

        private static PlacementSurfaceMask TopSupportFor(string assetId)
        {
            switch (assetId)
            {
                case "builtin.yard.wall":
                case "builtin.yard.low-wall":
                case "builtin.yard.moon-wall":
                    return PlacementSurfaceMask.Masonry;
                case "builtin.yard.gazebo":
                    return PlacementSurfaceMask.Roof;
                case "builtin.yard.paving":
                case "builtin.yard.stepping-stone":
                    return PlacementSurfaceMask.Stone;
                case "builtin.yard.bench":
                    return PlacementSurfaceMask.Timber;
                case "builtin.yard.pond":
                    return PlacementSurfaceMask.Water;
                default:
                    return PlacementSurfaceMask.None;
            }
        }

        private static PlacementSurfaceMask AllowedSupportFor(string assetId)
        {
            switch (assetId)
            {
                case "builtin.graybox.cube":
                    return PlacementSurfaceMask.Ground | PlacementSurfaceMask.Stone | PlacementSurfaceMask.Timber |
                        PlacementSurfaceMask.Masonry | PlacementSurfaceMask.Roof;
                case "builtin.yard.rock-a":
                case "builtin.yard.rock-b":
                case "builtin.yard.rock-c":
                case "builtin.yard.bamboo-sparse":
                case "builtin.yard.bamboo-dense":
                case "builtin.yard.pine":
                case "builtin.yard.plum":
                case "builtin.yard.taihu-rock":
                case "builtin.yard.stepping-stone":
                case "builtin.yard.bench":
                case "builtin.yard.far-tower":
                    return PlacementSurfaceMask.Ground | PlacementSurfaceMask.Stone;
                case "builtin.yard.lotus":
                    return PlacementSurfaceMask.Ground | PlacementSurfaceMask.Water;
                default:
                    return PlacementSurfaceMask.Ground;
            }
        }
    }
}
