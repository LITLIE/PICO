using System;
using System.Collections.Generic;
using Jiangnan.Domain;
using Jiangnan.Persistence;
using UnityEngine;

namespace Jiangnan.Networking
{
    public sealed partial class RoomGrayboxView : MonoBehaviour
    {
        [SerializeField] private Transform referenceCube;
        [SerializeField] private GrayboxRoomAdapter adapter;

        private readonly Dictionary<string, GameObject> views = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> viewAssetIds = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, RoomWireMessage> remotePreviews = new Dictionary<string, RoomWireMessage>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> leaseOwners = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly SpaceRules placementRules = new SpaceRules(-6f, 6f, -6f, 6f, 60, EditorAssetLibrary.Catalog);
        private WorkStore workStore;
        private EditorMenuLayout menuLayout => new EditorMenuLayout(Screen.width, Screen.height, UiScale,
            sidebarWidth, sidebarCollapsed, pendingAsset != null, networkPanelExpanded, helpExpanded);
        private Rect panel
        {
            get
            {
                EditorMenuLayout layout = menuLayout;
                return new Rect(EditorMenuLayout.Margin, layout.ContentTop, layout.SidebarWidth, layout.ContentHeight);
            }
        }
        private float UiScale => manualUiScale > 0f ? manualUiScale : Mathf.Clamp(Screen.dpi / 96f, 1f, 1.5f);
        private float LogicalWidth => menuLayout.Width;
        private float LogicalHeight => Screen.height / UiScale;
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
        private Vector2 messageScroll;
        private bool helpExpanded;
        private Vector2 propertyScroll;
        private readonly List<string> recentAssetIds = new List<string>();
        private AssetThumbnailCache thumbnails;
        private string assetSearchText = "";
        private AssetLibraryCategory assetCategory;
        private float sidebarWidth = 386f;
        private bool sidebarCollapsed;
        private bool resizingSidebar;
        private bool networkPanelExpanded;
        private bool detailsExpanded;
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
        private bool wasJoining;
        private bool hasPreviewPosition;
        private GrayboxAssetSpec pendingAsset;
        private string pendingSupportEntityId;
        private string currentDocumentEpoch;
        private string savedDocumentEpoch;
        private long savedRevision = -1;
        private long documentRevision;
        private Vector3 cameraTarget;
        private float cameraDistance = 14f;
        private float cameraYaw;
        private SpaceDocument visibleDocument;
        private Rect lastViewArea;
        private Vector2 panelScroll;
        private WorldStage worldStage;
        private bool extending;
        private string pendingWorldAction;
        private bool worldOverview;
        private Vector3 stageCenter;
        private Vector3 RenderOrigin => worldStage?.Origin ?? Vector3.zero;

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
            if (Camera.main != null && Camera.main.GetComponent<AudioListener>() == null) Camera.main.gameObject.AddComponent<AudioListener>();
            referenceCube.gameObject.SetActive(false);
            stageMaterial = RegisteredAssetPresentation.CreateSolidMaterial();
            thumbnails = new AssetThumbnailCache(presentation, referenceMesh, referenceMaterial);
            Transform ground = transform.Find("Ground");
            worldStage = new WorldStage(transform, ground?.gameObject, referenceMesh, stageMaterial ?? referenceMaterial, Camera.main);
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
            adapter.WorldPreviewChanged += OnSnapshotChanged;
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
                CancelPlan();
                if (streetVisit) ExitTaskObservation();
                StopExtending();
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
            if (wasJoining && !adapter.IsJoining || wasConnected && !isConnected) message = adapter.Status;
            wasJoining = adapter.IsJoining;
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
            FitEditorCamera();
            UpdateParadeView();
            ProcessPointer();
            ProcessKeyboard();
            DrawPlanPreview();
            if (!dragging && pendingAsset == null) DrawRemotePreview();
            if (!scriptedSmoke && !sidebarCollapsed && !networkPanelExpanded && activeTab == DeskTab.Library) UpdateAssetThumbnails();
        }

        private void StopExtending()
        {
            extending = false;
            worldStage?.Preview(0, 0, false);
        }

