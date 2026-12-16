using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using Jiangnan.Domain;
using Jiangnan.Persistence;
using UnityEngine;

namespace Jiangnan.Networking
{
    public static class RoomPlayerSmokeTest
    {
        public static IEnumerator RunWorkRoot(GrayboxRoomAdapter adapter, string action, string[] arguments)
        {
            string expectedRoot = ReadArgument(arguments, "--expected-work-root");
            string reportPath = ReadArgument(arguments, "--work-root-report");
            string workspace = Path.GetFullPath(@"D:\VR_PICO");
            string workspacePrefix = workspace + Path.DirectorySeparatorChar;
            string resolvedReport = Path.GetFullPath(reportPath);
            if (!resolvedReport.StartsWith(workspacePrefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Storage smoke reports must remain inside the workspace.");
            WorkRootReport report = new WorkRootReport
            {
                action = action,
                buildGuid = Application.buildGUID,
                startedUtc = DateTime.UtcNow.ToString("o"),
                root = UnityWorkStoreFactory.RootPath,
                expectedRoot = Path.GetFullPath(expectedRoot),
                evidenceKind = "One Windows Player factory save or load; not GUI, PICO, LAN, or performance acceptance"
            };
            Exception failure = null;
            try
            {
                Require(string.Equals(report.root, report.expectedRoot, StringComparison.OrdinalIgnoreCase),
                    "The runtime work-store root differs from the requested isolated test root.");
                Require(report.root.StartsWith(workspacePrefix, StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(report.root, @"D:\VR_PICO\UserData\Works", StringComparison.OrdinalIgnoreCase),
                    "A storage smoke must not save or load the formal work slot.");
                WorkStore store = UnityWorkStoreFactory.Create(EditorAssetLibrary.Catalog,
                    new SpaceRules(-6f, 6f, -6f, 6f, 60, EditorAssetLibrary.Catalog));
                if (Directory.Exists(Path.Combine(report.root, UnityWorkStoreFactory.ExhibitionWorkId)))
                {
                    WorkLoadResult demo = store.Load(UnityWorkStoreFactory.ExhibitionWorkId);
                    Require(demo.Succeeded && !demo.RecoveredFromBackup && demo.Document.documentId == StreetKit.ExhibitionId &&
                        demo.Document.tiles.Count == 26 && demo.Document.entities.Count == 67,
                        demo.Error ?? "The bundled exhibition is incomplete.");
                    foreach (string id in new[] { "festival.example.1", "festival.example.2", "festival.example.3" })
                    {
                        SceneEntity product = Find(demo.Document, id);
                        Require(product?.craft?.done == true && Workshop.IsProduct(product.assetId), "Missing exhibition work " + id);
                        report.exhibitionProducts++;
                    }
                }
                if (action == "write")
                {
                    string manifest = Path.Combine(report.root, UnityWorkStoreFactory.MainWorkId, WorkStore.ManifestFileName);
                    Require(!File.Exists(manifest), "A storage smoke write must use a fresh isolated slot.");
                    adapter.LoadCourtyardReference(false);
                    WorkSaveResult saved = adapter.SaveCurrentWork(store, UnityWorkStoreFactory.MainWorkId);
                    Require(saved.Succeeded, saved.Error ?? "The factory-backed package-local save failed.");
                }
                else if (action == "read")
                {
                    WorkLoadResult loaded = adapter.LoadWork(store, UnityWorkStoreFactory.MainWorkId);
                    Require(loaded.Succeeded && !loaded.RecoveredFromBackup,
                        loaded.Error ?? "A fresh process did not load the complete factory-backed work slot.");
                }
                else throw new ArgumentException("The work-root smoke action must be write or read.");
                report.finalState = adapter.CurrentSnapshot;
                Require(report.finalState.templateId == JiangnanCourtyardTemplate.TemplateId &&
                    report.finalState.templateVersion == JiangnanCourtyardTemplate.TemplateVersion &&
                    report.finalState.entities.Count == 42 &&
                    Find(report.finalState, JiangnanCourtyardTemplate.WindowHostEntityId) != null,
                    "The package-local test work did not preserve its 12m reference template and stable window ID.");
                report.status = "PASSED";
            }
            catch (Exception exception)
            {
                failure = exception;
                report.status = "FAILED";
                report.error = exception.ToString();
            }
            report.finishedUtc = DateTime.UtcNow.ToString("o");
            Directory.CreateDirectory(Path.GetDirectoryName(resolvedReport));
            File.WriteAllText(resolvedReport, JsonUtility.ToJson(report, true));
            Debug.Log("JIANGNAN_WORK_ROOT_SMOKE " + report.status + " " + resolvedReport);
            if (failure != null) Debug.LogException(failure);
            adapter.StopSession();
            Application.Quit(failure == null ? 0 : 1);
            yield break;
        }

        private static string ReadArgument(string[] arguments, string name)
        {
            int index = Array.IndexOf(arguments, name);
            if (index < 0 || index + 1 >= arguments.Length || string.IsNullOrWhiteSpace(arguments[index + 1]))
                throw new ArgumentException("Required storage smoke argument missing: " + name);
            return arguments[index + 1];
        }

        [Serializable]
        private sealed class WorkRootReport
        {
            public string action, buildGuid, startedUtc, finishedUtc, root, expectedRoot, evidenceKind, status, error;
            public int exhibitionProducts;
            public SpaceDocument finalState;
        }

        public static IEnumerator RunEditor(GrayboxRoomAdapter adapter)
        {
            Report report = new Report
            {
                role = "offline-editor",
                buildGuid = Application.buildGUID,
                unity = Application.unityVersion,
                startedUtc = DateTime.UtcNow.ToString("o"),
                evidenceKind = "Single Windows Unity Player logic and real D-drive JSON work-slot operations; not visible mouse/keyboard, PICO, or performance verification"
            };
            Exception failure = null;
            try
            {
                SpaceDocument initial = adapter.CurrentSnapshot;
                Require(adapter.Status == "单机编辑已就绪", "Unexpected initial connection label: " + adapter.Status);
                Require(initial.entities.Count == 1 && initial.revision == 0, "Offline graybox starter document differs.");
                Require(GrayboxAssetSet.Items.Count == 23, "The built-in geometry catalog is incomplete.");
                Require(EditorAssetLibrary.Items.Count == 24 + StreetKit.Items.Count + Workshop.Items.Count + RuntimeModels.Count && EditorAssetLibrary.Version == "asset-library-6",
                    "The shared editor library must expose 23 garden assets and one additional-topic example.");
                report.checks.Add("offline room starts with one entity and exposes 23 garden modules plus the generic crate");

                string rockId = adapter.Create("builtin.yard.rock-a", new EntityTransform
                {
                    positionMeters = new PositionMeters(1f, 0f, 1f), yawDegrees = 0f, uniformScale = 1f
                });
                Require(adapter.CurrentSnapshot.entities.Count == 2 && adapter.CurrentSnapshot.revision == 1,
                    "Adding a catalog module did not create one formal revision.");
                report.checks.Add("catalog module addition commits through the shared edit authority");

                const string genericAssetId = EditorAssetLibrary.IndustrialCrateId;
                if (!EditorAssetLibrary.TryGet(genericAssetId, out GrayboxAssetSpec genericSpec) ||
                    !EditorAssetLibrary.Catalog.TryGet(genericAssetId, out AssetDefinition genericDefinition))
                    throw new InvalidOperationException("The non-garden example asset is missing a descriptor or domain rule.");
                string genericEntityId = null;

                RoomWireMessage editLease = null;
                Action<RoomWireMessage> leaseListener = message =>
                {
                    if (message.kind == RoomMessageKind.LeaseResult && message.entityId == rockId) editLease = message.Clone();
                };
                adapter.MessageReceived += leaseListener;
                try
                {
                    adapter.AcquireEdit(rockId);
                    Require(editLease != null && editLease.accepted, "The offline authority did not grant an uncontended edit lease.");
                }
                finally
                {
                    adapter.MessageReceived -= leaseListener;
                }

                CommandResult transform = adapter.Submit(EditCommandType.SetTransform, rockId, new EntityTransform
                {
                    positionMeters = new PositionMeters(2f, 0f, 1f), yawDegrees = 30f, uniformScale = 1.2f
                }, "builtin.yard.rock-a");
                Require(transform != null && transform.accepted && adapter.CurrentSnapshot.revision == 2,
                    "The owned finite transform did not commit once.");
                report.checks.Add("edit lease + committed position/yaw/uniform scale produce a formal revision");

                string undoError = adapter.UndoLatest();
                SceneEntity restoredTransform = Find(adapter.CurrentSnapshot, rockId);
                Require(undoError == null && restoredTransform != null && restoredTransform.entityVersion == 3 &&
                    restoredTransform.transform.positionMeters.x == 1f && restoredTransform.transform.yawDegrees == 0f &&
                    Math.Abs(restoredTransform.transform.uniformScale - 1f) < 0.0001f,
                    "Undo did not restore the before transform with a newer entity version.");
                report.checks.Add("top-of-stack undo restores before-transform and creates a new version/revision");

                undoError = adapter.UndoLatest();
                Require(undoError == null && Find(adapter.CurrentSnapshot, rockId) == null && adapter.CurrentSnapshot.entities.Count == 1,
                    "Undo of the create should remove only the created catalog module.");
                report.checks.Add("undo create removes exactly the created entity");

                string deletedId = adapter.Create("builtin.yard.rock-b", new EntityTransform
                {
                    positionMeters = new PositionMeters(-1f, 0f, 1f), yawDegrees = 0f, uniformScale = 1f
                });
                RoomWireMessage deleteLease = null;
                Action<RoomWireMessage> deleteListener = response =>
                {
                    if (response.kind == RoomMessageKind.LeaseResult && response.entityId == deletedId) deleteLease = response.Clone();
                };
                adapter.MessageReceived += deleteListener;
                try
                {
                    adapter.AcquireEdit(deletedId);
                    Require(deleteLease != null && deleteLease.accepted, "Delete undo lease setup failed.");
                }
                finally { adapter.MessageReceived -= deleteListener; }
                CommandResult deletion = adapter.Delete(deletedId);
                Require(deletion != null && deletion.accepted && Find(adapter.CurrentSnapshot, deletedId) == null,
                    "Delete did not remove the selected module.");
                undoError = adapter.UndoLatest();
                SceneEntity undeleted = Find(adapter.CurrentSnapshot, deletedId);
                Require(undoError == null && undeleted != null && undeleted.entityVersion == 2,
                    "Undo delete did not restore the stable object ID with an incremented version.");
                report.checks.Add("delete and undo restore the original entity ID with a fresh entity version");

                genericEntityId = adapter.Create(genericAssetId, new EntityTransform
                {
                    positionMeters = new PositionMeters(4.5f, 0f, 4.5f), yawDegrees = 15f, uniformScale = 1f
                });
                SceneEntity genericEntity = Find(adapter.CurrentSnapshot, genericEntityId);
                Require(genericEntity != null && genericEntity.assetId == genericSpec.Id && genericDefinition.HeightMeters == genericSpec.HeightMeters,
                    "A generic-library asset did not create a shared formal entity.");
                report.checks.Add("non-garden registered asset is created by its stable ID without changing the GardenAuthority command path");

                string temporaryRoot = Path.Combine(@"D:\VR_PICO\.agent_tmp\EditorWorkSmoke", Guid.NewGuid().ToString("N"));
                string workId = "22222222222222222222222222222222";
                UnityWorkStorage storage = new UnityWorkStorage(temporaryRoot);
                WorkStore store = new WorkStore(temporaryRoot, storage, new UnityWorkCodec(), EditorAssetLibrary.Catalog,
                    new SpaceRules(-6f, 6f, -6f, 6f, 60, EditorAssetLibrary.Catalog));
                try
                {
                    SpaceDocument first = adapter.CurrentSnapshot;
                    WorkSaveResult initialSave = store.Save(workId, first);
                    Require(initialSave.Succeeded, initialSave.Error ?? "The first D-drive work-slot save failed.");
                    WorkLoadResult genericLoad = store.Load(workId);
                    Require(genericLoad.Succeeded && Find(genericLoad.Document, genericEntityId)?.assetId == genericAssetId,
                        "The non-garden asset ID did not survive the shared catalog work save/load round-trip.");
                    report.checks.Add("non-garden asset survives Unity work save/load using the same versioned shared catalog");
                    SpaceDocument later = first.Clone();
                    later.revision++;
                    later.entities[0].transform.positionMeters.x += 0.25f;
                    WorkSaveResult laterSave = store.Save(workId, later);
                    Require(laterSave.Succeeded, laterSave.Error ?? "The second D-drive work-slot save failed.");
                    string scenePath = Path.Combine(temporaryRoot, workId, WorkStore.SceneFileName);
                    File.WriteAllBytes(scenePath, System.Text.Encoding.UTF8.GetBytes("damaged current scene"));
                    WorkLoadResult recovery = store.Load(workId);
                    Require(recovery.Succeeded && recovery.RecoveredFromBackup && recovery.Document.entities.Count == first.entities.Count &&
                        recovery.Document.entities[0].entityId == first.entities[0].entityId &&
                        Math.Abs(recovery.Document.entities[0].transform.positionMeters.x - first.entities[0].transform.positionMeters.x) < 0.0001f,
                        "The corrupted current scene did not recover the previous successfully committed JSON work.");
                    report.checks.Add("Unity JsonUtility file save/load validates hashes and recovers a previous successful save on D");
                }
                finally
                {
                    string workspacePrefix = Path.GetFullPath(@"D:\VR_PICO").TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    string resolved = Path.GetFullPath(temporaryRoot);
                    if (resolved.StartsWith(workspacePrefix, StringComparison.OrdinalIgnoreCase) && Directory.Exists(resolved))
                    {
                        foreach (FileSystemInfo item in new DirectoryInfo(resolved).EnumerateFileSystemInfos("*", SearchOption.AllDirectories))
                            if ((item.Attributes & FileAttributes.ReparsePoint) != 0)
                                throw new InvalidOperationException("Refusing to clean a test work directory containing a linked path.");
                        Directory.Delete(resolved, true);
                    }
                }

                string previousEpoch = adapter.CurrentSnapshot.documentEpoch;
                adapter.LoadCourtyardReference(false);
                SpaceDocument successLayout = adapter.CurrentSnapshot;
                ThroughWindowChallengeConfig task = JiangnanCourtyardTemplate.CreateChallengeConfig(successLayout);
                ThroughWindowEvaluation visibleTask = ThroughWindowChallengeEvaluator.Evaluate(task,
                    new PositionMeters(0f, 1.6f, 0f), 0f, 0f,
                    JiangnanCourtyardTemplate.CreateOcclusionProxies(successLayout));
                Require(successLayout.templateId == JiangnanCourtyardTemplate.TemplateId && successLayout.entities.Count == 42 &&
                    successLayout.documentEpoch != previousEpoch && visibleTask.Kind == ThroughWindowResultKind.Visible &&
                    visibleTask.VisibleSampleCount == 9,
                    "The Unity Player did not load the courtyard reference template with a passing task view.");
                adapter.LoadCourtyardReference(true);
                SpaceDocument blockedLayout = adapter.CurrentSnapshot;
                task = JiangnanCourtyardTemplate.CreateChallengeConfig(blockedLayout);
                ThroughWindowEvaluation blockedTask = ThroughWindowChallengeEvaluator.Evaluate(task,
                    new PositionMeters(0f, 1.6f, 0f), 0f, 0f,
                    JiangnanCourtyardTemplate.CreateOcclusionProxies(blockedLayout));
                Require(blockedLayout.entities.Count == 43 && blockedTask.Kind == ThroughWindowResultKind.Occluded &&
                    blockedTask.VisibleSampleCount == 6 && blockedTask.MainOccluderEntityId == JiangnanCourtyardTemplate.BlockedRockEntityId,
                    "The Unity Player did not report the designated rock in the blocked task reference.");
                ThroughWindowChallengeState taskState = new ThroughWindowChallengeState();
                taskState.Evaluate(task, new PositionMeters(0f, 1.6f, 0f), 0f, 0f,
                    JiangnanCourtyardTemplate.CreateOcclusionProxies(successLayout), successLayout.documentEpoch, successLayout.revision);
                taskState.OnDocumentChanged(blockedLayout.documentEpoch, blockedLayout.revision);
                Require(taskState.IsHistorical, "Loading a different courtyard document epoch must invalidate the previous task result.");
                taskState.Reset();
                Require(taskState.CurrentResult == null && !taskState.IsHistorical,
                    "The Unity task result reset flow did not clear current/historical feedback.");
                report.checks.Add("Unity Player loads passing and blocked courtyard templates, names the main rock occluder, invalidates old-epoch results, and resets task feedback");

                SceneEntity taskWindow = Find(blockedLayout, JiangnanCourtyardTemplate.WindowHostEntityId);
                taskWindow.transform.positionMeters.x = 4f;
                ThroughWindowEvaluation movedWindowTask = ThroughWindowChallengeEvaluator.Evaluate(
                    JiangnanCourtyardTemplate.CreateChallengeConfig(blockedLayout), new PositionMeters(0f, 1.6f, 0f), 0f, 0f,
                    JiangnanCourtyardTemplate.CreateOcclusionProxies(blockedLayout));
                Require(movedWindowTask.Kind == ThroughWindowResultKind.NotVisibleThroughOpening && movedWindowTask.VisibleSampleCount == 0,
                    "Moving the task window must move its queried opening instead of retaining the reference position.");
                blockedLayout.entities.Remove(taskWindow);
                bool missingWindowRejected = false;
                try { JiangnanCourtyardTemplate.CreateChallengeConfig(blockedLayout); }
                catch (InvalidOperationException) { missingWindowRejected = true; }
                Require(missingWindowRejected, "Deleting the task window must reject evaluation of a nonexistent opening.");
                report.checks.Add("Unity task opening follows the edited window position and rejects a deleted task window");

                report.status = "PASSED";
            }
            catch (Exception exception)
            {
                failure = exception;
                report.status = "FAILED";
                report.error = exception.ToString();
            }

            report.finalState = adapter.CurrentSnapshot;
            report.finishedUtc = DateTime.UtcNow.ToString("o");
            string outputRoot = @"D:\VR_PICO\Documents\TestEvidence\M3-Editor";
            Directory.CreateDirectory(outputRoot);
            string resultPath = Path.Combine(outputRoot, "Editor-" + DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ") + ".json");
            File.WriteAllText(resultPath, JsonUtility.ToJson(report, true));
            Debug.Log("JIANGNAN_EDITOR_SMOKE " + report.status + " " + resultPath);
            if (failure != null) Debug.LogException(failure);
            adapter.StopSession();
            Application.Quit(failure == null ? 0 : 1);
            yield break;
        }

        private static SceneEntity Find(SpaceDocument document, string id)
        {
            foreach (SceneEntity entity in document.entities)
                if (entity.entityId == id) return entity;
            return null;
        }

        private static void Require(bool condition, string reason)
        {
            if (!condition) throw new InvalidOperationException(reason);
        }

        public static IEnumerator Run(GrayboxRoomAdapter adapter, string role, int port)
        {
            Report report = new Report
            {
                role = role,
                buildGuid = Application.buildGUID,
                unity = Application.unityVersion,
                startedUtc = DateTime.UtcNow.ToString("o"),
                evidenceKind = "Two actual Windows Players over loopback TCP; not PICO, LAN, OS input, or performance verification"
            };
            Stack<IEnumerator> stack = new Stack<IEnumerator>();
            bool undoScenario = role == "undo-host" || role == "undo-client";
            stack.Push(undoScenario ? ExerciseUndo(adapter, role, port, report) : Exercise(adapter, role, port, report));
            bool failed = false;
            while (stack.Count > 0 && !failed)
            {
                object current = null;
                bool moved = false;
                try
                {
                    moved = stack.Peek().MoveNext();
                    if (moved)
                    {
                        current = stack.Peek().Current;
                    }
                }
                catch (Exception exception)
                {
                    report.error = exception.ToString();
                    failed = true;
                }

                if (failed)
                {
                    break;
                }

                if (!moved)
                {
                    (stack.Pop() as IDisposable)?.Dispose();
                }
                else if (current is IEnumerator nested)
                {
                    stack.Push(nested);
                }
                else
                {
                    yield return current;
                }
            }

            while (stack.Count > 0)
            {
                (stack.Pop() as IDisposable)?.Dispose();
            }

            report.status = failed ? "FAILED" : "PASSED";
            report.finalState = adapter.CurrentSnapshot;
            report.finishedUtc = DateTime.UtcNow.ToString("o");
            string output = undoScenario
                ? @"D:\VR_PICO\Documents\TestEvidence\M3-UndoPlayers"
                : @"D:\VR_PICO\Documents\TestEvidence\M2-Players";
            Directory.CreateDirectory(output);
            string file = Path.Combine(output, role + "-" + DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ") + ".json");
            File.WriteAllText(file, JsonUtility.ToJson(report, true));
            Debug.Log("JIANGNAN_ROOM_SMOKE " + report.status + " " + file);
            adapter.StopSession();
            Application.Quit(failed ? 1 : 0);
        }

        private static IEnumerator ExerciseUndo(GrayboxRoomAdapter adapter, string role, int port, Report report)
        {
            bool hostRole = role == "undo-host";
            RoomWireMessage lease = null;
            RoomWireMessage acknowledgement = null;
            bool refusedRemoteUndo = false;
            bool sawHostLeaseAcquire = false;
            bool sawHostLeaseRelease = false;
            string deniedLeaseOwner = null;
            Action<RoomWireMessage> handler = message =>
            {
                if (message.kind == RoomMessageKind.LeaseResult) lease = message.Clone();
                if (message.kind == RoomMessageKind.LeaseResult && !string.IsNullOrEmpty(message.leaseOwnerClientId))
                    deniedLeaseOwner = message.leaseOwnerClientId;
                if (message.kind == RoomMessageKind.LeaseResult && message.sourceClientId == "pc")
                {
                    if (message.leaseAction == RoomMessageKind.AcquireEdit && message.accepted) sawHostLeaseAcquire = true;
                    if (message.leaseAction == RoomMessageKind.ReleaseEdit && message.accepted) sawHostLeaseRelease = true;
                }
                if (message.kind == RoomMessageKind.CommandResult)
                {
                    acknowledgement = message.Clone();
                    if (!message.accepted && message.commandType == EditCommandType.Undo && message.authorClientId != "pc")
                        refusedRemoteUndo = true;
                }
            };
            adapter.MessageReceived += handler;
            try
            {
                if (hostRole)
                {
                    adapter.Host(port);
                    Debug.Log("JIANGNAN_ROOM_UNDO_HOST_READY " + port);
                }
                else adapter.Join("127.0.0.1", port);

                yield return Await(() => adapter.IsConnected && adapter.IsReady, "undo scenario handshake", 30f);
                Require(adapter.CurrentSnapshot.revision == 0 && adapter.CurrentSnapshot.entities.Count == 1,
                    "Undo scenario requires the unmodified one-cube starter document.");
                string firstEpoch = adapter.CurrentSnapshot.documentEpoch;
                report.checks.Add("real loopback handshake starts with the same one-cube revision-zero snapshot");

                if (!hostRole)
                {
                    RoomGrayboxView desk = adapter.GetComponent<RoomGrayboxView>();
                    Require(desk != null && !desk.CanUndoEdit, "A new participant should start without an undo target.");
                    acknowledgement = null;
                    string createdId = adapter.Create("builtin.yard.rock-a", SmokePose(1f, 1f));
                    yield return Await(() => acknowledgement != null && acknowledgement.entityId == createdId &&
                        adapter.CurrentSnapshot.revision == 1, "client create acknowledgement", 8f);
                    RequireAccepted(acknowledgement, EditCommandType.Create, 1);
                    Require(adapter.HasKnownUndoTarget, "Client create acknowledgement did not make undo available.");

                    for (int index = 0; index < 2; index++)
                    {
                        lease = null;
                        acknowledgement = null;
                        adapter.AcquireEdit(createdId);
                        yield return Await(() => lease != null && lease.entityId == createdId, "client transform lease", 8f);
                        Require(lease.accepted, "Client transform lease was refused: " + lease.reason);
                        lease = null;
                        adapter.RenewEdit(createdId);
                        yield return Await(() => lease != null && lease.entityId == createdId &&
                            lease.leaseAction == RoomMessageKind.RenewEdit, "client lease renewal", 8f);
                        Require(lease.accepted && lease.sourceClientId == adapter.ClientId,
                            "Client lease renewal did not preserve the active owner identity: " + lease.reason);
                        if (index == 0) report.checks.Add("client lease renewals retain the participant identity over the room protocol");
                        adapter.Submit(EditCommandType.SetTransform, createdId, SmokePose(2f + index, 1f));
                        long expectedRevision = index + 2;
                        yield return Await(() => acknowledgement != null && adapter.CurrentSnapshot.revision == expectedRevision,
                            "client transform acknowledgement", 8f);
                        RequireAccepted(acknowledgement, EditCommandType.SetTransform, expectedRevision);
                    }

                    report.checks.Add("remote create and two leased transforms receive authoritative acknowledgements");
                    for (int index = 0; index < 2; index++)
                    {
                        acknowledgement = null;
                        Require(desk.CanUndoEdit && !adapter.CanControlWork, "Client toolbar did not enable undo for its own edit.");
                        desk.UndoEdit();
                        Require(!desk.CanUndoEdit, "The toolbar allowed a second undo while waiting for acknowledgement.");
                        long expectedRevision = index + 4;
                        yield return Await(() => acknowledgement != null && adapter.CurrentSnapshot.revision == expectedRevision,
                            "chained client undo acknowledgement", 8f);
                        RequireAccepted(acknowledgement, EditCommandType.Undo, expectedRevision);
                        SceneEntity restored = Find(adapter.CurrentSnapshot, createdId);
                        Require(restored != null && restored.entityVersion == index + 4 &&
                            Math.Abs(restored.transform.positionMeters.x - (2f - index)) < 0.0001f,
                            "Chained client undo did not use the snapshot's fresh version and restore the prior transform.");
                    }

                    report.checks.Add("the PC client toolbar and Ctrl+Z handler undo two edits and block duplicate pending requests");
                    lease = null;
                    acknowledgement = null;
                    adapter.AcquireEdit(createdId);
                    yield return Await(() => lease != null && lease.entityId == createdId, "client delete lease", 8f);
                    Require(lease.accepted, "Client delete lease was refused: " + lease.reason);
                    adapter.Delete(createdId);
                    yield return Await(() => acknowledgement != null && adapter.CurrentSnapshot.revision == 6,
                        "client delete acknowledgement", 8f);
                    RequireAccepted(acknowledgement, EditCommandType.Delete, 6);
                    Require(Find(adapter.CurrentSnapshot, createdId) == null, "Client delete left the entity in the confirmed snapshot.");
                    acknowledgement = null;
                    Require(adapter.UndoLatest() == null, "Client could not queue delete undo.");
                    yield return Await(() => acknowledgement != null && adapter.CurrentSnapshot.revision == 7,
                        "client delete undo acknowledgement", 8f);
                    RequireAccepted(acknowledgement, EditCommandType.Undo, 7);
                    SceneEntity undeleted = Find(adapter.CurrentSnapshot, createdId);
                    Require(undeleted != null && undeleted.entityVersion == 6 &&
                        Math.Abs(undeleted.transform.positionMeters.x - 1f) < 0.0001f,
                        "Remote delete undo did not restore the stable ID with a new version.");
                    report.checks.Add("remote delete undo sends expected version zero and restores the same ID at version six");

                    yield return Await(() => sawHostLeaseAcquire, "PC host lease ownership broadcast", 15f);
                    lease = null;
                    string competingLeaseCommand = adapter.AcquireEdit(createdId);
                    yield return Await(() => lease != null && lease.commandId == competingLeaseCommand,
                        "competing client lease refusal", 8f);
                    Require(!lease.accepted && lease.leaseOwnerClientId == "pc" && deniedLeaseOwner == "pc",
                        "A denied competing lease did not identify the PC as the active owner.");
                    report.checks.Add("client receives PC ownership and a competing acquire refusal names the owner");

                    yield return Await(() => adapter.CurrentSnapshot.revision == 8, "host-authored top-of-stack change", 15f);
                    Require(sawHostLeaseAcquire && sawHostLeaseRelease,
                        "The PC host did not broadcast its lease ownership and release to the client.");
                    report.checks.Add("PC lease acquire and formal-edit release are broadcast to the connected participant");
                    acknowledgement = null;
                    Require(adapter.UndoLatest() == null, "Client could not queue a request for authoritative author-rule rejection.");
                    yield return Await(() => acknowledgement != null, "other-author undo refusal", 8f);
                    Require(!acknowledgement.accepted && acknowledgement.commandType == EditCommandType.Undo &&
                        acknowledgement.reason != null && acknowledgement.reason.Contains("another participant") &&
                        adapter.CurrentSnapshot.revision == 8 && adapter.HasKnownUndoTarget,
                        "Undo over the host's later operation was not refused without dropping the client's target.");
                    report.checks.Add("host later edit prevents remote undo; refusal preserves revision and local target");

                    yield return Await(() => adapter.CurrentSnapshot.documentEpoch != firstEpoch,
                        "host work replacement", 15f);
                    Require(adapter.CurrentSnapshot.revision == 0 && adapter.CurrentSnapshot.entities.Count == 0 &&
                        !adapter.HasKnownUndoTarget && adapter.LastCommandResult == null,
                        "WorkReplaced did not clear the client's old undo and acknowledgement state.");
                    report.checks.Add("WorkReplaced changes epoch and clears confirmed undo targets and last acknowledgement");

                    acknowledgement = null;
                    string retainedId = adapter.Create(GrayboxRoomAdapter.CubeAssetId, SmokePose(0f, 0f));
                    yield return Await(() => acknowledgement != null && adapter.CurrentSnapshot.revision == 1,
                        "post-replacement client create", 8f);
                    RequireAccepted(acknowledgement, EditCommandType.Create, 1);
                    Require(adapter.HasKnownUndoTarget, "Post-replacement create did not enter the client's undo history.");
                    string retainedEpoch = adapter.CurrentSnapshot.documentEpoch;
                    adapter.StopSession();
                    desk.UndoEdit();
                    Require(!adapter.IsReady && !desk.CanUndoEdit && adapter.CurrentSnapshot.revision == 1,
                        "Disconnect failed to freeze the last confirmed snapshot.");
                    report.checks.Add("disconnected desktop undo is disabled and preserves the confirmed work");
                    yield return new WaitForSecondsRealtime(1.5f);
                    adapter.Join("127.0.0.1", port);
                    yield return Await(() => adapter.IsReady && adapter.IsConnected, "undo scenario rejoin", 20f);
                    Require(adapter.CurrentSnapshot.documentEpoch == retainedEpoch && adapter.CurrentSnapshot.revision == 1 &&
                        Find(adapter.CurrentSnapshot, retainedId) != null && !adapter.HasKnownUndoTarget &&
                        adapter.LastCommandResult == null,
                        "Rejoin did not preserve formal state while clearing the previous participant's undo state.");
                    report.checks.Add("disconnect and fresh join preserve the work but clear previous participant undo targets");

                    acknowledgement = null;
                    adapter.Create("builtin.yard.rock-b", SmokePose(1f, 1f));
                    yield return Await(() => acknowledgement != null && acknowledgement.accepted &&
                        acknowledgement.commandType == EditCommandType.Create && acknowledgement.revision == 2 &&
                        adapter.CurrentSnapshot.revision >= 2,
                        "post-rejoin completion marker", 8f);
                    RequireAccepted(acknowledgement, EditCommandType.Create, 2);
                    yield return Await(() => adapter.CurrentSnapshot.revision == 3, "host final-state confirmation", 15f);
                    CheckUndoFinal(adapter.CurrentSnapshot);
                    report.checks.Add("post-rejoin two-way commits converge to the deterministic revision-three final snapshot");
                    yield return new WaitForSecondsRealtime(1f);
                }
                else
                {
                    yield return Await(() => adapter.CurrentSnapshot.revision == 7, "client create transform undo delete sequence", 60f);
                    SceneEntity remoteEntity = null;
                    foreach (SceneEntity entity in adapter.CurrentSnapshot.entities)
                        if (entity.assetId == "builtin.yard.rock-a") remoteEntity = entity;
                    Require(remoteEntity != null && remoteEntity.entityVersion == 6,
                        "The host did not receive the expected restored remote entity.");
                    report.checks.Add("host observes remote create two transforms chained undo and delete undo at revision seven");
                    lease = null;
                    adapter.AcquireEdit(remoteEntity.entityId);
                    yield return Await(() => lease != null && lease.entityId == remoteEntity.entityId, "host edit lease", 8f);
                    Require(lease.accepted, "Host edit lease was refused: " + lease.reason);
                    yield return new WaitForSecondsRealtime(0.75f);
                    CommandResult hostChange = adapter.Submit(EditCommandType.SetTransform, remoteEntity.entityId, SmokePose(-1f, 1f));
                    Require(hostChange != null && hostChange.accepted && adapter.CurrentSnapshot.revision == 8,
                        "Host did not commit the other-author stack-top operation.");
                    yield return Await(() => refusedRemoteUndo, "remote undo refusal at host", 15f);
                    Require(adapter.CurrentSnapshot.revision == 8 &&
                        Math.Abs(Find(adapter.CurrentSnapshot, remoteEntity.entityId).transform.positionMeters.x + 1f) < 0.0001f,
                        "Refused remote undo modified the host's committed state.");
                    report.checks.Add("host refuses remote undo across its own stack-top edit without changing formal state");
                    adapter.ResetWork();
                    Require(adapter.CurrentSnapshot.documentEpoch != firstEpoch && adapter.CurrentSnapshot.revision == 0 &&
                        adapter.CurrentSnapshot.entities.Count == 0 && !adapter.HasKnownUndoTarget,
                        "Host reset did not create an empty fresh epoch and clear host undo.");
                    report.checks.Add("host reset broadcasts an empty new-epoch work and clears host undo state");
                    yield return Await(() => adapter.CurrentSnapshot.revision == 1, "post-replacement client entity", 15f);
                    yield return Await(() => !adapter.IsConnected, "undo client disconnect", 15f);
                    yield return Await(() => adapter.IsConnected, "undo client rejoin", 20f);
                    Require(adapter.CurrentSnapshot.revision == 1 && adapter.CurrentSnapshot.entities.Count == 1,
                        "Host changed the work during the client's fresh join.");
                    report.checks.Add("host retains one confirmed post-replacement entity through client disconnect and rejoin");
                    yield return Await(() => adapter.CurrentSnapshot.revision == 2, "client post-rejoin marker", 15f);
                    SceneEntity retained = null;
                    foreach (SceneEntity entity in adapter.CurrentSnapshot.entities)
                        if (entity.assetId == GrayboxRoomAdapter.CubeAssetId) retained = entity;
                    Require(retained != null, "Post-rejoin reference cube is missing.");
                    lease = null;
                    adapter.AcquireEdit(retained.entityId);
                    yield return Await(() => lease != null && lease.entityId == retained.entityId, "host final confirmation lease", 8f);
                    Require(lease.accepted, "Host final confirmation lease was refused: " + lease.reason);
                    EntityTransform finalPose = SmokePose(-1f, 0f);
                    finalPose.yawDegrees = 15f;
                    CommandResult final = adapter.Submit(EditCommandType.SetTransform, retained.entityId, finalPose);
                    Require(final != null && final.accepted, "Host final confirmation command was rejected.");
                    CheckUndoFinal(adapter.CurrentSnapshot);
                    report.checks.Add("post-rejoin two-way commits converge to the deterministic revision-three final snapshot");
                    yield return new WaitForSecondsRealtime(2f);
                }
            }
            finally
            {
                adapter.MessageReceived -= handler;
            }
        }

        private static EntityTransform SmokePose(float horizontal, float depth)
        {
            return new EntityTransform
            {
                positionMeters = new PositionMeters(horizontal, 0f, depth),
                yawDegrees = 0f,
                uniformScale = 1f
            };
        }

        private static void RequireAccepted(RoomWireMessage acknowledgement, EditCommandType type, long revision)
        {
            Require(acknowledgement != null && acknowledgement.accepted && acknowledgement.commandType == type &&
                acknowledgement.revision == revision && acknowledgement.commandResult != null &&
                acknowledgement.commandResult.accepted && !acknowledgement.commandResult.isReplay,
                "Authoritative acknowledgement was missing, rejected, replayed, or had the wrong command type/revision.");
        }

        private static void CheckUndoFinal(SpaceDocument document)
        {
            Require(document.revision == 3 && document.entities.Count == 2,
                "Undo scenario final work must have exactly two objects at revision three.");
            bool cubeFound = false;
            bool markerFound = false;
            foreach (SceneEntity entity in document.entities)
            {
                if (entity.assetId == GrayboxRoomAdapter.CubeAssetId)
                    cubeFound = entity.entityVersion == 2 && Math.Abs(entity.transform.positionMeters.x + 1f) < 0.0001f &&
                        Math.Abs(entity.transform.positionMeters.z) < 0.0001f && Math.Abs(entity.transform.yawDegrees - 15f) < 0.0001f;
                if (entity.assetId == "builtin.yard.rock-b")
                    markerFound = entity.entityVersion == 1 && Math.Abs(entity.transform.positionMeters.x - 1f) < 0.0001f &&
                        Math.Abs(entity.transform.positionMeters.z - 1f) < 0.0001f;
            }
            Require(cubeFound && markerFound, "Undo scenario final transforms, identities or versions do not match the reference.");
        }

        private static IEnumerator Exercise(GrayboxRoomAdapter adapter, string role, int port, Report report)
        {
            RoomWireMessage lease = null;
            RoomWireMessage acknowledgement = null;
            Action<RoomWireMessage> handler = message =>
            {
                if (message.kind == RoomMessageKind.LeaseResult)
                {
                    lease = message.Clone();
                }

                if (message.kind == RoomMessageKind.CommandResult)
                {
                    acknowledgement = message.Clone();
                }
            };
            adapter.MessageReceived += handler;
            try
            {
                if (role == "host")
                {
                    adapter.Host(port);
                    Debug.Log("JIANGNAN_ROOM_HOST_READY " + port);
                }
                else if (role == "client")
                {
                    adapter.Join("127.0.0.1", port);
                }
                else
                {
                    throw new ArgumentException("Smoke role must be host or client.");
                }

                yield return Await(() => adapter.IsConnected && adapter.IsReady, "handshake and snapshot", 30f);
                report.checks.Add("real TCP handshake and initial snapshot");
                string entityId = adapter.CurrentSnapshot.entities[0].entityId;
                string epoch = adapter.CurrentSnapshot.documentEpoch;
                if (role == "client")
                {
                    yield return Await(() => adapter.CurrentSnapshot.revision == 20, "20 PC operations", 30f);
                    report.checks.Add("received 20 host operations in order");
                }

                int startRevision = role == "host" ? 0 : 20;
                for (int index = 0; index < 20; index++)
                {
                    lease = null;
                    acknowledgement = null;
                    adapter.AcquireEdit(entityId);
                    yield return Await(() => lease != null, "lease response", 5f);
                    if (!lease.accepted)
                    {
                        throw new InvalidOperationException("Lease refused: " + lease.reason);
                    }

                    EntityTransform pose = new EntityTransform
                    {
                        positionMeters = new PositionMeters((role == "host" ? -1f : -2f) + index * 0.1f, 0f, role == "host" ? -1f : 1f),
                        yawDegrees = index * 15f,
                        uniformScale = 1f
                    };
                    adapter.Submit(EditCommandType.SetTransform, entityId, pose);
                    int expectedRevision = startRevision + index + 1;
                    yield return Await(() => acknowledgement != null && adapter.CurrentSnapshot.revision == expectedRevision, "formal operation acknowledgement", 5f);
                    if (!acknowledgement.accepted || acknowledgement.commandResult == null || acknowledgement.commandResult.isReplay)
                    {
                        throw new InvalidOperationException("Formal operation failed: " + acknowledgement.reason);
                    }
                }

                report.checks.Add("committed 20 owned transforms with matching acknowledgements and revisions");
                yield return Await(() => adapter.CurrentSnapshot.revision == 40, "both directions at revision 40", 30f);
                CheckFinal(adapter.CurrentSnapshot, entityId, epoch);
                report.checks.Add("one shared entity and deterministic final transform at revision 40");
                if (role == "client")
                {
                    adapter.StopSession();
                    if (adapter.IsReady || adapter.CurrentSnapshot.revision != 40)
                    {
                        throw new InvalidOperationException("Disconnected participant did not freeze its confirmed state.");
                    }

                    yield return new WaitForSecondsRealtime(1.5f);
                    adapter.Join("127.0.0.1", port);
                    yield return Await(() => adapter.IsConnected && adapter.IsReady, "rejoin snapshot", 20f);
                    CheckFinal(adapter.CurrentSnapshot, entityId, epoch);
                    report.checks.Add("disconnected state frozen then full rejoin snapshot restored without duplicates");
                    yield return new WaitForSecondsRealtime(2f);
                }
                else
                {
                    RunUnityWorkStoreSmoke(adapter.CurrentSnapshot, report);
                    yield return Await(() => !adapter.IsConnected, "client disconnect", 15f);
                    yield return Await(() => adapter.IsConnected, "client rejoin", 20f);
                    CheckFinal(adapter.CurrentSnapshot, entityId, epoch);
                    report.checks.Add("host survived client disconnect and rejoin with unchanged epoch and formal state");
                    yield return new WaitForSecondsRealtime(1f);
                }
            }
            finally
            {
                adapter.MessageReceived -= handler;
            }
        }

        private static IEnumerator Await(Func<bool> predicate, string label, float seconds)
        {
            double deadline = Time.realtimeSinceStartupAsDouble + seconds;
            while (!predicate())
            {
                if (Time.realtimeSinceStartupAsDouble > deadline)
                {
                    throw new TimeoutException("Timed out waiting for " + label);
                }

                yield return null;
            }
        }

        private static void CheckFinal(SpaceDocument snapshot, string entityId, string epoch)
        {
            if (snapshot.documentEpoch != epoch || snapshot.revision != 40 || snapshot.entities.Count != 1 ||
                snapshot.entities[0].entityId != entityId || Math.Abs(snapshot.entities[0].transform.positionMeters.x + 0.1f) > 0.001f ||
                Math.Abs(snapshot.entities[0].transform.positionMeters.z - 1f) > 0.001f ||
                Math.Abs(snapshot.entities[0].transform.yawDegrees - 285f) > 0.001f)
            {
                throw new InvalidOperationException("Final authoritative state does not match the 40-operation reference.");
            }
        }

        private static void RunUnityWorkStoreSmoke(SpaceDocument source, Report report)
        {
            string workspaceRoot = Path.GetFullPath(@"D:\VR_PICO");
            string workRoot = Path.GetFullPath(Path.Combine(workspaceRoot, ".agent_tmp", "WorkStoreSmoke", Guid.NewGuid().ToString("N")));
            string workspacePrefix = workspaceRoot.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!workRoot.StartsWith(workspacePrefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The work-store test path escaped the workspace.");

            const string workId = "11111111111111111111111111111111";
            UnityWorkStorage storage = new UnityWorkStorage(workRoot);
            WorkStore store = new WorkStore(workRoot, storage, new UnityWorkCodec(), EditorAssetLibrary.Catalog,
                new SpaceRules(-6f, 6f, -6f, 6f, 60, EditorAssetLibrary.Catalog));
            try
            {
                SpaceDocument first = source.Clone();
                WorkSaveResult firstSave = store.Save(workId, first);
                Require(firstSave.Succeeded, firstSave.Error ?? "Unity JSON first save failed.");
                WorkLoadResult firstLoad = store.Load(workId);
                Require(firstLoad.Succeeded && !firstLoad.RecoveredFromBackup &&
                    firstLoad.Document.documentId == first.documentId && firstLoad.Document.entities[0].entityId == first.entities[0].entityId,
                    "Unity JSON storage round-trip changed document or entity IDs.");

                SpaceDocument second = first.Clone();
                second.revision++;
                second.entities[0].entityVersion++;
                second.entities[0].transform.positionMeters.x += 0.25f;
                WorkSaveResult secondSave = store.Save(workId, second);
                Require(secondSave.Succeeded, secondSave.Error ?? "Unity JSON second save failed.");

                string currentScene = Path.Combine(workRoot, workId, WorkStore.SceneFileName);
                File.WriteAllBytes(currentScene, System.Text.Encoding.UTF8.GetBytes("controlled corrupt current scene"));
                WorkLoadResult recovery = store.Load(workId);
                Require(recovery.Succeeded && recovery.RecoveredFromBackup && recovery.Document.revision == first.revision &&
                    recovery.Document.entities[0].transform.positionMeters.x == first.entities[0].transform.positionMeters.x,
                    "Corrupt Unity scene did not recover its previous successful save.");
                report.checks.Add("Unity JsonUtility + file storage save/load preserves IDs in a workspace temp folder");
                report.checks.Add("corrupt-current runtime test recovers prior successful scene backup");
            }
            finally
            {
                string resolvedWorkRoot = Path.GetFullPath(workRoot);
                if (resolvedWorkRoot.StartsWith(workspacePrefix, StringComparison.OrdinalIgnoreCase) && Directory.Exists(resolvedWorkRoot))
                {
                    Directory.Delete(resolvedWorkRoot, true);
                }
            }
        }

        [Serializable]
        private sealed class Report
        {
            public string role;
            public string buildGuid;
            public string unity;
            public string startedUtc;
            public string finishedUtc;
            public string evidenceKind;
            public string status;
            public string error;
            public SpaceDocument finalState;
            public List<string> checks = new List<string>();
        }
    }
}
