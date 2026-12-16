using System;
using System.Collections.Generic;

namespace Jiangnan.Domain
{
    [Serializable]
    public sealed class WorldTile
    {
        public int x, z;
        public long revision;
        public string contentHash;
        public int objectCount;
        [NonSerialized] internal bool loading;
        public WorldTile Clone() => (WorldTile)MemberwiseClone();
    }

    public static class WorldMap
    {
        public const string Template = "world.open";
        public const float TileSize = 10f;
        public const float HalfTile = TileSize / 2f;
        public const int StartRadius = 2;
        public const int DefaultResidentLimit = 320;
        public const string Day = "clear-day";
        public const string Dusk = "blue-dusk";

        public static bool IsOpen(SpaceDocument document) => document?.templateId == Template;
        public static int TileAt(double meters) => checked((int)Math.Floor((meters + HalfTile) / TileSize));
        public static float Center(int tile) => tile * TileSize;
        public static long Key(int x, int z) => ((long)x << 32) | (uint)z;
        public static long Key(PositionMeters point) => Key(TileAt(point.x), TileAt(point.z));

        public static SpaceDocument Create(SpaceDocument source = null)
        {
            SpaceDocument world = source?.Clone() ?? new SpaceDocument();
            world.documentId = Guid.NewGuid().ToString("N");
            world.documentEpoch = Guid.NewGuid().ToString("N");
            world.revision = 0;
            if (!IsOpen(source))
            {
                world.tiles = new List<WorldTile>();
                for (int z = -StartRadius; z <= StartRadius; z++)
                    for (int x = -StartRadius; x <= StartRadius; x++)
                        world.tiles.Add(new WorldTile { x = x, z = z });
            }
            world.templateId = Template;
            world.templateVersion = 1;
            world.environmentPreset = source?.environmentPreset == Dusk ? Dusk : Day;
            return world;
        }

        public static string Validate(SpaceDocument document)
        {
            if (!IsOpen(document)) return document.tiles != null && document.tiles.Count != 0 ? "旧庭院不能包含开放地图地块。" : null;
            if (document.templateVersion != 1 || document.tiles == null || document.tiles.Count < 1)
                return "开放地图版本或地块清单无效。";
            if (document.environmentPreset != Day && document.environmentPreset != Dusk) return "未知天空预设。";
            var seen = new HashSet<long>();
            foreach (WorldTile tile in document.tiles)
                if (tile == null || tile.revision < 0 || tile.revision > long.MaxValue - SpaceAuthority.MaximumRememberedCommands ||
                    tile.objectCount < 0 || tile.x == int.MinValue || tile.x == int.MaxValue || tile.z == int.MinValue ||
                    tile.z == int.MaxValue || !seen.Add(Key(tile.x, tile.z)))
                    return "地块坐标重复或修订号无效。";
            if (!seen.Contains(Key(0, 0))) return "缺少出生地块。";
            document.InvalidateTileIndex();
            return null;
        }

        public static bool CanExtend(SpaceDocument world, int x, int z)
        {
            if (!IsOpen(world) || world.Tile(x, z) != null || x == int.MinValue || x == int.MaxValue ||
                z == int.MinValue || z == int.MaxValue) return false;
            return world.Tile(x - 1, z) != null || world.Tile(x + 1, z) != null ||
                world.Tile(x, z - 1) != null || world.Tile(x, z + 1) != null;
        }

        public static bool Covers(SpaceDocument world, PositionMeters point, double halfWidth, double halfDepth)
        {
            if (!IsOpen(world) || world.tiles == null || halfWidth < 0 || halfDepth < 0) return false;
            const double epsilon = 0.000001;
            double dx = Math.Max(0, halfWidth - epsilon), dz = Math.Max(0, halfDepth - epsilon);
            double minX = point.x - dx, maxX = point.x + dx;
            double minZ = point.z - dz, maxZ = point.z + dz;
            if (!(minX > (double)int.MinValue * TileSize && minZ > (double)int.MinValue * TileSize &&
                maxX < (double)(int.MaxValue - 1) * TileSize && maxZ < (double)(int.MaxValue - 1) * TileSize)) return false;
            int left = TileAt(minX), right = TileAt(maxX), bottom = TileAt(minZ), top = TileAt(maxZ);
            if (((double)right - left + 1) * ((double)top - bottom + 1) > world.tiles.Count) return false;
            for (int z = bottom; z <= top; z++)
                for (int x = left; x <= right; x++)
                    if (world.Tile(x, z) == null) return false;
            return true;
        }

        public static void Touch(SpaceDocument world, PositionMeters position)
        {
            if (!IsOpen(world)) return;
            WorldTile tile = world.Tile(TileAt(position.x), TileAt(position.z));
            if (tile == null) throw new InvalidOperationException("未找到物件所属的地块。");
            tile.revision++;
            tile.contentHash = null;
        }

        public static float OverviewScale(SpaceDocument document)
        {
            if (!IsOpen(document)) return 1f / 15f;
            double radius = 25d;
            foreach (WorldTile tile in document.tiles)
                radius = Math.Max(radius, (Math.Max(Math.Abs((double)tile.x), Math.Abs((double)tile.z)) + 0.5d) * TileSize);
            return (float)(1d / (radius * 2.4d));
        }
    }
}
