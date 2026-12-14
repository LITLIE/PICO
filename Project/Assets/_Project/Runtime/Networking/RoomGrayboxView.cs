using System;
using System.Collections.Generic;
using Jiangnan.Domain;
using Jiangnan.Persistence;
using UnityEngine;

namespace Jiangnan.Networking
{
    public sealed class RoomGrayboxView : MonoBehaviour
    {
        [SerializeField] private Transform referenceCube;
        [SerializeField] private GrayboxRoomAdapter adapter;

        private readonly Dictionary<string, GameObject> views = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> viewAssetIds = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, RoomWireMessage> remotePreviews = new Dictionary<string, RoomWireMessage>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> leaseOwners = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly SpaceRules placementRules = new SpaceRules(-6f, 6f, -6f, 6f, 60, EditorAssetLibrary.Catalog);
        private WorkStore workStore;
        private Rect panel => new Rect(12f, 12f, 470f, Mathf.Max(300f, Screen.height - 24f));
        private string selectedEntityId;
        private string selectedAssetId = GrayboxRoomAdapter.CubeAssetId;
        private string hostAddress = "127.0.0.1";
        private string portText = "47777";
        private string message = "单机编辑已就绪。选择资产并预览放置，或直接点选场内对象。";
        private string pendingEntityId;
        private EntityTransform pendingTransform;
        private Operation pendingOperation;
        private bool leaseReplyReady;
        private bool leaseGranted;
        private bool awaitingLeaseAcquireReply;
        private bool awaitingLeaseRenewalReply;
        private string awaitingLeaseAcquireCommandId;
        private string awaitingLeaseRenewalCommandId;
        private double nextLeaseRenewal;
        private bool dragging;
        private Vector3 dragOffset;
        private double nextPreviewTime;
        private Vector2 assetScroll;
        private LineRenderer[] previewLines;
        private LineRenderer[] selectionLines;
        private Mesh referenceMesh;
        private Material referenceMaterial;
        private Material stageMaterial;
        private Material outlineMaterial;
        private RegisteredAssetPresentation presentation;
        private bool ownsPresentation;
        private Font interfaceFont;
        private GameObject templateBackdrop;
        private bool scriptedSmoke;
        private bool confirmLoad;
        private bool confirmReset;
        private bool snapToGrid = true;
        private bool snapToAngle = true;
        private bool placeOnSelectedSupportSurface;
        private bool confirmCourtyardReference;
        private bool courtyardBlockedLayout;
        private bool taskObservationMode;
        private Camera taskObservationCamera;
        private Vector3 taskObservationMinimum;
        private Vector3 taskObservationMaximum;
        private float taskObservationYaw;
        private float taskObservationPitch;
        private ThroughWindowChallengeState challengeState = new ThroughWindowChallengeState();
        private bool textInputFocused;
        private bool wasReady;
        private bool wasConnected;
        private bool hasPreviewPosition;
        private GrayboxAssetSpec pendingAsset;
        private string pendingSupportEntityId;
        private string currentDocumentEpoch;
        private Vector3 cameraTarget;
        private float cameraDistance = 14f;
        private float cameraYaw;
        private Vector2 panelScroll;

        private void Awake()
        {
            if (adapter == null) adapter = GetComponent<GrayboxRoomAdapter>();
            if (referenceCube == null)
            {
                GameObject existing = GameObject.Find("Editable Cube");
                if (existing != null) referenceCube = existing.transform;
            }

            if (adapter == null || referenceCube == null) throw new InvalidOperationException("The room editor requires its serialized adapter and reference cube.");
            MeshFilter meshFilter = referenceCube.GetComponent<MeshFilter>();
            MeshRenderer meshRenderer = referenceCube.GetComponent<MeshRenderer>();
            if (meshFilter == null || meshRenderer == null) throw new InvalidOperationException("The M2 scene is missing the built-in reference cube mesh/material.");
            referenceMesh = meshFilter.sharedMesh;
            referenceMaterial = meshRenderer.sharedMaterial;
            if (presentation == null)
            {
                presentation = RegisteredAssetPresentation.CreateDefault();
                ownsPresentation = true;
            }
            interfaceFont = Resources.Load<Font>("NotoSansCJKsc-Regular");
            workStore = UnityWorkStoreFactory.Create(EditorAssetLibrary.Catalog, placementRules);
        }

        public void Configure(Transform sourceCube, GrayboxRoomAdapter roomAdapter)
        {
            referenceCube = sourceCube;
            adapter = roomAdapter;
        }

        public void Configure(Transform sourceCube, GrayboxRoomAdapter roomAdapter, RegisteredAssetPresentation registeredPresentation)
        {
            Configure(sourceCube, roomAdapter);
            if (registeredPresentation == null) throw new ArgumentNullException(nameof(registeredPresentation));
            if (ownsPresentation && presentation != registeredPresentation) presentation.Dispose();
            ownsPresentation = false;
            presentation = registeredPresentation;
        }

        private void Start()
        {
            Application.runInBackground = true;
            Application.targetFrameRate = 60;
            referenceCube.gameObject.SetActive(false);
            stageMaterial = RegisteredAssetPresentation.CreateSolidMaterial();
            Transform ground = transform.Find("Ground");
            if (ground != null && stageMaterial != null && ground.TryGetComponent(out MeshRenderer groundRenderer))
            {
                groundRenderer.sharedMaterial = stageMaterial;
                RegisteredAssetPresentation.ApplyGroundTint(groundRenderer);
            }
            outlineMaterial = new Material(Resources.Load<Shader>("GardenLines") ?? Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave };
            previewLines = CreateOutlineLines("TransientPlacementPreview");
            selectionLines = CreateOutlineLines("SelectedEntityOutline");
            cameraTarget = Vector3.zero;
            UpdateCamera();
            adapter.SnapshotChanged += OnSnapshotChanged;
            adapter.MessageReceived += OnRoomMessage;
            OnSnapshotChanged(adapter.CurrentSnapshot);
            wasReady = adapter.IsReady;
            wasConnected = adapter.IsConnected;
            string[] arguments = Environment.GetCommandLineArgs();
            int roleIndex = Array.IndexOf(arguments, "--room-smoke");
            int workRootModeIndex = Array.IndexOf(arguments, "--work-root-smoke");
            if (workRootModeIndex >= 0 && workRootModeIndex + 1 < arguments.Length)
            {
                scriptedSmoke = true;
                StartCoroutine(RoomPlayerSmokeTest.RunWorkRoot(adapter, arguments[workRootModeIndex + 1], arguments));
            }
            else if (roleIndex >= 0 && roleIndex + 1 < arguments.Length)
            {
                scriptedSmoke = true;
                int portIndex = Array.IndexOf(arguments, "--room-port");
                int port = portIndex >= 0 && portIndex + 1 < arguments.Length ? int.Parse(arguments[portIndex + 1]) : 47777;
                StartCoroutine(RoomPlayerSmokeTest.Run(adapter, arguments[roleIndex + 1], port));
            }
            else if (Array.IndexOf(arguments, "--editor-smoke") >= 0)
            {
                scriptedSmoke = true;
                StartCoroutine(RoomPlayerSmokeTest.RunEditor(adapter));
            }
        }

        private void Update()
        {
            bool isReady = adapter.IsReady;
            bool isConnected = adapter.IsConnected;
            if (!isReady && wasReady)
            {
                if (pendingOperation != Operation.None) ClearPending(false);
                if (pendingAsset != null)
                {
                    pendingAsset = null;
                    pendingTransform = null;
                    pendingSupportEntityId = null;
                    hasPreviewPosition = false;
                    SetOutlineEnabled(previewLines, false);
                }
                leaseOwners.Clear();
                message = "房间状态改变，未提交的预览已丢弃。";
            }
            else if (wasConnected && !isConnected)
            {
                leaseOwners.Clear();
            }
            wasReady = isReady;
            wasConnected = isConnected;

            ProcessLeaseReply();
            ProcessLeaseRenewal();
            if (taskObservationMode)
            {
                ProcessTaskObservationInput();
                DrawRemotePreview();
                return;
            }
            ProcessPointer();
            ProcessKeyboard();
            if (!dragging && pendingAsset == null) DrawRemotePreview();
        }

        private void OnGUI()
        {
            if (scriptedSmoke) return;
            Font priorFont = GUI.skin.font;
            if (interfaceFont != null) GUI.skin.font = interfaceFont;
            try { DrawEditorPanel(); }
            finally { if (interfaceFont != null) GUI.skin.font = priorFont; }
        }

