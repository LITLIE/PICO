using System;
using System.Collections.Generic;
using Jiangnan.Domain;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Jiangnan.Networking
{
    // Both the desktop and XR views render a window onto the same metre coordinates.
    internal sealed class WorldStage : IDisposable
    {
        private readonly GameObject courtyard;
        private readonly Transform root;
        private readonly Mesh cube;
        private readonly Camera camera;
        private readonly Material ground;
        private readonly Material sky;
        private readonly GameObject apron;
        private readonly GameObject marker;
        private readonly Dictionary<long, GameObject> cells = new Dictionary<long, GameObject>();
        private readonly Dictionary<string, GameObject> proxies = new Dictionary<string, GameObject>();
        private readonly HashSet<string> detailed = new HashSet<string>();
        private readonly HashSet<Collider> floors = new HashSet<Collider>();
        private readonly MaterialPropertyBlock properties = new MaterialPropertyBlock();
        private string currentSky;
        public int ActiveTileCount => cells.Count;
        public int DetailCount => detailed.Count;
        public int ResidentLimit { get; set; } = WorldMap.DefaultResidentLimit;
        public Vector3 Origin { get; private set; }
        public bool HasFloor(Collider collider) => floors.Contains(collider);
        public bool IsDetailed(string entityId) => detailed.Contains(entityId);

        public WorldStage(Transform parent, GameObject courtyard, Mesh cube, Material ground, Camera camera)
        {
            this.courtyard = courtyard;
            this.cube = cube;
            this.ground = ground;
            this.camera = camera;
            root = new GameObject("Open world tiles").transform;
            root.SetParent(parent, false);
            apron = BuildBlock("Distant terrain");
            marker = BuildBlock("Extend here");
            marker.SetActive(false);
            Shader shader = Resources.Load<Shader>("WorldPanorama");
            if (shader != null && shader.isSupported)
                sky = new Material(shader) { name = "Jiangnan panorama", hideFlags = HideFlags.DontSave };
        }

        private GameObject BuildBlock(string label)
        {
            GameObject block = new GameObject(label);
            block.transform.SetParent(root, false);
            block.AddComponent<MeshFilter>().sharedMesh = cube;
            var renderer = block.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = ground;
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return block;
        }

        public void Preview(int x, int z, bool show)
        {
            marker.SetActive(show);
            if (!show) return;
            marker.transform.localPosition = new Vector3(WorldMap.Center(x), -.014f, WorldMap.Center(z)) - Origin;
            marker.transform.localScale = new Vector3(9.9f, .03f, 9.9f);
            RegisteredAssetPresentation.ApplySolidTint(marker.GetComponent<Renderer>(), new Color(.28f, .73f, .61f));
        }

        public static Vector3 TileCenter(Vector3 point) => new Vector3(WorldMap.Center(WorldMap.TileAt(point.x)), 0,
            WorldMap.Center(WorldMap.TileAt(point.z)));

        public void Refresh(SpaceDocument document, Vector3 focus, Vector3 origin, int radius, bool miniature, bool overview)
        {
            bool open = WorldMap.IsOpen(document);
            bool dusk = document.environmentPreset == WorldMap.Dusk;
            Origin = open ? origin : Vector3.zero;
            if (courtyard != null) courtyard.SetActive(!open);
            UpdateEnvironment(dusk, miniature, overview, open);
            marker.SetActive(false);
            root.gameObject.SetActive(open);
            detailed.Clear();
            if (!open)
            {
                foreach (GameObject cell in cells.Values) Object.Destroy(cell);
                cells.Clear();
                floors.Clear();
                foreach (GameObject proxy in proxies.Values) Object.Destroy(proxy);
                proxies.Clear();
                return;
            }
            int cx = WorldMap.TileAt(focus.x), cz = WorldMap.TileAt(focus.z);
            var retained = new HashSet<long>();
            var near = new List<SceneEntity>();
            float outerSpan = overview ? 1f / WorldMap.OverviewScale(document) : (2 * radius + 2) * WorldMap.TileSize;
            apron.transform.localScale = new Vector3(outerSpan, .045f, outerSpan);
            apron.transform.localPosition = (overview ? Vector3.zero : TileCenter(focus)) - Origin - Vector3.up * .085f;
            RegisteredAssetPresentation.ApplySolidTint(apron.GetComponent<Renderer>(), dusk ?
                new Color(.26f, .32f, .36f) : new Color(.38f, .53f, .45f));
            foreach (WorldTile tile in document.tiles)
            {
                if (!overview && (Math.Abs((long)tile.x - cx) > radius || Math.Abs((long)tile.z - cz) > radius)) continue;
                long key = WorldMap.Key(tile.x, tile.z);
                retained.Add(key);
                if (!cells.TryGetValue(key, out GameObject cell))
                {
                    cell = BuildBlock("Tile " + tile.x + "," + tile.z);
                    cell.transform.localScale = new Vector3(WorldMap.TileSize, .05f, WorldMap.TileSize);
                    floors.Add(cell.AddComponent<BoxCollider>());
                    cells.Add(key, cell);
                }
                Vector3 center = new Vector3(WorldMap.Center(tile.x), -.025f, WorldMap.Center(tile.z));
                cell.transform.localPosition = center - Origin;
                cell.GetComponent<BoxCollider>().enabled = !tile.loading;
                Color tone = dusk ? new Color(.52f, .54f, .58f, 0) : new Color(.71f, .72f, .65f, 0);
                if (miniature && ((tile.x ^ tile.z) & 1) == 1) tone *= .93f;
                if (tile.loading) tone = new Color(.21f, .33f, .35f, 0);
                properties.SetColor("_Color", tone);
                properties.SetVector("_GroundMeters", new Vector4(WorldMap.TileSize, WorldMap.TileSize, center.x, center.z));
                cell.GetComponent<Renderer>().SetPropertyBlock(properties);
            }
            foreach (long key in new List<long>(cells.Keys))
            {
                if (retained.Contains(key)) continue;
                floors.Remove(cells[key].GetComponent<Collider>());
                cells[key].SetActive(false);
                Object.Destroy(cells[key]);
                cells.Remove(key);
            }
            foreach (SceneEntity entity in document.entities)
            {
                PositionMeters point = entity.transform.positionMeters;
                if (retained.Contains(WorldMap.Key(point))) near.Add(entity);
                else if (EditorAssetLibrary.Catalog.TryGet(entity.assetId, out AssetDefinition asset))
                {
                    float extent = entity.transform.uniformScale * asset.HalfWidthMeters + entity.transform.DepthScale * asset.HalfDepthMeters;
                    float span = (radius + .5f) * WorldMap.TileSize + extent;
                    if (Math.Abs(point.x - WorldMap.Center(cx)) <= span && Math.Abs(point.z - WorldMap.Center(cz)) <= span) near.Add(entity);
                }
            }
            near.Sort((a, b) => Distance(a, focus).CompareTo(Distance(b, focus)));
            var far = new HashSet<string>();
            foreach (SceneEntity entity in near)
            {
                PositionMeters point = entity.transform.positionMeters;
                bool landmark = entity.assetId == StreetKit.Gate || entity.assetId == StreetKit.Stage ||
                    entity.assetId == JiangnanCourtyardTemplate.FarTowerBackdropAssetId || StreetKit.HasInterior(entity.assetId);
                float detailRange = landmark ? 60f : 36f;
                if (detailed.Count < ResidentLimit && (Distance(entity, focus) <= detailRange * detailRange || radius == 0))
                {
                    detailed.Add(entity.entityId);
                    continue;
                }
                if (!EditorAssetLibrary.Catalog.TryGet(entity.assetId, out AssetDefinition asset)) continue;
                far.Add(entity.entityId);
                if (!proxies.TryGetValue(entity.entityId, out GameObject proxy))
                {
                    proxy = BuildBlock("Distant object");
                    RegisteredAssetPresentation.ApplySolidTint(proxy.GetComponent<Renderer>(), new Color(.43f, .51f, .49f));
                    proxies.Add(entity.entityId, proxy);
                }
                float scale = entity.transform.uniformScale;
                proxy.transform.localPosition = new Vector3(point.x, point.y + asset.HeightMeters * scale * .5f, point.z) - Origin;
                proxy.transform.localRotation = Quaternion.Euler(0, entity.transform.yawDegrees, 0);
                proxy.transform.localScale = new Vector3(2 * asset.HalfWidthMeters * scale, asset.HeightMeters * scale,
                    2 * asset.HalfDepthMeters * entity.transform.DepthScale);
            }
            foreach (string id in new List<string>(proxies.Keys))
            {
                if (far.Contains(id)) continue;
                proxies[id].SetActive(false);
                Object.Destroy(proxies[id]);
                proxies.Remove(id);
            }
        }

        private static float Distance(SceneEntity entity, Vector3 focus)
        {
            PositionMeters p = entity.transform.positionMeters;
            return (p.x - focus.x) * (p.x - focus.x) + (p.z - focus.z) * (p.z - focus.z);
        }

        private void UpdateEnvironment(bool dusk, bool miniature, bool overview, bool open)
        {
            if (camera == null || sky == null) return;
            string name = dusk ? "WorldDusk" : "WorldDay";
            if (name != currentSky)
            {
                currentSky = name;
                sky.mainTexture = Resources.Load<Texture2D>(name);
            }
            if (sky.mainTexture == null) return;
            RenderSettings.skybox = sky;
            camera.clearFlags = CameraClearFlags.Skybox;
            RenderSettings.ambientLight = dusk ? new Color(.56f, .57f, .72f) : new Color(.85f, .89f, .90f);
            RenderSettings.fog = open && !miniature && !overview;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogStartDistance = 16f;
            RenderSettings.fogEndDistance = 45f;
            RenderSettings.fogColor = dusk ? new Color(.66f, .56f, .56f) : new Color(.68f, .79f, .77f);
        }

        public void Dispose()
        {
            if (RenderSettings.skybox == sky) RenderSettings.skybox = null;
            if (sky != null) Object.Destroy(sky);
            if (root != null) Object.Destroy(root.gameObject);
        }
    }
}
