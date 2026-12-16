using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Jiangnan.Domain;
using Jiangnan.Persistence;

namespace Jiangnan.Validation
{
    public static class WorkStoreTests
    {
        private const string WorkId = "0123456789abcdef0123456789abcdef";
        private const string CubeAsset = "test.cube";

        public static List<string> RunAll()
        {
            List<string> passed = new List<string>();
            Run(passed, "WorkStore.SaveLoadPreservesIDs", SaveLoadPreservesIDs);
            Run(passed, "WorkStore.WorldTileIndexAndLocalMeters", WorldTileIndexAndLocalMeters);
            Run(passed, "WorkStore.WorldDamagedPartitionRecovers", WorldDamagedPartitionRecovers);
            Run(passed, "WorkStore.WorldCommitInterruption", WorldCommitInterruption);
            Run(passed, "WorkStore.PreviousSuccessfulSaveIsRecoverable", PreviousSuccessfulSaveIsRecoverable);
            Run(passed, "WorkStore.HashMismatchRecoversWithoutRepairingCurrent", HashMismatchRecoversWithoutRepairingCurrent);
            Run(passed, "WorkStore.CorruptCurrentRecoversBackup", CorruptCurrentRecoversBackup);
            Run(passed, "WorkStore.CommitFailurePreservesBackup", CommitFailurePreservesBackup);
            Run(passed, "WorkStore.SceneReplaceFailurePreservesCurrentPair", SceneReplaceFailurePreservesCurrentPair);
            Run(passed, "WorkStore.WriteFailurePreservesCurrentPair", WriteFailurePreservesCurrentPair);
            Run(passed, "WorkStore.RejectsUnsafeWorkIDsWithoutStorageAccess", RejectsUnsafeWorkIDsWithoutStorageAccess);
            Run(passed, "WorkStore.RejectsInvalidDocumentsBeforeWriting", RejectsInvalidDocumentsBeforeWriting);
            Run(passed, "WorkStore.OverlappingGreyboxProxiesDoNotBlockSave", OverlappingGreyboxProxiesDoNotBlockSave);
            Run(passed, "WorkStore.SerializerReceivesIsolatedDocument", SerializerReceivesIsolatedDocument);
            Run(passed, "WorkStore.TemporaryFilesStayInsideWorkFolder", TemporaryFilesStayInsideWorkFolder);
            Run(passed, "WorkStore.InitialManifestCommitFailureDoesNotPromoteUncommittedDataToBackup", InitialManifestCommitFailureDoesNotPromoteUncommittedDataToBackup);
            return passed;
        }

        private static void WorldTileIndexAndLocalMeters()
        {
            var fixture = new Fixture();
            SpaceDocument world = WorldMap.Create(fixture.Document("origin", "west", -15.5f));
            world.entities.Add(fixture.Document("other", "east", 5f).entities[0]);
            world.Tile(-2, 0).revision = 19;
            WorkSaveResult saved = fixture.Store.Save(WorkId, world);
            Require(saved.Succeeded, saved.Error);
            Require(world.entities.Count == 2 && world.entities[0].transform.positionMeters.x == -15.5f, "Save changed live coordinates.");
            SpaceDocument index = fixture.Codec.DeserializeDocument(fixture.Storage.Files[fixture.FilePath(WorkStore.SceneFileName)]);
            WorldTile west = index.Tile(-2, 0);
            Require(index.entities.Count == 0 && west.objectCount == 1 && west.contentHash.Length == 64 &&
                index.Tile(1, 0).objectCount == 1 && fixture.Storage.Files.Count == 4, "Incorrect partition index or empty tile payload.");
            SpaceDocument part = fixture.Codec.DeserializeDocument(fixture.Storage.Files[fixture.FilePath("tile-" + west.contentHash + ".json")]);
            Require(part.entities[0].transform.positionMeters.x == 4.5f, "Negative tile did not use local meters.");
            WorkLoadResult loaded = fixture.Store.Load(WorkId);
            Require(loaded.Succeeded && loaded.Document.Tile(-2, 0).revision == 19 && loaded.Document.entities.Count == 2 &&
                loaded.Document.entities.Find(entity => entity.entityId == "east").transform.positionMeters.x == 5f &&
                loaded.Document.entities.Find(entity => entity.entityId == "west").transform.positionMeters.x == -15.5f, "Bad world roundtrip.");
        }