        private void DrawEditorPanel()
        {
            GUILayout.BeginArea(panel, GUI.skin.box);
            panelScroll = GUILayout.BeginScrollView(panelScroll, GUILayout.ExpandHeight(true));
            GUILayout.Label("自由场景编辑器 · 咫尺江南", GUI.skin.box);
            GUILayout.Label("12m × 12m 院落  |  1:15 沙盘映射  |  对象上限 60");
            GUILayout.Label("状态：" + adapter.Status);
            if (RuntimeModels.Count > 0 && adapter.CanControlWork)
                GUILayout.Label($"主持时将向加入者共享模型库中的 {RuntimeModels.Count} 件自制模型");
            GUILayout.BeginHorizontal();
            GUI.SetNextControlName("RoomHostAddress");
            hostAddress = GUILayout.TextField(hostAddress);
            GUI.SetNextControlName("RoomPort");
            portText = GUILayout.TextField(portText, GUILayout.Width(74f));
            if (GUILayout.Button("主持", GUILayout.Width(52f))) TryRun(() => adapter.Host(ParsePort()));
            if (GUILayout.Button("加入", GUILayout.Width(52f))) TryRun(() => adapter.Join(hostAddress, ParsePort()));
            if (GUILayout.Button("断开", GUILayout.Width(52f))) TryRun(adapter.StopSession);
            GUILayout.EndHorizontal();
            if (!adapter.IsReady && GUILayout.Button("保留已确认状态为独立离线副本")) TryRun(adapter.UseOfflineCopy);
            GUILayout.Label(adapter.IsConnected ? "PC 权威房间：远端已同步" : adapter.IsHosting ? "PC 权威房间：等待一名参与者" : "当前为本地离线编辑");
            GUI.enabled = !taskObservationMode;
            if (GUILayout.Button("载入江南小院参考布局")) confirmCourtyardReference = true;
            if (confirmCourtyardReference)
            {
                courtyardBlockedLayout = GUILayout.Toggle(courtyardBlockedLayout, "载入被景石遮挡的起始布局", "Button");
                if (GUILayout.Button("确认载入模板")) LoadCourtyardReference();
                if (GUILayout.Button("取消模板载入")) confirmCourtyardReference = false;
            }
            GUI.enabled = true;
            if (taskObservationMode)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("退出院内观察")) ExitTaskObservation();
                if (GUILayout.Button("重置观察点")) ResetTaskObservationPose();
                GUILayout.Label("PC 参考观察点：WASD 移动 · 按住鼠标右键转向 · PgUp/PgDn 升降");
                GUILayout.EndHorizontal();
                if (taskObservationCamera != null)
                {
                    Vector3 position = taskObservationCamera.transform.position;
                    GUILayout.Label("观察位姿：" + position.x.ToString("0.00") + ", " + position.y.ToString("0.00") + ", " +
                        position.z.ToString("0.00") + "m · 朝向 " + taskObservationYaw.ToString("0") + "° · 仰角 " +
                        taskObservationPitch.ToString("0") + "°");
                }
            }
            else if (GUILayout.Button("进入院内观察（透窗借塔）")) BeginTaskObservation();
            GUI.enabled = taskObservationMode;
            if (GUILayout.Button("检查当前观察位姿的透窗借塔")) EvaluateChallenge();
            GUI.enabled = true;
            GUILayout.Label("任务检查使用此 PC 相机的实际位置和朝向；结果是几何采样提示，不是审美评分。");
            GUILayout.Label("文化提示：框景借门窗选取景物；借景把园外远景纳入园景。本塔为虚构练习目标，不复原具体历史园林。");
            if (challengeState.CurrentResult != null)
            {
                GUILayout.Label("任务：" + challengeState.CurrentResult.Kind + " · " + challengeState.CurrentResult.VisibleSampleCount + "/" + challengeState.CurrentResult.TotalSampleCount);
                GUILayout.Label(challengeState.CurrentResult.Explanation);
                if (challengeState.IsHistorical) GUILayout.Label("当前布局或观察位姿已变化；上次结果仅作历史记录，请重新检查。");
                if (!challengeState.IsHistorical && challengeState.CurrentResult.Kind == ThroughWindowResultKind.Occluded &&
                    !string.IsNullOrEmpty(challengeState.CurrentResult.MainOccluderEntityId))
                {
                    string occluderId = challengeState.CurrentResult.MainOccluderEntityId;
                    SceneEntity occluder = FindEntity(occluderId);
                    string occluderName = occluder != null && EditorAssetLibrary.TryGet(occluder.assetId, out GrayboxAssetSpec occluderSpec)
                        ? occluderSpec.DisplayName : "未知对象";
                    if (occluder != null && GUILayout.Button("选中主要遮挡物 " + occluderName + " · " + ShortId(occluderId)))
                    {
                        Select(occluderId);
                        message = "已选中主要遮挡物；调整位置或尺寸后重新检查透窗。";
                    }
                }
                if (GUILayout.Button("重置任务结果"))
                {
                    challengeState.Reset();
                    message = "透窗任务结果已重置；可继续调整布局或重新检查。";
                }
            }

