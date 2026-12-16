using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Jiangnan.Domain
{
    // PSM1: little-endian header, UTF-8 label, interleaved XYZ/UV, then RGB/image/index groups.
    // This is the same bounded decoder for disk and network input. No paths or Unity objects in the packet.
    public sealed class StaticModel
    {
        public const string Prefix = "model.";
        // Budget raised 2026-12-14 so 4096-square base-colour exports are admitted.
        // Packet ceiling 96 MiB; 50,331,648 pixels leaves headroom for three 4096-square maps,
        // though the converter keeps only the base-colour map (one 4096-square = 64 MiB RGBA).
        public const int MaximumBytes = 96 * 1024 * 1024;
        public const int MaximumPixels = 50331648;
        public const int MaximumTextureEdge = 4096;
        public GrayboxAssetSpec Spec { get; private set; }
        public float[] Vertices { get; private set; }
        public Part[] Parts { get; private set; }
        public int Triangles { get; private set; }
        public int Pixels { get; private set; }

        public sealed class Part
        {
            public float Red, Green, Blue;
            public int[] Indices;
            public byte[] Image;
        }

        private StaticModel() { }

        public static bool ValidId(string id)
        {
            if (id == null || id.Length != Prefix.Length + 64 || !id.StartsWith(Prefix, StringComparison.Ordinal)) return false;
            for (int i = Prefix.Length; i < id.Length; i++)
                if ((id[i] < '0' || id[i] > '9') && (id[i] < 'a' || id[i] > 'f')) return false;
            return true;
        }

        public static string IdFor(byte[] bytes)
        {
            using (SHA256 sha = SHA256.Create())
                return Prefix + BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        public static StaticModel Decode(byte[] bytes, string expectedId)
        {
            if (bytes == null || bytes.Length < 12 || bytes.Length > MaximumBytes || IdFor(bytes) != expectedId)
                throw new InvalidDataException("模型包大小或 SHA-256 不匹配");
            using (var reader = new BinaryReader(new MemoryStream(bytes, false)))
            {
                if (reader.ReadUInt32() != 0x314d5350) throw new InvalidDataException("模型包版本错误");
                int labelSize = reader.ReadUInt16(), parts = reader.ReadUInt16(), count = reader.ReadInt32();
                if (labelSize < 1 || labelSize > 72 || parts < 1 || parts > 8 || count < 3 || count > 90000 ||
                    bytes.Length < 12 + labelSize + count * 20 + parts * 32) throw new InvalidDataException("模型包头无效");
                string label = new UTF8Encoding(false, true).GetString(reader.ReadBytes(labelSize));
                foreach (char ch in label)
                    if (char.IsControl(ch) || ch == '<' || ch == '>') throw new InvalidDataException("模型名称无效");
                var model = new StaticModel { Vertices = new float[count * 5], Parts = new Part[parts] };
                model.ReadGeometry(reader, label, expectedId);
                for (int p = 0; p < parts; p++) model.Parts[p] = model.ReadPart(reader, count);
                if (reader.BaseStream.Position != bytes.Length) throw new InvalidDataException("模型包有多余数据");
                return model;
            }
        }

        private void ReadGeometry(BinaryReader reader, string label, string id)
        {
            float[] min = { 11f, 11f, 11f }, max = { -11f, -11f, -11f };
            for (int i = 0; i < Vertices.Length; i++)
            {
                int axis = i % 5;
                float value = reader.ReadSingle();
                if (!AssetDefinition.IsFinite(value) || Math.Abs(value) > (axis < 3 ? 10f : 10000f))
                    throw new InvalidDataException("模型坐标或 UV 越界");
                Vertices[i] = value;
                if (axis >= 3) continue;
                min[axis] = Math.Min(min[axis], value);
                max[axis] = Math.Max(max[axis], value);
            }
            float width = max[0] - min[0], height = max[1] - min[1], depth = max[2] - min[2];
            float longest = Math.Max(width, Math.Max(height, depth));
            if (longest < 0.04999f || longest > 10.00001f || Math.Abs(min[1]) > 0.0001f ||
                Math.Abs(max[0] + min[0]) > 0.0001f || Math.Abs(max[2] + min[2]) > 0.0001f)
                throw new InvalidDataException("模型需居中、落地且最长边在 0.05 至 10 米之间");
            Spec = new GrayboxAssetSpec(id, label, Math.Max(0.02f, width), Math.Max(0.02f, depth),
                Math.Max(0.02f, height), 0.25f, 3f);
        }

        private Part ReadPart(BinaryReader reader, int vertexCount)
        {
            var part = new Part { Red = Channel(reader), Green = Channel(reader), Blue = Channel(reader) };
            int length = reader.ReadInt32();
            if (length < 0 || length > reader.BaseStream.Length - reader.BaseStream.Position - 4)
                throw new InvalidDataException("贴图数据不完整");
            part.Image = reader.ReadBytes(length);
            if (length > 0) Pixels += ImagePixels(part.Image);
            if (Pixels > MaximumPixels) throw new InvalidDataException("贴图像素总量超限");
            int count = reader.ReadInt32();
            if (count <= 0 || count % 3 != 0 || count > 90000 - Triangles * 3 ||
                count * 4 > reader.BaseStream.Length - reader.BaseStream.Position) throw new InvalidDataException("三角形数量无效");
            Triangles += count / 3;
            part.Indices = new int[count];
            for (int i = 0; i < count; i++)
            {
                int index = reader.ReadInt32();
                if (index < 0 || index >= vertexCount) throw new InvalidDataException("网格索引越界");
                part.Indices[i] = index;
            }
            return part;
        }

        private static float Channel(BinaryReader reader)
        {
            float value = reader.ReadSingle();
            if (!(value >= 0f && value <= 1f)) throw new InvalidDataException("颜色无效");
            return value;
        }

        private static int ImagePixels(byte[] data)
        {
            int U16(int pos) => data[pos] * 256 + data[pos + 1];
            int Check(int w, int h)
            {
                if (w < 1 || w > MaximumTextureEdge || h < 1 || h > MaximumTextureEdge) throw new InvalidDataException("贴图尺寸超限");
                return w * h;
            }
            if (data.Length >= 33 && U16(0) == 0x8950 && U16(2) == 0x4e47 && U16(4) == 0x0d0a && U16(6) == 0x1a0a &&
                U16(8) == 0 && U16(10) == 13 && U16(12) == 0x4948 && U16(14) == 0x4452 && U16(16) == 0 && U16(20) == 0)
                return Check(U16(18), U16(22));
            if (data.Length > 10 && U16(0) == 0xffd8)
            {
                int pos = 2;
                while (pos + 9 < data.Length && data[pos++] == 255)
                {
                    while (pos < data.Length && data[pos] == 255) pos++;
                    if (pos + 8 >= data.Length) break;
                    int marker = data[pos++], size = U16(pos);
                    if (size < 2 || pos + size > data.Length) break;
                    if (marker >= 192 && marker <= 194 && size >= 8) return Check(U16(pos + 5), U16(pos + 3));
                    pos += size;
                }
            }
            throw new InvalidDataException("贴图需为 PNG 或 JPEG");
        }
    }
}
