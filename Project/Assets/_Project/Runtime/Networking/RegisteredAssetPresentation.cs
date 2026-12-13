using System;
using System.Collections.Generic;
using Jiangnan.Domain;
using UnityEngine;

namespace Jiangnan.Networking
{
    public sealed class RegisteredAssetPresentation : IDisposable
    {
        public const string ExampleIndustrialCrateAssetId = EditorAssetLibrary.IndustrialCrateId;

        internal enum MeshShape { Box, Cylinder, LowPolyRock, MoonGate, HipRoof, Leaf, Pool }

        private readonly Dictionary<string, Func<GrayboxAssetSpec, IList<PresentationBlock>>> builders =
            new Dictionary<string, Func<GrayboxAssetSpec, IList<PresentationBlock>>>(StringComparer.Ordinal);
        private readonly Dictionary<MeshShape, Mesh> shapeMeshes = new Dictionary<MeshShape, Mesh>();
        private readonly Dictionary<string, List<PresentationPart>> combinedPartsByAsset =
            new Dictionary<string, List<PresentationPart>>(StringComparer.Ordinal);
        private Material pigmentMaterial;
        private bool resolvedPigment;
        private readonly bool usesBuiltinBake;

        public RegisteredAssetPresentation() { }

        private RegisteredAssetPresentation(bool usesBuiltinBake)
        {
            this.usesBuiltinBake = usesBuiltinBake;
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
            Color pondLight = Hex("a9c2ae");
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
            presentation.Register("builtin.yard.pond", spec => Pond(spec, pond, pondLight, stone));
            presentation.Register("builtin.yard.paving", spec => Paving(spec, stone, stoneLight));
            presentation.Register("builtin.yard.stepping-stone", spec => SteppingStones(spec, stone, stoneLight));
            presentation.Register("builtin.yard.bench", spec => Bench(spec, timber, timberLight));
            presentation.Register("builtin.yard.far-tower", spec => FarTower(spec, tower, roof, roofLight));
            presentation.Register(ExampleIndustrialCrateAssetId, spec => Crate(spec, timber, timberLight));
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

            if (!combinedPartsByAsset.TryGetValue(assetId, out List<PresentationPart> parts))
            {
                if (!resolvedPigment)
                {
                    resolvedPigment = true;
                    Shader shader = Resources.Load<Shader>("GardenSurface");
                    if (shader != null && shader.isSupported)
                        pigmentMaterial = new Material(shader) { name = "Jiangnan Garden Pigments", enableInstancing = true, hideFlags = HideFlags.DontSave };
                }
                Mesh baked = usesBuiltinBake && pigmentMaterial != null ? Resources.Load<Mesh>(BakedResourceKey(assetId)) : null;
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

        public void Dispose()
        {
            foreach (List<PresentationPart> parts in combinedPartsByAsset.Values)
                foreach (PresentationPart part in parts)
                    if (part.Owned) Release(part.Mesh);
            foreach (Mesh mesh in shapeMeshes.Values) Release(mesh);
            Release(pigmentMaterial);
            shapeMeshes.Clear();
            combinedPartsByAsset.Clear();
            pigmentMaterial = null;
            resolvedPigment = false;
        }

        public static string BakedResourceKey(string assetId) => "GardenModels/" + assetId.Replace('.', '_');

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
            if (renderer == null) return;
            MaterialPropertyBlock properties = new MaterialPropertyBlock();
            bool vertexPigment = renderer.sharedMaterial != null && renderer.sharedMaterial.shader.name == "Jiangnan/Garden Surface";
            properties.SetColor("_Color", vertexPigment ? new Color(color.r, color.g, color.b, 0f) : color);
            properties.SetColor("_BaseColor", color);
            properties.SetFloat("_SurfaceDetail", 0f);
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
                case MeshShape.HipRoof: mesh = CreateHipRoofMesh(); break;
                case MeshShape.Leaf: mesh = CreateLeafMesh(); break;
                case MeshShape.Pool: mesh = CreatePoolMesh(); break;
                case MeshShape.LowPolyRock: mesh = CreateLowPolyRockMesh(); break;
                default: throw new ArgumentOutOfRangeException(nameof(shape));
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
            List<PresentationBlock> blocks = new List<PresentationBlock>
            {
                new PresentationBlock(Vector3.up * spec.HeightMeters * 0.5f,
                    new Vector3(spec.WidthMeters, spec.HeightMeters, spec.DepthMeters), plaster, MeshShape.MoonGate, Quaternion.identity),
                B(new Vector3(0f, spec.HeightMeters * 0.9725f, 0f), new Vector3(spec.WidthMeters, spec.HeightMeters * 0.055f, spec.DepthMeters), roof)
            };
            for (int side = -1; side <= 1; side += 2)
            for (int index = 0; index < 32; index++)
            {
                float angle = index * Mathf.PI * 2f / 32f;
                float radiusX = spec.WidthMeters * 0.31f;
                float radiusY = spec.HeightMeters * 0.45f;
                Vector3 position = new Vector3(Mathf.Cos(angle) * (radiusX + 0.05f),
                    spec.HeightMeters * 0.45f + Mathf.Sin(angle) * (radiusY + 0.05f), side * spec.DepthMeters * 0.49f);
                if (position.y < 0.08f) continue;
                float tangent = Mathf.Atan2(radiusY * Mathf.Cos(angle), -radiusX * Mathf.Sin(angle)) * Mathf.Rad2Deg;
                blocks.Add(B(position, new Vector3(0.18f, 0.045f, spec.DepthMeters * 0.055f), index % 3 == 0 ? trim : shadow, 0f, 0f, tangent));
            }
            for (int side = -1; side <= 1; side += 2)
                blocks.Add(B(new Vector3(side * spec.WidthMeters * 0.42f, 0.09f, 0f),
                    new Vector3(spec.WidthMeters * 0.14f, 0.18f, spec.DepthMeters * 0.99f), shadow));
            return blocks;
        }

        private static IList<PresentationBlock> LatticeWall(GrayboxAssetSpec spec, Color timber, Color light)
        {
            List<PresentationBlock> blocks = new List<PresentationBlock>();
            for (int index = 0; index < 7; index++)
            {
                float x = -spec.WidthMeters * 0.43f + index * spec.WidthMeters * 0.143f;
                blocks.Add(B(new Vector3(x, spec.HeightMeters * 0.5f, 0f), new Vector3(0.065f, spec.HeightMeters, spec.DepthMeters), timber));
            }
            for (int row = 0; row < 4; row++)
                blocks.Add(B(new Vector3(0f, spec.HeightMeters * (0.12f + row * 0.25f), 0f), new Vector3(spec.WidthMeters, 0.065f, spec.DepthMeters * 1.12f), light));
            blocks.Add(B(new Vector3(0f, spec.HeightMeters * 0.985f, 0f), new Vector3(spec.WidthMeters * 1.08f, 0.08f, spec.DepthMeters * 1.2f), timber));
            blocks.Add(B(new Vector3(0f, 0.025f, 0f), new Vector3(spec.WidthMeters * 1.04f, 0.06f, spec.DepthMeters * 1.12f), timber));
            return blocks;
        }

        private static IList<PresentationBlock> Gazebo(GrayboxAssetSpec spec, Color timber, Color light, Color roof, Color roofLight, Color stone)
        {
            float width = spec.WidthMeters;
            float height = spec.HeightMeters;
            float depth = spec.DepthMeters;
            List<PresentationBlock> blocks = new List<PresentationBlock>
            {
                B(new Vector3(0f, 0.065f, 0f), new Vector3(width * 0.86f, 0.13f, depth * 0.86f), stone),
                B(new Vector3(0f, 0.15f, 0f), new Vector3(width * 0.79f, 0.07f, depth * 0.79f), light),
                B(new Vector3(0f, 0.05f, -depth * 0.45f), new Vector3(width * 0.45f, 0.1f, depth * 0.10f), stone),
                new PresentationBlock(Vector3.up * (height * 0.78f), new Vector3(width, height * 0.39f, depth),
                    roof, MeshShape.HipRoof, Quaternion.identity)
            };
            for (int horizontal = -1; horizontal <= 1; horizontal += 2)
                for (int vertical = -1; vertical <= 1; vertical += 2)
                {
                    Vector3 basePoint = new Vector3(horizontal * width * 0.34f, 0f, vertical * depth * 0.34f);
                    blocks.Add(Cylinder(basePoint + Vector3.up * (height * 0.36f), 0.13f, height * 0.64f, timber));
                    blocks.Add(Cylinder(basePoint + Vector3.up * 0.22f, 0.2f, 0.12f, stone));
                    blocks.Add(B(basePoint + Vector3.up * (height * 0.62f), new Vector3(0.24f, 0.10f, 0.24f), light));
                }
            for (int side = 0; side < 4; side++)
            {
                Vector3 beamStart = RoofBeamPoint(-0.35f, height * 0.65f, -0.35f, side, width, depth);
                Vector3 beamEnd = RoofBeamPoint(0.35f, height * 0.65f, -0.35f, side, width, depth);
                blocks.Add(Beam(beamStart, beamEnd, 0.15f, timber));
                blocks.Add(Beam(beamStart - Vector3.up * 0.12f, beamEnd - Vector3.up * 0.12f, 0.045f, light));
                blocks.Add(Beam(beamStart + Vector3.up * 0.04f, Vector3.Lerp(beamStart, beamEnd, 0.2f) - Vector3.up * 0.22f, 0.055f, timber));
                blocks.Add(Beam(beamEnd + Vector3.up * 0.04f, Vector3.Lerp(beamStart, beamEnd, 0.8f) - Vector3.up * 0.22f, 0.055f, timber));
                for (int post = 0; post < 7; post++)
                {
                    float along = Mathf.Lerp(-0.28f, 0.28f, post / 6f);
                    Vector3 bracket = RoofBeamPoint(along, height * 0.625f, -0.35f, side, width, depth);
                    blocks.Add(B(bracket, new Vector3(0.048f, 0.12f, 0.048f), light));
                }
                Vector3 RibPoint(float progress, float along)
                {
                    return Vector3.Scale(RoofPoint(side, progress, along), new Vector3(width, height * 0.39f, depth)) +
                        Vector3.up * (height * 0.78f + 0.008f);
                }
                for (int tile = 0; tile < 7; tile++)
                    for (int band = 0; band < 4; band++)
                    {
                        float along = -1f + (tile + 0.5f) * 2f / 7f;
                        blocks.Add(Beam(RibPoint(band / 4f, along), RibPoint((band + 1) / 4f, along), 0.022f, roofLight));
                    }
                for (int band = 0; band < 4; band++)
                    blocks.Add(Beam(RibPoint(band / 4f, -1f), RibPoint((band + 1) / 4f, -1f), 0.052f, roofLight));
            }
            blocks.Add(Cylinder(new Vector3(0f, height * 0.967f, 0f), 0.11f, height * 0.065f, light));
            return blocks;
        }

        private static IList<PresentationBlock> Rock(GrayboxAssetSpec spec, Color baseColor, Color light, Color shadow, int variant)
        {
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
            Color mid = Color.Lerp(stalkColor, leafColor, 0.47f);
            for (int index = 0; index < stalkCount; index++)
            {
                float angle = index * 2.39996323f;
                Vector3 basePoint = new Vector3(Mathf.Cos(angle) * spec.WidthMeters * 0.24f,
                    0f, Mathf.Sin(angle) * spec.DepthMeters * 0.24f);
                float stalkHeight = spec.HeightMeters * (0.78f + (index % 3) * 0.075f);
                Vector3 lean = new Vector3(Mathf.Cos(angle) * 0.11f, 0f, Mathf.Sin(angle) * 0.11f);
                Vector3 top = basePoint + lean + Vector3.up * stalkHeight;
                blocks.Add(Beam(basePoint, top, 0.052f, stalkColor, MeshShape.Cylinder));
                for (int node = 1; node <= 4; node++)
                {
                    Vector3 center = Vector3.Lerp(basePoint, top, node / 5f);
                    blocks.Add(B(center, new Vector3(0.058f, 0.02f, 0.058f), mid, 0f, index * 21f));
                }
                for (int branch = 0; branch < 3; branch++)
                {
                    float twigAngle = angle + branch * 2.15f;
                    Vector3 from = Vector3.Lerp(basePoint, top, 0.51f + branch * 0.17f);
                    Vector3 direction = new Vector3(Mathf.Cos(twigAngle), 0f, Mathf.Sin(twigAngle));
                    Vector3 to = from + direction * (0.26f + branch * 0.025f) + Vector3.up * 0.09f;
                    blocks.Add(Beam(from, to, 0.016f, stalkColor));
                    Vector3 across = Vector3.Cross(Vector3.up, direction);
                    for (int leaf = 0; leaf < 5; leaf++)
                    {
                        float side = leaf % 2 == 0 ? 1f : -1f;
                        Vector3 leafStart = Vector3.Lerp(from, to, 0.23f + leaf * 0.18f);
                        Vector3 tip = leafStart + direction * 0.08f + side * across * (0.13f - leaf * 0.012f) - Vector3.up * 0.06f;
                        Vector3 delta = tip - leafStart;
                        blocks.Add(new PresentationBlock((leafStart + tip) * 0.5f,
                            new Vector3(delta.magnitude * (0.84f + 0.05f * ((leaf + index) % 5)), 0.032f,
                                0.046f + ((index + branch) % 3) * 0.007f), leaf % 3 == 0 ? leafColor : mid,
                            MeshShape.Leaf, Quaternion.FromToRotation(Vector3.right, delta.normalized) * Quaternion.Euler((index * 31 + leaf * 17) % 52 - 26, 0f, 0f)));
                    }
                }
            }
            return blocks;
        }

        private static IList<PresentationBlock> Pond(GrayboxAssetSpec spec, Color water, Color reflection, Color rim)
        {
            List<PresentationBlock> blocks = new List<PresentationBlock>
            {
                new PresentationBlock(Vector3.up * 0.032f, new Vector3(spec.WidthMeters * 0.92f, 0.064f, spec.DepthMeters * 0.92f),
                    rim, MeshShape.Pool, Quaternion.identity),
                new PresentationBlock(Vector3.up * 0.072f, new Vector3(spec.WidthMeters * 0.84f, 0.026f, spec.DepthMeters * 0.84f),
                    water, MeshShape.Pool, Quaternion.identity)
            };
            Color moss = Hex("7d8065");
            for (int index = 0; index < 18; index++)
            {
                float angle = index * Mathf.PI * 2f / 18f;
                Vector3 ring = PoolPoint(angle);
                Vector3 position = Vector3.Scale(ring, new Vector3(spec.WidthMeters * 0.89f, 0f, spec.DepthMeters * 0.88f));
                position.y = 0.045f + (index % 3) * 0.003f;
                blocks.Add(RockBlock(position, new Vector3(0.34f + (index % 3) * 0.025f, 0.15f, 0.23f + (index % 2) * 0.02f), index % 4 == 0 ? moss : rim, 0f,
                    90f - angle * Mathf.Rad2Deg));
            }
            for (int stripe = 0; stripe < 3; stripe++)
            {
                float depth = (stripe - 1) * 0.24f - 0.035f;
                float from = -0.45f + stripe * 0.12f;
                blocks.Add(Beam(new Vector3(from, 0.088f, depth), new Vector3(from + 0.33f, 0.088f, depth + 0.005f),
                    0.009f, Color.Lerp(water, reflection, 0.62f)));
            }
            for (int pad = 0; pad < 4; pad++)
                blocks.Add(Cylinder(new Vector3(0.56f + 0.15f * Mathf.Cos(pad * 2f), 0.094f, 0.23f + Mathf.Sin(pad * 2f) * 0.14f),
                    0.10f + 0.023f * pad, 0.013f, pad % 2 == 0 ? moss : Hex("617e55")));
            return blocks;
        }

        private static IList<PresentationBlock> Paving(GrayboxAssetSpec spec, Color stone, Color light)
        {
            List<PresentationBlock> blocks = new List<PresentationBlock>
            {
                B(new Vector3(0f, 0.07f, 0f), new Vector3(spec.WidthMeters, 0.14f, spec.DepthMeters), stone)
            };
            for (int row = 0; row < 4; row++)
            for (int column = 0; column < 4; column++)
            {
                float width = spec.WidthMeters * 0.235f;
                float depth = spec.DepthMeters * 0.235f;
                Vector3 position = new Vector3((column - 1.5f) * spec.WidthMeters * 0.245f, 0.151f,
                    (row - 1.5f) * spec.DepthMeters * 0.245f);
                blocks.Add(B(position, new Vector3(width, 0.035f, depth), (row + column) % 3 == 0 ? light : stone));
                blocks.Add(B(position + Vector3.up * 0.018f, new Vector3(width * 0.96f, 0.008f, depth * 0.96f),
                    Color.Lerp(stone, light, (row * 3 + column) % 4 * 0.16f)));
            }
            return blocks;
        }

        private static IList<PresentationBlock> SteppingStones(GrayboxAssetSpec spec, Color stone, Color light)
        {
            List<PresentationBlock> blocks = new List<PresentationBlock>();
            for (int index = 0; index < 7; index++)
            {
                float x = (index - 3) * spec.WidthMeters * 0.12f;
                float z = Mathf.Sin(index * 0.9f) * spec.DepthMeters * 0.14f;
                blocks.Add(RockBlock(new Vector3(x, 0.05f, z), new Vector3(spec.WidthMeters * 0.22f, 0.11f, spec.DepthMeters * 0.21f),
                    index % 3 == 0 ? light : stone, 0f, index * 23f));
            }
            return blocks;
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
                    Vector3 sillStart = RoofBeamPoint(-0.16f, elevation - height * 0.043f, -0.395f, side, tierWidth, tierDepth);
                    Vector3 sillEnd = RoofBeamPoint(0.16f, elevation - height * 0.043f, -0.395f, side, tierWidth, tierDepth);
                    blocks.Add(Beam(sillStart, sillEnd, 0.025f, trim));
                }
            }
            blocks.Add(Cylinder(Vector3.up * (height * 0.93f), spec.WidthMeters * 0.12f, height * 0.105f, trim));
            blocks.Add(Cylinder(Vector3.up * (height * 0.978f), spec.WidthMeters * 0.061f, height * 0.043f, Hex("b49564")));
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

