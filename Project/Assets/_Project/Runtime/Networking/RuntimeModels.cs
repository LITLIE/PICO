using System;
using System.Collections.Generic;
using System.IO;
using Jiangnan.Domain;
using Jiangnan.Persistence;
using UnityEngine;
using UnityEngine.Rendering;

namespace Jiangnan.Networking
{
    // The adapter owns the library for the lifetime of the room scene, including reconnects and undo.
    internal static class RuntimeModels
    {
        private static readonly Dictionary<string, Visual> Models = new Dictionary<string, Visual>(StringComparer.Ordinal);
        private static int users, totalBytes, totalPixels, totalTriangles;
        private static UnityWorkStorage storage;
        private static float nextSweep;
        internal static string Folder { get; private set; }
        internal static int Count => Models.Count;
        internal static int ResidentCount
        {
            get
            {
                int count = 0;
                foreach (Visual visual in Models.Values) if (visual.Mesh != null) ++count;
                return count;
            }
        }
        internal static IEnumerable<string> Ids => Models.Keys;
        internal static bool Has(string id) => Models.ContainsKey(id);
        internal static byte[] GetBytes(string id) => Models[id].Bytes;

        internal static string Open()
        {
            if (users++ != 0) return null;
            string works = UnityWorkStoreFactory.RootPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            Folder = Path.Combine(Path.GetDirectoryName(works), "Models");
            return Refresh();
        }

        internal static string Refresh()
        {
            int added = 0, skipped = 0;
            string firstError = null;
            storage = new UnityWorkStorage(Folder, StaticModel.MaximumBytes);
            if (!Directory.Exists(Folder)) return null;
            string[] files = Directory.GetFiles(Folder, "*.pmodel");
            Array.Sort(files, StringComparer.Ordinal);
            foreach (string file in files)
            {
                string id = StaticModel.Prefix + Path.GetFileNameWithoutExtension(file);
                if (Has(id)) continue;
                try
                {
                    if (!StaticModel.ValidId(id) || new FileInfo(file).Length > StaticModel.MaximumBytes)
                        throw new InvalidDataException($"请保留转换工具生成的文件名，单包上限 {StaticModel.MaximumBytes / (1024 * 1024)} MiB");
                    Add(id, storage.ReadAllBytes(file), false);
                    added++;
                }
                catch (Exception error)
                {
                    skipped++;
                    if (firstError == null) firstError = Path.GetFileName(file) + " · " + error.Message;
                }
            }
            return $"已新增 {added} 件，共 {Count} 件" + (skipped == 0 ? "" : $"，跳过 {skipped} 件。{firstError}");
        }

        internal static void Receive(string id, byte[] bytes) => Add(id, bytes, true);

        private static void Add(string id, byte[] bytes, bool save)
        {
            if (Has(id)) return;
            StaticModel model = StaticModel.Decode(bytes, id);
            // Library budget raised 2026-12-14: 8 x the 96 MiB packet ceiling, 400k triangles,
            // 6 x StaticModel.MaximumPixels. Texture decoding dominates residency; verify on device.
            if (Count >= RoomModelSync.MaxModels || totalBytes + bytes.Length > 640 * 1024 * 1024 ||
                totalTriangles + model.Triangles > 400000 || totalPixels + model.Pixels > 302000000)
                throw new InvalidDataException("模型库预算已满，请分组使用模型或降低贴图和面数");
            var visual = new Visual(bytes);
            try
            {
                visual.Build(model);
                if (save) Save(id, bytes);
                EditorAssetLibrary.RegisterModel(model);
                Models.Add(id, visual);
                totalBytes += bytes.Length;
                totalPixels += model.Pixels;
                totalTriangles += model.Triangles;
            }
            catch { visual.Dispose(); throw; }
        }

        private static void Save(string id, byte[] bytes)
        {
            storage.EnsureDirectory(Folder);
            string file = Path.Combine(Folder, id.Substring(StaticModel.Prefix.Length) + ".pmodel");
            string temp = file + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                storage.WriteAllBytes(temp, bytes);
                if (storage.FileExists(file)) storage.ReplaceAtomic(temp, file);
                else storage.MoveAtomic(temp, file);
            }
            finally { if (storage.FileExists(temp)) storage.DeleteFile(temp); }
        }

