using System.Collections.Generic;
using Jiangnan.Domain;
using UnityEngine;

namespace Jiangnan.Networking
{
    public sealed partial class RegisteredAssetPresentation
    {
        private static IList<PresentationBlock> StreetAsset(GrayboxAssetSpec spec)
        {
            var parts = new List<PresentationBlock>();
            var wood = Hex("743d29");
            var cinnabar = Hex("a43c2a");
            var gilt = Hex("e2ad55");
            var linen = Hex("f6dfaf");
            var ash = Hex("484f50");
            var stone = Hex("a69e8c");
            var slate = Hex("354955");
            var green = Hex("326b66");
            string id = spec.Id;
            void Box(float x, float y, float z, float w, float h, float d, Color color, float tilt = 0)
                => parts.Add(B(new Vector3(x, y, z), new Vector3(w, h, d), color, tilt));
            void Roof(float baseY, float width, float depth, float height)
            {
                Box(0, baseY - .14f, 0, width * .9f, .22f, depth * .88f, cinnabar);
                Box(0, baseY - .05f, 0, width * .99f, .1f, depth * .99f, green);
                parts.Add(new PresentationBlock(new Vector3(0, baseY + height * .5f, 0), new Vector3(width, height, depth),
                    slate, MeshShape.HipRoof, Quaternion.identity));
                Box(0, baseY + height, 0, width * .69f, .13f, .18f, ash);
                for (int side = -1; side <= 1; side += 2)
                {
                    float peak = side * width * .34f;
                    Box(peak, baseY + height + .07f, 0, .18f, .25f, .21f, gilt);
                    for (int index = -5; index <= 5; ++index)
                    {
                        float x = index * width * .078f;
                        Box(x, baseY - .24f, side * depth * .425f, .19f, .19f, depth * .1f, wood);
                        Box(x, baseY - .18f, side * depth * .453f, .33f, .08f, .11f, gilt);
                    }
                }
            }
            void Lantern(float x, float y, float z)
            {
                parts.Add(Cylinder(new Vector3(x, y, z), .42f, .51f, Hex("e55a36")));
                Box(x, y, z, .034f, .95f, .034f, gilt);
                for (int side = -1; side <= 1; side += 2)
                    parts.Add(Cylinder(new Vector3(x, y + side * .27f, z), .32f, .07f, gilt));
            }
            if (StreetKit.HasInterior(id))
            {
                bool modern = id == StreetKit.Hall;
                Color trim = modern ? slate : cinnabar;
                Color accent = id == StreetKit.Silk ? Hex("1a827c") : id == StreetKit.Clay ? Hex("c25632") : Hex("355976");
                Box(0, .035f, .28f, 6.2f, .07f, 4.78f, modern ? stone : Hex("bd8b58"));
                Box(0, 1.62f, 2.55f, 6.2f, 3.24f, .2f, linen);
                Box(0, 2.05f, 2.4f, 3.9f, 1.25f, .1f, accent);
                for (int i = -2; i <= 2; ++i)
                {
                    float x = i * .7f;
                    parts.Add(B(new Vector3(x, 2.05f, 2.335f), new Vector3(.36f, .36f, .04f), gilt, 0, 0, 45));
                }
                for (int side = -1; side <= 1; side += 2)
                {
                    Box(3 * side, 1.65f, .4f, .2f, 3.3f, 4.4f, modern ? Hex("b4ced0") : linen);
                    Box(2.1f * side, 1.5f, -1.8f, 2, 3, .16f, modern ? Hex("6097a1") : Hex("d9a764"));
                    Box(2.1f * side, .38f, -1.91f, 2, .76f, .1f, trim);
                    for (int i = 0; i < (modern ? 3 : 8); ++i)
                        Box(side * (1.13f + i * (modern ? .93f : .27f)), 1.75f, -1.91f, .06f, 2.03f, .08f, modern ? slate : wood);
                    for (int i = 0; i < 4; ++i)
                        Box(2.1f * side, .8f + .65f * i, -1.93f, 2, .065f, .09f, modern ? slate : wood);
                    Box(2.85f * side, 1.65f, -2.65f, .22f, 3.3f, .22f, trim);
                    Box(2.85f * side, .13f, -2.65f, .38f, .26f, .38f, ash);
                    if (!modern) Lantern(2.43f * side, 2.56f, -2.66f);
                }
                Box(0, 3, -1.8f, 6.2f, .65f, .24f, trim);
                Box(0, 2.95f, -1.97f, 2.4f, .45f, .12f, accent);
                for (int i = -1; i <= 1; i++)
                    parts.Add(B(new Vector3(i * .51f, 2.95f, -2.055f), new Vector3(.18f, .18f, .04f), gilt, 0, 0, 45));
                if (modern)
                {
                    Box(0, 3.52f, 0, 7, .48f, 6, Hex("e3ecea"));
                    Box(0, 3.85f, 0, 6.95f, .18f, 5.95f, green);
                    Box(0, 4.25f, 1.1f, 4, .65f, 2.8f, stone);
                }
                else
                {
                    Roof(3.55f, 7, 6, 1.2f);
                    Box(-1.48f, 2.04f, -2.48f, .6f, 1.33f, .055f, accent);
                    Box(-1.48f, 2.74f, -2.48f, .74f, .075f, .075f, wood);
                    for (int i = -1; i <= 1; ++i)
                        parts.Add(B(new Vector3(-1.48f, 2.04f + i * .32f, -2.52f), new Vector3(.18f, .18f, .025f), linen, 0, 0, 45));
                }
            }
            else if (id == StreetKit.Gate)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    foreach (float x in new[] { 2.65f, 4.15f })
                    {
                        Box(x * side, 2.2f, 0, .46f, 4.4f, .58f, cinnabar);
                        Box(x * side, .3f, 0, .66f, .6f, .88f, ash);
                        Box(x * side, 3.43f, 0, .57f, .17f, .67f, gilt);
                    }
                    Lantern(side * 3.4f, 3.1f, -.68f);
                }
                Box(0, 3.95f, 0, 9.2f, .82f, .96f, wood);
                Box(0, 3.95f, 0, 3.4f, .78f, 1, green);
                for (int i = -1; i <= 1; ++i)
                    parts.Add(B(new Vector3(i * .82f, 3.95f, 0), new Vector3(.36f, .36f, 1.03f), gilt, 0, 0, 45));
                Roof(4.55f, 10, 3, .85f);
                Box(0, 5.52f, 0, 5.5f, .65f, 1.36f, cinnabar);
                Roof(6, 7, 2.6f, .76f);
            }
            else if (id == StreetKit.Stage)
            {
                Box(0, .32f, 0, 7.6f, .64f, 4.6f, wood);
                Box(0, .66f, 0, 7.8f, .12f, 4.8f, gilt);
                Box(0, 2, 2, 7, 3.2f, .28f, cinnabar);
                for (int side = -1; side <= 1; side += 2)
                {
                    Box(side * 3.4f, 2, -1.85f, .3f, 3.3f, .3f, cinnabar);
                    Lantern(side * 2.75f, 2.8f, -2);
                }
                parts.Add(B(new Vector3(0, 2.2f, 1.8f), new Vector3(1.45f, 1.45f, .1f), gilt, 0, 0, 45));
                Roof(3.65f, 8, 5, 1.05f);
            }
            else if (id == StreetKit.Stall || id == StreetKit.Desk)
            {
                Box(0, .785f, 0, 2, .13f, .9f, wood);
                for (int side = -1; side <= 1; side += 2)
                {
                    Box(side * .84f, .36f, 0, .12f, .72f, .74f, wood);
                    if (id == StreetKit.Stall) Box(side * .95f, 1.1f, .47f, .09f, 2.2f, .09f, wood);
                }
                Box(0, .38f, 0, 1.7f, .09f, .09f, gilt);
                if (id == StreetKit.Stall)
                {
                    for (int i = -4; i <= 4; ++i)
                    {
                        Box(.26f * i, 2.2f, 0, .26f, .08f, 1.56f, i % 2 == 0 ? green : linen, -16);
                        Box(.26f * i, 1.9f, -.73f, .255f, .18f, .04f, i % 2 == 0 ? green : linen);
                        parts.Add(Cylinder(new Vector3(.2f * i, .97f, 0), .18f, .25f, i % 2 == 0 ? gilt : cinnabar));
                    }
                }
            }
            else if (id == StreetKit.Lamp)
            {
                Box(0, .24f, 0, .44f, .48f, .44f, ash);
                Box(0, 1.87f, 0, .14f, 2.99f, .14f, wood);
                Box(0, 3.1f, 0, 1.6f, .13f, .15f, gilt);
                Lantern(-.54f, 2.63f, 0);
                Lantern(.54f, 2.63f, 0);
            }
            else if (id == StreetKit.Tree)
            {
                Box(0, .17f, 0, 1.15f, .34f, 1.15f, stone);
                parts.Add(Cylinder(new Vector3(0, 1.38f, 0), .3f, 2.4f, wood));
                for (int i = -1; i <= 1; ++i)
                    parts.Add(RockBlock(new Vector3(.45f * i, 3.19f - .44f * Mathf.Abs(i), .28f * i),
                        new Vector3(1.4f, 1.61f, 1.74f), i == 0 ? Hex("79a264") : Hex("367b5f"), 0, 0));
            }
            else if (id == StreetKit.Tower)
            {
                Box(0, 5.7f, 0, 6.75f, 11.4f, 5.65f, Hex("d6c9ad"));
                Box(0, 11.65f, 0, 4.7f, .7f, 3.8f, slate);
                for (int i = 0; i <= 3; ++i)
                {
                    Box(0, 2.72f + i * 2.8f, 0, 7, .18f, 6, Hex("e4e1d7"));
                    for (int side = -1; side <= 1; side += 2)
                    {
                        Box(3.39f * side, 1.64f + i * 2.8f, 0, .05f, 1.7f, 5.6f, Hex("557881"));
                        for (int j = -2; j <= 2; ++j)
                            Box(j * 1.24f, 1.64f + i * 2.8f, side * 2.84f, 1.1f, 1.7f, .07f, Hex("456d79"));
                    }
                }
                for (int i = -2; i <= 2; ++i) Box(i * 1.27f, 5.65f, -2.92f, .09f, 11.3f, .12f, gilt);
            }
            else if (StreetKit.IsPin(id))
            {
                Color ink = id == StreetKit.Narrow ? gilt : id == StreetKit.Blocked ? Hex("e6422b") : Hex("19aba3");
                parts.Add(Cylinder(new Vector3(0, .025f, 0), .58f, .05f, ink));
                Box(0, .74f, 0, .06f, 1.48f, .06f, ash);
                parts.Add(B(new Vector3(0, 1.48f, 0), new Vector3(.41f, .41f, .1f), ink, 0, 0, 45));
                Box(0, 1.54f, 0, .044f, .16f, .12f, linen);
                Box(0, 1.38f, 0, .052f, .052f, .12f, linen);
            }
            else
            {
                bool asphalt = id == StreetKit.Avenue || id == StreetKit.Crossing;
                float size = spec.WidthMeters, top = spec.HeightMeters;
                Box(0, top * .4f, 0, size, top * .8f, size, asphalt ? ash : Hex("918875"));
                if (!asphalt)
                {
                    int n = id == StreetKit.Square ? 10 : 4;
                    float pitch = size / n;
                    for (int i = 0; i < n; i++)
                        for (int j = 0; j < n; j++)
                            Box((i + .5f) * pitch - size / 2, top * .9f, (j + .5f) * pitch - size / 2,
                                pitch - .022f, top * .2f, pitch - .022f, (i + j) % 3 == 0 ? Hex("c3b597") : Hex("b4a88e"));
                }
                else if (id == StreetKit.Avenue)
                {
                    Box(0, top * .9f, 0, .045f, top * .2f, 2, gilt);
                    for (int side = -1; side <= 1; side += 2) Box(side * 1.86f, top * .9f, 0, .06f, top * .2f, 4, linen);
                }
                else for (int side = -1; side <= 1; side += 2)
                    for (int i = -3; i <= 3; ++i)
                    {
                        Box(i * .5f, top * .9f, side * 2.42f, .26f, top * .2f, .94f, linen);
                        Box(side * 2.42f, top * .9f, i * .5f, .94f, top * .2f, .26f, linen);
                    }
            }
            return parts;
        }
    }
}