        private static void WorldDamagedPartitionRecovers()
        {
            var fixture = new Fixture();
            SpaceDocument world = WorldMap.Create(fixture.Document("origin", "moving", -5f));
            Require(fixture.Store.Save(WorkId, world).Succeeded, "Initial save failed.");
            world.entities[0].transform.positionMeters.x = 11f;
            world.revision++;
            Require(fixture.Store.Save(WorkId, world).Succeeded, "Second save failed.");
            SpaceDocument index = fixture.Codec.DeserializeDocument(fixture.Storage.Files[fixture.FilePath(WorkStore.SceneFileName)]);
            string path = fixture.FilePath("tile-" + index.Tile(1, 0).contentHash + ".json");
            fixture.Storage.Files[path] = new byte[] { 1, 2, 3 };
            WorkLoadResult recovered = fixture.Store.Load(WorkId);
            Require(recovered.RecoveredFromBackup && recovered.CurrentError.Contains("SHA-256") &&
                recovered.Document.entities[0].transform.positionMeters.x == -5f, "Did not recover complete prior partition set.");
            fixture.Storage.Files.Remove(path);
            Require(fixture.Store.Load(WorkId).RecoveredFromBackup, "Missing partition skipped as empty ground.");
        }

        private static void WorldCommitInterruption()
        {
            var fixture = new Fixture();
            SpaceDocument world = WorldMap.Create(fixture.Document("origin", "moving", -5.25f));
            Require(fixture.Store.Save(WorkId, world).Succeeded, "Initial save failed.");
            world.entities[0].transform.positionMeters.x = 14.5f;
            fixture.Storage.FailNextOperation = "replace:manifest.json";
            Require(!fixture.Store.Save(WorkId, world).Succeeded, "Interrupted save reported success.");
            WorkLoadResult recovered = fixture.Store.Load(WorkId);
            Require(recovered.RecoveredFromBackup && recovered.Document.entities[0].transform.positionMeters.x == -5.25f,
                "Interrupted world update split the two generations.");
            Require(fixture.Store.Save(WorkId, world).Succeeded && fixture.Store.Load(WorkId).Document.entities[0].transform.positionMeters.x == 14.5f,
                "Interrupted world update could not be retried.");
        }

        private static void SaveLoadPreservesIDs()
        {
            Fixture fixture = new Fixture();
            SpaceDocument document = fixture.Document("doc-one", "entity-one", 1f);
            WorkSaveResult save = fixture.Store.Save(WorkId, document);
            Require(save.Succeeded, save.Error ?? "Initial work save failed.");
            WorkLoadResult load = fixture.Store.Load(WorkId);
            Require(load.Succeeded && !load.RecoveredFromBackup, "A saved current work must load without recovery.");
            Require(load.Document.documentId == document.documentId && load.Document.entities[0].entityId == document.entities[0].entityId,
                "Save and load must preserve document and object IDs.");
            Require(load.Document.revision == document.revision && load.Document.documentEpoch == document.documentEpoch,
                "Save and load must preserve revision and epoch metadata.");
        }

        private static void PreviousSuccessfulSaveIsRecoverable()
        {
            Fixture fixture = new Fixture();
            SpaceDocument first = fixture.Document("doc-one", "entity-one", 1f);
            SpaceDocument second = fixture.Document("doc-two", "entity-two", 2f);
            Require(fixture.Store.Save(WorkId, first).Succeeded, "Initial work save failed.");
            Require(fixture.Store.Save(WorkId, second).Succeeded, "Second work save failed.");
            string currentScenePath = fixture.FilePath(WorkStore.SceneFileName);
            fixture.Storage.Files[currentScenePath] = Encoding.UTF8.GetBytes("damaged");
            WorkLoadResult load = fixture.Store.Load(WorkId);
            Require(load.Succeeded && load.RecoveredFromBackup, "A broken current scene must recover the previous successful save.");
            Require(load.Document.documentId == first.documentId, "Recovery must return the previous successful document.");
        }

