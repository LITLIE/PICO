using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Jiangnan.Domain;
using Jiangnan.Networking;
using UnityEngine;

namespace Jiangnan.Validation
{
    [DefaultExecutionOrder(-120)]
    public sealed class GardenPresentationAudit : MonoBehaviour
    {
        public const string FixtureId = "validation.garden.uv";
        private const string ReportArgument = "--garden-audit-report";
        private const int Width = 1200;
        private const int Height = 800;
        private const int MaximumPngBytes = 1024 * 1024;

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
            CheckPngSizeLimit(report);
            RegisteredAssetPresentation presentation = RegisteredAssetPresentation.CreateDefault();
            GameObject source = GameObject.CreatePrimitive(PrimitiveType.Cube);
            source.SetActive(false);
            Mesh cube = source.GetComponent<MeshFilter>().sharedMesh;
            Material defaultMaterial = source.GetComponent<MeshRenderer>().sharedMaterial;
            Material floorMaterial = RegisteredAssetPresentation.CreateSolidMaterial();
            Require(floorMaterial != null, "The compatible courtyard surface shader is unavailable.");
            GameObject stage = new GameObject("Isolated Garden Presentation Audit Stage");
            stage.transform.position = new Vector3(0f, -60f, 0f);
            GameObject auditLightObject = new GameObject("Isolated Garden Presentation Audit Light");
            auditLightObject.transform.SetParent(stage.transform, false);
            auditLightObject.transform.localRotation = Quaternion.Euler(35f, -25f, 0f);
            Light auditLight = auditLightObject.AddComponent<Light>();
            auditLight.type = LightType.Directional;
            auditLight.color = Color.white;
            auditLight.intensity = 1.25f;
            try
            {
                CheckTexturedFixture(stage.transform, presentation, cube, defaultMaterial, report, reportPath);
                var builtins = EditorAssetLibrary.Items.Where(asset => !StaticModel.ValidId(asset.Id)).ToArray();
                report.assets = new ModelInfo[builtins.Length];
                int maximumTriangles = 0;
                for (int index = 0; index < report.assets.Length; index++)
                {
                    GrayboxAssetSpec spec = builtins[index];
                    GameObject first = new GameObject(spec.Id);
                    first.transform.SetParent(stage.transform, false);
                    first.SetActive(false);
                    presentation.Build(first.transform, spec.Id, spec, cube, defaultMaterial);
                    GameObject repeated = new GameObject("Repeated " + spec.Id);
                    repeated.transform.SetParent(stage.transform, false);
                    repeated.SetActive(false);
                    presentation.Build(repeated.transform, spec.Id, spec, cube, defaultMaterial);
                    report.assets[index] = CheckVisuals(first.transform, spec);
                    CheckSharedParts(first, repeated, spec.Id);
                    maximumTriangles = Mathf.Max(maximumTriangles, report.assets[index].triangles);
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
                    if (spec.Id == "builtin.yard.pond" && GardenPrefab.LoadSource(spec.Id) == null)
                    {
                        var pond = new VisualSurface(root);
                        Vector3 origin = root.TransformPoint(Vector3.up);
                        Require(pond.Raycast(new Ray(origin, -root.up), out RaycastHit water, 2f) &&
                            Mathf.Abs(root.InverseTransformPoint(water.point).y - spec.HeightMeters) < 0.001f,
                            "The visible pond surface and the lotus support plane differ.");
                    }
                    if (spec.Id == "builtin.yard.taihu-rock" && GardenPrefab.LoadSource(spec.Id) == null)
                    {
                        var stone = new VisualSurface(root);
                        Vector3 origin = root.TransformPoint(new Vector3(-0.11f, 0.59f, -1f));
                        Require(!stone.Raycast(new Ray(origin, root.forward), out _, 2.5f) &&
                            stone.Raycast(new Ray(origin - root.up * 0.43f * entity.transform.uniformScale, root.forward), out _, 2.5f),
                            "The Taihu stone must have a clear tunnel above a solid foot.");
                    }
                    if (entity.entityId == JiangnanCourtyardTemplate.WindowHostEntityId)
                    {
                        VisualSurface wall = new VisualSurface(root);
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
                        bool bakedArch = GardenPrefab.LoadSource(spec.Id) == null;
                        foreach (int side in new[] { -1, 1 })
                        {
                            Vector3 origin = root.TransformPoint(new Vector3(0f, spec.HeightMeters * 0.45f, side * 2f));
                            Vector3 inward = -side * root.forward;
                            Require(wall.Raycast(new Ray(origin + root.right * (spec.WidthMeters * 0.43f), inward), out RaycastHit plaster, 4f),
                                "Missing outer face of the gate.");
                            // These exact trim locations are specific to the generated stone arch recipe.
                            if (!bakedArch) continue;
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
                presentation.UpdateGroundShade(floorMaterial, layout);
                report.overview = Render(stage.transform, reportPath, "-Overview.png", new Vector3(8.2f, 16.5f, -14.2f), new Vector3(0f, 0.65f, 0.85f), true);
                report.window = Render(stage.transform, reportPath, "-Window.png", new Vector3(0f, 1.6f, 0f), new Vector3(0f, 1.76f, 6f), false);
                report.pavilion = Render(stage.transform, reportPath, "-Pavilion.png", new Vector3(-2.45f, 1.55f, -2.55f), new Vector3(-3.42f, 1.2f, 0.7f), false);
                report.shore = Render(stage.transform, reportPath, "-Shore.png", new Vector3(1.12f, 1.35f, -0.92f), new Vector3(2.5f, 0.18f, -2.58f), false);
                report.bamboo = Render(stage.transform, reportPath, "-Bamboo.png", new Vector3(0.88f, 1.54f, -1.2f), new Vector3(3.42f, 1.05f, 1.45f), false);
                report.paving = Render(stage.transform, reportPath, "-Paving.png", new Vector3(-2.65f, 1.5f, -2.63f), new Vector3(-3.4f, 0.05f, -1.35f), false);
                report.tea = Render(stage.transform, reportPath, "-Tea.png", new Vector3(1.42f, 1.4f, 0.13f), new Vector3(1.93f, 0.65f, 1.13f), false);
                report.plum = Render(stage.transform, reportPath, "-Plum.png", new Vector3(0.27f, 1.58f, 0.23f), new Vector3(-1.12f, 1.62f, -3.44f), false);
                report.pine = Render(stage.transform, reportPath, "-Pine.png", new Vector3(-1.77f, 1.64f, 0.13f), new Vector3(-3.82f, 1.83f, 3.92f), false);
                report.ceramics = Render(stage.transform, reportPath, "-Ceramics.png", new Vector3(1.53f, 1.37f, -3.13f), new Vector3(2.14f, 0.61f, -4.33f), false);
                report.lantern = Render(stage.transform, reportPath, "-Lantern.png", new Vector3(-0.24f, 1.5f, -0.04f), new Vector3(-1.48f, 0.85f, 2.48f), false);
                report.taihu = Render(stage.transform, reportPath, "-Taihu.png", new Vector3(-2.65f, 1.29f, 1.7f), new Vector3(-2.52f, 0.80f, 3.7f), false);
                SpaceDocument obstructed = JiangnanCourtyardTemplate.CreateReference(true);
                SceneEntity blocker = obstructed.entities.Find(e => e.entityId == JiangnanCourtyardTemplate.BlockedRockEntityId);
                EditorAssetLibrary.TryGet(blocker.assetId, out GrayboxAssetSpec rockSpec);
                Transform rock = BuildSceneAsset(stage.transform, rockSpec, blocker.transform, presentation, cube, defaultMaterial);
                VisualSurface rockSurface = new VisualSurface(rock);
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
                presentation.UpdateGroundShade(floorMaterial, obstructed);
                report.blockedWindow = Render(stage.transform, reportPath, "-BlockedWindow.png", new Vector3(0f, 1.6f, 0f), new Vector3(0f, 1.76f, 6f), false);
                rock.gameObject.SetActive(false);
                presentation.UpdateGroundShade(floorMaterial, layout);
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

        private static void CheckTexturedFixture(Transform stage, RegisteredAssetPresentation presentation, Mesh cube,
            Material defaultMaterial, Report report, string reportPath)
        {
            GrayboxAssetSpec spec = new GrayboxAssetSpec(FixtureId, "UV fixture", 2f, 1f, 1f, 1f, 1f);
            GameObject model = new GameObject(FixtureId);
            model.transform.SetParent(stage, false);
            BoxCollider proxy = model.AddComponent<BoxCollider>();
            proxy.center = Vector3.up * 0.5f;
            proxy.size = new Vector3(2f, 1f, 1f);
            Require(Resources.Load<Mesh>(RegisteredAssetPresentation.BakedResourceKey(spec.Id)) != null,
                "The test must exercise prefab precedence over an existing baked mesh.");
            presentation.Build(model.transform, spec.Id, spec, cube, defaultMaterial);
            ModelInfo info = CheckVisuals(model.transform, spec);
            Require(info.prefab && info.renderers == 2 && info.triangles == 24 && (info.size - proxy.size).magnitude < 0.001f &&
                proxy.enabled && model.GetComponentsInChildren<Collider>(true).Length == 3,
                "The scaled two-part UV model did not fit its single active interaction proxy.");
            Renderer[] parts = model.GetComponentsInChildren<Renderer>();
            Require(parts[0].sharedMaterial.mainTexture != null && parts[1].sharedMaterials.Length == 2 &&
                parts[1].sharedMaterials[1].mainTexture == parts[0].sharedMaterial.mainTexture &&
                parts[1].sharedMaterials[1].shader.name == "Standard", "Lost the textured material or PBR slot.");
            report.texturedPrefab = Render(stage, reportPath, "-TexturedPrefab.png", new Vector3(0f, 0.5f, -2f),
                new Vector3(0f, 0.5f, 0f), false);
            MeshRenderer unlitRenderer = null;
            MeshRenderer splitRenderer = null;
            foreach (MeshRenderer renderer in parts.Cast<MeshRenderer>())
            {
                Material[] materials = renderer.sharedMaterials;
                if (materials.Length == 1 && materials[0].shader.name == "Unlit/Texture") unlitRenderer = renderer;
                if (materials.Length == 2 && materials[0].shader.name == "Unlit/Texture" &&
                    materials[1].shader.name == "Standard") splitRenderer = renderer;
            }
            Require(unlitRenderer != null && splitRenderer != null,
                "The UV fixture did not provide separate Unlit and Standard renderers.");
            bool unlitWasEnabled = unlitRenderer.enabled;
            bool splitWasEnabled = splitRenderer.enabled;
            Material[] originalSplitMaterials = splitRenderer.sharedMaterials;
            try
            {
                splitRenderer.enabled = false;
                report.texturedPrefabUnlit = Render(stage, reportPath, "-TexturedPrefab-Unlit.png",
                    new Vector3(0f, 0.5f, -2f), new Vector3(0f, 0.5f, 0f), false);

                unlitRenderer.enabled = false;
                splitRenderer.enabled = splitWasEnabled;
                splitRenderer.sharedMaterials = new[] { originalSplitMaterials[1], originalSplitMaterials[1] };
                report.texturedPrefabStandard = Render(stage, reportPath, "-TexturedPrefab-Standard.png",
                    new Vector3(0f, 0.5f, -2f), new Vector3(0f, 0.5f, 0f), false);
            }
            finally
            {
                unlitRenderer.enabled = unlitWasEnabled;
                splitRenderer.enabled = splitWasEnabled;
                splitRenderer.sharedMaterials = originalSplitMaterials;
            }
            model.SetActive(false);

            GrayboxAssetSpec benchSpec = EditorAssetLibrary.Items.First(asset => asset.Id == "builtin.yard.bench");
            GameObject bench = new GameObject("Registered textured garden bench");
            bench.transform.SetParent(stage, false);
            bench.transform.localPosition = new Vector3(0f, 0f, 10f);
            presentation.Build(bench.transform, benchSpec.Id, benchSpec, cube, defaultMaterial);
            ModelInfo benchInfo = CheckVisuals(bench.transform, benchSpec);
            MeshRenderer benchRenderer = bench.GetComponentInChildren<MeshRenderer>(true);
            Material[] benchMaterials = benchRenderer != null ? benchRenderer.sharedMaterials : Array.Empty<Material>();
            Require(benchInfo.prefab && benchInfo.renderers == 1 && benchInfo.triangles == 704 &&
                benchMaterials.Length == 2 && benchMaterials[0] != null && benchMaterials[1] != null &&
                benchMaterials.All(material => material.shader.name == "Standard" && material.mainTexture != null),
                "The registered garden bench did not retain its textured wood and stone slots.");
            report.texturedBench = Render(stage, reportPath, "-TexturedBench.png", new Vector3(0f, 0.68f, 8.2f),
                new Vector3(0f, 0.34f, 10f), false);
            bench.SetActive(false);

            GrayboxAssetSpec empty = new GrayboxAssetSpec(FixtureId + ".empty", "Empty fixture", 1f, 1f, 1f, 1f, 1f);
            Require(GardenPrefab.LoadSource(empty.Id) != null, "Missing the invalid model fixture.");
            GameObject fallback = new GameObject(empty.Id);
            fallback.transform.SetParent(stage, false);
            fallback.SetActive(false);
            presentation.Build(fallback.transform, empty.Id, empty, cube, defaultMaterial);
            Renderer[] recovered = fallback.GetComponentsInChildren<Renderer>(true);
            Require(recovered.Length == 1 && recovered[0].sharedMaterial.shader.name == "Jiangnan/Garden Surface" &&
                fallback.GetComponentsInChildren<Collider>(true).Length == 0, "Empty model did not recover with the procedural mesh.");
        }

        private static void CheckSharedParts(GameObject source, GameObject instance, string id)
        {
            Renderer[] expected = source.GetComponentsInChildren<Renderer>(true);
            Renderer[] actual = instance.GetComponentsInChildren<Renderer>(true);
            Require(actual.Length == expected.Length && actual.Length > 0, id + " lost part of its renderer hierarchy.");
            for (int index = 0; index < actual.Length; index++)
                Require(actual[index] != expected[index] && GardenPrefab.MeshFor(actual[index]) == GardenPrefab.MeshFor(expected[index]) &&
                    actual[index].sharedMaterials.SequenceEqual(expected[index].sharedMaterials),
                    id + " failed to share the original mesh and material slots on " + actual[index].name);
        }

        internal static ModelInfo CheckVisuals(Transform root, GrayboxAssetSpec spec)
        {
            GameObject prefab = GardenPrefab.LoadSource(spec.Id);
            ModelInfo info = new ModelInfo { id = spec.Id, prefab = prefab != null };
            Renderer[] parts = root.GetComponentsInChildren<Renderer>(true);
            if (prefab != null) CheckSharedParts(prefab, root.gameObject, spec.Id);
            else
            {
                Mesh baked = Resources.Load<Mesh>(RegisteredAssetPresentation.BakedResourceKey(spec.Id));
                Require(parts.Length == 1 && baked != null && GardenPrefab.MeshFor(parts[0]) == baked &&
                    parts[0].transform.localScale == Vector3.one && parts[0].sharedMaterial.shader.name == "Jiangnan/Garden Surface" &&
                    parts[0].sharedMaterial.shader.isSupported, spec.Id + " did not use its baked garden mesh and shader.");
                Require(baked.subMeshCount == 1 && baked.vertexCount > 0 && baked.colors32.Length == baked.vertexCount,
                    spec.Id + " is missing baked vertex pigment or submesh geometry.");
                info.uniquePigments = new HashSet<Color32>(baked.colors32).Count;
            }

            foreach (Collider collider in root.GetComponentsInChildren<Collider>(true))
                Require(collider.transform == root || !collider.enabled, spec.Id + " introduced a second interaction collider.");
            foreach (Rigidbody body in root.GetComponentsInChildren<Rigidbody>(true))
                Require(body.isKinematic && !body.detectCollisions, spec.Id + " introduced a simulated body.");
            Bounds bounds = default;
            foreach (Renderer renderer in parts)
            {
                if (!renderer.enabled || !GardenPrefab.IsActiveUnder(renderer.transform, root)) continue;
                Mesh mesh = GardenPrefab.MeshFor(renderer);
                Bounds part = GardenPrefab.TransformBounds(renderer is SkinnedMeshRenderer ? renderer.localBounds : mesh.bounds,
                    root.worldToLocalMatrix * renderer.transform.localToWorldMatrix);
                if (info.renderers == 0) bounds = part;
                else bounds.Encapsulate(part);
                info.renderers++;
                info.vertices += mesh.vertexCount;
                for (int subMesh = 0; subMesh < mesh.subMeshCount; subMesh++)
                {
                    int indices = (int)mesh.GetIndexCount(subMesh);
                    MeshTopology topology = mesh.GetTopology(subMesh);
                    if (topology == MeshTopology.Triangles) info.triangles += indices / 3;
                    if (topology == MeshTopology.Quads) info.triangles += indices / 2;
                }
            }
            Require(info.triangles > 0 && bounds.min.x >= -spec.WidthMeters / 2f - 0.001f && bounds.max.x <= spec.WidthMeters / 2f + 0.001f &&
                bounds.min.z >= -spec.DepthMeters / 2f - 0.001f && bounds.max.z <= spec.DepthMeters / 2f + 0.001f &&
                Mathf.Abs(bounds.min.y) < 0.001f && bounds.max.y <= spec.HeightMeters + 0.001f,
                spec.Id + " is empty, ungrounded or exceeds the catalog envelope: " + bounds);
            info.size = bounds.size;
            return info;
        }

        // Test only. Keep each part's actual pose, and compare the nearest hit across the entire model.
        private sealed class VisualSurface
        {
            private readonly List<MeshCollider> surfaces = new List<MeshCollider>();

            public VisualSurface(Transform root)
            {
                // A lower-detail wall can close a distant opening. Inspect the near-view geometry for this task.
                HashSet<Renderer> distantParts = new HashSet<Renderer>();
                foreach (LODGroup group in root.GetComponentsInChildren<LODGroup>())
                {
                    if (!group.enabled || group.lodCount < 2) continue;
                    LOD[] levels = group.GetLODs();
                    for (int index = 1; index < levels.Length; index++) distantParts.UnionWith(levels[index].renderers);
                    distantParts.ExceptWith(levels[0].renderers);
                }
                foreach (Renderer renderer in root.GetComponentsInChildren<Renderer>())
                {
                    if (!renderer.enabled || distantParts.Contains(renderer)) continue;
                    GameObject surface = new GameObject("Audit surface");
                    surface.transform.SetParent(renderer.transform, false);
                    MeshCollider collider = surface.AddComponent<MeshCollider>();
                    if (renderer is SkinnedMeshRenderer skinned)
                    {
                        Mesh posed = new Mesh();
                        skinned.BakeMesh(posed);
                        collider.sharedMesh = posed;
                        Destroy(posed); // All audit rays run synchronously before end-of-frame cleanup.
                    }
                    else collider.sharedMesh = GardenPrefab.MeshFor(renderer);
                    surfaces.Add(collider);
                }
                Physics.SyncTransforms();
            }

            public bool Raycast(Ray ray, out RaycastHit hit, float distance)
            {
                hit = default;
                foreach (MeshCollider surface in surfaces)
                {
                    if (!surface.Raycast(ray, out RaycastHit candidate, distance)) continue;
                    hit = candidate;
                    distance = candidate.distance;
                }
                return hit.collider != null;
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

        private static string Render(Transform stage, string reportPath, string suffix, Vector3 position, Vector3 target,
            bool orthographic)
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
                Color32[] pixels = capture.GetPixels32();
                HashSet<Color32> colors = new HashSet<Color32>(pixels);
                Require(colors.Count > 18, "The staged camera returned a blank/non-detailed render.");
                foreach (Color32 color in colors)
                    Require(color.r < 245 || color.g > 25 || color.b < 245, "A staged surface rendered with the unsupported-shader pink sentinel.");
                string path = reportPath.Substring(0, reportPath.Length - "-Garden.json".Length) + suffix;
                File.WriteAllBytes(path, EncodePngWithinLimit(capture));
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

        private static void CheckPngSizeLimit(Report report)
        {
            Texture2D source = new Texture2D(1024, 1024, TextureFormat.RGB24, false);
            try
            {
                Color32[] pixels = new Color32[source.width * source.height];
                uint noise = 0x9e3779b9u;
                for (int index = 0; index < pixels.Length; index++)
                {
                    noise ^= noise << 13;
                    noise ^= noise >> 17;
                    noise ^= noise << 5;
                    byte red = (byte)noise;
                    noise ^= noise << 13;
                    noise ^= noise >> 17;
                    noise ^= noise << 5;
                    byte green = (byte)noise;
                    noise ^= noise << 13;
                    noise ^= noise >> 17;
                    noise ^= noise << 5;
                    byte blue = (byte)noise;
                    pixels[index] = new Color32(red, green, blue, 255);
                }
                source.SetPixels32(pixels);
                source.Apply(false, false);
                byte[] originalPng = source.EncodeToPNG();
                report.pngLimitSourceBytes = originalPng.Length;
                Require(originalPng.Length > MaximumPngBytes,
                    "The high-entropy PNG fixture did not exceed the byte limit and therefore did not exercise resizing.");
                byte[] png = EncodePngWithinLimit(source);
                report.pngLimitBytes = png.Length;
                Require(png.Length <= MaximumPngBytes, "The PNG encoder test exceeded the 1,048,576-byte limit.");
            }
            finally { Destroy(source); }
        }

        internal static byte[] EncodePngWithinLimit(Texture2D source)
        {
            byte[] png = source.EncodeToPNG();
            Require(png != null && png.Length > 0, "The captured image could not be encoded as PNG.");
            int width = source.width;
            int height = source.height;
            while (png.Length > MaximumPngBytes && (width > 1 || height > 1))
            {
                width = Math.Max(1, width / 2);
                height = Math.Max(1, height / 2);
                Texture2D reduced = new Texture2D(width, height, TextureFormat.RGB24, false);
                try
                {
                    Color32[] pixels = new Color32[width * height];
                    for (int row = 0; row < height; row++)
                        for (int column = 0; column < width; column++)
                            pixels[row * width + column] = source.GetPixelBilinear(
                                (column + 0.5f) / width, (row + 0.5f) / height);
                    reduced.SetPixels32(pixels);
                    reduced.Apply(false, false);
                    png = reduced.EncodeToPNG();
                    Require(png != null && png.Length > 0, "The reduced image could not be encoded as PNG.");
                }
                finally { Destroy(reduced); }
            }
            Require(png.Length <= MaximumPngBytes, "The PNG exceeds the 1,048,576-byte image limit.");
            return png;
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
            public string tea, plum, pine, ceramics, lantern, taihu;
            public bool chineseFontLoaded;
            public string overview;
            public string window;
            public string texturedPrefab;
            public string texturedPrefabUnlit;
            public string texturedPrefabStandard;
            public string texturedBench;
            public int pngLimitSourceBytes;
            public int pngLimitBytes;
            public string boundary = "Staged Unity Windows Player renders, model geometry, shared materials and interaction proxy isolation.";
        }

        [Serializable]
        internal sealed class ModelInfo
        {
            public string id;
            public bool prefab;
            public int renderers;
            public int triangles;
            public int vertices;
            public int uniquePigments;
            public Vector3 size;
        }
    }
}
