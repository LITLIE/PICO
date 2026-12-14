using Jiangnan.Domain;
using UnityEngine;

namespace Jiangnan.Networking
{
    public sealed partial class RegisteredAssetPresentation
    {
        private const int ShadeResolution = 256;
        private const float CourtyardSpan = 12f;
        private Texture2D groundShade;
        private byte[] shadePixels;

        // A single yard-local mask follows committed edits, including undo and remote snapshots.
        // No per-eye shadow pass, additional renderers or colliders are required.
        public void UpdateGroundShade(Material ground, SpaceDocument document)
        {
            if (ground == null || !ground.HasProperty("_GardenShade")) return;
            if (groundShade == null)
            {
                groundShade = new Texture2D(ShadeResolution, ShadeResolution, TextureFormat.Alpha8, true, true)
                {
                    name = "Courtyard contact shade",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Trilinear,
                    hideFlags = HideFlags.DontSave
                };
                shadePixels = new byte[ShadeResolution * ShadeResolution];
            }
            for (int i = 0; i < shadePixels.Length; i++) shadePixels[i] = 255;
            foreach (SceneEntity entity in document.entities)
            {
                if (entity?.transform == null || entity.transform.positionMeters.y > 0.01f ||
                    !EditorAssetLibrary.Catalog.TryGet(entity.assetId, out AssetDefinition asset)) continue;
                EntityTransform pose = entity.transform;
                Vector2 center = new Vector2(pose.positionMeters.x, pose.positionMeters.z);
                float angle = pose.yawDegrees * Mathf.Deg2Rad;
                float scale = pose.uniformScale;
                float width = asset.HalfWidthMeters * scale;
                float depth = asset.HalfDepthMeters * scale;
                switch (entity.assetId)
                {
                    case "builtin.yard.pine":
                    case "builtin.yard.plum":
                        StampShade(center, angle, 0.64f * scale, 0.56f * scale, 0.32f, 0.42f);
                        StampShade(center + new Vector2(0.54f, 0.39f) * scale, angle, width, depth * 0.8f, 0.18f, 0.64f);
                        break;
                    case "builtin.yard.tea-table":
                        StampShade(center, angle, 0.43f * scale, 0.43f * scale, 0.35f, 0.24f);
                        Vector2 offset = new Vector2(Mathf.Cos(angle), -Mathf.Sin(angle)) * (0.693f * scale);
                        StampShade(center + offset, angle, 0.19f * scale, 0.19f * scale, 0.38f, 0.18f);
                        StampShade(center - offset, angle, 0.19f * scale, 0.19f * scale, 0.38f, 0.18f);
                        break;
                    default:
                        bool wall = entity.assetId.Contains("wall");
                        bool low = asset.HeightMeters < 0.2f;
                        StampShade(center, angle, width * 0.83f, depth * 0.83f, low ? 0.25f : 0.36f,
                            low ? 0.15f : 0.34f, wall || entity.assetId == "builtin.yard.gazebo" || entity.assetId == "builtin.yard.paving");
                        break;
                }
            }
            groundShade.SetPixelData(shadePixels, 0);
            groundShade.Apply(true, false);
            ground.SetTexture("_GardenShade", groundShade);
        }

        private void StampShade(Vector2 center, float angle, float halfWidth, float halfDepth, float opacity,
            float falloff, bool rectangular = false)
        {
            const float pitch = CourtyardSpan / ShadeResolution;
            const float half = CourtyardSpan * 0.5f;
            float cosine = Mathf.Cos(angle);
            float sine = Mathf.Sin(angle);
            float extentX = Mathf.Abs(cosine) * halfWidth + Mathf.Abs(sine) * halfDepth + falloff;
            float extentZ = Mathf.Abs(sine) * halfWidth + Mathf.Abs(cosine) * halfDepth + falloff;
            int left = Mathf.Max(0, Mathf.FloorToInt((center.x - extentX + half) / pitch));
            int right = Mathf.Min(ShadeResolution, Mathf.CeilToInt((center.x + extentX + half) / pitch));
            int bottom = Mathf.Max(0, Mathf.FloorToInt((center.y - extentZ + half) / pitch));
            int top = Mathf.Min(ShadeResolution, Mathf.CeilToInt((center.y + extentZ + half) / pitch));
            for (int z = bottom; z < top; z++)
                for (int x = left; x < right; x++)
                {
                    float dx = (x + 0.5f) * pitch - half - center.x;
                    float dz = (z + 0.5f) * pitch - half - center.y;
                    float localX = Mathf.Abs(cosine * dx - sine * dz);
                    float localZ = Mathf.Abs(sine * dx + cosine * dz);
                    float distance;
                    if (rectangular) distance = Mathf.Max(localX - halfWidth, localZ - halfDepth) / falloff;
                    else
                    {
                        float u = localX / (halfWidth + falloff);
                        float v = localZ / (halfDepth + falloff);
                        distance = u * u + v * v;
                    }
                    float strength = opacity * (1f - Mathf.SmoothStep(0f, 1f, distance));
                    int index = x + z * ShadeResolution;
                    byte value = (byte)Mathf.RoundToInt((1f - strength) * 255f);
                    if (value < shadePixels[index]) shadePixels[index] = value;
                }
        }
    }
}
