using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using Jiangnan.Domain;

namespace Jiangnan.Persistence
{
    [Serializable]
    public sealed class WorkManifest
    {
        public int schemaVersion = 1;
        public string documentId;
        public string sceneSha256;
    }

    public interface IWorkStorage
    {
        bool FileExists(string path);
        byte[] ReadAllBytes(string path);
        void EnsureDirectory(string path);
        void WriteAllBytes(string path, byte[] contents);
        void MoveAtomic(string sourcePath, string destinationPath);
        void ReplaceAtomic(string sourcePath, string destinationPath);
        void DeleteFile(string path);
    }

    public interface IWorkCodec
    {
        byte[] SerializeDocument(SpaceDocument document);
        SpaceDocument DeserializeDocument(byte[] contents);
        byte[] SerializeManifest(WorkManifest manifest);
        WorkManifest DeserializeManifest(byte[] contents);
    }

    public interface IWorkAssetCatalog
    {
        bool TryGet(string assetId, out AssetDefinition definition);
    }

    public sealed class WorkAssetCatalogAdapter : IWorkAssetCatalog
    {
        private readonly AssetCatalog catalog;

        public WorkAssetCatalogAdapter(AssetCatalog catalog)
        {
            this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
        }

        public bool TryGet(string assetId, out AssetDefinition definition)
        {
            return catalog.TryGet(assetId, out definition);
        }
    }

    public sealed class WorkSaveResult
    {
        public bool Succeeded { get; private set; }
        public string Error { get; private set; }

        internal WorkSaveResult(bool succeeded, string error)
        {
            Succeeded = succeeded;
            Error = error;
        }
    }

    public sealed class WorkLoadResult
    {
        public bool Succeeded { get; private set; }
        public bool RecoveredFromBackup { get; private set; }
        public SpaceDocument Document { get; private set; }
        public string Error { get; private set; }
        public string Warning { get; private set; }
        public string CurrentError { get; private set; }
        public string BackupError { get; private set; }

        internal WorkLoadResult(bool succeeded, bool recoveredFromBackup, SpaceDocument document,
            string error, string warning, string currentError, string backupError)
        {
            Succeeded = succeeded;
            RecoveredFromBackup = recoveredFromBackup;
            Document = document;
            Error = error;
            Warning = warning;
            CurrentError = currentError;
            BackupError = backupError;
        }
    }

    public static class WorkDocumentValidator
    {
        public static string Validate(SpaceDocument document, AssetCatalog catalog, SpaceRules rules)
        {
            if (catalog == null)
            {
                return "An asset catalog is required.";
            }

            return Validate(document, new WorkAssetCatalogAdapter(catalog), rules);
        }

        public static string Validate(SpaceDocument document, IWorkAssetCatalog catalog, SpaceRules rules)
        {
            if (document == null)
            {
                return "A work document is required.";
            }

            if (catalog == null || rules == null)
            {
                return "An asset catalog and space rules are required.";
            }

            if (document.schemaVersion != 1)
            {
                return "The work document schema version is unsupported.";
            }

            if (!ValidIdentifier(document.documentId) || !ValidIdentifier(document.documentEpoch) ||
                !ValidIdentifier(document.templateId) || !ValidIdentifier(document.environmentPreset))
            {
                return "Document, epoch, template, and environment IDs must be non-empty valid identifiers.";
            }

            if (document.revision < 0 || document.templateVersion < 1)
            {
                return "Document revision and template version must be non-negative and positive, respectively.";
            }

            string mapError = WorldMap.Validate(document);
            if (mapError != null) return mapError;
            rules = rules.ForDocument(document);
            if (document.entities == null || document.entities.Count > rules.EntityLimit)
            {
                return "The work document object list is missing or exceeds the current object limit.";
            }

            System.Collections.Generic.HashSet<string> entityIds =
                new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal);
            foreach (SceneEntity entity in document.entities)
            {
                if (entity == null || !ValidIdentifier(entity.entityId) || !entityIds.Add(entity.entityId))
                {
                    return "Work objects must have unique valid IDs.";
                }

                if (entity.entityVersion < 1)
                {
                    return "Work object versions must be positive.";
                }

                if (!ValidIdentifier(entity.assetId) || !catalog.TryGet(entity.assetId, out AssetDefinition asset))
                {
                    return "A work object references an unknown or invalid asset ID.";
                }

                string craftError = Workshop.Validate(entity, catalog.TryGet);
                if (craftError != null) return craftError;
                string transformError = rules.ValidateTransform(asset, entity.transform, document.entities, entity.entityId);
                if (transformError != null)
                {
                    return transformError;
                }
            }

