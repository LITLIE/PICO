using System.Collections.Generic;
using Jiangnan.Domain;

namespace Jiangnan.Validation
{
    public static class EditorAssetLibraryTests
    {
        public static List<string> RunAll()
        {
            List<string> passed = new List<string>();
            Require(GrayboxAssetSet.Items.Count == 23, "The complete garden module list must be available.");
            Require(EditorAssetLibrary.Items.Count == 24 + StreetKit.Items.Count + Workshop.Items.Count && EditorAssetLibrary.Version == "asset-library-6",
                "The shared library must version and aggregate both the garden pack and generic example.");
            if (!EditorAssetLibrary.TryGet(EditorAssetLibrary.IndustrialCrateId, out GrayboxAssetSpec spec) ||
                !EditorAssetLibrary.Catalog.TryGet(EditorAssetLibrary.IndustrialCrateId, out AssetDefinition definition))
                throw new System.InvalidOperationException("The generic asset must expose both a display description and an authoritative domain definition.");
            Require(spec.Id == definition.AssetId && spec.HeightMeters == definition.HeightMeters &&
                (definition.AllowedSupportSurfaces & PlacementSurfaceMask.Ground) != 0,
                "The shared display description and formal support/size definition must agree.");
            Require(!GrayboxAssetSet.TryGet(EditorAssetLibrary.IndustrialCrateId, out _),
                "A non-garden topic asset must not become part of the garden template pack.");
            passed.Add("EditorAssetLibrary: non-garden asset resolves through stable ID without mutating yard template or protocol commands");

            GrayboxAssetSet.TryGet("builtin.yard.wall", out GrayboxAssetSpec wall);
            GrayboxAssetSet.TryGet("builtin.yard.pine", out GrayboxAssetSpec pine);
            GrayboxAssetSet.TryGet("builtin.yard.bench", out GrayboxAssetSpec bench);
            GrayboxAssetSet.TryGet("builtin.graybox.cube", out GrayboxAssetSpec cube);
            GrayboxAssetSet.TryGet("builtin.yard.stone-lantern", out GrayboxAssetSpec lantern);
            string importedId = StaticModel.Prefix + new string('a', 64);
            GrayboxAssetSpec imported = new GrayboxAssetSpec(importedId, "长名称自制模型", 1f, 1f, 1f, 0.25f, 3f);
            List<string> recent = new List<string> { importedId, bench.Id };
            Require(EditorAssetLibraryFilter.Matches(wall, AssetLibraryCategory.Structure, null, recent) &&
                !EditorAssetLibraryFilter.Matches(wall, AssetLibraryCategory.Furniture, null, recent),
                "Built structure filtering must not include unrelated furniture.");
            Require(EditorAssetLibraryFilter.Matches(pine, AssetLibraryCategory.Landscape, null, recent) &&
                EditorAssetLibraryFilter.Matches(bench, AssetLibraryCategory.Furniture, null, recent) &&
                EditorAssetLibraryFilter.Matches(lantern, AssetLibraryCategory.Furniture, null, recent) &&
                EditorAssetLibraryFilter.Matches(cube, AssetLibraryCategory.Structure, null, recent),
                "Garden landscape, structure, and furniture categories must return the expected objects.");
            Require(EditorAssetLibraryFilter.Matches(imported, AssetLibraryCategory.Imported, "自制", recent) &&
                EditorAssetLibraryFilter.Matches(imported, AssetLibraryCategory.Recent, null, recent),
                "Imported assets must support name search and recent-use filtering.");
            Require(!EditorAssetLibraryFilter.Matches(imported, AssetLibraryCategory.Imported, "unknown", recent) &&
                EditorAssetLibraryFilter.Matches(wall, AssetLibraryCategory.All, "墙", recent),
                "Asset name search must include matching Chinese text and exclude nonmatches.");

            List<GrayboxAssetSpec> orderedAssets = new List<GrayboxAssetSpec>
            {
                new GrayboxAssetSpec(StaticModel.Prefix + new string('b', 64), "同名自制模型", 1f, 1f, 1f, 0.25f, 3f),
                new GrayboxAssetSpec(StaticModel.Prefix + new string('c', 64), "同名自制模型", 1f, 1f, 1f, 0.25f, 3f)
            };
            List<string> recentOrder = new List<string> { orderedAssets[1].Id, orderedAssets[0].Id };
            List<GrayboxAssetSpec> filtered = new List<GrayboxAssetSpec>();
            EditorAssetLibraryFilter.Filter(orderedAssets, filtered, AssetLibraryCategory.Recent, "同名", recentOrder, null);
            Require(filtered.Count == 2 && filtered[0].Id == orderedAssets[1].Id && filtered[1].Id == orderedAssets[0].Id &&
                EditorAssetLibraryFilter.SourceLabel(filtered[0]) != EditorAssetLibraryFilter.SourceLabel(filtered[1]),
                "Recent sorting or duplicate-name SHA suffixes must preserve stable distinct model identities.");

            List<GrayboxAssetSpec> thirtyMixedAssets = new List<GrayboxAssetSpec>(EditorAssetLibrary.Items);
            foreach (char suffix in new[] { '0', '1', '2', '3', '4', '5', '6' })
                thirtyMixedAssets.Add(new GrayboxAssetSpec(StaticModel.Prefix + new string(suffix, 64), "展览自制模型", 1f, 1f, 1f, 0.25f, 3f));
            EditorAssetLibraryFilter.Filter(thirtyMixedAssets, filtered, AssetLibraryCategory.All, "", null, null);
            Require(filtered.Count >= 30, "The model filter must support mixed libraries with at least 30 entries.");
            EditorAssetLibraryFilter.Filter(thirtyMixedAssets, filtered, AssetLibraryCategory.Imported, "展览", null, null);
            Require(filtered.Count == 7, "Imported category search must retain every matching custom package.");
            passed.Add("EditorAssetLibraryFilter: categories, custom assets, recent use, and Chinese name search");
            return passed;
        }

        private static void Require(bool condition, string failure)
        {
            if (!condition) throw new System.InvalidOperationException(failure);
        }
    }
}
