using System;
using System.Collections.Generic;
using Jiangnan.Domain;
using UnityEngine;

namespace Jiangnan.Networking
{
    public sealed partial class RegisteredAssetPresentation : IDisposable
    {
        public const string ExampleIndustrialCrateAssetId = EditorAssetLibrary.IndustrialCrateId;

        internal enum MeshShape
        {
            Box, Cylinder, LowPolyRock, Limestone, MoonGate, GateStones, HipRoof, Leaf, Pool, Pad, Flagstone, GardenMoss,
            Bough, PineCluster, Blossom, LotusPetal, PiercedStone, LanternFoot, Finial, Vase, RoundTable, Stool, Teapot, Cup
        }

        private readonly Dictionary<string, Func<GrayboxAssetSpec, IList<PresentationBlock>>> builders =
            new Dictionary<string, Func<GrayboxAssetSpec, IList<PresentationBlock>>>(StringComparer.Ordinal);
        private readonly Dictionary<MeshShape, Mesh> shapeMeshes = new Dictionary<MeshShape, Mesh>();
        private readonly Dictionary<string, List<PresentationPart>> combinedPartsByAsset =
            new Dictionary<string, List<PresentationPart>>(StringComparer.Ordinal);
        private readonly Dictionary<string, GardenPrefab> prefabsByAsset =
            new Dictionary<string, GardenPrefab>(StringComparer.Ordinal);
        private Material pigmentMaterial;
        private bool resolvedPigment;
        private readonly bool useResourceOverrides;

        public RegisteredAssetPresentation() { }

        private RegisteredAssetPresentation(bool useResourceOverrides)
        {
            this.useResourceOverrides = useResourceOverrides;
        }

        public static RegisteredAssetPresentation CreateDefault()
        {
            RegisteredAssetPresentation presentation = new RegisteredAssetPresentation(true);
            Color neutral = Hex("87908a");
            Color plaster = Hex("e5ddc9");
            Color plasterLight = Hex("f0e9d9");
            Color plasterShadow = Hex("c9bda5");
            Color roof = Hex("354b51");
            Color roofLight = Hex("536569");
            Color timber = Hex("68452d");
            Color timberLight = Hex("98744a");
            Color rock = Hex("77766e");
            Color rockLight = Hex("929087");
            Color rockShadow = Hex("555c58");
            Color bamboo = Hex("436447");
            Color bambooLight = Hex("839365");
            Color pond = Hex("508d91");
            Color stone = Hex("b4aa94");
            Color stoneLight = Hex("d2c7ad");
            Color tower = Hex("80634b");

            presentation.Register("builtin.graybox.cube", spec => FullBox(spec, neutral));
            presentation.Register("builtin.yard.wall", spec => GardenWall(spec, plaster, plasterLight, roof));
            presentation.Register("builtin.yard.low-wall", spec => LowWall(spec, plaster, plasterLight));
            presentation.Register("builtin.yard.moon-wall", spec => MoonWall(spec, plaster, plasterLight, plasterShadow, roof));
            presentation.Register("builtin.yard.lattice-wall", spec => LatticeWall(spec, timber, timberLight));
            presentation.Register("builtin.yard.gazebo", spec => Gazebo(spec, timber, timberLight, roof, roofLight, stone));
            presentation.Register("builtin.yard.rock-a", spec => Rock(spec, rock, rockLight, rockShadow, 0));
            presentation.Register("builtin.yard.rock-b", spec => Rock(spec, rock, rockLight, rockShadow, 1));
            presentation.Register("builtin.yard.rock-c", spec => Rock(spec, rock, rockLight, rockShadow, 2));
            presentation.Register("builtin.yard.bamboo-sparse", spec => Bamboo(spec, bamboo, bambooLight, 6));
            presentation.Register("builtin.yard.bamboo-dense", spec => Bamboo(spec, bamboo, bambooLight, 10));
            presentation.Register("builtin.yard.pond", spec => Pond(spec, pond, stone));
            presentation.Register("builtin.yard.paving", spec => Paving(spec, stone, stoneLight));
            presentation.Register("builtin.yard.stepping-stone", spec => SteppingStones(spec, stone, stoneLight));
            presentation.Register("builtin.yard.bench", spec => Bench(spec, timber, timberLight));
            presentation.Register("builtin.yard.stone-lantern", spec => StoneLantern());
            presentation.Register("builtin.yard.pine", spec => Pine());
            presentation.Register("builtin.yard.plum", spec => Plum());
            presentation.Register("builtin.yard.lotus", spec => Lotus());
            presentation.Register("builtin.yard.vase", spec => GlazedVase());
            presentation.Register("builtin.yard.tea-table", spec => TeaTable());
            presentation.Register("builtin.yard.taihu-rock", spec => TaihuRock());
            presentation.Register("builtin.yard.far-tower", spec => FarTower(spec, tower, roof, roofLight));
            presentation.Register(ExampleIndustrialCrateAssetId, spec => Crate(spec, timber, timberLight));
            foreach (GrayboxAssetSpec spec in StreetKit.Items) presentation.Register(spec.Id, StreetAsset);
            foreach (GrayboxAssetSpec spec in Workshop.Items) presentation.Register(spec.Id, WorkshopAsset);
            return presentation;
        }

        public void Register(string assetId, Func<GrayboxAssetSpec, IList<PresentationBlock>> builder)
        {
            if (string.IsNullOrWhiteSpace(assetId)) throw new ArgumentException("A stable asset ID is required.", nameof(assetId));
            if (builder == null) throw new ArgumentNullException(nameof(builder));
            if (builders.ContainsKey(assetId)) throw new InvalidOperationException("A presentation builder is already registered for this asset ID.");
            builders.Add(assetId, builder);
        }

        public void Build(Transform parent, string assetId, GrayboxAssetSpec spec, Mesh sharedMesh, Material sharedMaterial)
        {
            if (parent == null) throw new ArgumentNullException(nameof(parent));
            if (string.IsNullOrWhiteSpace(assetId)) throw new ArgumentException("A stable asset ID is required.", nameof(assetId));
            if (spec == null) throw new ArgumentNullException(nameof(spec));
            if (!string.Equals(assetId, spec.Id, StringComparison.Ordinal))
                throw new ArgumentException("The presentation asset ID must match the registered asset description.", nameof(assetId));
            if (sharedMesh == null) throw new ArgumentNullException(nameof(sharedMesh));
            if (sharedMaterial == null) throw new ArgumentNullException(nameof(sharedMaterial));

            if (RuntimeModels.TryBuild(parent, assetId)) return;
            if (useResourceOverrides && TryBuildPrefab(parent, spec)) return;

            if (!combinedPartsByAsset.TryGetValue(assetId, out List<PresentationPart> parts))
            {
                if (!resolvedPigment)
                {
                    resolvedPigment = true;
                    Shader shader = Resources.Load<Shader>("GardenSurface");
                    if (shader != null && shader.isSupported)
                        pigmentMaterial = new Material(shader) { name = "Jiangnan Garden Pigments", enableInstancing = true, hideFlags = HideFlags.DontSave };
                }
                Mesh baked = useResourceOverrides && pigmentMaterial != null ? Resources.Load<Mesh>(BakedResourceKey(assetId)) : null;
                if (baked != null)
                    parts = new List<PresentationPart> { new PresentationPart(baked, Color.white, false) };
                else
                    parts = pigmentMaterial != null ? BuildPackedParts(spec, sharedMesh) : CombineByColor(Describe(spec), spec, sharedMesh);
                combinedPartsByAsset.Add(assetId, parts);
            }

            for (int index = 0; index < parts.Count; index++)
            {
                PresentationPart descriptor = parts[index];
                GameObject visual = new GameObject("GardenMesh_" + index);
                visual.transform.SetParent(parent, false);
                visual.AddComponent<MeshFilter>().sharedMesh = descriptor.Mesh;
                MeshRenderer renderer = visual.AddComponent<MeshRenderer>();
                renderer.sharedMaterial = pigmentMaterial != null ? pigmentMaterial : sharedMaterial;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderer.receiveShadows = false;
                if (pigmentMaterial == null)
                {
                    MaterialPropertyBlock properties = new MaterialPropertyBlock();
                    properties.SetColor("_Color", descriptor.Color);
                    properties.SetColor("_BaseColor", descriptor.Color);
                    renderer.SetPropertyBlock(properties);
                }
            }
        }

        private bool TryBuildPrefab(Transform parent, GrayboxAssetSpec spec)
        {
            // Cache misses too. One asset may be used by the scene, placement preview and several peers.
            if (!prefabsByAsset.TryGetValue(spec.Id, out GardenPrefab prefab))
            {
                prefab = GardenPrefab.Load(spec);
                prefabsByAsset.Add(spec.Id, prefab);
            }
            if (prefab == null) return false;
            if (prefab.TryInstantiateUnder(parent)) return true;
            prefabsByAsset[spec.Id] = null;
            return false;
        }

