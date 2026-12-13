using Jiangnan.Domain;
using UnityEngine;

namespace Jiangnan.Networking
{
    // Imported models are visual children. The view owns the entity pose and its one interaction proxy.
    internal sealed class GardenPrefab
    {
        private readonly GameObject source;
        private readonly float scale;
        private readonly Vector3 offset;

        private GardenPrefab(GameObject source, Vector3 offset, float scale)
        {
            this.source = source;
            this.offset = offset;
            this.scale = scale;
        }

        internal static GameObject LoadSource(string assetId)
        {
            // Accept the literal catalog ID too, with the same underscore convention as GardenModels preferred.
            return Resources.Load<GameObject>(RegisteredAssetPresentation.PrefabResourceKey(assetId)) ??
                Resources.Load<GameObject>("GardenPrefabs/" + assetId);
        }

        public static GardenPrefab Load(GrayboxAssetSpec spec)
        {
            GameObject prefab = LoadSource(spec.Id);
            if (prefab == null) return null;

            string error = Validate(prefab, out Bounds bounds);
            if (error == null && TryFit(bounds, spec, out Vector3 offset, out float scale))
                return new GardenPrefab(prefab, offset, scale);
            if (error == null) error = "Invalid import scale.";
            Debug.LogWarning($"GardenPrefabs/{prefab.name} ({spec.Id}): {error} Using the garden mesh fallback.", prefab);
            return null;
        }

        // Fit all parts together, maintaining proportions even for an off-centre, rotated or flat model.
        private static bool TryFit(Bounds bounds, GrayboxAssetSpec spec, out Vector3 offset, out float scale)
        {
            float extent = Mathf.Max(bounds.size.x / spec.WidthMeters, bounds.size.y / spec.HeightMeters,
                bounds.size.z / spec.DepthMeters);
            scale = 1f / extent;
            offset = -scale * new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
            return scale > 0f && AssetDefinition.IsFinite(scale) && IsFinite(offset);
        }

        private static string Validate(GameObject prefab, out Bounds bounds)
        {
            bounds = default;
            bool hasGeometry = false;
            foreach (Component component in prefab.GetComponentsInChildren<Component>(true))
            {
                if (component is Transform || component is MeshFilter || component is LODGroup ||
                    component is Collider || component is Rigidbody || component is Animator || component is Animation) continue;
                if (!(component is MeshRenderer) && !(component is SkinnedMeshRenderer))
                    return "Unexpected model component: " + (component == null ? "missing script" : component.GetType().Name);

                Renderer renderer = (Renderer)component;
                if (!renderer.enabled || !IsActiveUnder(renderer.transform, null)) continue;
                Mesh mesh = MeshFor(renderer);
                if (mesh == null || mesh.vertexCount == 0 || mesh.subMeshCount == 0 || !HasIndices(mesh))
                    return renderer.name + " has no mesh geometry.";
                Material[] materials = renderer.sharedMaterials;
                if (materials.Length < mesh.subMeshCount) return renderer.name + " has missing material slots.";
                foreach (Material material in materials)
                    if (material == null || material.shader == null || !material.shader.isSupported ||
                        material.shader.name == "Hidden/InternalErrorShader")
                        return renderer.name + " has a missing or unsupported material.";

                // A Resources asset has no scene parent. Its matrix includes FBX axis conversion and import scale.
                Bounds part = TransformBounds(renderer is SkinnedMeshRenderer ? renderer.localBounds : mesh.bounds,
                    renderer.transform.localToWorldMatrix);
                if (!IsFinite(part.center) || !IsFinite(part.size)) return renderer.name + " has non-finite bounds.";
                if (hasGeometry) bounds.Encapsulate(part);
                else bounds = part;
                hasGeometry = true;
            }
            return IsFinite(bounds.size) && bounds.size.sqrMagnitude > 0f ? null : "No visible mesh with a usable extent.";
        }

        private static bool HasIndices(Mesh mesh)
        {
            for (int index = 0; index < mesh.subMeshCount; index++)
                if (mesh.GetIndexCount(index) > 0) return true;
            return false;
        }

        private static bool IsFinite(Vector3 value)
        {
            return AssetDefinition.IsFinite(value.x) && AssetDefinition.IsFinite(value.y) && AssetDefinition.IsFinite(value.z);
        }

        internal static Bounds TransformBounds(Bounds local, Matrix4x4 matrix)
        {
            Bounds result = new Bounds(matrix.MultiplyPoint3x4(local.min), Vector3.zero);
            for (int corner = 1; corner < 8; corner++)
            {
                Vector3 point = new Vector3((corner & 1) == 0 ? local.min.x : local.max.x,
                    (corner & 2) == 0 ? local.min.y : local.max.y, (corner & 4) == 0 ? local.min.z : local.max.z);
                result.Encapsulate(matrix.MultiplyPoint3x4(point));
            }
            return result;
        }

        internal static Mesh MeshFor(Renderer renderer)
        {
            if (renderer is SkinnedMeshRenderer skinned) return skinned.sharedMesh;
            return renderer.TryGetComponent(out MeshFilter filter) ? filter.sharedMesh : null;
        }

        // Prefab assets and preview parents can be inactive in the scene even when the model itself is visible.
        internal static bool IsActiveUnder(Transform node, Transform root)
        {
            for (; node != root; node = node.parent)
                if (!node.gameObject.activeSelf) return false;
            return true;
        }

        public bool TryInstantiateUnder(Transform parent)
        {
            GameObject anchor = new GameObject("GardenPrefab");
            anchor.SetActive(false);
            anchor.transform.SetParent(parent, false);
            anchor.transform.localPosition = offset;
            anchor.transform.localScale = Vector3.one * scale;
            try
            {
                GameObject instance = Object.Instantiate(source, anchor.transform, false);
                DisableSimulation(instance);
                anchor.SetActive(true);
                return true;
            }
            catch (UnityException error)
            {
                anchor.SetActive(false);
                anchor.transform.SetParent(null, false);
                if (Application.isPlaying) Object.Destroy(anchor);
                else Object.DestroyImmediate(anchor);
                Debug.LogWarning($"Could not instantiate garden model {source}: {error.Message}. Using the mesh fallback.");
                return false;
            }
        }

        private static void DisableSimulation(GameObject instance)
        {
            // Disable imported physics and animation before activation, including on hidden children.
            foreach (Collider collider in instance.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            foreach (Rigidbody body in instance.GetComponentsInChildren<Rigidbody>(true))
            {
                body.isKinematic = true;
                body.detectCollisions = false;
            }
            foreach (Animator animator in instance.GetComponentsInChildren<Animator>(true)) animator.enabled = false;
            foreach (Animation animation in instance.GetComponentsInChildren<Animation>(true)) animation.enabled = false;
        }
    }
}
