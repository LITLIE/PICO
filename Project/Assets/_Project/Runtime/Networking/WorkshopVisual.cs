using System.Collections.Generic;
using Jiangnan.Domain;
using UnityEngine;

namespace Jiangnan.Networking
{
    public sealed partial class RegisteredAssetPresentation
    {
        private static IList<PresentationBlock> WorkshopAsset(GrayboxAssetSpec spec)
        {
            var parts = new List<PresentationBlock>();
            Color wood = Hex("70402c"), gold = Hex("daa854"), red = Hex("ad3626"), ivory = Hex("f7e3b7");
            if (spec.Id == Workshop.Loom || spec.Id == Workshop.Wheel)
            {
                EditorAssetLibrary.TryGet(StreetKit.Desk, out GrayboxAssetSpec table);
                parts.AddRange(StreetAsset(table));
                if (spec.Id == Workshop.Wheel)
                {
                    parts.Add(Cylinder(new Vector3(0, .824f, 0), .85f, .052f, Hex("375d65")));
                    return parts;
                }
                foreach (float x in new[] { -.52f, .52f })
                    parts.Add(B(new Vector3(x, 1.25f, 0), new Vector3(.055f, .84f, .08f), wood));
                foreach (float y in new[] { .9f, 1.635f })
                    parts.Add(B(new Vector3(0, y, 0), new Vector3(1.22f, .07f, .08f), gold));
                parts.Add(B(new Vector3(0, 1.26f, 0), new Vector3(1, .71f, .036f), ivory));
                for (int i = 0; i < 3; ++i)
                    parts.Add(Cylinder(new Vector3(.7f, .95f, -.23f + i * .22f), .14f, .2f, i == 0 ? red : i == 1 ? gold : wood));
            }
            else if (spec.Id == Workshop.Parade)
            {
                parts.Add(Cylinder(new Vector3(0, .17f, 0), 1.35f, .34f, wood));
                parts.Add(Cylinder(new Vector3(0, .81f, 0), 1.14f, 1.06f, red));
                foreach (float y in new[] { .34f, 1.25f }) parts.Add(Cylinder(new Vector3(0, y, 0), 1.2f, .08f, gold));
                parts.Add(Cylinder(new Vector3(0, 1.33f, 0), 1.17f, .06f, ivory));
                for (int i = 0; i < 16; ++i)
                {
                    float a = 2 * Mathf.PI * i / 16;
                    parts.Add(B(new Vector3(Mathf.Sin(a) * .57f, 1.13f, Mathf.Cos(a) * .57f), Vector3.one * .07f, gold));
                }
            }
            else if (spec.Id == Workshop.Pot)
                parts.Add(Cylinder(new Vector3(0, .015f, 0), .19f, .03f, wood));
            else
            {
                parts.Add(Cylinder(new Vector3(-.42f, .045f, 0), .3f, .09f, wood));
                parts.Add(Cylinder(new Vector3(-.42f, 1.3f, 0), .045f, 2.5f, gold));
                parts.Add(B(new Vector3(0, 2.44f, 0), new Vector3(1.14f, .045f, .055f), gold));
                parts.Add(B(new Vector3(.04f, 1.86f, 0), new Vector3(.83f, 1.11f, .03f), spec.Id == Workshop.Banner ? ivory : Hex("154e60")));
                for (int i = -3; i <= 3; ++i)
                    parts.Add(B(new Vector3(.04f + i * .115f, 1.25f, 0), new Vector3(.048f, .16f, .025f), gold));
            }
            return parts;
        }
    }

    // Only the variable surface is rebuilt. All pieces use the desk/rig shared material and cube.
    internal sealed class WorkshopVisual : MonoBehaviour
    {
        private static readonly Color[] Pigments =
        {
            new Color32(185, 45, 32, 255), new Color32(29, 141, 124, 255), new Color32(247, 177, 47, 255),
            new Color32(43, 76, 153, 255), new Color32(248, 239, 214, 255)
        };
        private WorkshopState state;
        private Transform surface;
        private Mesh vessel, inlay;
        private Mesh cube;
        private Material material;
        private Transform pony;
        private Transform boundModel;
        private readonly List<Vector3> points = new List<Vector3>();
        private readonly List<int> indices = new List<int>();
        private readonly List<Color32> colors = new List<Color32>();
        private static Vector3[] cubeVertices;
        private static int[] cubeTriangles;
        private AudioClip drum;
        private AudioSource sound;
        private float nextPulse;
        private bool viewing;

