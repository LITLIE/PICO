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

        public EntityTransform Clone()
        {
            return new EntityTransform
            {
                positionMeters = positionMeters,
                yawDegrees = yawDegrees,
                uniformScale = uniformScale
            };
        }
    }

    [Serializable]
    public sealed class SceneEntity
    {
        public string entityId;
        public string assetId;
        public int entityVersion;
        public EntityTransform transform = new EntityTransform();

        public SceneEntity Clone()
        {
            return new SceneEntity
            {
                entityId = entityId,
                assetId = assetId,
                entityVersion = entityVersion,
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
        public List<SceneEntity> entities = new List<SceneEntity>();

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
