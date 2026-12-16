using System;
using System.Collections.Generic;

namespace Jiangnan.Domain
{
    public static class EditorAssetLibrary
    {
        public const string Version = "asset-library-6";
        public const string IndustrialCrateId = "builtin.industry.crate";

        private static readonly GrayboxAssetSpec IndustrialCrate =
            new GrayboxAssetSpec(IndustrialCrateId, "通用货箱示例", 0.8f, 0.6f, 0.7f, 0.8f, 1.2f);

        private static readonly GrayboxAssetSpec[] AllItems = CreateItems();
        private static readonly Dictionary<string, GrayboxAssetSpec> SpecsById = CreateSpecIndex(AllItems);
        private static readonly AssetCatalog CatalogValue = CreateCatalog(AllItems);
        private static readonly List<GrayboxAssetSpec> Registered = new List<GrayboxAssetSpec>(AllItems);
        private static readonly IReadOnlyList<GrayboxAssetSpec> ReadOnlyItems = Registered.AsReadOnly();

        public static AssetCatalog Catalog => CatalogValue;
        public static IReadOnlyList<GrayboxAssetSpec> Items => ReadOnlyItems;

        // Existing SpaceRules, work slots and the room authority all hold this same catalog.
        internal static void RegisterModel(StaticModel model)
        {
            GrayboxAssetSpec spec = model.Spec;
            if (SpecsById.ContainsKey(spec.Id)) return;
            CatalogValue.AddModel(new AssetDefinition(spec.Id, spec.WidthMeters * 0.5f, spec.DepthMeters * 0.5f,
                spec.HeightMeters, spec.MinimumScale, spec.MaximumScale,
                PlacementSurfaceMask.Ground | PlacementSurfaceMask.Stone | PlacementSurfaceMask.Timber));
            SpecsById.Add(spec.Id, spec);
            Registered.Add(spec);
        }

        internal static void ClearModels()
        {
            for (int i = Registered.Count - 1; i >= AllItems.Length; i--)
            {
                CatalogValue.RemoveModel(Registered[i].Id);
                SpecsById.Remove(Registered[i].Id);
                Registered.RemoveAt(i);
            }
        }

        public static bool TryGet(string assetId, out GrayboxAssetSpec spec)
        {
            if (assetId == null)
            {
                spec = null;
                return false;
            }

            return SpecsById.TryGetValue(assetId, out spec);
        }

        private static GrayboxAssetSpec[] CreateItems()
        {
            IReadOnlyList<GrayboxAssetSpec> gardenItems = GrayboxAssetSet.Items;
            GrayboxAssetSpec[] items = new GrayboxAssetSpec[gardenItems.Count + 1 + StreetKit.Items.Count + Workshop.Items.Count];
            for (int index = 0; index < gardenItems.Count; index++) items[index] = gardenItems[index];
            items[gardenItems.Count] = IndustrialCrate;
            for (int index = 0; index < StreetKit.Items.Count; index++) items[gardenItems.Count + 1 + index] = StreetKit.Items[index];
            for (int index = 0; index < Workshop.Items.Count; index++) items[items.Length - Workshop.Items.Count + index] = Workshop.Items[index];
            return items;
        }

        private static Dictionary<string, GrayboxAssetSpec> CreateSpecIndex(IEnumerable<GrayboxAssetSpec> items)
        {
            Dictionary<string, GrayboxAssetSpec> index = new Dictionary<string, GrayboxAssetSpec>(StringComparer.Ordinal);
            foreach (GrayboxAssetSpec spec in items)
            {
                if (spec == null || index.ContainsKey(spec.Id))
                    throw new InvalidOperationException("Editor asset IDs must be unique and their descriptions cannot be null.");
                index.Add(spec.Id, spec);
            }
            return index;
        }

        private static AssetCatalog CreateCatalog(IEnumerable<GrayboxAssetSpec> items)
        {
            List<AssetDefinition> definitions = new List<AssetDefinition>();
            foreach (GrayboxAssetSpec spec in items)
            {
                if (GrayboxAssetSet.Catalog.TryGet(spec.Id, out AssetDefinition gardenDefinition))
                {
                    definitions.Add(gardenDefinition);
                    continue;
                }

                if (spec.Id == IndustrialCrateId)
                {
                    definitions.Add(new AssetDefinition(spec.Id, spec.WidthMeters * 0.5f, spec.DepthMeters * 0.5f,
                        spec.HeightMeters, spec.MinimumScale, spec.MaximumScale,
                        PlacementSurfaceMask.Ground | PlacementSurfaceMask.Stone,
                        PlacementSurfaceMask.Timber));
                    continue;
                }

                if (Workshop.Kind(spec.Id) == 0) definitions.Add(StreetKit.Definition(spec));
                else definitions.Add(new AssetDefinition(spec.Id, spec.WidthMeters / 2, spec.DepthMeters / 2, spec.HeightMeters,
                    spec.MinimumScale, spec.MaximumScale, spec.Id == Workshop.Pot ? PlacementSurfaceMask.Ground |
                    PlacementSurfaceMask.Stone | PlacementSurfaceMask.Timber : PlacementSurfaceMask.Ground,
                    spec.Id == Workshop.Wheel ? PlacementSurfaceMask.Timber : PlacementSurfaceMask.None,
                    spec.Id != Workshop.Pennant && spec.Id != Workshop.Banner));
            }

            return new AssetCatalog(Version, definitions);
        }
    }
}
