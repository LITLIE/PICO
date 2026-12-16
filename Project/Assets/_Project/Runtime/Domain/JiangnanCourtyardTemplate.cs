using System;
using System.Collections.Generic;

namespace Jiangnan.Domain
{
    public static class JiangnanCourtyardTemplate
    {
        public const string TemplateId = "template.jiangnan.courtyard";
        public const int TemplateVersion = 1;
        public const string WindowHostEntityId = "yard-window-host";
        public const string BlockedRockEntityId = "yard-task-rock";
        public const string FarTowerBackdropAssetId = "builtin.yard.far-tower";

        public static SpaceDocument CreateReference(bool includeOccludingRock)
        {
            List<SceneEntity> entities = new List<SceneEntity>();
            Add(entities, "builtin.yard.wall", -3.8f, 0f, 5.65f, 0f);
            Add(entities, "builtin.yard.moon-wall", 0f, 0f, 5.65f, 0f, WindowHostEntityId);
            Add(entities, "builtin.yard.wall", 3.8f, 0f, 5.65f, 0f);
            Add(entities, "builtin.yard.wall", -3.72f, 0f, -5.65f, 0f);
            Add(entities, "builtin.yard.low-wall", 0f, 0f, -5.65f, 0f, scale: 1.15f);
            Add(entities, "builtin.yard.wall", 3.72f, 0f, -5.65f, 0f);

            for (int index = 0; index < 3; index++)
            {
                float z = -3.7f + index * 3.7f;
                Add(entities, "builtin.yard.wall", -5.65f, 0f, z, 90f);
                Add(entities, "builtin.yard.wall", 5.65f, 0f, z, 90f);
            }

            Add(entities, "builtin.yard.gazebo", -3.5f, 0f, 0.8f, 0f);
            Add(entities, "builtin.yard.pond", 2.4f, 0f, -2.5f, 0f);
            Add(entities, "builtin.yard.bamboo-dense", 4.68f, 0f, 4.04f, 0f);
            Add(entities, "builtin.yard.paving", -3.5f, 0f, -1.7f, 90f);
            Add(entities, "builtin.yard.paving", -3.5f, 0f, -3.7f, 90f);
            Add(entities, "builtin.yard.lattice-wall", 0f, 0f, -4.3f, 0f);
            Add(entities, "builtin.yard.rock-a", -4.42f, 0f, 3.08f, 25f);
            Add(entities, "builtin.yard.rock-c", 4.57f, 0f, 0.29f, 40f, scale: 1.15f);
            Add(entities, "builtin.yard.bamboo-sparse", 4f, 0f, -4.55f, 30f);
            Add(entities, "builtin.yard.bench", 3.2f, 0f, 2.2f, 0f);
            Add(entities, "builtin.yard.lotus", 2.34f, GrayboxAssetSet.PondHeightMeters, -2.46f, -7f);
            Add(entities, "builtin.yard.pine", -3.72f, 0f, 4.1f, 0f, scale: 1.08f);
            Add(entities, "builtin.yard.pine", 4.48f, 0f, -1.81f, 90f, scale: 0.88f);
            Add(entities, "builtin.yard.plum", 3.24f, 0f, 3.87f, -7f, scale: 1.04f);
            Add(entities, "builtin.yard.plum", -1.88f, 0f, -3.14f, 6f, scale: 0.96f);
            Add(entities, "builtin.yard.stone-lantern", 0.55f, 0f, -2.23f, 16f, scale: 0.85f);
            Add(entities, "builtin.yard.stone-lantern", -1.48f, 0f, 2.48f, -9f);
            Add(entities, "builtin.yard.vase", 2.23f, 0f, -4.33f, 0f);
            Add(entities, "builtin.yard.taihu-rock", -2.52f, 0f, 3.7f, -26f, scale: 1.16f);
            Add(entities, "builtin.yard.taihu-rock", 3.03f, 0f, -0.57f, -49f, scale: 0.91f);
            Add(entities, "builtin.yard.tea-table", 1.93f, 0f, 1.13f, -14f);
            Add(entities, "builtin.yard.bamboo-sparse", -4.93f, 0f, -3.17f, 90f, scale: 0.85f);
            for (int index = 0; index < 4; index++)
            {
                Add(entities, "builtin.yard.stepping-stone", -1.75f + index * 0.18f, 0f, -0.92f + index * 0.73f, index * 19f);
                Add(entities, "builtin.yard.stepping-stone", -0.61f + index * 0.23f, 0f, 1.53f + index * 0.66f, 22f - index * 15f, scale: 1.25f);
            }
            if (includeOccludingRock) Add(entities, "builtin.yard.rock-b", 0f, 0f, 4.45f, 0f, BlockedRockEntityId, 1.5f);

            return new SpaceDocument
            {
                schemaVersion = 1,
                documentId = Guid.NewGuid().ToString("N"),
                documentEpoch = Guid.NewGuid().ToString("N"),
                revision = 0,
                templateId = TemplateId,
                templateVersion = TemplateVersion,
                environmentPreset = "neutral",
                entities = entities
            };
        }

