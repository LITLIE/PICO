using System;
using System.IO;
using Jiangnan.Domain;
using Jiangnan.Networking;
using UnityEngine;

namespace Jiangnan.Validation
{
    [DefaultExecutionOrder(-120)]
    public sealed class GardenPresentationAudit : MonoBehaviour
    {
        private const string ReportArgument = "--garden-audit-report";
        private const int Width = 1200;
        private const int Height = 800;

        private void Start()
        {
            string[] arguments = Environment.GetCommandLineArgs();
            int argumentIndex = Array.IndexOf(arguments, ReportArgument);
            if (argumentIndex < 0 || argumentIndex >= arguments.Length - 1) return;
            string reportPath = Path.GetFullPath(arguments[argumentIndex + 1]);
            if (!reportPath.StartsWith(@"D:\VR_PICO\Documents\TestEvidence\XrViewSmoke\", StringComparison.OrdinalIgnoreCase) ||
                !reportPath.EndsWith("-Garden.json", StringComparison.OrdinalIgnoreCase))
                throw new IOException("Artwork diagnostic output must stay inside the workspace evidence directory.");
            Report report = new Report { buildGuid = Application.buildGUID, startedUtc = DateTime.UtcNow.ToString("o") };
            try { Audit(report, reportPath); report.status = "PASSED"; }
            catch (Exception exception) { report.status = "FAILED"; report.error = exception.ToString(); Debug.LogException(exception); }
            finally
            {
                report.finishedUtc = DateTime.UtcNow.ToString("o");
                File.WriteAllText(reportPath, JsonUtility.ToJson(report, true));
            }
        }

        private static void Audit(Report report, string reportPath)
        {
            RegisteredAssetPresentation presentation = RegisteredAssetPresentation.CreateDefault();
            GameObject source = GameObject.CreatePrimitive(PrimitiveType.Cube);
            source.SetActive(false);
            Mesh cube = source.GetComponent<MeshFilter>().sharedMesh;
            Material defaultMaterial = source.GetComponent<MeshRenderer>().sharedMaterial;
            Material floorMaterial = RegisteredAssetPresentation.CreateSolidMaterial();
            Require(floorMaterial != null, "The compatible courtyard surface shader is unavailable.");
            GameObject stage = new GameObject("Isolated Garden Presentation Audit Stage");
            stage.transform.position = new Vector3(0f, -60f, 0f);
            try
            {
                report.assets = new ModelInfo[EditorAssetLibrary.Items.Count];
                int maximumTriangles = 0;
                for (int index = 0; index < report.assets.Length; index++)
                {
                    GrayboxAssetSpec spec = EditorAssetLibrary.Items[index];
                    GameObject first = new GameObject(spec.Id);
                    first.transform.SetParent(stage.transform, false);
                    first.SetActive(false);
                    presentation.Build(first.transform, spec.Id, spec, cube, defaultMaterial);
                    GameObject repeated = new GameObject("Repeated " + spec.Id);
                    repeated.transform.SetParent(stage.transform, false);
                    repeated.SetActive(false);
                    presentation.Build(repeated.transform, spec.Id, spec, cube, defaultMaterial);
                    MeshFilter[] filters = first.GetComponentsInChildren<MeshFilter>(true);
                    Require(filters.Length == 1, spec.Id + " did not use a single baked mesh surface.");
                    Mesh mesh = filters[0].sharedMesh;
                    Mesh baked = Resources.Load<Mesh>(RegisteredAssetPresentation.BakedResourceKey(spec.Id));
                    Require(mesh == baked && mesh == repeated.GetComponentInChildren<MeshFilter>(true).sharedMesh,
                        spec.Id + " failed baked asset/instance sharing.");
                    MeshRenderer renderer = filters[0].GetComponent<MeshRenderer>();
                    Require(renderer.sharedMaterial.shader.name == "Jiangnan/Garden Surface" && renderer.sharedMaterial.shader.isSupported &&
                        renderer.sharedMaterial == repeated.GetComponentInChildren<MeshRenderer>(true).sharedMaterial,
                        spec.Id + " failed shared material and supported shader checks.");
                    Require(mesh.subMeshCount == 1 && mesh.vertexCount > 0 && mesh.colors32.Length == mesh.vertexCount,
                        spec.Id + " is missing baked vertex pigment or submesh geometry.");
                    Bounds bounds = mesh.bounds;
                    Require(bounds.min.x >= -spec.WidthMeters / 2f - 0.001f && bounds.max.x <= spec.WidthMeters / 2f + 0.001f &&
                        bounds.min.z >= -spec.DepthMeters / 2f - 0.001f && bounds.max.z <= spec.DepthMeters / 2f + 0.001f &&
                        Mathf.Abs(bounds.min.y) < 0.001f && bounds.max.y <= spec.HeightMeters + 0.001f,
                        spec.Id + " is not grounded or exceeds the catalog envelope: " + bounds);
                    int triangleCount = (int)mesh.GetIndexCount(0) / 3;
                    maximumTriangles = Mathf.Max(maximumTriangles, triangleCount);
                    System.Collections.Generic.HashSet<Color32> pigments = new System.Collections.Generic.HashSet<Color32>(mesh.colors32);
                    report.assets[index] = new ModelInfo { id = spec.Id, triangles = triangleCount, vertices = mesh.vertexCount,
                        uniquePigments = pigments.Count, size = bounds.size };
                }
                report.worstCaseAssetTrianglesAt60 = maximumTriangles * 60;
                Require(report.worstCaseAssetTrianglesAt60 < 200000, "The maximum asset-only triangle bound exceeds the starting budget.");
                Font font = Resources.Load<Font>("NotoSansCJKsc-Regular");
                report.chineseFontLoaded = font != null && font.dynamic && font.HasCharacter('咫') && font.HasCharacter('闕') && font.HasCharacter('园');
                Require(report.chineseFontLoaded, "The packaged CJK font did not load with expected Chinese glyphs.");

                SpaceDocument layout = JiangnanCourtyardTemplate.CreateReference(false);
                foreach (SceneEntity entity in layout.entities)
                {
                    if (!EditorAssetLibrary.TryGet(entity.assetId, out GrayboxAssetSpec spec)) throw new InvalidOperationException(entity.assetId);
                    Transform root = BuildSceneAsset(stage.transform, spec, entity.transform, presentation, cube, defaultMaterial);
                    if (entity.entityId == JiangnanCourtyardTemplate.WindowHostEntityId)
                    {
                        MeshCollider wall = root.gameObject.AddComponent<MeshCollider>();
                        wall.sharedMesh = root.GetComponentInChildren<MeshFilter>().sharedMesh;
                        Physics.SyncTransforms();
                        ThroughWindowChallengeConfig configuration = JiangnanCourtyardTemplate.CreateChallengeConfig(layout);
                        Vector3 observer = stage.transform.TransformPoint(new Vector3(0f, 1.6f, 0f));
                        foreach (PositionMeters sample in configuration.TargetSamples)
                        {
                            Vector3 target = stage.transform.TransformPoint(new Vector3(sample.x, sample.y, sample.z));
                            if (!wall.Raycast(new Ray(observer, (target - observer).normalized), out _, (target - observer).magnitude))
                                report.towerRaysClearOfVisualGate++;
                        }
                        Vector3 outsideHole = root.TransformPoint(new Vector3(spec.WidthMeters * 0.45f, spec.HeightMeters * 0.65f, -2f));
                        Require(report.towerRaysClearOfVisualGate == 9 && wall.Raycast(new Ray(outsideHole, root.forward), out _, 4f),
                            "Visual mesh does not reveal all reference rays or incorrectly opens through the adjacent plaster.");
                        foreach (int side in new[] { -1, 1 })
                        {
                            Vector3 origin = root.TransformPoint(new Vector3(0f, spec.HeightMeters * 0.45f, side * 2f));
                            Vector3 inward = -side * root.forward;
                            Require(wall.Raycast(new Ray(origin + root.right * (spec.WidthMeters * 0.43f), inward), out RaycastHit plaster, 4f),
                                "Missing outer face of the gate.");
                            for (int index = 0; index < 12; index++)
                            {
                                float angle = (index * 2 + 4.5f) * Mathf.PI / 32f;
                                Vector3 stone = origin + root.right * (spec.WidthMeters * 0.323f * Mathf.Cos(angle)) +
                                    root.up * (spec.HeightMeters * 0.467f * Mathf.Sin(angle));
                                Require(wall.Raycast(new Ray(stone, inward), out RaycastHit trim, 4f) && trim.distance < plaster.distance - 0.002f,
                                    "A stone on the arch is buried inside the plaster.");
                                report.projectingTrimSamples++;
                            }
                        }
                    }
                }
                EditorAssetLibrary.TryGet(JiangnanCourtyardTemplate.FarTowerBackdropAssetId, out GrayboxAssetSpec tower);
                BuildSceneAsset(stage.transform, tower, new EntityTransform { positionMeters = new PositionMeters(0f, 0f, 8f), uniformScale = 1f },
                    presentation, cube, defaultMaterial);
                AddDisplayGround(stage.transform, cube, floorMaterial);
                report.overview = Render(stage.transform, reportPath, "-Overview.png", new Vector3(10.6f, 11.5f, -14.2f), new Vector3(0f, 0.25f, 1.0f), true);
                report.window = Render(stage.transform, reportPath, "-Window.png", new Vector3(0f, 1.6f, 0f), new Vector3(0f, 1.76f, 6f), false);
                report.pavilion = Render(stage.transform, reportPath, "-Pavilion.png", new Vector3(-2.45f, 1.55f, -2.55f), new Vector3(-3.42f, 1.2f, 0.7f), false);
                report.shore = Render(stage.transform, reportPath, "-Shore.png", new Vector3(1.12f, 1.35f, -0.92f), new Vector3(2.5f, 0.18f, -2.58f), false);
                report.bamboo = Render(stage.transform, reportPath, "-Bamboo.png", new Vector3(0.88f, 1.54f, -1.2f), new Vector3(3.42f, 1.05f, 1.45f), false);
                report.paving = Render(stage.transform, reportPath, "-Paving.png", new Vector3(-2.65f, 1.5f, -2.63f), new Vector3(-3.4f, 0.05f, -1.35f), false);
                SpaceDocument obstructed = JiangnanCourtyardTemplate.CreateReference(true);
                SceneEntity blocker = obstructed.entities.Find(e => e.entityId == JiangnanCourtyardTemplate.BlockedRockEntityId);
                EditorAssetLibrary.TryGet(blocker.assetId, out GrayboxAssetSpec rockSpec);
                Transform rock = BuildSceneAsset(stage.transform, rockSpec, blocker.transform, presentation, cube, defaultMaterial);
                MeshCollider rockSurface = rock.gameObject.AddComponent<MeshCollider>();
                rockSurface.sharedMesh = rock.GetComponentInChildren<MeshFilter>().sharedMesh;
                Physics.SyncTransforms();
                ThroughWindowChallengeConfig task = JiangnanCourtyardTemplate.CreateChallengeConfig(obstructed);
                var result = ThroughWindowChallengeEvaluator.Evaluate(task, new PositionMeters(0f, 1.6f, 0f), 0f, 0f,
                    JiangnanCourtyardTemplate.CreateOcclusionProxies(obstructed));
                report.proxyVisibleWithRock = result.VisibleSampleCount;
                Vector3 eye = stage.transform.TransformPoint(new Vector3(0f, 1.6f, 0f));
                foreach (var sample in task.TargetSamples)
                {
                    Vector3 delta = stage.transform.TransformPoint(new Vector3(sample.x, sample.y, sample.z)) - eye;
                    if (!rockSurface.Raycast(new Ray(eye, delta.normalized), out _, delta.magnitude)) report.meshVisibleWithRock++;
                }
                report.blockedWindow = Render(stage.transform, reportPath, "-BlockedWindow.png", new Vector3(0f, 1.6f, 0f), new Vector3(0f, 1.76f, 6f), false);
                rock.gameObject.SetActive(false);
                stage.transform.localScale = Vector3.one * GardenSpaceMapper.MiniatureScale;
                report.miniatureWidthMeters = 12f * stage.transform.lossyScale.x;
                report.miniature = Render(stage.transform, reportPath, "-Miniature.png", new Vector3(3f, 10.8f, -9.7f), new Vector3(0f, 0.65f, 0f), false);
                Require(result.Kind == ThroughWindowResultKind.Occluded && result.MainOccluderEntityId == blocker.entityId &&
                    report.meshVisibleWithRock < task.MinimumVisibleSamples && report.meshVisibleWithRock == report.proxyVisibleWithRock,
                    "At the reference pose the visible rock and task proxy disagree about the blocked tower samples.");
            }
            finally
            {
                Destroy(stage);
                Destroy(source);
                Destroy(floorMaterial);
                presentation.Dispose();
            }
        }

        private static Transform BuildSceneAsset(Transform parent, GrayboxAssetSpec spec, EntityTransform pose,
            RegisteredAssetPresentation presentation, Mesh cube, Material defaultMaterial)
        {
            Transform root = new GameObject(spec.DisplayName).transform;
            root.SetParent(parent, false);
            root.localPosition = new Vector3(pose.positionMeters.x, pose.positionMeters.y, pose.positionMeters.z);
            root.localRotation = Quaternion.Euler(0f, pose.yawDegrees, 0f);
            root.localScale = Vector3.one * pose.uniformScale;
            presentation.Build(root, spec.Id, spec, cube, defaultMaterial);
            return root;
        }

        private static void AddDisplayGround(Transform parent, Mesh shape, Material surface)
        {
            AddDisplaySlab(parent, shape, surface, new Vector3(0f, -0.025f, 0f), new Vector3(12f, 0.05f, 12f), Color.white, true);
            AddDisplaySlab(parent, shape, surface, new Vector3(0f, -0.38f, 0f), new Vector3(13f, 0.22f, 13f), new Color(0.28f, 0.36f, 0.32f));
            AddDisplaySlab(parent, shape, surface, new Vector3(0f, -0.53f, 2.2f), new Vector3(200f, 0.1f, 200f), new Color(0.78f, 0.80f, 0.75f));
        }

        private static void AddDisplaySlab(Transform parent, Mesh shape, Material surface, Vector3 center, Vector3 size,
            Color color, bool groundDetail = false)
        {
            GameObject slab = new GameObject("Staged Photography Ground");
            slab.transform.SetParent(parent, false);
            slab.transform.localPosition = center;
            slab.transform.localScale = size;
            slab.AddComponent<MeshFilter>().sharedMesh = shape;
            MeshRenderer renderer = slab.AddComponent<MeshRenderer>();
            renderer.sharedMaterial = surface;
            if (groundDetail) RegisteredAssetPresentation.ApplyGroundTint(renderer);
            else RegisteredAssetPresentation.ApplySolidTint(renderer, color);
        }

        private static string Render(Transform stage, string reportPath, string suffix, Vector3 position, Vector3 target, bool orthographic)
        {
            GameObject cameraObject = new GameObject("Garden Model Evidence Camera");
            cameraObject.transform.SetParent(stage, false);
            cameraObject.transform.localPosition = position;
            cameraObject.transform.localRotation = Quaternion.LookRotation(target - position);
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.77f, 0.83f, 0.82f);
            camera.nearClipPlane = 0.04f;
            camera.farClipPlane = 45f;
            camera.orthographic = orthographic;
            camera.orthographicSize = 8.25f;
            camera.fieldOfView = 54f;
            RenderTexture previous = RenderTexture.active;
            RenderTexture texture = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 2 };
            Texture2D capture = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            try
            {
                camera.targetTexture = texture;
                camera.Render();
                RenderTexture.active = texture;
                capture.ReadPixels(new Rect(0f, 0f, Width, Height), 0, 0);
                capture.Apply(false);
                System.Collections.Generic.HashSet<Color32> colors = new System.Collections.Generic.HashSet<Color32>(capture.GetPixels32());
                Require(colors.Count > 18, "The staged camera returned a blank/non-detailed render.");
                foreach (Color32 color in colors)
                    Require(color.r < 245 || color.g > 25 || color.b < 245, "A staged surface rendered with the unsupported-shader pink sentinel.");
                string path = reportPath.Substring(0, reportPath.Length - "-Garden.json".Length) + suffix;
                File.WriteAllBytes(path, capture.EncodeToPNG());
                return path;
            }
            finally
            {
                camera.targetTexture = null;
                RenderTexture.active = previous;
                texture.Release();
                Destroy(texture);
                Destroy(capture);
                Destroy(cameraObject);
            }
        }

        private static void Require(bool condition, string error)
        {
            if (!condition) throw new InvalidOperationException(error);
        }

        [Serializable]
        private sealed class Report
        {
            public string buildGuid;
            public string startedUtc;
            public string finishedUtc;
            public string status;
            public string error;
            public ModelInfo[] assets;
            public int worstCaseAssetTrianglesAt60;
            public int towerRaysClearOfVisualGate;
            public int projectingTrimSamples, meshVisibleWithRock, proxyVisibleWithRock;
            public float miniatureWidthMeters;
            public string pavilion, shore, bamboo, paving, blockedWindow, miniature;
            public bool chineseFontLoaded;
            public string overview;
            public string window;
            public string boundary = "Staged Unity Windows Player renders and actual baked mesh checks; not Editor UI, headset pixels, PICO frame time or runtime collision acceptance.";
        }

        [Serializable]
        private sealed class ModelInfo
        {
            public string id;
            public int triangles;
            public int vertices;
            public int uniquePigments;
            public Vector3 size;
        }
    }
}