        internal static void Close()
        {
            if (users == 0 || --users != 0) return;
            foreach (Visual visual in Models.Values) visual.Dispose();
            Models.Clear();
            EditorAssetLibrary.ClearModels();
            totalBytes = totalTriangles = totalPixels = 0;
            storage = null;
        }

        internal static bool TryBuild(Transform parent, string id)
        {
            if (!Models.TryGetValue(id, out Visual model)) return false;
            if (model.Mesh == null)
            {
                try { model.Build(StaticModel.Decode(model.Bytes, id)); }
                catch { model.Dispose(); throw; }
            }
            var child = new GameObject("ImportedModel");
            child.transform.SetParent(parent, false);
            child.AddComponent<MeshFilter>().sharedMesh = model.Mesh;
            var renderer = child.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = model.Materials;
            renderer.shadowCastingMode = ShadowCastingMode.Off;
            renderer.receiveShadows = false;
            model.InstanceRenderers.Add(renderer);
            return true;
        }

        internal static void ReleaseUnused()
        {
            float now = Time.unscaledTime;
            if (now < nextSweep) return;
            nextSweep = now + 2f;
            foreach (Visual model in Models.Values)
            {
                if (model.Mesh == null) continue;
                model.InstanceRenderers.RemoveAll(renderer => renderer == null);
                if (model.InstanceRenderers.Count > 0) model.LastUsed = now;
                else if (now - model.LastUsed >= 10f) model.Dispose();
            }
        }

        private sealed class Visual : IDisposable
        {
            internal readonly byte[] Bytes;
            internal Mesh Mesh;
            internal Material[] Materials;
            internal float LastUsed;
            internal readonly List<Renderer> InstanceRenderers = new List<Renderer>();
            private readonly List<Texture2D> textures = new List<Texture2D>();

            internal Visual(byte[] bytes) { Bytes = bytes; }

            internal void Build(StaticModel model)
            {
                LastUsed = Time.unscaledTime;
                Shader shader = Resources.Load<Shader>("ImportedModel");
                if (shader == null || !shader.isSupported) throw new InvalidDataException("设备缺少模型着色器");
                int count = model.Vertices.Length / 5;
                var vertices = new Vector3[count];
                var uv = new Vector2[count];
                for (int i = 0; i < count; i++)
                {
                    int pos = i * 5;
                    vertices[i] = new Vector3(model.Vertices[pos], model.Vertices[pos + 1], model.Vertices[pos + 2]);
                    uv[i] = new Vector2(model.Vertices[pos + 3], model.Vertices[pos + 4]);
                }
                Mesh = new Mesh { name = model.Spec.DisplayName, hideFlags = HideFlags.DontSave };
                if (count > 65535) Mesh.indexFormat = IndexFormat.UInt32;
                Mesh.vertices = vertices;
                Mesh.uv = uv;
                Mesh.subMeshCount = model.Parts.Length;
                Materials = new Material[model.Parts.Length];
                for (int i = 0; i < Materials.Length; i++)
                {
                    StaticModel.Part part = model.Parts[i];
                    Mesh.SetTriangles(part.Indices, i, false);
                    var color = new Color(part.Red, part.Green, part.Blue);
                    Materials[i] = new Material(shader) { hideFlags = HideFlags.DontSave, color = color.gamma };
                    if (part.Image.Length == 0) continue;
                    var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true, false) { hideFlags = HideFlags.DontSave };
                    textures.Add(texture);
                    if (!texture.LoadImage(part.Image, true)) throw new InvalidDataException("模型基础色贴图解码失败");
                    Materials[i].mainTexture = texture;
                }
                Mesh.RecalculateNormals();
                Mesh.RecalculateBounds();
                Mesh.UploadMeshData(true);
            }

            public void Dispose()
            {
                if (Mesh != null) UnityEngine.Object.Destroy(Mesh);
                if (Materials != null) foreach (Material material in Materials) if (material != null) UnityEngine.Object.Destroy(material);
                foreach (Texture2D texture in textures) UnityEngine.Object.Destroy(texture);
                textures.Clear();
                InstanceRenderers.Clear();
                Mesh = null;
                Materials = null;
            }
        }
    }
}