        public static void Sync(GameObject root, SceneEntity item, Mesh mesh, Material shared, string viewer)
        {
            if (item.craft == null || item.craft.kind == 0) return;
            WorkshopVisual visual = root.GetComponent<WorkshopVisual>();
            if (visual == null) visual = root.AddComponent<WorkshopVisual>();
            visual.viewing = !string.IsNullOrEmpty(viewer) && item.craft.owner == viewer;
            if (Workshop.Same(visual.state, item.craft)) return;
            visual.cube = mesh;
            visual.material = root.transform.Find("GardenMesh_0")?.GetComponent<MeshRenderer>().sharedMaterial ?? shared;
            visual.Rebuild(item);
        }

        private void Rebuild(SceneEntity item)
        {
            bool skinChanged = (state?.skin ?? "") != (item.craft.skin ?? "");
            state = item.craft.Clone();
            if (surface != null) { surface.gameObject.SetActive(false); Destroy(surface.gameObject); }
            if (vessel != null) Destroy(vessel);
            if (inlay != null) Destroy(inlay);
            pony = null;
            surface = new GameObject("Workshop surface").transform;
            surface.SetParent(transform, false);
            bool skin = !string.IsNullOrEmpty(state.skin) && EditorAssetLibrary.TryGet(state.skin, out _);
            foreach (Transform child in transform)
                if (child.name.StartsWith("GardenMesh_")) child.gameObject.SetActive(!skin);
            if (skinChanged && boundModel != null)
            {
                boundModel.gameObject.SetActive(false);
                Destroy(boundModel.gameObject);
                boundModel = null;
            }
            if (skin && boundModel == null && EditorAssetLibrary.TryGet(state.skin, out GrayboxAssetSpec spec))
            {
                boundModel = new GameObject("Bound model").transform;
                boundModel.SetParent(transform, false);
                boundModel.localScale = Vector3.one * Mathf.Min(1.9f / spec.WidthMeters, .85f / spec.DepthMeters, .85f / spec.HeightMeters);
                RuntimeModels.TryBuild(boundModel, state.skin);
            }
            if (state.kind == 1) Embroider(item.assetId == Workshop.Banner, skin);
            else if (state.kind == 2)
            {
                if (item.assetId == Workshop.Pot || !state.done) TurnClay(item.assetId == Workshop.Pot);
            }
            else if (item.assetId == Workshop.Pennant)
            {
                for (int i = 0; i < state.Steps; i++) Emblem(new Vector3(.04f + (i % 2 == 0 ? -.18f : .18f),
                    2.2f - i / 2 * .31f, -.035f), state.trace[i * 2] - '0', Pigments[state.trace[i * 2 + 1] - '0'], .1f);
            }
            else Parade();
            if (points.Count > 0)
            {
                inlay = new Mesh { name = "Workshop inlay" };
                inlay.SetVertices(points);
                inlay.SetTriangles(indices, 0);
                inlay.SetColors(colors);
                inlay.RecalculateNormals();
                Piece("Inlay", inlay, Vector3.zero, Vector3.one, Color.white, Quaternion.identity);
                points.Clear();
                indices.Clear();
                colors.Clear();
            }
        }

        private Transform Piece(string label, Mesh geometry, Vector3 point, Vector3 size, Color tint, Quaternion rotation)
        {
            var part = new GameObject(label);
            part.transform.SetParent(surface, false);
            part.transform.localPosition = point;
            part.transform.localScale = size;
            part.transform.localRotation = rotation;
            part.AddComponent<MeshFilter>().sharedMesh = geometry;
            MeshRenderer renderer = part.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = material;
            if (geometry == cube || material.shader.name != "Jiangnan/Garden Surface")
                RegisteredAssetPresentation.ApplySolidTint(renderer, tint);
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return part.transform;
        }

        // All fixed stitches, motifs and gates share one draw call per workpiece.
        private void Box(Vector3 point, Vector3 size, Color tint, float degrees = 0)
        {
            if (cubeVertices == null) { cubeVertices = cube.vertices; cubeTriangles = cube.triangles; }
            int start = points.Count;
            Color32 pigment = tint;
            pigment.a = 4;
            Quaternion rotation = Quaternion.Euler(0, 0, degrees);
            foreach (Vector3 vertex in cubeVertices)
            {
                points.Add(point + rotation * Vector3.Scale(size, vertex));
                colors.Add(pigment);
            }
            foreach (int index in cubeTriangles) indices.Add(start + index);
        }

        private void Thread(Vector3 a, Vector3 b, Color color, float width)
        {
            Vector3 d = b - a;
            Box((a + b) / 2, new Vector3(d.magnitude + width, width, .018f), color, Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg);
        }

        internal static Vector3 StitchPoint(int index, bool banner = false)
        {
            Vector3 center = banner ? new Vector3(.04f, 1.86f, -.028f) : new Vector3(0, 1.26f, -.036f);
            return center + new Vector3((index % 3 - 1) * .29f, (1 - index / 3) * (banner ? .39f : .26f), 0);
        }