        public void Dispose()
        {
            foreach (List<PresentationPart> parts in combinedPartsByAsset.Values)
                foreach (PresentationPart part in parts)
                    if (part.Owned) Release(part.Mesh);
            foreach (Mesh mesh in shapeMeshes.Values) Release(mesh);
            Release(pigmentMaterial);
            Release(groundShade);
            groundShade = null;
            shapeMeshes.Clear();
            combinedPartsByAsset.Clear();
            prefabsByAsset.Clear();
            pigmentMaterial = null;
            resolvedPigment = false;
        }

        public static string BakedResourceKey(string assetId) => "GardenModels/" + assetId.Replace('.', '_');
        public static string PrefabResourceKey(string assetId) => "GardenPrefabs/" + assetId.Replace('.', '_');

        public static Material CreateSolidMaterial()
        {
            Shader shader = Resources.Load<Shader>("GardenSurface");
            return shader == null || !shader.isSupported ? null : new Material(shader)
            {
                name = "Jiangnan Solid Garden Surfaces",
                enableInstancing = true,
                hideFlags = HideFlags.DontSave
            };
        }

        public static void ApplySolidTint(Renderer renderer, Color color)
        {
            ApplyTint(renderer, color, false);
        }

        public static void ApplyGroundTint(Renderer renderer)
        {
            ApplyTint(renderer, Hex("adb0a2"), true);
        }

        private static void ApplyTint(Renderer renderer, Color color, bool ground)
        {
            if (renderer == null) return;
            MaterialPropertyBlock properties = new MaterialPropertyBlock();
            bool vertexPigment = renderer.sharedMaterial != null && renderer.sharedMaterial.shader.name == "Jiangnan/Garden Surface";
            properties.SetColor("_Color", vertexPigment ? new Color(color.r, color.g, color.b, 0f) : color);
            properties.SetColor("_BaseColor", color);
            if (ground && vertexPigment)
            {
                // Vertices already span 10 units on the plane and one on the cube. Only apply local scale.
                Vector3 scale = renderer.transform.localScale;
                properties.SetVector("_GroundMeters", new Vector4(scale.x, scale.z, 0f, 0f));
            }
            properties.SetFloat("_SurfaceDetail", ground ? 1f : 0f);
            renderer.SetPropertyBlock(properties);
        }

        public Mesh CreateBakedMesh(GrayboxAssetSpec spec, Mesh sharedCubeMesh)
        {
            Mesh mesh = BuildPackedParts(spec, sharedCubeMesh)[0].Mesh;
            mesh.hideFlags = HideFlags.None;
            return mesh;
        }

        private IList<PresentationBlock> Describe(GrayboxAssetSpec spec)
        {
            return builders.TryGetValue(spec.Id, out Func<GrayboxAssetSpec, IList<PresentationBlock>> builder)
                ? builder(spec) : FullBox(spec, Hex("87908a"));
        }

        private List<PresentationPart> BuildPackedParts(GrayboxAssetSpec spec, Mesh sharedCubeMesh)
        {
            return PackPigments(CombineByColor(Describe(spec), spec, sharedCubeMesh), spec.Id);
        }

        private static void Release(UnityEngine.Object asset)
        {
            if (asset == null) return;
            if (Application.isPlaying) UnityEngine.Object.Destroy(asset);
            else UnityEngine.Object.DestroyImmediate(asset);
        }

        private static List<PresentationPart> PackPigments(List<PresentationPart> parts, string assetId)
        {
            CombineInstance[] sources = new CombineInstance[parts.Count];
            for (int index = 0; index < parts.Count; index++)
            {
                PresentationPart part = parts[index];
                Color32[] pigment = new Color32[part.Mesh.vertexCount];
                Color32 vertexColor = part.Color;
                vertexColor.a = SurfaceFamily(part.Color, assetId);
                for (int vertexIndex = 0; vertexIndex < pigment.Length; vertexIndex++) pigment[vertexIndex] = vertexColor;
                part.Mesh.colors32 = pigment;
                sources[index] = new CombineInstance { mesh = part.Mesh, transform = Matrix4x4.identity };
            }
            Mesh packed = new Mesh { name = "Jiangnan/" + assetId, hideFlags = HideFlags.DontSave };
            packed.CombineMeshes(sources, true, false, false);
            packed.RecalculateBounds();
            foreach (PresentationPart part in parts) Release(part.Mesh);
            return new List<PresentationPart> { new PresentationPart(packed, Color.white) };
        }

        private static byte SurfaceFamily(Color color, string assetId)
        {
            if (assetId == "builtin.yard.vase") return 7;
            if (assetId == "builtin.yard.stone-lantern" && color.r > 0.95f) return 8;
            if (assetId == "builtin.yard.taihu-rock" || assetId == "builtin.yard.stone-lantern") return 3;
            if (assetId == "builtin.yard.lotus" || (assetId == "builtin.yard.plum" && color.r > 0.6f)) return 4;
            if (assetId.StartsWith("builtin.yard.rock-", StringComparison.Ordinal) ||
                assetId == "builtin.yard.paving" || assetId == "builtin.yard.stepping-stone") return 3;
            if (assetId.StartsWith("builtin.yard.bamboo-", StringComparison.Ordinal)) return 4;
            if (assetId == "builtin.yard.pond" && color.b > color.r * 1.2f && color.g > color.r * 1.2f) return 5;
            if (color.g > color.r * 1.12f && color.g > color.b * 1.12f) return 4;
            if (color.r > color.g * 1.18f && color.r > color.b * 1.3f) return 0;
            if (color.r < 0.42f && color.b >= color.r && color.b >= color.g * 0.9f) return 2;
            if (assetId.Contains("wall") && color.r + color.g + color.b > 2f) return 1;
            return 3;
        }

        private List<PresentationPart> CombineByColor(IList<PresentationBlock> blocks, GrayboxAssetSpec spec, Mesh sharedCubeMesh)
        {
            if (blocks == null || blocks.Count == 0)
                throw new InvalidOperationException("The asset presentation must contain at least one block.");
            Dictionary<Color, List<CombineInstance>> groups = new Dictionary<Color, List<CombineInstance>>();
            for (int index = 0; index < blocks.Count; index++)
            {
                PresentationBlock block = blocks[index];
                if (block == null) throw new InvalidOperationException("The asset presentation contains a null block.");
                if (!groups.TryGetValue(block.Color, out List<CombineInstance> instances))
                {
                    instances = new List<CombineInstance>();
                    groups.Add(block.Color, instances);
                }
                instances.Add(new CombineInstance
                {
                    mesh = block.Shape == MeshShape.Box ? sharedCubeMesh : GetShapeMesh(block.Shape),
                    transform = Matrix4x4.TRS(block.LocalPosition, block.LocalRotation, block.Size)
                });
            }

            List<PresentationPart> parts = new List<PresentationPart>(groups.Count);
            foreach (KeyValuePair<Color, List<CombineInstance>> group in groups)
            {
                Mesh mesh = new Mesh { name = "Jiangnan_Garden_Combined_" + parts.Count, hideFlags = HideFlags.DontSave };
                mesh.CombineMeshes(group.Value.ToArray(), true, true, false);
                parts.Add(new PresentationPart(mesh, group.Key));
            }
            Bounds bounds = parts[0].Mesh.bounds;
            foreach (PresentationPart part in parts) bounds.Encapsulate(part.Mesh.bounds);
            float horizontalX = Mathf.Max(Mathf.Abs(bounds.min.x), Mathf.Abs(bounds.max.x)) * 2f;
            float horizontalZ = Mathf.Max(Mathf.Abs(bounds.min.z), Mathf.Abs(bounds.max.z)) * 2f;
            Vector3 fit = new Vector3(Mathf.Min(1f, spec.WidthMeters / horizontalX),
                Mathf.Min(1f, spec.HeightMeters / bounds.size.y), Mathf.Min(1f, spec.DepthMeters / horizontalZ));
            foreach (PresentationPart part in parts)
            {
                Vector3[] vertices = part.Mesh.vertices;
                for (int index = 0; index < vertices.Length; index++)
                    vertices[index] = Vector3.Scale(vertices[index] - Vector3.up * bounds.min.y, fit);
                part.Mesh.vertices = vertices;
                part.Mesh.RecalculateNormals();
                part.Mesh.RecalculateBounds();
            }
            return parts;
        }