        private static Mesh CreateLowPolyRockMesh()
        {
            const int sides = 12;
            Vector3[,] rings = new Vector3[3, sides];
            for (int ring = 0; ring < 3; ring++)
                for (int side = 0; side < sides; side++)
                {
                    float angle = (side + ring * 0.21f) * Mathf.PI * 2f / sides;
                    float radius = (ring == 0 ? 0.35f : ring == 1 ? 0.48f : 0.31f) * (0.87f + 0.14f * Mathf.Sin(side * 2.27f + ring));
                    rings[ring, side] = new Vector3(Mathf.Cos(angle) * radius + ring * 0.029f,
                        (ring - 1) * 0.37f + Mathf.Sin(side * 1.83f + ring) * 0.09f,
                        Mathf.Sin(angle) * radius - ring * 0.042f);
                }
            List<Vector3> vertices = new List<Vector3>();
            List<int> triangles = new List<int>();
            for (int side = 0; side < sides; side++)
            {
                int next = (side + 1) % sides;
                Vector3 outward = rings[1, side] + rings[1, next];
                outward.y = 0f;
                for (int ring = 0; ring < 2; ring++)
                {
                    AddTriangle(vertices, triangles, rings[ring, side], rings[ring, next], rings[ring + 1, next], outward);
                    AddTriangle(vertices, triangles, rings[ring, side], rings[ring + 1, next], rings[ring + 1, side], outward);
                }
                AddTriangle(vertices, triangles, new Vector3(0.08f, 0.53f, -0.05f), rings[2, side], rings[2, next], Vector3.up);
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
            float radius = 0.47f + 0.028f * Mathf.Sin(3f * angle + 0.24f) + 0.012f * Mathf.Cos(5f * angle);
            return new Vector3(Mathf.Cos(angle) * radius, 0f, Mathf.Sin(angle) * radius);
        }

        private static Mesh CreatePoolMesh()
        {
            const int sides = 32;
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

        private static Mesh CreateMoonGateMesh()
        {
            List<float> angles = new List<float>();
            Vector2 center = new Vector2(0f, -0.05f);
            for (int index = 0; index < 32; index++) angles.Add(index * Mathf.PI * 2f / 32f);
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