            return null;
        }

        private static bool ValidIdentifier(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 128)
            {
                return false;
            }

            foreach (char character in value)
            {
                if (char.IsControl(character))
                {
                    return false;
                }
            }

            return true;
        }
    }

    public sealed class WorkStore
    {
        public const int CurrentSchemaVersion = 1;
        public const string ManifestFileName = "manifest.json";
        public const string SceneFileName = "scene.json";
        public const string PreviousSceneFileName = "scene.previous.json";

        private readonly string rootDirectory;
        private readonly string rootPrefix;
        private readonly IWorkStorage storage;
        private readonly IWorkCodec codec;
        private readonly IWorkAssetCatalog catalog;
        private readonly SpaceRules rules;
        private readonly object sync = new object();
        private readonly StringComparison pathComparison;

        public WorkStore(string rootDirectory, IWorkStorage storage, IWorkCodec codec,
            IWorkAssetCatalog catalog, SpaceRules rules)
        {
            if (string.IsNullOrWhiteSpace(rootDirectory))
            {
                throw new ArgumentException("A fixed work-store root directory is required.", nameof(rootDirectory));
            }

            this.rootDirectory = Path.GetFullPath(rootDirectory);
            rootPrefix = EnsureTrailingSeparator(this.rootDirectory);
            this.storage = storage ?? throw new ArgumentNullException(nameof(storage));
            this.codec = codec ?? throw new ArgumentNullException(nameof(codec));
            this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            this.rules = rules ?? throw new ArgumentNullException(nameof(rules));
            pathComparison = Path.DirectorySeparatorChar == '\\' ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        }

        public WorkStore(string rootDirectory, IWorkStorage storage, IWorkCodec codec,
            AssetCatalog catalog, SpaceRules rules)
            : this(rootDirectory, storage, codec, new WorkAssetCatalogAdapter(catalog), rules)
        {
        }

        public WorkSaveResult Save(string workId, SpaceDocument document)
        {
            if (!ValidWorkId(workId))
            {
                return new WorkSaveResult(false, "Work ID must be exactly 32 hexadecimal characters in Guid N format.");
            }

            lock (sync)
            {
                string workDirectory = GetWorkDirectory(workId);
                string scenePath = GetWorkFile(workDirectory, SceneFileName);
                string manifestPath = GetWorkFile(workDirectory, ManifestFileName);
                string previousPath = GetWorkFile(workDirectory, PreviousSceneFileName);
                string sceneTempPath = null;
                string manifestTempPath = null;
                string previousTempPath = null;

                try
                {
                    SpaceDocument candidate = document == null ? null : document.Clone();
                    string validationError = WorkDocumentValidator.Validate(candidate, catalog, rules);
                    if (validationError != null)
                    {
                        return new WorkSaveResult(false, validationError);
                    }

                    foreach (SceneEntity item in candidate.entities)
                        if (item.craft != null) item.craft.owner = null;
                    if (WorldMap.IsOpen(candidate))
                    {
                        storage.EnsureDirectory(workDirectory);
                        WritePartitions(workDirectory, candidate);
                    }
                    byte[] sceneBytes = codec.SerializeDocument(candidate);
                    if (sceneBytes == null || sceneBytes.Length == 0)
                    {
                        return new WorkSaveResult(false, "The document codec produced an empty scene payload.");
                    }

                    WorkManifest manifest = new WorkManifest
                    {
                        schemaVersion = CurrentSchemaVersion,
                        documentId = candidate.documentId,
                        sceneSha256 = ComputeSha256(sceneBytes)
                    };
                    byte[] manifestBytes = codec.SerializeManifest(manifest);
                    if (manifestBytes == null || manifestBytes.Length == 0)
                    {
                        return new WorkSaveResult(false, "The document codec produced an empty manifest payload.");
                    }

                    storage.EnsureDirectory(workDirectory);
                    string token = Guid.NewGuid().ToString("N");
                    sceneTempPath = GetWorkFile(workDirectory, "scene." + token + ".tmp");
                    manifestTempPath = GetWorkFile(workDirectory, "manifest." + token + ".tmp");
                    previousTempPath = GetWorkFile(workDirectory, "scene.previous." + token + ".tmp");

                    storage.WriteAllBytes(sceneTempPath, sceneBytes);
                    storage.WriteAllBytes(manifestTempPath, manifestBytes);
                    byte[] writtenScene = storage.ReadAllBytes(sceneTempPath);
                    byte[] writtenManifest = storage.ReadAllBytes(manifestTempPath);
                    string temporaryError;
                    if (!TryValidateCurrentPair(workDirectory, writtenScene, writtenManifest, out _, out temporaryError))
                    {
                        return new WorkSaveResult(false, temporaryError);
                    }

                    byte[] backupBytes = SelectBackupBytes(workDirectory, scenePath, manifestPath, previousPath);
                    if (backupBytes != null)
                    {
                        storage.WriteAllBytes(previousTempPath, backupBytes);
                        ParseAndValidateDocument(workDirectory, storage.ReadAllBytes(previousTempPath), out _, out string backupValidationError);
                        if (backupValidationError != null)
                        {
                            return new WorkSaveResult(false, backupValidationError);
                        }

                        InstallAtomic(previousTempPath, previousPath);
                    }

                    InstallAtomic(sceneTempPath, scenePath);
                    InstallAtomic(manifestTempPath, manifestPath);
                    return new WorkSaveResult(true, null);
                }
                catch (Exception exception)
                {
                    return new WorkSaveResult(false, exception.Message);
                }
                finally
                {
                    DeleteTemporary(workDirectory, sceneTempPath);
                    DeleteTemporary(workDirectory, manifestTempPath);
                    DeleteTemporary(workDirectory, previousTempPath);
                }
            }
        }

        public WorkLoadResult Load(string workId)
        {
            if (!ValidWorkId(workId))
            {
                const string error = "Work ID must be exactly 32 hexadecimal characters in Guid N format.";
                return new WorkLoadResult(false, false, null, error, null, error, null);
            }

            lock (sync)
            {
                string workDirectory;
                string scenePath;
                string manifestPath;
                string previousPath;
                try
                {
                    workDirectory = GetWorkDirectory(workId);
                    scenePath = GetWorkFile(workDirectory, SceneFileName);
                    manifestPath = GetWorkFile(workDirectory, ManifestFileName);
                    previousPath = GetWorkFile(workDirectory, PreviousSceneFileName);
                }
                catch (Exception exception)
                {
                    return new WorkLoadResult(false, false, null, exception.Message, null, exception.Message, null);
                }

                try
                {
                    if (TryLoadCurrent(workDirectory, scenePath, manifestPath, out SpaceDocument currentDocument, out string currentError))
                    {
                        return new WorkLoadResult(true, false, currentDocument, null, null, null, null);
                    }

                    if (!storage.FileExists(previousPath))
                    {
                        return new WorkLoadResult(false, false, null, currentError, null, currentError,
                            "The previous scene backup is missing.");
                    }

                    byte[] previousBytes = storage.ReadAllBytes(previousPath);
                    if (ParseAndValidateDocument(workDirectory, previousBytes, out SpaceDocument backupDocument, out string backupError))
                    {
                        string warning = "Current work could not be loaded: " + currentError + " Recovered the previous scene backup.";
                        return new WorkLoadResult(true, true, backupDocument, null, warning, currentError, null);
                    }

                    return new WorkLoadResult(false, false, null, currentError, null, currentError, backupError);
                }
                catch (Exception exception)
                {
                    return new WorkLoadResult(false, false, null, exception.Message, null, exception.Message, null);
                }
            }
        }

        private byte[] SelectBackupBytes(string workDirectory, string scenePath, string manifestPath, string previousPath)
        {
            if (storage.FileExists(scenePath) && storage.FileExists(manifestPath))
            {
                byte[] currentScene = storage.ReadAllBytes(scenePath);
                byte[] currentManifest = storage.ReadAllBytes(manifestPath);
                if (TryValidateCurrentPair(workDirectory, currentScene, currentManifest, out _, out _))
                {
                    return currentScene;
                }
            }

            if (storage.FileExists(previousPath))
            {
                byte[] previousBytes = storage.ReadAllBytes(previousPath);
                if (ParseAndValidateDocument(workDirectory, previousBytes, out _, out _))
                {
                    return previousBytes;
                }
            }

            return null;
        }

        private bool TryLoadCurrent(string workDirectory, string scenePath, string manifestPath, out SpaceDocument document, out string error)
        {
            document = null;
            if (!storage.FileExists(manifestPath))
            {
                error = "The current work manifest is missing.";
                return false;
            }

            if (!storage.FileExists(scenePath))
            {
                error = "The current scene file is missing.";
                return false;
            }

            try
            {
                return TryValidateCurrentPair(workDirectory, storage.ReadAllBytes(scenePath),
                    storage.ReadAllBytes(manifestPath), out document, out error);
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }
        }

        private bool TryValidateCurrentPair(string workDirectory, byte[] sceneBytes, byte[] manifestBytes, out SpaceDocument document, out string error)
        {
            document = null;
            error = null;
            if (sceneBytes == null || sceneBytes.Length == 0 || manifestBytes == null || manifestBytes.Length == 0)
            {
                error = "The current work files are empty.";
                return false;
            }

            WorkManifest manifest;
            try
            {
                manifest = codec.DeserializeManifest(manifestBytes);
            }
            catch (Exception exception)
            {
                error = exception.Message;
                return false;
            }

            if (manifest == null || manifest.schemaVersion != CurrentSchemaVersion ||
                !ValidIdentifier(manifest.documentId) || !ValidSha256(manifest.sceneSha256))
            {
                error = "The current work manifest is invalid or uses an unsupported schema.";
                return false;
            }

            string actualHash = ComputeSha256(sceneBytes);
            if (!string.Equals(actualHash, manifest.sceneSha256, StringComparison.OrdinalIgnoreCase))
            {
                error = "The current scene SHA-256 does not match its manifest.";
                return false;
            }

            if (!ParseAndValidateDocument(workDirectory, sceneBytes, out document, out error))
            {
                return false;
            }

            if (!string.Equals(document.documentId, manifest.documentId, StringComparison.Ordinal))
            {
                document = null;
                error = "The current scene document ID does not match its manifest.";
                return false;
            }

            return true;
        }

        private bool ParseAndValidateDocument(string workDirectory, byte[] sceneBytes, out SpaceDocument document, out string error)
        {
            document = null;
            error = null;
            if (sceneBytes == null || sceneBytes.Length == 0)
            {
                error = "The scene payload is empty.";
                return false;
            }

            try
            {
                document = codec.DeserializeDocument(sceneBytes);
                if (WorldMap.IsOpen(document)) ReadPartitions(workDirectory, document);
            }
            catch (Exception exception)
            {
                document = null;
                error = exception.Message;
                return false;
            }

            error = WorkDocumentValidator.Validate(document, catalog, rules);
            if (error != null)
            {
                document = null;
                return false;
            }

            return true;
        }

        // A committed index only refers to immutable, fully written partition files. Both
        // generations can safely share a partition even if a later commit is interrupted.
        private void WritePartitions(string directory, SpaceDocument index)
        {
            var groups = new Dictionary<long, List<SceneEntity>>();
            foreach (SceneEntity entity in index.entities)
            {
                PositionMeters point = entity.transform.positionMeters;
                int x = WorldMap.TileAt(point.x), z = WorldMap.TileAt(point.z);
                long key = WorldMap.Key(x, z);
                if (!groups.TryGetValue(key, out List<SceneEntity> group))
                {
                    group = new List<SceneEntity>();
                    groups.Add(key, group);
                }
                entity.transform.positionMeters = new PositionMeters(point.x - WorldMap.Center(x), point.y,
                    point.z - WorldMap.Center(z));
                group.Add(entity);
            }
            index.entities.Clear();
            foreach (WorldTile tile in index.tiles)
            {
                tile.contentHash = null;
                tile.objectCount = 0;
                if (!groups.TryGetValue(WorldMap.Key(tile.x, tile.z), out List<SceneEntity> group)) continue;
                tile.objectCount = group.Count;
                var partition = new SpaceDocument
                {
                    templateId = "world.tile",
                    tiles = new List<WorldTile> { new WorldTile { x = tile.x, z = tile.z } },
                    entities = group
                };
                byte[] bytes = codec.SerializeDocument(partition);
                tile.contentHash = ComputeSha256(bytes);
                string path = GetWorkFile(directory, "tile-" + tile.contentHash + ".json");
                if (storage.FileExists(path) && ComputeSha256(storage.ReadAllBytes(path)) == tile.contentHash) continue;
                string temporary = GetWorkFile(directory, "tile." + Guid.NewGuid().ToString("N") + ".tmp");
                try
                {
                    storage.WriteAllBytes(temporary, bytes);
                    if (ComputeSha256(storage.ReadAllBytes(temporary)) != tile.contentHash)
                        throw new InvalidDataException("写入地块后校验失败。");
                    InstallAtomic(temporary, path);
                }
                finally { DeleteTemporary(directory, temporary); }
            }
        }

        private void ReadPartitions(string directory, SpaceDocument index)
        {
            string error = WorldMap.Validate(index);
            if (error != null) throw new InvalidDataException(error);
            if (index.entities == null || index.entities.Count != 0) throw new InvalidDataException("开放世界索引包含内嵌物件。");
            foreach (WorldTile tile in index.tiles)
            {
                if (tile.objectCount == 0 && string.IsNullOrEmpty(tile.contentHash)) continue;
                if (!ValidSha256(tile.contentHash) || tile.objectCount == 0) throw new InvalidDataException("地块摘要无效。");
                string path = GetWorkFile(directory, "tile-" + tile.contentHash + ".json");
                byte[] bytes = storage.ReadAllBytes(path);
                if (ComputeSha256(bytes) != tile.contentHash) throw new InvalidDataException("地块 SHA-256 校验失败。");
                SpaceDocument part = codec.DeserializeDocument(bytes);
                if (part == null || part.schemaVersion != 1 || part.templateId != "world.tile" || part.templateVersion != 1 ||
                    part.tiles?.Count != 1 || part.tiles[0] == null || part.tiles[0].x != tile.x || part.tiles[0].z != tile.z ||
                    part.entities?.Count != tile.objectCount) throw new InvalidDataException("地块坐标或物件数量与索引不匹配。");
                foreach (SceneEntity entity in part.entities)
                {
                    if (entity?.transform == null) throw new InvalidDataException("地块内物件缺少位置。");
                    PositionMeters local = entity.transform.positionMeters;
                    if (WorldMap.TileAt(local.x) != 0 || WorldMap.TileAt(local.z) != 0)
                        throw new InvalidDataException("物件位置超出所属地块。");
                    entity.transform.positionMeters = new PositionMeters(local.x + WorldMap.Center(tile.x), local.y,
                        local.z + WorldMap.Center(tile.z));
                    if (WorldMap.Key(entity.transform.positionMeters) != WorldMap.Key(tile.x, tile.z))
                        throw new InvalidDataException("物件坐标还原失败。");
                    index.entities.Add(entity);
                }
            }
        }

        private void InstallAtomic(string sourcePath, string destinationPath)
        {
            EnsureWorkPath(sourcePath, Path.GetDirectoryName(destinationPath));
            EnsureWorkPath(destinationPath, Path.GetDirectoryName(destinationPath));
            if (storage.FileExists(destinationPath))
            {
                storage.ReplaceAtomic(sourcePath, destinationPath);
            }
            else
            {
                storage.MoveAtomic(sourcePath, destinationPath);
            }
        }

        private void DeleteTemporary(string workDirectory, string temporaryPath)
        {
            if (temporaryPath == null)
            {
                return;
            }

            EnsureWorkPath(temporaryPath, workDirectory);
            try
            {
                if (storage.FileExists(temporaryPath))
                {
                    storage.DeleteFile(temporaryPath);
                }
            }
            catch
            {
            }
        }

        private string GetWorkDirectory(string workId)
        {
            string path = Path.GetFullPath(Path.Combine(rootDirectory, workId));
            EnsureWorkPath(path, rootDirectory);
            return path;
        }

        private string GetWorkFile(string workDirectory, string fileName)
        {
            string path = Path.GetFullPath(Path.Combine(workDirectory, fileName));
            EnsureWorkPath(path, workDirectory);
            return path;
        }

        private void EnsureWorkPath(string path, string parentDirectory)
        {
            string fullPath = Path.GetFullPath(path);
            string fullParent = EnsureTrailingSeparator(Path.GetFullPath(parentDirectory));
            if (!fullPath.StartsWith(rootPrefix, pathComparison) || !fullPath.StartsWith(fullParent, pathComparison))
            {
                throw new InvalidOperationException("A work-store path escaped its fixed directory.");
            }

            if (Path.GetDirectoryName(fullPath) != null && !Path.GetFullPath(Path.GetDirectoryName(fullPath)).Equals(
                    Path.GetFullPath(parentDirectory), pathComparison))
            {
                throw new InvalidOperationException("Work files and atomic replacements must remain in the same directory.");
            }
        }

        private static string EnsureTrailingSeparator(string path)
        {
            if (path.EndsWith(Path.DirectorySeparatorChar.ToString(), StringComparison.Ordinal) ||
                path.EndsWith(Path.AltDirectorySeparatorChar.ToString(), StringComparison.Ordinal))
            {
                return path;
            }

            return path + Path.DirectorySeparatorChar;
        }

        private static bool ValidWorkId(string value)
        {
            if (value == null || value.Length != 32)
            {
                return false;
            }

            foreach (char character in value)
            {
                bool hexadecimal = (character >= '0' && character <= '9') ||
                    (character >= 'a' && character <= 'f') || (character >= 'A' && character <= 'F');
                if (!hexadecimal)
                {
                    return false;
                }
            }

            return true;
        }

        private static bool ValidIdentifier(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 128)
            {
                return false;
            }

            foreach (char character in value)
            {
                if (char.IsControl(character))
                {
                    return false;
                }
            }

            return true;
        }

        private static bool ValidSha256(string value)
        {
            if (value == null || value.Length != 64)
            {
                return false;
            }

            foreach (char character in value)
            {
                bool hexadecimal = (character >= '0' && character <= '9') ||
                    (character >= 'a' && character <= 'f') || (character >= 'A' && character <= 'F');
                if (!hexadecimal)
                {
                    return false;
                }
            }

            return true;
        }

        private static string ComputeSha256(byte[] contents)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] hash = sha.ComputeHash(contents);
                StringBuilder builder = new StringBuilder(hash.Length * 2);
                foreach (byte value in hash)
                {
                    builder.Append(value.ToString("x2", CultureInfo.InvariantCulture));
                }

                return builder.ToString();
            }
        }
    }
}
