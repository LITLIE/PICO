using System.Collections.Generic;
using Jiangnan.Domain;

namespace Jiangnan.Validation
{
    public static class EditorAssetLibraryTests
    {
        public static List<string> RunAll()
        {
            List<string> passed = new List<string>();
            Require(GrayboxAssetSet.Items.Count == 16, "Adding a second-topic example must not mutate the garden template's module list.");
            Require(EditorAssetLibrary.Items.Count == 17 && EditorAssetLibrary.Version == "asset-library-3",
                "The shared library must version and aggregate both the unchanged garden pack and generic example.");
            if (!EditorAssetLibrary.TryGet(EditorAssetLibrary.IndustrialCrateId, out GrayboxAssetSpec spec) ||
                !EditorAssetLibrary.Catalog.TryGet(EditorAssetLibrary.IndustrialCrateId, out AssetDefinition definition))
                throw new System.InvalidOperationException("The generic asset must expose both a display description and an authoritative domain definition.");
            Require(spec.Id == definition.AssetId && spec.HeightMeters == definition.HeightMeters &&
                (definition.AllowedSupportSurfaces & PlacementSurfaceMask.Ground) != 0,
                "The shared display description and formal support/size definition must agree.");
            Require(!GrayboxAssetSet.TryGet(EditorAssetLibrary.IndustrialCrateId, out _),
                "A non-garden topic asset must not become part of the garden template pack.");
            passed.Add("EditorAssetLibrary: non-garden asset resolves through stable ID without mutating yard template or protocol commands");
            return passed;
        }

        private static void Require(bool condition, string failure)
        {
            if (!condition) throw new System.InvalidOperationException(failure);
        }
    }
}