        internal static int PickStitch(Transform loom, Ray ray)
        {
            Vector3 origin = loom.InverseTransformPoint(ray.origin);
            Vector3 direction = loom.InverseTransformVector(ray.direction);
            if (direction.z < .001f) return -1;
            float distance = (StitchPoint(4).z - origin.z) / direction.z;
            if (distance < 0) return -1;
            Vector3 location = origin + direction * distance;
            for (int i = 0; i < 9; ++i)
                if ((StitchPoint(i) - location).sqrMagnitude <= .0121f) return i;
            return -1;
        }

        private void Embroider(bool banner, bool bound)
        {
            Vector3 Node(int i) => StitchPoint(i, banner);
            if (bound) Box(new Vector3(0, 1.26f, 0), new Vector3(1, .71f, .036f), Pigments[4]);
            if (!banner) for (int i = 0; i < 9; ++i)
                Box(Node(i), Vector3.one * .034f, i == state.NextPoint ? Pigments[2] : new Color(.28f, .25f, .18f), 45);
            for (int i = 0; i < state.Steps; i++)
            {
                Vector3 point = Node(state.trace[i * 2] - '0') - Vector3.forward * (.003f + i * .001f);
                Color color = Pigments[state.trace[i * 2 + 1] - '0'];
                Box(point, new Vector3(.066f, .066f, .055f), color, 45);
                if (i > 0)
                {
                    Vector3 previous = Node(state.trace[i * 2 - 2] - '0');
                    previous.z = point.z;
                    Thread(previous, point, color, .026f);
                }
            }
            if (state.hint && !state.Complete && state.Steps > 0)
                Thread(Node(state.trace[state.trace.Length - 2] - '0'), Node(state.NextPoint), Pigments[2], .012f);
        }

        private void TurnClay(bool product)
        {
            const int slices = 32;
            const int rings = 18;
            var vertices = new Vector3[rings * slices];
            var triangles = new int[(rings - 1) * slices * 6];
            var glaze = new Color32[vertices.Length];
            float height = state.pattern == 1 ? .34f : state.pattern == 2 ? .57f : .74f;
            for (int ring = 0; ring < rings; ring++)
            {
                int section = Mathf.Clamp(ring <= 8 ? ring - 1 : 16 - ring, 0, 7);
                float radius = ring == 0 || ring == 17 ? 0 : (state.contour[section] - '0') * .034f;
                if (ring >= 9) radius = Mathf.Max(0, radius - .021f);
                for (int i = 0; i < slices; i++)
                {
                    float angle = 2 * Mathf.PI * i / slices;
                    int index = ring * slices + i;
                    vertices[index] = new Vector3(Mathf.Sin(angle) * radius, .026f + section * height / 7 +
                        (ring >= 9 && section == 0 ? .04f : 0), Mathf.Cos(angle) * radius);
                    Color baseColor = Pigments[state.color];
                    Color32 pigment = ring == 8 || ring == 9 ? Pigments[2] :
                        Color.Lerp(baseColor, Pigments[4], ring > 9 ? .07f : .19f);
                    pigment.a = 7;
                    glaze[index] = pigment;
                    if (ring == rings - 1) continue;
                    int adjacent = ring * slices + (i + 1) % slices;
                    int offset = index * 6;
                    triangles[offset] = index;
                    triangles[offset + 1] = adjacent;
                    triangles[offset + 2] = index + slices;
                    triangles[offset + 3] = adjacent;
                    triangles[offset + 4] = adjacent + slices;
                    triangles[offset + 5] = index + slices;
                }
            }
            vessel = new Mesh { name = "Hand turned clay", vertices = vertices, triangles = triangles, colors32 = glaze };
            vessel.RecalculateNormals();
            vessel.RecalculateBounds();
            float y = product ? 0 : .85f;
            Piece("Vessel", vessel, Vector3.up * y, Vector3.one, Pigments[state.color], Quaternion.Euler(0, 30 * state.rotation, 0));
            float a = state.rotation * 30 * Mathf.Deg2Rad;
            float r = (state.contour[4] - '0') * .034f;
            Box(new Vector3(-Mathf.Sin(a) * r, y + .026f + 4 * height / 7, -Mathf.Cos(a) * r), Vector3.one * .044f, Pigments[2], 45);
            if (state.hint && !state.done)
            {
                float radius = (state.contour[state.section] - '0') * .034f;
                float level = y + .026f + state.section * height / 7;
                foreach (int side in new[] { -1, 1 })
                    Box(new Vector3(side * (radius + .035f), level, 0), new Vector3(.04f, .04f, .015f), Pigments[2], 45);
            }
        }