        private static void HashMismatchRecoversWithoutRepairingCurrent()
        {
            Fixture fixture = new Fixture();
            SpaceDocument first = fixture.Document("doc-one", "entity-one", 1f);
            SpaceDocument second = fixture.Document("doc-two", "entity-two", 2f);
            Require(fixture.Store.Save(WorkId, first).Succeeded, "Initial work save failed.");
            Require(fixture.Store.Save(WorkId, second).Succeeded, "Second work save failed.");
            string manifestPath = fixture.FilePath(WorkStore.ManifestFileName);
            WorkManifest manifest = fixture.Codec.DeserializeManifest(fixture.Storage.Files[manifestPath]);
            manifest.sceneSha256 = new string('0', 64);
            fixture.Storage.Files[manifestPath] = fixture.Codec.SerializeManifest(manifest);
            byte[] corruptManifestBytes = (byte[])fixture.Storage.Files[manifestPath].Clone();
            WorkLoadResult load = fixture.Store.Load(WorkId);
            Require(load.Succeeded && load.RecoveredFromBackup && load.Document.documentId == first.documentId,
                "Hash mismatch must recover the prior scene.");
            Require(BytesEqual(corruptManifestBytes, fixture.Storage.Files[manifestPath]),
                "Recovery must leave corrupt current bytes untouched.");
            Require(load.CurrentError == "The current scene SHA-256 does not match its manifest.",
                "Recovery must report the exact current-scene validation error.");
        }

        private static void CorruptCurrentRecoversBackup()
        {
            Fixture fixture = new Fixture();
            SpaceDocument first = fixture.Document("doc-one", "entity-one", 1f);
            SpaceDocument second = fixture.Document("doc-two", "entity-two", 2f);
            Require(fixture.Store.Save(WorkId, first).Succeeded, "Initial work save failed.");
            Require(fixture.Store.Save(WorkId, second).Succeeded, "Second work save failed.");
            string currentScenePath = fixture.FilePath(WorkStore.SceneFileName);
            fixture.Storage.Files[currentScenePath] = Encoding.UTF8.GetBytes("corrupt-current-bytes");
            byte[] corruptCurrent = (byte[])fixture.Storage.Files[currentScenePath].Clone();
            WorkLoadResult load = fixture.Store.Load(WorkId);
            Require(load.Succeeded && load.RecoveredFromBackup && load.Document.documentId == first.documentId,
                "An unparseable current scene must recover the valid backup.");
            Require(BytesEqual(corruptCurrent, fixture.Storage.Files[currentScenePath]),
                "Loading from backup must not overwrite the damaged current scene.");
            Require(load.CurrentError == "The current scene SHA-256 does not match its manifest.",
                "The original current-file integrity error must remain available.");
        }

        private static void CommitFailurePreservesBackup()
        {
            Fixture fixture = new Fixture();
            SpaceDocument first = fixture.Document("doc-one", "entity-one", 1f);
            SpaceDocument second = fixture.Document("doc-two", "entity-two", 2f);
            Require(fixture.Store.Save(WorkId, first).Succeeded, "Initial work save failed.");
            fixture.Storage.FailNextOperation = "replace:manifest.json";
            WorkSaveResult failedSave = fixture.Store.Save(WorkId, second);
            Require(!failedSave.Succeeded && failedSave.Error == "Injected failure: replace:manifest.json",
                "Manifest commit failure must preserve the exact storage error.");
            WorkLoadResult load = fixture.Store.Load(WorkId);
            Require(load.Succeeded && load.RecoveredFromBackup && load.Document.documentId == first.documentId,
                "A manifest commit failure must leave a recoverable previous scene.");
        }