        private Mesh GetShapeMesh(MeshShape shape)
        {
            if (shapeMeshes.TryGetValue(shape, out Mesh mesh)) return mesh;
            switch (shape)
            {
                case MeshShape.Cylinder: mesh = CreateCylinderMesh(); break;
                case MeshShape.MoonGate: mesh = CreateMoonGateMesh(); break;
                case MeshShape.GateStones: mesh = CreateGateStones(); break;
                case MeshShape.HipRoof: mesh = CreateHipRoofMesh(); break;
                case MeshShape.Leaf: mesh = CreateLeafMesh(); break;
                case MeshShape.Pool: mesh = CreatePoolMesh(); break;
                case MeshShape.Pad: mesh = CreatePadMesh(); break;
                case MeshShape.Flagstone: mesh = CreateFlagstoneMesh(); break;
                case MeshShape.GardenMoss: mesh = CreateGardenMossMesh(); break;
                case MeshShape.LowPolyRock: mesh = CreateLowPolyRockMesh(); break;
                case MeshShape.Limestone: mesh = CreateLimestoneMesh(); break;
                case MeshShape.PineCluster: mesh = CreatePineCluster(); break;
                case MeshShape.Blossom: mesh = CreateBlossom(); break;
                case MeshShape.LotusPetal: mesh = CreateLotusPetal(); break;
                case MeshShape.PiercedStone: mesh = CreatePiercedStone(); break;
                default: mesh = CreateTurnedMesh(shape); break;
            }
            mesh.hideFlags = HideFlags.DontSave;
            shapeMeshes.Add(shape, mesh);
            return mesh;
        }

        private static IList<PresentationBlock> FullBox(GrayboxAssetSpec spec, Color color)
        {
            return new List<PresentationBlock> { B(new Vector3(0f, spec.HeightMeters * 0.5f, 0f),
                new Vector3(spec.WidthMeters, spec.HeightMeters, spec.DepthMeters), color) };
        }

        private static IList<PresentationBlock> GardenWall(GrayboxAssetSpec spec, Color plaster, Color trim, Color roof)
        {
            float width = spec.WidthMeters;
            float height = spec.HeightMeters;
            float depth = spec.DepthMeters;
            Color granite = Hex("9b9b87");
            List<PresentationBlock> blocks = new List<PresentationBlock>
            {
                B(new Vector3(0f, height * 0.48f, 0f), new Vector3(width, height * 0.88f, depth * 0.72f), plaster),
                B(new Vector3(0f, height * 0.045f, 0f), new Vector3(width, height * 0.09f, depth * 0.90f), granite),
                B(new Vector3(0f, height * 0.096f, 0f), new Vector3(width, height * 0.018f, depth * 0.81f), trim),
                B(new Vector3(0f, height * 0.913f, 0f), new Vector3(width, height * 0.046f, depth * 0.85f), trim),
                B(new Vector3(0f, height * 0.946f, 0f), new Vector3(width, height * 0.028f, depth), roof),
                B(new Vector3(0f, height * 0.969f, 0f), new Vector3(width, height * 0.029f, depth * 0.72f), roof),
                B(new Vector3(0f, height * 0.992f, 0f), new Vector3(width, height * 0.016f, depth * 0.29f), Hex("526468"))
            };
            for (int index = 0; index < 10; index++)
                for (int side = -1; side <= 1; side += 2)
                    blocks.Add(B(new Vector3(width * (-0.45f + index * 0.10f), height * 0.037f, side * depth * 0.45f),
                        new Vector3(0.012f, height * 0.072f, 0.006f), Hex("787f71")));
            return blocks;
        }

        private static IList<PresentationBlock> LowWall(GrayboxAssetSpec spec, Color plaster, Color trim)
        {
            return new List<PresentationBlock>
            {
                B(new Vector3(0f, spec.HeightMeters * 0.42f, 0f), new Vector3(spec.WidthMeters, spec.HeightMeters * 0.84f, spec.DepthMeters), plaster),
                B(new Vector3(0f, spec.HeightMeters * 0.91f, 0f), new Vector3(spec.WidthMeters * 1.08f, spec.HeightMeters * 0.12f, spec.DepthMeters * 1.16f), trim),
                B(new Vector3(0f, 0.08f, 0f), new Vector3(spec.WidthMeters * 1.03f, 0.12f, spec.DepthMeters * 1.05f), Hex("b7aa91"))
            };
        }

        private static IList<PresentationBlock> MoonWall(GrayboxAssetSpec spec, Color plaster, Color trim, Color shadow, Color roof)
        {
            float width = spec.WidthMeters;
            float height = spec.HeightMeters;
            float depth = spec.DepthMeters;
            Vector3 center = Vector3.up * height * 0.5f;
            List<PresentationBlock> blocks = new List<PresentationBlock>
            {
                new PresentationBlock(center, new Vector3(width, height, depth * 0.974f), plaster, MeshShape.MoonGate, Quaternion.identity),
                B(Vector3.up * (height * 0.942f), new Vector3(width, height * 0.016f, depth * 0.84f), trim),
                B(Vector3.up * (height * 0.958f), new Vector3(width, height * 0.022f, depth), roof),
                B(Vector3.up * (height * 0.974f), new Vector3(width, height * 0.022f, depth * 0.78f), Hex("475758")),
                B(Vector3.up * (height * 0.99f), new Vector3(width, height * 0.02f, depth * 0.25f), roof)
            };
            for (int side = -1; side <= 1; side += 2)
            {
                blocks.Add(new PresentationBlock(center, new Vector3(width, height, depth), Hex("86887d"),
                    MeshShape.GateStones, Quaternion.Euler(0f, side > 0 ? 0f : 180f, 0f)));
                blocks.Add(B(new Vector3(side * width * 0.35f, 0.09f, 0f), new Vector3(width * 0.3f, 0.18f, depth * 0.995f), Hex("828477")));
                blocks.Add(B(new Vector3(side * width * 0.35f, 0.19f, 0f), new Vector3(width * 0.3f, 0.025f, depth), shadow));
                for (int tile = 0; tile < 20; tile++)
                {
                    float x = width * ((tile + 0.5f) / 20f - 0.5f);
                    blocks.Add(Beam(new Vector3(x, height * 0.986f, 0f),
                        new Vector3(x, height * 0.963f, side * depth * 0.46f), 0.025f, Hex("536467")));
                }
            }
            return blocks;
        }

        private static IList<PresentationBlock> LatticeWall(GrayboxAssetSpec spec, Color timber, Color light)
        {
            float w = spec.WidthMeters;
            float h = spec.HeightMeters;
            var blocks = new List<PresentationBlock>
            {
                B(new Vector3(0f, 0.19f, 0f), new Vector3(w, 0.38f, 0.34f), Hex("ccc6ae")),
                B(new Vector3(0f, 0.055f, 0f), new Vector3(w, 0.11f, 0.4f), Hex("808076")),
                B(new Vector3(0f, h - 0.06f, 0f), new Vector3(w, 0.12f, 0.36f), Hex("354b51"))
            };
            foreach (float y in new[] { 0.41f, 2.34f })
                blocks.Add(B(new Vector3(0f, y, 0f), new Vector3(w, 0.1f, 0.27f), timber));
            for (int column = -2; column <= 2; column++)
                blocks.Add(B(new Vector3(column * 0.76f, 1.375f, 0f), new Vector3(0.085f, 1.83f, 0.18f), timber));
            // Four continuous panels of interlocking lozenges, with recessed muntins and brass joints.
            for (int panel = 0; panel < 4; panel++)
            {
                float x = (panel - 1.5f) * 0.76f;
                for (int row = 0; row < 3; row++)
                {
                    float y = 0.765f + row * 0.61f;
                    for (int sx = -1; sx <= 1; sx += 2)
                        for (int sy = -1; sy <= 1; sy += 2)
                        {
                            Vector3 end = new Vector3(x + sx * 0.35f, y, 0f);
                            blocks.Add(Beam(end, new Vector3(x, y + sy * 0.305f, 0f), 0.046f, timber));
                            blocks.Add(Beam(new Vector3(x + sx * 0.15f, y, 0f),
                                new Vector3(x, y + sy * 0.13f, 0f), 0.027f, light));
                        }
                    blocks.Add(B(new Vector3(x, y, 0f), new Vector3(0.69f, 0.032f, 0.038f), light));
                    blocks.Add(B(new Vector3(x, y, 0f), new Vector3(0.033f, 0.61f, 0.04f), light));
                    blocks.Add(B(new Vector3(x, y, 0f), new Vector3(0.072f, 0.072f, 0.065f), Hex("b38b50"), 0f, 0f, 45f));
                }
            }
            return blocks;
        }

