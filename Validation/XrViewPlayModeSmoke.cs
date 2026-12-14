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
                CheckMenuDepthAndVisibility, CheckCommandAcknowledgements, CheckRemoteOccupancyAndPreview,
                CheckMiniatureRepositionAndRoundTrip, CheckSnapControls, CheckEntityListSelection, CheckHostEntryRecovery,
                CheckLocalAuthorityChallengeResult, CheckWorkReplacementConfirmation, CheckMenuTextAndRenderEvidence,
                CheckContinuousWalkingAndCollision, CheckRepeatableVisitGuide, CheckTrackedLocomotionRecovery,
                CheckTexturedPreviewIsolation
            };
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
                "textured ghosts tint each part without changing shared material slots or the formal proxy"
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
                Require(!Field<GameObject>("panelObject").activeSelf && Field<TextMesh>("menuRecallText").gameObject.activeSelf,
                    "Observation entry did not hide the large menu and retain its recall hint.");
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
            Call("InvokePanelAction", "placement");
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
            GameObject panel = Field<GameObject>("panelObject");
            Require(panel != null && panel.activeSelf, "The miniature menu is not initially visible.");
            Transform backing = panel.transform.Find("Menu Backing");
            Require(backing != null, "Menu backing was not created.");
            float backingNear = MeshNearDepth(panel.transform, backing);
            Dictionary<Collider, string> buttons = Field<Dictionary<Collider, string>>("buttonByCollider");
            Require(Field<List<GameObject>>("menuPages").Count == 4, "The reachable panel must contain all four pages including locomotion settings.");
            CheckVisibleButtonGeometry(panel.transform, backingNear, "placement");
            PressMenuButton("page_next");
            CheckVisibleButtonGeometry(panel.transform, backingNear, "mini_recall");
            PressMenuButton("page_next");
            CheckVisibleButtonGeometry(panel.transform, backingNear, "host_port");
            PressMenuButton("page_next");
            CheckVisibleButtonGeometry(panel.transform, backingNear, "move_mode");
            PressMenuButton("page_next");
            CheckVisibleButtonGeometry(panel.transform, backingNear, "placement");
            Call("SetPanelVisible", false);
            Require(!panel.activeSelf && Field<TextMesh>("menuRecallText").gameObject.activeInHierarchy,
                "Direct menu-hide intent left the center panel active or removed its recall hint.");
            foreach (KeyValuePair<Collider, string> button in buttons)
                Require(!button.Key.gameObject.activeInHierarchy, "A hidden-menu button can still intercept the ray.");
            Call("SetPanelVisible", true);
            Require(panel.activeInHierarchy && !Field<TextMesh>("menuRecallText").gameObject.activeSelf,
                "Direct recall intent did not restore the reachable menu.");
            Require(head.InverseTransformPoint(panel.transform.position).z > 0.05f, "The recalled menu is behind the synthetic head camera.");
            report.observations.Add("Four pages share one panel with 15 targets on editing pages and 9 on locomotion, and only the current page plus navigation can intercept a ray. Direct hide/recall toggles colliders and hint. This does not verify hardware mapping, Chinese glyph pixels or human reachability.");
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
                for (int pageIndex = 0; pageIndex < 4; pageIndex++)
                {
                    Call("SetMenuPage", pageIndex);
                    camera.Render();
                    Require(pageTitle.text.StartsWith("PICO " + (pageIndex + 1) + "/4 · ", StringComparison.Ordinal),
                        "The menu title does not identify its active page.");
                    CheckTextPanelGeometry(panel.transform, camera, backing, statusPanel, heading, pageTitle, status, buttons, labels);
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
                CheckTextPanelGeometry(panel.transform, camera, backing, statusPanel, heading, pageTitle, status, buttons, labels);
                report.observations.Add("The synthetic tracking camera rendered distinct menu surfaces and text pixels on page 1. Four pages fit their surfaces and remain left-to-right; a long connection hint truncates without hiding connection, occupancy, task or host endpoint rows. The PNG is a synthetic Windows render, not PICO output.");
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
            TextMesh pageTitle, TextMesh status, Dictionary<Collider, string> buttons, Dictionary<string, TextMesh> labels)
        {
            Bounds backingBounds = TransformBounds(backing, panel.InverseTransformPoint);
            Bounds statusPanelBounds = TransformBounds(statusPanel, panel.InverseTransformPoint);
            List<Rect> disjointRegions = new List<Rect> { FaceRect(statusPanelBounds) };
            foreach (TextMesh text in new[] { heading, pageTitle })
            {
                Bounds bounds = RequireTextOnFace(panel, camera, text, backingBounds);
                AddDisjointRegion(disjointRegions, FaceRect(bounds), text.name);
            }
            RequireStatusTextWithinLimits(status.text);
            RequireTextOnFace(panel, camera, status, statusPanelBounds);
            foreach (KeyValuePair<Collider, string> entry in buttons)
            {
                if (!entry.Key.gameObject.activeInHierarchy) continue;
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
            int activeCount = 0;
            bool expectedActive = false;
            foreach (KeyValuePair<Collider, string> button in buttons)
            {
                TextMesh label = labels[button.Value];
                bool active = button.Key.gameObject.activeInHierarchy;
                Require(label.gameObject.activeInHierarchy == active, "Menu label and collider visibility diverged: " + button.Value);
                if (!active) continue;
                activeCount++;
                expectedActive |= button.Value == expectedPageAction;
                float buttonNear = MeshNearDepth(panel, button.Key.transform);
                Require(button.Key.enabled && buttonNear < backingNear && !string.IsNullOrEmpty(label.text) &&
                    panel.InverseTransformPoint(label.transform.position).z < buttonNear, "Menu button or label lies behind an opaque surface: " + button.Value);
            }
            Require(activeCount == 15 && expectedActive, "The selected page exposes the wrong number of interactive controls.");
        }

        private void PressMenuButton(string action)
        {
            Dictionary<Collider, string> buttons = Field<Dictionary<Collider, string>>("buttonByCollider");
            foreach (KeyValuePair<Collider, string> button in buttons)
            {
                if (button.Value != action) continue;
                Require(button.Key.gameObject.activeInHierarchy, "The requested action is not on the visible page: " + action);
                Physics.SyncTransforms();
                Ray ray = new Ray(button.Key.transform.TransformPoint(Vector3.back * 2f), button.Key.transform.forward);
                Require(Physics.Raycast(ray, out RaycastHit hit, 0.09f) && hit.collider == button.Key,
                    "The real menu ray was intercepted before reaching its active button: " + action);
                Call("HandleRightTriggerDown", true, hit, ray);
                return;
            }
            throw new InvalidOperationException("No menu collider was registered for " + action);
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
            Call("SetMenuPage", 0);
            PressMenuButton("placement");
            Require(Field<bool>("placementMode"), "The list-selection fixture did not start an uncommitted placement.");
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
            Call("SetMenuPage", 0);
            PressMenuButton("placement");
            readiness.SetValue(adapter, false);
            try
            {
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