        private static void WriteFailurePreservesCurrentPair()
        {
            Fixture fixture = new Fixture();
            SpaceDocument first = fixture.Document("doc-one", "entity-one", 1f);
            Require(fixture.Store.Save(WorkId, first).Succeeded, "Initial work save failed.");
            fixture.Storage.FailNextOperation = "write";
            WorkSaveResult failedSave = fixture.Store.Save(WorkId, fixture.Document("doc-two", "entity-two", 2f));
            Require(!failedSave.Succeeded && failedSave.Error == "Injected failure: write",
                "A temporary write failure must be reported exactly.");
            WorkLoadResult load = fixture.Store.Load(WorkId);
            Require(load.Succeeded && !load.RecoveredFromBackup && load.Document.documentId == first.documentId,
                "A failure before commit must preserve the original valid current pair.");
        }

        private static void SceneReplaceFailurePreservesCurrentPair()
        {
            Fixture fixture = new Fixture();
            SpaceDocument first = fixture.Document("doc-one", "entity-one", 1f);
            Require(fixture.Store.Save(WorkId, first).Succeeded, "Initial work save failed.");
            fixture.Storage.FailNextOperation = "replace:scene.json";
            WorkSaveResult failedSave = fixture.Store.Save(WorkId, fixture.Document("doc-two", "entity-two", 2f));
            Require(!failedSave.Succeeded && failedSave.Error == "Injected failure: replace:scene.json",
                "A scene replacement failure must preserve the exact storage error.");
            WorkLoadResult load = fixture.Store.Load(WorkId);
            Require(load.Succeeded && !load.RecoveredFromBackup && load.Document.documentId == first.documentId,
                "A failed scene replacement must preserve the original current pair.");
            foreach (string path in fixture.Storage.Files.Keys)
            {
                Require(!Path.GetFileName(path).EndsWith(".tmp", StringComparison.Ordinal),
                    "Failed saves must clean temporary files when storage cleanup succeeds.");
            }
        }

        private static void RejectsUnsafeWorkIDsWithoutStorageAccess()
        {
            Fixture fixture = new Fixture();
            string[] invalidIds = { "../escape", "0123456789abcdef0123456789abcde", "0123456789abcdef0123456789abcdef/", "0123456789abcdef0123456789abcdeg" };
            foreach (string invalidId in invalidIds)
            {
                WorkSaveResult result = fixture.Store.Save(invalidId, fixture.Document("doc", "entity", 1f));
                Require(!result.Succeeded && result.Error.Contains("Guid N"), "Unsafe work IDs must be rejected.");
            }

            Require(fixture.Storage.Operations.Count == 0, "Invalid work IDs must not touch storage.");
        }