        private static IList<PresentationBlock> Gazebo(GrayboxAssetSpec spec, Color timber, Color light, Color roof, Color roofLight, Color stone)
        {
            float width = spec.WidthMeters;
            float height = spec.HeightMeters;
            float depth = spec.DepthMeters;
            Vector3 roofSize = new Vector3(width, height * 0.23f, depth);
            Vector3 roofCenter = Vector3.up * (height * 0.84f);
            float beamLevel = height * 0.735f;
            List<PresentationBlock> blocks = new List<PresentationBlock>
            {
                B(new Vector3(0f, 0.065f, 0f), new Vector3(width * 0.86f, 0.13f, depth * 0.86f), stone),
                B(new Vector3(0f, 0.15f, 0f), new Vector3(width * 0.79f, 0.07f, depth * 0.79f), timber),
                B(new Vector3(0f, 0.05f, -depth * 0.45f), new Vector3(width * 0.45f, 0.1f, depth * 0.10f), stone),
                new PresentationBlock(roofCenter, roofSize, roof, MeshShape.HipRoof, Quaternion.identity)
            };
            for (int plank = 0; plank < 10; plank++)
                blocks.Add(B(new Vector3((plank - 4.5f) * width * 0.079f, 0.187f, 0f),
                    new Vector3(width * 0.077f, 0.009f, depth * 0.79f), Color.Lerp(timber, light, 0.51f + (plank * 7 % 4) * 0.1f)));
            for (int horizontal = -1; horizontal <= 1; horizontal += 2)
                for (int vertical = -1; vertical <= 1; vertical += 2)
                {
                    Vector3 basePoint = new Vector3(horizontal * width * 0.34f, 0f, vertical * depth * 0.34f);
                    blocks.Add(Cylinder(basePoint + Vector3.up * ((beamLevel + 0.25f) * 0.5f), 0.13f, beamLevel - 0.25f, timber));
                    blocks.Add(B(basePoint + Vector3.up * 0.215f, new Vector3(0.235f, 0.05f, 0.235f), Hex("828278")));
                    blocks.Add(Cylinder(basePoint + Vector3.up * 0.274f, 0.2f, 0.08f, stone));
                    blocks.Add(B(basePoint + Vector3.up * (beamLevel - 0.095f), new Vector3(0.24f, 0.10f, 0.24f), light));
                }
            for (int side = 0; side < 4; side++)
            {
                Vector3 beamStart = RoofBeamPoint(-0.35f, beamLevel, -0.35f, side, width, depth);
                Vector3 beamEnd = RoofBeamPoint(0.35f, beamLevel, -0.35f, side, width, depth);
                blocks.Add(Beam(beamStart, beamEnd, 0.15f, timber));
                blocks.Add(Beam(beamStart - Vector3.up * 0.12f, beamEnd - Vector3.up * 0.12f, 0.045f, light));
                blocks.Add(Beam(beamStart - Vector3.up * 0.33f, Vector3.Lerp(beamStart, beamEnd, 0.18f), 0.055f, timber));
                blocks.Add(Beam(beamEnd - Vector3.up * 0.33f, Vector3.Lerp(beamStart, beamEnd, 0.82f), 0.055f, timber));
                for (int post = 0; post < 7; post++)
                {
                    float along = Mathf.Lerp(-0.28f, 0.28f, post / 6f);
                    Vector3 bracket = RoofBeamPoint(along, beamLevel - 0.082f, -0.35f, side, width, depth);
                    blocks.Add(B(bracket, new Vector3(0.046f, 0.095f, 0.046f), light, 0f, side * 90f, post % 2 == 0 ? 34f : -34f));
                }
                Vector3 RibPoint(float progress, float along)
                {
                    return Vector3.Scale(RoofPoint(side, progress, along), roofSize) + roofCenter + Vector3.up * 0.008f;
                }
                for (int tile = 0; tile < 7; tile++)
                    for (int band = 0; band < 4; band++)
                    {
                        float along = -1f + (tile + 0.5f) * 2f / 7f;
                        blocks.Add(Beam(RibPoint(band / 4f, along), RibPoint((band + 1) / 4f, along), 0.022f, roofLight));
                    }
                for (int band = 0; band < 4; band++)
                    blocks.Add(Beam(RibPoint(band / 4f, -1f), RibPoint((band + 1) / 4f, -1f), 0.056f, roofLight));
                Vector3 corner = RibPoint(0f, -1f);
                blocks.Add(Beam(corner, corner + Vector3.up * 0.10f, 0.042f, roofLight));
            }
            blocks.Add(Cylinder(Vector3.up * (height * 0.957f), 0.175f, 0.064f, roofLight));
            blocks.Add(Cylinder(Vector3.up * (height * 0.982f), 0.081f, height * 0.036f, light));
            return blocks;
        }

        private static IList<PresentationBlock> Rock(GrayboxAssetSpec spec, Color baseColor, Color light, Color shadow, int variant)
        {
            if (variant == 1)
            {
                // The sightline practice rock has a broad weathered shoulder, unlike the two pointed outcrops.
                Vector3 size = new Vector3(spec.WidthMeters, spec.HeightMeters, spec.DepthMeters);
                return new List<PresentationBlock>
                {
                    new PresentationBlock(Vector3.zero, size, baseColor, MeshShape.Limestone, Quaternion.identity),
                    RockBlock(Vector3.Scale(size, new Vector3(-0.31f, 0.27f, 0.04f)),
                        Vector3.Scale(size, new Vector3(0.35f, 0.53f, 0.68f)), shadow, -6f, 12f),
                    RockBlock(Vector3.Scale(size, new Vector3(0.34f, 0.24f, 0f)),
                        Vector3.Scale(size, new Vector3(0.28f, 0.41f, 0.54f)), light, 8f, -17f),
                    RockBlock(Vector3.Scale(size, new Vector3(-0.18f, 0.15f, -0.26f)),
                        Vector3.Scale(size, new Vector3(0.38f, 0.29f, 0.37f)), Hex("656b5a"), 0f, 24f)
                };
            }
            float angle = variant * 47f;
            return new List<PresentationBlock>
            {
                RockBlock(new Vector3(0f, spec.HeightMeters * 0.31f, 0f), new Vector3(spec.WidthMeters * 0.88f, spec.HeightMeters * 0.55f, spec.DepthMeters * 0.84f), baseColor, 0f, angle),
                RockBlock(new Vector3(-spec.WidthMeters * 0.18f, spec.HeightMeters * 0.56f, spec.DepthMeters * 0.04f), new Vector3(spec.WidthMeters * 0.54f, spec.HeightMeters * 0.59f, spec.DepthMeters * 0.56f), light, -9f, angle + 12f),
                RockBlock(new Vector3(spec.WidthMeters * 0.2f, spec.HeightMeters * 0.49f, -spec.DepthMeters * 0.1f), new Vector3(spec.WidthMeters * 0.51f, spec.HeightMeters * 0.51f, spec.DepthMeters * 0.58f), shadow, 10f, angle + 31f),
                RockBlock(new Vector3(0f, spec.HeightMeters * 0.78f, -spec.DepthMeters * 0.12f), new Vector3(spec.WidthMeters * 0.33f, spec.HeightMeters * 0.36f, spec.DepthMeters * 0.35f), baseColor, -12f, angle + 55f)
            };
        }