        private void DrawWorldTools(bool open)
        {
            GUI.enabled = adapter.IsReady && !taskObservationMode;
            GUILayout.BeginHorizontal();
            bool dusk = visibleDocument.environmentPreset == WorldMap.Dusk;
            if (GUILayout.Button(dusk ? "薄暮 · 切晴昼" : "晴昼 · 切薄暮"))
                TryRun(() => adapter.SetSky(dusk ? WorldMap.Day : WorldMap.Dusk));
            if (open)
            {
                GUI.enabled &= pendingAsset == null && pendingOperation == Operation.None;
                if (GUILayout.Button(extending ? "结束铺地" : "沿边铺地"))
                {
                    if (extending) StopExtending();
                    else { CancelPlan(); extending = true; message = "指向边缘空地，单击添加 10 米地块。"; }
                }
            }
            GUILayout.EndHorizontal();
            if (open)
            {
                GUI.enabled = !taskObservationMode;
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("全景")) ResetCamera();
                if (GUILayout.Button("局部编辑")) { cameraDistance = 16f; UpdateCamera(); }
                if (GUILayout.Button("近景预算 " + worldStage.ResidentLimit))
                {
                    worldStage.ResidentLimit = worldStage.ResidentLimit >= 640 ? 160 : worldStage.ResidentLimit * 2;
                    RefreshStage();
                }
                GUILayout.EndHorizontal();
            }
            GUI.enabled = adapter.CanControlWork && !taskObservationMode;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("新建 50 米世界")) pendingWorldAction = "new";
            if (GUILayout.Button(open ? "读取庭院" : "读取世界")) pendingWorldAction = "load";
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("长安风古街")) pendingWorldAction = "changan";
            if (GUILayout.Button("现代街区")) pendingWorldAction = "city";
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("锦市灯会 · 演示")) pendingWorldAction = "exhibition";
            if (GUILayout.Button("读取灯会存档")) pendingWorldAction = "resume_exhibition";
            GUILayout.EndHorizontal();
            if (visibleDocument.documentId == StreetKit.ExhibitionId && GUILayout.Button("读取普通世界存档")) pendingWorldAction = "resume_world";
            if (!open && GUILayout.Button("另存为扩建世界")) pendingWorldAction = "copy";
            if (pendingWorldAction != null)
            {
                confirmLoad = confirmReset = confirmCourtyardReference = false;
                GUILayout.Label(pendingWorldAction == "copy" ? "复制当前庭院并写入世界存档，原庭院存档保留。" : "切换作品会丢失未保存的修改。");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("确认切换"))
                {
                    string action = pendingWorldAction;
                    pendingWorldAction = null;
                    if (action == "load") LoadSlot(open ? UnityWorkStoreFactory.MainWorkId : UnityWorkStoreFactory.WorldWorkId);
                    else if (action == "resume_exhibition") LoadSlot(UnityWorkStoreFactory.ExhibitionWorkId);
                    else if (action == "resume_world") LoadSlot(UnityWorkStoreFactory.WorldWorkId);
                    else TryRun(() =>
                    {
                        if (action == "exhibition")
                        {
                            adapter.CreateExhibition();
                            OpenPlanning();
                            message = "锦市灯会 · 向下滚动规划页定位三件作品。保存写入独立灯会存档。";
                            return;
                        }
                        if (action == "changan" || action == "city")
                        {
                            adapter.CreateStreet(action == "city");
                            message = "已载入街区。打开规划页绘路，或选点进入街面。";
                            return;
                        }
                        adapter.CreateOpenWorld(action == "copy");
                        if (action == "copy") SaveWork();
                        else message = "已新建 50 米世界，可沿边铺地。";
                    });
                }
                if (GUILayout.Button("取消切换")) pendingWorldAction = null;
                GUILayout.EndHorizontal();
            }
            GUI.enabled = true;
        }

        private void DrawWorkTools()
        {
            GUILayout.BeginHorizontal();
            snapToGrid = GUILayout.Toggle(snapToGrid, "网格吸附", "Button");
            snapToAngle = GUILayout.Toggle(snapToAngle, "角度吸附", "Button");
            if (!taskObservationMode && GUILayout.Button("重置视角", GUILayout.Width(78f))) ResetCamera();
            GUILayout.EndHorizontal();
            GUILayout.Label("视角：滚轮缩放 · 中键拖动平移 · 放置预览可用 Q/E 与 +/− 调整 · Esc 取消");

            SpaceDocument document = visibleDocument;
            bool open = WorldMap.IsOpen(document);
            if (open && GUILayout.Button(streetVisit ? "退出街面观察" : "街区规划与现场反馈"))
            {
                if (streetVisit) ExitTaskObservation();
                else OpenPlanning();
            }
            DrawWorldTools(open);
            GUILayout.Label(open ? "地块 " + worldStage.ActiveTileCount + " / " + document.tiles.Count + "   近景物件 " + worldStage.DetailCount +
                " / " + document.entities.Count : "庭院物件 " + document.entities.Count + " / 60");
            GUILayout.BeginHorizontal();
            GUI.enabled = !taskObservationMode && adapter.CanControlWork;
            if (GUILayout.Button(open ? "读取世界" : "读取庭院")) { confirmLoad = !confirmLoad; confirmReset = false; pendingWorldAction = null; }
            if (GUILayout.Button(open ? "清空物件" : "新建空院")) { confirmReset = !confirmReset; confirmLoad = false; pendingWorldAction = null; }
            GUI.enabled = !taskObservationMode && adapter.CanControlWork;
            GUILayout.EndHorizontal();
            if (confirmLoad || confirmReset)
            {
                GUILayout.Label(confirmLoad ? "读取存档会替换当前作品，未保存的修改将丢失。" : "新建会清除当前布局，保留上次存档。");
                GUILayout.BeginHorizontal();
                if (confirmLoad && GUILayout.Button("确认读取")) LoadWork();
                if (confirmReset && GUILayout.Button("确认新建")) ResetWork();
                if (GUILayout.Button("取消")) { confirmLoad = false; confirmReset = false; }
                GUILayout.EndHorizontal();
            }
            GUI.enabled = true;

            if (!adapter.IsReady && GUILayout.Button("保留已确认状态为独立离线副本")) TryRun(adapter.UseOfflineCopy);
            GUI.enabled = !taskObservationMode && adapter.CanControlWork;
            if (GUILayout.Button("载入江南小院参考布局")) confirmCourtyardReference = true;
            if (confirmCourtyardReference)
            {
                courtyardBlockedLayout = GUILayout.Toggle(courtyardBlockedLayout, "载入被景石遮挡的起始布局", "Button");
                if (GUILayout.Button("确认载入模板")) LoadCourtyardReference();
                if (GUILayout.Button("取消模板载入")) confirmCourtyardReference = false;
            }
            GUI.enabled = true;
            if (open) return;
            if (taskObservationMode)
            {
                if (GUILayout.Button("退出院内观察")) ExitTaskObservation();
                if (GUILayout.Button("重置观察点")) ResetTaskObservationPose();
                GUILayout.Label("PC 参考观察点：WASD 移动 · 按住鼠标右键转向 · PgUp/PgDn 升降");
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

        }

        private void DrawSelectedEntityControls(float contentWidth)
        {
            SceneEntity selectedEntity = FindEntity(selectedEntityId);
            if (selectedEntity == null) return;

            EntityTransform pose = selectedEntity.transform;
            string name = EditorAssetLibrary.TryGet(selectedEntity.assetId, out GrayboxAssetSpec spec)
                ? spec.DisplayName : selectedEntity.assetId;
            GUILayout.Label(name + " · " + ShortId(selectedEntity.entityId), GUI.skin.box, GUILayout.Width(contentWidth));
            GUILayout.Label("位置　" + pose.positionMeters.x.ToString("0.00") + " / " + pose.positionMeters.y.ToString("0.00") +
                " / " + pose.positionMeters.z.ToString("0.00") + "m");
            GUILayout.Label("朝向　" + pose.yawDegrees.ToString("0") + "°　　比例　" + pose.uniformScale.ToString("0.00"));
            bool priorEnabled = GUI.enabled;
            GUI.enabled = priorEnabled && adapter.IsReady && !taskObservationMode;
            if (selectedEntity.craft?.kind > 0) DrawCraftControls(selectedEntity, contentWidth);
            if (WorldMap.IsOpen(visibleDocument) && GUILayout.Button(string.IsNullOrEmpty(selectedEntity.groupId) ? "加入街坊规划" : "选中所在街坊"))
                SelectBlock(selectedEntity);

            string overlap = GetOverlapWarning(selectedEntity.assetId, pose, selectedEntity.entityId);
            if (!string.IsNullOrEmpty(overlap)) GUILayout.Label(overlap);
            if (EditorAssetLibrary.Catalog.TryGet(selectedEntity.assetId, out AssetDefinition supportAsset) &&
                supportAsset.TopSupportSurface != PlacementSurfaceMask.None &&
                EditorAssetLibrary.Catalog.TryGet(selectedAssetId, out AssetDefinition placingAsset) &&
                (placingAsset.AllowedSupportSurfaces & supportAsset.TopSupportSurface) != 0)
            {
                placeOnSelectedSupportSurface = GUILayout.Toggle(placeOnSelectedSupportSurface,
                    "在此物件的支撑面上放置", "Button");
            }
            else placeOnSelectedSupportSurface = false;

            if (leaseOwners.TryGetValue(selectedEntity.entityId, out string owner))
                GUILayout.Label(owner == adapter.ClientId ? "本人正在编辑" : owner == "pc" ? "PC 正在编辑" : "PICO 正在编辑");

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("复制")) DuplicateSelected();
            if (GUILayout.Button("删除")) DeleteSelected();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("← 左移")) Nudge(-0.25f, 0f, 0f, 0f);
            if (GUILayout.Button("右移 →")) Nudge(0.25f, 0f, 0f, 0f);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("↑ 前移")) Nudge(0f, 0.25f, 0f, 0f);
            if (GUILayout.Button("↓ 后移")) Nudge(0f, -0.25f, 0f, 0f);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("转 -15°")) Nudge(0f, 0f, -15f, 0f);
            if (GUILayout.Button("转 +15°")) Nudge(0f, 0f, 15f, 0f);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("缩小")) Nudge(0f, 0f, 0f, -0.1f);
            if (GUILayout.Button("放大")) Nudge(0f, 0f, 0f, 0.1f);
            GUILayout.EndHorizontal();
            GUI.enabled = priorEnabled;
        }

        private void SetAssetCategory(AssetLibraryCategory category)
        {
            if (category == AssetLibraryCategory.Imported) TryRun(adapter.RequestModelLibrary);
            if (assetCategory == category) return;
            assetCategory = category;
            assetScroll = Vector2.zero;
        }

        private List<GrayboxAssetSpec> GetVisibleAssets()
        {
            EditorAssetLibraryFilter.Filter(EditorAssetLibrary.Items, visibleAssets, assetCategory, assetSearchText,
                recentAssetIds, adapter.CanUseAsset);
            return visibleAssets;
        }

        private void ProcessPointer()
        {
            if (!adapter.IsReady || Camera.main == null) return;
            Vector3 pointerPosition = Input.mousePosition;
            Vector2 pointerGui = new Vector2(pointerPosition.x / UiScale, LogicalHeight - pointerPosition.y / UiScale);
            Rect visiblePanel = panel;
            if (resizingSidebar)
            {
                if (Input.GetMouseButton(0))
                {
                    float availableWidth = Mathf.Max(0f, LogicalWidth - 24f);
                    float minimumWidth = Mathf.Min(340f, availableWidth);
                    float maximumWidth = Mathf.Min(520f, availableWidth);
                    sidebarWidth = Mathf.Clamp(pointerGui.x - 12f, minimumWidth, maximumWidth);
                }
                else resizingSidebar = false;
                return;
            }
            if (!sidebarCollapsed && Input.GetMouseButtonDown(0) &&
                Mathf.Abs(pointerGui.x - visiblePanel.xMax) <= 8f && pointerGui.y >= visiblePanel.yMin && pointerGui.y <= visiblePanel.yMax)
            {
                resizingSidebar = true;
                return;
            }
            if (IsPointerOverEditorUi(pointerGui))
            {
                if (pendingOperation != Operation.None && Input.GetMouseButtonUp(0))
                    FinishPending(true, "在界面内释放鼠标，未提交的场景拖动已取消。");
                return;
            }
            ProcessCameraInput();
            if (planMode != PlanMode.None) { ProcessPlanPointer(); return; }
            if (extending)
            {
                Ray pointerRay = Camera.main.ScreenPointToRay(Input.mousePosition);
                if (!TryPlacementPlane(pointerRay, 0, out Vector3 target)) { worldStage.Preview(0, 0, false); return; }
                int x = WorldMap.TileAt(target.x), z = WorldMap.TileAt(target.z);
                bool valid = WorldMap.CanExtend(visibleDocument, x, z);
                worldStage.Preview(x, z, valid);
                message = valid ? $"铺设地块 ({x}, {z}) · 单击确认，Esc 结束" : "指向地图外沿的相邻空地 · Esc 结束铺地";
                if (valid && Input.GetMouseButtonDown(0)) TryRun(() => adapter.ExtendTile(x, z));
                return;
            }

            if (pendingAsset != null)
            {
                Vector3 screen = Input.mousePosition;
                if (TryPlacementPlane(Camera.main.ScreenPointToRay(screen), pendingTransform.positionMeters.y, out Vector3 floor))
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

                        CommitAssetPlacement();
                    }
                }
                return;
            }

            if (Input.GetMouseButtonDown(0))
            {
                Vector3 screen = Input.mousePosition;
                Ray ray = Camera.main.ScreenPointToRay(screen);
                if (Physics.Raycast(ray, out RaycastHit hit) && hit.collider.GetComponentInParent<EditableEntityView>() is EditableEntityView selectable)
                {
                    Select(selectable.EntityId);
                    BeginLease(Operation.Move, selectable.EntityId, null);
                    if (TryPlacementPlane(ray, selectable.transform.position.y, out Vector3 floor))
                    {
                        dragOffset = new Vector3(selectable.transform.position.x - floor.x, 0f, selectable.transform.position.z - floor.z) + RenderOrigin;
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

        private void CommitAssetPlacement()
        {
            string assetId = pendingAsset.Id;
            EntityTransform committedPose = pendingTransform.Clone();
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
                message = string.IsNullOrEmpty(overlapWarning) ? "已提交放置。" : "已提交放置。" + overlapWarning;
            }
            catch (Exception exception) { message = exception.Message; }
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
                camera.ResetProjectionMatrix();
                lastViewArea = default;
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
            Vector2 guiMouse = new Vector2(Input.mousePosition.x / UiScale, LogicalHeight - Input.mousePosition.y / UiScale);
            if (!textInputFocused && Input.GetMouseButton(1) && !IsPointerOverEditorUi(guiMouse))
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
                if (streetVisit)
                {
                    if (direction.sqrMagnitude > 0) MoveStreetObserver(position - previousPosition);
                    return;
                }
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
            bool leavingStreet = streetVisit;
            if (streetVisit)
            {
                streetVisit = false;
                if (adapter.IsReady) TryRun(() => adapter.UpdateVisitorPose(false, default));
                RefreshStage();
            }
            taskObservationMode = false;
            taskObservationCamera = null;
            UpdateCamera();
            if (leavingStreet) { sidebarCollapsed = false; message = "已返回街区规划。"; return; }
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
            Vector2 gui = new Vector2(screen.x / UiScale, LogicalHeight - screen.y / UiScale);
            bool overPanel = IsPointerOverEditorUi(gui);
            if (!overPanel && Input.mouseScrollDelta.y != 0f)
            {
                cameraDistance = WorldMap.IsOpen(visibleDocument) ? Mathf.Clamp(cameraDistance * Mathf.Pow(.86f, Input.mouseScrollDelta.y),
                    4f, 2f / WorldMap.OverviewScale(visibleDocument)) : Mathf.Clamp(cameraDistance - Input.mouseScrollDelta.y * 0.9f, 5f, 32f);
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

        internal bool CanUndoEdit => adapter.HasKnownUndoTarget && !taskObservationMode;

        internal void UndoEdit()
        {
            if (!adapter.IsReady)
            {
                message = adapter.IsJoining ? "正在同步，完成后再撤销。" : "已断开连接，请重新加入或保留离线副本。";
                return;
            }
            if (!CanUndoEdit)
            {
                message = taskObservationMode ? "请先退出观察，再撤销编辑。" : "当前没有已确认的本人操作可以撤销。";
                return;
            }
            TryRun(() => message = adapter.UndoLatest() ?? (adapter.CanControlWork
                ? "已撤销本人最近一次修改。" : "已请求撤销，等待主持端确认。"));
        }

        private void ProcessKeyboard()
        {
            if (scriptedSmoke) return;
            if (textInputFocused) return;
            if (planMode != PlanMode.None)
            {
                if (Input.GetKeyDown(KeyCode.Escape)) CancelPlan();
                else if (Input.GetKeyDown(KeyCode.Return)) ConfirmPlan();
                return;
            }
            if (Input.GetKeyDown(KeyCode.Escape))
            {
                if (extending) { StopExtending(); message = "已结束铺地。"; return; }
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
            bool control = Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
            if (control && Input.GetKeyDown(KeyCode.Z))
            {
                UndoEdit();
                return;
            }
            if (!adapter.IsReady) return;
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
            CancelPlan();
            StopExtending();
            if (current.entities.Count >= placementRules.ForDocument(current).EntityLimit) { message = "已达到庭院物件上限。"; return; }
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
            RememberRecentAsset(asset.Id);
            pendingTransform = new EntityTransform
            {
                positionMeters = new PositionMeters(SnapPosition(cameraTarget.x), placementHeight, SnapPosition(cameraTarget.z)),
                yawDegrees = NormalizeYaw(0f),
                uniformScale = 1f
            };
            hasPreviewPosition = false;
            message = "移动鼠标到场地内查看预览，点击确认放置，Esc 取消。";
        }

        private void RememberRecentAsset(string assetId)
        {
            EditorAssetLibraryFilter.Remember(recentAssetIds, assetId);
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
            if (visibleDocument.entities.Count >= placementRules.ForDocument(visibleDocument).EntityLimit) { message = "已达到庭院物件上限。"; return; }
            if (!EditorAssetLibrary.TryGet(entity.assetId, out GrayboxAssetSpec spec)) { message = "对象资产不在当前目录。"; return; }
            EntityTransform pose = entity.transform.Clone();
            pose.yawDegrees = NormalizeYaw(pose.yawDegrees);
            float xStep = spec.WidthMeters * pose.uniformScale + 0.25f;
            float zStep = spec.DepthMeters * pose.DepthScale + 0.25f;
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
                string copyId = adapter.Duplicate(entity, pose);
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
            if (selectedEntityId != entityId) propertyScroll = Vector2.zero;
            selectedEntityId = entityId;
            SceneEntity entity = FindEntity(entityId);
            if (entity != null)
            {
                selectedAssetId = entity.assetId;
                if (!menuLayout.SeparateProperties && !networkPanelExpanded && !taskObservationMode) activeTab = DeskTab.Properties;
            }
            UpdateSelectionOutline();
        }

        private SceneEntity FindEntity(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            if (visibleDocument == null) return null;
            foreach (SceneEntity entity in visibleDocument.entities)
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
            return placementRules.ForDocument(visibleDocument).ValidateTransform(asset, pose, visibleDocument.entities, ignoredEntityId);
        }

        private string GetOverlapWarning(string assetId, EntityTransform pose, string ignoredEntityId = null)
        {
            if (!EditorAssetLibrary.Catalog.TryGet(assetId, out AssetDefinition asset)) return null;
            return placementRules.GetOverlapWarning(asset, pose, visibleDocument.entities, ignoredEntityId);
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
                    ? roomMessage.commandType == EditCommandType.Undo ? "撤销已确认 · 修订 " + roomMessage.revision : "修改已确认 · 修订 " + roomMessage.revision
                    : "编辑被拒绝：" + roomMessage.reason;
            }
        }

        private void OnSnapshotChanged(SpaceDocument document)
        {
            SceneEntity changed = Workshop.ChangedSurface(visibleDocument, document);
            visibleDocument = document;
            if (!string.IsNullOrEmpty(currentDocumentEpoch) && currentDocumentEpoch != document.documentEpoch)
            {
                CancelPlan();
                if (streetVisit) ExitTaskObservation();
                if (activeTab == DeskTab.Plan && !WorldMap.IsOpen(document)) activeTab = DeskTab.Work;
                StopExtending();
                pendingWorldAction = null;
                confirmCourtyardReference = confirmLoad = confirmReset = false;
                promptTarget = null;
                propertyScroll = Vector2.zero;
                cameraTarget = Vector3.zero;
                paradeOffset = 0;
                cameraDistance = WorldMap.IsOpen(document) ? 1.1f / WorldMap.OverviewScale(document) : 14f;
                pendingAsset = null;
                pendingTransform = null;
                pendingSupportEntityId = null;
                hasPreviewPosition = false;
                SetOutlineEnabled(previewLines, false);
                if (pendingOperation != Operation.None) ClearPending(false);
                leaseOwners.Clear();
            }
            currentDocumentEpoch = document.documentEpoch;
            documentRevision = document.revision;
            if (challengeState.CurrentResult != null) challengeState.OnDocumentChanged(document.documentEpoch, document.revision);
            if (changed != null)
            {
                if (views.TryGetValue(changed.entityId, out GameObject station))
                    WorkshopVisual.Sync(station, changed, referenceMesh, referenceMaterial, adapter.ClientId);
                return;
            }
            UpdateTemplateBackdrop(document);
            RefreshStage();
            if (!taskObservationMode) UpdateCamera();
        }

        private void RefreshStage()
        {
            SpaceDocument document = visibleDocument;
            worldOverview = !streetVisit && WorldMap.IsOpen(document) && cameraDistance >= 34f;
            stageCenter = WorldStage.TileCenter(cameraTarget);
            worldStage.Refresh(document, stageCenter, stageCenter, 4, !streetVisit, worldOverview);
            presentation.UpdateGroundShade(stageMaterial, document, new Vector2(stageCenter.x, stageCenter.z), worldOverview ? 60f : 36f);
            HashSet<string> retained = new HashSet<string>(StringComparer.Ordinal);
            foreach (SceneEntity entity in document.entities)
            {
                if (WorldMap.IsOpen(document) && !worldStage.IsDetailed(entity.entityId)) continue;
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
                WorkshopVisual.Sync(view, entity, referenceMesh, referenceMaterial, adapter.ClientId);
            }

            List<string> stale = new List<string>();
            foreach (KeyValuePair<string, GameObject> entry in views)
                if (!retained.Contains(entry.Key)) stale.Add(entry.Key);
            foreach (string id in stale)
            {
                views[id].SetActive(false);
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
            view.position = new Vector3(entity.transform.positionMeters.x, entity.transform.positionMeters.y, entity.transform.positionMeters.z) - RenderOrigin;
            view.rotation = Quaternion.Euler(0f, entity.transform.yawDegrees, 0f);
            view.localScale = new Vector3(entity.transform.uniformScale, entity.transform.uniformScale, entity.transform.DepthScale);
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
            float z = spec.DepthMeters * pose.DepthScale * 0.5f;
            Vector3[] corner =
            {
                new Vector3(-x,0f,-z),new Vector3(x,0f,-z),new Vector3(x,0f,z),new Vector3(-x,0f,z),
                new Vector3(-x,y,-z),new Vector3(x,y,-z),new Vector3(x,y,z),new Vector3(-x,y,z)
            };
            int[] from = { 0, 1, 2, 3, 4, 5, 6, 7, 0, 1, 2, 3 };
            int[] to = { 1, 2, 3, 0, 5, 6, 7, 4, 4, 5, 6, 7 };
            Quaternion rotation = Quaternion.Euler(0f, pose.yawDegrees, 0f);
            Vector3 origin = new Vector3(pose.positionMeters.x, pose.positionMeters.y, pose.positionMeters.z) - RenderOrigin;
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
            if (floor.Raycast(ray, out float distance)) { point = ray.GetPoint(distance) + RenderOrigin; return true; }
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

        private void FitEditorCamera()
        {
            EditorMenuLayout layout = menuLayout;
            float left = sidebarCollapsed && !networkPanelExpanded ? 0f : panel.xMax + EditorMenuLayout.Gap;
            float right = layout.SeparateProperties && FindEntity(selectedEntityId) != null
                ? GetPropertiesDrawerRect().x - EditorMenuLayout.Gap : layout.Width;
            Rect area = Rect.MinMaxRect(left, layout.ContentTop, right, layout.FooterTop);
            Rect pixels = new Rect(area.position * UiScale, area.size * UiScale);
            Camera camera = Camera.main;
            if (camera == null || pixels == lastViewArea) return;
            lastViewArea = pixels;
            camera.ResetProjectionMatrix();
            Matrix4x4 projection = camera.projectionMatrix;
            // Keep full-screen rendering and ray picking on the same off-axis projection.
            float available = Mathf.Min(pixels.width / (Screen.height * 1.45f), pixels.height / (Screen.height * 0.94f));
            projection.m00 *= Mathf.Clamp(available, 0.28f, 1f);
            projection.m11 *= Mathf.Clamp(available, 0.28f, 1f);
            projection.m02 = 1f - pixels.center.x * 2f / Screen.width;
            projection.m12 = pixels.center.y * 2f / Screen.height - 1f;
            camera.projectionMatrix = projection;
        }

        private void UpdateCamera()
        {
            if (Camera.main == null) return;
            bool open = WorldMap.IsOpen(visibleDocument);
            if (open && (WorldStage.TileCenter(cameraTarget) != stageCenter || worldOverview != (cameraDistance >= 34f))) RefreshStage();
            float pitch = planMode != PlanMode.None ? 89.95f : open && worldOverview ? 65f : cameraDistance < 4 ? 12f : 38f;
            Quaternion rotation = Quaternion.Euler(pitch, cameraYaw, 0f);
            Vector3 center = cameraTarget - RenderOrigin;
            if (planMode == PlanMode.None) center += rotation * Vector3.right * paradeOffset;
            Camera camera = Camera.main;
            float far = Mathf.Max(150f, cameraDistance * 3f);
            if (camera.farClipPlane != far) { camera.farClipPlane = far; lastViewArea = default; }
            camera.transform.position = center + rotation * new Vector3(0f, 0f, -cameraDistance);
            camera.transform.LookAt(center);
        }

        private void ResetCamera()
        {
            cameraTarget = Vector3.zero;
            cameraDistance = WorldMap.IsOpen(visibleDocument) ? 1.1f / WorldMap.OverviewScale(visibleDocument) : 14f;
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
            if (!adapter.CanControlWork)
            {
                message = "当前端没有作品保存权限；请由 PC 主持端保存。";
                return;
            }
            if (taskObservationMode)
            {
                message = "先退出院内观察，再保存作品。";
                return;
            }
            try
            {
                WorkSaveResult result = adapter.SaveCurrentWork(workStore, UnityWorkStoreFactory.SlotFor(visibleDocument));
                if (result.Succeeded)
                {
                    savedDocumentEpoch = currentDocumentEpoch;
                    savedRevision = documentRevision;
                }
                message = result.Succeeded
                    ? "作品已保存；保留最近一次成功版本作为备份。"
                    : "保存失败，现有存档未被覆盖：" + result.Error;
            }
            catch (Exception exception)
            {
                message = "保存失败：" + exception.Message;
            }
        }

        private string SaveStateLabel()
        {
            return savedDocumentEpoch == currentDocumentEpoch && savedRevision == documentRevision
                ? "已保存 r" + savedRevision
                : "有未保存修改";
        }

        private void LoadWork()
        {
            LoadSlot(UnityWorkStoreFactory.SlotFor(visibleDocument));
        }

        private void LoadSlot(string slot)
        {
            confirmLoad = false;
            try
            {
                WorkLoadResult result = adapter.LoadWork(workStore, slot);
                if (!result.Succeeded)
                {
                    message = "读取失败，当前作品保持不变：" + result.Error;
                    return;
                }

                if (taskObservationMode) ExitTaskObservation();
                if (!result.RecoveredFromBackup) { savedDocumentEpoch = currentDocumentEpoch; savedRevision = documentRevision; }
                message = result.RecoveredFromBackup ? result.Warning : "已读取作品。";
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
                adapter.WorldPreviewChanged -= OnSnapshotChanged;
                adapter.MessageReceived -= OnRoomMessage;
            }
            if (templateBackdrop != null) Destroy(templateBackdrop);
            if (deskSkin != null) Destroy(deskSkin);
            if (buttonFill != null) Destroy(buttonFill);
            if (hoverFill != null) Destroy(hoverFill);
            if (activeFill != null) Destroy(activeFill);
            if (insetFill != null) Destroy(insetFill);
            if (outlineMaterial != null) Destroy(outlineMaterial);
            worldStage?.Dispose();
            if (stageMaterial != null) Destroy(stageMaterial);
            thumbnails?.Dispose();
            if (ownsPresentation) presentation?.Dispose();
        }

        private enum Operation { None, Move, Transform, Delete }
    }

    public sealed class EditableEntityView : MonoBehaviour
    {
        public string EntityId { get; set; }
    }
}