        public static ThroughWindowChallengeConfig CreateChallengeConfig(SpaceDocument document)
        {
            if (document == null || document.entities == null) throw new ArgumentNullException(nameof(document));
            if (document.templateId != TemplateId || document.templateVersion != TemplateVersion)
                throw new InvalidOperationException("Load the supported courtyard template before checking its window task.");
            SceneEntity windowHost = document.entities.Find(entity => entity != null && entity.entityId == WindowHostEntityId);
            if (windowHost == null || windowHost.assetId != "builtin.yard.moon-wall" || windowHost.transform == null ||
                !EditorAssetLibrary.Catalog.TryGet(windowHost.assetId, out AssetDefinition windowAsset))
                throw new InvalidOperationException("The task window is missing or replaced. Restore it or reload the courtyard template.");
            EntityTransform windowPose = windowHost.transform;
            float scale = windowPose.uniformScale;
            if (!AssetDefinition.IsFinite(scale) || scale < windowAsset.MinimumScale || scale > windowAsset.MaximumScale)
                throw new InvalidOperationException("The task window has an invalid scale. Restore it or reload the courtyard template.");
            float wallHeight = windowAsset.HeightMeters * scale;
            List<PositionMeters> samples = new List<PositionMeters>();
            float[] horizontalOffsets = { -0.5f, 0f, 0.5f };
            float[] heights = { 1.2f, 1.8f, 2.3f };
            foreach (float height in heights)
                foreach (float horizontalOffset in horizontalOffsets)
                    samples.Add(new PositionMeters(horizontalOffset, height, 8f));
            return new ThroughWindowChallengeConfig("courtyard-observation-zone",
                new GardenBounds(new PositionMeters(-1.5f, 1f, -1f), new PositionMeters(1.5f, 1.9f, 1f)),
                new WindowAperture("courtyard-moon-window", new PositionMeters(windowPose.positionMeters.x,
                    windowPose.positionMeters.y + wallHeight * 0.45f, windowPose.positionMeters.z), windowPose.yawDegrees,
                    windowAsset.HalfWidthMeters * scale * 0.62f, windowPose.positionMeters.y,
                    windowPose.positionMeters.y + wallHeight * 0.9f, WindowHostEntityId,
                    WindowApertureShape.Ellipse, windowAsset.HalfDepthMeters * scale * 2f, 32), samples, 7, 30f);
        }

        public static IList<OcclusionBox> CreateOcclusionProxies(SpaceDocument document)
        {
            if (document == null || document.entities == null) throw new ArgumentNullException(nameof(document));
            List<OcclusionBox> result = new List<OcclusionBox>();
            foreach (SceneEntity entity in document.entities)
            {
                if (entity == null || entity.transform == null ||
                    !EditorAssetLibrary.Catalog.TryGet(entity.assetId, out AssetDefinition asset)) continue;
                float scale = entity.transform.uniformScale;
                result.Add(new OcclusionBox(entity.entityId,
                    new PositionMeters(entity.transform.positionMeters.x,
                        entity.transform.positionMeters.y + asset.HeightMeters * scale * 0.5f,
                        entity.transform.positionMeters.z),
                    entity.transform.yawDegrees, asset.HalfWidthMeters * scale,
                    asset.HeightMeters * scale * 0.5f, asset.HalfDepthMeters * scale));
            }
            return result.AsReadOnly();
        }

        private static void Add(List<SceneEntity> entities, string assetId, float x, float y, float z, float yaw,
            string entityId = null, float scale = 1f)
        {
            if (!GrayboxAssetSet.Catalog.TryGet(assetId, out AssetDefinition asset))
                throw new InvalidOperationException("The courtyard template references an unknown garden asset: " + assetId);
            entities.Add(new SceneEntity
            {
                entityId = entityId ?? Guid.NewGuid().ToString("N"),
                assetId = assetId,
                entityVersion = 1,
                transform = new EntityTransform
                {
                    positionMeters = new PositionMeters(x, y, z),
                    yawDegrees = yaw,
                    uniformScale = scale
                }
            });
        }
    }
}