        private static IList<PresentationBlock> Bamboo(GrayboxAssetSpec spec, Color stalkColor, Color leafColor, int stalkCount)
        {
            List<PresentationBlock> blocks = new List<PresentationBlock>();
            AddMossBed(blocks, spec.WidthMeters * 0.94f, 0.92f * spec.DepthMeters);
            Color mid = Color.Lerp(stalkColor, leafColor, 0.47f);
            for (int index = 0; index < stalkCount; index++)
            {
                float angle = index * 2.39996323f;
                float radius = 0.09f + 0.14f * ((index * 7) % 9) / 8f;
                Vector3 radial = new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));
                Vector3 basePoint = Vector3.Scale(radial, new Vector3(spec.WidthMeters, 0f, spec.DepthMeters)) * radius;
                float stalkHeight = spec.HeightMeters * (0.67f + ((index * 3) % 7) * 0.047f);
                Vector3 lean = radial * (0.07f + 0.035f * (index % 4));
                Vector3 top = basePoint + lean + Vector3.up * stalkHeight;
                blocks.Add(Beam(basePoint, top, 0.045f + (index % 3) * 0.005f,
                    Color.Lerp(stalkColor, leafColor, (index % 4) * 0.095f), MeshShape.Cylinder));
                for (int node = 1; node <= 4; node++)
                {
                    Vector3 center = Vector3.Lerp(basePoint, top, node / 5f);
                    blocks.Add(B(center, new Vector3(0.058f, 0.02f, 0.058f), mid, 0f, index * 21f));
                }
                int branchCount = index % 2 == 0 ? 4 : 3;
                for (int branch = 0; branch < branchCount; branch++)
                {
                    float twigAngle = angle + branch * 2.15f + 0.34f * Mathf.Sin(index * 2.1f);
                    float branchProgress = Mathf.Lerp(0.43f + 0.06f * (index % 3), 0.95f, branch / (branchCount - 1f));
                    const int leafCount = 6;
                    Vector3 from = Vector3.Lerp(basePoint, top, branchProgress);
                    Vector3 direction = new Vector3(Mathf.Cos(twigAngle), 0f, Mathf.Sin(twigAngle));
                    float branchLength = 0.27f + 0.09f * Mathf.Sin(index + 2.6f * branch);
                    Vector3 to = from + direction * branchLength + Vector3.up * (0.08f + 0.024f * branch);
                    blocks.Add(Beam(from, to, 0.012f, stalkColor));
                    Vector3 across = Vector3.Cross(Vector3.up, direction);
                    for (int leaf = 0; leaf < leafCount; leaf++)
                    {
                        float side = leaf % 2 == 0 ? 1f : -1f;
                        float leafProgress = 0.18f + leaf * (0.82f / (leafCount - 1));
                        Vector3 leafStart = Vector3.Lerp(from, to, leafProgress);
                        float pitch = Mathf.Sin(leaf * 2.3f + index * 0.9f + branch);
                        Vector3 delta = direction * (0.13f + 0.08f * leafProgress) + side * across * (0.19f - leafProgress * 0.11f)
                            + Vector3.up * (pitch * 0.085f - 0.07f);
                        float leafTone = Mathf.Round((0.48f + 0.36f * pitch + 0.15f * leafProgress) * 6f) / 6f;
                        Color pigment = Color.Lerp(stalkColor, leafColor, leafTone);
                        Vector3 tip = leafStart + delta;
                        blocks.Add(new PresentationBlock((leafStart + tip) * 0.5f,
                            new Vector3(delta.magnitude, 0.056f, 0.061f + ((index + branch) % 3) * 0.012f), pigment,
                            MeshShape.Leaf, Quaternion.FromToRotation(Vector3.right, delta.normalized) *
                            Quaternion.Euler((index * 31 + leaf * 17) % 76 - 38, 0f, 0f)));
                    }
                }
            }
            return blocks;
        }

        private static IList<PresentationBlock> Pond(GrayboxAssetSpec spec, Color water, Color rim)
        {
            List<PresentationBlock> blocks = new List<PresentationBlock>
            {
                new PresentationBlock(Vector3.up * 0.044f, new Vector3(spec.WidthMeters * 0.96f, 0.088f, spec.DepthMeters * 0.96f),
                    Hex("8b9580"), MeshShape.Pool, Quaternion.identity),
                new PresentationBlock(Vector3.up * 0.10f, new Vector3(spec.WidthMeters * 0.92f, 0.052f, spec.DepthMeters * 0.92f),
                    rim, MeshShape.Pool, Quaternion.identity),
                new PresentationBlock(Vector3.up * (spec.HeightMeters - 0.013f), new Vector3(spec.WidthMeters * 0.84f, 0.026f, spec.DepthMeters * 0.84f),
                    water, MeshShape.Pool, Quaternion.identity)
            };
            Color moss = Hex("7d8065");
            for (int index = 0; index < 18; index++)
            {
                float angle = index * Mathf.PI * 2f / 18f;
                Vector3 ring = PoolPoint(angle);
                Vector3 position = Vector3.Scale(ring, new Vector3(spec.WidthMeters * 0.89f, 0f, spec.DepthMeters * 0.88f));
                position.y = 0.095f + (index % 3) * 0.004f;
                float stoneScale = 0.88f + (index % 4) * 0.08f;
                blocks.Add(RockBlock(position, new Vector3((0.31f + (index % 3) * 0.035f) * stoneScale,
                    0.07f * stoneScale, (0.22f + (index % 2) * 0.035f) * stoneScale), index % 4 == 0 ? moss : rim,
                    0f,
                    90f - angle * Mathf.Rad2Deg));
            }
            return blocks;
        }

        private static IList<PresentationBlock> Paving(GrayboxAssetSpec spec, Color stone, Color light)
        {
            List<PresentationBlock> blocks = new List<PresentationBlock>
            {
                B(Vector3.up * 0.036f, new Vector3(spec.WidthMeters, 0.072f, spec.DepthMeters), Hex("686b61"))
            };
            const int rows = 6;
            const float joint = 0.009f;
            float pitch = spec.WidthMeters / 3f;
            float tileDepth = spec.DepthMeters / rows;
            for (int row = 0; row < rows; row++)
            {
                float z = (row + 0.5f) * tileDepth - spec.DepthMeters * 0.5f;
                float offset = (row % 2) * 0.5f;
                for (int column = 0; column < 3 + row % 2; column++)
                {
                    float left = Mathf.Max(0f, column - offset) * pitch;
                    float right = Mathf.Min(3f, column + 1f - offset) * pitch;
                    Vector3 center = new Vector3((left + right - spec.WidthMeters) * 0.5f, 0.085f, z);
                    Color shade = Color.Lerp(stone, light, ((row * 7 + column * 3) % 9) * 0.085f);
                    blocks.Add(new PresentationBlock(center, new Vector3(right - left - joint, 0.03f, tileDepth - joint),
                        Color.Lerp(Hex("758181"), shade, 0.38f), MeshShape.Flagstone, Quaternion.identity));
                }
            }
            return blocks;
        }

        private static IList<PresentationBlock> SteppingStones(GrayboxAssetSpec spec, Color stone, Color light)
        {
            return new List<PresentationBlock>
            {
                RockBlock(Vector3.up * 0.024f, new Vector3(spec.WidthMeters, 0.063f, spec.DepthMeters), Hex("717269"), 0f, 11f),
                new PresentationBlock(Vector3.up * 0.05f, new Vector3(spec.WidthMeters * 0.87f, 0.05f, spec.DepthMeters * 0.85f),
                    Color.Lerp(stone, light, 0.23f), MeshShape.Flagstone, Quaternion.Euler(0f, -5f, 0f))
            };
        }

        private static IList<PresentationBlock> Bench(GrayboxAssetSpec spec, Color timber, Color light)
        {
            List<PresentationBlock> blocks = new List<PresentationBlock>();
            for (int side = -1; side <= 1; side += 2)
            {
                blocks.Add(B(new Vector3(side * spec.WidthMeters * 0.37f, spec.HeightMeters * 0.25f, 0f),
                    new Vector3(0.12f, spec.HeightMeters * 0.5f, spec.DepthMeters * 0.62f), timber));
                blocks.Add(B(new Vector3(side * spec.WidthMeters * 0.38f, spec.HeightMeters * 0.74f, -spec.DepthMeters * 0.18f),
                    new Vector3(0.1f, spec.HeightMeters * 0.36f, 0.1f), timber));
            }
            for (int index = 0; index < 4; index++)
                blocks.Add(B(new Vector3(0f, spec.HeightMeters * 0.49f, -spec.DepthMeters * 0.29f + index * spec.DepthMeters * 0.19f),
                    new Vector3(spec.WidthMeters * 0.88f, 0.055f, spec.DepthMeters * 0.15f), index % 2 == 0 ? light : timber));
            blocks.Add(B(new Vector3(0f, spec.HeightMeters * 0.79f, -spec.DepthMeters * 0.2f),
                new Vector3(spec.WidthMeters * 0.88f, 0.08f, 0.12f), light));
            return blocks;
        }

        private static IList<PresentationBlock> FarTower(GrayboxAssetSpec spec, Color timber, Color roof, Color trim)
        {
            float height = spec.HeightMeters;
            float depth = spec.DepthMeters;
            Color cream = Hex("d3bd92");
            Color inset = Hex("483734");
            List<PresentationBlock> blocks = new List<PresentationBlock>
            {
                B(new Vector3(0f, 0.035f * height, 0f), new Vector3(spec.WidthMeters, height * 0.07f, depth), Hex("acaa8f")),
                B(new Vector3(0f, 0.078f * height, 0f), new Vector3(spec.WidthMeters * 0.91f, height * 0.026f, depth * 0.91f), cream)
            };
            for (int level = 0; level < 5; level++)
            {
                float taper = 1f - level * 0.105f;
                float tierWidth = spec.WidthMeters * taper;
                float tierDepth = depth * taper;
                float elevation = height * (0.156f + level * 0.158f);
                blocks.Add(B(Vector3.up * elevation, new Vector3(tierWidth * 0.76f, height * 0.143f, tierDepth * 0.76f), cream));
                blocks.Add(B(Vector3.up * (elevation + height * 0.068f), new Vector3(tierWidth * 0.86f, 0.053f, tierDepth * 0.86f), timber));
                blocks.Add(new PresentationBlock(Vector3.up * (elevation + height * 0.088f),
                    new Vector3(tierWidth, height * 0.085f, tierDepth), roof, MeshShape.HipRoof, Quaternion.identity));
                for (int side = 0; side < 4; side++)
                {
                    Vector3 panel = RoofBeamPoint(0f, elevation - 0.01f, -0.383f, side, tierWidth, tierDepth);
                    blocks.Add(B(panel, new Vector3(tierWidth * 0.25f, height * 0.079f, 0.02f), inset, 0f, side * 90f));
                    Vector3 muntin = RoofBeamPoint(0f, elevation - 0.01f, -0.404f, side, tierWidth, tierDepth);
                    blocks.Add(B(muntin, new Vector3(0.024f, height * 0.079f, 0.022f), trim, 0f, side * 90f));
                    blocks.Add(B(muntin + Vector3.up * (height * 0.018f), new Vector3(tierWidth * 0.25f, 0.022f, 0.025f),
                        trim, 0f, side * 90f));
                    Vector3 sillStart = RoofBeamPoint(-0.16f, elevation - height * 0.043f, -0.395f, side, tierWidth, tierDepth);
                    Vector3 sillEnd = RoofBeamPoint(0.16f, elevation - height * 0.043f, -0.395f, side, tierWidth, tierDepth);
                    blocks.Add(Beam(sillStart, sillEnd, 0.025f, trim));
                }
            }
            blocks.Add(Cylinder(Vector3.up * (height * 0.922f), spec.WidthMeters * 0.077f, height * 0.084f, trim));
            blocks.Add(Turned(MeshShape.Finial, Vector3.up * (height * 0.947f), 0.226f, height * 0.053f, Hex("b49564")));
            return blocks;
        }

        private static IList<PresentationBlock> Crate(GrayboxAssetSpec spec, Color timber, Color light)
        {
            List<PresentationBlock> blocks = new List<PresentationBlock>
            {
                B(new Vector3(0f, spec.HeightMeters * 0.5f, 0f), new Vector3(spec.WidthMeters * 0.88f, spec.HeightMeters * 0.82f, spec.DepthMeters * 0.88f), timber),
                B(new Vector3(0f, spec.HeightMeters * 0.5f, -spec.DepthMeters * 0.45f), new Vector3(spec.WidthMeters * 0.83f, 0.06f, 0.04f), light),
                B(new Vector3(0f, spec.HeightMeters * 0.5f, spec.DepthMeters * 0.45f), new Vector3(spec.WidthMeters * 0.83f, 0.06f, 0.04f), light)
            };
            for (int index = 0; index < 4; index++)
            {
                float x = index < 2 ? -1f : 1f;
                float z = index % 2 == 0 ? -1f : 1f;
                blocks.Add(B(new Vector3(x * spec.WidthMeters * 0.45f, spec.HeightMeters * 0.5f, z * spec.DepthMeters * 0.45f),
                    new Vector3(0.045f, spec.HeightMeters * 0.95f, 0.045f), light));
            }
            blocks.Add(B(new Vector3(0f, spec.HeightMeters * 0.96f, 0f), new Vector3(spec.WidthMeters, 0.055f, spec.DepthMeters), light));
            return blocks;
        }

        private static PresentationBlock B(Vector3 position, Vector3 size, Color color,
            float xDegrees = 0f, float yDegrees = 0f, float zDegrees = 0f)
        {
            return new PresentationBlock(position, size, color, MeshShape.Box, Quaternion.Euler(xDegrees, yDegrees, zDegrees));
        }

        private static PresentationBlock Cylinder(Vector3 position, float diameter, float height, Color color)
        {
            return new PresentationBlock(position, new Vector3(diameter, height, diameter), color,
                MeshShape.Cylinder, Quaternion.identity);
        }

        private static PresentationBlock Beam(Vector3 from, Vector3 to, float thickness, Color color, MeshShape shape = MeshShape.Box)
        {
            Vector3 direction = to - from;
            return new PresentationBlock((from + to) * 0.5f, new Vector3(thickness, direction.magnitude, thickness), color,
                shape, Quaternion.FromToRotation(Vector3.up, direction.normalized));
        }

        private static PresentationBlock RockBlock(Vector3 position, Vector3 size, Color color, float xDegrees, float yDegrees)
        {
            return new PresentationBlock(position, size, color, MeshShape.LowPolyRock, Quaternion.Euler(xDegrees, yDegrees, 0f));
        }

        private static Mesh CreateCylinderMesh()
        {
            const int sides = 12;
            List<Vector3> vertices = new List<Vector3>();
            List<int> triangles = new List<int>();
            for (int index = 0; index < sides; index++)
            {
                float angle = index * Mathf.PI * 2f / sides;
                vertices.Add(new Vector3(Mathf.Cos(angle) * 0.5f, -0.5f, Mathf.Sin(angle) * 0.5f));
                vertices.Add(new Vector3(Mathf.Cos(angle) * 0.5f, 0.5f, Mathf.Sin(angle) * 0.5f));
            }
            for (int index = 0; index < sides; index++)
            {
                int next = (index + 1) % sides;
                triangles.AddRange(new[] { index * 2, index * 2 + 1, next * 2 + 1, index * 2, next * 2 + 1, next * 2 });
            }
            int bottomCenter = vertices.Count;
            vertices.Add(new Vector3(0f, -0.5f, 0f));
            int topCenter = vertices.Count;
            vertices.Add(new Vector3(0f, 0.5f, 0f));
            for (int index = 0; index < sides; index++)
            {
                int next = (index + 1) % sides;
                triangles.AddRange(new[] { bottomCenter, index * 2, next * 2, topCenter, next * 2 + 1, index * 2 + 1 });
            }
            Mesh mesh = new Mesh { name = "Jiangnan_Procedural_Cylinder" };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static Mesh CreateLimestoneMesh()
        {
            const int sides = 24;
            float[] levels = { 0f, 0.11f, 0.34f, 0.52f, 0.64f, 0.77f, 0.92f, 0.97f };
            float[] widths = { 0.36f, 0.43f, 0.34f, 0.27f, 0.34f, 0.31f, 0.355f, 0.29f };
            float[] offsets = { 0f, 0f, -0.02f, 0.04f, 0.065f, 0.035f, -0.01f, -0.025f };
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            var previous = new Vector3[sides];
            for (int ring = 0; ring < levels.Length; ring++)
            {
                var current = new Vector3[sides];
                for (int i = 0; i < sides; i++)
                {
                    float a = i * 2f * Mathf.PI / sides;
                    float flute = 0.91f + 0.11f * Mathf.Cos(5f * a + ring * 0.27f) + 0.065f * Mathf.Sin(9f * a - ring * 0.34f);
                    float height = levels[ring] + (ring == 0 ? 0f : 0.026f * Mathf.Sin(3f * a + ring * 0.32f));
                    current[i] = new Vector3(offsets[ring] + Mathf.Cos(a) * widths[ring] * flute, height,
                        Mathf.Sin(a) * widths[ring] * flute * 0.94f);
                }
                for (int i = 0; i < sides; i++)
                {
                    int next = (i + 1) % sides;
                    if (ring == 0) AddTriangle(vertices, triangles, Vector3.zero, current[i], current[next], Vector3.down);
                    else
                    {
                        float a = (i + 0.5f) * 2f * Mathf.PI / sides;
                        AddQuad(vertices, triangles, previous[i], previous[next], current[next], current[i],
                            new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)));
                    }
                    if (ring == levels.Length - 1)
                        AddTriangle(vertices, triangles, new Vector3(-0.06f, 1f, 0.08f), current[i], current[next], Vector3.up);
                }
                previous = current;
            }
            return CreateMesh("Fluted Limestone Outcrop", vertices, triangles);
        }

        private static Mesh CreateLowPolyRockMesh()
        {
            const int sides = 16;
            float[] ringRadii = { 0.34f, 0.5f, 0.43f, 0.23f };
            float[] ringHeights = { -0.43f, -0.15f, 0.16f, 0.4f };
            Vector3[,] rings = new Vector3[ringRadii.Length, sides];
            for (int ring = 0; ring < ringRadii.Length; ring++)
                for (int side = 0; side < sides; side++)
                {
                    float angle = (side + ring * 0.16f) * Mathf.PI * 2f / sides;
                    float variation = 0.77f + 0.17f * Mathf.Sin(side * 2.27f + ring * 1.7f) +
                        0.09f * Mathf.Cos(side * 3.11f + ring * 0.8f);
                    float radius = ringRadii[ring] * variation;
                    rings[ring, side] = new Vector3(Mathf.Cos(angle) * radius + ring * 0.026f,
                        ringHeights[ring] + Mathf.Sin(side * 1.83f + ring * 0.9f) * 0.055f,
                        Mathf.Sin(angle) * radius - ring * 0.038f);
                }
            List<Vector3> vertices = new List<Vector3>();
            List<int> triangles = new List<int>();
            for (int side = 0; side < sides; side++)
            {
                int next = (side + 1) % sides;
                Vector3 outward = rings[1, side] + rings[1, next];
                outward.y = 0f;
                for (int ring = 0; ring < rings.GetLength(0) - 1; ring++)
                {
                    AddTriangle(vertices, triangles, rings[ring, side], rings[ring, next], rings[ring + 1, next], outward);
                    AddTriangle(vertices, triangles, rings[ring, side], rings[ring + 1, next], rings[ring + 1, side], outward);
                }
                AddTriangle(vertices, triangles, new Vector3(0.08f, 0.59f, -0.05f),
                    rings[rings.GetLength(0) - 1, side], rings[rings.GetLength(0) - 1, next], Vector3.up);
                AddTriangle(vertices, triangles, new Vector3(0f, -0.48f, 0f), rings[0, side], rings[0, next], Vector3.down);
            }
            return CreateMesh("Weathered Stone", vertices, triangles);
        }

        private static Vector3 RoofBeamPoint(float horizontal, float height, float depth, int side, float width, float length)
        {
            Vector3 rotated = Quaternion.Euler(0f, side * 90f, 0f) * new Vector3(horizontal, height, depth);
            return new Vector3(rotated.x * width, height, rotated.z * length);
        }

        private static Vector3 RoofPoint(int side, float progress, float along)
        {
            float radius = Mathf.Lerp(0.49f, 0.023f, progress);
            float edgeCurl = Mathf.Pow(Mathf.Abs(along), 4f) * 0.205f;
            float profile = -0.4f + 0.88f * Mathf.Pow(progress, 1.65f) + (1f - progress) * edgeCurl;
            return Quaternion.Euler(0f, 90f * side, 0f) * new Vector3(along * radius, profile, -radius);
        }

        private static Mesh CreateHipRoofMesh()
        {
            List<Vector3> vertices = new List<Vector3>();
            List<int> triangles = new List<int>();
            for (int side = 0; side < 4; side++)
            {
                for (int span = 0; span < 8; span++)
                {
                    float along = -1f + span / 4f;
                    float nextAlong = along + 0.25f;
                    for (int row = 0; row < 4; row++)
                        AddQuad(vertices, triangles, RoofPoint(side, row / 4f, along), RoofPoint(side, row / 4f, nextAlong),
                            RoofPoint(side, (row + 1) / 4f, nextAlong), RoofPoint(side, (row + 1) / 4f, along), Vector3.up);
                    Vector3 firstEave = RoofPoint(side, 0f, along);
                    Vector3 secondEave = RoofPoint(side, 0f, nextAlong);
                    Vector3 edgeOutward = firstEave + secondEave;
                    edgeOutward.y = 0f;
                    AddQuad(vertices, triangles, firstEave, firstEave - Vector3.up * 0.055f,
                        secondEave - Vector3.up * 0.055f, secondEave, edgeOutward);
                    AddTriangle(vertices, triangles, firstEave, secondEave, new Vector3(0f, -0.12f, 0f), Vector3.down);
                    AddTriangle(vertices, triangles, RoofPoint(side, 1f, along), RoofPoint(side, 1f, nextAlong),
                        new Vector3(0f, 0.48f, 0f), Vector3.up);
                }
            }
            return CreateMesh("Swept Four-Slope Roof", vertices, triangles);
        }

        private static Mesh CreateLeafMesh()
        {
            List<Vector3> vertices = new List<Vector3>();
            List<int> triangles = new List<int>();
            Vector3[] outline = { new Vector3(-0.5f, 0f, 0f), new Vector3(-0.13f, 0f, -0.5f),
                new Vector3(0.5f, -0.36f, 0f), new Vector3(-0.13f, 0f, 0.5f) };
            Vector3 ridge = new Vector3(-0.06f, 0.28f, 0f);
            for (int index = 0; index < outline.Length; index++)
            {
                Vector3 first = outline[index];
                Vector3 second = outline[(index + 1) % outline.Length];
                AddTriangle(vertices, triangles, first, second, ridge, Vector3.up);
                AddTriangle(vertices, triangles, first, second, ridge, Vector3.down);
            }
            return CreateMesh("Bamboo Lanceolate Leaf", vertices, triangles);
        }

        private static Vector3 PoolPoint(float angle)
        {
            float radius = 0.465f + 0.032f * Mathf.Sin(3f * angle + 0.24f) +
                0.018f * Mathf.Cos(5f * angle) + 0.01f * Mathf.Sin(7f * angle + 0.4f);
            return new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
        }

        private static Mesh CreatePoolMesh()
        {
            const int sides = 40;
            List<Vector3> vertices = new List<Vector3>();
            List<int> triangles = new List<int>();
            for (int side = 0; side < sides; side++)
            {
                Vector3 first = PoolPoint(side * Mathf.PI * 2f / sides);
                Vector3 second = PoolPoint((side + 1) * Mathf.PI * 2f / sides);
                Vector3 bottomFirst = first - Vector3.up * 0.5f;
                Vector3 bottomSecond = second - Vector3.up * 0.5f;
                Vector3 topFirst = first + Vector3.up * 0.5f;
                Vector3 topSecond = second + Vector3.up * 0.5f;
                AddQuad(vertices, triangles, bottomFirst, topFirst, topSecond, bottomSecond, first + second);
                AddTriangle(vertices, triangles, topFirst, topSecond, Vector3.up * 0.5f, Vector3.up);
                AddTriangle(vertices, triangles, bottomFirst, bottomSecond, Vector3.down * 0.5f, Vector3.down);
            }
            return CreateMesh("Still Water Contour", vertices, triangles);
        }

        private static Mesh CreatePadMesh()
        {
            const int spans = 15;
            List<Vector3> vertices = new List<Vector3>();
            List<int> triangles = new List<int>();
            Vector3 Rim(int index)
            {
                float a = Mathf.Lerp(0.16f, 2f * Mathf.PI - 0.16f, index / (float)spans);
                return new Vector3(Mathf.Cos(a) * 0.5f, 0.18f + 0.15f * Mathf.Sin(3f * a), Mathf.Sin(a) * 0.5f);
            }
            for (int i = 0; i < spans; i++)
            {
                AddTriangle(vertices, triangles, Vector3.zero, Rim(i), Rim(i + 1), Vector3.up);
                AddTriangle(vertices, triangles, Vector3.zero, Rim(i), Rim(i + 1), Vector3.down);
            }
            return CreateMesh("Notched Lotus Leaf", vertices, triangles);
        }

        private static Mesh CreateFlagstoneMesh()
        {
            List<Vector3> vertices = new List<Vector3>();
            List<int> triangles = new List<int>();
            Vector2[] rim = {
                new Vector2(-0.46f, -0.5f), new Vector2(0.48f, -0.5f), new Vector2(0.5f, -0.46f),
                new Vector2(0.5f, 0.44f), new Vector2(0.47f, 0.5f), new Vector2(-0.475f, 0.5f),
                new Vector2(-0.5f, 0.45f), new Vector2(-0.5f, -0.42f)
            };
            for (int i = 0; i < rim.Length; i++)
            {
                Vector2 a = rim[i];
                Vector2 b = rim[(i + 1) % rim.Length];
                Vector3 first = new Vector3(a.x, 0.25f, a.y);
                Vector3 second = new Vector3(b.x, 0.25f, b.y);
                Vector3 insideA = new Vector3(a.x * 0.98f, 0.5f, a.y * 0.96f);
                Vector3 insideB = new Vector3(b.x * 0.98f, 0.5f, b.y * 0.96f);
                Vector3 bottomA = first - Vector3.up * 0.75f;
                Vector3 bottomB = second - Vector3.up * 0.75f;
                Vector3 outward = Vector3.Cross(Vector3.up, second - first);
                AddQuad(vertices, triangles, bottomA, bottomB, second, first, outward);
                AddQuad(vertices, triangles, first, second, insideB, insideA, Vector3.up);
                AddTriangle(vertices, triangles, insideA, insideB, Vector3.up * 0.5f, Vector3.up);
                AddTriangle(vertices, triangles, bottomA, bottomB, Vector3.down * 0.5f, Vector3.down);
            }
            return CreateMesh("Chamfered Bluestone", vertices, triangles);
        }

        private const int GateSegments = 64;

        private static Mesh CreateGateStones()
        {
            List<Vector3> vertices = new List<Vector3>();
            List<int> triangles = new List<int>();
            // One face of the arch. Each tapered stone is seated in the plaster and bevelled at both lips.
            Vector3 Point(float a, float band, float z)
            {
                return new Vector3(Mathf.Cos(a) * (0.31f + 0.026f * band),
                    Mathf.Sin(a) * (0.45f + 0.034f * band) - 0.05f, z);
            }
            for (int i = 0; i < GateSegments; i++)
            {
                float start = (i + 0.022f) * Mathf.PI * 2f / GateSegments;
                float end = (i + 0.978f) * Mathf.PI * 2f / GateSegments;
                if (Mathf.Min(Point(start, 1f, 0f).y, Point(end, 1f, 0f).y) < -0.499f) continue;
                float face = i % 3 == 0 ? 0.5f : 0.496f;
                Vector3[] Profile(float angle) => new[] {
                    Point(angle, 0f, 0.486f), Point(angle, 0.10f, face),
                    Point(angle, 0.90f, face), Point(angle, 1f, 0.486f)
                };
                Vector3[] a = Profile(start);
                Vector3[] b = Profile(end);
                Vector3 radial = new Vector3(Mathf.Cos(start), Mathf.Sin(start), 0f);
                Vector3 tangent = new Vector3(-radial.y, radial.x, 0f);
                for (int k = 0; k < a.Length - 1; k++)
                {
                    AddQuad(vertices, triangles, a[k], b[k], b[k + 1], a[k + 1], Vector3.forward);
                }
                for (int k = 1; k < a.Length - 1; k++)
                {
                    AddTriangle(vertices, triangles, a[0], a[k], a[k + 1], -tangent);
                    AddTriangle(vertices, triangles, b[0], b[k], b[k + 1], tangent);
                }
            }
            return CreateMesh("Carved Moon Gate Voussoirs", vertices, triangles);
        }

        private static Mesh CreateMoonGateMesh()
        {
            List<float> angles = new List<float>();
            Vector2 center = new Vector2(0f, -0.05f);
            for (int index = 0; index < GateSegments; index++) angles.Add(index * Mathf.PI * 2f / GateSegments);
            foreach (Vector2 corner in new[] { new Vector2(-0.5f, -0.5f), new Vector2(0.5f, -0.5f),
                new Vector2(0.5f, 0.446f), new Vector2(-0.5f, 0.446f) })
            {
                Vector2 delta = corner - center;
                float angle = Mathf.Atan2(delta.y / 0.45f, delta.x / 0.31f);
                if (angle < 0f) angle += Mathf.PI * 2f;
                angles.Add(angle);
            }
            angles.Sort();
            List<Vector3> vertices = new List<Vector3>();
            List<int> triangles = new List<int>();
            for (int index = 0; index < angles.Count; index++)
            {
                float firstAngle = angles[index];
                float secondAngle = angles[(index + 1) % angles.Count];
                Vector2 firstDelta = new Vector2(Mathf.Cos(firstAngle) * 0.31f, Mathf.Sin(firstAngle) * 0.45f);
                Vector2 secondDelta = new Vector2(Mathf.Cos(secondAngle) * 0.31f, Mathf.Sin(secondAngle) * 0.45f);
                Vector2 firstInner = center + firstDelta;
                Vector2 secondInner = center + secondDelta;
                Vector2 firstOuter = center + firstDelta * OuterRectangleDistance(center, firstDelta);
                Vector2 secondOuter = center + secondDelta * OuterRectangleDistance(center, secondDelta);
                Vector3 firstFront = new Vector3(firstInner.x, firstInner.y, -0.5f);
                Vector3 secondFront = new Vector3(secondInner.x, secondInner.y, -0.5f);
                Vector3 firstBack = firstFront + Vector3.forward;
                Vector3 secondBack = secondFront + Vector3.forward;
                Vector3 firstOuterFront = new Vector3(firstOuter.x, firstOuter.y, -0.5f);
                Vector3 secondOuterFront = new Vector3(secondOuter.x, secondOuter.y, -0.5f);
                Vector3 firstOuterBack = firstOuterFront + Vector3.forward;
                Vector3 secondOuterBack = secondOuterFront + Vector3.forward;
                AddQuad(vertices, triangles, firstFront, secondFront, secondOuterFront, firstOuterFront, Vector3.back);
                AddQuad(vertices, triangles, firstBack, secondBack, secondOuterBack, firstOuterBack, Vector3.forward);
                Vector3 inward = -(new Vector3(firstDelta.x + secondDelta.x, firstDelta.y + secondDelta.y, 0f));
                AddQuad(vertices, triangles, firstFront, firstBack, secondBack, secondFront, inward);
                Vector3 outward = new Vector3(firstOuter.x + secondOuter.x, firstOuter.y + secondOuter.y, 0f);
                AddQuad(vertices, triangles, firstOuterFront, secondOuterFront, secondOuterBack, firstOuterBack, outward);
            }
            return CreateMesh("True Moon Gate", vertices, triangles);
        }

        private static Mesh CreateMesh(string name, List<Vector3> vertices, List<int> triangles)
        {
            Mesh mesh = new Mesh { name = "Jiangnan/" + name };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static float OuterRectangleDistance(Vector2 center, Vector2 direction)
        {
            float horizontal = Mathf.Abs(direction.x) > 0.00001f ? 0.5f / Mathf.Abs(direction.x) : float.PositiveInfinity;
            float vertical = Mathf.Abs(direction.y) > 0.00001f ?
                ((direction.y > 0f ? 0.446f : -0.5f) - center.y) / direction.y : float.PositiveInfinity;
            return Mathf.Min(horizontal, vertical);
        }

        private static void AddQuad(List<Vector3> vertices, List<int> triangles, Vector3 first, Vector3 second,
            Vector3 third, Vector3 fourth, Vector3 desiredNormal)
        {
            AddTriangle(vertices, triangles, first, second, third, desiredNormal);
            AddTriangle(vertices, triangles, first, third, fourth, desiredNormal);
        }

        private static void AddTriangle(List<Vector3> vertices, List<int> triangles, Vector3 first, Vector3 second,
            Vector3 third, Vector3 desiredNormal)
        {
            Vector3 normal = Vector3.Cross(second - first, third - first);
            if (normal.sqrMagnitude < 1e-15f) return;
            int offset = vertices.Count;
            vertices.AddRange(new[] { first, second, third });
            triangles.AddRange(Vector3.Dot(normal, desiredNormal) >= 0f ? new[] { offset, offset + 1, offset + 2 } :
                new[] { offset, offset + 2, offset + 1 });
        }

        private static Color Hex(string value)
        {
            ColorUtility.TryParseHtmlString("#" + value, out Color color);
            return color;
        }

        public sealed class PresentationBlock
        {
            public Vector3 LocalPosition { get; }
            public Vector3 Size { get; }
            public Color Color { get; }
            public Quaternion LocalRotation { get; }
            internal MeshShape Shape { get; }

            public PresentationBlock(Vector3 localPosition, Vector3 size, Color color)
                : this(localPosition, size, color, MeshShape.Box, Quaternion.identity)
            {
            }

            internal PresentationBlock(Vector3 localPosition, Vector3 size, Color color, MeshShape shape, Quaternion rotation)
            {
                if (!IsFinite(localPosition.x) || !IsFinite(localPosition.y) || !IsFinite(localPosition.z) ||
                    !IsFinite(size.x) || !IsFinite(size.y) || !IsFinite(size.z) ||
                    size.x <= 0f || size.y <= 0f || size.z <= 0f ||
                    !IsColorComponent(color.r) || !IsColorComponent(color.g) || !IsColorComponent(color.b) || !IsColorComponent(color.a))
                    throw new ArgumentException("Presentation blocks require finite positions, positive finite sizes and normalized finite colors.");

                LocalPosition = localPosition;
                Size = size;
                Color = color;
                Shape = shape;
                LocalRotation = rotation;
            }

            private static bool IsColorComponent(float value)
            {
                return IsFinite(value) && value >= 0f && value <= 1f;
            }

            private static bool IsFinite(float value)
            {
                return !float.IsNaN(value) && !float.IsInfinity(value);
            }
        }

        private sealed class PresentationPart
        {
            public Mesh Mesh { get; }
            public Color Color { get; }
            public bool Owned { get; }

            public PresentationPart(Mesh mesh, Color color, bool owned = true)
            {
                Mesh = mesh;
                Color = color;
                Owned = owned;
            }
        }
    }
}
