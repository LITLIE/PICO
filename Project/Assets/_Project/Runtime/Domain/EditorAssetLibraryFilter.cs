using System;
using System.Collections.Generic;

namespace Jiangnan.Domain
{
    public enum AssetLibraryCategory
    {
        All,
        Structure,
        Landscape,
        Furniture,
        Imported,
        Recent
    }

    public static class EditorAssetLibraryFilter
    {
        public static bool Matches(GrayboxAssetSpec asset, AssetLibraryCategory category, string query,
            IReadOnlyList<string> recentAssetIds)
        {
            if (asset == null) return false;
            string search = query == null ? string.Empty : query.Trim();
            if (search.Length > 0 && asset.DisplayName.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0 &&
                asset.Id.IndexOf(search, StringComparison.OrdinalIgnoreCase) < 0) return false;

            if (category == AssetLibraryCategory.All) return true;
            if (category == AssetLibraryCategory.Recent) return IsRecent(asset.Id, recentAssetIds);
            return CategoryOf(asset.Id) == category;
        }

        private static AssetLibraryCategory CategoryOf(string id)
        {
            if (StaticModel.ValidId(id)) return AssetLibraryCategory.Imported;
            if (Workshop.Kind(id) > 0) return AssetLibraryCategory.Furniture;
            if (StreetKit.IsRoad(id) || id == StreetKit.Square || id == StreetKit.Tree || id == StreetKit.Crossing)
                return AssetLibraryCategory.Landscape;
            if (StreetKit.IsPin(id) || id == StreetKit.Stall || id == StreetKit.Desk || id == StreetKit.Lamp)
                return AssetLibraryCategory.Furniture;
            if (HasToken(id, "wall") || HasToken(id, "gazebo") || HasToken(id, "tower"))
                return AssetLibraryCategory.Structure;
            if (HasToken(id, "bench") || HasToken(id, "lantern") || HasToken(id, "vase") ||
                HasToken(id, "table") || HasToken(id, "crate")) return AssetLibraryCategory.Furniture;
            if (HasToken(id, "rock") || HasToken(id, "bamboo") || HasToken(id, "pine") ||
                HasToken(id, "plum") || HasToken(id, "lotus") || HasToken(id, "pond") || HasToken(id, "paving") ||
                HasToken(id, "stone")) return AssetLibraryCategory.Landscape;
            return AssetLibraryCategory.Structure;
        }

        public static void Filter(IReadOnlyList<GrayboxAssetSpec> assets, List<GrayboxAssetSpec> results,
            AssetLibraryCategory category, string query, IReadOnlyList<string> recentAssetIds, Func<string, bool> available)
        {
            results.Clear();
            if (category == AssetLibraryCategory.Recent)
            {
                if (recentAssetIds == null) return;
                foreach (string id in recentAssetIds)
                {
                    for (int index = 0; index < assets.Count; index++)
                    {
                        GrayboxAssetSpec asset = assets[index];
                        if (Workshop.IsProduct(asset.Id)) continue;
                        if (asset.Id != id) continue;
                        if ((available == null || available(id)) && Matches(asset, AssetLibraryCategory.All, query, null)) results.Add(asset);
                        break;
                    }
                }
                return;
            }
            for (int index = 0; index < assets.Count; index++)
            {
                GrayboxAssetSpec asset = assets[index];
                if (Workshop.IsProduct(asset.Id)) continue;
                if ((available == null || available(asset.Id)) && Matches(asset, category, query, null)) results.Add(asset);
            }
        }

        public static string SourceLabel(GrayboxAssetSpec asset)
        {
            return StaticModel.ValidId(asset.Id) ? "自制 " + asset.Id.Substring(StaticModel.Prefix.Length, 8) : "内置";
        }

        public static void Remember(List<string> recentAssetIds, string id)
        {
            recentAssetIds.Remove(id);
            recentAssetIds.Insert(0, id);
            if (recentAssetIds.Count > 12) recentAssetIds.RemoveRange(12, recentAssetIds.Count - 12);
        }

        private static bool HasToken(string value, string token)
        {
            return value.IndexOf(token, StringComparison.Ordinal) >= 0;
        }

        private static bool IsRecent(string assetId, IReadOnlyList<string> recentAssetIds)
        {
            if (recentAssetIds == null) return false;
            for (int index = 0; index < recentAssetIds.Count; index++)
                if (string.Equals(assetId, recentAssetIds[index], StringComparison.Ordinal)) return true;
            return false;
        }
    }
}