        private static void RejectsInvalidDocumentsBeforeWriting()
        {
            Fixture fixture = new Fixture(1);
            SpaceDocument valid = fixture.Document("doc-one", "entity-one", 1f);
            List<SpaceDocument> invalidDocuments = new List<SpaceDocument>();
            SpaceDocument wrongSchema = valid.Clone();
            wrongSchema.schemaVersion = 99;
            invalidDocuments.Add(wrongSchema);
            SpaceDocument missingEpoch = valid.Clone();
            missingEpoch.documentEpoch = null;
            invalidDocuments.Add(missingEpoch);
            SpaceDocument negativeRevision = valid.Clone();
            negativeRevision.revision = -1;
            invalidDocuments.Add(negativeRevision);
            SpaceDocument unknownAsset = valid.Clone();
            unknownAsset.entities[0].assetId = "missing.asset";
            invalidDocuments.Add(unknownAsset);
            SpaceDocument infinitePosition = valid.Clone();
            infinitePosition.entities[0].transform.positionMeters = new PositionMeters(float.PositiveInfinity, 0f, 0f);
            invalidDocuments.Add(infinitePosition);
            SpaceDocument invalidScale = valid.Clone();
            invalidScale.entities[0].transform.uniformScale = 0.25f;
            invalidDocuments.Add(invalidScale);
            SpaceDocument outsideFootprint = valid.Clone();
            outsideFootprint.entities[0].transform.positionMeters = new PositionMeters(5.75f, 0f, 0f);
            invalidDocuments.Add(outsideFootprint);
            SpaceDocument invalidEntityVersion = valid.Clone();
            invalidEntityVersion.entities[0].entityVersion = 0;
            invalidDocuments.Add(invalidEntityVersion);
            SpaceDocument duplicateIds = valid.Clone();
            duplicateIds.entities.Add(duplicateIds.entities[0].Clone());
            invalidDocuments.Add(duplicateIds);
            SpaceDocument overLimit = valid.Clone();
            overLimit.entities.Add(new SceneEntity
            {
                entityId = "entity-two",
                assetId = CubeAsset,
                entityVersion = 1,
                transform = new EntityTransform { positionMeters = new PositionMeters(0f, 0f, 0f), uniformScale = 1f }
            });
            invalidDocuments.Add(overLimit);
            foreach (SpaceDocument invalid in invalidDocuments)
            {
                int operationCount = fixture.Storage.Operations.Count;
                WorkSaveResult result = fixture.Store.Save(WorkId, invalid);
                Require(!result.Succeeded && !string.IsNullOrWhiteSpace(result.Error), "Invalid documents must be rejected with a reason.");
                Require(fixture.Storage.Operations.Count == operationCount, "Validation failures must happen before storage writes.");
            }
        }

        private static void OverlappingGreyboxProxiesDoNotBlockSave()
        {
            Fixture fixture = new Fixture(2);
            SpaceDocument overlapping = fixture.Document("doc-overlap", "entity-one", 1f);
            SceneEntity second = overlapping.entities[0].Clone();
            second.entityId = "entity-two";
            overlapping.entities.Add(second);
            WorkSaveResult result = fixture.Store.Save(WorkId, overlapping);
            Require(result.Succeeded, result.Error ?? "A work with overlapping greybox proxies must remain saveable.");
            Require(fixture.Storage.Operations.Count > 0, "The accepted overlap save must commit through normal work storage.");
        }

        private static void SerializerReceivesIsolatedDocument()
        {
            Fixture fixture = new Fixture();
            SpaceDocument document = fixture.Document("doc-one", "entity-one", 1f);
            fixture.Codec.MutateDocumentDuringSerialize = true;
            WorkSaveResult save = fixture.Store.Save(WorkId, document);
            Require(save.Succeeded, save.Error ?? "Isolated document save failed.");
            Require(document.entities[0].transform.positionMeters.x == 1f,
                "Serializer-side changes must not leak back into the caller document.");
            WorkLoadResult load = fixture.Store.Load(WorkId);
            Require(load.Succeeded && load.Document.entities[0].transform.positionMeters.x == 1f,
                "The serialized document must be isolated from serializer-side mutations.");
        }

        private static void TemporaryFilesStayInsideWorkFolder()
        {
            Fixture fixture = new Fixture();
            Require(fixture.Store.Save(WorkId, fixture.Document("doc-one", "entity-one", 1f)).Succeeded,
                "Temporary path check setup save failed.");
            string workDirectory = fixture.DirectoryPath;
            foreach (string path in fixture.Storage.Operations)
            {
                Require(path.Equals(workDirectory, StringComparison.OrdinalIgnoreCase) ||
                    path.StartsWith(workDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase),
                    "All file operations must stay below the one work folder.");
            }

            foreach (KeyValuePair<string, byte[]> file in fixture.Storage.Files)
            {
                Require(!Path.GetFileName(file.Key).EndsWith(".tmp", StringComparison.Ordinal),
                    "Temporary files must be cleaned after a completed save.");
            }

            foreach (string[] replacement in fixture.Storage.AtomicPaths)
            {
                Require(Path.GetDirectoryName(replacement[0]) == Path.GetDirectoryName(replacement[1]),
                    "Atomic moves and replacements must remain in one directory.");
            }
        }

