using System;
using System.Collections.Generic;
using Jiangnan.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Jiangnan.Networking
{
    internal sealed class AssetThumbnailCache : IDisposable
    {
        private const int Layer = 31;
        private const int Size = 96;
        private readonly Dictionary<string, RenderTexture> images = new Dictionary<string, RenderTexture>(StringComparer.Ordinal);
        private readonly RegisteredAssetPresentation presentation;
        private readonly Mesh mesh;
        private readonly Material material;
        private Camera camera;
        private int renderedFrame = -1;

        internal AssetThumbnailCache(RegisteredAssetPresentation presentation, Mesh mesh, Material material)
        {
            this.presentation = presentation;
            this.mesh = mesh;
            this.material = material;
        }

        internal bool IsAttempted(string assetId) => images.ContainsKey(assetId);

        internal bool NeedsRetry(string assetId)
        {
            return images.TryGetValue(assetId, out RenderTexture cached) && cached != null && !cached.IsCreated();
        }

        internal bool TryGetCached(string assetId, out Texture image)
        {
            if (images.TryGetValue(assetId, out RenderTexture cached) && cached != null && cached.IsCreated())
            {
                image = cached;
                return true;
            }
            image = null;
            return false;
        }

        // Called by Update for the visible rows only. A cache miss never changes the GUI control tree.
        internal Texture Get(GrayboxAssetSpec asset, bool allowRender)
        {
            if (images.TryGetValue(asset.Id, out RenderTexture image) && (image == null || image.IsCreated())) return image;
            if (!allowRender || renderedFrame == Time.frameCount) return null;
            renderedFrame = Time.frameCount;
            if (image != null) Object.Destroy(image);
            GameObject model = new GameObject("Thumbnail " + asset.Id) { hideFlags = HideFlags.HideAndDontSave };
            RenderTexture prior = RenderTexture.active;
            try
            {
                presentation.Build(model.transform, asset.Id, asset, mesh, material);
                foreach (Transform part in model.GetComponentsInChildren<Transform>(true)) part.gameObject.layer = Layer;
                foreach (Collider collider in model.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
                Renderer[] renderers = model.GetComponentsInChildren<Renderer>();
                if (renderers.Length == 0) throw new InvalidOperationException("模型无可见网格");
                Bounds bounds = renderers[0].bounds;
                for (int index = 1; index < renderers.Length; index++) bounds.Encapsulate(renderers[index].bounds);
                if (camera == null) CreateCamera();
                float radius = Mathf.Max(0.05f, bounds.extents.magnitude);
                camera.transform.position = bounds.center - camera.transform.forward * (radius * 2f);
                camera.transform.LookAt(bounds.center);
                camera.farClipPlane = radius * 4f;
                float width = Vector3.Dot(Absolute(camera.transform.right), bounds.extents);
                float height = Vector3.Dot(Absolute(camera.transform.up), bounds.extents);
                camera.orthographicSize = Mathf.Max(width, height) * 1.10f;
                image = new RenderTexture(Size, Size, 16, RenderTextureFormat.ARGB32)
                {
                    name = "模型库 · " + asset.DisplayName, hideFlags = HideFlags.HideAndDontSave
                };
                camera.targetTexture = image;
                camera.Render();
                images[asset.Id] = image;
                return image;
            }
            catch (Exception error)
            {
                if (image != null) Object.Destroy(image);
                images[asset.Id] = null;
                Debug.LogWarning("缩略图生成失败 · " + asset.DisplayName + " · " + error.Message);
                return null;
            }
            finally
            {
                if (camera != null) camera.targetTexture = null;
                RenderTexture.active = prior;
                model.SetActive(false);
                Object.Destroy(model);
            }
        }

        private static Vector3 Absolute(Vector3 vector)
        {
            return new Vector3(Mathf.Abs(vector.x), Mathf.Abs(vector.y), Mathf.Abs(vector.z));
        }

        private void CreateCamera()
        {
            GameObject rig = new GameObject("Library preview camera") { hideFlags = HideFlags.HideAndDontSave };
            camera = rig.AddComponent<Camera>();
            camera.enabled = false;
            camera.stereoTargetEye = StereoTargetEyeMask.None;
            camera.orthographic = true;
            camera.aspect = 1f;
            camera.nearClipPlane = 0.01f;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.13f, 0.21f, 0.22f);
            camera.cullingMask = 1 << Layer;
            camera.transform.rotation = Quaternion.LookRotation(new Vector3(-1f, -0.72f, 1.2f), Vector3.up);
        }

        public void Dispose()
        {
            foreach (RenderTexture image in images.Values)
            {
                if (image == null) continue;
                image.Release();
                Object.Destroy(image);
            }
            images.Clear();
            if (camera != null) Object.Destroy(camera.gameObject);
        }
    }
}
