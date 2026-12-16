using System;
using System.IO;
using System.Text;
using Jiangnan.Domain;
using UnityEngine;

namespace Jiangnan.Persistence
{
    public sealed class UnityWorkCodec : IWorkCodec
    {
        private static readonly UTF8Encoding StrictUtf8 = new UTF8Encoding(false, true);

        public byte[] SerializeDocument(SpaceDocument document)
        {
            if (document == null) throw new ArgumentNullException(nameof(document));
            return StrictUtf8.GetBytes(JsonUtility.ToJson(document, true));
        }

        public SpaceDocument DeserializeDocument(byte[] contents)
        {
            string json = Decode(contents);
            SpaceDocument document = JsonUtility.FromJson<SpaceDocument>(json);
            if (document == null) throw new InvalidDataException("The scene JSON did not contain a work document.");
            return document;
        }

        public byte[] SerializeManifest(WorkManifest manifest)
        {
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));
            return StrictUtf8.GetBytes(JsonUtility.ToJson(manifest, true));
        }

        public WorkManifest DeserializeManifest(byte[] contents)
        {
            string json = Decode(contents);
            WorkManifest manifest = JsonUtility.FromJson<WorkManifest>(json);
            if (manifest == null) throw new InvalidDataException("The work manifest JSON is invalid.");
            return manifest;
        }

        private static string Decode(byte[] contents)
        {
            if (contents == null || contents.Length == 0) throw new InvalidDataException("The JSON file is empty.");
            try { return StrictUtf8.GetString(contents); }
            catch (DecoderFallbackException exception) { throw new InvalidDataException("The JSON file is not valid UTF-8.", exception); }
        }
    }

    public static class UnityWorkStoreFactory
    {
        public const string MainWorkId = "00000000000000000000000000000001";
        public const string WorldWorkId = "00000000000000000000000000000002";
        public const string ExhibitionWorkId = "00000000000000000000000000000003";
        public static string SlotFor(SpaceDocument document) => document?.documentId == StreetKit.ExhibitionId ?
            ExhibitionWorkId : WorldMap.IsOpen(document) ? WorldWorkId : MainWorkId;
        public const int MaximumFileBytes = 32 * 1024 * 1024;
        public const string WindowsWorkRootEnvironmentVariable = "JIANGNAN_WORK_ROOT";

        public static string RootPath
        {
            get
            {
#if UNITY_EDITOR
                // The Editor keeps the authored workspace slot so source-side tests and
                // the existing project data remain compatible.
                return WorkRootResolver.Resolve(@"D:\VR_PICO\UserData\Works",
                    Environment.GetEnvironmentVariable(WindowsWorkRootEnvironmentVariable));
#elif UNITY_STANDALONE_WIN
                // A packaged Player owns a data folder beside its executable by default.
                // The launcher may set this process-only override when it must open an
                // explicitly selected, compatible workspace slot.
                string localRoot = WorkRootResolver.GetPackageLocalRoot(Application.dataPath);
                return WorkRootResolver.Resolve(localRoot,
                    Environment.GetEnvironmentVariable(WindowsWorkRootEnvironmentVariable));
#elif UNITY_ANDROID
                return Path.Combine(Application.persistentDataPath, "Works");
#else
                return Path.Combine(Application.persistentDataPath, "Works");
#endif
            }
        }

        public static WorkStore Create(AssetCatalog catalog, SpaceRules rules)
        {
            string root = RootPath;
            return new WorkStore(root, new UnityWorkStorage(root), new UnityWorkCodec(), catalog, rules);
        }
    }

    public sealed class UnityWorkStorage : IWorkStorage
    {
        private readonly string root;
        private readonly string rootPrefix;
        private readonly StringComparison comparison;
        private readonly int maximumBytes;

        public UnityWorkStorage(string rootDirectory, int maximumBytes = UnityWorkStoreFactory.MaximumFileBytes)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory)) throw new ArgumentException("A work root path is required.", nameof(rootDirectory));
            if (maximumBytes <= 0 || maximumBytes > StaticModel.MaximumBytes) throw new ArgumentOutOfRangeException(nameof(maximumBytes));
            this.maximumBytes = maximumBytes;
            root = Path.GetFullPath(rootDirectory);
            rootPrefix = root.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) ||
                root.EndsWith(Path.AltDirectorySeparatorChar.ToString(), StringComparison.Ordinal)
                ? root : root + Path.DirectorySeparatorChar;
            comparison = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            AssertSafePath(root);
        }

        public bool FileExists(string path)
        {
            AssertSafePath(path);
            return File.Exists(path);
        }

        public byte[] ReadAllBytes(string path)
        {
            AssertSafePath(path);
            FileInfo info = new FileInfo(path);
            if (!info.Exists) throw new FileNotFoundException("Work file not found.", path);
            if (info.Length < 1 || info.Length > maximumBytes)
                throw new InvalidDataException($"The file is empty or exceeds the {maximumBytes / (1024 * 1024)} MiB limit.");
            return File.ReadAllBytes(path);
        }

        public void EnsureDirectory(string path)
        {
            AssertSafePath(path);
            Directory.CreateDirectory(path);
            AssertSafePath(path);
        }

        public void WriteAllBytes(string path, byte[] contents)
        {
            AssertSafePath(path);
            if (contents == null || contents.Length < 1 || contents.Length > maximumBytes)
                throw new InvalidDataException($"The payload is empty or exceeds the {maximumBytes / (1024 * 1024)} MiB limit.");
            string parent = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!Directory.Exists(parent)) throw new DirectoryNotFoundException("The same-directory work folder must exist before writing.");
            using (FileStream stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.WriteThrough))
            {
                stream.Write(contents, 0, contents.Length);
                stream.Flush(true);
            }
        }

        public void MoveAtomic(string sourcePath, string destinationPath)
        {
            AssertSameDirectory(sourcePath, destinationPath);
            if (File.Exists(destinationPath)) throw new IOException("Atomic move destination already exists.");
            File.Move(sourcePath, destinationPath);
        }

        public void ReplaceAtomic(string sourcePath, string destinationPath)
        {
            AssertSameDirectory(sourcePath, destinationPath);
            if (!File.Exists(destinationPath)) throw new FileNotFoundException("Atomic replace destination does not exist.", destinationPath);
            File.Replace(sourcePath, destinationPath, null);
        }

        public void DeleteFile(string path)
        {
            AssertSafePath(path);
            File.Delete(path);
        }

        private void AssertSameDirectory(string sourcePath, string destinationPath)
        {
            AssertSafePath(sourcePath);
            AssertSafePath(destinationPath);
            string sourceParent = Path.GetDirectoryName(Path.GetFullPath(sourcePath));
            string destinationParent = Path.GetDirectoryName(Path.GetFullPath(destinationPath));
            if (!string.Equals(sourceParent, destinationParent, comparison))
                throw new InvalidOperationException("Atomic replacement must remain in the same directory.");
        }

        private void AssertSafePath(string path)
        {
            string fullPath = Path.GetFullPath(path);
            bool isRoot = string.Equals(fullPath, root, comparison);
            if (!isRoot && !fullPath.StartsWith(rootPrefix, comparison))
                throw new InvalidOperationException("A Unity work-storage path escaped its dedicated data root.");
            string current = fullPath;
            while (!string.IsNullOrEmpty(current) && (string.Equals(current, root, comparison) || current.StartsWith(rootPrefix, comparison)))
            {
                if (Directory.Exists(current) || File.Exists(current))
                {
                    FileAttributes attributes = File.GetAttributes(current);
                    if ((attributes & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidOperationException("A work-storage path crosses a symbolic link or reparse point.");
                }

                string parent = Path.GetDirectoryName(current);
                if (string.IsNullOrEmpty(parent) || string.Equals(current, root, comparison)) break;
                current = parent;
            }
        }
    }
}