        private void Emblem(Vector3 center, int id, Color color, float size)
        {
            if (id == 0)
            {
                for (int i = 0; i < 10; ++i)
                {
                    float angle = i * Mathf.PI / 5;
                    Vector3 spoke = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle), 0);
                    Box(center + spoke * size * .7f, new Vector3(size * .28f, size * .5f, .018f), color, i * 36);
                }
                Box(center, new Vector3(size * .44f, size * .44f, .02f), color, 45);
            }
            else if (id == 1)
            {
                Thread(center + new Vector3(-size, -size / 2), center + Vector3.up * size * .65f, color, size * .35f);
                Thread(center + new Vector3(size, -size / 2), center + Vector3.up * size * .65f, color, size * .35f);
            }
            else foreach (int side in new[] { -1, 1 }) Box(center + Vector3.right * side * size * .54f,
                new Vector3(size * .72f, size * .72f, .024f), color, 45);
        }

        private Vector3 RoutePoint(float t)
        {
            if (state.route == 2) return new Vector3(Mathf.Cos(t * 2 * Mathf.PI) * .61f, 1.4f, Mathf.Sin(t * 2 * Mathf.PI) * .4f);
            return new Vector3((t - .5f) * 1.28f, 1.4f, state.route == 0 ? 0 : Mathf.Sin(t * 2 * Mathf.PI) * .3f);
        }

        private void Parade()
        {
            for (int i = 0; i < 6; ++i)
            {
                Vector3 p = RoutePoint(i / (state.route == 2 ? 6f : 5f));
                float level = .43f + (state.route == 2 ? .32f - p.z * .47f : i % 2 * .07f);
                Box(p + Vector3.up * (level * .5f - .09f), new Vector3(.015f, level + .18f, .015f), Pigments[2]);
                Vector3 flag = p + Vector3.up * level;
                Box(flag, new Vector3(.203f, .26f, .015f), i < state.Steps ? Pigments[0] : Pigments[3]);
                if (i == state.Steps) Box(flag + Vector3.up * .145f, new Vector3(.23f, .025f, .024f), Pigments[2]);
                Emblem(flag - Vector3.forward * .025f, state.Next[i] - '0', i < state.Steps ? Pigments[2] : Pigments[4], .086f);
            }
            pony = new GameObject("Procession horse").transform;
            pony.SetParent(surface, false);
            void Part(Vector3 at, Vector3 size, Color pigment, float angle = 0) =>
                Piece("Horse", cube, at, size, pigment, Quaternion.Euler(0, 0, angle)).SetParent(pony, false);
            Part(Vector3.zero, new Vector3(.19f, .093f, .08f), Pigments[0]);
            Part(new Vector3(.079f, .065f, 0), new Vector3(.055f, .13f, .057f), Pigments[0], -20);
            Part(new Vector3(.125f, .109f, 0), new Vector3(.09f, .046f, .058f), Pigments[0], -16);
            Part(new Vector3(-.116f, -.02f, 0), new Vector3(.031f, .134f, .026f), Pigments[3], -25);
            Part(new Vector3(-.01f, .05f, 0), new Vector3(.086f, .025f, .093f), Pigments[2]);
            foreach (int side in new[] { -1, 1 })
                Part(new Vector3(side * .066f, -.077f, 0), new Vector3(.026f, .106f, .04f), Pigments[3], side * 12);
        }

        private void Update()
        {
            if (pony == null || state == null) return;
            bool active = !string.IsNullOrEmpty(state.owner);
            float pulse = Time.unscaledTime * state.Bpm / 60f;
            float t = Mathf.Min(state.Steps, 5) / (state.route == 2 ? 6f : 5f);
            pony.localPosition = RoutePoint(t) + Vector3.up * (.105f + (active ? .045f * Mathf.Abs(Mathf.Sin(pulse * Mathf.PI)) : 0)) - Vector3.forward * .095f;
            if (!active || !viewing || Time.unscaledTime < nextPulse) return;
            nextPulse = Time.unscaledTime + 60f / state.Bpm;
            if (sound == null)
            {
                sound = gameObject.AddComponent<AudioSource>();
                sound.playOnAwake = false;
                drum = AudioClip.Create("Festival drum", 6000, 1, 24000, false);
                var samples = new float[6000];
                for (int i = 0; i < samples.Length; i++)
                {
                    float time = i / 24000f;
                    samples[i] = .32f * Mathf.Sin(2 * Mathf.PI * (155 - 220 * time) * time) * Mathf.Exp(-18 * time);
                }
                drum.SetData(samples, 0);
            }
            sound.PlayOneShot(drum);
        }

        private void OnDestroy()
        {
            if (vessel != null) Destroy(vessel);
            if (inlay != null) Destroy(inlay);
            if (drum != null) Destroy(drum);
        }
    }
}
