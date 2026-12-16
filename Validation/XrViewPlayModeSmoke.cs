using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using Jiangnan.Domain;
using Jiangnan.Networking;
using Jiangnan.Persistence;
using Jiangnan.XR;
using UnityEngine;

namespace Jiangnan.Validation
{
    public sealed class XrViewPlayModeSmoke : MonoBehaviour
    {
        private const BindingFlags PrivateInstance = BindingFlags.NonPublic | BindingFlags.Instance;
        private readonly Report report = new Report();
        private GrayboxRoomAdapter adapter;
        private PicoGardenRoomView view;
        private Transform origin;
        private Transform yard;
        private Transform head;
        private GameObject primitive;
        private string reportPath;

        private IEnumerator Start()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--xr-view-report") < 0)
            {
                CreateDesktopPreview();
                yield break;
            }
            bool initialized = TryRun(() =>
            {
                reportPath = RequireReportPath(Argument("--xr-view-report"));
                report.buildGuid = Application.buildGUID;
                report.unityVersion = Application.unityVersion;
                report.startedUtc = DateTime.UtcNow.ToString("o");
                TextAsset hashes = Resources.Load<TextAsset>("XrViewSmokeSourceHashes");
                Require(hashes != null, "The build does not contain the frozen source hash manifest.");
                report.sources = JsonUtility.FromJson<SourceManifest>(hashes.text);
                Require(report.sources != null && report.sources.sourceHashes != null && report.sources.sourceHashes.Length > 20,
                    "The frozen source inventory is missing or incomplete.");
                AddCases();
                RunCase(0, SetUpSyntheticRig);
            });
            yield return null;
            Action[] tests =
            {
                CheckLeaseDrivenEdits, CheckDragGhostIsolation, CheckRoundTripsAndObservationGuard,
                CheckEpochReplacement, CheckSameIdAssetReplacement, CheckHostVisitorProtection,
                CheckMenuDepthAndVisibility, CheckWorldAnchoredMenuDrag, CheckPrimaryMenuGesture, CheckAssetBrowserCategoriesAndPlacement,
                CheckCommandAcknowledgements, CheckRemoteOccupancyAndPreview,
                CheckMiniatureRepositionAndRoundTrip, CheckSnapControls, CheckEntityListSelection, CheckHostEntryRecovery,
                CheckLocalAuthorityChallengeResult, CheckWorkReplacementConfirmation, CheckMenuTextAndRenderEvidence,
                CheckContinuousWalkingAndCollision, CheckRepeatableVisitGuide, CheckTrackedLocomotionRecovery,
                CheckTexturedPreviewIsolation, CheckRepeatedPlacement, CheckImportedPlacement, CheckLegacySlot, CheckOpenWorld, CheckStreetVisit,
                CheckWorkshopRays
            };
            var sequences = new[] { CheckFestival(), CheckTelemetry(), CheckWorldLink() };
            if (initialized && tests.Length + sequences.Length + 2 != report.cases.Count)
                initialized = TryRun(() => throw new InvalidOperationException("Mismatch between test actions and report slots."));
            if (initialized)
            {
                for (int index = 0; index < tests.Length; index++)
                {
                    if (!TryRun(ResetDocument)) break;
                    yield return null;
                    int caseIndex = index + 1;
                    Action test = tests[index];
                    if (!TryRun(() => RunCase(caseIndex, test))) break;
                }
            }
            int completedSequences = 0;
            foreach (IEnumerator check in sequences)
            {
                if (report.error != null) break;
                CaseResult link = report.cases[tests.Length + 1 + completedSequences++];
                link.startedUtc = DateTime.UtcNow.ToString("o");
                bool next = true;
                while (TryRun(() => next = check.MoveNext()) && next) yield return check.Current;
                (check as IDisposable)?.Dispose();
                link.status = report.error == null ? "PASS" : "FAIL";
                link.error = report.error;
                link.finishedUtc = DateTime.UtcNow.ToString("o");
            }
            if (report.error == null) yield return CaptureWorkstations();
            Finish();
        }

        private bool TryRun(Action action)
        {
            try { action(); return true; }
            catch (Exception exception)
            {
                report.status = "FAILED";
                report.error = exception.ToString();
                Debug.LogException(exception);
                return false;
            }
        }

