using System;
using System.Collections.Generic;
using UnityEngine;

namespace Jiangnan.Networking
{
    public sealed partial class RegisteredAssetPresentation
    {
        private static Vector3 Radial(float angle) => new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle));

        private static PresentationBlock Turned(MeshShape shape, Vector3 foot, float diameter, float height, Color color)
        {
            return new PresentationBlock(foot, new Vector3(diameter, height, diameter), color, shape, Quaternion.identity);
        }

        // Profiles run up the exterior and back down the inside of open vessels, in (radius, elevation) pairs.
        private static Mesh CreateTurnedMesh(MeshShape shape)
        {
            switch (shape)
            {
                case MeshShape.Bough:
                    return Revolve(shape, 5, (0f,-0.54f), (0.50f,-0.54f), (0.31f,0.54f), (0f,0.54f));
                case MeshShape.LanternFoot:
                    return Revolve(shape, 8, (0f,0f), (0.49f,0f), (0.5f,0.08f), (0.45f,0.12f), (0.4f,0.13f),
                        (0.4f,0.18f), (0.23f,0.25f), (0.21f,0.31f), (0.18f,0.34f), (0.145f,0.73f),
                        (0.19f,0.77f), (0.19f,0.82f), (0.36f,0.88f), (0.43f,0.95f), (0.43f,1f), (0f,1f));
                case MeshShape.Finial:
                    return Revolve(shape, 12, (0f,0f), (0.48f,0f), (0.5f,0.12f), (0.25f,0.24f), (0.36f,0.35f),
                        (0.4f,0.5f), (0.33f,0.65f), (0.11f,0.85f), (0f,1f));
                case MeshShape.Vase:
                    return Revolve(shape, 40, (0f,0f), (0.265f,0f), (0.27f,0.045f), (0.24f,0.065f),
                        (0.28f,0.09f), (0.37f,0.15f), (0.445f,0.235f), (0.49f,0.32f), (0.5f,0.4f),
                        (0.483f,0.48f), (0.432f,0.56f), (0.34f,0.64f), (0.234f,0.72f), (0.185f,0.78f),
                        (0.173f,0.84f), (0.19f,0.92f), (0.24f,0.966f), (0.252f,0.985f), (0.24f,1f),
                        (0.21f,1f), (0.20f,0.98f), (0.159f,0.93f), (0.14f,0.84f), (0.153f,0.78f),
                        (0.21f,0.71f), (0.33f,0.61f), (0.43f,0.5f), (0.46f,0.4f), (0.42f,0.25f),
                        (0.31f,0.14f), (0.21f,0.09f), (0f,0.09f));
                case MeshShape.RoundTable:
                    return Revolve(shape, 24, (0f,0f), (0.29f,0f), (0.30f,0.065f), (0.27f,0.11f),
                        (0.21f,0.135f), (0.145f,0.21f), (0.12f,0.62f), (0.135f,0.71f), (0.23f,0.77f),
                        (0.26f,0.84f), (0.47f,0.84f), (0.50f,0.88f), (0.50f,0.97f), (0.48f,1f), (0f,1f));
                case MeshShape.Stool:
                    return Revolve(shape, 16, (0f,0f), (0.43f,0f), (0.45f,0.08f), (0.39f,0.15f),
                        (0.455f,0.3f), (0.49f,0.5f), (0.455f,0.7f), (0.39f,0.85f), (0.5f,0.91f), (0.48f,1f), (0f,1f));
                case MeshShape.Teapot:
                    return Revolve(shape, 18, (0f,0f), (0.29f,0f), (0.29f,0.07f), (0.42f,0.15f), (0.5f,0.37f),
                        (0.48f,0.57f), (0.39f,0.77f), (0.28f,0.82f), (0.30f,0.87f), (0.25f,0.93f), (0f,1f));
                case MeshShape.Cup:
                    return Revolve(shape, 14, (0f,0f), (0.24f,0f), (0.25f,0.15f), (0.37f,0.34f), (0.47f,0.72f),
                        (0.5f,1f), (0.445f,1f), (0.42f,0.73f), (0.33f,0.42f), (0f,0.28f));
                default: throw new ArgumentOutOfRangeException(nameof(shape));
            }
        }

        private static Mesh Revolve(MeshShape shape, int sides, params (float radius, float y)[] profile)
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            for (int row = 1; row < profile.Length; row++)
            {
                var lower = profile[row - 1];
                var upper = profile[row];
                // Share normals around each ring, while keeping the rims and steps crisp.
                int start = vertices.Count;
                for (int side = 0; side < sides; side++)
                {
                    Vector3 radial = Radial(side * Mathf.PI * 2f / sides);
                    vertices.Add(radial * lower.radius + Vector3.up * lower.y);
                    vertices.Add(radial * upper.radius + Vector3.up * upper.y);
                    int current = start + side * 2;
                    int next = start + (side + 1) % sides * 2;
                    if (upper.radius > 0f) triangles.AddRange(new[] { current, current + 1, next + 1 });
                    if (lower.radius > 0f) triangles.AddRange(new[] { current, next + 1, next });
                }
            }
            return CreateMesh(shape.ToString(), vertices, triangles);
        }

        private static IList<PresentationBlock> StoneLantern()
        {
            Color baseStone = Hex("8d9285");
            Color edge = Hex("bebca3");
            Color shade = Hex("636f69");
            var blocks = new List<PresentationBlock>
            {
                Turned(MeshShape.LanternFoot, Vector3.zero, 0.64f, 0.78f, baseStone),
                B(Vector3.up * 0.805f, new Vector3(0.56f, 0.06f, 0.56f), edge),
                B(Vector3.up * 0.849f, new Vector3(0.49f, 0.034f, 0.49f), shade),
                B(Vector3.up * 1.051f, new Vector3(0.365f, 0.38f, 0.365f), Hex("ffcf76")),
                B(Vector3.up * 1.224f, new Vector3(0.454f, 0.052f, 0.454f), edge),
                new PresentationBlock(Vector3.up * 1.352f, new Vector3(0.9f, 0.305f, 0.9f), shade,
                    MeshShape.HipRoof, Quaternion.identity),
                Turned(MeshShape.Finial, Vector3.up * 1.434f, 0.185f, 0.216f, baseStone)
            };
            for (int face = 0; face < 4; face++)
            {
                Quaternion turn = Quaternion.Euler(0f, face * 90f, 0f);
                blocks.Add(B(turn * new Vector3(0.201f, 1.04f, 0.201f), new Vector3(0.06f, 0.40f, 0.06f), baseStone));
                foreach (float x in new[] { -0.115f, 0f, 0.115f })
                    blocks.Add(B(turn * new Vector3(x, 1.04f, 0.195f), new Vector3(0.018f, 0.37f, 0.018f), shade));
                foreach (float y in new[] { 0.93f, 1.15f })
                    blocks.Add(B(turn * new Vector3(0f, y, 0.195f), new Vector3(0.37f, 0.021f, 0.02f), shade, 0f, face * 90f));
                for (int band = 0; band < 4; band++)
                {
                    Vector3 Ridge(int i) => Vector3.up * 1.358f + Vector3.Scale(RoofPoint(face, i / 4f, -1f),
                        new Vector3(0.9f, 0.305f, 0.9f));
                    blocks.Add(Beam(Ridge(band), Ridge(band + 1), 0.026f, baseStone));
                }
            }
            return blocks;
        }

        private static IList<PresentationBlock> GlazedVase()
        {
            return new List<PresentationBlock>
            {
                Turned(MeshShape.Vase, Vector3.zero, 0.74f, 1.15f, Hex("78b7ad"))
            };
        }

        private static IList<PresentationBlock> TeaTable()
        {
            Color granite = Hex("a5a99b");
            Color lip = Hex("747e78");
            Color clay = Hex("964e36");
            Color porcelain = Hex("c3ddd2");
            var blocks = new List<PresentationBlock>
            {
                Turned(MeshShape.RoundTable, Vector3.zero, 0.99f, 0.74f, granite),
                Cylinder(Vector3.up * 0.741f, 0.81f, 0.005f, lip),
                Cylinder(Vector3.up * 0.744f, 0.792f, 0.005f, Hex("d0c7ae"))
            };
            foreach (float x in new[] { -0.693f, 0.693f })
            {
                Vector3 foot = Vector3.right * x;
                blocks.Add(Turned(MeshShape.Stool, foot, 0.408f, 0.43f, granite));
                foreach (float y in new[] { 0.096f, 0.336f })
                    blocks.Add(Cylinder(foot + Vector3.up * y, 0.369f, 0.013f, lip));
            }
            Vector3 pot = new Vector3(0.018f, 0.747f, 0.065f);
            blocks.Add(Turned(MeshShape.Teapot, pot, 0.226f, 0.155f, clay));
            blocks.Add(Cylinder(pot + Vector3.up * 0.134f, 0.143f, 0.008f, Hex("6e3529")));
            blocks.Add(Turned(MeshShape.Finial, pot + Vector3.up * 0.15f, 0.046f, 0.044f, clay));
            Vector3 Handle(float t) => pot + new Vector3(-0.08f - 0.092f * Mathf.Sin(t), 0.078f + 0.049f * Mathf.Cos(t), 0f);
            for (int i = 0; i < 8; i++)
                blocks.Add(Beam(Handle(i * Mathf.PI / 8f), Handle((i + 1) * Mathf.PI / 8f), 0.031f, clay, MeshShape.Bough));
            Vector3 bend = pot + new Vector3(0.15f, 0.097f, 0f);
            Vector3 tip = pot + new Vector3(0.192f, 0.154f, 0f);
            blocks.Add(Beam(pot + new Vector3(0.083f, 0.059f, 0f), bend, 0.071f, clay, MeshShape.Bough));
            blocks.Add(Beam(bend, tip, 0.047f, clay, MeshShape.Bough));
            blocks.Add(Beam(tip, tip + (tip - bend).normalized * 0.006f, 0.022f, Hex("452823"), MeshShape.Bough));
            foreach (Vector3 cup in new[] { new Vector3(-0.185f, 0.751f, -0.133f), new Vector3(0.147f, 0.751f, -0.169f) })
            {
                blocks.Add(Cylinder(cup, 0.166f, 0.012f, Hex("739890")));
                blocks.Add(Turned(MeshShape.Cup, cup + Vector3.up * 0.006f, 0.116f, 0.078f, porcelain));
                blocks.Add(Cylinder(cup + Vector3.up * 0.066f, 0.098f, 0.003f, Hex("a66929")));
            }
            return blocks;
        }

        private static List<PresentationBlock> TreeTrunk(Vector3[] knots, Color bark)
        {
            var blocks = new List<PresentationBlock>();
            AddMossBed(blocks, 1.65f, 1.41f);
            for (int i = 0; i < knots.Length; i++) knots[i].y += 0.075f;
            for (int i = 0; i < knots.Length - 1; i++)
                blocks.Add(Beam(knots[i], knots[i + 1], 0.32f - 0.058f * i, bark, MeshShape.Bough));
            for (int root = 0; root < 5; root++)
                blocks.Add(Beam(knots[0] + Vector3.up * 0.16f,
                    Radial(root * 1.257f) * (0.3f + 0.05f * (root % 3)) + Vector3.up * 0.058f, 0.139f, bark, MeshShape.Bough));
            return blocks;
        }

        private static void AddMossBed(List<PresentationBlock> blocks, float width, float depth)
        {
            blocks.Add(new PresentationBlock(Vector3.zero, new Vector3(width, 0.13f, depth), Hex("64764a"),
                MeshShape.GardenMoss, Quaternion.identity));
            for (int i = 0; i < 9; i++)
            {
                float angle = i * 2.4f;
                Vector3 basePoint = Vector3.Scale(Radial(angle), new Vector3(width, 0f, depth)) * 0.306f;
                blocks.Add(new PresentationBlock(basePoint + Vector3.up * 0.07f, new Vector3(0.18f, 0.17f, 0.06f),
                    i % 2 == 0 ? Hex("879858") : Hex("47633f"), MeshShape.Leaf, Quaternion.Euler(0f, -angle * Mathf.Rad2Deg, 38f)));
            }
        }

        private static Mesh CreateGardenMossMesh()
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            const int sides = 24;
            Vector3 Edge(int i)
            {
                float angle = i * Mathf.PI * 2f / sides;
                return Radial(angle) * (0.452f + 0.033f * Mathf.Sin(angle * 5f) + 0.043f * Mathf.Cos(angle * 3f));
            }
            for (int i = 0; i < sides; i++)
            {
                Vector3 a = Edge(i);
                Vector3 b = Edge((i + 1) % sides);
                Vector3 c = a * 0.61f + Vector3.up * 0.62f;
                Vector3 d = b * 0.61f + Vector3.up * 0.62f;
                AddQuad(vertices, triangles, a, b, d, c, Vector3.up);
                AddTriangle(vertices, triangles, c, d, Vector3.up, Vector3.up);
            }
            return CreateMesh("Mossy Root Mound", vertices, triangles);
        }

        private static IList<PresentationBlock> Pine()
        {
            Vector3[] trunk = { Vector3.zero, new Vector3(-0.19f, 0.72f, 0.02f), new Vector3(0.19f, 1.48f, -0.08f),
                new Vector3(-0.12f, 2.06f, 0.08f), new Vector3(0.18f, 2.62f, 0.02f), new Vector3(0.07f, 3.26f, -0.1f) };
            Color bark = Hex("684a35");
            var blocks = TreeTrunk(trunk, bark);
            Color[] greens = { Hex("214c42"), Hex("2d634e"), Hex("487759"), Hex("698951") };
            for (int branch = 0; branch < 10; branch++)
            {
                float angle = 2.4f * branch + 0.24f;
                float progression = branch / 9f;
                Vector3 outwards = Radial(angle);
                Vector3 across = Vector3.Cross(Vector3.up, outwards);
                int joint = 2 + branch / 4;
                Vector3 origin = Vector3.Lerp(trunk[joint], trunk[joint + 1], (branch % 4) * 0.21f);
                float length = 1.07f - 0.82f * progression * progression;
                Vector3 tip = outwards * length + Vector3.up * (1.91f + progression * 1.38f);
                Vector3 bend = Vector3.Lerp(origin, tip, 0.48f) - Vector3.up * 0.15f + across * 0.11f;
                blocks.Add(Beam(origin, bend, 0.115f - 0.055f * progression, bark, MeshShape.Bough));
                blocks.Add(Beam(bend, tip, 0.072f - 0.04f * progression, bark, MeshShape.Bough));
                blocks.Add(Beam(bend, tip + across * 0.26f, 0.042f, bark, MeshShape.Bough));
                for (int lobe = 0; lobe < 4; lobe++)
                {
                    float size = (1f - progression * 0.27f) * (lobe == 0 ? 1.12f : 0.79f);
                    Vector3 center = tip + across * (lobe == 1 ? 0.28f : lobe == 2 ? -0.26f : 0f)
                        - outwards * (lobe == 0 ? 0.15f : 0.05f) + Vector3.up * (lobe * 0.054f);
                    blocks.Add(new PresentationBlock(center, new Vector3(size, 0.41f * size, 0.77f * size),
                        greens[lobe], MeshShape.PineCluster, Quaternion.Euler(5f * lobe, branch * 137f + lobe * 67f, 5f)));
                }
            }
            return blocks;
        }

        private static Mesh CreatePineCluster()
        {
            // A ragged silhouette and overlapping tufts keep the branch structure visible from below.
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            const int sides = 14;
            Vector3 Edge(int i)
            {
                float a = i * Mathf.PI * 2f / sides;
                float r = 0.414f + 0.064f * Mathf.Cos(7f * a) + 0.057f * Mathf.Sin(3f * a);
                return Radial(a) * r + Vector3.up * (0.086f * Mathf.Cos(5f * a));
            }
            for (int i = 0; i < sides; i++)
            {
                Vector3 a = Edge(i);
                Vector3 b = Edge((i + 1) % sides);
                Vector3 c = a * 0.63f + Vector3.up * 0.32f;
                Vector3 d = b * 0.63f + Vector3.up * 0.32f;
                AddTriangle(vertices, triangles, a, b, Vector3.down * 0.27f, Vector3.down);
                AddQuad(vertices, triangles, a, b, d, c, Vector3.up);
                AddTriangle(vertices, triangles, c, d, new Vector3(0.04f, 0.49f, -0.07f), Vector3.up);
            }
            return CreateMesh("Layered Pine Tuft", vertices, triangles);
        }

        private static IList<PresentationBlock> Plum()
        {
            Vector3[] trunk = { Vector3.zero, new Vector3(0.12f, 0.52f, 0.062f), new Vector3(-0.18f, 1.29f, 0.06f),
                new Vector3(-0.085f, 1.77f, -0.105f), new Vector3(0.16f, 2.17f, -0.07f) };
            Color bark = Hex("593b32");
            var blocks = TreeTrunk(trunk, bark);
            Color[] petals = { Hex("e17b8e"), Hex("ffb4bf"), Hex("f9d8ce"), Hex("fff1da") };
            for (int branch = 0; branch < 8; branch++)
            {
                float angle = branch * 2.4f + 0.13f;
                Vector3 outward = Radial(angle);
                Vector3 across = Vector3.Cross(Vector3.up, outward);
                Vector3 origin = trunk[2 + branch / 3];
                Vector3 tip = outward * (1.18f - branch * 0.031f) + Vector3.up * (2.16f + 0.111f * branch);
                Vector3 bend = Vector3.Lerp(origin, tip, 0.54f) - Vector3.up * 0.145f - across * 0.122f;
                Vector3 elbow = Vector3.Lerp(bend, tip, 0.63f) + across * 0.14f;
                Vector3 fork = Vector3.Lerp(bend, tip, 0.75f) - across * 0.326f + Vector3.up * 0.235f;
                Vector3 spur = elbow + across * 0.25f + Vector3.up * 0.268f;
                blocks.Add(Beam(origin, bend, 0.112f - branch * 0.006f, bark, MeshShape.Bough));
                blocks.Add(Beam(bend, elbow, 0.059f, bark, MeshShape.Bough));
                blocks.Add(Beam(elbow, tip, 0.036f, bark, MeshShape.Bough));
                blocks.Add(Beam(bend, fork, 0.038f, bark, MeshShape.Bough));
                blocks.Add(Beam(elbow, spur, 0.029f, bark, MeshShape.Bough));
                for (int bloom = 0; bloom < 8; bloom++)
                {
                    Vector3 end = bloom % 3 == 0 ? tip : bloom % 3 == 1 ? fork : spur;
                    Vector3 from = bloom % 3 == 1 ? bend : elbow;
                    Vector3 point = Vector3.Lerp(from, end, 1f - 0.295f * (bloom / 3));
                    float size = 0.15f + 0.023f * ((bloom * 3 + branch) % 5);
                    Quaternion orientation = Quaternion.Euler(31f + (branch * 13 + bloom * 41) % 83,
                        137f * bloom + branch * 91f, 23f * branch);
                    blocks.Add(new PresentationBlock(point, Vector3.one * size,
                        petals[(branch + bloom * 3) % petals.Length], MeshShape.Blossom, orientation));
                }
            }
            return blocks;
        }

        private static Mesh CreateBlossom()
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            for (int i = 0; i < 5; i++)
            {
                float a = i * Mathf.PI * 0.4f;
                Vector3 left = Radial(a - 0.56f) * 0.31f + Vector3.up * 0.035f;
                Vector3 right = Radial(a + 0.56f) * 0.31f + Vector3.up * 0.035f;
                Vector3 tipA = Radial(a - 0.23f) * 0.49f + Vector3.up * 0.125f;
                Vector3 tipB = Radial(a + 0.23f) * 0.49f + Vector3.up * 0.125f;
                foreach (Vector3 normal in new[] { Vector3.up, Vector3.down })
                {
                    AddTriangle(vertices, triangles, Vector3.zero, left, right, normal);
                    AddQuad(vertices, triangles, left, tipA, tipB, right, normal);
                }
            }
            return CreateMesh("Five Petal Plum Blossom", vertices, triangles);
        }

        private static IList<PresentationBlock> Lotus()
        {
            var blocks = new List<PresentationBlock>();
            Color stem = Hex("658044");
            Color[] leaves = { Hex("40745b"), Hex("618e53"), Hex("92a75c"), Hex("386856") };
            for (int i = 0; i < 13; i++)
            {
                Vector3 radial = Radial(i * 2.4f);
                float spread = 0.18f + 0.39f * Mathf.Sqrt(i / 12f);
                float height = i % 3 == 0 ? 0.18f + i * 0.017f : 0.004f + i * 0.001f;
                Vector3 center = Vector3.Scale(radial, new Vector3(1f, 0f, 0.78f)) * spread + Vector3.up * height;
                float size = 0.24f + (i * 7 % 5) * 0.057f;
                bool lifted = height > 0.1f;
                if (lifted) blocks.Add(Beam(center - Vector3.up * height - radial * 0.06f, center, 0.018f, stem, MeshShape.Bough));
                blocks.Add(new PresentationBlock(center, new Vector3(size, lifted ? 0.17f : 0.028f, size * 0.94f),
                    leaves[i % 4], MeshShape.Pad, Quaternion.Euler(lifted ? 13f : 0f, i * 137.5f, lifted ? -10f : 0f)));
            }
            Vector3[] blooms = { new Vector3(-0.29f, 0.52f, 0.18f), new Vector3(0.28f, 0.38f, -0.24f),
                new Vector3(0.092f, 0.684f, 0.21f) };
            Color[] pink = { Hex("e87991"), Hex("f7a6b0"), Hex("ffddd1") };
            for (int flower = 0; flower < blooms.Length; flower++)
            {
                Vector3 center = blooms[flower];
                float scale = flower == 0 ? 1f : 0.8f;
                blocks.Add(Beam(new Vector3(center.x * 0.68f, 0f, center.z * 0.72f), center, 0.021f, stem, MeshShape.Bough));
                blocks.Add(Cylinder(center + Vector3.up * (0.05f * scale), 0.087f * scale, 0.066f * scale, Hex("facf57")));
                for (int layer = 0; layer < 3; layer++)
                {
                    int count = 9 - 2 * layer;
                    for (int j = 0; j < count; j++)
                    {
                        float yaw = j * 360f / count + layer * 21f + flower * 53f;
                        float pitch = (flower == 2 ? 50f : 16f) + layer * 14f + 3f * Mathf.Sin(j * 2.3f);
                        Vector3 size = new Vector3(0.216f - layer * 0.024f, 0.101f, 0.121f - layer * 0.016f) * scale;
                        blocks.Add(new PresentationBlock(center, size, pink[layer], MeshShape.LotusPetal, Quaternion.Euler(0f, yaw, pitch)));
                    }
                }
            }
            return blocks;
        }

        private static Mesh CreateLotusPetal()
        {
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            Vector3[] rim = { Vector3.zero, new Vector3(0.34f, 0.09f, 0.415f), new Vector3(0.69f, 0.29f, 0.49f),
                new Vector3(1f, 0.67f, 0f), new Vector3(0.69f, 0.29f, -0.49f), new Vector3(0.34f, 0.09f, -0.415f) };
            Vector3 crease = new Vector3(0.52f, -0.08f, 0f);
            for (int i = 0; i < rim.Length; i++)
            {
                Vector3 next = rim[(i + 1) % rim.Length];
                AddTriangle(vertices, triangles, rim[i], next, crease, Vector3.up);
                AddTriangle(vertices, triangles, rim[i], next, crease, Vector3.down);
            }
            return CreateMesh("Cupped Lotus Petal", vertices, triangles);
        }

        private static IList<PresentationBlock> TaihuRock()
        {
            Color stone = Hex("868e88");
            Color shadow = Hex("636f6c");
            var blocks = new List<PresentationBlock>
            {
                RockBlock(new Vector3(-0.05f, 0.146f, 0.02f), new Vector3(1.39f, 0.32f, 1.08f), shadow, 0f, 6f),
                RockBlock(new Vector3(-0.48f, 0.58f, 0.06f), new Vector3(0.38f, 1.07f, 0.59f), stone, 7f, 25f),
                RockBlock(new Vector3(0.34f, 0.34f, 0.14f), new Vector3(0.52f, 0.62f, 0.67f), shadow, -8f, 17f),
                new PresentationBlock(new Vector3(-0.117f, 0.578f, -0.072f), new Vector3(1.04f, 0.97f, 0.55f),
                    stone, MeshShape.PiercedStone, Quaternion.Euler(11f, 7f, -21f)),
                new PresentationBlock(new Vector3(0.072f, 1.063f, 0.03f), new Vector3(0.716f, 0.79f, 0.43f),
                    Hex("9ca49a"), MeshShape.PiercedStone, Quaternion.Euler(-7f, -15f, 38f)),
                new PresentationBlock(new Vector3(0.354f, 0.722f, 0.076f), new Vector3(0.57f, 0.789f, 0.435f),
                    Hex("78837d"), MeshShape.PiercedStone, Quaternion.Euler(23f, 52f, 23f)),
                RockBlock(new Vector3(-0.295f, 0.946f, 0.119f), new Vector3(0.44f, 0.56f, 0.37f), stone, 18f, 23f),
                RockBlock(new Vector3(-0.38f, 0.187f, -0.313f), new Vector3(0.58f, 0.318f, 0.56f), Hex("717f5c"), -8f, 45f),
                RockBlock(new Vector3(0.318f, 0.142f, -0.411f), new Vector3(0.35f, 0.25f, 0.37f), Hex("838762"), 7f, -13f)
            };
            return blocks;
        }

        private static Mesh CreatePiercedStone()
        {
            const int around = 27;
            const int section = 12;
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            for (int i = 0; i < around; i++)
            {
                float a = i * Mathf.PI * 2f / around;
                Vector3 radial = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                float arc = 0.327f + 0.039f * Mathf.Sin(3f * a + 0.65f) + 0.023f * Mathf.Cos(7f * a);
                Vector3 axis = radial * arc + Vector3.forward * (0.09f * Mathf.Sin(2f * a + 0.8f));
                for (int j = 0; j < section; j++)
                {
                    float b = j * Mathf.PI * 2f / section;
                    float ridge = 1f + 0.20f * Mathf.Sin(5f * a + b) + 0.135f * Mathf.Cos(8f * a - 3f * b);
                    vertices.Add(axis + ridge * (radial * (0.153f * Mathf.Cos(b)) + Vector3.forward * (0.39f * Mathf.Sin(b))));
                    int current = i * section + j;
                    int next = ((i + 1) % around) * section + j;
                    int step = (j + 1) % section - j;
                    triangles.AddRange(new[] { current, next, next + step, current, next + step, current + step });
                }
            }
            return CreateMesh("Water Worn Limestone Arch", vertices, triangles);
        }
    }
}
