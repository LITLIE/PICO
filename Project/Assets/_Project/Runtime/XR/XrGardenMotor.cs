using Jiangnan.Domain;
using UnityEngine;

namespace Jiangnan.XR
{
    // Owns only the unit-scale XR Origin and walking proxies; never submits an editor command.
    public sealed class XrGardenMotor
    {
        public const int TraversalLayer = 10;
        private readonly Transform origin;
        private readonly Camera camera;
        private readonly CharacterController controller;
        private GameObject collisionRoot;
        private SpaceDocument document;
        private Vector3 lastSafeFeet;
        private Vector3 renderOrigin;
        private bool active;

        public CharacterController Controller => controller;

        public XrGardenMotor(Transform xrOrigin, Camera trackingCamera)
        {
            origin = xrOrigin;
            origin.gameObject.layer = TraversalLayer;
            camera = trackingCamera;
            controller = origin.gameObject.AddComponent<CharacterController>();
            controller.enabled = false;
            controller.radius = VisitorSafety.BodyRadiusMeters;
            controller.height = VisitorSafety.BodyHeightMeters;
            controller.skinWidth = 0.015f;
            controller.stepOffset = 0f;
            controller.slopeLimit = 0f;
            controller.minMoveDistance = 0f;
        }

        public void Rebuild(SpaceDocument committed, Transform meterRoot, Vector3 offset = default)
        {
            document = committed;
            renderOrigin = offset;
            if (collisionRoot != null)
            {
                collisionRoot.SetActive(false);
                Object.Destroy(collisionRoot);
            }
            collisionRoot = new GameObject("Committed garden traversal proxies");
            collisionRoot.transform.SetParent(meterRoot, false);
            foreach (SceneEntity entity in document.entities)
            {
                if (!EditorAssetLibrary.Catalog.TryGet(entity.assetId, out AssetDefinition asset)) continue;
                if (!asset.BlocksGroundTraversal) continue;
                Vector3 local = Vector(entity.transform.positionMeters) - renderOrigin;
                float range = 45f + (asset.HalfWidthMeters + asset.HalfDepthMeters) * entity.transform.uniformScale;
                if (WorldMap.IsOpen(document) && (Mathf.Abs(local.x) > range || Mathf.Abs(local.z) > range)) continue;
                GameObject proxy = new GameObject("Walk " + entity.entityId);
                proxy.layer = TraversalLayer;
                proxy.transform.SetParent(collisionRoot.transform, false);
                proxy.transform.localPosition = local;
                proxy.transform.localRotation = Quaternion.Euler(0f, entity.transform.yawDegrees, 0f);
                proxy.transform.localScale = Vector3.one * entity.transform.uniformScale;
                foreach (TraversalBox box in GardenTraversal.LocalBoxes(asset))
                {
                    BoxCollider collider = proxy.AddComponent<BoxCollider>();
                    collider.center = Vector(box.Center);
                    collider.size = Vector(box.Size);
                }
            }
            if (!WorldMap.IsOpen(document))
            {
                const float edge = 6f;
                AddBoundary("east", new Vector3(edge, 1.5f, 0f), new Vector3(0.5f, 3f, 12f));
                AddBoundary("west", new Vector3(-edge, 1.5f, 0f), new Vector3(0.5f, 3f, 12f));
                AddBoundary("north", new Vector3(0f, 1.5f, edge), new Vector3(12f, 3f, 0.5f));
                AddBoundary("south", new Vector3(0f, 1.5f, -edge), new Vector3(12f, 3f, 0.5f));
            }
            collisionRoot.SetActive(active);
            if (active) FilterSelectionAndMenuColliders();
        }

        private void AddBoundary(string name, Vector3 position, Vector3 size)
        {
            GameObject boundary = new GameObject("Courtyard boundary " + name);
            boundary.layer = TraversalLayer;
            boundary.transform.SetParent(collisionRoot.transform, false);
            boundary.transform.localPosition = position;
            boundary.AddComponent<BoxCollider>().size = size;
        }

        public void SetActive(bool value)
        {
            active = value;
            controller.enabled = false;
            if (collisionRoot != null) collisionRoot.SetActive(value);
            if (!value) return;
            lastSafeFeet = Feet;
            AlignCapsule();
            controller.enabled = true;
            FilterSelectionAndMenuColliders();
            Physics.SyncTransforms();
        }

        public bool ConstrainTrackedMotion()
        {
            if (!active || document == null) return false;
            Vector3 feet = Feet;
            Vector3 delta = feet - lastSafeFeet;
            if (delta.sqrMagnitude < 0.00000001f) return false;
            PositionMeters safe = GardenTraversal.Slide(EditorAssetLibrary.Catalog, document.entities,
                Position(lastSafeFeet), Position(delta), out bool blocked, document);
            if (blocked)
            {
                controller.enabled = false;
                origin.position += Vector(safe) - feet;
                AlignCapsule();
                controller.enabled = true;
                FilterSelectionAndMenuColliders();
            }
            lastSafeFeet = Vector(safe);
            return blocked;
        }

        public bool Move(Vector3 horizontalDelta)
        {
            if (!active || document == null) return false;
            horizontalDelta.y = 0f;
            Vector3 before = Feet;
            PositionMeters safe = GardenTraversal.Slide(EditorAssetLibrary.Catalog, document.entities,
                Position(before), Position(horizontalDelta), out bool blocked, document);
            Vector3 requested = Vector(safe) - before;
            AlignCapsule();
            Physics.SyncTransforms();
            // CharacterController.Move performs a swept capsule collision query, rather than teleporting a transform.
            controller.Move(requested);
            Vector3 after = Feet;
            if (VisitorSafety.ValidateStandingPosition(EditorAssetLibrary.Catalog, document.entities, Position(after), document) != null)
            {
                controller.enabled = false;
                origin.position += before - after;
                controller.enabled = true;
                FilterSelectionAndMenuColliders();
                blocked = true;
            }
            lastSafeFeet = Feet;
            return blocked || (Feet - before - horizontalDelta).sqrMagnitude > 0.0001f;
        }

        private void AlignCapsule()
        {
            Vector3 tracked = origin.InverseTransformPoint(camera.transform.position);
            controller.center = new Vector3(tracked.x, VisitorSafety.BodyHeightMeters * 0.5f, tracked.z);
        }

        private void FilterSelectionAndMenuColliders()
        {
            foreach (Collider collider in Object.FindObjectsOfType<Collider>())
                if (collider != controller && collider.gameObject.layer != TraversalLayer)
                    Physics.IgnoreCollision(controller, collider, true);
        }

        public void Dispose()
        {
            if (collisionRoot != null) { collisionRoot.SetActive(false); Object.Destroy(collisionRoot); }
            if (controller != null) { controller.enabled = false; Object.Destroy(controller); }
        }

        private Vector3 Feet => new Vector3(camera.transform.position.x, 0f, camera.transform.position.z) + renderOrigin;
        private static Vector3 Vector(PositionMeters value) => new Vector3(value.x, value.y, value.z);
        private static PositionMeters Position(Vector3 value) => new PositionMeters(value.x, 0f, value.z);
    }
}