            GUI.enabled = !taskObservationMode;
            GUILayout.BeginHorizontal();
            GUILayout.Label("资产库 · 自制模型与内置物件");
            GUI.enabled = !taskObservationMode && adapter.CanRefreshModels;
            if (GUILayout.Button("刷新模型库", GUILayout.Width(100f)))
            {
                TryRun(adapter.RefreshModels);
                assetScroll = Vector2.zero;
            }
            GUILayout.EndHorizontal();
            GUI.enabled = !taskObservationMode;
            if (adapter.CanControlWork)
            {
                GUILayout.Label("模型包目录  " + RuntimeModels.Folder);
                if (!string.IsNullOrEmpty(adapter.ModelStatus)) GUILayout.Label(adapter.ModelStatus);
            }
            assetScroll = GUILayout.BeginScrollView(assetScroll, GUILayout.Height(158f));
            var allAssets = EditorAssetLibrary.Items;
            int builtinCount = allAssets.Count - RuntimeModels.Count;
            for (int row = 0; row < allAssets.Count; row++)
            {
                int index = row < RuntimeModels.Count ? builtinCount + row : row - RuntimeModels.Count;
                GrayboxAssetSpec asset = allAssets[index];
                if (!adapter.CanUseAsset(asset.Id)) continue;
                GUILayout.BeginHorizontal();
                string label = StaticModel.ValidId(asset.Id) ? asset.DisplayName + " · " + asset.Id.Substring(StaticModel.Prefix.Length, 5) : asset.DisplayName;
                GUILayout.Label(label + " · " + asset.WidthMeters.ToString("0.##") + "×" + asset.DepthMeters.ToString("0.##") + "m");
                if (GUILayout.Toggle(selectedAssetId == asset.Id, "当前", "Button", GUILayout.Width(55f))) selectedAssetId = asset.Id;
                if (GUILayout.Button("预览放置", GUILayout.Width(72f))) BeginAssetPlacement(asset);
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();

            GUILayout.BeginHorizontal();
            snapToGrid = GUILayout.Toggle(snapToGrid, "0.25m 网格吸附", "Button");
            snapToAngle = GUILayout.Toggle(snapToAngle, "15° 角度吸附", "Button");
            if (!taskObservationMode && GUILayout.Button("重置视角", GUILayout.Width(78f))) ResetCamera();
            GUILayout.EndHorizontal();
            GUILayout.Label("视角：滚轮缩放 · 中键拖动平移 · 放置预览可用 Q/E 与 +/− 调整 · Esc 取消");

            SpaceDocument document = adapter.CurrentSnapshot;
            GUILayout.Label("正式对象：" + document.entities.Count + "/60" + (string.IsNullOrEmpty(selectedEntityId) ? "" : "  |  " + ShortId(selectedEntityId)));
            SceneEntity selectedEntity = FindEntity(selectedEntityId);
            if (selectedEntity != null)
            {
                EntityTransform selectedPose = selectedEntity.transform;
                string selectedLabel = EditorAssetLibrary.TryGet(selectedEntity.assetId, out GrayboxAssetSpec selectedSpec)
                    ? selectedSpec.DisplayName : selectedEntity.assetId;
                GUILayout.Label("选中：" + selectedLabel + " · ID " + ShortId(selectedEntity.entityId));
                GUILayout.Label("位置 X/Y/Z " + selectedPose.positionMeters.x.ToString("0.00") + " / " + selectedPose.positionMeters.y.ToString("0.00") + " / " + selectedPose.positionMeters.z.ToString("0.00") + "m  |  朝向 " + selectedPose.yawDegrees.ToString("0") + "°  |  等比 " + selectedPose.uniformScale.ToString("0.00"));
                string selectedOverlapWarning = GetOverlapWarning(selectedEntity.assetId, selectedPose, selectedEntity.entityId);
                if (!string.IsNullOrEmpty(selectedOverlapWarning)) GUILayout.Label(selectedOverlapWarning);
                if (EditorAssetLibrary.Catalog.TryGet(selectedEntity.assetId, out AssetDefinition supportAsset) &&
                    supportAsset.TopSupportSurface != PlacementSurfaceMask.None &&
                    EditorAssetLibrary.Catalog.TryGet(selectedAssetId, out AssetDefinition placingAsset) &&
                    (placingAsset.AllowedSupportSurfaces & supportAsset.TopSupportSurface) != 0)
                {
                    placeOnSelectedSupportSurface = GUILayout.Toggle(placeOnSelectedSupportSurface,
                        "在选中对象的支撑面上放置", "Button");
                }
                else
                {
                    placeOnSelectedSupportSurface = false;
                }
                if (leaseOwners.TryGetValue(selectedEntity.entityId, out string leaseOwner))
                    GUILayout.Label(leaseOwner == adapter.ClientId ? "占用：本人正在编辑" : leaseOwner == "pc" ? "占用：PC 正在编辑" : "占用：VR 正在编辑");
            }
            GUILayout.BeginHorizontal();
            GUI.enabled = !taskObservationMode;
            if (GUILayout.Button("复制", GUILayout.Width(64f))) DuplicateSelected();
            if (GUILayout.Button("删除", GUILayout.Width(64f))) DeleteSelected();
            GUI.enabled = adapter.CanControlWork;
            if (GUILayout.Button("保存作品", GUILayout.Width(88f))) SaveWork();
            GUI.enabled = !taskObservationMode && adapter.CanControlWork;
            if (GUILayout.Button(confirmLoad ? "加载" : "读取存档", GUILayout.Width(78f))) confirmLoad = !confirmLoad;
            if (GUILayout.Button(confirmReset ? "重置" : "新建空院", GUILayout.Width(86f))) confirmReset = !confirmReset;
            GUI.enabled = !taskObservationMode;
            GUILayout.EndHorizontal();
            if (confirmLoad || confirmReset)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label(confirmLoad ? "读取会更换 epoch，并清除未提交状态。" : "新建会清除当前布局；上次保存备份保留。", GUILayout.Width(320f));
                if (confirmLoad && GUILayout.Button("确认读取")) LoadWork();
                if (confirmReset && GUILayout.Button("确认新建")) ResetWork();
                if (GUILayout.Button("取消")) { confirmLoad = false; confirmReset = false; }
                GUILayout.EndHorizontal();
            }
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("← 0.25m")) Nudge(-0.25f, 0f, 0f, 0f);
            if (GUILayout.Button("→ 0.25m")) Nudge(0.25f, 0f, 0f, 0f);
            if (GUILayout.Button("↑ 0.25m")) Nudge(0f, 0.25f, 0f, 0f);
            if (GUILayout.Button("↓ 0.25m")) Nudge(0f, -0.25f, 0f, 0f);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("旋转 -15°")) Nudge(0f, 0f, -15f, 0f);
            if (GUILayout.Button("旋转 +15°")) Nudge(0f, 0f, 15f, 0f);
            if (GUILayout.Button("等比缩小")) Nudge(0f, 0f, 0f, -0.1f);
            if (GUILayout.Button("等比放大")) Nudge(0f, 0f, 0f, 0.1f);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUI.enabled = !taskObservationMode && adapter.HasKnownUndoTarget;
            if (GUILayout.Button("撤销本人最近一次正式修改"))
            {
                string undoError = adapter.UndoLatest();
                message = string.IsNullOrEmpty(undoError) ? "已撤销本人栈顶修改（新 revision）。" : undoError;
            }
            GUILayout.EndHorizontal();
            GUI.enabled = true;
            GUILayout.Label("快捷键：Ctrl+S 保存 · Ctrl+Z 撤销 · Ctrl+D 复制 · Delete 删除 · Q/E 旋转 · +/− 等比缩放 · 滚轮/中键控制相机");
            GUILayout.Label("预览框：绿色为有效边界；红色为越界；蓝色为远端临时预览。放置点击确认，移动松开提交；预览不写正式状态。");
            GUILayout.Label(message);
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            string focusedControl = GUI.GetNameOfFocusedControl();
            textInputFocused = focusedControl == "RoomHostAddress" || focusedControl == "RoomPort";
        }

        private void ProcessPointer()
        {
            if (!adapter.IsReady || Camera.main == null) return;
            ProcessCameraInput();

            if (pendingAsset != null)
            {
                Vector3 screen = Input.mousePosition;
                Vector2 gui = new Vector2(screen.x, Screen.height - screen.y);
                if (!panel.Contains(gui) && TryPlacementPlane(Camera.main.ScreenPointToRay(screen), pendingTransform.positionMeters.y, out Vector3 floor))
                {
                    bool hadVisiblePreview = hasPreviewPosition;
                    EntityTransform placement = pendingTransform ?? new EntityTransform();
                    placement.positionMeters.x = SnapPosition(floor.x);
                    placement.positionMeters.z = SnapPosition(floor.z);
                    placement.yawDegrees = NormalizeYaw(placement.yawDegrees);
                    pendingTransform = placement;
                    hasPreviewPosition = true;
                    string placementError = UpdateAssetPlacementPreview();
                    if (Input.GetMouseButtonDown(0))
                    {
                        if (!hadVisiblePreview)
                        {
                            message = "预览已更新；再次点击确认放置。";
                            return;
                        }
                        if (placementError != null)
                        {
                            message = placementError + "；调整预览位置后再点击。";
                            return;
                        }

                        string assetId = pendingAsset.Id;
                        EntityTransform committedPose = placement.Clone();
                        try
                        {
                            string createdEntityId = adapter.Create(assetId, committedPose);
                            string overlapWarning = GetOverlapWarning(assetId, committedPose, createdEntityId);
                            pendingAsset = null;
                            pendingTransform = null;
                            pendingSupportEntityId = null;
                            hasPreviewPosition = false;
                            SetOutlineEnabled(previewLines, false);
                            Select(createdEntityId);
                            message = string.IsNullOrEmpty(overlapWarning)
                                ? "已确认放置；正式状态已提交。"
                                : "已确认放置；" + overlapWarning;
                        }
                        catch (Exception exception)
                        {
                            message = exception.Message;
                        }
                    }
                }
                return;
            }

            if (Input.GetMouseButtonDown(0))
            {
                Vector3 screen = Input.mousePosition;
                Vector2 gui = new Vector2(screen.x, Screen.height - screen.y);
                if (panel.Contains(gui)) return;
                Ray ray = Camera.main.ScreenPointToRay(screen);
                if (Physics.Raycast(ray, out RaycastHit hit) && hit.collider.GetComponentInParent<EditableEntityView>() is EditableEntityView selectable)
                {
                    Select(selectable.EntityId);
                    BeginLease(Operation.Move, selectable.EntityId, null);
                    if (TryPlacementPlane(ray, selectable.transform.position.y, out Vector3 floor))
                    {
                        dragOffset = new Vector3(selectable.transform.position.x - floor.x, 0f, selectable.transform.position.z - floor.z);
                    }
                }
                else Select(null);
            }

            if (pendingOperation == Operation.Move && !dragging && Input.GetMouseButtonUp(0))
            {
                FinishPending(true, "尚未取得占用时已松开鼠标，预览已取消。");
                return;
            }

            if (!dragging || pendingTransform == null) return;
            if (!Input.GetMouseButton(0))
            {
                CommitPendingTransform();
                return;
            }

            Ray pointer = Camera.main.ScreenPointToRay(Input.mousePosition);
            if (!TryPlacementPlane(pointer, pendingTransform.positionMeters.y, out Vector3 groundPoint)) return;
            pendingTransform.positionMeters.x = SnapPosition(groundPoint.x + dragOffset.x);
            pendingTransform.positionMeters.z = SnapPosition(groundPoint.z + dragOffset.z);
            UpdatePreview();
        }

        private void BeginTaskObservation()
        {
            try
            {
                if (pendingAsset != null || pendingOperation != Operation.None || dragging)
                {
                    message = "请先确认或取消当前摆放/移动预览，再进入院内观察。";
                    return;
                }

                SpaceDocument document = adapter.CurrentSnapshot;
                if (document.templateId != JiangnanCourtyardTemplate.TemplateId)
                {
                    message = "请先载入江南小院参考模板，再进入透窗观察。";
                    return;
                }

                ThroughWindowChallengeConfig config = JiangnanCourtyardTemplate.CreateChallengeConfig(document);
                Camera camera = Camera.main;
                if (camera == null) throw new InvalidOperationException("主相机不存在，无法进入 PC 观察模式。");
                taskObservationCamera = camera;
                taskObservationMinimum = new Vector3(config.ObservationBounds.Minimum.x, config.ObservationBounds.Minimum.y,
                    config.ObservationBounds.Minimum.z);
                taskObservationMaximum = new Vector3(config.ObservationBounds.Maximum.x, config.ObservationBounds.Maximum.y,
                    config.ObservationBounds.Maximum.z);
                Vector3 observer = new Vector3(0f, 1.6f, 0f);
                camera.transform.SetPositionAndRotation(observer, Quaternion.identity);
                taskObservationYaw = 0f;
                taskObservationPitch = 0f;
                taskObservationMode = true;
                challengeState.OnObserverChanged(new PositionMeters(observer.x, observer.y, observer.z),
                    taskObservationYaw, taskObservationPitch);
                message = "已进入院内 PC 参考观察；本次任务将读取当前相机位姿。";
            }
            catch (Exception exception)
            {
                message = "无法进入院内观察：" + exception.Message;
            }
        }

        private void ProcessTaskObservationInput()
        {
            if (taskObservationCamera == null)
            {
                ExitTaskObservation();
                return;
            }

            if (Input.GetKeyDown(KeyCode.Escape))
            {
                ExitTaskObservation();
                return;
            }

            bool control = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if (!textInputFocused && control && Input.GetKeyDown(KeyCode.S))
            {
                if (adapter.CanControlWork) SaveWork();
                else message = "共享房间由 PC 主持端保存；当前端没有保存权限。";
                return;
            }

            Vector3 previousPosition = taskObservationCamera.transform.position;
            float previousYaw = taskObservationYaw;
            float previousPitch = taskObservationPitch;
            Vector2 guiMouse = new Vector2(Input.mousePosition.x, Screen.height - Input.mousePosition.y);
            if (!textInputFocused && Input.GetMouseButton(1) && !panel.Contains(guiMouse))
            {
                taskObservationYaw = NormalizeYawUnsnapped(taskObservationYaw + Input.GetAxis("Mouse X") * 3f);
                taskObservationPitch = Mathf.Clamp(taskObservationPitch + Input.GetAxis("Mouse Y") * 3f, -20f, 45f);
            }
            taskObservationCamera.transform.rotation = Quaternion.Euler(-taskObservationPitch, taskObservationYaw, 0f);

            if (!textInputFocused)
            {
                Vector3 forward = taskObservationCamera.transform.forward;
                Vector3 right = taskObservationCamera.transform.right;
                forward.y = 0f;
                right.y = 0f;
                if (forward.sqrMagnitude > 0f) forward.Normalize();
                if (right.sqrMagnitude > 0f) right.Normalize();
                Vector3 direction = Vector3.zero;
                if (Input.GetKey(KeyCode.W)) direction += forward;
                if (Input.GetKey(KeyCode.S)) direction -= forward;
                if (Input.GetKey(KeyCode.D)) direction += right;
                if (Input.GetKey(KeyCode.A)) direction -= right;
                if (Input.GetKey(KeyCode.PageUp)) direction.y += 1f;
                if (Input.GetKey(KeyCode.PageDown)) direction.y -= 1f;
                if (direction.sqrMagnitude > 1f) direction.Normalize();
                float speed = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift) ? 2.5f : 1.25f;
                Vector3 position = previousPosition + direction * (speed * Time.unscaledDeltaTime);
                position.x = Mathf.Clamp(position.x, taskObservationMinimum.x, taskObservationMaximum.x);
                position.y = Mathf.Clamp(position.y, taskObservationMinimum.y, taskObservationMaximum.y);
                position.z = Mathf.Clamp(position.z, taskObservationMinimum.z, taskObservationMaximum.z);
                taskObservationCamera.transform.position = position;
            }

            Vector3 currentPosition = taskObservationCamera.transform.position;
            if (currentPosition != previousPosition || Mathf.Abs(taskObservationYaw - previousYaw) > 0.001f ||
                Mathf.Abs(taskObservationPitch - previousPitch) > 0.001f)
            {
                Vector3 forward = taskObservationCamera.transform.forward;
                float yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
                float pitchUp = Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                challengeState.OnObserverChanged(new PositionMeters(currentPosition.x, currentPosition.y, currentPosition.z),
                    yaw, pitchUp);
            }
        }

        private void ExitTaskObservation()
        {
            taskObservationMode = false;
            taskObservationCamera = null;
            UpdateCamera();
            if (Camera.main != null)
            {
                Vector3 position = Camera.main.transform.position;
                Vector3 forward = Camera.main.transform.forward;
                float yaw = Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg;
                float pitchUp = Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f)) * Mathf.Rad2Deg;
                challengeState.OnObserverChanged(new PositionMeters(position.x, position.y, position.z), yaw, pitchUp);
            }
            message = challengeState.CurrentResult == null
                ? "已退出院内观察。"
                : "已退出院内观察；此前任务结果已标记为历史记录。";
        }

        private void ResetTaskObservationPose()
        {
            if (taskObservationCamera == null) return;
            Vector3 position = new Vector3(0f, 1.6f, 0f);
            taskObservationCamera.transform.SetPositionAndRotation(position, Quaternion.identity);
            taskObservationYaw = 0f;
            taskObservationPitch = 0f;
            challengeState.OnObserverChanged(new PositionMeters(position.x, position.y, position.z), 0f, 0f);
            message = "观察点已重置；请重新检查透窗借塔结果。";
        }

        private void ProcessCameraInput()
        {
            Vector3 screen = Input.mousePosition;
            Vector2 gui = new Vector2(screen.x, Screen.height - screen.y);
            bool overPanel = panel.Contains(gui);
            if (!overPanel && Input.mouseScrollDelta.y != 0f)
            {
                cameraDistance = Mathf.Clamp(cameraDistance - Input.mouseScrollDelta.y * 0.9f, 5f, 32f);
                UpdateCamera();
            }

            if (!overPanel && Input.GetMouseButton(2))
            {
                Camera activeCamera = Camera.main;
                Vector3 right = activeCamera.transform.right;
                Vector3 forward = activeCamera.transform.forward;
                right.y = 0f;
                forward.y = 0f;
                if (right.sqrMagnitude > 0f) right.Normalize();
                if (forward.sqrMagnitude > 0f) forward.Normalize();
                cameraTarget += (-right * Input.GetAxis("Mouse X") - forward * Input.GetAxis("Mouse Y")) * cameraDistance * 0.018f;
                cameraTarget.y = 0f;
                UpdateCamera();
            }
        }

        private void ProcessKeyboard()
        {
            if (scriptedSmoke) return;
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (pendingAsset != null)
                {
                    pendingAsset = null;
                    pendingTransform = null;
                    pendingSupportEntityId = null;
                    hasPreviewPosition = false;
                    SetOutlineEnabled(previewLines, false);
                    message = "已取消尚未确认的资产放置。";
                }
                else if (pendingOperation != Operation.None)
                {
                    FinishPending(true, "已取消尚未提交的摆放预览。");
                }
                return;
            }
            if (textInputFocused) return;

            bool control = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if (control && Input.GetKeyDown(KeyCode.Z))
            {
                string undoError = adapter.UndoLatest();
                message = string.IsNullOrEmpty(undoError) ? "已撤销本人最近一次正式修改。" : undoError;
                return;
            }
            if (control && Input.GetKeyDown(KeyCode.D))
            {
                DuplicateSelected();
                return;
            }
            if (control && Input.GetKeyDown(KeyCode.S))
            {
                if (adapter.CanControlWork) SaveWork();
                else message = "共享房间由 PC 主持端保存；当前端没有保存权限。";
                return;
            }
            if (pendingAsset != null)
            {
                if (Input.GetKeyDown(KeyCode.Q)) AdjustPendingAsset(-15f, 0.0f);
                else if (Input.GetKeyDown(KeyCode.E)) AdjustPendingAsset(15f, 0.0f);
                else if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus)) AdjustPendingAsset(0f, 0.1f);
                else if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus)) AdjustPendingAsset(0f, -0.1f);
                return;
            }

            if (Input.GetKeyDown(KeyCode.Delete) || Input.GetKeyDown(KeyCode.Backspace)) DeleteSelected();
            else if (Input.GetKeyDown(KeyCode.Q)) Nudge(0f, 0f, -15f, 0f);
            else if (Input.GetKeyDown(KeyCode.E)) Nudge(0f, 0f, 15f, 0f);
            else if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus)) Nudge(0f, 0f, 0f, 0.1f);
            else if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus)) Nudge(0f, 0f, 0f, -0.1f);
        }

        private void BeginLease(Operation operation, string entityId, EntityTransform transform)
        {
            if (!adapter.IsReady || pendingOperation != Operation.None || string.IsNullOrEmpty(entityId)) return;
            pendingOperation = operation;
            pendingEntityId = entityId;
            pendingTransform = transform == null ? null : transform.Clone();
            leaseReplyReady = false;
            leaseGranted = false;
            awaitingLeaseAcquireReply = true;
            awaitingLeaseRenewalReply = false;
            awaitingLeaseAcquireCommandId = null;
            awaitingLeaseRenewalCommandId = null;
            try
            {
                string commandId = adapter.AcquireEdit(entityId);
                if (awaitingLeaseAcquireReply && !leaseReplyReady) awaitingLeaseAcquireCommandId = commandId;
            }
            catch (Exception exception)
            {
                ClearPending(false);
                message = "无法申请对象占用：" + exception.Message;
                return;
            }
            message = adapter.IsConnected ? "正在申请对象占用…" : "本地权威状态正在校验对象占用。";
        }

        private void ProcessLeaseReply()
        {
            if (pendingOperation == Operation.None || !leaseReplyReady) return;
            leaseReplyReady = false;
            if (!leaseGranted)
            {
                FinishPending(false, null);
                message = "占用拒绝：对象可能已被远端选中。";
                return;
            }

            if (pendingOperation == Operation.Move)
            {
                if (!Input.GetMouseButton(0)) { ClearPending(true); message = "尚未取得占用时已松开鼠标，预览已取消。"; return; }
                SceneEntity entity = FindEntity(pendingEntityId);
                if (entity == null) { ClearPending(true); message = "对象已删除，移动取消。"; return; }
                pendingTransform = entity.transform.Clone();
                dragging = true;
                nextLeaseRenewal = Time.unscaledTimeAsDouble + 1d;
                UpdatePreview();
            }
            else if (pendingOperation == Operation.Transform)
            {
                CommitPendingTransform();
            }
            else if (pendingOperation == Operation.Delete)
            {
                string deletingId = pendingEntityId;
                ClearPending(false);
                TryRun(() => adapter.Delete(deletingId));
            }
        }

        private void ProcessLeaseRenewal()
        {
            if (!dragging || pendingOperation != Operation.Move || !adapter.IsReady || awaitingLeaseRenewalReply ||
                string.IsNullOrEmpty(pendingEntityId) || Time.unscaledTimeAsDouble < nextLeaseRenewal) return;

            awaitingLeaseRenewalReply = true;
            nextLeaseRenewal = Time.unscaledTimeAsDouble + 1d;
            try
            {
                string commandId = adapter.RenewEdit(pendingEntityId);
                if (awaitingLeaseRenewalReply) awaitingLeaseRenewalCommandId = commandId;
            }
            catch (Exception exception)
            {
                awaitingLeaseRenewalReply = false;
                ClearPending(false);
                message = "占用续期失败，未提交的拖动已取消：" + exception.Message;
            }
        }

        private void BeginAssetPlacement(GrayboxAssetSpec asset)
        {
            if (taskObservationMode)
            {
                message = "请先退出院内观察，再开始放置资产。";
                return;
            }
            if (pendingOperation != Operation.None || dragging)
            {
                message = "先完成或取消当前对象编辑，再开始放置资产。";
                return;
            }
            if (!adapter.IsReady) { message = "需先收到主机正式快照。"; return; }
            SpaceDocument current = adapter.CurrentSnapshot;
            if (current.entities.Count >= 60) { message = "已达到首版 60 个对象上限。"; return; }
            float placementHeight = 0f;
            pendingSupportEntityId = null;
            if (placeOnSelectedSupportSurface)
            {
                SceneEntity supportEntity = FindEntity(selectedEntityId);
                if (supportEntity == null || !EditorAssetLibrary.Catalog.TryGet(supportEntity.assetId, out AssetDefinition support))
                {
                    placeOnSelectedSupportSurface = false;
                    message = "选中的支撑面已不存在；请重新选择支撑对象。";
                    return;
                }
                if (!EditorAssetLibrary.Catalog.TryGet(asset.Id, out AssetDefinition placement) ||
                    (placement.AllowedSupportSurfaces & support.TopSupportSurface) == 0)
                {
                    placeOnSelectedSupportSurface = false;
                    message = "该资产不允许放置在选中的支撑面上。";
                    return;
                }
                placementHeight = supportEntity.transform.positionMeters.y + support.HeightMeters * supportEntity.transform.uniformScale;
                pendingSupportEntityId = supportEntity.entityId;
            }
            pendingAsset = asset;
            selectedAssetId = asset.Id;
            pendingTransform = new EntityTransform
            {
                positionMeters = new PositionMeters(SnapPosition(cameraTarget.x), placementHeight, SnapPosition(cameraTarget.z)),
                yawDegrees = NormalizeYaw(0f),
                uniformScale = 1f
            };
            hasPreviewPosition = false;
            message = "移动鼠标到场地内查看预览，点击确认放置，Esc 取消。";
        }

        private string UpdateAssetPlacementPreview()
        {
            if (pendingAsset == null || pendingTransform == null) return "先选择一个资产。";
            if (pendingSupportEntityId != null && FindEntity(pendingSupportEntityId) == null)
            {
                pendingSupportEntityId = null;
                return "指定支撑对象已被移除；请取消并重新选择支撑面。";
            }
            string reason = Validate(pendingAsset.Id, pendingTransform);
            string overlapWarning = reason == null ? GetOverlapWarning(pendingAsset.Id, pendingTransform) : null;
            DrawBounds(pendingAsset, pendingTransform,
                reason != null ? new Color(0.95f, 0.2f, 0.16f, 1f) :
                    !string.IsNullOrEmpty(overlapWarning) ? new Color(1f, 0.62f, 0.12f, 1f) : new Color(0.15f, 0.95f, 0.35f, 1f), previewLines);
            message = reason == null
                ? !string.IsNullOrEmpty(overlapWarning)
                    ? overlapWarning + "；橙色预览仍可提交。"
                    : "绿色放置预览有效；Q/E 转向，+/− 等比缩放，点击场地确认。"
                : reason + "（正式数据未改变。）";
            return reason;
        }

        private void AdjustPendingAsset(float yaw, float scale)
        {
            if (pendingAsset == null || pendingTransform == null) return;
            pendingTransform.yawDegrees = NormalizeYaw(pendingTransform.yawDegrees + yaw);
            pendingTransform.uniformScale = Mathf.Clamp(pendingTransform.uniformScale + scale,
                pendingAsset.MinimumScale, pendingAsset.MaximumScale);
            if (hasPreviewPosition) UpdateAssetPlacementPreview();
        }

        private void DuplicateSelected()
        {
            if (taskObservationMode)
            {
                message = "请先退出院内观察，再复制对象。";
                return;
            }
            SceneEntity entity = FindEntity(selectedEntityId);
            if (entity == null) { message = "请先选择一个对象。"; return; }
            if (adapter.CurrentSnapshot.entities.Count >= 60) { message = "已达到首版 60 个对象上限。"; return; }
            if (!EditorAssetLibrary.TryGet(entity.assetId, out GrayboxAssetSpec spec)) { message = "对象资产不在当前目录。"; return; }
            EntityTransform pose = entity.transform.Clone();
            pose.yawDegrees = NormalizeYaw(pose.yawDegrees);
            float xStep = spec.WidthMeters * pose.uniformScale + 0.25f;
            float zStep = spec.DepthMeters * pose.uniformScale + 0.25f;
            Vector2[] offsets =
            {
                new Vector2(xStep, 0f), new Vector2(-xStep, 0f), new Vector2(0f, zStep), new Vector2(0f, -zStep),
                new Vector2(xStep, zStep), new Vector2(-xStep, zStep), new Vector2(xStep, -zStep), new Vector2(-xStep, -zStep)
            };
            EntityTransform overlappingFallback = null;
            bool foundClearPlacement = false;
            foreach (Vector2 offset in offsets)
            {
                EntityTransform candidate = pose.Clone();
                candidate.positionMeters.x = SnapPosition(entity.transform.positionMeters.x + offset.x);
                candidate.positionMeters.z = SnapPosition(entity.transform.positionMeters.z + offset.y);
                if (Validate(entity.assetId, candidate) != null) continue;
                if (GetOverlapWarning(entity.assetId, candidate) == null)
                {
                    pose = candidate;
                    foundClearPlacement = true;
                    break;
                }
                if (overlappingFallback == null) overlappingFallback = candidate;
            }
            if (!foundClearPlacement && overlappingFallback != null) pose = overlappingFallback;
            else if (!foundClearPlacement)
            {
                message = "院落边界内没有可放置副本的位置。";
                return;
            }
            TryRun(() =>
            {
                string copyId = adapter.Create(entity.assetId, pose);
                Select(copyId);
                string warning = GetOverlapWarning(entity.assetId, pose, copyId);
                if (warning != null) message = "已创建副本；" + warning;
            });
        }

        private void DeleteSelected()
        {
            if (taskObservationMode)
            {
                message = "请先退出院内观察，再删除对象。";
                return;
            }
            if (FindEntity(selectedEntityId) == null) { message = "请先选择一个对象。"; return; }
            BeginLease(Operation.Delete, selectedEntityId, null);
        }

        private void Nudge(float horizontal, float depth, float yaw, float scale)
        {
            if (taskObservationMode)
            {
                message = "请先退出院内观察，再编辑对象。";
                return;
            }
            SceneEntity entity = FindEntity(selectedEntityId);
            if (entity == null) { message = "请先选择一个对象。"; return; }
            EntityTransform pose = entity.transform.Clone();
            pose.positionMeters.x += horizontal;
            pose.positionMeters.z += depth;
            pose.positionMeters.x = SnapPosition(pose.positionMeters.x);
            pose.positionMeters.z = SnapPosition(pose.positionMeters.z);
            pose.yawDegrees = NormalizeYaw(pose.yawDegrees + yaw);
            pose.uniformScale += scale;
            if (Validate(entity.assetId, pose, entity.entityId) != null)
            {
                message = Validate(entity.assetId, pose, entity.entityId);
                return;
            }
            BeginLease(Operation.Transform, entity.entityId, pose);
        }

        private void UpdatePreview()
        {
            SceneEntity selected = FindEntity(pendingEntityId);
            if (selected == null || pendingTransform == null || !EditorAssetLibrary.TryGet(selected.assetId, out GrayboxAssetSpec spec)) return;
            string reason = Validate(selected.assetId, pendingTransform, selected.entityId);
            string overlapWarning = reason == null ? GetOverlapWarning(selected.assetId, pendingTransform, selected.entityId) : null;
            DrawBounds(spec, pendingTransform, reason != null ? new Color(0.95f, 0.2f, 0.16f, 1f) :
                overlapWarning != null ? new Color(1f, 0.62f, 0.12f, 1f) : new Color(0.15f, 0.95f, 0.35f, 1f), previewLines);
            message = reason != null ? reason + "（正式数据未改变。）" : overlapWarning ?? "绿色摆放预览有效；松开鼠标提交一次。";
            if (adapter.IsConnected && Time.unscaledTimeAsDouble >= nextPreviewTime)
            {
                nextPreviewTime = Time.unscaledTimeAsDouble + RoomProtocolCoordinator.PreviewIntervalSeconds;
                try { adapter.PreviewTransform(selected.entityId, pendingTransform); }
                catch (Exception exception) { message = exception.Message; }
            }
        }

        private void CommitPendingTransform()
        {
            if (pendingTransform == null) { ClearPending(false); return; }
            SceneEntity entity = FindEntity(pendingEntityId);
            if (entity == null) { ClearPending(true); message = "对象已消失，正式命令取消。"; return; }
            string error = Validate(entity.assetId, pendingTransform, entity.entityId);
            if (error != null) { ClearPending(true); message = error; return; }
            string overlapWarning = GetOverlapWarning(entity.assetId, pendingTransform, entity.entityId);
            EntityTransform pose = pendingTransform.Clone();
            string entityId = entity.entityId;
            string assetId = entity.assetId;
            FinishPending(false, null);
            TryRun(() =>
            {
                adapter.Submit(EditCommandType.SetTransform, entityId, pose, assetId);
                if (overlapWarning != null) message = overlapWarning;
            });
        }

        private void ClearPending(bool release)
        {
            string releaseId = pendingEntityId;
            pendingOperation = Operation.None;
            pendingEntityId = null;
            pendingTransform = null;
            dragging = false;
            awaitingLeaseAcquireReply = false;
            awaitingLeaseRenewalReply = false;
            awaitingLeaseAcquireCommandId = null;
            awaitingLeaseRenewalCommandId = null;
            nextLeaseRenewal = 0d;
            SetOutlineEnabled(previewLines, false);
            if (release && !string.IsNullOrEmpty(releaseId) && adapter.IsReady)
            {
                try { adapter.ReleaseEdit(releaseId); } catch { }
            }
        }

        private void FinishPending(bool release, string status)
        {
            ClearPending(release);
            if (!string.IsNullOrEmpty(status)) message = status;
        }

        private void Select(string entityId)
        {
            selectedEntityId = entityId;
            SceneEntity entity = FindEntity(entityId);
            if (entity != null) selectedAssetId = entity.assetId;
            UpdateSelectionOutline();
        }

        private SceneEntity FindEntity(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (SceneEntity entity in adapter.CurrentSnapshot.entities)
                if (entity.entityId == id) return entity;
            return null;
        }

        private string FindAsset(string id)
        {
            SceneEntity entity = FindEntity(id);
            return entity == null ? null : entity.assetId;
        }

        private string Validate(string assetId, EntityTransform pose, string ignoredEntityId = null)
        {
            if (!EditorAssetLibrary.Catalog.TryGet(assetId, out AssetDefinition asset)) return "目录中不存在该资产。";
            return placementRules.ValidateTransform(asset, pose, adapter.CurrentSnapshot.entities, ignoredEntityId);
        }

        private string GetOverlapWarning(string assetId, EntityTransform pose, string ignoredEntityId = null)
        {
            if (!EditorAssetLibrary.Catalog.TryGet(assetId, out AssetDefinition asset)) return null;
            return placementRules.GetOverlapWarning(asset, pose, adapter.CurrentSnapshot.entities, ignoredEntityId);
        }

        private void OnRoomMessage(RoomWireMessage roomMessage)
        {
            if (roomMessage.kind == RoomMessageKind.LeaseResult && !string.IsNullOrEmpty(roomMessage.entityId))
            {
                string owner = string.IsNullOrEmpty(roomMessage.sourceClientId) ? roomMessage.clientId : roomMessage.sourceClientId;
                if (roomMessage.leaseAction == RoomMessageKind.AcquireEdit && roomMessage.accepted)
                    leaseOwners[roomMessage.entityId] = owner;
                else if (roomMessage.leaseAction == RoomMessageKind.AcquireEdit && !string.IsNullOrEmpty(roomMessage.leaseOwnerClientId))
                    leaseOwners[roomMessage.entityId] = roomMessage.leaseOwnerClientId;
                else if (roomMessage.leaseAction == RoomMessageKind.RenewEdit && roomMessage.accepted)
                    leaseOwners[roomMessage.entityId] = owner;
                else if (roomMessage.leaseAction == RoomMessageKind.ReleaseEdit && roomMessage.accepted)
                    leaseOwners.Remove(roomMessage.entityId);
                else if (roomMessage.leaseAction == RoomMessageKind.RenewEdit && !roomMessage.accepted &&
                    leaseOwners.TryGetValue(roomMessage.entityId, out string previousOwner) && previousOwner == owner)
                    leaseOwners.Remove(roomMessage.entityId);

                if (roomMessage.entityId == pendingEntityId &&
                    roomMessage.leaseAction == RoomMessageKind.AcquireEdit && awaitingLeaseAcquireReply &&
                    (string.IsNullOrEmpty(awaitingLeaseAcquireCommandId) || roomMessage.commandId == awaitingLeaseAcquireCommandId))
                {
                    awaitingLeaseAcquireReply = false;
                    awaitingLeaseAcquireCommandId = null;
                    leaseReplyReady = true;
                    leaseGranted = roomMessage.accepted;
                    if (!roomMessage.accepted) message = "占用拒绝：" + roomMessage.reason;
                }
                else if (roomMessage.entityId == pendingEntityId &&
                    roomMessage.leaseAction == RoomMessageKind.RenewEdit && awaitingLeaseRenewalReply &&
                    (string.IsNullOrEmpty(awaitingLeaseRenewalCommandId) || roomMessage.commandId == awaitingLeaseRenewalCommandId))
                {
                    awaitingLeaseRenewalReply = false;
                    awaitingLeaseRenewalCommandId = null;
                    if (!roomMessage.accepted)
                    {
                        ClearPending(false);
                        message = "占用续期失败，未提交的拖动已取消：" + roomMessage.reason;
                    }
                }
            }

            if (roomMessage.kind == RoomMessageKind.PreviewTransform && roomMessage.transform != null && !string.IsNullOrEmpty(roomMessage.entityId))
            {
                string source = string.IsNullOrEmpty(roomMessage.sourceClientId) ? roomMessage.clientId : roomMessage.sourceClientId;
                if (source != adapter.ClientId) remotePreviews[roomMessage.entityId] = roomMessage.Clone();
                return;
            }

            if ((roomMessage.kind == RoomMessageKind.StateChanged || roomMessage.kind == RoomMessageKind.WorkReplaced ||
                roomMessage.kind == RoomMessageKind.CommandResult && roomMessage.accepted) && !string.IsNullOrEmpty(roomMessage.entityId))
                remotePreviews.Remove(roomMessage.entityId);

            if (roomMessage.kind == RoomMessageKind.Error) message = roomMessage.reason;
            if (roomMessage.kind == RoomMessageKind.CommandResult)
            {
                if (!roomMessage.accepted && roomMessage.commandType == EditCommandType.Create && selectedEntityId == roomMessage.entityId)
                    Select(null);
                if (roomMessage.accepted &&
                    (roomMessage.commandType == EditCommandType.SetTransform || roomMessage.commandType == EditCommandType.Delete) &&
                    !string.IsNullOrEmpty(roomMessage.entityId))
                    leaseOwners.Remove(roomMessage.entityId);
                message = roomMessage.accepted
                    ? roomMessage.commandType == EditCommandType.Undo ? "已获权威撤销确认 · revision " + roomMessage.revision : "已获权威确认 · revision " + roomMessage.revision
                    : "编辑被拒绝：" + roomMessage.reason;
            }
        }

        private void OnSnapshotChanged(SpaceDocument document)
        {
            if (!string.IsNullOrEmpty(currentDocumentEpoch) && currentDocumentEpoch != document.documentEpoch)
            {
                pendingAsset = null;
                pendingTransform = null;
                pendingSupportEntityId = null;
                hasPreviewPosition = false;
                SetOutlineEnabled(previewLines, false);
                if (pendingOperation != Operation.None) ClearPending(false);
                leaseOwners.Clear();
            }
            currentDocumentEpoch = document.documentEpoch;
            if (challengeState.CurrentResult != null) challengeState.OnDocumentChanged(document.documentEpoch, document.revision);
            UpdateTemplateBackdrop(document);
            presentation.UpdateGroundShade(stageMaterial, document);
            HashSet<string> retained = new HashSet<string>(StringComparer.Ordinal);
            foreach (SceneEntity entity in document.entities)
            {
                if (!EditorAssetLibrary.TryGet(entity.assetId, out GrayboxAssetSpec spec)) continue;
                retained.Add(entity.entityId);
                if (!views.TryGetValue(entity.entityId, out GameObject view))
                {
                    view = CreateView(entity, spec);
                    views.Add(entity.entityId, view);
                    viewAssetIds.Add(entity.entityId, entity.assetId);
                }
                else if (!viewAssetIds.TryGetValue(entity.entityId, out string previousAssetId) || previousAssetId != entity.assetId)
                {
                    BoxCollider previousCollider = view.GetComponent<BoxCollider>();
                    if (previousCollider != null) previousCollider.enabled = false;
                    view.SetActive(false);
                    leaseOwners.Remove(entity.entityId);
                    remotePreviews.Remove(entity.entityId);
                    Destroy(view);
                    views.Remove(entity.entityId);
                    viewAssetIds.Remove(entity.entityId);
                    view = CreateView(entity, spec);
                    views.Add(entity.entityId, view);
                    viewAssetIds.Add(entity.entityId, entity.assetId);
                }
                ApplyPose(entity, view.transform, spec);
            }

            List<string> stale = new List<string>();
            foreach (KeyValuePair<string, GameObject> entry in views)
                if (!retained.Contains(entry.Key)) stale.Add(entry.Key);
            foreach (string id in stale)
            {
                Destroy(views[id]);
                views.Remove(id);
                viewAssetIds.Remove(id);
                remotePreviews.Remove(id);
                leaseOwners.Remove(id);
                if (selectedEntityId == id) Select(null);
            }
            if (document.entities.Count == 0) Select(null);
            UpdateSelectionOutline();
        }

        private void UpdateTemplateBackdrop(SpaceDocument document)
        {
            if (document.templateId != JiangnanCourtyardTemplate.TemplateId)
            {
                if (templateBackdrop != null) Destroy(templateBackdrop);
                templateBackdrop = null;
                return;
            }
            if (templateBackdrop != null || !EditorAssetLibrary.TryGet(JiangnanCourtyardTemplate.FarTowerBackdropAssetId,
                    out GrayboxAssetSpec spec)) return;
            templateBackdrop = new GameObject("Template Backdrop · Far Tower (non-editable)");
            templateBackdrop.transform.SetParent(transform, false);
            templateBackdrop.transform.position = new Vector3(0f, 0f, 8f);
            presentation.Build(templateBackdrop.transform, spec.Id, spec, referenceMesh, referenceMaterial);
        }

        private GameObject CreateView(SceneEntity entity, GrayboxAssetSpec spec)
        {
            GameObject root = new GameObject("Editable " + spec.DisplayName + " " + ShortId(entity.entityId));
            root.transform.SetParent(transform, false);
            root.AddComponent<EditableEntityView>().EntityId = entity.entityId;
            BoxCollider collider = root.AddComponent<BoxCollider>();
            collider.center = new Vector3(0f, spec.HeightMeters * 0.5f, 0f);
            collider.size = new Vector3(spec.WidthMeters, spec.HeightMeters, spec.DepthMeters);
            presentation.Build(root.transform, entity.assetId, spec, referenceMesh, referenceMaterial);
            return root;
        }

        private void ApplyPose(SceneEntity entity, Transform view, GrayboxAssetSpec spec)
        {
            view.position = new Vector3(entity.transform.positionMeters.x, entity.transform.positionMeters.y, entity.transform.positionMeters.z);
            view.rotation = Quaternion.Euler(0f, entity.transform.yawDegrees, 0f);
            view.localScale = Vector3.one * entity.transform.uniformScale;
            BoxCollider collider = view.GetComponent<BoxCollider>();
            collider.center = new Vector3(0f, spec.HeightMeters * 0.5f, 0f);
            collider.size = new Vector3(spec.WidthMeters, spec.HeightMeters, spec.DepthMeters);
        }

        private void DrawRemotePreview()
        {
            foreach (RoomWireMessage preview in remotePreviews.Values)
            {
                if (preview.clientId == adapter.ClientId || !EditorAssetLibrary.TryGet(FindAsset(preview.entityId), out GrayboxAssetSpec spec)) continue;
                DrawBounds(spec, preview.transform, new Color(0.16f, 0.7f, 1f, 1f), previewLines);
                message = "远端临时预览（蓝色）：" + ShortId(preview.entityId);
                return;
            }
            if (!dragging && pendingAsset == null) SetOutlineEnabled(previewLines, false);
        }

        private void UpdateSelectionOutline()
        {
            SceneEntity selected = FindEntity(selectedEntityId);
            if (selected == null || !EditorAssetLibrary.TryGet(selected.assetId, out GrayboxAssetSpec spec))
            {
                SetOutlineEnabled(selectionLines, false);
                return;
            }

            DrawBounds(spec, selected.transform, new Color(1f, 0.78f, 0.15f, 1f), selectionLines);
        }

        private LineRenderer[] CreateOutlineLines(string prefix)
        {
            LineRenderer[] lines = new LineRenderer[12];
            for (int index = 0; index < lines.Length; index++)
            {
                GameObject lineObject = new GameObject(prefix + "_" + index);
                lineObject.transform.SetParent(transform, false);
                LineRenderer line = lineObject.AddComponent<LineRenderer>();
                line.useWorldSpace = true;
                line.positionCount = 2;
                line.widthMultiplier = 0.022f;
                line.material = outlineMaterial;
                line.enabled = false;
                lines[index] = line;
            }
            return lines;
        }

        private void DrawBounds(GrayboxAssetSpec spec, EntityTransform pose, Color color, LineRenderer[] lines)
        {
            if (pose == null || lines == null || lines.Length != 12) return;
            float x = spec.WidthMeters * pose.uniformScale * 0.5f;
            float y = spec.HeightMeters * pose.uniformScale;
            float z = spec.DepthMeters * pose.uniformScale * 0.5f;
            Vector3[] corner =
            {
                new Vector3(-x,0f,-z),new Vector3(x,0f,-z),new Vector3(x,0f,z),new Vector3(-x,0f,z),
                new Vector3(-x,y,-z),new Vector3(x,y,-z),new Vector3(x,y,z),new Vector3(-x,y,z)
            };
            int[] from = { 0, 1, 2, 3, 4, 5, 6, 7, 0, 1, 2, 3 };
            int[] to = { 1, 2, 3, 0, 5, 6, 7, 4, 4, 5, 6, 7 };
            Quaternion rotation = Quaternion.Euler(0f, pose.yawDegrees, 0f);
            Vector3 origin = new Vector3(pose.positionMeters.x, pose.positionMeters.y, pose.positionMeters.z);
            for (int index = 0; index < from.Length; index++)
            {
                lines[index].SetPosition(0, origin + rotation * corner[from[index]]);
                lines[index].SetPosition(1, origin + rotation * corner[to[index]]);
                lines[index].startColor = color;
                lines[index].endColor = color;
                lines[index].enabled = true;
            }
        }

        private static void SetOutlineEnabled(LineRenderer[] lines, bool enabled)
        {
            if (lines == null) return;
            foreach (LineRenderer line in lines)
                if (line != null) line.enabled = enabled;
        }

        private bool TryPlacementPlane(Ray ray, float elevationMeters, out Vector3 point)
        {
            Plane floor = new Plane(Vector3.up, new Vector3(0f, elevationMeters, 0f));
            if (floor.Raycast(ray, out float distance)) { point = ray.GetPoint(distance); return true; }
            point = Vector3.zero;
            return false;
        }

        private float SnapPosition(float value)
        {
            return snapToGrid ? Mathf.Round(value / 0.25f) * 0.25f : value;
        }

        private float NormalizeYaw(float value)
        {
            float angle = snapToAngle ? Mathf.Round(value / 15f) * 15f : value;
            angle %= 360f;
            return angle < 0f ? angle + 360f : angle;
        }

        private static float NormalizeYawUnsnapped(float value)
        {
            value %= 360f;
            return value < 0f ? value + 360f : value;
        }

        private void UpdateCamera()
        {
            if (Camera.main == null) return;
            Quaternion rotation = Quaternion.Euler(38f, cameraYaw, 0f);
            Camera.main.transform.position = cameraTarget + rotation * new Vector3(0f, 0f, -cameraDistance);
            Camera.main.transform.LookAt(cameraTarget);
        }

        private void ResetCamera()
        {
            cameraTarget = Vector3.zero;
            cameraDistance = 14f;
            cameraYaw = 0f;
            UpdateCamera();
            message = "视角已重置；仅改变本地相机。";
        }

        private static string ShortId(string id) => string.IsNullOrEmpty(id) ? "—" : id.Substring(0, Math.Min(8, id.Length));

        private int ParsePort()
        {
            if (!int.TryParse(portText, out int port) || port < 1024 || port > 65535) throw new ArgumentException("端口需为 1024–65535 的整数。");
            return port;
        }

        private void TryRun(Action action)
        {
            try { action(); }
            catch (Exception exception) { message = exception.Message; }
        }

        private void SaveWork()
        {
            try
            {
                WorkSaveResult result = adapter.SaveCurrentWork(workStore, UnityWorkStoreFactory.MainWorkId);
                message = result.Succeeded
                    ? "作品已保存；保留最近一次成功版本作为备份。"
                    : "保存失败，现有存档未被覆盖：" + result.Error;
            }
            catch (Exception exception)
            {
                message = "保存失败：" + exception.Message;
            }
        }

        private void LoadWork()
        {
            confirmLoad = false;
            try
            {
                WorkLoadResult result = adapter.LoadWork(workStore, UnityWorkStoreFactory.MainWorkId);
                if (!result.Succeeded)
                {
                    message = "读取失败，当前作品保持不变：" + result.Error;
                    return;
                }

                if (taskObservationMode) ExitTaskObservation();
                message = result.RecoveredFromBackup ? result.Warning : "作品已加载；共享房间已切换到新 epoch。";
            }
            catch (Exception exception)
            {
                message = "读取失败，当前作品保持不变：" + exception.Message;
            }
        }

        private void ResetWork()
        {
            confirmReset = false;
            try
            {
                adapter.ResetWork();
                if (taskObservationMode) ExitTaskObservation();
                message = "已新建空作品；上次成功保存备份仍可读取。";
            }
            catch (Exception exception)
            {
                message = "新建失败：" + exception.Message;
            }
        }

        private void LoadCourtyardReference()
        {
            confirmCourtyardReference = false;
            try
            {
                adapter.LoadCourtyardReference(courtyardBlockedLayout);
                if (taskObservationMode) ExitTaskObservation();
                challengeState.Reset();
                message = courtyardBlockedLayout ? "已载入遮挡起始布局；请调整景石后检查透窗。" : "已载入参考布局；可直接检查透窗借塔。";
            }
            catch (Exception exception) { message = "模板载入失败：" + exception.Message; }
        }

        private void EvaluateChallenge()
        {
            challengeState.Reset();
            try
            {
                SpaceDocument document = adapter.CurrentSnapshot;
                if (document.templateId != JiangnanCourtyardTemplate.TemplateId)
                {
                    message = "请先载入江南小院参考模板，再检查透窗任务。";
                    return;
                }
                ThroughWindowChallengeConfig config = JiangnanCourtyardTemplate.CreateChallengeConfig(document);
                if (!taskObservationMode || taskObservationCamera == null)
                {
                    message = "请先进入院内观察模式，再从当前视点检查透窗任务。";
                    return;
                }
                Vector3 observerPosition = taskObservationCamera.transform.position;
                Vector3 observerForward = taskObservationCamera.transform.forward;
                float observerYaw = Mathf.Atan2(observerForward.x, observerForward.z) * Mathf.Rad2Deg;
                float observerPitch = Mathf.Asin(Mathf.Clamp(observerForward.y, -1f, 1f)) * Mathf.Rad2Deg;
                PositionMeters observer = new PositionMeters(observerPosition.x, observerPosition.y, observerPosition.z);
                challengeState.Evaluate(config, observer, observerYaw, observerPitch, JiangnanCourtyardTemplate.CreateOcclusionProxies(document),
                    document.documentEpoch, document.revision);
                message = "透窗检查完成：" + challengeState.CurrentResult.Explanation;
            }
            catch (Exception exception) { message = "任务检查失败：" + exception.Message; }
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused && taskObservationMode) ExitTaskObservation();
            if (!focused && pendingOperation != Operation.None) FinishPending(true, "窗口失去焦点，预览已取消。");
            if (!focused && pendingAsset != null)
            {
                pendingAsset = null;
                pendingTransform = null;
                pendingSupportEntityId = null;
                hasPreviewPosition = false;
                SetOutlineEnabled(previewLines, false);
                message = "窗口失去焦点，未确认的资产放置已取消。";
            }
        }

        private void OnDestroy()
        {
            if (adapter != null)
            {
                adapter.SnapshotChanged -= OnSnapshotChanged;
                adapter.MessageReceived -= OnRoomMessage;
            }
            if (templateBackdrop != null) Destroy(templateBackdrop);
            if (outlineMaterial != null) Destroy(outlineMaterial);
            if (stageMaterial != null) Destroy(stageMaterial);
            if (ownsPresentation) presentation?.Dispose();
        }

        private enum Operation { None, Move, Transform, Delete }
    }

    public sealed class EditableEntityView : MonoBehaviour
    {
        public string EntityId { get; set; }
    }
}