        private void Finish()
        {
            int exitCode = report.error == null ? 0 : 1;
            report.status = exitCode == 0 ? "PASSED" : "FAILED";
            try
            {
                if (adapter != null)
                {
                    try
                    {
                        if (view != null && Field<bool>("fullScaleMode")) Call("ReturnToMiniature");
                        adapter.StopSession();
                    }
                    catch (Exception exception) { report.cleanupError = exception.ToString(); exitCode = 1; report.status = "FAILED"; }
                    report.finalState = adapter.CurrentSnapshot;
                }
                report.finishedUtc = DateTime.UtcNow.ToString("o");
                if (!string.IsNullOrEmpty(reportPath))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(reportPath));
                    File.WriteAllText(reportPath, JsonUtility.ToJson(report, true), new System.Text.UTF8Encoding(false));
                    Debug.Log("JIANGNAN_XR_VIEW_SMOKE " + report.status + " " + reportPath);
                }
            }
            catch (Exception exception) { Debug.LogException(exception); exitCode = 1; }
            finally { Application.Quit(exitCode); }
        }

        private void AddCases()
        {
            foreach (string name in new[]
            {
                "synthetic rig setup with disabled tracking driver",
                "offline lease callbacks rotate scale and delete",
                "drag ghost preserves committed transform collider and document",
                "ten WIM round trips preserve normal tracking scale and origin pose",
                "same-template epoch replacement clears preview and exits observation",
                "work reload reuses entity ID with another asset and retires collider",
                "host adapter rejects edits into registered observer volume",
                "paged menu recall, active collider isolation and label depth",
                "world-fixed menu drag recall and independent folded entry handle",
                "short menu toggle and long recall do not double-trigger",
                "categorized model browser scrolling direct selection and auto-fold placement",
                "local authority acknowledgements clear rejected create selection",
                "remote occupancy and preview feedback clear on expiry and commit",
                "real yard-root translation elevation yaw and recall preserve WIM mapping",
                "grid ray placement and angle edit modes use distinct snap settings",
                "previous and next list selection can target a small entity without a ray hit",
                "disconnected recovery page and numeric port and IPv4 keypad validate and cancel",
                "VR menu checks through local authority and marks prior geometry results historical",
                "standalone VR confirms or cancels replacing a work before changing its epoch",
                "menu text reads left-to-right, fits its panels and renders a PNG preview",
                "continuous walking moves only unit-scale origin and preserves collision and mode boundaries",
                "single-player visit route explains occlusion, preserves edits and resets repeatably",
                "left and right controller tracking recovery require independent stick release",
                "textured ghosts tint each part without changing shared material slots or the formal proxy",
                "ten continuous placements and ten cancelled library previews through physical raycasts",
                "imported model refresh, XR ray placement, edit, undo and isolated work reload",
                "original schema-1 courtyard copied to isolated storage, reopened and upgraded without modifying source",
                "open world sky, tile rays, rebased walking, independent partition save and recovery",
                "street ray entry, gate, silk and pottery interiors, on-site pin and city public hall",
                "XR embroidery and pottery, ownership, undo, return to table, resume and reset",
                "XR six festival gates, pause, resume, two viewpoints, beats and pennant",
                "two telemetry samples at Android log message size, including the public exhibition",
                "two adapters over TCP, indexed join, repair, workshop handoff, disconnect, resume and save",
                "Windows desk renders, scaled controls, imported model thumbnails and property drawer"
            }) report.cases.Add(new CaseResult { name = name });
        }

        private void RunCase(int index, Action test)
        {
            CaseResult result = report.cases[index];
            result.startedUtc = DateTime.UtcNow.ToString("o");
            try
            {
                test();
                Require(adapter == null || !adapter.Status.Contains("notification failed"), "A view callback reentered the adapter: " + adapter.Status);
                result.status = "PASS";
            }
            catch (Exception exception)
            {
                result.status = "FAIL";
                result.error = exception.ToString();
                throw;
            }
            finally { result.finishedUtc = DateTime.UtcNow.ToString("o"); }
        }

        private void SetUpSyntheticRig()
        {
            Require(Application.platform == RuntimePlatform.WindowsPlayer, "This harness must run inside the built Windows Unity Player.");
            Require(!string.IsNullOrEmpty(Application.buildGUID), "Unity did not expose this Player build GUID.");
            GameObject originObject = new GameObject("Synthetic XR Origin");
            origin = originObject.transform;
            origin.SetPositionAndRotation(new Vector3(2f, 0f, -1f), Quaternion.Euler(0f, 23f, 0f));
            GameObject offset = new GameObject("Nested Synthetic Tracking Space");
            offset.transform.SetParent(origin, false);
            GameObject cameraObject = new GameObject("Synthetic Head Camera");
            head = cameraObject.transform;
            head.SetParent(offset.transform, false);
            head.localPosition = new Vector3(0.18f, 1.65f, -0.12f);
            head.localRotation = Quaternion.Euler(0f, 17f, 0f);
            cameraObject.tag = "MainCamera";
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 80f;
            XrHeadPoseDriver driver = originObject.AddComponent<XrHeadPoseDriver>();
            driver.Configure(head);
            driver.enabled = false;
            Require(!driver.enabled, "Synthetic tests must not be changed by a physical head device.");
            yard = new GameObject("Synthetic Independent Meter Yard").transform;
            yard.SetPositionAndRotation(new Vector3(2.1f, 0.72f, 0.2f), Quaternion.Euler(0f, 23f, 0f));
            yard.localScale = Vector3.one * (1f / 15f);
            primitive = GameObject.CreatePrimitive(PrimitiveType.Cube);
            primitive.name = "Inactive Synthetic Shared Primitive";
            primitive.SetActive(false);
            adapter = originObject.AddComponent<GrayboxRoomAdapter>();
            view = originObject.AddComponent<PicoGardenRoomView>();
            view.Configure(adapter, camera, origin, yard, primitive.GetComponent<MeshFilter>().sharedMesh,
                primitive.GetComponent<MeshRenderer>().sharedMaterial);
            Require(Field<bool>("initialized"), "The actual PicoGardenRoomView did not initialize.");
            Require(yard.parent != origin && Near(origin.lossyScale, Vector3.one), "The yard must be independent of unit-scale tracking.");
            ResetDocument();
            report.observations.Add("Actual Unity MonoBehaviours, MeshRenderers, Transforms, Physics colliders and adapter notifications; known synthetic head height 1.65m; tracking driver disabled.");
        }

        private void CheckLeaseDrivenEdits()
        {
            string entityId = CreateCube(2f, 1f);
            Call("SelectEntity", entityId);
            long revision = adapter.CurrentSnapshot.revision;
            Call("InvokePanelAction", "rotate");
            Require(adapter.CurrentSnapshot.revision == revision, "Rotate committed from inside its lease callback instead of deferring.");
            Call("ProcessLeaseReply");
            SceneEntity rotated = Find(entityId);
            Require(rotated != null && Math.Abs(rotated.transform.yawDegrees - 30f) < 0.001f && adapter.CurrentSnapshot.revision == revision + 1,
                "The actual rotate intent did not commit one owned revision after the callback.");
            Call("InvokePanelAction", "scale_up");
            Call("ProcessLeaseReply");
            SceneEntity scaled = Find(entityId);
            Require(scaled != null && Math.Abs(scaled.transform.uniformScale - 1.1f) < 0.0001f && adapter.CurrentSnapshot.revision == revision + 2,
                "The actual scale intent did not apply the bounded uniform scale.");
            GameObject formalView = EntityView(entityId);
            Require(Near(formalView.transform.localScale, Vector3.one * 1.1f), "The committed view did not follow the authority scale.");
            Call("InvokePanelAction", "delete");
            Call("ProcessLeaseReply");
            Call("ProcessCommandReplies");
            Require(Find(entityId) == null && adapter.CurrentSnapshot.entities.Count == 0 && adapter.CurrentSnapshot.revision == revision + 3,
                "Lease-driven delete did not remove exactly one formal entity.");
            Require(Field<object>("pendingEdit").ToString() == "None" && view.Status.Contains("权威确认"), "The edit state or authority acknowledgement remained pending.");
        }

        private void CheckDragGhostIsolation()
        {
            string entityId = CreateCube(2f, 1f);
            Call("SelectEntity", entityId);
            Physics.SyncTransforms();
            GameObject formalView = EntityView(entityId);
            BoxCollider formalCollider = formalView.GetComponent<BoxCollider>();
            Vector3 beforePosition = formalView.transform.position;
            Quaternion beforeRotation = formalView.transform.rotation;
            Vector3 beforeScale = formalView.transform.lossyScale;
            Vector3 beforeCenter = formalCollider.center;
            Vector3 beforeSize = formalCollider.size;
            Bounds beforeBounds = formalCollider.bounds;
            string beforeDocument = JsonUtility.ToJson(adapter.CurrentSnapshot);
            Ray dragRay = new Ray(yard.TransformPoint(new Vector3(3f, 5f, 2f)), -yard.up);
            Call("BeginDragLease", entityId, dragRay);
            SetField("rightTriggerPressed", true);
            Call("ProcessLeaseReply");
            Call("UpdateDragPreview", dragRay);
            Physics.SyncTransforms();
            GameObject ghost = Field<GameObject>("dragGhostObject");
            Require(ghost != null && ghost.activeSelf && Vector3.Distance(ghost.transform.position, beforePosition) > 0.01f,
                "Dragging did not produce a separate moved visual ghost.");
            foreach (Collider collider in ghost.GetComponentsInChildren<Collider>(true))
                Require(!collider.enabled, "A provisional drag ghost collider can affect formal placement.");
            Require(JsonUtility.ToJson(adapter.CurrentSnapshot) == beforeDocument, "Dragging changed the authoritative document before release.");
            Require(Near(formalView.transform.position, beforePosition) && Quaternion.Angle(formalView.transform.rotation, beforeRotation) < 0.001f &&
                Near(formalView.transform.lossyScale, beforeScale) && Near(formalCollider.center, beforeCenter) && Near(formalCollider.size, beforeSize) &&
                Near(formalCollider.bounds.center, beforeBounds.center) && Near(formalCollider.bounds.size, beforeBounds.size),
                "A drag preview moved the committed Transform or BoxCollider.");
            Call("CancelPendingEdit", "Synthetic drag cancelled before commit.");
            Require(Field<GameObject>("dragGhostObject") == null && JsonUtility.ToJson(adapter.CurrentSnapshot) == beforeDocument,
                "Cancelling the preview left a ghost or changed formal state.");
            report.observations.Add("Drag preview at garden(3,0,2) left committed cube at garden(2,0,1), with byte-identical serialized snapshot and unchanged actual collider bounds.");
        }

        private void CheckTexturedPreviewIsolation()
        {
            var spec = new GrayboxAssetSpec(GardenPresentationAudit.FixtureId, "UV fixture", 2f, 1f, 1f, 1f, 1f);
            var presentation = Field<RegisteredAssetPresentation>("presentation");
            GameObject formal = new GameObject("Committed textured model");
            GameObject ghost = new GameObject("Provisional textured model");
            try
            {
                BoxCollider proxy = formal.AddComponent<BoxCollider>();
                foreach (GameObject root in new[] { formal, ghost })
                {
                    root.transform.SetParent(yard, false);
                    presentation.Build(root.transform, spec.Id, spec, primitive.GetComponent<MeshFilter>().sharedMesh,
                        primitive.GetComponent<MeshRenderer>().sharedMaterial);
                }
                Renderer[] previews = (Renderer[])Call("PreparePreviewRenderers", ghost);
                Require(previews.Length == 2 && previews[0].sharedMaterial == Field<Material>("stageMaterial") &&
                    previews[1].sharedMaterials.Length == 2 && previews[1].sharedMaterials[0] == Field<Material>("stageMaterial") &&
                    previews[1].sharedMaterials[1] == Field<Material>("stageMaterial"), "Preview did not replace all textured status slots.");
                MaterialPropertyBlock block = new MaterialPropertyBlock();
                foreach (Renderer part in previews)
                {
                    Call("ApplyRendererColor", part, Color.green);
                    part.GetPropertyBlock(block);
                    Require(block.GetColor("_Color") == new Color(0f, 1f, 0f, 0f) && block.GetColor("_BaseColor") == Color.green &&
                        block.GetFloat("_SurfaceDetail") == 0f,
                        "A textured child did not receive placement feedback.");
                }
                foreach (Renderer part in formal.GetComponentsInChildren<Renderer>())
                    Require(!part.HasPropertyBlock(), "Preview tint leaked onto the committed model.");
                Require(proxy.enabled && GardenPresentationAudit.CheckVisuals(formal.transform, spec).prefab,
                    "Preview setup affected the committed model or its proxy.");
            }
            finally
            {
                Destroy(formal);
                Destroy(ghost);
            }
        }

        private void CheckRoundTripsAndObservationGuard()
        {
            string entityId = CreateCube(2f, 1f);
            Vector3 savedPosition = origin.position;
            Quaternion savedRotation = origin.rotation;
            Vector3 savedYardPosition = yard.position;
            Quaternion savedYardRotation = yard.rotation;
            SelectEntryPoint(0f, -2f);
            for (int cycle = 0; cycle < 10; cycle++)
            {
                head.localPosition = new Vector3(0.18f + cycle * 0.01f, 1.65f, -0.12f);
                head.localRotation = Quaternion.Euler(0f, 17f + cycle * 3f, 0f);
                Call("InvokePanelAction", "view_toggle");
                Require(Field<bool>("fullScaleMode") && Near(origin.lossyScale, Vector3.one) && Near(yard.lossyScale, Vector3.one),
                    "Entering observation did not keep the rig at unit scale and expand only the yard.");
                Require(Math.Abs(head.position.x) < 0.0001f && Math.Abs(head.position.z + 2f) < 0.0001f && Math.Abs(head.position.y - 1.65f) < 0.0001f,
                    "The known head pose did not arrive over the chosen safe floor anchor at its original height.");
                Require(!Field<GameObject>("panelObject").activeSelf && Field<GameObject>("foldedMenuHandle").activeSelf,
                    "Observation entry did not hide the large menu and retain its folded entry handle.");
                Physics.SyncTransforms();
                Ray hitRay = new Ray(new Vector3(2f, 3f, 1f), Vector3.down);
                Require(Physics.Raycast(hitRay, out RaycastHit hit, 5f, ~(1 << XrGardenMotor.TraversalLayer)) && hit.collider == EntityView(entityId).GetComponent<BoxCollider>(),
                    "The observation edit-guard fixture failed to hit the committed entity.");
                long beforeRevision = adapter.CurrentSnapshot.revision;
                Call("HandleRightTriggerDown", true, hit, hitRay);
                Require(adapter.CurrentSnapshot.revision == beforeRevision && Field<object>("pendingEdit").ToString() == "None",
                    "The observation right ray started or committed an entity edit.");
                Call("InvokePanelAction", "view_toggle");
                Require(!Field<bool>("fullScaleMode") && Near(origin.position, savedPosition) && Quaternion.Angle(origin.rotation, savedRotation) < 0.001f &&
                    Near(origin.lossyScale, Vector3.one) && Near(yard.position, savedYardPosition) && Quaternion.Angle(yard.rotation, savedYardRotation) < 0.001f &&
                    Near(yard.lossyScale, Vector3.one * (1f / 15f)), "Round trip " + cycle + " accumulated rig drift or failed to restore the miniature.");
            }
            report.observations.Add("Ten actual view transitions with changing synthetic head X/yaw restored the original origin position/rotation each time; world head Y stayed 1.65m.");
        }

        private void CheckEpochReplacement()
        {
            Call("SetMenuPage", 4);
            Call("SelectLibraryAsset", 0);
            Require(Field<bool>("placementMode"), "Placement mode fixture did not open.");
            SpaceDocument before = adapter.CurrentSnapshot;
            adapter.ResetWork();
            Require(adapter.CurrentSnapshot.templateId == before.templateId && adapter.CurrentSnapshot.documentEpoch != before.documentEpoch,
                "The same-template replacement fixture did not issue a fresh epoch.");
            Call("ProcessSnapshotTransitions");
            Require(!Field<bool>("placementMode") && !Field<GameObject>("previewObject").activeSelf && !Field<bool>("hasEntryAnchor"),
                "Epoch replacement did not clear placement and entry-point state.");
            SelectEntryPoint(0f, -2f);
            Call("InvokePanelAction", "view_toggle");
            Require(Field<bool>("fullScaleMode"), "The epoch-return fixture did not enter observation.");
            adapter.ResetWork();
            Require(Field<bool>("snapshotResetPending") && Field<bool>("fullScaleMode"),
                "Snapshot callback failed to queue the transition for the next main-loop step.");
            Call("ProcessSnapshotTransitions");
            Require(!Field<bool>("fullScaleMode") && !Field<bool>("snapshotResetPending") && !Field<bool>("hasEntryAnchor") &&
                Near(yard.lossyScale, Vector3.one * (1f / 15f)) && Near(origin.lossyScale, Vector3.one),
                "Same-template epoch replacement did not return safely to the miniature.");
        }

        private void CheckHostVisitorProtection()
        {
            int port = int.Parse(Argument("--xr-view-port") ?? "47927");
            adapter.Host(port);
            Require(adapter.IsHosting, "The actual adapter did not enter host mode.");
            try
            {
                SelectEntryPoint(0f, -2f);
                Call("InvokePanelAction", "view_toggle");
                Require(Field<bool>("fullScaleMode"), "Visitor-protection fixture did not enter observation.");
                long beforeRevision = adapter.CurrentSnapshot.revision;
                string rejection = null;
                try { CreateCube(0f, -2f); }
                catch (InvalidOperationException exception) { rejection = exception.Message; }
                Require(rejection != null && rejection.Contains("visitor") && adapter.CurrentSnapshot.revision == beforeRevision && adapter.CurrentSnapshot.entities.Count == 0,
                    "The host authority allowed creation inside the view's registered observer volume.");
                string movable = CreateCube(3f, 2f);
                adapter.AcquireEdit(movable);
                RoomWireMessage release = null;
                Action<RoomWireMessage> listener = reply =>
                {
                    if (reply.kind == RoomMessageKind.LeaseResult && reply.entityId == movable &&
                        reply.leaseAction == RoomMessageKind.ReleaseEdit && reply.accepted) release = reply.Clone();
                };
                adapter.MessageReceived += listener;
                CommandResult blocked;
                try { blocked = adapter.Submit(EditCommandType.SetTransform, movable, Pose(0f, -2f), GrayboxRoomAdapter.CubeAssetId); }
                finally { adapter.MessageReceived -= listener; }
                Require(blocked != null && !blocked.accepted && blocked.reason.Contains("visitor") && Math.Abs(Find(movable).transform.positionMeters.x - 3f) < 0.001f,
                    "The host authority moved an existing object into the protected observer.");
                Require(release != null && release.sourceClientId == adapter.ClientId,
                    "The host did not publish release of its own rejected edit lease.");
                Call("InvokePanelAction", "view_toggle");
                string afterReturn = CreateCube(0f, -2f);
                Require(Find(afterReturn) != null, "Returning to miniature did not unregister visitor protection.");
                report.observations.Add("Actual host adapter rejected create and committed transform at the observation anchor, then accepted creation there after the view returned to miniature; no peer or LAN claim.");
            }
            finally { adapter.StopSession(); }
            Call("ProcessCommandReplies");
        }

        private void CheckSameIdAssetReplacement()
        {
            const string assetId = "builtin.yard.wall";
            const string workId = "4823147b544c438fa392faeb3ec2e2d1";
            string workRoot = Path.GetFullPath(Path.Combine(@"D:\VR_PICO", ".agent_tmp", "XrViewEpochAssetReuse", Guid.NewGuid().ToString("N")));
            string workspacePrefix = Path.GetFullPath(@"D:\VR_PICO").TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            Require(workRoot.StartsWith(workspacePrefix, StringComparison.OrdinalIgnoreCase),
                "The isolated asset-replacement work store escaped D:\\VR_PICO.");
            try
            {
                string entityId = CreateCube(2f, 1f);
                GameObject oldView = EntityView(entityId);
                BoxCollider oldCollider = oldView.GetComponent<BoxCollider>();
                SpaceDocument replacement = adapter.CurrentSnapshot;
                SceneEntity entity = replacement.entities.Find(candidate => candidate.entityId == entityId);
                entity.assetId = assetId;
                UnityWorkStorage storage = new UnityWorkStorage(workRoot);
                WorkStore store = new WorkStore(workRoot, storage, new UnityWorkCodec(), EditorAssetLibrary.Catalog,
                    new SpaceRules(-6f, 6f, -6f, 6f, 60, EditorAssetLibrary.Catalog));
                WorkSaveResult save = store.Save(workId, replacement);
                Require(save.Succeeded, save.Error ?? "The isolated replacement document could not be saved.");
                string oldEpoch = adapter.CurrentSnapshot.documentEpoch;
                WorkLoadResult load = adapter.LoadWork(store, workId);
                Require(load.Succeeded && adapter.CurrentSnapshot.documentEpoch != oldEpoch &&
                    adapter.CurrentSnapshot.entities.Count == 1 && adapter.CurrentSnapshot.entities[0].entityId == entityId &&
                    adapter.CurrentSnapshot.entities[0].assetId == assetId,
                    load.Error ?? "Reload did not create a new epoch while preserving the ID and changing its asset.");
                GameObject rebuiltView = EntityView(entityId);
                BoxCollider rebuiltCollider = rebuiltView.GetComponent<BoxCollider>();
                Require(rebuiltView != oldView && !oldCollider.enabled && rebuiltCollider.enabled,
                    "The new epoch did not replace and disable the old cached entity view collider.");
                Require(EditorAssetLibrary.TryGet(assetId, out GrayboxAssetSpec spec) &&
                    rebuiltView.name.Contains(spec.DisplayName) &&
                    Near(rebuiltCollider.size, new Vector3(spec.WidthMeters, spec.HeightMeters, spec.DepthMeters)) &&
                    Near(rebuiltCollider.center, new Vector3(0f, spec.HeightMeters * 0.5f, 0f)),
                    "The reloaded presentation or collider dimensions still describe the previous cube.");
                GardenPresentationAudit.ModelInfo wall = GardenPresentationAudit.CheckVisuals(rebuiltView.transform, spec);
                Require(Mathf.Abs(wall.size.x - spec.WidthMeters) < 0.001f && wall.size.y > spec.HeightMeters * 0.95f,
                    "The replacement wall does not fill the expected physical envelope.");
                Physics.SyncTransforms();
                Ray oldPositionRay = new Ray(yard.TransformPoint(new Vector3(2f, 5f, 1f)), -yard.up);
                bool replacementHit = false;
                bool retiredHit = false;
                foreach (RaycastHit hit in Physics.RaycastAll(oldPositionRay, 5f))
                {
                    replacementHit = replacementHit || hit.collider == rebuiltCollider;
                    retiredHit = retiredHit || hit.collider == oldCollider;
                }
                Require(replacementHit && !retiredHit,
                    "A ray at the reused entity position missed the replacement wall or hit the retired cube collider.");
                Call("ProcessSnapshotTransitions");
                report.observations.Add("A real isolated UnityWorkStore save/load reused the cube entity ID for builtin.yard.wall in a new epoch; the new view/mesh uses wall dimensions and the disabled old collider cannot be raycast. The store is under .agent_tmp.");
            }
            finally
            {
                if (Directory.Exists(workRoot))
                {
                    DirectoryInfo current = new DirectoryInfo(workRoot);
                    while (current != null && (current.FullName.StartsWith(workspacePrefix, StringComparison.OrdinalIgnoreCase) ||
                        current.FullName.TrimEnd(Path.DirectorySeparatorChar) == workspacePrefix.TrimEnd(Path.DirectorySeparatorChar)))
                    {
                        if (current.Exists && (current.Attributes & FileAttributes.ReparsePoint) != 0)
                            throw new InvalidOperationException("Refusing to clean a linked isolated UnityWorkStore path: " + current.FullName);
                        if (current.FullName.TrimEnd(Path.DirectorySeparatorChar) == workspacePrefix.TrimEnd(Path.DirectorySeparatorChar)) break;
                        current = current.Parent;
                    }
                    Directory.Delete(workRoot, true);
                }
            }
        }

        private void CheckContinuousWalkingAndCollision()
        {
            long revision = adapter.CurrentSnapshot.revision;
            string epoch = adapter.CurrentSnapshot.documentEpoch;
            Vector3 headLocal = head.localPosition;
            Call("EnterFullScale");
            Require(Field<bool>("fullScaleMode"), "Could not enter synthetic walking test.");
            SetField("suppressInputUntilReleased", false);
            Vector3 before = head.position;
            for (int i = 0; i < 20; i++) Call("MoveContinuous", Vector2.up, 0.05f);
            Require(Math.Abs((head.position - before).magnitude - 1f) < 0.03f, "Forward walking did not cover 1m at 1m/s.");
            Require(Near(head.localPosition, headLocal) && Near(origin.lossyScale, Vector3.one), "Walking altered tracking pose or scale.");
            Call("SetPanelVisible", true);
            SetField("suppressInputUntilReleased", false);
            before = head.position;
            Call("MoveContinuous", Vector2.right, 0.05f);
            Require(Near(head.position, before), "An open menu allowed continuous movement.");
            Call("SetPanelVisible", false);
            SetField("suppressInputUntilReleased", false);
            for (int i = 0; i < 20; i++) Call("MoveContinuous", Vector2.right, 0.05f);
            Require(Math.Abs((head.position - before).magnitude - 1f) < 0.03f, "Left-stick horizontal axis did not strafe.");
            for (int i = 0; i < 200; i++) Call("MoveContinuous", Vector2.right, 0.05f);
            Require(head.position.x <= VisitorSafety.MaximumFloorCoordinateMeters + 0.001f, "Continuous movement escaped the courtyard.");
            Require(adapter.CurrentSnapshot.revision == revision && adapter.CurrentSnapshot.documentEpoch == epoch, "Walking submitted editor changes.");
            Call("ReturnToMiniature");
            before = origin.position;
            SetField("suppressInputUntilReleased", false);
            Call("MoveContinuous", Vector2.up, 0.05f);
            Require(Near(origin.position, before), "Miniature mode allowed continuous movement.");
            XrGardenMotor motor = Field<XrGardenMotor>("walkMotor");
            Require(!motor.Controller.enabled, "Walking capsule remained enabled in the miniature.");
            // Exercise the actual Unity swept capsule against committed wall proxies.
            adapter.ResetWork();
            adapter.Create("builtin.yard.wall", Pose(0f,1f));
            Call("ProcessSnapshotTransitions");
            Call("EnterFullScale");
            SetField("suppressInputUntilReleased", false);
            for (int i = 0; i < 100; i++) Call("MoveContinuous", Vector2.up, 0.05f);
            Require(head.position.z < 0.451f && head.position.z > 0.2f, "Unity walking crossed or failed to reach a wall.");
            Call("ReturnToMiniature");
            report.observations.Add("Synthetic Unity capsule movement: forward/strafe, wall, courtyard boundary, menu and miniature suppression; origin unit scale and head-local pose preserved; no edit revision. Physical tracking/controllers/comfort are NOT covered.");
        }

        private void CheckRepeatableVisitGuide()
        {
            adapter.LoadCourtyardReference(true);
            Call("ProcessSnapshotTransitions");
            string before = JsonUtility.ToJson(adapter.CurrentSnapshot);
            var state = Field<ThroughWindowChallengeState>("challengeState");
            Call("InvokePanelAction", "guide_start");
            Require(Field<bool>("guideActive") && Field<int>("guidePointIndex") == 0 && Field<int>("visitedGuideStops") == 0,
                "The visit guide did not start on the current courtyard.");
            Call("InvokePanelAction", "guide_check");
            Require(!Field<bool>("fullScaleMode") && Field<int>("guidePointIndex") == 0 &&
                Field<int>("visitedGuideStops") == 0 && state.CurrentResult == null && !Field<bool>("guideCompleted"),
                "A direct endpoint check bypassed the unvisited route stops.");
            Call("EnterFullScale");
            Require(Field<bool>("fullScaleMode"), "The route could not enter the courtyard at its safe default anchor.");
            Call("InvokePanelAction", "guide_next");
            Require(Field<int>("guidePointIndex") == 0 && Field<int>("visitedGuideStops") == 0,
                "The guide advanced before the observer reached the first stop.");
            Call("InvokePanelAction", "guide_spot");
            Require(Field<bool>("fullScaleMode") && Mathf.Abs(head.position.x + 3.5f) < 0.001f && Mathf.Abs(head.position.z + 2.6f) < 0.001f,
                "The first observation position did not preserve tracked eye height.");
            Call("InvokePanelAction", "guide_next");
            Require(Field<int>("guidePointIndex") == 1 && Field<int>("visitedGuideStops") == 0b01,
                "Arriving at the first stop did not record exactly that route visit.");
            Call("InvokePanelAction", "guide_next");
            Require(Field<int>("guidePointIndex") == 1 && Field<int>("visitedGuideStops") == 0b01,
                "The guide advanced before the observer reached the pavilion stop.");
            Vector3 firstStop = head.position;
            Call("InvokePanelAction", "guide_check");
            Require(Field<int>("guidePointIndex") == 1 && Field<int>("visitedGuideStops") == 0b01 &&
                Near(head.position, firstStop) && state.CurrentResult == null && !Field<bool>("guideCompleted"),
                "The endpoint check bypassed the unvisited pavilion stop.");
            Call("InvokePanelAction", "guide_spot");
            Require(Field<int>("guidePointIndex") == 1 && Mathf.Abs(head.position.z - 0.8f) < 0.001f,
                "The pavilion interior observation point is not accessible.");
            Call("InvokePanelAction", "guide_next");
            Require(Field<int>("guidePointIndex") == 2 && Field<int>("visitedGuideStops") == 0b11 &&
                before == JsonUtility.ToJson(adapter.CurrentSnapshot),
                "The ordered route did not record both stops without editing the courtyard.");
            Call("InvokePanelAction", "guide_check");
            Require(state.CurrentResult?.Kind == ThroughWindowResultKind.Occluded &&
                state.CurrentResult.MainOccluderEntityId == JiangnanCourtyardTemplate.BlockedRockEntityId &&
                !Field<bool>("guideCompleted"),
                "The guide failed to explain the current rock obstruction.");
            Call("InvokePanelAction", "guide_adjust");
            Require(!Field<bool>("fullScaleMode") && Field<string>("selectedEntityId") == JiangnanCourtyardTemplate.BlockedRockEntityId &&
                before == JsonUtility.ToJson(adapter.CurrentSnapshot), "Locating the blocker modified the work or failed to return to the miniature.");
            string rockId = JiangnanCourtyardTemplate.BlockedRockEntityId;
            SceneEntity rock = Find(rockId);
            EntityTransform moved = rock.transform.Clone(); moved.positionMeters.x = 2f;
            adapter.AcquireEdit(rockId);
            Require(adapter.Submit(EditCommandType.SetTransform, rockId, moved, rock.assetId).accepted,
                "Guide adjustment could not use the existing formal edit path.");
            Call("InvokePanelAction", "guide_check");
            Require(state.CurrentResult?.Kind == ThroughWindowResultKind.Visible && Field<bool>("guideCompleted") &&
                Field<int>("guidePointIndex") == 2 && Field<int>("visitedGuideStops") == 0b11,
                "The guide failed to recheck the adjusted layout.");
            Call("InvokePanelAction", "challenge_reset");
            Require(!Field<bool>("guideCompleted") && state.CurrentResult == null && Field<int>("visitedGuideStops") == 0b11,
                "Resetting the final challenge left a completed-guide marker or erased completed route visits.");
            Call("InvokePanelAction", "guide_check");
            Require(state.CurrentResult?.Kind == ThroughWindowResultKind.Visible && Field<bool>("guideCompleted"),
                "The completed route could not be checked again after a challenge reset.");
            string after = JsonUtility.ToJson(adapter.CurrentSnapshot);
            Call("InvokePanelAction", "guide_reset");
            Require(!Field<bool>("guideCompleted") && state.CurrentResult == null && Field<int>("guidePointIndex") == 0 &&
                Field<int>("visitedGuideStops") == 0 &&
                after == JsonUtility.ToJson(adapter.CurrentSnapshot), "Guide reset replaced or changed the layout.");
            Call("ReturnToMiniature");
            report.observations.Add("Synthetic single-player route rejected skipped and unreached stops, recorded the two visits in order, got the named rock obstruction, returned to a selected blocker without editing, used a formal edit, rechecked Visible, and reset route visits and task state without changing the work. It is not a headset usability pass.");
        }

        private void CheckTrackedLocomotionRecovery()
        {
            Call("EnterFullScale");
            SetField("suppressInputUntilReleased", false);
            Call("ProcessLocomotionInput", true, true, Vector2.zero, true, Vector2.zero, 0.05f);
            Vector3 before = head.position;
            Call("ProcessLocomotionInput", true, true, Vector2.up, true, Vector2.zero, 0.05f);
            Require((head.position - before).magnitude > 0.04f, "Tracked neutral-armed left input failed to move.");
            before = head.position;
            Call("ProcessLocomotionInput", true, false, Vector2.zero, true, Vector2.zero, 0.05f);
            Call("ProcessLocomotionInput", true, true, Vector2.up, true, Vector2.zero, 0.05f);
            Require(Near(head.position, before), "Left controller recovery replayed a held movement stick.");
            Call("ProcessLocomotionInput", true, true, Vector2.zero, true, Vector2.zero, 0.05f);
            Call("ProcessLocomotionInput", true, true, Vector2.up, true, Vector2.zero, 0.05f);
            Require((head.position - before).magnitude > 0.04f, "Left neutral release failed to rearm movement.");

            Quaternion beforeTurn = origin.rotation;
            Call("ProcessLocomotionInput", true, true, Vector2.zero, false, Vector2.zero, 0.05f);
            Call("ProcessLocomotionInput", true, true, Vector2.zero, true, Vector2.right, 0.05f);
            Require(Quaternion.Angle(beforeTurn, origin.rotation) < 0.001f, "Right tracking recovery replayed a snap-turn.");
            Call("ProcessLocomotionInput", true, true, Vector2.zero, true, Vector2.zero, 0.05f);
            SetField("nextSnapTurnAt", 0d);
            Call("ProcessLocomotionInput", true, true, Vector2.zero, true, Vector2.right, 0.05f);
            Require(Math.Abs(Quaternion.Angle(beforeTurn, origin.rotation) - 30f) < 0.01f, "Right neutral release failed to produce one snap-turn.");
            beforeTurn = origin.rotation;
            SetField("nextSnapTurnAt", 0d);
            Call("ProcessLocomotionInput", true, true, Vector2.zero, true, Vector2.right, 0.05f);
            Require(Quaternion.Angle(beforeTurn, origin.rotation) < 0.001f, "A held right stick repeated snap-turn without recentering.");

            before = head.position;
            Call("ProcessLocomotionInput", false, true, Vector2.up, true, Vector2.right, 0.05f);
            SetField("suppressInputUntilReleased", false); // Isolate the per-controller latch from the global release guard.
            Call("ProcessLocomotionInput", true, true, Vector2.up, true, Vector2.right, 0.05f);
            Require(Near(head.position, before) && Quaternion.Angle(beforeTurn, origin.rotation) < 0.001f,
                "Head tracking recovery resumed held left/right inputs.");
            Call("ProcessLocomotionInput", true, true, Vector2.zero, true, Vector2.zero, 0.05f);
            Call("ProcessLocomotionInput", true, true, new Vector2(float.NaN, 0f), true, Vector2.zero, 0.05f);
            Call("ProcessLocomotionInput", true, true, Vector2.up, true, Vector2.zero, 0.05f);
            Require(Near(head.position, before), "Invalid axis recovery failed to require a new neutral sample.");
            Call("ReturnToMiniature");
            report.observations.Add("Actual production locomotion-input path exercised with synthetic tracking booleans: left disconnect/reconnect, right turn recovery, held snap, head loss and nonfinite axes. Each resumed input waits for its own neutral sample. This is not physical tracking or controller evidence.");
        }

        private void CheckMenuDepthAndVisibility()
        {
            Call("SetMenuPage", 0);
            GameObject panel = Field<GameObject>("panelObject");
            Require(panel != null && panel.activeSelf, "The miniature menu is not initially visible.");
            Transform backing = panel.transform.Find("Menu Backing");
            Require(backing != null, "Menu backing was not created.");
            float backingNear = MeshNearDepth(panel.transform, backing);
            Dictionary<Collider, string> buttons = Field<Dictionary<Collider, string>>("buttonByCollider");
            Require(Field<List<GameObject>>("menuPages").Count == 9, "Missing street or craft pages.");
            CheckVisibleButtonGeometry(panel.transform, backingNear, "placement");
            PressMenuButton("page_next");
            CheckVisibleButtonGeometry(panel.transform, backingNear, "mini_recall");
            PressMenuButton("page_next");
            CheckVisibleButtonGeometry(panel.transform, backingNear, "host_port");
            PressMenuButton("page_next");
            CheckVisibleButtonGeometry(panel.transform, backingNear, "move_mode");
            PressMenuButton("page_next");
            CheckVisibleButtonGeometry(panel.transform, backingNear, "library_all");
            Renderer[] thumbnails = Field<Renderer[]>("rowThumbnails");
            int visibleAssets = Field<List<GrayboxAssetSpec>>("filteredAssets").Count;
            for (int row = 0; row < thumbnails.Length; row++)
                Require(thumbnails[row] != null && thumbnails[row].gameObject.activeSelf == (row < visibleAssets),
                    "A model thumbnail was missing or visible outside the active model-library rows.");
            PressMenuButton("page_next");
            CheckVisibleButtonGeometry(panel.transform, backingNear, "world_new");
            PressMenuButton("page_next");
            CheckVisibleButtonGeometry(panel.transform, backingNear, "pin_blocked");
            PressMenuButton("page_next");
            CheckVisibleButtonGeometry(panel.transform, backingNear, "craft_enter");
            PressMenuButton("page_next");
            CheckVisibleButtonGeometry(panel.transform, backingNear, "craft_4");
            PressMenuButton("page_next");
            CheckVisibleButtonGeometry(panel.transform, backingNear, "placement");
            foreach (Renderer thumbnail in thumbnails)
                Require(!thumbnail.gameObject.activeSelf, "A model thumbnail remained visible over a different menu page.");
            Call("SetPanelVisible", false);
            GameObject foldedHandle = Field<GameObject>("foldedMenuHandle");
            Require(!panel.activeSelf && foldedHandle.activeInHierarchy,
                "Direct menu-hide intent left the center panel active or removed its folded entry handle.");
            foreach (KeyValuePair<Collider, string> button in buttons)
                if (button.Value != "menu_unfold")
                    Require(!button.Key.gameObject.activeInHierarchy, "A hidden-menu button can still intercept the ray.");
            Call("SetPanelVisible", true);
            Require(panel.activeInHierarchy && !foldedHandle.activeSelf,
                "Direct recall intent did not restore the reachable menu.");
            Require(head.InverseTransformPoint(panel.transform.position).z > 0.05f, "The recalled menu is behind the synthetic head camera.");
            report.observations.Add("Nine pages share one world-space panel. Only the active page, drag handle and navigation intercept rays. Hiding the menu leaves a narrow folded entry handle.");
        }

        private void CheckWorldAnchoredMenuDrag()
        {
            GameObject panel = Field<GameObject>("panelObject");
            GameObject foldedHandle = Field<GameObject>("foldedMenuHandle");
            Require(panel != null && panel.transform.parent == null, "The menu must live in world space outside the tracking-camera hierarchy.");
            Vector3 originalPosition = panel.transform.position;
            Quaternion originalRotation = panel.transform.rotation;
            Vector3 headPosition = head.position;
            Quaternion headRotation = head.rotation;
            head.SetPositionAndRotation(headPosition + Vector3.right * 0.2f, headRotation);
            Require(Near(panel.transform.position, originalPosition), "Head motion carried the visible menu along.");
            head.SetPositionAndRotation(headPosition, headRotation);

            Dictionary<Collider, string> buttons = Field<Dictionary<Collider, string>>("buttonByCollider");
            Collider dragHandle = FindMenuCollider("menu_drag");
            Require(dragHandle != null && dragHandle.gameObject.activeInHierarchy, "The menu title bar has no drag target.");
            Ray dragRay = RayAtMenuButton("menu_drag");
            Call("RefreshInputSuppression");
            Call("ProcessRightRay", dragRay, true, 0f, Time.unscaledTimeAsDouble);
            Require(Field<bool>("panelDragging"), "The title ray did not begin an actual held drag.");
            Ray movedRay = new Ray(head.position, (head.forward + head.right * 0.42f).normalized);
            Call("ProcessRightRay", movedRay, true, 0f, Time.unscaledTimeAsDouble + 0.1d);
            Call("ProcessRightRay", movedRay, false, 0f, Time.unscaledTimeAsDouble + 0.2d);
            Require(Vector3.Distance(panel.transform.position, originalPosition) > 0.1f,
                "Dragging the world menu did not change its fixed position.");
            Require(!Field<bool>("panelDragging"), "Releasing the title drag left the panel attached to controller input.");

            Call("RecallPanelToCurrentView");
            float recallDistance = Vector3.Distance(head.position, panel.transform.position);
            Require(recallDistance >= 1.1f && recallDistance <= 1.3f,
                "Menu recall did not place the panel at the expected reachable distance.");
            Call("SetPanelVisible", false);
            Require(foldedHandle.activeSelf && FindMenuCollider("menu_unfold").enabled,
                "The collapsed menu entry cannot receive a ray.");

            panel.transform.SetPositionAndRotation(originalPosition, originalRotation);
            Call("UpdateFoldedMenuHandlePose");
            Call("RememberPanelPoseForCurrentMode");
            SetField("fullScaleMenuPoseKnown", false);
            Call("SetPanelVisible", true);
            Call("EnterFullScale");
            panel.transform.position += panel.transform.right * 0.16f;
            Call("RememberPanelPoseForCurrentMode");
            Vector3 rememberedFullScalePosition = panel.transform.position;
            Call("ReturnToMiniature");
            Require(Near(panel.transform.position, originalPosition), "Returning to the miniature did not restore its independently saved menu position.");
            Call("EnterFullScale");
            Require(Near(panel.transform.position, rememberedFullScalePosition), "Re-entering the 1:1 garden did not restore its independently saved menu position. Expected " +
                rememberedFullScalePosition + ", actual " + panel.transform.position + ", full-scale pose known " + Field<bool>("fullScaleMenuPoseKnown") + ".");
            Call("ReturnToMiniature");
            panel.transform.SetPositionAndRotation(originalPosition, originalRotation);
            Call("RememberPanelPoseForCurrentMode");
            Call("SetPanelVisible", true);
            report.observations.Add("The detached menu transform stayed fixed during synthetic head motion, moved with the title-bar drag path, and recalled to 1.1–1.3m. The folded entry remained ray-interactive.");
        }

        private void CheckPrimaryMenuGesture()
        {
            GameObject panel = Field<GameObject>("panelObject");
            Call("SetPanelVisible", true);
            Call("RefreshInputSuppression");
            Call("ProcessMenuToggle", true, 100d);
            Call("ProcessMenuToggle", false, 100.12d);
            Require(!panel.activeSelf, "A short primary-button press did not collapse the menu.");

            Call("RefreshInputSuppression");
            Call("ProcessMenuToggle", true, 101d);
            Call("ProcessMenuToggle", true, 101.7d);
            Require(panel.activeSelf, "A held primary-button press did not recall the menu.");
            Call("ProcessMenuToggle", true, 101.8d);
            Require(panel.activeSelf, "Continued holding after long recall hid the menu again.");
            Call("ProcessMenuToggle", false, 101.9d);
            Require(panel.activeSelf && !Field<GameObject>("foldedMenuHandle").activeSelf,
                "Releasing after long recall triggered another short press and hid the menu.");
            Call("RefreshInputSuppression");
            Call("ProcessMenuToggle", true, 102d);
            Call("ProcessMenuToggle", false, 102.1d);
            Require(!panel.activeSelf, "A new short press after a long recall did not toggle exactly once.");
            Call("SetPanelVisible", true);
            report.observations.Add("The production primary-button transition receives a short press, continued hold after recall, release, and a new short press. Neither the held state nor release after long recall hides the menu; subsequent input works again. Controller hardware mapping and headset visibility are not covered.");
        }

        private void CheckAssetBrowserCategoriesAndPlacement()
        {
            Call("SetMenuPage", 4);
            List<GrayboxAssetSpec> filtered = Field<List<GrayboxAssetSpec>>("filteredAssets");
            List<GrayboxAssetSpec> assets = Field<List<GrayboxAssetSpec>>("assets");
            Require(filtered.Count == assets.Count && filtered.Count >= 30,
                "The model library did not show all 30 mixed built-in and imported assets.");

            Call("SetLibraryCategory", AssetLibraryCategory.Structure);
            bool allMatches = filtered.Count >= 5;
            foreach (GrayboxAssetSpec asset in filtered)
                if (!EditorAssetLibraryFilter.Matches(asset, AssetLibraryCategory.Structure, null, null)) allMatches = false;
            Require(allMatches,
                "Structure category contains a non-structure asset or omitted the courtyard gates.");
            Call("SetLibraryCategory", AssetLibraryCategory.All);
            Call("ScrollModelLibrary", -100);
            double scrollStart = Time.unscaledTimeAsDouble + 1d;
            Call("RefreshInputSuppression");
            Call("ProcessRightRay", new Ray(head.position, head.forward), false, -0.8f, scrollStart);
            Call("ProcessRightRay", new Ray(head.position, head.forward), false, -0.8f, scrollStart + 0.2d);
            Require(Field<int>("libraryOffset") == 2,
                "The right thumbstick did not scroll the library without beginning a scene edit.");
            Call("ScrollModelLibrary", -100);
            string selectedBeforeDrag = Field<string>("selectedAssetId");
            Ray rowStartRay = RayAtMenuButton("library_item_0");
            Ray rowEndRay = RayAtMenuButton("library_item_3");
            Call("RefreshInputSuppression");
            Call("ProcessRightRay", rowStartRay, true, 0f, scrollStart + 0.4d);
            Call("ProcessRightRay", rowEndRay, true, 0f, scrollStart + 0.5d);
            Call("ProcessRightRay", rowEndRay, false, 0f, scrollStart + 0.6d);
            Require(Field<int>("libraryOffset") > 0 && !Field<bool>("placementMode") &&
                Field<string>("selectedAssetId") == selectedBeforeDrag,
                "Dragging across model rows selected a model instead of only scrolling the list.");
            Call("ScrollModelLibrary", -100);
            Call("ScrollModelLibrary", 12);
            Require(Field<int>("libraryOffset") == 12 && Field<TextMesh>("libraryPageText").text.Contains("13–17/"),
                "The model library did not show its middle five-row window.");
            Call("ScrollModelLibrary", 100);
            Require(Field<int>("libraryOffset") == assets.Count - 5 &&
                Field<TextMesh>("libraryPageText").text.Contains(assets.Count.ToString()),
                "The model library did not expose its final items at the end of the scroll range.");
            GrayboxAssetSpec lastAsset = filtered[filtered.Count - 1];
            Require(Field<Dictionary<string, TextMesh>>("buttonLabels")["library_item_4"].text.Contains(lastAsset.DisplayName),
                "The last visible model row does not show the final asset name.");
            Call("ScrollModelLibrary", -100);
            Require(Field<int>("libraryOffset") == 0, "The model library did not return to its first item.");

            string recentAsset = assets[assets.Count - 1].Id;
            string priorAsset = assets[0].Id;
            Call("RememberRecentAsset", priorAsset);
            Call("RememberRecentAsset", recentAsset);
            Call("SetLibraryCategory", AssetLibraryCategory.Recent);
            Require(filtered.Count >= 2 && filtered[0].Id == recentAsset && filtered[1].Id == priorAsset,
                "The recent model filter did not put the newly used asset first while retaining prior history.");

            Call("SetLibraryCategory", AssetLibraryCategory.All);
            Call("SetMenuPage", 4);
            PressMenuButton("library_item_0");
            Require(Field<bool>("placementMode") && !Field<GameObject>("panelObject").activeSelf &&
                Field<GameObject>("foldedMenuHandle").activeSelf,
                "Selecting a visible model did not start placement and fold the large menu.");
            PressMenuButton("menu_unfold");
            Require(!Field<bool>("placementMode") && Field<GameObject>("panelObject").activeSelf &&
                !Field<GameObject>("foldedMenuHandle").activeSelf,
                "The narrow menu handle did not restore the model menu and cancel its uncommitted preview.");
            report.observations.Add("The model menu filters built structures and recent items, scrolls its five-row window, and starts a placement preview from a visible row before folding.");
        }

        private void CheckRepeatedPlacement()
        {
            Call("SetPanelVisible", true);
            Call("SetMenuPage", 0);
            PressMenuButton("placement");
            PressMenuButton("model_library");
            PressMenuButton("library_all");
            Call("ScrollModelLibrary", -100);
            PressMenuButton("library_item_0");
            Require(Field<bool>("continuousPlacement") && Field<bool>("placementMode") &&
                adapter.CurrentSnapshot.entities.Count == 0, "Selecting a row created an object or cancelled continuous placement.");
            Call("RefreshInputSuppression");
            for (int index = 0; index < 10; index++)
            {
                Vector3 target = new Vector3(-4f + (index % 5) * 2f, 3f, index < 5 ? -2f : 2f);
                Ray ray = new Ray(yard.TransformPoint(target), -yard.up);
                Physics.SyncTransforms();
                double now = Time.unscaledTimeAsDouble + index;
                Call("ProcessRightRay", ray, true, 0f, now);
                Call("ProcessRightRay", ray, true, 0f, now + 0.1d);
                Call("ProcessRightRay", ray, false, 0f, now + 0.2d);
                Require(adapter.CurrentSnapshot.entities.Count == index + 1 && Field<bool>("placementMode"),
                    "Continuous placement did not create exactly one entity at step " + index + ": " + view.Status);
            }
            PressMenuButton("menu_unfold");
            PressMenuButton("model_library");
            PressMenuButton("cancel");
            PressMenuButton("model_library");
            long revision = adapter.CurrentSnapshot.revision;
            for (int index = 0; index < 10; index++)
            {
                PressMenuButton("library_item_0");
                Require(Field<bool>("placementMode"), "A cancelled preview could not be started again.");
                PressMenuButton("menu_unfold");
                Require(!Field<bool>("placementMode") && !Field<bool>("continuousPlacement") &&
                    adapter.CurrentSnapshot.revision == revision && adapter.CurrentSnapshot.entities.Count == 10,
                    "Cancelling an uncommitted preview left placement armed or changed the document.");
            }
        }

        private void CheckImportedPlacement()
        {
            adapter.RefreshModels();
            Call("RefreshAssetChoices");
            Call("SetPanelVisible", true);
            Call("SetMenuPage", 4);
            PressMenuButton("library_imported");
            List<GrayboxAssetSpec> imported = Field<List<GrayboxAssetSpec>>("filteredAssets");
            Require(imported.Count == 6, "Expected the six baseline packages after refresh.");
            string assetId = imported[0].Id;
            PressMenuButton("library_item_0");
            Require(Field<bool>("placementMode") && Field<string>("selectedAssetId") == assetId &&
                adapter.CurrentSnapshot.entities.Count == 0, "XR import preview committed too early or changed asset.");
            Ray ray = new Ray(yard.TransformPoint(new Vector3(2f, 3f, 1f)), -yard.up);
            Physics.SyncTransforms();
            Call("RefreshInputSuppression");
            Call("ProcessRightRay", ray, true, 0f, Time.unscaledTimeAsDouble);
            Call("ProcessRightRay", ray, false, 0f, Time.unscaledTimeAsDouble + 0.1d);
            Require(!Field<bool>("placementMode"), "A single XR placement left placement enabled.");
            VerifyImportedRoundTrip(assetId, 2f);
            PressMenuButton("menu_unfold");
            PressMenuButton("library_all");
        }

        private void VerifyImportedRoundTrip(string assetId, float initialX)
        {
            const string workId = "859b6ba6e45e4df898c35879ea753d9a";
            SpaceDocument before = adapter.CurrentSnapshot;
            Require(before.entities.Count == 1 && before.entities[0].assetId == assetId, "Imported asset was not created exactly once.");
            string id = before.entities[0].entityId;
            adapter.AcquireEdit(id);
            CommandResult move = adapter.Submit(EditCommandType.SetTransform, id, Pose(-2f, 1f));
            Require(move.accepted && FindDocumentEntity(id).transform.positionMeters.x == -2f, "Move failed: " + move.reason);
            Require(string.IsNullOrEmpty(adapter.UndoLatest()) && FindDocumentEntity(id).transform.positionMeters.x == initialX,
                "Imported model did not return to the original position on undo.");
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "UserData", "SmokeWorks"));
            Require(root.StartsWith(@"D:\VR_PICO\Builds\Windows\XrViewSmoke\", StringComparison.OrdinalIgnoreCase),
                "Unexpected runtime work root for the isolated imported-model smoke.");
            WorkStore store = new WorkStore(root, new UnityWorkStorage(root), new UnityWorkCodec(), EditorAssetLibrary.Catalog,
                new SpaceRules(-6f, 6f, -6f, 6f, 60, EditorAssetLibrary.Catalog));
            WorkSaveResult saved = adapter.SaveCurrentWork(store, workId);
            Require(saved.Succeeded, saved.Error);
            adapter.ResetWork();
            WorkLoadResult loaded = adapter.LoadWork(store, workId);
            Require(loaded.Succeeded && adapter.CurrentSnapshot.entities.Count == 1 && FindDocumentEntity(id)?.assetId == assetId &&
                FindDocumentEntity(id).transform.positionMeters.x == initialX, "The saved model ID or pose did not survive reload: " + loaded.Error);
            report.observations.Add("Reopened " + assetId + " with preserved ID " + id + " at x=" + initialX);
        }

        private void CheckLegacySlot()
        {
            const string id = "35991610b3864383a0ec11294137a69f";
            string original = Path.Combine(@"D:\VR_PICO\UserData\Works", UnityWorkStoreFactory.MainWorkId);
            if (!File.Exists(Path.Combine(original, "manifest.json")))
            {
                report.observations.Add("Original yard missing from workspace. Exercised generated reference instead.");
                adapter.LoadCourtyardReference(false);
                Require(adapter.SaveCurrentWork(SmokeStore(), id).Succeeded, "Save reference");
            }
            else
            {
                string copy = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "UserData", "SmokeWorks", id));
                Require(copy.StartsWith(@"D:\VR_PICO\Builds\Windows\XrViewSmoke\", StringComparison.OrdinalIgnoreCase), "Wrong yard copy directory");
                Directory.CreateDirectory(copy);
                foreach (string file in new[] { "manifest.json", "scene.json" })
                    File.Copy(Path.Combine(original, file), Path.Combine(copy, file));
            }
            var store = SmokeStore();
            WorkLoadResult opened = adapter.LoadWork(store, id);
            Require(opened.Succeeded && opened.Document.templateId == JiangnanCourtyardTemplate.TemplateId, "Old yard load: " + opened.Error);
            var originalYard = adapter.CurrentSnapshot;
            Require(originalYard.entities.Count > 0 && originalYard.entities.TrueForAll(e => e.craft == null), "Incorrect legacy defaults");
            adapter.CreateOpenWorld(true);
            Require(adapter.SaveCurrentWork(store, "441e0f166069437e9bf6c74ac2543af3").Succeeded, "Upgraded copy could not be saved");
            WorkLoadResult reopened = store.Load(id);
            Require(reopened.Succeeded && !WorldMap.IsOpen(reopened.Document) && adapter.CurrentSnapshot.tiles.Count == 25 &&
                reopened.Document.entities.Count == originalYard.entities.Count && adapter.CurrentSnapshot.entities.Count == originalYard.entities.Count,
                "Yard and 50 m copy were not isolated");
            foreach (SceneEntity entity in originalYard.entities)
                Require(Find(entity.entityId)?.assetId == entity.assetId && Find(entity.entityId).transform.positionMeters.Equals(entity.transform.positionMeters),
                    "Legacy asset changed during conversion");
            report.observations.Add($"Legacy courtyard: {originalYard.entities.Count} objects, original IDs and positions retained in an independent 25-tile copy; old slot reopened.");
            Call("ProcessSnapshotTransitions");
        }

        private void CheckOpenWorld()
        {
            Call("SetPanelVisible", true);
            Call("SetMenuPage", 5);
            PressMenuButton("world_new");
            Require(Field<string>("pendingWorkAction") == "world_new", "World replacement confirmation was skipped.");
            Call("ResolveWorkReplacement", true);
            Call("ProcessSnapshotTransitions");
            WorldStage stage = Field<WorldStage>("worldStage");
            Require(stage.ActiveTileCount == 25 && Near(yard.lossyScale, Vector3.one / 60f) && WorldMap.IsOpen(adapter.CurrentSnapshot),
                "Initial 50m region was not rendered at 1:60.");
            Require(RenderSettings.skybox != null && RenderSettings.skybox.mainTexture.name == "WorldDay", "Missing day panorama.");
            Call("SetMenuPage", 5);
            PressMenuButton("world_sky");
            Require(RenderSettings.skybox.mainTexture.name == "WorldDusk" && adapter.CurrentSnapshot.environmentPreset == WorldMap.Dusk,
                "Sky menu failed to update render and preset.");
            foreach (string direction in new[] { "east", "west", "north", "south" }) PressMenuButton("world_" + direction);
            Require(stage.ActiveTileCount == 29 && adapter.CurrentSnapshot.Tile(-3, 0) != null, "Four-direction expansion failed.");
            SelectEntryPoint(24f, 0f);
            PressMenuButton("world_local");
            Require(stage.ActiveTileCount == 1 && Near(yard.lossyScale, Vector3.one / 15f) && stage.Origin.x == 20f,
                "Local view did not keep the selected tile at 1:15.");
            string cube = CreateCube(22f, 1f);
            Require(Math.Abs(EntityView(cube).transform.localPosition.x - 2f) < .001f, "Wrong local entity coordinates.");
            SelectEntryPoint(4f, 0f);
            Call("EnterFullScale");
            PositionMeters anchor = (PositionMeters)Call("ToGardenMeters", head.position);
            Require(view.IsFullScale && Near(origin.lossyScale, Vector3.one) && Math.Abs(anchor.x - 24f) < .001f,
                "Rebased entry drifted from the miniature selection.");
            XrGardenMotor motor = Field<XrGardenMotor>("walkMotor");
            Require(!motor.Move(new Vector3(2f, 0f, 0f)), "Former 12m boundary interrupted an extended-world walk.");
            PositionMeters feet = (PositionMeters)Call("ToGardenMeters", head.position);
            Require(Math.Abs(feet.x - 26f) < .01f, "Character controller did not cross the seam.");
            Physics.SyncTransforms();
            Call("TryTeleport", new Ray(new Vector3(-10f, 3f, 0f), Vector3.down));
            Call("RecenterVisitor");
            feet = (PositionMeters)Call("ToGardenMeters", head.position);
            Require(Math.Abs(feet.x - 10f) < .01f && Math.Abs(head.position.x) < .01f,
                $"Teleport or origin shift failed. Feet {feet.x:R} head {head.position.x:R} center {stage.Origin.x} status {view.Status}");
            Call("ReturnToMiniature");
            Require(stage.ActiveTileCount == 1 && Near(yard.lossyScale, Vector3.one / 15f), "Local view was lost on return.");
            Call("SetMapView", false);
            Require(stage.ActiveTileCount == 29, "Overview failed to restore distant tiles.");
            VerifyWorldStore(cube);
        }

        private void VerifyWorldStore(string cube)
        {
            const string workId = "883be951917d44f280917e80c194d574";
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "UserData", "SmokeWorks"));
            Require(root.StartsWith(@"D:\VR_PICO\Builds\Windows\XrViewSmoke\", StringComparison.OrdinalIgnoreCase), "Wrong smoke work path.");
            WorkStore store = new WorkStore(root, new UnityWorkStorage(root), new UnityWorkCodec(), EditorAssetLibrary.Catalog,
                new SpaceRules(-6f, 6f, -6f, 6f, 60, EditorAssetLibrary.Catalog));
            string stable = CreateCube(-19f, 1f);
            WorkSaveResult saved = adapter.SaveCurrentWork(store, workId);
            Require(saved.Succeeded, saved.Error);
            string dir = Path.Combine(root, workId);
            Require(Directory.GetFiles(dir, "tile-*.json").Length == 2, "Unexpected initial partition count.");
            adapter.AcquireEdit(cube);
            Require(adapter.Submit(EditCommandType.SetTransform, cube, Pose(31f, 1f)).accepted, "Cross-region move failed.");
            Require(adapter.SaveCurrentWork(store, workId).Succeeded && Directory.GetFiles(dir, "tile-*.json").Length == 3,
                "Saving a single migration did not reuse the unrelated tile.");
            adapter.ResetWork();
            WorkLoadResult result = adapter.LoadWork(store, workId);
            Require(result.Succeeded && Find(cube).transform.positionMeters.x == 31f && Find(stable).transform.positionMeters.x == -19f &&
                adapter.CurrentSnapshot.environmentPreset == WorldMap.Dusk, "Unity world reload lost identity, pose or sky.");
            long bytes = 0;
            foreach (string file in Directory.GetFiles(dir)) bytes += new FileInfo(file).Length;
            report.observations.Add("29 tiles in overview, one in local view. XR entered at x=24, crossed to 26, teleported to 10. " +
                $"Two versions and three immutable partitions total {bytes} bytes. Allocated Unity memory {UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong()} bytes.");
            string path = Path.Combine(dir, "tile-" + result.Document.Tile(3, 0).contentHash + ".json");
            File.WriteAllText(path, "damaged");
            WorkLoadResult recovered = store.Load(workId);
            Require(recovered.RecoveredFromBackup && recovered.Document.entities.Find(e => e.entityId == cube).transform.positionMeters.x == 22f,
                "Corrupted partition did not recover from previous generation.");
        }

        private void CheckStreetVisit()
        {
            void Open(string action)
            {
                Call("SetPanelVisible", true);
                Call("SetMenuPage", 6);
                PressMenuButton(action);
                Require(Field<string>("pendingWorkAction") == action, "Street template skipped confirmation");
                Call("ResolveWorkReplacement", true);
                Call("ProcessSnapshotTransitions");
                Physics.SyncTransforms();
            }
            void Walk(float dx, float dz, int times)
            {
                XrGardenMotor motor = Field<XrGardenMotor>("walkMotor");
                for (int i = 0; i < times; ++i)
                {
                    Require(!motor.Move(new Vector3(dx, 0, dz)), "Street traversal hit a hidden collision proxy: " + head.position);
                    Call("RecenterVisitor");
                    Physics.SyncTransforms();
                }
            }
            Open("street_ancient");
            SelectEntryPoint(0, -23);
            Call("EnterFullScale");
            Require(view.IsFullScale, "Street entry failed");
            Walk(0, 2, 8);
            Walk(-1, 0, 7);
            PositionMeters feet = (PositionMeters)Call("ToGardenMeters", head.position);
            Require(Math.Abs(feet.x + 7) < .03f && Math.Abs(feet.z + 7) < .03f, "Did not enter silk shop");
            Walk(2, 0, 7);
            feet = (PositionMeters)Call("ToGardenMeters", head.position);
            Require(Math.Abs(feet.x - 7) < .03f, "Did not enter pottery shop");
            Walk(-1, 0, 7);
            Walk(0, 1, 7);
            Walk(-1, 0, 9);
            Call("RecallPanelToCurrentView");
            Call("SetPanelVisible", true);
            Call("SetMenuPage", 6);
            PressMenuButton("pin_blocked");
            Require(adapter.CurrentSnapshot.entities.Exists(e => e.assetId == StreetKit.Blocked), "Street pin did not arrive");
            SceneEntity stall = adapter.CurrentSnapshot.entities.Find(e => e.assetId == StreetKit.Stall && e.transform.positionMeters.x == -11);
            adapter.AcquireEdit(stall.entityId);
            Require(adapter.Submit(EditCommandType.SetTransform, stall.entityId, Pose(-14, 6)).accepted, "Failed to move the alley stall");
            PressMenuButton("pin_close");
            Require(!adapter.CurrentSnapshot.entities.Exists(e => StreetKit.IsPin(e.assetId)), "Pin not closed on site");
            Walk(-1, 0, 6);
            Call("ReturnToMiniature");
            Open("street_city");
            SelectEntryPoint(0, 0);
            Call("EnterFullScale");
            Walk(2, 0, 5);
            Walk(0, 2, 9);
            feet = (PositionMeters)Call("ToGardenMeters", head.position);
            Require(Math.Abs(feet.x - 10) < .03f && Math.Abs(feet.z - 18) < .03f, "Public hall unreachable");
            Call("ReturnToMiniature");
            report.observations.Add("XR street walk: gate (0,-23) to silk (-7,-7), clay (7,-7), reported the blocked alley, moved the stall, closed the pin and walked through. City crossing to public hall (10,18).");
        }

        private SceneEntity CraftItem(string asset) => adapter.CurrentSnapshot.entities.Find(e => e.assetId == asset);

        private void EnterWorkshop(string asset, float x, float z)
        {
            SelectEntryPoint(x, z);
            Call("EnterFullScale");
            Require(view.IsFullScale, "Failed entry near " + asset + " " + view.Status);
            Call("RefreshWorkshop");
            Require(Field<string>("workshopId") == CraftItem(asset).entityId, "Missing nearby station " + asset);
            Call("RecallPanelToCurrentView");
            Call("SetPanelVisible", true);
            Call("SetMenuPage", 7);
            PressMenuButton("craft_find");
            PressMenuButton("craft_enter");
            Require(CraftItem(asset).craft.owner == adapter.ClientId && Field<int>("menuPageIndex") == 8, "Entry " + asset + " " + view.Status);
        }

        private void CheckWorkshopRays()
        {
            adapter.CreateStreet(false);
            Call("ProcessSnapshotTransitions");
            EnterWorkshop(Workshop.Loom, -7, -7);
            Transform loom = EntityView(CraftItem(Workshop.Loom).entityId).transform;
            Vector3 firstDot = loom.TransformPoint(WorkshopVisual.StitchPoint(1));
            Ray needle = new Ray(firstDot - loom.forward * .8f, loom.forward);
            Call("SetPanelVisible", false);
            Call("RefreshInputSuppression");
            Physics.SyncTransforms();
            double now = Time.unscaledTimeAsDouble;
            Call("ProcessRightRay", needle, true, 0f, now);
            Call("ProcessRightRay", needle, false, 0f, now + .1);
            Require(CraftItem(Workshop.Loom).craft.trace == "10", "Direct stitch ray failed " + view.Status);
            Call("SetPanelVisible", true);
            PressMenuButton("craft_palette");
            PressMenuButton("craft_5");
            PressMenuButton("craft_undo");
            Require(CraftItem(Workshop.Loom).craft.trace == "10", "XR stitch undo failed " + view.Status);
            Call("ReturnToMiniature");
            Require(string.IsNullOrEmpty(CraftItem(Workshop.Loom).craft.owner), "Returning failed to release station");
            EnterWorkshop(Workshop.Loom, -7, -7);
            for (int i = 1; i < 9; ++i) PressMenuButton("craft_" + Workshop.Stitches[0][i]);
            PressMenuButton("craft_tools");
            PressMenuButton("craft_finish");
            SceneEntity flag = CraftItem(Workshop.Banner);
            Require(flag != null && flag.craft.Steps == 9 && flag.craft.trace.StartsWith("1051") &&
                EntityView(flag.entityId).GetComponent<WorkshopVisual>() != null, "Unconfirmed flag " + view.Status);
            PressMenuButton("craft_reset");
            Require(CraftItem(Workshop.Loom).craft.Steps == 0 && Find(flag.entityId) != null, "Reset affected flag");
            Call("ReturnToMiniature");

            EnterWorkshop(Workshop.Wheel, 7, -7);
            foreach (int index in new[] { 6, 2, 0, 4, 5 }) PressMenuButton("craft_" + index);
            PressMenuButton("craft_tools");
            PressMenuButton("craft_pause");
            PressMenuButton("craft_enter");
            PressMenuButton("craft_8");
            SceneEntity pot = CraftItem(Workshop.Pot);
            Require(pot != null && pot.craft.contour == "23456789" && pot.craft.color == 2 && pot.craft.rotation == 1 &&
                EntityView(pot.entityId).transform.Find("Workshop surface/Vessel").GetComponent<MeshFilter>().sharedMesh.vertexCount > 500,
                "Missing wheel result " + view.Status);
            PressMenuButton("craft_reset");
            Require(Find(pot.entityId) != null && CraftItem(Workshop.Wheel).craft.Steps == 0, "Reset affected pot");
            Call("ReturnToMiniature");
            report.observations.Add("XR: ray hit actual cloth with folded menu, two colors, one undone segment, WIM return and re-entry to finish all nine points. Turned a bowl, widened rim, paused, resumed and checked glaze, contour, mesh and reset retention.");
        }

        private IEnumerator CheckFestival()
        {
            EnterWorkshop(Workshop.Parade, 0, 15);
            foreach (int index in new[] { 3, 4, 5, 6, 7 }) PressMenuButton("craft_" + index);
            WorkshopState sequence = CraftItem(Workshop.Parade).craft;
            Require(sequence.glide && sequence.route == 1 && sequence.order == 1 && sequence.Bpm == 75, "Festival settings " + view.Status);
            Vector3 original = head.position;
            Vector3 fixedMenu = Field<GameObject>("panelObject").transform.position;
            Call("ProcessLocomotionInput", true, true, Vector2.zero, true, Vector2.zero, .05f);
            for (int frame = 0; frame < 10; ++frame)
                Call("ProcessLocomotionInput", true, true, Vector2.right, true, Vector2.zero, .05f);
            Require(Mathf.Abs(head.position.x - original.x - .12f) < .01f && Near(fixedMenu, Field<GameObject>("panelObject").transform.position) &&
                Near(origin.lossyScale, Vector3.one), "Comfort mode must move the visitor at .24 m/s while leaving the menu anchored. " + head.position);
            yield return null;
            Require(head.GetComponent<AudioListener>() != null && EntityView(CraftItem(Workshop.Parade).entityId).GetComponent<AudioSource>() != null,
                "Missing festival beat playback components");
            for (int i = 0; i < sequence.Next.Length; i++)
            {
                if (i == 3)
                {
                    PressMenuButton("craft_tools");
                    PressMenuButton("craft_pause");
                    PressMenuButton("craft_enter");
                    PressMenuButton("craft_3");
                    Vector3 fixedHead = head.position;
                    Call("ProcessLocomotionInput", true, true, Vector2.right, true, Vector2.zero, .05f);
                    Require(Near(head.position, fixedHead), "Stationary view drift");
                }
                yield return new WaitForSecondsRealtime(60f / sequence.Bpm);
                PressMenuButton("craft_" + sequence.Next[i]);
                Require(CraftItem(Workshop.Parade).craft.Steps == i + 1, $"Gate {i + 1} " + view.Status);
            }
            PressMenuButton("craft_8");
            Require(CraftItem(Workshop.Pennant)?.craft.Steps == 6 && !CraftItem(Workshop.Pennant).craft.glide, "Missing pennant " + view.Status);
            PressMenuButton("craft_reset");
            Require(CraftItem(Workshop.Parade).craft.Steps == 0 && CraftItem(Workshop.Pennant) != null, "Reset affected pennant");
            Call("ReturnToMiniature");
            report.observations.Add("XR: curved procession, 75 BPM, six timed gate rays, 0.12 m in 0.5 s with world-fixed menu, audio components, pause and resume at halfway, stationary mode, finish and reset.");
            Call("SetMenuPage", 6);
            PressMenuButton("street_demo");
            PressMenuButton("confirm_replace_work");
            Call("ProcessSnapshotTransitions");
            SpaceDocument exhibition = adapter.CurrentSnapshot;
            Require(exhibition.documentId == StreetKit.ExhibitionId && exhibition.Tile(3, 1) != null &&
                UnityWorkStoreFactory.SlotFor(exhibition) == UnityWorkStoreFactory.ExhibitionWorkId, "Exhibition menu or slot");
            SetField("workStore", SmokeStore());
            PressMenuButton("street_save");
            adapter.CreateOpenWorld(false);
            Call("ProcessSnapshotTransitions");
            Call("SetMenuPage", 6);
            PressMenuButton("street_demo_load");
            PressMenuButton("confirm_replace_work");
            Call("ProcessSnapshotTransitions");
            Require(adapter.CurrentSnapshot.entities.Count == exhibition.entities.Count &&
                adapter.CurrentSnapshot.entities.FindAll(e => Workshop.IsProduct(e.assetId)).Count == 3, "Exhibition load " + view.Status);
            foreach (SceneEntity sample in exhibition.entities.FindAll(e => Workshop.IsProduct(e.assetId)))
            {
                SceneEntity restored = Find(sample.entityId);
                Require(restored != null && Workshop.Same(sample.craft, restored.craft) &&
                    Vector3.Distance(new Vector3(sample.transform.positionMeters.x, sample.transform.positionMeters.y, sample.transform.positionMeters.z),
                        new Vector3(restored.transform.positionMeters.x, restored.transform.positionMeters.y, restored.transform.positionMeters.z)) < .0001f &&
                    sample.transform.uniformScale == restored.transform.uniformScale && sample.transform.yawDegrees == restored.transform.yawDegrees,
                    "Changed exhibition appearance or transform " + sample.assetId);
            }
            report.observations.Add($"Exhibition: {exhibition.entities.Count} objects on {exhibition.tiles.Count} tiles. Saved and reloaded 3 unique products from XR menu slot 03, full parameter and transform checks.");
            SelectEntryPoint(0, 11.5f);
            Call("EnterFullScale");
            Require(view.IsFullScale, "Exhibition promenade not accessible");
            for (int step = 0; step < 15; ++step)
            {
                Require(!Field<XrGardenMotor>("walkMotor").Move(Vector3.right * 2), "Passage blocked " + step + " " + head.position);
                Call("RecenterVisitor");
            }
            PositionMeters destination = (PositionMeters)Call("ToGardenMeters", head.position);
            Require(Mathf.Abs(destination.x - 30) < .03f && Mathf.Abs(destination.z - 11.5f) < .03f, "Visit missed the pennant");
            Call("ReturnToMiniature");
            report.observations.Add("Exhibition: walked the complete 30 m side street from the square to the pennant at tile (3,1) with three origin shifts.");
        }

        private IEnumerator CheckTelemetry()
        {
            adapter.CreateExhibition();
            var telemetry = origin.gameObject.AddComponent<XrAcceptanceTelemetry>();
            var messages = new List<string>();
            const string prefix = "JIANGNAN_ACCEPTANCE_CHUNK ";
            void Collect(string message, string stack, LogType type)
            {
                if (message.StartsWith(prefix, StringComparison.Ordinal)) messages.Add(message);
            }
            Application.logMessageReceived += Collect;
            try
            {
                telemetry.Configure(view, adapter, head.GetComponent<Camera>(), origin);
                yield return new WaitForSecondsRealtime(2.35f);
            }
            finally
            {
                Application.logMessageReceived -= Collect;
                telemetry.enabled = false;
                Destroy(telemetry);
            }
            int maximumBytes = 0;
            foreach (string message in messages)
                maximumBytes = Math.Max(maximumBytes, System.Text.Encoding.UTF8.GetByteCount(message));
            Require(messages.Count >= 4 && maximumBytes < 1024 && view.VisibleTileCount == 26 && view.VisibleEntityCount == 67,
                "An acceptance sample was lost or exceeded the observed Android Unity log cutoff.");
            report.observations.Add($"Synthetic exhibition telemetry: {messages.Count} fragments, maximum {maximumBytes} bytes per message. Windows transport test only.");
        }

        private IEnumerator CheckWorldLink()
        {
            int port = int.Parse(Argument("--xr-view-port") ?? "47927");
            var other = new GameObject("Synthetic TCP participant");
            var client = other.AddComponent<GrayboxRoomAdapter>();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            bool WaitFor(bool completed, string operation)
            {
                if (completed) { watch.Restart(); return false; }
                Require(watch.Elapsed.TotalSeconds < 12, operation + " timed out. Host " + adapter.Status + " r" + adapter.CurrentSnapshot.revision +
                    " client " + client.Status + " r" + client.CurrentSnapshot.revision + " acknowledgement: " + client.LastCommandResult?.reason);
                return true;
            }
            try
            {
                adapter.CreateOpenWorld(false);
                Call("ProcessSnapshotTransitions");
                var extended = adapter.CurrentSnapshot;
                for (int z = -5; z <= 4; z++)
                    for (int x = -5; x <= 4; x++)
                        if (extended.Tile(x, z) == null) extended.tiles.Add(new WorldTile { x = x, z = z, revision = 1 });
                for (int i = 0; i < 180; i++)
                    extended.entities.Add(new SceneEntity { entityId = "landmark-" + i, assetId = GrayboxRoomAdapter.CubeAssetId,
                        entityVersion = 1, transform = Pose(-40f + i % 18 * 4f, -41f + i / 18 * 4f) });
                string imported = null;
                foreach (string id in RuntimeModels.Ids) { imported = id; break; }
                Require(imported != null, "Missing staged import.");
                extended.entities.Add(new SceneEntity { entityId = "model", assetId = imported, entityVersion = 1, transform = Pose(0, 12) });
                typeof(GrayboxRoomAdapter).GetMethod("ReplaceWork", PrivateInstance).Invoke(adapter, new object[] { extended });
                Call("ProcessSnapshotTransitions");
                adapter.Host(port);
                SpaceDocument local = client.CurrentSnapshot;
                SpaceDocument preview = null;
                bool previewIsolated = false;
                void ObservePreview(SpaceDocument region)
                {
                    if (!client.ShowingWorldPreview) return;
                    preview = region;
                    previewIsolated = !client.IsReady && client.CurrentSnapshot.documentEpoch == local.documentEpoch &&
                        client.CurrentSnapshot.entities.Count == local.entities.Count;
                }
                client.WorldPreviewChanged += ObservePreview;
                client.Join("127.0.0.1", port);
                while (WaitFor(client.IsReady && client.IsConnected, "100m initial join")) yield return null;
                client.WorldPreviewChanged -= ObservePreview;
                Require(previewIsolated && preview != null && preview.tiles.Count == 100 && preview.entities.Count > 0 &&
                    preview.entities.Count < 181 && preview.entities.Exists(e => e.entityId == "model") && preview.tiles.Exists(t => t.loading) &&
                    !client.ShowingWorldPreview && client.CurrentSnapshot.tiles.TrueForAll(t => !t.loading), "Invalid indexed near preview");
                report.observations.Add($"TCP initial near preview with {preview.entities.Count}/181 objects and 100 indexed tiles, full join {client.LastJoinMilliseconds:F0} ms. Prior offline document retained until completion.");
                Require(client.CurrentSnapshot.tiles.Count == 100 && client.CurrentSnapshot.entities.Count == 181 &&
                    client.ReceivedWorldObjects == 181 && client.CanUseAsset(imported), "Incomplete indexed welcome or custom model.");
                int sharedModels = 0;
                foreach (string id in RuntimeModels.Ids) if (client.CanUseAsset(id)) sharedModels++;
                Require(sharedModels == 1, "Unused imports were transferred before the first world view.");
                SpaceDocument start = client.CurrentSnapshot;
                RoomWireMessage lease = null;
                client.MessageReceived += message => { if (message.kind == RoomMessageKind.LeaseResult && message.accepted) lease = message; };
                string hostAsset = adapter.Create(GrayboxRoomAdapter.CubeAssetId, Pose(31, 12));
                string remoteAsset = client.Create(GrayboxRoomAdapter.CubeAssetId, Pose(-32, 12));
                while (WaitFor(client.CurrentSnapshot.revision == 2 && adapter.CurrentSnapshot.revision == 2, "Independent edits")) yield return null;
                client.AcquireEdit(remoteAsset);
                while (WaitFor(lease != null && lease.entityId == remoteAsset, "Client edit lease")) yield return null;
                client.Submit(EditCommandType.SetTransform, remoteAsset, Pose(29, 12));
                while (WaitFor(client.CurrentSnapshot.revision == 3, "Cross-tile edit")) yield return null;
                Require(Find(remoteAsset).transform.positionMeters.x == 29 && Find(hostAsset) != null, "Host missed cross-tile migration.");
                Require(client.UndoLatest() == null, "Remote undo did not start.");
                while (WaitFor(client.CurrentSnapshot.revision == 4, "Remote undo")) yield return null;
                Require(Find(remoteAsset).transform.positionMeters.x == -32 && client.ReceivedWorldDeltas == 4 &&
                    client.ReceivedWorldObjects == 181, $"Remote undo x={Find(remoteAsset).transform.positionMeters.x}, " +
                    $"deltas={client.ReceivedWorldDeltas}, downloaded={client.ReceivedWorldObjects}, status={client.Status}.");
                client.ExtendTile(5, 0);
                while (WaitFor(client.CurrentSnapshot.revision == 5, "Remote ground")) yield return null;
                Require(client.CurrentSnapshot.Tile(5, 0) != null && adapter.CurrentSnapshot.tiles.Count == 101, "Wrong extension.");
                client.SetSky(WorldMap.Dusk);
                while (WaitFor(client.CurrentSnapshot.revision == 6, "Remote sky")) yield return null;
                Require(client.CurrentSnapshot.environmentPreset == WorldMap.Dusk, "Environment missing from delta.");
                // Restore a known-good old replica to exercise the real gap repair path.
                typeof(GrayboxRoomAdapter).GetField("snapshot", PrivateInstance).SetValue(client, start);
                adapter.ExtendTile(6, 0);
                while (WaitFor(client.IsReady && client.CurrentSnapshot.revision == 7, "Partition repair")) yield return null;
                Require(client.ReceivedWorldObjects == 183 && client.CurrentSnapshot.entities.Count == 183 && client.CurrentSnapshot.tiles.Count == 102,
                    "Wrong recovery set. Received " + client.ReceivedWorldObjects);
                client.StopSession();
                while (WaitFor(!adapter.IsConnected, "Disconnect")) yield return null;
                adapter.SetSky(WorldMap.Day);
                client.Join("127.0.0.1", port);
                while (WaitFor(client.IsReady && client.IsConnected && client.CurrentSnapshot.revision == 8, "Reconnect")) yield return null;
                SpaceDocument restored = client.CurrentSnapshot;
                Require(restored.entities.Count == 183 && restored.environmentPreset == WorldMap.Day &&
                    restored.entities.Find(item => item.entityId == remoteAsset).transform.positionMeters.x == -32 &&
                    restored.entities.Find(item => item.entityId == "model").assetId == imported, "Rejoin lost objects, sky or identity.");
                long memory = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
                int bytes = System.Text.Encoding.UTF8.GetByteCount(JsonUtility.ToJson(restored));
                int active = Field<WorldStage>("worldStage").ActiveTileCount;
                report.observations.Add($"Two adapters in one Player over TCP. 100m square plus two tiles, {active} active tiles, " +
                    $"{bytes} bytes JSON, {memory} allocated bytes. Joined with 181 objects, negotiated 1 of 6 imported assets. " +
                    $"{client.ReceivedWorldDeltas} deltas, 2 repaired objects, reconnected at r8 with 183 objects.");
                adapter.CreateStreet(false);
                string streetEpoch = adapter.CurrentSnapshot.documentEpoch;
                while (WaitFor(client.IsReady && client.CurrentSnapshot.documentEpoch == streetEpoch, "Street replacement")) yield return null;
                client.UpdateVisitorPose(true, new PositionMeters(-9, 0, 0));
                var feedback = new StreetPlan();
                SceneEntity pin = feedback.Place(StreetKit.Narrow, -9, 0);
                client.BuildPlan(feedback);
                while (WaitFor(client.CurrentSnapshot.revision == 1 && Find(pin.entityId) != null, "Street pin")) yield return null;
                var unsafeStreet = new StreetPlan();
                unsafeStreet.Place(StreetKit.Desk, 2, 1);
                unsafeStreet.Place(StreetKit.Stall, -9, 0);
                Require(!adapter.BuildPlan(unsafeStreet).accepted && adapter.CurrentSnapshot.revision == 1, "Host blocked a visitor");
                SceneEntity stall = adapter.CurrentSnapshot.entities.Find(e => e.assetId == StreetKit.Stall && e.transform.positionMeters.x == -11);
                adapter.AcquireEdit(stall.entityId);
                Require(adapter.Submit(EditCommandType.SetTransform, stall.entityId, Pose(-14, 6)).accepted, "Host failed to move stall");
                while (WaitFor(client.CurrentSnapshot.revision == 2, "Move stall")) yield return null;
                var close = new StreetPlan { remove = true };
                close.edits.Add(client.CurrentSnapshot.entities.Find(e => e.entityId == pin.entityId));
                client.BuildPlan(close);
                while (WaitFor(client.CurrentSnapshot.revision == 3 && Find(pin.entityId) == null, "Close remote pin")) yield return null;
                var avenue = new StreetPlan();
                avenue.Road(new PositionMeters(0, 0, 18), new PositionMeters(0, 0, 58), 6, StreetKit.Avenue, StreetKit.Tree, 5);
                Require(avenue.PrepareTiles(adapter.CurrentSnapshot) == null && adapter.BuildPlan(avenue).accepted, "Road expansion rejected");
                while (WaitFor(client.CurrentSnapshot.revision == 4, "Street delta")) yield return null;
                string group = avenue.edits[0].groupId;
                Require(client.CurrentSnapshot.entities.FindAll(e => e.groupId == group).Count == avenue.edits.Count &&
                    client.CurrentSnapshot.Tile(0, 6) != null, "Cross-partition group lost");
                Require(adapter.UndoLatest() == null, "Group undo failed");
                while (WaitFor(client.CurrentSnapshot.revision == 5, "Group undo delta")) yield return null;
                Require(client.CurrentSnapshot.Tile(0, 6) == null && !client.CurrentSnapshot.entities.Exists(e => e.groupId == group), "Partial group undo");
                report.observations.Add("TCP street session: remote pin, rejected visitor obstruction, host moved stall, remote closed pin. 40 m road plus trees and ground arrived together, then disappeared together on undo.");
                SceneEntity Remote(string asset) => client.CurrentSnapshot.entities.Find(e => e.assetId == asset);
                Require(adapter.Craft(CraftItem(Workshop.Loom), CraftAction.Skin, 0, imported).accepted, "Bind imported station");
                while (WaitFor(Remote(Workshop.Loom).craft.skin == imported, "Workshop skin")) yield return null;
                client.UpdateVisitorPose(true, new PositionMeters(-7, 0, -7));
                client.Craft(Remote(Workshop.Loom), CraftAction.Start);
                while (WaitFor(Remote(Workshop.Loom).craft.owner == client.ClientId, "Guest start")) yield return null;
                Require(!adapter.Craft(CraftItem(Workshop.Loom), CraftAction.Start).accepted, "Occupied station allowed takeover");
                Require(adapter.Craft(CraftItem(Workshop.Loom), CraftAction.Hint).accepted, "Host hint");
                while (WaitFor(Remote(Workshop.Loom).craft.hint, "Hint")) yield return null;
                for (int i = 0; i < 9; ++i)
                {
                    if (i == 4)
                    {
                        string partial = Remote(Workshop.Loom).craft.trace;
                        client.StopSession();
                        while (WaitFor(!adapter.IsConnected && string.IsNullOrEmpty(CraftItem(Workshop.Loom).craft.owner), "Release on disconnect")) yield return null;
                        client.Join("127.0.0.1", port);
                        while (WaitFor(client.IsReady && client.IsConnected, "Rejoin workshop")) yield return null;
                        Require(Remote(Workshop.Loom).craft.trace == partial && Remote(Workshop.Loom).craft.skin == imported &&
                            client.CanUseAsset(imported), "Missing partial stitches or bound model on rejoin");
                        client.UpdateVisitorPose(true, new PositionMeters(-7, 0, -7));
                        client.Craft(Remote(Workshop.Loom), CraftAction.Start);
                        while (WaitFor(Remote(Workshop.Loom).craft.owner == client.ClientId, "Guest resume")) yield return null;
                    }
                    client.Craft(Remote(Workshop.Loom), CraftAction.Stitch, Remote(Workshop.Loom).craft.NextPoint);
                    while (WaitFor(Remote(Workshop.Loom).craft.Steps == i + 1, "Stitch " + i)) yield return null;
                    Require(Workshop.Same(Remote(Workshop.Loom).craft, CraftItem(Workshop.Loom).craft), "Stitch mismatch");
                }
                client.Craft(Remote(Workshop.Loom), CraftAction.Finish);
                while (WaitFor(Remote(Workshop.Banner) != null, "Finish remote flag")) yield return null;
                string banner = Remote(Workshop.Banner).entityId;
                adapter.AcquireEdit(banner);
                Require(adapter.Submit(EditCommandType.SetTransform, banner, Pose(-4, -5)).accepted, "Move flag outside");
                while (WaitFor(Remote(Workshop.Banner).transform.positionMeters.x == -4, "Move flag")) yield return null;
                var store = SmokeStore();
                const string slot = "ca18a02d1cc84781aad299d9487f488e";
                Require(adapter.SaveCurrentWork(store, slot).Succeeded && adapter.LoadWork(store, slot).Succeeded, "Workshop reload");
                while (WaitFor(client.IsReady && client.CurrentSnapshot.documentEpoch == adapter.CurrentSnapshot.documentEpoch, "Reopen workshop")) yield return null;
                Require(Remote(Workshop.Banner).entityId == banner && Remote(Workshop.Banner).transform.positionMeters.x == -4 &&
                    Remote(Workshop.Banner).craft.trace == CraftItem(Workshop.Loom).craft.trace && Remote(Workshop.Loom).craft.skin == imported &&
                    client.CurrentSnapshot.entities.FindAll(item => item.assetId == Workshop.Banner).Count == 1, "Reloaded flag or appearance differs");
                report.observations.Add($"TCP guest stitched 4 of 9, disconnected and rejoined with negotiated skin {imported}, resumed, finished and saved one banner {banner} at (-4,-5). Both confirmed after host reload.");
                client.UpdateVisitorPose(true, new PositionMeters(7, 0, -7));
                client.Craft(Remote(Workshop.Wheel), CraftAction.Start);
                while (WaitFor(Remote(Workshop.Wheel).craft.owner == client.ClientId, "Clay guest")) yield return null;
                client.Craft(Remote(Workshop.Wheel), CraftAction.Narrow);
                while (WaitFor(Remote(Workshop.Wheel).craft.Steps == 1, "Shape clay")) yield return null;
                client.UpdateVisitorPose(true, new PositionMeters(0, 0, 15));
                while (WaitFor(string.IsNullOrEmpty(Remote(Workshop.Wheel).craft.owner), "Leave pottery")) yield return null;
                Require(adapter.Craft(CraftItem(Workshop.Wheel), CraftAction.Start).accepted &&
                    adapter.Craft(CraftItem(Workshop.Wheel), CraftAction.Finish).accepted, "Clay handoff failed");
                while (WaitFor(Remote(Workshop.Pot) != null, "Observe clay")) yield return null;
                Require(Workshop.Same(CraftItem(Workshop.Pot).craft, Remote(Workshop.Pot).craft), "Remote contour differs");
                Require(adapter.Craft(CraftItem(Workshop.Parade), CraftAction.Theme).accepted, "Festival clues");
                while (WaitFor(Remote(Workshop.Parade).craft.theme == 1, "Theme")) yield return null;
                client.Craft(Remote(Workshop.Parade), CraftAction.Start);
                while (WaitFor(Remote(Workshop.Parade).craft.owner == client.ClientId, "Festival guest")) yield return null;
                for (int gate = 0; gate < 6; gate++)
                {
                    yield return new WaitForSecondsRealtime(1f);
                    client.Craft(Remote(Workshop.Parade), CraftAction.Beat, Remote(Workshop.Parade).craft.NextPoint);
                    while (WaitFor(Remote(Workshop.Parade).craft.Steps == gate + 1, "Festival beat")) yield return null;
                    Require(Workshop.Same(CraftItem(Workshop.Parade).craft, Remote(Workshop.Parade).craft), "Remote gate differs");
                }
                client.Craft(Remote(Workshop.Parade), CraftAction.Finish);
                while (WaitFor(Remote(Workshop.Pennant) != null, "Festival complete")) yield return null;
                Require(adapter.ExtendTile(3, 1).accepted, "Extend for pennant");
                string pennant = Remote(Workshop.Pennant).entityId;
                adapter.AcquireEdit(pennant);
                Require(adapter.Submit(EditCommandType.SetTransform, pennant, Pose(30, 12)).accepted, "Move pennant");
                while (WaitFor(Remote(Workshop.Pennant).transform.positionMeters.x == 30, "Remote pennant")) yield return null;
                Require(adapter.SaveCurrentWork(store, slot).Succeeded && adapter.LoadWork(store, slot).Succeeded, "Reload three products");
                while (WaitFor(client.IsReady && client.CurrentSnapshot.documentEpoch == adapter.CurrentSnapshot.documentEpoch, "Three product rejoin")) yield return null;
                Require(Remote(Workshop.Pennant).entityId == pennant && Remote(Workshop.Pennant).transform.positionMeters.x == 30 &&
                    Remote(Workshop.Pot).craft.contour == "25664334" && Remote(Workshop.Banner).entityId == banner,
                    "Missing or changed final products");
                report.observations.Add("TCP: guest left wheel, host resumed shaped clay. Guest completed six gates to a different clue theme. Host moved pennant to tile (3,1). Both reloaded the 3 products.");
            }
            finally
            {
                client.StopSession();
                adapter.StopSession();
                Destroy(other);
            }
        }

        private static WorkStore SmokeStore()
        {
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "UserData", "SmokeWorks"));
            Require(root.StartsWith(@"D:\VR_PICO\Builds\Windows\XrViewSmoke\", StringComparison.OrdinalIgnoreCase), "Wrong isolated store path");
            return new WorkStore(root, new UnityWorkStorage(root), new UnityWorkCodec(), EditorAssetLibrary.Catalog,
                new SpaceRules(-6, 6, -6, 6, 60, EditorAssetLibrary.Catalog));
        }

        // The same stage candidate can be opened interactively, using the desk exercised by
        // the regression cameras. The synthetic rig exists only in the explicit report mode.
        private static RoomGrayboxView CreateDesktopPreview()
        {
            var root = new GameObject("Jiangnan desktop");
            root.SetActive(false);
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "Editable Cube";
            cube.transform.SetParent(root.transform, false);
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.SetParent(root.transform, false);
            ground.transform.localScale = new Vector3(1.2f, 1f, 1.2f);
            var camera = new GameObject("Main Camera").AddComponent<Camera>();
            camera.transform.SetParent(root.transform, false);
            camera.tag = "MainCamera";
            camera.nearClipPlane = .05f;
            Light light = new GameObject("PC daylight").AddComponent<Light>();
            light.transform.SetParent(root.transform, false);
            light.type = LightType.Directional;
            light.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            light.intensity = 1.2f;
            var room = root.AddComponent<GrayboxRoomAdapter>();
            var desk = root.AddComponent<RoomGrayboxView>();
            desk.Configure(cube.transform, room);
            root.SetActive(true);
            return desk;
        }

        private IEnumerator CaptureWorkstations()
        {
            CaseResult result = report.cases[report.cases.Count - 1];
            result.startedUtc = DateTime.UtcNow.ToString("o");
            RoomGrayboxView desk = null;
            if (!TryRun(() =>
            {
                view.enabled = false;
                yard.gameObject.SetActive(false);
                origin.gameObject.SetActive(false);
                desk = CreateDesktopPreview();
                adapter = desk.GetComponent<GrayboxRoomAdapter>();
                adapter.LoadCourtyardReference(false);
            })) yield break;

            yield return null;
            var displays = new[] { (1280, 720, 1f, "Library"), (1366, 768, 1.25f, "Imported"),
                (1920, 1080, 1.5f, "Properties"), (2560, 1440, 1.25f, "Work"),
                (1280, 720, 1.5f, "Connection"), (1000, 660, 1.25f, "Drawer"),
                (1366, 768, 1f, "World"), (1366, 768, 1f, "Dusk"), (1366, 768, 1f, "Changan"),
                (1366, 768, 1f, "Gate"), (1366, 768, 1f, "City"), (1366, 768, 1f, "Plan"),
                (1366, 768, 1f, "Loom"), (1366, 768, 1f, "Banner"), (1366, 768, 1f, "Clay"),
                (1366, 768, 1f, "Vessel"), (1366, 768, 1f, "Festival"), (1366, 768, 1f, "Exhibition"),
                (1366, 768, 1f, "Pennant"), (1366, 768, 1f, "Showcase"),
                (1366, 768, 1f, "Prompt"), (1000, 660, 1.5f, "PromptDrawer") };
            foreach (var display in displays)
            {
                var (width, height, scale, state) = display;
                Screen.SetResolution(width, height, false);
                if (!TryRun(() =>
                {
                    void Set(string name, object value) => typeof(RoomGrayboxView).GetField(name, PrivateInstance).SetValue(desk, value);
                    object Desk(string name, params object[] args) => typeof(RoomGrayboxView).GetMethod(name, PrivateInstance).Invoke(desk, args);
                    Set("manualUiScale", scale);
                    Set("networkPanelExpanded", state == "Connection");
                    Set("assetCategory", state == "Imported" ? AssetLibraryCategory.Imported : AssetLibraryCategory.All);
                    Set("helpExpanded", state == "Connection");
                    if (state == "World")
                    {
                        adapter.CreateOpenWorld(true);
                        adapter.ExtendTile(-3, 0);
                        adapter.ExtendTile(-3, -1);
                        adapter.ExtendTile(3, 1);
                        Set("activeTab", Enum.Parse(typeof(RoomGrayboxView).GetNestedType("DeskTab", BindingFlags.NonPublic), "Work"));
                        Set("message", "开放世界 · 全景沙盘，沿地图边缘单击扩建。");
                    }
                    if (state == "Dusk")
                    {
                        adapter.SetSky(WorldMap.Dusk);
                        Set("cameraDistance", 12f);
                        typeof(RoomGrayboxView).GetMethod("UpdateCamera", PrivateInstance).Invoke(desk, null);
                    }
                    if (state == "Changan" || state == "City")
                    {
                        if (state == "City") Desk("ExitTaskObservation");
                        adapter.CreateStreet(state == "City");
                        Desk("OpenPlanning");
                        Set("message", "选择街面观察，点击地面进入街区。右键转头，WASD 行走。");
                    }
                    if (state == "Gate") Desk("EnterStreet", new PositionMeters(0, 0, -24));
                    void Step(string asset, CraftAction action, int value = 0)
                    {
                        SceneEntity item = CraftItem(asset);
                        Desk("SubmitCraft", item, action, value, null, new PositionMeters());
                        Require(CraftItem(asset).entityVersion == item.entityVersion + 1, "PC button failed " + action);
                    }
                    if (state == "Loom")
                    {
                        adapter.CreateStreet(false);
                        Desk("OpenPlanning");
                        Desk("FocusWorkshop", CraftItem(Workshop.Loom));
                        Step(Workshop.Loom, CraftAction.Start);
                        Step(Workshop.Loom, CraftAction.Hint);
                        for (int i = 0; i < 5; ++i) Step(Workshop.Loom, CraftAction.Stitch, CraftItem(Workshop.Loom).craft.NextPoint);
                    }
                    if (state == "Banner")
                    {
                        Step(Workshop.Loom, CraftAction.Color);
                        for (int i = 5; i < 9; ++i) Step(Workshop.Loom, CraftAction.Stitch, CraftItem(Workshop.Loom).craft.NextPoint);
                        Step(Workshop.Loom, CraftAction.Finish);
                        Desk("FocusWorkshop", CraftItem(Workshop.Banner));
                    }
                    if (state == "Clay")
                    {
                        Desk("FocusWorkshop", CraftItem(Workshop.Wheel));
                        Step(Workshop.Wheel, CraftAction.Start);
                        Step(Workshop.Wheel, CraftAction.Section, -1);
                        Step(Workshop.Wheel, CraftAction.Widen);
                    }
                    if (state == "Vessel")
                    {
                        Step(Workshop.Wheel, CraftAction.Finish);
                        Desk("FocusWorkshop", CraftItem(Workshop.Pot));
                    }
                    if (state == "Festival")
                    {
                        Desk("FocusWorkshop", CraftItem(Workshop.Parade));
                        Step(Workshop.Parade, CraftAction.Start);
                        Step(Workshop.Parade, CraftAction.Beat, 0);
                    }
                    if (state == "Exhibition")
                    {
                        adapter.CreateExhibition();
                        Desk("ResetCamera");
                        Desk("OpenPlanning");
                        Set("message", "锦市灯会 · 向下滚动规划页定位三件作品。保存写入独立灯会存档。");
                    }
                    if (state == "Pennant") Desk("FocusWorkshop", CraftItem(Workshop.Pennant));
                    if (state == "Showcase") Desk("FocusWorkshop", CraftItem(Workshop.Pot));
                    if (state == "Prompt" || state == "PromptDrawer")
                    {
                        SceneEntity loom = CraftItem(Workshop.Loom);
                        const string hint = "沿青石小巷向西走到绣旗坊，选择喜欢的纹样和丝线颜色，跟随金色提示依次落针，完成后在店门口挂起绣旗。";
                        if (state == "Prompt") Desk("SubmitCraft", loom, CraftAction.Prompt, 0, hint.Substring(0, 48), new PositionMeters());
                        Require(CraftItem(Workshop.Loom).craft.prompt.Length == 48, "Long workshop prompt was lost.");
                        Desk("FocusWorkshop", CraftItem(Workshop.Loom));
                        Set("propertyScroll", new Vector2(500, state == "Prompt" ? 140 : 268));
                    }
                    if (state == "Plan")
                    {
                        adapter.CreateOpenWorld(false);
                        Set("liningAsset", StreetKit.Shop);
                        var road = (StreetPlan)Desk("PlanRoad", new PositionMeters(0, 0, -20), new PositionMeters(0, 0, 29));
                        Desk("ReviewPlan", road);
                    }
                    if (state == "Properties" || state == "Drawer")
                        typeof(RoomGrayboxView).GetMethod("Select", PrivateInstance).Invoke(desk, new object[] { adapter.CurrentSnapshot.entities[0].entityId });
                    if (state == "Work")
                    {
                        Set("activeTab", Enum.Parse(typeof(RoomGrayboxView).GetNestedType("DeskTab", BindingFlags.NonPublic), "Work"));
                        Set("confirmLoad", true);
                    }
                    if (state == "Connection") Set("message", "连接失败，请核对主持端地址与端口。诊断目录  D:\\VR_PICO\\" + new string('长', 140) + "\\记录.log");
                    if (state == "Drawer") Set("message", "已选中物件，可以复制、移动或调整方向。");
                })) break;
                for (int frame = 0; frame < 14; frame++) yield return null;
                yield return new WaitForEndOfFrame();
                if (!TryRun(() =>
                {
                    string path = Path.ChangeExtension(reportPath, null) + "-PC-" + state + ".png";
                    Texture2D capture = new Texture2D(Screen.width, Screen.height, TextureFormat.RGB24, false);
                    try
                    {
                        capture.ReadPixels(new Rect(0, 0, Screen.width, Screen.height), 0, 0, false);
                        capture.Apply(false, false);
                        File.WriteAllBytes(path, capture.EncodeToPNG());
                        report.observations.Add($"PC {state} requested {width}x{height}, rendered {Screen.width}x{Screen.height} at {scale:P0} in {Path.GetFileName(path)}");
                        Color top = capture.GetPixel((int)(24f * scale), Screen.height - (int)(25f * scale));
                        Require(top.g > top.r && top.r < 0.18f, "The PC workbench did not render its top bar: " + state);
                        if (state == "Plan") CheckDesktopStreet(desk);
                        if (state == "Prompt" || state == "PromptDrawer")
                        {
                            var scroll = (Vector2)typeof(RoomGrayboxView).GetField("propertyScroll", PrivateInstance).GetValue(desk);
                            Require(scroll.y > 0 && scroll.x < 1f, "Workshop prompt requires horizontal scrolling at " + state + ": " + scroll);
                        }
                        if (state == "Imported")
                        {
                            var visible = (List<GrayboxAssetSpec>)typeof(RoomGrayboxView).GetField("visibleAssets", PrivateInstance).GetValue(desk);
                            var cache = (AssetThumbnailCache)typeof(RoomGrayboxView).GetField("thumbnails", PrivateInstance).GetValue(desk);
                            Require(visible.Count == 6 && cache.TryGetCached(visible[0].Id, out _), "Imported PC assets or their thumbnails were missing.");
                        }
                    }
                    finally { Destroy(capture); }
                })) break;
            }
            if (report.error == null) TryRun(() =>
            {
                adapter.LoadCourtyardReference(false);
                adapter.ResetWork();
                GrayboxAssetSpec imported = null;
                foreach (GrayboxAssetSpec asset in EditorAssetLibrary.Items)
                    if (StaticModel.ValidId(asset.Id)) { imported = asset; break; }
                Require(imported != null, "The PC library is missing the staged packages.");
                typeof(RoomGrayboxView).GetMethod("BeginAssetPlacement", PrivateInstance).Invoke(desk, new object[] { imported });
                string error = (string)typeof(RoomGrayboxView).GetMethod("UpdateAssetPlacementPreview", PrivateInstance).Invoke(desk, null);
                Require(error == null, "PC import preview failed: " + error);
                typeof(RoomGrayboxView).GetMethod("CommitAssetPlacement", PrivateInstance).Invoke(desk, null);
                VerifyImportedRoundTrip(imported.Id, 0f);
            });
            result.status = report.error == null ? "PASS" : "FAIL";
            result.error = report.error;
            result.finishedUtc = DateTime.UtcNow.ToString("o");
        }

        private void CheckDesktopStreet(RoomGrayboxView desk)
        {
            object Desk(string name, params object[] args) => typeof(RoomGrayboxView).GetMethod(name, PrivateInstance).Invoke(desk, args);
            Desk("ConfirmPlan");
            SpaceDocument built = adapter.CurrentSnapshot;
            Require(built.revision == 1 && built.tiles.Count > 25 && built.entities.Count == 19, "PC plan failed");
            SceneEntity shop = built.entities.Find(e => e.assetId == StreetKit.Shop);
            var adjusted = shop.transform.Clone();
            adjusted.positionMeters.z += .25f;
            adapter.AcquireEdit(shop.entityId);
            Require(adapter.Submit(EditCommandType.SetTransform, shop.entityId, adjusted).accepted, "PC manual adjustment");
            Desk("SelectRectangle", new PositionMeters(-9, 0, -24), new PositionMeters(9, 0, 30));
            var members = (List<SceneEntity>)typeof(RoomGrayboxView).GetField("members", PrivateInstance).GetValue(desk);
            Require(members.Count == 19, "PC rectangle omitted road members");
            Desk("ReviewPlan", StreetPlan.Transform(members, default, new PositionMeters(15, 0, 0), 0, true));
            Desk("ConfirmPlan");
            Require(adapter.CurrentSnapshot.entities.Count == 38 && adapter.UndoLatest() == null && adapter.CurrentSnapshot.entities.Count == 19,
                "PC copy or group undo failed");
            string root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "UserData", "SmokeWorks"));
            var store = new WorkStore(root, new UnityWorkStorage(root), new UnityWorkCodec(), EditorAssetLibrary.Catalog,
                new SpaceRules(-6, 6, -6, 6, 60, EditorAssetLibrary.Catalog));
            const string slot = "3eef6b56d3c74962934b19d78119cbaa";
            Require(adapter.SaveCurrentWork(store, slot).Succeeded, "PC street save failed");
            adapter.ResetWork();
            Require(adapter.LoadWork(store, slot).Succeeded && Find(shop.entityId).groupId == shop.groupId &&
                Math.Abs(Find(shop.entityId).transform.positionMeters.z - adjusted.positionMeters.z) < .001f &&
                adapter.CurrentSnapshot.entities.FindAll(e => e.transform.roadLength == 7).Count == 7, "PC street group reload failed");
            report.observations.Add("PC built 49 m cross-tile road, adjusted one of twelve shops, box-selected 19, copied all, undid to 19 and reloaded the original IDs, group, lengths and adjusted pose.");
        }

        private void CheckMenuTextAndRenderEvidence()
        {
            GameObject panel = Field<GameObject>("panelObject");
            Camera camera = head.GetComponent<Camera>();
            Require(panel != null && panel.activeInHierarchy && camera != null, "The actual reachable menu or synthetic tracking camera is unavailable.");
            TextMesh pageTitle = Field<TextMesh>("menuPageText");
            TextMesh status = Field<TextMesh>("statusText");
            Dictionary<string, TextMesh> labels = Field<Dictionary<string, TextMesh>>("buttonLabels");
            Dictionary<Collider, string> buttons = Field<Dictionary<Collider, string>>("buttonByCollider");
            Renderer backing = panel.transform.Find("Menu Backing")?.GetComponent<Renderer>();
            Renderer statusPanel = panel.transform.Find("Garden Status Panel")?.GetComponent<Renderer>();
            TextMesh heading = panel.transform.Find("Garden Menu Heading")?.GetComponent<TextMesh>();
            Require(backing != null && statusPanel != null && heading != null && heading.text.Contains("咫尺江南"),
                "The garden menu heading or backing panels are missing.");

            const int width = 1280;
            const int height = 1024;
            const int menuLayer = 30;
            Transform[] menuTransforms = panel.GetComponentsInChildren<Transform>(true);
            int[] originalLayers = new int[menuTransforms.Length];
            for (int index = 0; index < menuTransforms.Length; index++) originalLayers[index] = menuTransforms[index].gameObject.layer;
            string previousMessage = view.Status;
            int previousPage = Field<int>("menuPageIndex");
            RenderTexture previousActive = RenderTexture.active;
            RenderTexture previousTarget = camera.targetTexture;
            int previousMask = camera.cullingMask;
            float previousAspect = camera.aspect;
            float previousFov = camera.fieldOfView;
            CameraClearFlags previousClearFlags = camera.clearFlags;
            Color previousBackground = camera.backgroundColor;
            RenderTexture target = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32);
            Texture2D capture = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                foreach (Transform child in menuTransforms) child.gameObject.layer = menuLayer;
                camera.cullingMask = 1 << menuLayer;
                camera.aspect = (float)width / height;
                camera.fieldOfView = 80f;
                camera.clearFlags = CameraClearFlags.SolidColor;
                camera.backgroundColor = new Color(0.025f, 0.035f, 0.04f, 1f);
                camera.targetTexture = target;

                SetField("message", "透窗遮挡：塔被窗洞边框挡住，请调整观察位姿。");
                Call("RefreshStatusText");
                Require(status.text.Contains("透窗遮挡") && status.text.Contains("窗洞边框"),
                    "The task status lost its actionable geometric explanation.");
                for (int pageIndex = 0; pageIndex < 9; pageIndex++)
                {
                    Call("SetMenuPage", pageIndex);
                    camera.Render();
                    Require(pageTitle.text.StartsWith("PICO " + (pageIndex + 1) + "/9 · ", StringComparison.Ordinal),
                        "The menu title does not identify its active page.");
                    CheckTextPanelGeometry(panel.transform, camera, backing, statusPanel, heading, pageTitle, status, buttons, labels,
                        Field<TextMesh>("libraryPageText"));
                    if (pageIndex != 0) continue;
                    RenderTexture.active = target;
                    capture.ReadPixels(new Rect(0f, 0f, width, height), 0, 0, false);
                    capture.Apply(false, false);
                    SaveMenuPreview(capture);
                    Color32[] pixels = capture.GetPixels32();
                    foreach (Color32 pixel in pixels)
                        Require(pixel.r < 245 || pixel.g > 25 || pixel.b < 245, "An unsupported shader rendered pink in the menu preview.");
                    Collider placementButton = null;
                    foreach (KeyValuePair<Collider, string> entry in buttons)
                        if (entry.Value == "placement") placementButton = entry.Key;
                    Require(placementButton != null, "The placement label has no actual menu button surface.");
                    Color32 backingPixel = ReadFacePixel(backing, camera, pixels, width, height);
                    Color32 buttonPixel = ReadFacePixel(placementButton.GetComponent<Renderer>(), camera, pixels, width, height);
                    Require(ColorDistance(backingPixel, pixels[0]) > 12 && ColorDistance(buttonPixel, backingPixel) > 12,
                        "The backing and placement button are not distinguishable in the tracking-camera render.");
                    foreach (TextMesh text in new[] { heading, pageTitle, labels["placement"], status })
                        RequireBrightTextPixels(text, camera, pixels, width, height);
                }

                SetField("message", "连接失败：请确认 PC 已主持。" + new string('W', 200));
                Call("RefreshStatusText");
                camera.Render();
                string[] lines = status.text.Split('\n');
                Require(lines.Length == 6 && lines[0].Contains("连接失败") && lines[1].EndsWith("…", StringComparison.Ordinal) &&
                    lines[2].StartsWith("1:15 沙盘", StringComparison.Ordinal) && lines[3].Contains("未选对象") &&
                    lines[4].Contains("任务") && lines[5].Contains(Field<string>("pcHostAddress") + ":" + Field<string>("pcHostPort")),
                    "A long connection hint did not truncate in two lines or replaced persistent menu state.");
                CheckTextPanelGeometry(panel.transform, camera, backing, statusPanel, heading, pageTitle, status, buttons, labels,
                    Field<TextMesh>("libraryPageText"));
                report.observations.Add("The synthetic tracking camera rendered nine pages. The model library fits five scrolling rows. A long connection hint preserves the connection, occupancy, task and host endpoint rows.");
            }
            finally
            {
                camera.targetTexture = previousTarget;
                camera.cullingMask = previousMask;
                camera.aspect = previousAspect;
                camera.fieldOfView = previousFov;
                camera.clearFlags = previousClearFlags;
                camera.backgroundColor = previousBackground;
                RenderTexture.active = previousActive;
                target.Release();
                Destroy(target);
                Destroy(capture);
                for (int index = 0; index < menuTransforms.Length; index++)
                    if (menuTransforms[index] != null) menuTransforms[index].gameObject.layer = originalLayers[index];
                SetField("message", previousMessage);
                Call("SetMenuPage", previousPage);
                Call("RefreshStatusText");
            }
        }

        private static void CheckTextPanelGeometry(Transform panel, Camera camera, Renderer backing, Renderer statusPanel, TextMesh heading,
            TextMesh pageTitle, TextMesh status, Dictionary<Collider, string> buttons, Dictionary<string, TextMesh> labels,
            TextMesh libraryPageText)
        {
            Bounds backingBounds = TransformBounds(backing, panel.InverseTransformPoint);
            Bounds statusPanelBounds = TransformBounds(statusPanel, panel.InverseTransformPoint);
            List<Rect> disjointRegions = new List<Rect> { FaceRect(statusPanelBounds) };
            foreach (TextMesh text in new[] { heading, pageTitle })
            {
                Bounds bounds = RequireTextOnFace(panel, camera, text, backingBounds);
                AddDisjointRegion(disjointRegions, FaceRect(bounds), text.name);
            }
            if (libraryPageText.gameObject.activeInHierarchy)
            {
                Bounds bounds = RequireTextOnFace(panel, camera, libraryPageText, backingBounds);
                AddDisjointRegion(disjointRegions, FaceRect(bounds), libraryPageText.name);
            }
            RequireStatusTextWithinLimits(status.text);
            RequireTextOnFace(panel, camera, status, statusPanelBounds);
            foreach (KeyValuePair<Collider, string> entry in buttons)
            {
                if (!entry.Key.gameObject.activeInHierarchy) continue;
                if (entry.Value == "menu_drag") continue;
                Bounds bounds = TransformBounds(entry.Key.GetComponent<Renderer>(), panel.InverseTransformPoint);
                RequireTextOnFace(panel, camera, labels[entry.Value], bounds);
                AddDisjointRegion(disjointRegions, FaceRect(bounds), entry.Value);
            }
        }

        private static void AddDisjointRegion(List<Rect> regions, Rect region, string label)
        {
            foreach (Rect other in regions) Require(!region.Overlaps(other), "Menu layout overlaps another row or control: " + label);
            regions.Add(region);
        }

        private static Bounds RequireTextOnFace(Transform panel, Camera camera, TextMesh text, Bounds face)
        {
            Renderer renderer = text.GetComponent<Renderer>();
            Require(renderer != null && text.gameObject.activeInHierarchy, "Menu text is inactive: " + text.name);
            Bounds local = renderer.localBounds;
            Require(local.size.x > 0f && local.size.y > 0f, "No rendered glyph bounds for " + text.name);
            Vector3 nearLeft = camera.WorldToViewportPoint(text.transform.TransformPoint(local.center - Vector3.right * local.extents.x));
            Vector3 nearRight = camera.WorldToViewportPoint(text.transform.TransformPoint(local.center + Vector3.right * local.extents.x));
            Require(nearRight.x > nearLeft.x && nearLeft.z > camera.nearClipPlane && nearRight.z > camera.nearClipPlane,
                "Text is horizontally mirrored or outside the forward tracking view: " + text.name);
            Bounds actual = TransformBounds(renderer, panel.InverseTransformPoint);
            const float tolerance = 0.003f;
            Require(actual.min.x >= face.min.x - tolerance && actual.max.x <= face.max.x + tolerance &&
                actual.min.y >= face.min.y - tolerance && actual.max.y <= face.max.y + tolerance && actual.max.z < face.min.z,
                "Text does not fit in front of its face: " + text.name + " glyph bounds " + actual + ", face " + face);
            return actual;
        }

        private static Bounds TransformBounds(Renderer renderer, Func<Vector3, Vector3> project)
        {
            Bounds local = renderer.localBounds;
            Bounds result = new Bounds(project(renderer.transform.TransformPoint(local.min)), Vector3.zero);
            for (int cornerIndex = 1; cornerIndex < 8; cornerIndex++)
            {
                Vector3 corner = local.center + Vector3.Scale(local.extents, new Vector3(
                    (cornerIndex & 1) == 0 ? -1f : 1f, (cornerIndex & 2) == 0 ? -1f : 1f, (cornerIndex & 4) == 0 ? -1f : 1f));
                result.Encapsulate(project(renderer.transform.TransformPoint(corner)));
            }
            return result;
        }

        private static Rect FaceRect(Bounds bounds)
        {
            return Rect.MinMaxRect(bounds.min.x, bounds.min.y, bounds.max.x, bounds.max.y);
        }

        private static void RequireStatusTextWithinLimits(string value)
        {
            string[] lines = value.Split('\n');
            Require(lines.Length <= 6, "Status text exceeds its six-line display limit.");
            foreach (string line in lines)
            {
                int units = 0;
                TextElementEnumerator elements = StringInfo.GetTextElementEnumerator(line);
                while (elements.MoveNext())
                {
                    string element = (string)elements.Current;
                    units += element.Length > 1 || element[0] > 0xff ? 2 : 1;
                }
                Require(units <= 44, "A status line exceeds its 44 display-unit width limit.");
            }
        }

        private void SaveMenuPreview(Texture2D capture)
        {
            string directory = Path.GetDirectoryName(reportPath);
            string previewPath = Path.Combine(directory, Path.GetFileNameWithoutExtension(reportPath) + "-MenuText.png");
            Directory.CreateDirectory(directory);
            byte[] png = GardenPresentationAudit.EncodePngWithinLimit(capture);
            using (FileStream stream = new FileStream(previewPath, FileMode.CreateNew, FileAccess.Write)) stream.Write(png, 0, png.Length);
            using (System.Security.Cryptography.SHA256 digest = System.Security.Cryptography.SHA256.Create())
                report.menuPreviewSha256 = BitConverter.ToString(digest.ComputeHash(png)).Replace("-", "");
            report.menuPreviewPng = previewPath;
        }

        private static void RequireBrightTextPixels(TextMesh text, Camera camera, Color32[] pixels, int width, int height)
        {
            Bounds region = TransformBounds(text.GetComponent<Renderer>(), point => camera.WorldToViewportPoint(point));
            Require(region.min.x >= 0f && region.max.x <= 1f && region.min.y >= 0f && region.max.y <= 1f,
                "Menu text is clipped by the synthetic camera viewport: " + text.name);
            int minX = Mathf.Max(0, Mathf.FloorToInt(region.min.x * width) - 1);
            int maxX = Mathf.Min(width - 1, Mathf.CeilToInt(region.max.x * width) + 1);
            int minY = Mathf.Max(0, Mathf.FloorToInt(region.min.y * height) - 1);
            int maxY = Mathf.Min(height - 1, Mathf.CeilToInt(region.max.y * height) + 1);
            int count = 0;
            for (int row = minY; row <= maxY; row++)
            for (int column = minX; column <= maxX; column++)
            {
                Color32 pixel = pixels[row * width + column];
                if (pixel.r > 170 && pixel.g > 170 && pixel.b > 170) count++;
            }
            Require(count >= 8, "No bright glyph pixels in the actual tracking-camera render for " + text.name);
        }

        private static Color32 ReadFacePixel(Renderer visual, Camera camera, Color32[] pixels, int width, int height)
        {
            Bounds local = visual.localBounds;
            Vector3 corner = new Vector3(local.center.x + local.extents.x * 0.86f, local.center.y + local.extents.y * 0.86f, local.min.z);
            Vector3 viewport = camera.WorldToViewportPoint(visual.transform.TransformPoint(corner));
            Require(viewport.x > 0f && viewport.x < 1f && viewport.y > 0f && viewport.y < 1f, "A visible menu surface is clipped: " + visual.name);
            return pixels[Mathf.FloorToInt(viewport.y * height) * width + Mathf.FloorToInt(viewport.x * width)];
        }

        private static int ColorDistance(Color32 first, Color32 second)
        {
            return Math.Abs(first.r - second.r) + Math.Abs(first.g - second.g) + Math.Abs(first.b - second.b);
        }

        private void CheckVisibleButtonGeometry(Transform panel, float backingNear, string expectedPageAction)
        {
            Dictionary<Collider, string> buttons = Field<Dictionary<Collider, string>>("buttonByCollider");
            Dictionary<string, TextMesh> labels = Field<Dictionary<string, TextMesh>>("buttonLabels");
            Dictionary<string, GameObject> menuButtons = Field<Dictionary<string, GameObject>>("menuButtons");
            TextMesh heading = panel.Find("Garden Menu Heading").GetComponent<TextMesh>();
            int activeCount = 0;
            bool expectedActive = false;
            foreach (KeyValuePair<Collider, string> button in buttons)
            {
                TextMesh label = button.Value == "menu_drag" ? heading : labels[button.Value];
                bool active = button.Key.gameObject.activeInHierarchy;
                Require(label.gameObject.activeInHierarchy == active, "Menu label and collider visibility diverged: " + button.Value);
                if (!active) continue;
                activeCount++;
                expectedActive |= button.Value == expectedPageAction;
                float buttonNear = MeshNearDepth(panel, button.Key.transform);
                Require(button.Key.enabled && buttonNear < backingNear && !string.IsNullOrEmpty(label.text) &&
                    panel.InverseTransformPoint(label.transform.position).z < buttonNear, "Menu button or label lies behind an opaque surface: " + button.Value);
            }
            int visibleRows = 0;
            for (int row = 0; row < 5; row++)
                if (menuButtons["library_item_" + row].activeInHierarchy) visibleRows++;
            int pageIndex = Field<int>("menuPageIndex");
            int pageButtonCount = pageIndex == 4 ? 6 + visibleRows : pageIndex == 0 ? 10 : 12;
            // The keypad replaces the four navigation buttons as well as the current page.
            int expectedCount = Field<string>("pendingHostEntry") == null ? pageButtonCount + 5 : 15 + 1;
            List<string> activeActions = new List<string>();
            foreach (KeyValuePair<Collider, string> button in buttons)
                if (button.Key.gameObject.activeInHierarchy) activeActions.Add(button.Value);
            Require(activeCount == expectedCount && expectedActive,
                "Menu page " + pageIndex + " exposes " + activeCount + " controls, expected " + expectedCount +
                "; expected action " + expectedPageAction + " active=" + expectedActive +
                "; active actions=" + string.Join(", ", activeActions) + ".");
        }

        private Collider FindMenuCollider(string action)
        {
            foreach (KeyValuePair<Collider, string> button in Field<Dictionary<Collider, string>>("buttonByCollider"))
                if (button.Value == action) return button.Key;
            return null;
        }

        private Ray RayAtMenuButton(string action)
        {
            Collider target = FindMenuCollider(action);
            Require(target != null && target.gameObject.activeInHierarchy, "The requested menu ray target is not active: " + action);
            return new Ray(target.transform.TransformPoint(Vector3.back * 2f), target.transform.forward);
        }

        private void PressMenuButton(string action)
        {
            Collider target = FindMenuCollider(action);
            Ray ray = RayAtMenuButton(action);
            Physics.SyncTransforms();
            Require(Physics.Raycast(ray, out RaycastHit hit, 0.09f, ~0, QueryTriggerInteraction.Collide) && hit.collider == target,
                "The real menu ray was intercepted before reaching its active button: " + action);
            Call("RefreshInputSuppression");
            double now = Time.unscaledTimeAsDouble;
            Call("ProcessRightRay", ray, true, 0f, now);
            Call("ProcessRightRay", ray, false, 0f, now + 0.1d);
        }

        private void CheckCommandAcknowledgements()
        {
            string existing = CreateCube(2f, 1f);
            Call("SelectEntity", existing);
            Call("ProcessCommandReplies");
            Require(view.Status.Contains("权威确认"), "An accepted local command was not acknowledged in view status.");
            string rejectedId = Guid.NewGuid().ToString("N");
            Call("SelectEntity", rejectedId);
            long beforeRevision = adapter.CurrentSnapshot.revision;
            CommandResult rejected = adapter.Submit(EditCommandType.Create, rejectedId, Pose(20f, 1f), GrayboxRoomAdapter.CubeAssetId);
            Require(rejected != null && !rejected.accepted && !string.IsNullOrEmpty(rejected.reason), "The out-of-bounds fixture did not produce an actual rejected authority command.");
            Call("ProcessCommandReplies");
            Require(Field<string>("selectedEntityId") == null && view.Status.Contains(rejected.reason) &&
                adapter.CurrentSnapshot.revision == beforeRevision && adapter.CurrentSnapshot.entities.Count == 1,
                "A rejected create left phantom selection, obscured its reason or changed committed state.");
        }

        private void CheckRemoteOccupancyAndPreview()
        {
            string entityId = CreateCube(2f, 1f);
            Call("SelectEntity", entityId);
            Field<Dictionary<string, string>>("leaseOwners").Clear();
            SetAdapterClientId("vr-synthetic-client");
            try
            {
                SpaceDocument snapshot = adapter.CurrentSnapshot;
                RoomWireMessage acquire = new RoomWireMessage
                {
                    kind = RoomMessageKind.LeaseResult,
                    leaseAction = RoomMessageKind.AcquireEdit,
                    documentEpoch = snapshot.documentEpoch,
                    entityId = entityId,
                    clientId = "pc",
                    sourceClientId = "pc",
                    accepted = true
                };
                Call("OnRoomMessage", acquire);
                Call("ProcessRoomFeedbackMessages");
                Call("RefreshStatusText");
                Require(Field<Dictionary<string, string>>("leaseOwners").TryGetValue(entityId, out string owner) && owner == "pc" &&
                    Field<TextMesh>("statusText").text.Contains("PC 编辑中"),
                    "A remote PC acquire message did not update the visible selected-object occupancy.");

                RoomWireMessage preview = new RoomWireMessage
                {
                    kind = RoomMessageKind.PreviewTransform,
                    documentEpoch = snapshot.documentEpoch,
                    entityId = entityId,
                    clientId = "pc",
                    sourceClientId = "pc",
                    transform = Pose(4f, 2f)
                };
                Call("OnRoomMessage", preview);
                Call("ProcessRoomFeedbackMessages");
                Call("RefreshRemotePreviewViews");
                Call("RefreshStatusText");
                Dictionary<string, GameObject> previews = Field<Dictionary<string, GameObject>>("remotePreviewObjects");
                Require(previews.TryGetValue(entityId, out GameObject remoteGhost) && remoteGhost.activeSelf &&
                    Vector3.Distance(remoteGhost.transform.position, yard.TransformPoint(new Vector3(4f, 0f, 2f))) < 0.0001f,
                    "The remote host preview did not appear at its garden-coordinate position.");
                foreach (Collider collider in remoteGhost.GetComponentsInChildren<Collider>(true))
                    Require(!collider.enabled, "A remote provisional preview can intercept formal editing rays.");
                Require(Field<TextMesh>("statusText").text.Contains("远端拖动预览"),
                    "Remote provisional preview status was not presented.");

                Dictionary<string, double> receivedAt = Field<Dictionary<string, double>>("remotePreviewReceivedAt");
                receivedAt[entityId] = Time.unscaledTimeAsDouble - 1d;
                Call("ExpireRemotePreviews");
                Call("RefreshRemotePreviewViews");
                Require(!Field<Dictionary<string, RoomWireMessage>>("remotePreviews").ContainsKey(entityId) && !previews.ContainsKey(entityId),
                    "A stale remote provisional preview did not expire with its visual object.");

                Call("OnRoomMessage", preview);
                Call("ProcessRoomFeedbackMessages");
                Call("RefreshRemotePreviewViews");
                RoomWireMessage committed = new RoomWireMessage
                {
                    kind = RoomMessageKind.CommandResult,
                    documentEpoch = snapshot.documentEpoch,
                    entityId = entityId,
                    clientId = "pc",
                    sourceClientId = "pc",
                    authorClientId = "pc",
                    commandType = EditCommandType.SetTransform,
                    accepted = true
                };
                Call("OnRoomMessage", committed);
                Call("ProcessRoomFeedbackMessages");
                Require(!Field<Dictionary<string, RoomWireMessage>>("remotePreviews").ContainsKey(entityId) && !previews.ContainsKey(entityId),
                    "A committed remote transform left its transient preview visible.");

                RoomWireMessage release = acquire.Clone();
                release.leaseAction = RoomMessageKind.ReleaseEdit;
                release.accepted = true;
                Call("OnRoomMessage", release);
                Call("ProcessRoomFeedbackMessages");
                Call("RefreshStatusText");
                Require(!Field<Dictionary<string, string>>("leaseOwners").ContainsKey(entityId) &&
                    Field<TextMesh>("statusText").text.Contains("对象空闲"),
                    "Remote ReleaseEdit did not clear the occupancy owner and selection status.");
                Call("ClearRemoteRoomState");
                Require(Field<Dictionary<string, string>>("leaseOwners").Count == 0 && previews.Count == 0,
                    "Disconnect reset left remote occupancy or preview state.");
                report.observations.Add("Synthetic PC LeaseResult/PreviewTransform/commit/release notifications updated the XR occupancy label and collider-free blue preview; expiry, commit and disconnect cleared transient view state. No network connection or peer was used.");
            }
            finally
            {
                Call("ClearRemoteRoomState");
                SetAdapterClientId("pc");
            }
        }

        private void CheckMiniatureRepositionAndRoundTrip()
        {
            string entityId = CreateCube(2f, 1f);
            string document = JsonUtility.ToJson(adapter.CurrentSnapshot);
            Vector3 previousHeadPosition = head.localPosition;
            Quaternion previousHeadRotation = head.localRotation;
            Vector3 originPosition = origin.position;
            Quaternion originRotation = origin.rotation;
            Vector3 originalYardPosition = yard.position;
            Quaternion originalYardRotation = yard.rotation;
            try
            {
                head.localPosition = new Vector3(0.12f, 1.13f, -0.05f);
                head.localRotation = Quaternion.Euler(16f, 10f, 0f);
                Call("SetMenuPage", 1);
                PressMenuButton("mini_recall");
                Vector3 forward = Vector3.ProjectOnPlane(head.forward, Vector3.up).normalized;
                Vector3 right = Vector3.Cross(Vector3.up, forward);
                Vector3 recalled = head.position + forward * 0.75f - Vector3.up * 0.45f;
                Require(Near(yard.position, recalled), "Recalling the miniature did not align it to the current seated head pose.");
                Quaternion recalledRotation = yard.rotation;
                PressMenuButton("mini_right");
                PressMenuButton("mini_forward");
                PressMenuButton("mini_up");
                PressMenuButton("mini_rotate_right");
                Vector3 editedYardPosition = recalled + 0.1f * (right + forward + Vector3.up);
                Quaternion editedYardRotation = Quaternion.Euler(0f, 15f, 0f) * recalledRotation;
                Require(Near(yard.position, editedYardPosition) && Quaternion.Angle(yard.rotation, editedYardRotation) < 0.001f &&
                    Near(yard.lossyScale, Vector3.one * GardenSpaceMapper.MiniatureScale) && Near(origin.lossyScale, Vector3.one) &&
                    Near(origin.position, originPosition) && Quaternion.Angle(origin.rotation, originRotation) < 0.001f,
                    "Repositioning moved/scaled the actual tracker or applied the wrong miniature offset/yaw.");
                Transform formal = EntityView(entityId).transform;
                Vector3 gardenPoint = new Vector3(2f, 0f, 1f);
                Require(Near(formal.localPosition, gardenPoint) && Near(formal.position, yard.TransformPoint(gardenPoint)),
                    "Changing the yard root changed the committed entity's garden-local transform or left its visual behind.");
                PositionMeters measured = (PositionMeters)Call("ToGardenMeters", formal.position);
                Require(Near(new Vector3(measured.x, measured.y, measured.z), gardenPoint), "Moved/rotated miniature no longer maps to authoritative garden meters.");
                SelectEntryPoint(0f, -2f);
                PressMenuButton("view_toggle");
                Require(Field<bool>("fullScaleMode") && Near(yard.lossyScale, Vector3.one) && Near(origin.lossyScale, Vector3.one),
                    "A moved miniature failed to enter 1:1 with normal tracking scale.");
                Call("InvokePanelAction", "mini_up");
                Require(Near(yard.position, Vector3.zero), "A miniature action moved the full-scale garden.");
                Call("InvokePanelAction", "view_toggle");
                Require(!Field<bool>("fullScaleMode") && Near(yard.position, editedYardPosition) &&
                    Quaternion.Angle(yard.rotation, editedYardRotation) < 0.001f && Near(yard.lossyScale, Vector3.one * GardenSpaceMapper.MiniatureScale) &&
                    Near(origin.position, originPosition) && Quaternion.Angle(origin.rotation, originRotation) < 0.001f &&
                    JsonUtility.ToJson(adapter.CurrentSnapshot) == document, "WIM return lost the adjusted miniature pose, moved the original origin, or changed garden data.");
                PressMenuButton("mini_down");
                Require(Near(yard.position, editedYardPosition - Vector3.up * 0.1f), "The seat-height lowering button did not lower the actual miniature by 10cm.");
                PressMenuButton("mini_recall");
                Require(Near(yard.position, recalled) && Quaternion.Angle(yard.rotation, recalledRotation) < 0.001f &&
                    JsonUtility.ToJson(adapter.CurrentSnapshot) == document, "Recalling the adjusted miniature changed committed data or failed to restore its reachable pose.");
                report.observations.Add("Actual ray/menu input moved the yard root laterally, forward, vertically and 15 degrees about world up; a known entity remained at garden (2,0,1), WIM returned to the moved miniature, and seated head recall used eye height without changing XR Origin scale or serialized state.");
            }
            finally
            {
                if (Field<bool>("fullScaleMode")) Call("ReturnToMiniature");
                yard.SetPositionAndRotation(originalYardPosition, originalYardRotation);
                Call("RememberMiniaturePose");
                head.localPosition = previousHeadPosition;
                head.localRotation = previousHeadRotation;
                Call("SetMenuPage", 0);
            }
        }

        private void CheckSnapControls()
        {
            string entityId = CreateCube(2f, 1f);
            Call("SelectEntity", entityId);
            Ray floorRay = new Ray(yard.TransformPoint(new Vector3(3.13f, 5f, 2.12f)), -yard.up);
            object[] placementInputs = { floorRay, null, null };
            Require(ReadSyntheticPlacementFromYard(placementInputs) && placementInputs[1] is EntityTransform snapped &&
                Math.Abs(snapped.positionMeters.x - 3.25f) < 0.001f && Math.Abs(snapped.positionMeters.z - 2f) < 0.001f,
                "Grid-on preview did not use the quarter-meter garden grid.");
            try
            {
                Call("SetMenuPage", 1);
                PressMenuButton("grid_snap");
                PressMenuButton("angle_snap");
                Require(!Field<bool>("gridSnapping") && !Field<bool>("angleSnapping"), "The snap controls did not toggle their own mode.");
                Require(ReadSyntheticPlacementFromYard(placementInputs) && placementInputs[1] is EntityTransform continuous &&
                    Math.Abs(continuous.positionMeters.x - 3.13f) < 0.001f && Math.Abs(continuous.positionMeters.z - 2.12f) < 0.001f,
                    "Grid-off actual floor ray still yielded rounded coordinates.");
                PressMenuButton("page_prev");
                PressMenuButton("rotate");
                Call("ProcessLeaseReply");
                Require(Math.Abs(Find(entityId).transform.yawDegrees - 5f) < 0.001f, "Angle-off rotation did not commit a fine adjustment.");
                PressMenuButton("page_next");
                PressMenuButton("angle_snap");
                PressMenuButton("page_prev");
                PressMenuButton("rotate");
                Call("ProcessLeaseReply");
                Require(Math.Abs(Find(entityId).transform.yawDegrees - 30f) < 0.001f &&
                    Quaternion.Angle(EntityView(entityId).transform.localRotation, Quaternion.Euler(0f, 30f, 0f)) < 0.001f,
                    "Angle-on rotation did not align the committed transform and actual entity view with the 30-degree grid.");
                report.observations.Add("An actual floor hit at garden (3.13,0,2.12) produced (3.25,0,2) with grid enabled and kept its coordinates with grid disabled. Angle fine adjustment confirmed 5 degrees before the re-enabled snap aligned the view and document to 30 degrees.");
            }
            finally
            {
                if (!Field<bool>("gridSnapping")) Call("InvokePanelAction", "grid_snap");
                if (!Field<bool>("angleSnapping")) Call("InvokePanelAction", "angle_snap");
                Call("SetMenuPage", 0);
            }
        }

        private void CheckEntityListSelection()
        {
            string cube = CreateCube(2f, 1f);
            string stone = adapter.Create("builtin.yard.stepping-stone", Pose(-2f, -1f));
            long revision = adapter.CurrentSnapshot.revision;
            Call("SetMenuPage", 4);
            PressMenuButton("library_item_0");
            Require(Field<bool>("placementMode"), "The list-selection fixture did not start an uncommitted placement.");
            PressMenuButton("menu_unfold");
            PressMenuButton("model_library");
            PressMenuButton("select_prev");
            Require(Field<string>("selectedEntityId") == stone && !Field<bool>("placementMode") &&
                EntityView(stone).GetComponent<BoxCollider>().bounds.size.y < 0.01f && view.Status.Contains("2/2") &&
                Field<object>("pendingEdit").ToString() == "None", "Previous list selection did not select the thin stepping stone or improperly acquired a lease.");
            PressMenuButton("select_next");
            Require(Field<string>("selectedEntityId") == cube && view.Status.Contains("1/2"), "Next list selection did not wrap to the first entity.");
            PressMenuButton("select_next");
            Require(Field<string>("selectedEntityId") == stone && adapter.CurrentSnapshot.revision == revision,
                "Cycling the list did not select the thin collider independently of a yard ray, or changed authoritative revision.");
        }

        private void CheckHostEntryRecovery()
        {
            FieldInfo readiness = typeof(GrayboxRoomAdapter).GetField("ready", PrivateInstance);
            Require(readiness != null, "The adapter readiness field is unavailable to the synthetic disconnected fixture.");
            bool previousReady = adapter.IsReady;
            string originalAddress = Field<string>("pcHostAddress");
            string originalPort = Field<string>("pcHostPort");
            long revision = adapter.CurrentSnapshot.revision;
            Call("SetMenuPage", 4);
            PressMenuButton("library_item_0");
            Require(Field<bool>("placementMode"), "The disconnect fixture did not begin a placement.");
            readiness.SetValue(adapter, false);
            try
            {
                PressMenuButton("menu_unfold");
                PressMenuButton("page_prev");
                PressMenuButton("page_prev");
                Require(Field<int>("menuPageIndex") == 2 && !Field<bool>("placementMode"),
                    "Disconnected recovery did not reach the connection page or retained an uncommitted preview.");
                PressMenuButton("host_port");
                Transform panel = Field<GameObject>("panelObject").transform;
                CheckVisibleButtonGeometry(panel, MeshNearDepth(panel, panel.Find("Menu Backing")), "host_key_confirm");
                EnterHostKeypadText("0");
                PressMenuButton("host_key_confirm");
                Require(Field<string>("pendingHostEntry") == "0" && Field<string>("pcHostPort") == originalPort && view.Status.Contains("1–65535"),
                    "The numeric keypad silently accepted an invalid port or changed the old value.");
                EnterHostKeypadText("65535");
                PressMenuButton("host_key_confirm");
                Require(Field<string>("pendingHostEntry") == null && Field<string>("pcHostPort") == "65535", "The valid upper-bound port was not committed.");
                PressMenuButton("host_port");
                EnterHostKeypadText("50000");
                PressMenuButton("host_key_back");
                PressMenuButton("host_key_1");
                Require(Field<string>("pendingHostEntry") == "50001", "The keypad is not directly editable by backspace and digit keys.");
                PressMenuButton("host_key_cancel");
                Require(Field<string>("pcHostPort") == "65535", "Cancel overwrote the confirmed port.");
                PressMenuButton("host_address");
                EnterHostKeypadText("192.168.2.20");
                PressMenuButton("host_key_confirm");
                Require(Field<string>("pcHostAddress") == "192.168.2.20" && Field<string>("pendingHostEntry") == null &&
                    Field<int>("menuPageIndex") == 2 && !adapter.IsReady && adapter.CurrentSnapshot.revision == revision,
                    "Unready connection recovery did not commit the entered IPv4 independently of a room or altered formal data.");
                report.observations.Add("While the synthetic adapter was unready, actual menu rays reached a 15-target numeric keypad, rejected port zero, accepted port 65535, preserved it on cancel, and saved a dotted IPv4 address without contacting a host.");
            }
            finally
            {
                readiness.SetValue(adapter, previousReady);
                if (Field<string>("pendingHostEntry") != null) Call("InvokePanelAction", "host_key_cancel");
                Call("ApplyHostEntry", originalAddress, false);
                Call("ApplyHostEntry", originalPort, true);
                Call("SetMenuPage", 0);
            }
        }

        private void EnterHostKeypadText(string value)
        {
            PressMenuButton("host_key_clear");
            foreach (char digit in value) PressMenuButton("host_key_" + digit);
        }

        private void CheckLocalAuthorityChallengeResult()
        {
            Vector3 originalHeadPosition = head.localPosition;
            Quaternion originalHeadRotation = head.localRotation;
            try
            {
                adapter.LoadCourtyardReference(false);
                PrepareChallengeObservation();
                string stable = JsonUtility.ToJson(adapter.CurrentSnapshot);
                PressMenuButton("challenge");
                ThroughWindowChallengeState state = Field<ThroughWindowChallengeState>("challengeState");
                Require(state.CurrentResult?.Kind == ThroughWindowResultKind.Visible && state.CurrentResult.VisibleSampleCount == 9 &&
                    state.ResultEpoch == adapter.CurrentSnapshot.documentEpoch && state.ResultRevision == adapter.CurrentSnapshot.revision &&
                    Math.Abs(state.ResultObserverMeters.y - 1.6f) < 0.001f && !state.IsHistorical &&
                    view.Status.Contains("本机检查") && JsonUtility.ToJson(adapter.CurrentSnapshot) == stable,
                    "The offline PICO menu did not display the local authority's current 9/9 result without mutating the document.");
                head.position += Vector3.right * 0.04f;
                Call("UpdateChallengeObserver");
                Require(state.IsHistorical && view.Status.Contains("先前"), "Moving the observer left an unqualified current pass.");
                Call("ReturnToMiniature");

                int port = int.Parse(Argument("--xr-view-port") ?? "47927");
                adapter.Host(port);
                adapter.LoadCourtyardReference(true);
                PrepareChallengeObservation();
                PressMenuButton("challenge");
                string rockId = JiangnanCourtyardTemplate.BlockedRockEntityId;
                Require(state.CurrentResult?.Kind == ThroughWindowResultKind.Occluded && state.CurrentResult.VisibleSampleCount == 6 &&
                    state.CurrentResult.MainOccluderEntityId == rockId && !state.IsHistorical && view.Status.Contains("景石"),
                    "The hosted authority did not name the committed blocker in its 6/9 result.");
                adapter.AcquireEdit(rockId);
                SceneEntity rock = Find(rockId);
                EntityTransform moved = rock.transform.Clone();
                moved.positionMeters.x = 2f;
                Require(adapter.Submit(EditCommandType.SetTransform, rockId, moved, rock.assetId).accepted && state.IsHistorical,
                    "A formal host edit did not invalidate the older result while preserving its revision.");
                PressMenuButton("challenge");
                Require(state.CurrentResult?.Kind == ThroughWindowResultKind.Visible && state.ResultRevision == 1 && !state.IsHistorical,
                    "The revised host layout did not yield a current pass.");

                RoomChallengeObservation observation = new RoomChallengeObservation
                {
                    positionMeters = new PositionMeters(0.12345679f, 1.6054321f, -0.15386254f),
                    yawDegrees = 1.2345679f, pitchUpDegrees = -0.23456789f
                };
                string requestId = adapter.RequestChallenge(observation);
                RoomWireMessage reply = adapter.TakeChallengeReply(requestId);
                Require(reply != null, "The local host did not complete the bounded challenge reply slot.");
                RoomWireMessage request = reply.Clone();
                request.kind = RoomMessageKind.ChallengeRequest;
                request.clientId = "pc";
                request.challengeObservation = observation;
                RoomWireMessage decoded = JsonUtility.FromJson<RoomWireMessage>(JsonUtility.ToJson(reply));
                Require(decoded.IsChallengeReplyTo(request) && decoded.challengeOutcome != null && adapter.TakeChallengeReply(requestId) == null,
                    "Unity JSON did not preserve exactly correlated typed reply/pose or replayed a consumed result.");

                PressMenuButton("challenge_reset");
                Require(state.CurrentResult == null && state.ResultRevision == -1, "The task reset did not clear the recorded outcome and revision.");
                report.observations.Add("The actual VR menu received 9/9 offline and 6/9 blocked in host mode at a synthetic reference pose; movement and a formal edit invalidated old results, recheck passed, and reset cleared the record. A typed reply with non-round pose floats survived Unity JSON. No remote socket or headset was used for this case.");
            }
            finally
            {
                if (Field<bool>("fullScaleMode")) Call("ReturnToMiniature");
                if (adapter.IsHosting) adapter.StopSession();
                head.localPosition = originalHeadPosition;
                head.localRotation = originalHeadRotation;
                Call("SetMenuPage", 0);
            }
        }

        private void PrepareChallengeObservation()
        {
            Call("ProcessSnapshotTransitions");
            Call("EnterFullScale");
            Require(Field<bool>("fullScaleMode"), "The challenge fixture did not enter the full-scale courtyard: " + view.Status);
            head.SetPositionAndRotation(new Vector3(0f, 1.6f, 0f), Quaternion.identity);
            Call("SetPanelVisible", true);
            Call("SetMenuPage", 2);
        }

        private void SetAdapterClientId(string value)
        {
            FieldInfo field = typeof(GrayboxRoomAdapter).GetField("clientId", BindingFlags.NonPublic | BindingFlags.Instance);
            Require(field != null, "The adapter client identity field is unavailable to the synthetic fixture.");
            field.SetValue(adapter, value);
        }

        private void CheckWorkReplacementConfirmation()
        {
            string originalId = CreateCube(2f, 1f);
            string previousEpoch = adapter.CurrentSnapshot.documentEpoch;
            Call("SetMenuPage", 2);
            Call("SetPanelVisible", true);
            PressMenuButton("new_work");
            Require(Field<string>("pendingWorkAction") == "new_work" && adapter.CurrentSnapshot.documentEpoch == previousEpoch &&
                FindDocumentEntity(originalId) != null, "Opening the destructive confirmation already replaced the work.");
            PressMenuButton("cancel_replace_work");
            Require(Field<string>("pendingWorkAction") == null && FindDocumentEntity(originalId) != null &&
                adapter.CurrentSnapshot.documentEpoch == previousEpoch, "Cancel did not preserve the exact committed work.");
            PressMenuButton("new_work");
            PressMenuButton("confirm_replace_work");
            Require(Field<string>("pendingWorkAction") == null && adapter.CurrentSnapshot.entities.Count == 0 &&
                adapter.CurrentSnapshot.documentEpoch != previousEpoch, "Confirmed New Work did not publish an empty replacement epoch.");
            Call("SetMenuPage", 0);
        }

        private SceneEntity FindDocumentEntity(string entityId)
        {
            return adapter.CurrentSnapshot.entities.Find(entity => entity.entityId == entityId);
        }

        private void ResetDocument()
        {
            if (view != null && Field<bool>("fullScaleMode")) Call("ReturnToMiniature");
            if (adapter.IsHosting) adapter.StopSession();
            adapter.ResetWork();
            Call("ProcessSnapshotTransitions");
            Call("ProcessCommandReplies");
            Require(adapter.CurrentSnapshot.entities.Count == 0, "Test reset did not clear the confirmed document.");
        }

        private void SelectEntryPoint(float horizontal, float depth)
        {
            WithSyntheticMenuHidden(() =>
            {
                Ray floorRay = new Ray(yard.TransformPoint(new Vector3(horizontal, 5f, depth)), -yard.up);
                Call("SelectEntryAnchor", floorRay);
            });
            Require(Field<bool>("hasEntryAnchor"), "The actual floor ray did not select a safe entry anchor: " + view.Status);
        }

        private bool ReadSyntheticPlacementFromYard(object[] placementInputs)
        {
            bool valid = false;
            WithSyntheticMenuHidden(() => valid = (bool)Call("TryBuildPlacementPose", placementInputs));
            return valid;
        }

        private void WithSyntheticMenuHidden(Action examineYard)
        {
            bool menuWasVisible = Field<GameObject>("panelObject").activeSelf;
            Call("SetPanelVisible", false);
            try
            {
                Physics.SyncTransforms();
                examineYard();
            }
            finally { Call("SetPanelVisible", menuWasVisible); }
        }

        private string CreateCube(float horizontal, float depth)
        {
            return adapter.Create(GrayboxRoomAdapter.CubeAssetId, Pose(horizontal, depth));
        }

        private static EntityTransform Pose(float horizontal, float depth)
        {
            return new EntityTransform { positionMeters = new PositionMeters(horizontal, 0f, depth), uniformScale = 1f };
        }

        private SceneEntity Find(string entityId)
        {
            return adapter.CurrentSnapshot.entities.Find(entity => entity.entityId == entityId);
        }

        private GameObject EntityView(string entityId)
        {
            return Field<Dictionary<string, GameObject>>("entityViews")[entityId];
        }

        private object Call(string methodName, params object[] arguments)
        {
            MethodInfo method = typeof(PicoGardenRoomView).GetMethod(methodName, PrivateInstance);
            Require(method != null, "The current view no longer exposes the expected test intent: " + methodName);
            try { return method.Invoke(view, arguments); }
            catch (TargetInvocationException exception) { throw exception.InnerException ?? exception; }
        }

        private T Field<T>(string fieldName)
        {
            FieldInfo field = typeof(PicoGardenRoomView).GetField(fieldName, PrivateInstance);
            Require(field != null, "The current view no longer exposes the expected observable field: " + fieldName);
            return (T)field.GetValue(view);
        }

        private void SetField(string fieldName, object value)
        {
            FieldInfo field = typeof(PicoGardenRoomView).GetField(fieldName, PrivateInstance);
            Require(field != null, "The current view no longer exposes the expected synthetic input field: " + fieldName);
            field.SetValue(view, value);
        }

        private static float MeshNearDepth(Transform panel, Transform visual)
        {
            MeshFilter filter = visual.GetComponent<MeshFilter>();
            Require(filter != null && filter.sharedMesh != null, "A panel visual has no actual mesh bounds.");
            Bounds bounds = filter.sharedMesh.bounds;
            return panel.InverseTransformPoint(visual.TransformPoint(new Vector3(bounds.center.x, bounds.center.y, bounds.min.z))).z;
        }

        private static bool Near(Vector3 actual, Vector3 expected)
        {
            return Vector3.Distance(actual, expected) < 0.00001f;
        }

        private static string Argument(string name)
        {
            string[] arguments = Environment.GetCommandLineArgs();
            for (int index = 0; index < arguments.Length - 1; index++)
                if (arguments[index] == name) return arguments[index + 1];
            return null;
        }

        private static string RequireReportPath(string configuredPath)
        {
            if (string.IsNullOrEmpty(configuredPath)) throw new InvalidOperationException("--xr-view-report must explicitly select a new workspace evidence path.");
            string path = Path.GetFullPath(configuredPath);
            string prefix = Path.GetFullPath(@"D:\VR_PICO\Documents\TestEvidence\XrViewSmoke").TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            if (!path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) || File.Exists(path))
                throw new InvalidOperationException("Refusing an existing report or a report outside the dedicated D: evidence directory.");
            return path;
        }

        private static void Require(bool condition, string explanation)
        {
            if (!condition) throw new InvalidOperationException(explanation);
        }

        [Serializable]
        public sealed class SourceHash
        {
            public string path;
            public string sha256;
        }

        [Serializable]
        public sealed class SourceManifest
        {
            public string capturedUtc;
            public string runId;
            public string boundary;
            public SourceHash[] sourceHashes;
            public SourceHash[] buildInputHashes;
            public string[] cloneSanitizations;
        }

        [Serializable]
        public sealed class CaseResult
        {
            public string name;
            public string status = "NOT_EXECUTED";
            public string startedUtc;
            public string finishedUtc;
            public string error;
        }

        [Serializable]
        public sealed class Report
        {
            public string status = "NOT_EXECUTED";
            public string role = "xr-view-synthetic-runtime";
            public string evidenceKind = "Actual Windows Unity Player with synthetic camera/rig, offscreen menu render and reflection UI intents. Not PICO runtime, tracked controllers, visible GUI, real LAN, performance, or V1 acceptance.";
            public string buildGuid;
            public string unityVersion;
            public string menuPreviewPng;
            public string menuPreviewSha256;
            public string startedUtc;
            public string finishedUtc;
            public SourceManifest sources;
            public List<CaseResult> cases = new List<CaseResult>();
            public List<string> observations = new List<string>();
            public SpaceDocument finalState;
            public string error;
            public string cleanupError;
        }
    }
}