        private static void InitialManifestCommitFailureDoesNotPromoteUncommittedDataToBackup()
        {
            Fixture fixture = new Fixture();
            fixture.Storage.FailNextOperation = "move:manifest.json";
            SpaceDocument initial = fixture.Document("uncommitted", "entity-one", 1f);
            WorkSaveResult failedSave = fixture.Store.Save(WorkId, initial);
            Require(!failedSave.Succeeded && failedSave.Error == "Injected failure: move:manifest.json",
                "A first-save manifest marker failure must be reported.");
            WorkLoadResult failedLoad = fixture.Store.Load(WorkId);
            Require(!failedLoad.Succeeded && !failedLoad.RecoveredFromBackup && failedLoad.Document == null,
                "A first, never-committed scene must not be advertised as a successful backup.");
            Require(!fixture.Storage.FileExists(fixture.FilePath(WorkStore.PreviousSceneFileName)),
                "An uncommitted first candidate must not be installed as scene.previous.json.");
            Require(fixture.Storage.FileExists(fixture.FilePath(WorkStore.SceneFileName)),
                "Atomic filesystems may leave the new scene before the manifest commit fails; the missing manifest must keep it untrusted.");
        }

        private static bool BytesEqual(byte[] first, byte[] second)
        {
            if (first == null || second == null || first.Length != second.Length)
            {
                return false;
            }

            for (int index = 0; index < first.Length; index++)
            {
                if (first[index] != second[index])
                {
                    return false;
                }
            }

            return true;
        }

        private static void Run(List<string> passed, string name, Action test)
        {
            test();
            passed.Add(name);
        }

        private static void Require(bool condition, string failure)
        {
            if (!condition)
            {
                throw new InvalidOperationException(failure);
            }
        }

        private sealed class Fixture
        {
            private readonly SpaceRules rules;
            private readonly AssetCatalog catalog;
            public readonly MemoryWorkStorage Storage = new MemoryWorkStorage();
            public readonly MemoryWorkCodec Codec = new MemoryWorkCodec();
            public readonly WorkStore Store;
            public readonly string DirectoryPath;

            public Fixture(int entityLimit = 60)
            {
                catalog = new AssetCatalog("test-catalog", new[] { new AssetDefinition(CubeAsset, 0.5f, 0.5f, 0.5f, 2f) });
                rules = new SpaceRules(-6f, 6f, -6f, 6f, entityLimit, catalog);
                DirectoryPath = Path.GetFullPath(Path.Combine("D:\\VR_PICO", ".agent_tmp", "work-store-tests", WorkId));
                Store = new WorkStore(Path.GetDirectoryName(DirectoryPath), Storage, Codec, catalog, rules);
            }

            public SpaceDocument Document(string documentId, string entityId, float horizontal)
            {
                return new SpaceDocument
                {
                    schemaVersion = 1,
                    documentId = documentId,
                    documentEpoch = "epoch-" + documentId,
                    revision = 7,
                    templateId = "graybox",
                    templateVersion = 1,
                    environmentPreset = "neutral",
                    entities = new List<SceneEntity>
                    {
                        new SceneEntity
                        {
                            entityId = entityId,
                            assetId = CubeAsset,
                            entityVersion = 3,
                            transform = new EntityTransform
                            {
                                positionMeters = new PositionMeters(horizontal, 0f, 0f),
                                yawDegrees = 0f,
                                uniformScale = 1f
                            }
                        }
                    }
                };
            }

            public string FilePath(string fileName)
            {
                return Path.Combine(DirectoryPath, fileName);
            }
        }

        private sealed class MemoryWorkStorage : IWorkStorage
        {
            public readonly Dictionary<string, byte[]> Files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
            public readonly List<string> Operations = new List<string>();
            public readonly List<string[]> AtomicPaths = new List<string[]>();
            public string FailNextOperation;

