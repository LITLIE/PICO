using System;
using System.Collections.Generic;

namespace Jiangnan.Domain
{
    [Serializable]
    public struct PositionMeters
    {
        public float x;
        public float y;
        public float z;

        public PositionMeters(float horizontal, float vertical, float depth)
        {
            x = horizontal;
            y = vertical;
            z = depth;
        }
    }

    [Serializable]
    public sealed class EntityTransform
    {
        public PositionMeters positionMeters;
        public float yawDegrees;
        public float uniformScale = 1f;
        public float roadLength;
        public float DepthScale => roadLength > 0 ? roadLength / StreetKit.RoadUnit : uniformScale;

        public EntityTransform Clone()
        {
            return new EntityTransform
            {
                positionMeters = positionMeters,
                yawDegrees = yawDegrees,
                uniformScale = uniformScale,
                roadLength = roadLength
            };
        }
    }

    [Serializable]
    public sealed class SceneEntity
    {
        public string entityId;
        public string assetId;
        public int entityVersion;
        public string groupId;
        public WorkshopState craft;
        public EntityTransform transform = new EntityTransform();

        public SceneEntity Clone()
        {
            return new SceneEntity
            {
                entityId = entityId,
                assetId = assetId,
                entityVersion = entityVersion,
                groupId = groupId,
                craft = craft != null && craft.kind != 0 ? craft.Clone() : null,
                transform = transform == null ? null : transform.Clone()
            };
        }
    }

    [Serializable]
    public sealed class SpaceDocument
    {
        public int schemaVersion = 1;
        public string documentId;
        public string documentEpoch;
        public long revision;
        public string templateId;
        public int templateVersion = 1;
        public string environmentPreset = "neutral";
        public List<WorldTile> tiles;
        [NonSerialized] private Dictionary<long, WorldTile> tileIndex;
        [NonSerialized] private List<WorldTile> indexedTiles;
        public List<SceneEntity> entities = new List<SceneEntity>();

        public WorldTile Tile(int x, int z)
        {
            if (tiles == null) return null;
            if (indexedTiles != tiles || tileIndex == null || tileIndex.Count != tiles.Count)
            {
                tileIndex = new Dictionary<long, WorldTile>(tiles.Count);
                foreach (WorldTile tile in tiles) tileIndex.Add(WorldMap.Key(tile.x, tile.z), tile);
                indexedTiles = tiles;
            }
            tileIndex.TryGetValue(WorldMap.Key(x, z), out WorldTile result);
            return result;
        }

        internal void InvalidateTileIndex() => tileIndex = null;

        public SpaceDocument Clone()
        {
            SpaceDocument copy = new SpaceDocument
            {
                schemaVersion = schemaVersion,
                documentId = documentId,
                documentEpoch = documentEpoch,
                revision = revision,
                templateId = templateId,
                templateVersion = templateVersion,
                environmentPreset = environmentPreset,
                tiles = tiles?.ConvertAll(tile => tile?.Clone()),
                entities = new List<SceneEntity>()
            };

            if (entities != null)
            {
                foreach (SceneEntity entity in entities)
                {
                    copy.entities.Add(entity == null ? null : entity.Clone());
                }
            }

            return copy;
        }
    }
}