            public bool FileExists(string path)
            {
                return Files.ContainsKey(path);
            }

            public byte[] ReadAllBytes(string path)
            {
                if (!Files.TryGetValue(path, out byte[] contents))
                {
                    throw new FileNotFoundException("In-memory work file was not found.", path);
                }

                return (byte[])contents.Clone();
            }

            public void EnsureDirectory(string path)
            {
                Operations.Add(path);
            }

            public void WriteAllBytes(string path, byte[] contents)
            {
                Operations.Add(path);
                ThrowIfFailed("write");
                Files[path] = (byte[])contents.Clone();
            }

            public void MoveAtomic(string sourcePath, string destinationPath)
            {
                Operations.Add(sourcePath);
                Operations.Add(destinationPath);
                AtomicPaths.Add(new[] { sourcePath, destinationPath });
                ThrowIfFailed("move:" + Path.GetFileName(destinationPath));
                if (Files.ContainsKey(destinationPath))
                {
                    throw new IOException("Atomic move destination already exists.");
                }

                Files[destinationPath] = Files[sourcePath];
                Files.Remove(sourcePath);
            }

            public void ReplaceAtomic(string sourcePath, string destinationPath)
            {
                Operations.Add(sourcePath);
                Operations.Add(destinationPath);
                AtomicPaths.Add(new[] { sourcePath, destinationPath });
                ThrowIfFailed("replace:" + Path.GetFileName(destinationPath));
                Files[destinationPath] = Files[sourcePath];
                Files.Remove(sourcePath);
            }

            public void DeleteFile(string path)
            {
                Operations.Add(path);
                Files.Remove(path);
            }

            private void ThrowIfFailed(string operation)
            {
                if (FailNextOperation == operation)
                {
                    FailNextOperation = null;
                    throw new IOException("Injected failure: " + operation);
                }
            }
        }

        private sealed class MemoryWorkCodec : IWorkCodec
        {
            private readonly Dictionary<string, SpaceDocument> documents = new Dictionary<string, SpaceDocument>(StringComparer.Ordinal);
            private readonly Dictionary<string, WorkManifest> manifests = new Dictionary<string, WorkManifest>(StringComparer.Ordinal);
            private int nextDocumentToken;
            private int nextManifestToken;
            public bool MutateDocumentDuringSerialize;

            public byte[] SerializeDocument(SpaceDocument document)
            {
                SpaceDocument copy = document.Clone();
                if (MutateDocumentDuringSerialize)
                {
                    MutateDocumentDuringSerialize = false;
                    document.entities[0].transform.positionMeters = new PositionMeters(500f, 0f, 0f);
                }

                string token = "doc:" + nextDocumentToken++;
                documents.Add(token, copy);
                return Encoding.UTF8.GetBytes(token);
            }

            public SpaceDocument DeserializeDocument(byte[] contents)
            {
                string token = Encoding.UTF8.GetString(contents);
                if (!documents.TryGetValue(token, out SpaceDocument document))
                {
                    throw new FormatException("Unknown fake document payload.");
                }

                return document.Clone();
            }

            public byte[] SerializeManifest(WorkManifest manifest)
            {
                string token = "manifest:" + nextManifestToken++;
                manifests.Add(token, new WorkManifest
                {
                    schemaVersion = manifest.schemaVersion,
                    documentId = manifest.documentId,
                    sceneSha256 = manifest.sceneSha256
                });
                return Encoding.UTF8.GetBytes(token);
            }

            public WorkManifest DeserializeManifest(byte[] contents)
            {
                string token = Encoding.UTF8.GetString(contents);
                if (!manifests.TryGetValue(token, out WorkManifest manifest))
                {
                    throw new FormatException("Unknown fake manifest payload.");
                }

                return new WorkManifest
                {
                    schemaVersion = manifest.schemaVersion,
                    documentId = manifest.documentId,
                    sceneSha256 = manifest.sceneSha256
                };
            }
        }
    }
}
