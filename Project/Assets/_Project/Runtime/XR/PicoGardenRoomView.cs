using System;
using System.Collections.Generic;
using Jiangnan.Domain;
using Jiangnan.Networking;
using Jiangnan.Persistence;
using UnityEngine;
using UnityEngine.XR;

namespace Jiangnan.XR
{
    public sealed partial class PicoGardenRoomView : MonoBehaviour
    {
        private const float MiniatureScale = 1f / 15f;
        private const float RayDistance = 30f;
        private const int InteractionLayers = ~((1 << XrGardenMotor.TraversalLayer) | (1 << 2));
        private const float GridStep = 0.25f;
        private const float ObjectAngleStep = 30f;
        private const float SnapTurnDegrees = 30f;
        private const float LeaseRenewalSeconds = 1f;
        private const int StatusMaximumLineUnits = 44;
        private const int StatusHintMaximumLines = 2;
        private const string HostKeyPrefix = "host_key_";
        private const string LibraryRowPrefix = "library_item_";
        private const float LibraryRowStep = 0.078f;
        private const float LibraryRowTop = 0.190f;
        private const int LibraryRows = 5;
        private const int LibraryPage = 4;
        private static readonly string[] CategoryActions = { "library_all", "library_structure", "library_landscape", "library_furniture", "library_imported", "library_recent" };
        private static readonly string[] CategoryLabels = { "全部", "结构", "景观", "家具", "自制", "最近" };
        private static readonly string[] MenuPageNames = { "对象编辑", "沙盘与吸附", "任务与连接", "漫游与引导", "模型库", "开放世界", "街区与反馈", "工坊与作品", "现场制作" };

        [SerializeField] private GrayboxRoomAdapter adapter;
        [SerializeField] private Camera trackingCamera;
        [SerializeField] private Transform xrOrigin;
        [SerializeField] private Transform yardRoot;
        [SerializeField] private Mesh sharedCubeMesh;
        [SerializeField] private Material sharedCubeMaterial;

        private readonly Dictionary<string, GameObject> entityViews = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> entityAssetIds = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<Collider, string> entityByCollider = new Dictionary<Collider, string>();
        private readonly Dictionary<Collider, string> buttonByCollider = new Dictionary<Collider, string>();
        private readonly List<string> staleEntityIds = new List<string>();
        private readonly List<string> staleRemotePreviewIds = new List<string>();
        private readonly List<GrayboxAssetSpec> assets = new List<GrayboxAssetSpec>();
        private readonly List<GameObject> menuPages = new List<GameObject>();
        private readonly Dictionary<string, TextMesh> buttonLabels = new Dictionary<string, TextMesh>(StringComparer.Ordinal);
        private readonly List<GrayboxAssetSpec> filteredAssets = new List<GrayboxAssetSpec>();
        private readonly List<string> recentAssetIds = new List<string>();
        private readonly Renderer[] rowThumbnails = new Renderer[LibraryRows];
        private readonly string[] rowThumbnailAssetIds = new string[LibraryRows];
        private MaterialPropertyBlock thumbnailProperties;
        private AssetThumbnailCache thumbnails;
        private Material thumbnailMaterial;
        private string grabbedAssetId;
        private int grabbedRow;
        private int grabbedOffset;
        private Vector3 libraryGrabPoint;
        private bool libraryScrolled;
        private bool continuousPlacement;
        private readonly Dictionary<string, GameObject> menuButtons = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Queue<RoomWireMessage> commandReplies = new Queue<RoomWireMessage>();
        private readonly Queue<RoomWireMessage> roomFeedbackMessages = new Queue<RoomWireMessage>();
        private readonly Dictionary<string, string> leaseOwners = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, RoomWireMessage> remotePreviews = new Dictionary<string, RoomWireMessage>(StringComparer.Ordinal);
        private readonly Dictionary<string, double> remotePreviewReceivedAt = new Dictionary<string, double>(StringComparer.Ordinal);
        private readonly Dictionary<string, GameObject> remotePreviewObjects = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> remotePreviewAssetIds = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly SpaceRules placementRules = new SpaceRules(-6f, 6f, -6f, 6f, 60, EditorAssetLibrary.Catalog);
        private RegisteredAssetPresentation presentation;
        private bool ownsPresentation;
        private WorkStore workStore;
        private SpaceDocument currentDocument;
        private ThroughWindowChallengeState challengeState = new ThroughWindowChallengeState();
        private RoomChallengeObservation pendingChallengeObservation;
        private string pendingChallengeRequestId;
        private double challengeReplyDeadline;
        private bool pendingChallengeHistorical;
        private GameObject floorObject;
        private GameObject backdropObject;
        private GameObject previewObject;
        private GameObject dragGhostObject;
        private GameObject panelObject;
        private GameObject foldedMenuHandle;
        private GameObject workConfirmationPage;
        private string pendingWorkAction;
        private GameObject menuNavigation;
        private TextMesh libraryPageText;
        private GameObject hostEntryPage;
        private GameObject primitiveSource;
        private bool ownsYardRoot;
        private Transform panelButtonsRoot;
        private Renderer[] previewRenderers;
        private MaterialPropertyBlock previewProperties;
        private TextMesh statusText;
        private string statusSource;
        private Font interfaceFont;
        private TextMesh menuPageText;
        private LineRenderer rightRayLine;
        private LineRenderer[] selectionLines;
        private Material rayMaterial;
        private Material stageMaterial;
        private Collider floorCollider;
        private WorldStage worldStage;
        private bool localMap;
        private Vector3 mapCenter;
        private Vector3 visitorCenter;
        private float TableScale => localMap ? MiniatureScale : WorldMap.OverviewScale(currentDocument);
        private Vector3 RenderOrigin => worldStage?.Origin ?? Vector3.zero;
        private bool IsFloor(Collider hit)
        {
            if (hit == floorCollider || worldStage.HasFloor(hit)) return true;
            if (!entityByCollider.TryGetValue(hit, out string id) || !entityAssetIds.TryGetValue(id, out string asset)) return false;
            return StreetKit.IsRoad(asset) || asset == StreetKit.Crossing || asset == StreetKit.Square;
        }
        private InputDevice rightDevice;
        private InputDevice leftDevice;
        private bool rightTriggerWasPressed;
        private readonly MenuPrimaryButton primaryButton = new MenuPrimaryButton();
        private bool panelDragging;
        private bool panelVisibleBeforeDisable = true;
        private Vector3 panelGrabOffset;
        private float panelGrabDistance;
        private bool hadRightTracking;
        private bool menuRayHit;
        private bool miniatureMenuPoseKnown;
        private bool fullScaleMenuPoseKnown;
        private Vector3 miniatureMenuPosition;
        private Quaternion miniatureMenuRotation = Quaternion.identity;
        private Vector3 fullScaleMenuPosition;
        private Quaternion fullScaleMenuRotation = Quaternion.identity;
        private bool leftTriggerWasPressed;
        private bool rightThumbstickWasTurned;
        private bool leftMovementRequiresRelease = true;
        private bool rightTurnRequiresRelease = true;
        private XrGardenMotor walkMotor;
        private int locomotionMode = 2; // 0 teleport, 1 continuous, 2 both; session settings, never work data.
        private int walkSpeedIndex = 1;
        private float stickDeadzone = 0.2f;
        private static readonly float[] WalkSpeeds = { 0.6f, 1f, 1.4f };
        private double nextWalkHintAt;
        private bool guideActive;
        private int guidePointIndex;
        private int visitedGuideStops;
        private bool guideCompleted;
        private GameObject guideMarker;
        private static readonly Vector3[] GuidePoints =
        {
            new Vector3(-3.5f, 0f, -2.6f), new Vector3(-3.5f, 0f, 0.8f), Vector3.zero
        };
        private static readonly string[] GuideNames = { "铺地与水岸", "亭内与竹石", "透窗借塔" };
        private bool initialized;
        private bool fullScaleMode;
        private bool placementMode;
        private bool previewValid;
        private bool awaitingLease;
        private bool leaseGranted;
        private bool awaitingLeaseRenewal;
        private bool rightTriggerPressed;
        private bool suppressInputUntilReleased;
        private bool leaseReplyReady;
        private bool leaseReplyAccepted;
        private bool leaseRenewalDenied;
        private bool snapshotResetPending;
        private bool snapshotReturnPending;
        private bool visitorInactivePending;
        private string leaseReplyReason;
        private string pendingLeaseCommandId;
        private string pendingRenewalCommandId;
        private string selectedEntityId;
        private string selectedAssetId = GrayboxRoomAdapter.CubeAssetId;
        private string message = "正在等待 XR 相机和控制器追踪。";
        private string pcHostAddress = "127.0.0.1";
        private double nextLeaseRenewalAt;
        private double nextPreviewAt;
        private double nextSnapTurnAt;
        private double nextLibraryScrollAt;
        private double nextVisitorPoseAt;
        private EntityTransform pendingTransform;
        private PendingEdit pendingEdit;
        private EntityTransform placementPreviewTransform;
        private string lastDocumentEpoch;
        private Transform miniRootParent;
        private Vector3 miniRootLocalPosition;
        private Quaternion miniRootLocalRotation;
        private Vector3 miniRootLocalScale;
        private Quaternion savedOriginRotation;
        private Vector3 savedOriginPosition;
        private GardenViewTransitionState viewTransition;
        private int modelRevision;
        private PositionMeters entryAnchorMeters;
        private bool hasEntryAnchor;
        private bool lastRoomConnected;
        private bool wasJoining;
        private bool gridSnapping = true;
        private bool angleSnapping = true;
        private bool editingHostPort;
        private int menuPageIndex;
        private int libraryOffset;
        private AssetLibraryCategory libraryCategory;
        private string pcHostPort = "47777";
        private string pendingHostEntry;


        private enum PendingEdit { None, Drag, OneShotTransform, Delete }

        public string Status => message;
        public bool IsFullScale => fullScaleMode;
        public bool IsMenuVisible => panelObject != null && panelObject.activeSelf;
        public int MovementMode => locomotionMode;
        public float WalkSpeedMetersPerSecond => WalkSpeeds[walkSpeedIndex];
        internal int ActiveTiles => worldStage?.ActiveTileCount ?? 0;
        internal int VisibleTileCount => currentDocument?.tiles?.Count ?? 0;
        internal int VisibleEntityCount => currentDocument?.entities?.Count ?? 0;
        internal string VisibleTemplate => currentDocument?.templateId;
        internal int VisibleTemplateVersion => currentDocument?.templateVersion ?? 0;
        internal string VisibleEpoch => currentDocument?.documentEpoch;
        internal long VisibleRevision => currentDocument?.revision ?? -1;
        internal int DetailedObjects => entityViews.Count;
        internal Vector3 RenderCenter => RenderOrigin;

        private void Awake()
        {
            if (adapter == null) adapter = GetComponent<GrayboxRoomAdapter>();
            if (trackingCamera == null) trackingCamera = Camera.main;
            if (xrOrigin == null && trackingCamera != null) xrOrigin = trackingCamera.transform.parent;
            if (yardRoot == null && xrOrigin != null)
            {
                GameObject root = new GameObject("PICO Garden Root");
                yardRoot = root.transform;
                ownsYardRoot = true;
                yardRoot.position = xrOrigin.TransformPoint(new Vector3(0f, 0.75f, 0.8f));
                yardRoot.rotation = xrOrigin.rotation;
                yardRoot.localScale = Vector3.one * MiniatureScale;
            }
            if (sharedCubeMesh == null || sharedCubeMaterial == null)
            {
                primitiveSource = GameObject.CreatePrimitive(PrimitiveType.Cube);
                primitiveSource.name = "PICO Garden Shared Primitive Source";
                primitiveSource.hideFlags = HideFlags.HideAndDontSave;
                MeshFilter filter = primitiveSource.GetComponent<MeshFilter>();
                MeshRenderer renderer = primitiveSource.GetComponent<MeshRenderer>();
                if (sharedCubeMesh == null && filter != null) sharedCubeMesh = filter.sharedMesh;
                if (sharedCubeMaterial == null && renderer != null) sharedCubeMaterial = renderer.sharedMaterial;
                Collider collider = primitiveSource.GetComponent<Collider>();
                if (collider != null) Destroy(collider);
            }
        }

        public void Configure(GrayboxRoomAdapter roomAdapter, Camera xrCamera, Transform origin, Transform gardenRoot,
            Mesh cubeMesh, Material cubeMaterial, RegisteredAssetPresentation registeredPresentation = null)
        {
            if (initialized) return;
            if (ownsYardRoot && yardRoot != null && yardRoot != gardenRoot) Destroy(yardRoot.gameObject);
            ownsYardRoot = false;
            if (primitiveSource != null && (cubeMesh != null || cubeMaterial != null))
            {
                Destroy(primitiveSource);
                primitiveSource = null;
            }
            adapter = roomAdapter;
            trackingCamera = xrCamera;
            xrOrigin = origin;
            yardRoot = gardenRoot;
            sharedCubeMesh = cubeMesh;
            sharedCubeMaterial = cubeMaterial;
            if (ownsPresentation && presentation != null)
            {
                presentation.Dispose();
                ownsPresentation = false;
            }
            presentation = registeredPresentation;
            InitializeRuntime();
        }

        private void Start()
        {
            InitializeRuntime();
        }

        private void InitializeRuntime()
        {
            if (initialized || adapter == null || trackingCamera == null || xrOrigin == null || yardRoot == null ||
                sharedCubeMesh == null || sharedCubeMaterial == null) return;

            if (yardRoot == xrOrigin || xrOrigin.IsChildOf(yardRoot) || !HasNormalTrackingScale())
            {
                message = "XR Origin 必须独立于庭院根，并保持正常 1:1 追踪尺度。";
                return;
            }
            if (yardRoot.IsChildOf(xrOrigin) || yardRoot.parent != null && !HasUnitWorldScale(yardRoot.parent)) yardRoot.SetParent(null, true);

            if (presentation == null)
            {
                presentation = RegisteredAssetPresentation.CreateDefault();
                ownsPresentation = true;
            }
            thumbnailProperties = new MaterialPropertyBlock();
            thumbnailMaterial = new Material(Resources.Load<Shader>("ImportedModel") ?? Shader.Find("Jiangnan/Imported Model"))
            {
                name = "Jiangnan Model Thumbnail Surface",
                hideFlags = HideFlags.HideAndDontSave
            };
            yardRoot.localScale = Vector3.one * MiniatureScale;
            RememberMiniaturePose();

            workStore = UnityWorkStoreFactory.Create(EditorAssetLibrary.Catalog, placementRules);
            if (trackingCamera.GetComponent<AudioListener>() == null) trackingCamera.gameObject.AddComponent<AudioListener>();
            RefreshAssetChoices();
            stageMaterial = RegisteredAssetPresentation.CreateSolidMaterial();
            thumbnails = new AssetThumbnailCache(presentation, sharedCubeMesh, sharedCubeMaterial);
            CreateFloor();
            worldStage = new WorldStage(yardRoot, floorObject, sharedCubeMesh, stageMaterial ?? sharedCubeMaterial, trackingCamera);
            CreateWorldPanel();
            RememberPanelPoseForCurrentMode();
            CreateRayVisual();
            CreatePlacementPreview();
            walkMotor = new XrGardenMotor(xrOrigin, trackingCamera);
            if (Application.platform == RuntimePlatform.Android)
                gameObject.AddComponent<XrAcceptanceTelemetry>().Configure(this, adapter, trackingCamera, xrOrigin);
            adapter.SnapshotChanged += OnSnapshotChanged;
            adapter.WorldPreviewChanged += OnSnapshotChanged;
            adapter.MessageReceived += OnRoomMessage;
            OnSnapshotChanged(adapter.CurrentSnapshot);
            lastRoomConnected = adapter.IsConnected;
            initialized = true;
            Application.runInBackground = true;
            Application.targetFrameRate = 72;
            message = "XR 沙盘已就绪；选择资产后使用右手扳机确认摆放。";
        }

        private void RefreshAssetChoices()
        {
            modelRevision = adapter.ModelRevision;
            assets.Clear();
            foreach (GrayboxAssetSpec asset in EditorAssetLibrary.Items)
                if (!Workshop.IsProduct(asset.Id) && adapter.CanUseAsset(asset.Id)) assets.Add(asset);
            if (assets.Count == 0)
            {
                RefreshModelLibraryPage();
                return;
            }
            int selectedAssetIndex = Math.Max(0, assets.FindIndex(asset => asset.Id == selectedAssetId));
            string next = assets[selectedAssetIndex].Id;
            if (selectedAssetId != next)
            {
                if (placementMode) ResetTransientInteraction();
                selectedAssetId = next;
                if (initialized) BuildPreviewForAsset();
            }
            RefreshModelLibraryPage();
        }

        private void Update()
        {
            if (!initialized)
            {
                if (trackingCamera == null || xrOrigin == null || yardRoot == null || sharedCubeMesh == null || sharedCubeMaterial == null)
                    message = "等待配置 XR 相机、XR Origin、庭院根与共享网格材质。";
                return;
            }
            if (modelRevision != adapter.ModelRevision) RefreshAssetChoices();
            ProcessSnapshotTransitions();
            if (visitorInactivePending) UpdateVisitorRegistration(true);
            if (lastRoomConnected && !adapter.IsConnected)
            {
                ResetTransientInteraction();
                ClearRemoteRoomState();
                CancelChallengeCheck();
                challengeState.MarkHistorical();
                guideCompleted = false;
                message = "PC 连接已断开；联机透窗结果仅供回顾，请重连后检查。";
            }
            if (wasJoining && !adapter.IsJoining && !adapter.IsReady) message = adapter.Status;
            wasJoining = adapter.IsJoining;
            lastRoomConnected = adapter.IsConnected;
            if (!adapter.IsReady && pendingEdit != PendingEdit.None)
                CancelPendingEdit("房间连接已中断；未提交的 XR 预览已取消。可重连或保留离线副本。");
            if (!adapter.IsReady && placementMode) ResetTransientInteraction();
            UpdateDeviceHandles();
            RefreshInputSuppression();
            UpdateRightController();
            ProcessSnapshotTransitions();
            UpdateLeftController();
            UpdateLocomotion();
            RecenterVisitor();
            ProcessLeaseReply();
            UpdateLeaseRenewal();
            UpdatePlacementPreview();
            UpdateSelectionOutline();
            UpdateChallengeObserver();
            UpdateVisitorRegistration(false);
            ProcessRoomFeedbackMessages();
            ExpireRemotePreviews();
            RefreshRemotePreviewViews();
            ProcessCommandReplies();
            RefreshWorkshop();
            ProcessChallengeReply();
            RefreshStatusText();
            UpdateLibraryThumbnails();
        }

        private void ProcessMenuToggle(bool pressed, double now)
        {
            if (panelObject == null) return;
            if (suppressInputUntilReleased)
            {
                primaryButton.Cancel();
                return;
            }
            MenuGesture gesture = primaryButton.Sample(pressed, now);
            if (gesture == MenuGesture.Recall)
            {
                if (continuousPlacement) ResetTransientInteractionForMenu();
                else ResetTransientInteraction();
                RecallPanelToCurrentView();
                SetPanelVisible(true);
                message = "菜单已召回当前视野侧边并固定在世界中。";
            }
            else if (gesture == MenuGesture.Toggle)
            {
                bool visible = !panelObject.activeSelf;
                if (continuousPlacement) ResetTransientInteractionForMenu();
                else ResetTransientInteraction();
                if (visible) RestorePanelPoseForCurrentMode();
                SetPanelVisible(visible);
                message = visible ? "已展开。拖动标题栏可移动菜单。" : "已收起。短按右手主键展开，长按召回。";
            }
        }

        private void SetPanelVisible(bool visible)
        {
            suppressInputUntilReleased = true;
            grabbedAssetId = null;
            rightTurnRequiresRelease = true;
            leftMovementRequiresRelease = true;
            if (panelObject != null) panelObject.SetActive(visible);
            if (foldedMenuHandle != null) foldedMenuHandle.SetActive(!visible);
        }

        private void CreateFoldedMenuHandle()
        {
            foldedMenuHandle = new GameObject("XR Folded Garden Menu Handle");
            GameObject handle = GameObject.CreatePrimitive(PrimitiveType.Cube);
            handle.transform.SetParent(foldedMenuHandle.transform, false);
            handle.transform.localScale = new Vector3(0.070f, 0.17f, 0.025f);
            MeshRenderer renderer = handle.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = stageMaterial != null ? stageMaterial : sharedCubeMaterial;
            RegisteredAssetPresentation.ApplySolidTint(renderer, new Color(0.10f, 0.37f, 0.34f, 1f));
            buttonByCollider.Add(handle.GetComponent<Collider>(), "menu_unfold");
            TextMesh label = CreateText(foldedMenuHandle.transform, "展\n开", new Vector3(0f, 0f, -0.019f), 0.0075f);
            label.gameObject.name = "XR Folded Menu Label";
            buttonLabels.Add("menu_unfold", label);
            UpdateFoldedMenuHandlePose();
            foldedMenuHandle.SetActive(false);
        }

        private void UpdateFoldedMenuHandlePose()
        {
            if (foldedMenuHandle == null || panelObject == null) return;
            Transform panel = panelObject.transform;
            foldedMenuHandle.transform.SetPositionAndRotation(panel.position + panel.up * 0.23f, panel.rotation);
        }

        private void UpdateDeviceHandles()
        {
            if (!rightDevice.isValid) rightDevice = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (!leftDevice.isValid) leftDevice = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        }

        private void UpdateRightController()
        {
            if (!TryGetControllerRay(rightDevice, out Ray ray))
            {
                HandleTrackingLoss();
                return;
            }
            if (!hadRightTracking)
            {
                hadRightTracking = true;
                suppressInputUntilReleased = true;
            }
            bool primary = rightDevice.TryGetFeatureValue(CommonUsages.primaryButton, out bool primaryPressed) && primaryPressed;
            ProcessMenuToggle(primary, Time.unscaledTimeAsDouble);
            ProcessRightRay(ray, ReadTrigger(rightDevice), ReadStick(rightDevice).y, Time.unscaledTimeAsDouble);
        }

        private void HandleTrackingLoss()
        {
            rightRayLine.enabled = false;
            menuRayHit = false;
            if (!hadRightTracking) return;
            hadRightTracking = false;
            ResetTransientInteraction();
            message = "右手追踪中断，已取消未提交操作。恢复追踪后请先松开按键。";
        }

        private bool HitsMenu(Collider target)
        {
            return target != null && (buttonByCollider.ContainsKey(target) || target.transform.IsChildOf(panelObject.transform));
        }

        private void ProcessRightRay(Ray ray, bool pressed, float verticalStick, double now)
        {
            rightTriggerPressed = pressed;
            bool triggerDown = !suppressInputUntilReleased && pressed && !rightTriggerWasPressed;
            bool triggerUp = !suppressInputUntilReleased && !pressed && rightTriggerWasPressed;
            rightTriggerWasPressed = pressed;
            bool didHit = Physics.Raycast(ray, out RaycastHit hit, RayDistance, InteractionLayers, QueryTriggerInteraction.Collide);
            menuRayHit = didHit && HitsMenu(hit.collider);
            rightRayLine.enabled = true;
            rightRayLine.SetPosition(0, ray.origin);
            rightRayLine.SetPosition(1, didHit ? hit.point : ray.GetPoint(RayDistance));
            if (suppressInputUntilReleased || primaryButton.IsHeld) return;
            if (panelDragging)
            {
                UpdatePanelDrag(ray);
                if (!pressed) EndPanelDrag();
                return;
            }
            if (grabbedAssetId != null)
            {
                UpdateLibraryGesture(ray, hit.collider, pressed);
                return;
            }
            if (menuPages[LibraryPage].activeInHierarchy && Mathf.Abs(verticalStick) >= 0.65f)
            {
                if (now >= nextLibraryScrollAt)
                {
                    ScrollModelLibrary(verticalStick > 0f ? -1 : 1);
                    nextLibraryScrollAt = now + 0.16d;
                }
                return;
            }
            if (triggerDown) HandleRightTriggerDown(didHit, hit, ray);
            if (pendingEdit != PendingEdit.Drag) return;
            if (menuRayHit)
            {
                if (triggerUp) CancelPendingEdit("已在菜单区域释放，取消移动。");
                return;
            }
            if (leaseGranted && pressed) UpdateDragPreview(ray);
            if (triggerUp)
            {
                if (leaseGranted) CommitPendingTransform();
                else if (awaitingLease) CancelPendingEdit("释放控制器前尚未取得对象占用，移动已取消。");
            }
        }

        private void HandleRightTriggerDown(bool didHit, RaycastHit hit, Ray ray)
        {
            if (didHit && buttonByCollider.TryGetValue(hit.collider, out string action))
            {
                if (action == "menu_drag")
                {
                    panelGrabDistance = hit.distance;
                    panelGrabOffset = panelObject.transform.InverseTransformPoint(hit.point);
                    panelDragging = true;
                    message = "拖动标题栏移动菜单，松开扳机固定。";
                    return;
                }
                if (action.StartsWith(LibraryRowPrefix, StringComparison.Ordinal))
                {
                    grabbedRow = action[action.Length - 1] - '0';
                    if (grabbedRow < 0 || grabbedRow >= LibraryRows || libraryOffset + grabbedRow >= filteredAssets.Count) return;
                    grabbedOffset = libraryOffset;
                    grabbedAssetId = filteredAssets[libraryOffset + grabbedRow].Id;
                    libraryGrabPoint = panelObject.transform.InverseTransformPoint(hit.point);
                    panelGrabDistance = hit.distance;
                    libraryScrolled = false;
                    return;
                }
                InvokePanelAction(action);
                return;
            }
            if (didHit && HitsMenu(hit.collider)) return;
            if (pendingHostEntry != null) return;

            if (!adapter.IsReady)
            {
                message = "房间尚未收到可编辑快照；请等待连接或选择离线副本。";
                return;
            }

            if (fullScaleMode)
            {
                if (didHit && entityByCollider.TryGetValue(hit.collider, out string id))
                {
                    if (id == workshopId && entityAssetIds[id] == Workshop.Loom && FindEntity(id)?.craft?.owner == adapter.ClientId)
                    {
                        int stitch = WorkshopVisual.PickStitch(hit.collider.transform, ray);
                        if (stitch >= 0) { WorkshopButton("craft_" + stitch); return; }
                    }
                    if (FocusCraft(id)) return;
                }
                message = "园内观察态不移动实体；请返回沙盘编辑。";
                return;
            }

            if (placementMode)
            {
                if (!TryBuildPlacementPose(ray, out EntityTransform currentPose, out string currentError) || currentError != null)
                {
                    message = string.IsNullOrEmpty(currentError) ? "当前指向没有有效落点。" : currentError;
                    return;
                }
                placementPreviewTransform = currentPose;
                previewValid = true;
                CreatePlacement();
                return;
            }

            if (didHit && entityByCollider.TryGetValue(hit.collider, out string entityId))
            {
                SelectEntity(entityId);
                BeginDragLease(entityId, ray);
                return;
            }

            SelectEntity(null);
            message = didHit ? "未命中可编辑对象。点击“放置”后可添加当前资产。" : "指针未命中院内对象。";
        }

        private void UpdateLeftController()
        {
            if (pendingHostEntry != null) return;
            if (!TryGetControllerRay(leftDevice, out Ray ray))
            {
                leftTriggerWasPressed = false;
                return;
            }

            bool triggerPressed = ReadTrigger(leftDevice);
            bool triggerDown = !suppressInputUntilReleased && triggerPressed && !leftTriggerWasPressed;
            leftTriggerWasPressed = triggerPressed;
            if (triggerDown)
            {
                if (fullScaleMode)
                {
                    if (locomotionMode != 1 && panelObject != null && !panelObject.activeSelf) TryTeleport(ray);
                }
                else SelectEntryAnchor(ray);
            }
        }

        private void UpdateLocomotion()
        {
            if (!fullScaleMode || walkMotor == null) return;
            InputDevice head = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            bool headTracked = head.isValid && head.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && tracked;
            bool leftTracked = leftDevice.isValid && leftDevice.TryGetFeatureValue(CommonUsages.isTracked, out bool lt) && lt;
            bool rightTracked = rightDevice.isValid && rightDevice.TryGetFeatureValue(CommonUsages.isTracked, out bool rt) && rt;
            ProcessLocomotionInput(headTracked, leftTracked, ReadStick(leftDevice), rightTracked, ReadStick(rightDevice), Time.unscaledDeltaTime);
        }

        private void ProcessLocomotionInput(bool headTracked, bool leftTracked, Vector2 leftStick,
            bool rightTracked, Vector2 rightStick, float deltaTime)
        {
            if (!fullScaleMode || walkMotor == null) return;
            if (!headTracked || !HasNormalTrackingScale() || !adapter.IsReady)
            {
                suppressInputUntilReleased = true;
                leftMovementRequiresRelease = true;
                rightTurnRequiresRelease = true;
                rightThumbstickWasTurned = false;
                return;
            }
            bool canMove = HandReturnedToNeutral(leftTracked, leftStick, ref leftMovementRequiresRelease);
            bool canTurn = HandReturnedToNeutral(rightTracked, rightStick, ref rightTurnRequiresRelease);
            if (walkMotor.ConstrainTrackedMotion()) ShowWalkBoundaryHint();
            if (TryGlide(canMove, leftStick, deltaTime)) return;
            bool menuVisible = panelObject != null && panelObject.activeSelf;
            if (menuVisible || suppressInputUntilReleased || pendingHostEntry != null || pendingWorkAction != null) return;
            bool turnRequested = canTurn && Mathf.Abs(rightStick.x) >= 0.72f;
            if (turnRequested && !rightThumbstickWasTurned && Time.unscaledTimeAsDouble >= nextSnapTurnAt)
            {
                SnapTurn(rightStick.x > 0f ? SnapTurnDegrees : -SnapTurnDegrees);
                nextSnapTurnAt = Time.unscaledTimeAsDouble + 0.28d;
            }
            rightThumbstickWasTurned = turnRequested;
            if (locomotionMode != 0 && canMove) MoveContinuous(leftStick, deltaTime);
        }

        private bool HandReturnedToNeutral(bool tracked, Vector2 stick, ref bool requiresRelease)
        {
            if (!tracked || float.IsNaN(stick.x) || float.IsNaN(stick.y) ||
                float.IsInfinity(stick.x) || float.IsInfinity(stick.y))
            {
                requiresRelease = true;
                return false;
            }
            if (!requiresRelease) return true;
            if (stick.sqrMagnitude <= stickDeadzone * stickDeadzone) requiresRelease = false;
            return false;
        }

        private static Vector2 ReadStick(InputDevice device)
        {
            return device.isValid && device.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 value) ? value : Vector2.zero;
        }

        private void MoveContinuous(Vector2 stick, float deltaTime)
        {
            if (!fullScaleMode || walkMotor == null || !adapter.IsReady || !HasNormalTrackingScale() ||
                suppressInputUntilReleased || panelObject != null && panelObject.activeSelf || locomotionMode == 0 ||
                float.IsNaN(stick.x) || float.IsNaN(stick.y) || float.IsInfinity(stick.x) || float.IsInfinity(stick.y)) return;
            float magnitude = Mathf.Clamp01(stick.magnitude);
            if (magnitude <= stickDeadzone) return;
            Vector3 forward = Vector3.ProjectOnPlane(trackingCamera.transform.forward, Vector3.up);
            // Looking straight up/down must not reverse movement or change measured eye height.
            if (forward.sqrMagnitude < 0.0001f) forward = xrOrigin.forward;
            forward.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            Vector2 input = stick.normalized * ((magnitude - stickDeadzone) / (1f - stickDeadzone));
            Vector3 delta = (right * input.x + forward * input.y) * WalkSpeeds[walkSpeedIndex] * Mathf.Clamp(deltaTime, 0f, 0.05f);
            if (walkMotor.Move(delta)) ShowWalkBoundaryHint();
        }

        private void ShowWalkBoundaryHint()
        {
            if (Time.unscaledTimeAsDouble < nextWalkHintAt) return;
            nextWalkHintAt = Time.unscaledTimeAsDouble + 1d;
            message = "已到碰撞或场地边界；可沿边走动、瞬移或按右手主键返回沙盘。";
        }

        private bool TryGetControllerRay(InputDevice device, out Ray ray)
        {
            ray = default(Ray);
            if (!device.isValid || xrOrigin == null) return false;
            bool tracked;
            if (device.TryGetFeatureValue(CommonUsages.isTracked, out tracked) && !tracked) return false;

            Vector3 position;
            Quaternion rotation;
            bool hasPosition = device.TryGetFeatureValue(new InputFeatureUsage<Vector3>("PointerPosition"), out position);
            bool hasRotation = device.TryGetFeatureValue(new InputFeatureUsage<Quaternion>("PointerRotation"), out rotation);
            if (!hasPosition) hasPosition = device.TryGetFeatureValue(CommonUsages.devicePosition, out position);
            if (!hasRotation) hasRotation = device.TryGetFeatureValue(CommonUsages.deviceRotation, out rotation);
            if (!hasPosition || !hasRotation) return false;

            Vector3 worldPosition = xrOrigin.TransformPoint(position);
            Quaternion worldRotation = xrOrigin.rotation * rotation;
            ray = new Ray(worldPosition, worldRotation * Vector3.forward);
            return true;
        }

        private static bool ReadTrigger(InputDevice device)
        {
            if (!device.isValid) return false;
            if (device.TryGetFeatureValue(CommonUsages.triggerButton, out bool pressed)) return pressed;
            return device.TryGetFeatureValue(CommonUsages.trigger, out float value) && value >= 0.75f;
        }

        private void CreateFloor()
        {
            floorObject = new GameObject("XR Garden Walkable Ground");
            floorObject.transform.SetParent(yardRoot, false);
            floorObject.transform.localPosition = new Vector3(0f, -0.025f, 0f);
            floorObject.transform.localScale = new Vector3(12f, 0.05f, 12f);
            floorObject.AddComponent<MeshFilter>().sharedMesh = sharedCubeMesh;
            MeshRenderer floorRenderer = floorObject.AddComponent<MeshRenderer>();
            floorRenderer.sharedMaterial = stageMaterial != null ? stageMaterial : sharedCubeMaterial;
            RegisteredAssetPresentation.ApplyGroundTint(floorRenderer);
            floorCollider = floorObject.AddComponent<BoxCollider>();
        }

        private void CreateWorldPanel()
        {
            panelObject = new GameObject("XR Reachable Garden Menu");
            panelButtonsRoot = panelObject.transform;
            panelObject.transform.SetParent(trackingCamera.transform, false);
            panelObject.transform.localPosition = new Vector3(-0.34f, -0.03f, 1.22f);
            panelObject.transform.localRotation = Quaternion.identity;
            panelObject.transform.SetParent(null, true);
            FacePanelTowardTrackingCamera();

            GameObject backing = GameObject.CreatePrimitive(PrimitiveType.Cube);
            backing.name = "Menu Backing";
            backing.transform.SetParent(panelObject.transform, false);
            backing.transform.localPosition = new Vector3(0f, 0f, 0.045f);
            backing.transform.localScale = new Vector3(0.68f, 1.04f, 0.025f);
            Collider backingCollider = backing.GetComponent<Collider>();
            if (backingCollider != null) backingCollider.isTrigger = false;
            MeshRenderer backingRenderer = backing.GetComponent<MeshRenderer>();
            backingRenderer.sharedMaterial = stageMaterial != null ? stageMaterial : sharedCubeMaterial;
            RegisteredAssetPresentation.ApplySolidTint(backingRenderer, new Color(0.12f, 0.16f, 0.18f, 0.88f));

            GameObject grabHandle = GameObject.CreatePrimitive(PrimitiveType.Cube);
            grabHandle.name = "Garden Menu Drag Handle";
            grabHandle.transform.SetParent(panelObject.transform, false);
            grabHandle.transform.localPosition = new Vector3(0f, 0.405f, 0.004f);
            grabHandle.transform.localScale = new Vector3(0.68f, 0.07f, 0.025f);
            MeshRenderer grabRenderer = grabHandle.GetComponent<MeshRenderer>();
            grabRenderer.sharedMaterial = stageMaterial != null ? stageMaterial : sharedCubeMaterial;
            RegisteredAssetPresentation.ApplySolidTint(grabRenderer, new Color(0.10f, 0.27f, 0.27f, 1f));
            buttonByCollider.Add(grabHandle.GetComponent<Collider>(), "menu_drag");
            TextMesh heading = CreateText(panelObject.transform, "咫尺江南 · 拖动标题栏移动", new Vector3(0f, 0.405f, -0.018f), 0.0082f);
            heading.gameObject.name = "Garden Menu Heading";
            heading.fontSize = 36;
            CreateFoldedMenuHandle();
            GameObject statusPanelObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            statusPanelObject.name = "Garden Status Panel";
            statusPanelObject.transform.SetParent(panelObject.transform, false);
            statusPanelObject.transform.localPosition = new Vector3(0f, -0.418f, 0.024f);
            statusPanelObject.transform.localScale = new Vector3(0.66f, 0.184f, 0.012f);
            Collider statusPanelCollider = statusPanelObject.GetComponent<Collider>();
            if (statusPanelCollider != null)
            {
                statusPanelCollider.enabled = false;
                Destroy(statusPanelCollider);
            }
            MeshRenderer statusPanelRenderer = statusPanelObject.GetComponent<MeshRenderer>();
            statusPanelRenderer.sharedMaterial = stageMaterial != null ? stageMaterial : sharedCubeMaterial;
            RegisteredAssetPresentation.ApplySolidTint(statusPanelRenderer, new Color(0.08f, 0.11f, 0.13f, 1f));
            statusText = CreateText(panelObject.transform, message, new Vector3(0f, -0.418f, 0.010f), 0.0056f);
            statusText.fontSize = 36;
            statusText.lineSpacing = 0.86f;
            statusText.color = new Color(1f, 0.93f, 0.76f);

            string[][] pageActions =
            {
                new[] { "placement", "select_prev", "select_next", "copy",
                    "delete", "rotate", "undo", "scale_down", "scale_up", "cancel" },
                new[] { "mini_left", "mini_right", "mini_forward", "mini_back", "mini_up", "mini_down",
                    "mini_rotate_left", "mini_rotate_right", "mini_recall", "grid_snap", "angle_snap", "teleport_hint" },
                new[] { "template_open", "template_blocked", "challenge", "challenge_reset", "save", "load",
                    "host_address", "host_port", "join_pc", "offline_copy", "new_work", "menu_hide" },
                new[] { "move_mode", "move_speed", "move_deadzone", "move_help", "move_hide", "move_cancel",
                    "guide_start", "guide_spot", "guide_next", "guide_adjust", "guide_check", "guide_reset" },
                Array.Empty<string>(),
                new[] { "world_new", "world_copy", "world_load", "world_overview", "world_local", "world_sky",
                    "world_west", "world_east", "world_north", "world_south", "world_budget", "world_help" },
                new[] { "street_ancient", "street_city", "street_blank", "street_demo", "street_demo_load", "street_load",
                    "pin_narrow", "pin_blocked", "pin_wish", "pin_close", "pin_help", "street_save" },
                new[] { "craft_enter", "craft_pause", "craft_finish", "craft_color", "craft_pattern", "craft_back",
                    "craft_reset", "craft_hint", "craft_operate", "craft_find", "craft_glide", "craft_help" },
                new[] { "craft_0", "craft_1", "craft_2", "craft_3", "craft_4", "craft_5", "craft_6", "craft_7", "craft_8",
                    "craft_palette", "craft_undo", "craft_tools" }
            };
            string[][] pageLabels =
            {
                new[] { "连续放置", "上项", "下项", "复制",
                    "删除", "旋转30°", "撤销", "缩小", "放大", "取消" },
                new[] { "沙盘左", "沙盘右", "沙盘远", "沙盘近", "沙盘升", "沙盘降",
                    "左转15°", "右转15°", "召回", "网格：开", "角度：开", "瞬移提示" },
                new[] { "成功布局", "遮挡布局", "透窗", "重置", "保存", "读取",
                    "PC地址", "PC端口", "加入PC", "离线副本", "新建空院", "收起菜单" },
                new[] { "移动：两者", "速度：中", "死区：20%", "操作提示", "收起菜单", "取消",
                    "开始游园", "到观察位", "下一站", "定位遮挡", "入园复查", "重置引导" },
                Array.Empty<string>(),
                new[] { "新建50米", "扩建副本", "读取世界", "全景沙盘", "局部1:15", "切换天空",
                    "向西铺地", "向东铺地", "向北铺地", "向南铺地", "近景预算", "操作提示" },
                new[] { "长安古街", "现代街区", "空白世界", "锦市灯会", "读取灯会", "读取街区",
                    "过窄", "被遮挡", "想放这里", "关闭标记", "反馈说明", "保存街区" },
                new[] { "开始继续", "暂停交接", "完成展示", "换色", "换样式", "撤回一步",
                    "重置练习", "轮廓提示", "现场制作", "附近工坊", "观演模式", "操作提示" },
                new[] { "点 1", "点 2", "点 3", "点 4", "点 5", "点 6", "点 7", "点 8", "点 9", "换色", "撤回一步", "工坊设置" }
            };
            menuPageText = CreateText(panelObject.transform, "", new Vector3(0f, 0.48f, -0.018f), 0.0065f);
            menuPageText.fontSize = 40;
            for (int pageIndex = 0; pageIndex < pageActions.Length; pageIndex++)
            {
                GameObject page = new GameObject("Garden Menu Page " + pageIndex);
                page.transform.SetParent(panelObject.transform, false);
                menuPages.Add(page);
                panelButtonsRoot = page.transform;
                if (pageIndex == 4)
                {
                    string[] categoryActions = { "library_all", "library_structure", "library_landscape", "library_furniture", "library_imported", "library_recent" };
                    string[] categoryLabels = { "全部", "结构", "景观", "家具", "自制", "最近" };
                    for (int index = 0; index < categoryActions.Length; index++)
                    {
                        float x = (index - 2.5f) * 0.108f;
                        CreatePanelButton(categoryActions[index], categoryLabels[index], new Vector3(x, 0.285f, 0.005f),
                            new Vector2(0.1f, 0.052f), 30);
                    }
                    for (int row = 0; row < LibraryRows; row++)
                        CreatePanelButton(LibraryRowPrefix + row, "", new Vector3(0f, LibraryRowTop - row * LibraryRowStep, 0.005f),
                            new Vector2(0.64f, 0.072f), 32);
                    libraryPageText = CreateText(page.transform, "", new Vector3(0f, -0.204f, -0.018f), 0.0057f);
                    libraryPageText.fontSize = 34;
                    continue;
                }
                for (int index = 0; index < pageActions[pageIndex].Length; index++)
                {
                    int column = index % 3;
                    int row = index / 3;
                    Vector3 localPosition = new Vector3((column - 1) * 0.22f, 0.22f - row * 0.12f, 0.005f);
                    CreatePanelButton(pageActions[pageIndex][index], pageLabels[pageIndex][index], localPosition);
                }
            }
            menuNavigation = new GameObject("Garden Menu Navigation");
            menuNavigation.transform.SetParent(panelObject.transform, false);
            panelButtonsRoot = menuNavigation.transform;
            CreatePanelButton("page_prev", "上一页", new Vector3(-0.24f, -0.28f, 0.005f), new Vector2(0.15f, 0.064f), 32);
            CreatePanelButton("model_library", "模型库", new Vector3(-0.08f, -0.28f, 0.005f), new Vector2(0.15f, 0.064f), 32);
            CreatePanelButton("view_toggle", "入园/沙盘", new Vector3(0.08f, -0.28f, 0.005f), new Vector2(0.15f, 0.064f), 32);
            CreatePanelButton("page_next", "下一页", new Vector3(0.24f, -0.28f, 0.005f), new Vector2(0.15f, 0.064f), 32);
            hostEntryPage = new GameObject("Garden Host Entry Keypad");
            hostEntryPage.transform.SetParent(panelObject.transform, false);
            panelButtonsRoot = hostEntryPage.transform;
            string[] keyActions = { "1", "2", "3", "4", "5", "6", "7", "8", "9", ".", "0", "back", "clear", "confirm", "cancel" };
            string[] keyLabels = { "1", "2", "3", "4", "5", "6", "7", "8", "9", ".", "0", "退格", "清空", "确认", "取消" };
            for (int index = 0; index < keyActions.Length; index++)
            {
                Vector3 localPosition = new Vector3((index % 3 - 1) * 0.22f, 0.18f - index / 3 * 0.085f, 0.005f);
                CreatePanelButton(HostKeyPrefix + keyActions[index], keyLabels[index], localPosition);
            }
            workConfirmationPage = new GameObject("Garden Work Replacement Confirmation");
            workConfirmationPage.transform.SetParent(panelObject.transform, false);
            panelButtonsRoot = workConfirmationPage.transform;
            CreateText(workConfirmationPage.transform, "未保存的编辑会被替换", new Vector3(0f, 0.17f, -0.018f), 0.007f);
            CreatePanelButton("confirm_replace_work", "确认替换", new Vector3(-0.124f, 0.02f, 0.005f));
            CreatePanelButton("cancel_replace_work", "取消", new Vector3(0.124f, 0.02f, 0.005f));
            SetMenuPage(0);
        }

        private void CreatePanelButton(string action, string label, Vector3 localPosition)
        {
            CreatePanelButton(action, label, localPosition, new Vector2(0.205f, 0.064f), 40);
        }

        private void CreatePanelButton(string action, string label, Vector3 localPosition, Vector2 size, int fontSize)
        {
            GameObject button = GameObject.CreatePrimitive(PrimitiveType.Cube);
            button.name = "Garden Menu Button " + action;
            menuButtons.Add(action, button);
            button.transform.SetParent(panelButtonsRoot, false);
            button.transform.localPosition = localPosition;
            button.transform.localScale = new Vector3(size.x, size.y, 0.026f);
            MeshRenderer renderer = button.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = stageMaterial != null ? stageMaterial : sharedCubeMaterial;
            bool primary = action == "model_library" || action == "view_toggle" || action == "save";
            RegisteredAssetPresentation.ApplySolidTint(renderer, primary ? new Color(0.10f, 0.56f, 0.48f, 1f) : new Color(0.23f, 0.37f, 0.37f, 1f));
            Collider collider = button.GetComponent<Collider>();
            buttonByCollider.Add(collider, action);
            collider.isTrigger = true;
            float sizePerGlyph = action.StartsWith(LibraryRowPrefix, StringComparison.Ordinal) ? 0.0055f : 0.0066f;
            TextMesh text = CreateText(panelButtonsRoot, label, localPosition + new Vector3(0f, 0f, -0.022f), sizePerGlyph);
            text.fontSize = fontSize;
            text.gameObject.name = "Garden Menu Label " + action;
            buttonLabels.Add(action, text);
        }

        private void SetMenuPage(int index)
        {
            if (menuPages.Count == 0) return;
            menuPageIndex = (index % menuPages.Count + menuPages.Count) % menuPages.Count;
            RefreshMenuPage();
        }

        private void RefreshMenuPage()
        {
            bool editing = pendingHostEntry != null;
            bool confirming = pendingWorkAction != null;
            if (buttonLabels.TryGetValue("placement", out TextMesh placementLabel))
                placementLabel.text = continuousPlacement ? "连续：开" : "连续放置";
            for (int pageIndex = 0; pageIndex < menuPages.Count; pageIndex++) menuPages[pageIndex].SetActive(!editing && !confirming && pageIndex == menuPageIndex);
            for (int row = 0; row < rowThumbnails.Length; row++)
                if (rowThumbnails[row] != null) rowThumbnails[row].gameObject.SetActive(
                    !editing && !confirming && menuPageIndex == LibraryPage && libraryOffset + row < filteredAssets.Count);
            menuNavigation.SetActive(!editing && !confirming);
            menuNavigation.transform.localPosition = Vector3.zero;
            hostEntryPage.SetActive(editing);
            workConfirmationPage.SetActive(confirming);
            if (menuPageIndex == 4) RefreshModelLibraryPage();
            if (menuPageIndex >= 7) UpdateWorkshopButtons();
            if (confirming)
            {
                menuPageText.text = pendingWorkAction == "new_work" ? "确认新建空院" : pendingWorkAction == "load" ? "确认读取存档" : "确认载入参考布局";
                return;
            }
            if (editing)
            {
                menuPageText.text = (editingHostPort ? "PC 端口：" : "PC IPv4：") + (pendingHostEntry.Length == 0 ? "—" : pendingHostEntry);
                return;
            }
            menuPageText.text = "PICO " + (menuPageIndex + 1) + "/" + menuPages.Count + " · " + MenuPageNames[menuPageIndex];
        }

        private void RefreshModelLibraryPage()
        {
            if (libraryPageText == null) return;
            EditorAssetLibraryFilter.Filter(assets, filteredAssets, libraryCategory, null, recentAssetIds, adapter.CanUseAsset);
            libraryOffset = Mathf.Clamp(libraryOffset, 0, Math.Max(0, filteredAssets.Count - LibraryRows));
            for (int index = 0; index < CategoryActions.Length; index++)
                buttonLabels[CategoryActions[index]].text = libraryCategory == (AssetLibraryCategory)index ? "✓" + CategoryLabels[index] : CategoryLabels[index];
            for (int row = 0; row < LibraryRows; row++)
            {
                int assetIndex = libraryOffset + row;
                string action = LibraryRowPrefix + row;
                TextMesh label = buttonLabels[action];
                GameObject button = menuButtons[action];
                bool visible = menuPageIndex == LibraryPage && assetIndex < filteredAssets.Count;
                label.gameObject.SetActive(visible);
                button.SetActive(visible);
                if (!visible)
                {
                    buttonLabels[action].text = string.Empty;
                    if (rowThumbnails[row] != null) rowThumbnails[row].gameObject.SetActive(false);
                    continue;
                }
                GrayboxAssetSpec asset = filteredAssets[assetIndex];
                string marker = asset.Id == selectedAssetId ? "▶ " : string.Empty;
                label.text = WrapText(label, marker + asset.DisplayName, 2, 0.50f, 0.0055f) + "\n" + EditorAssetLibraryFilter.SourceLabel(asset) + " · " +
                    asset.WidthMeters.ToString("0.##") + " × " + asset.DepthMeters.ToString("0.##") + "m";
                label.alignment = TextAlignment.Left;
                label.anchor = TextAnchor.MiddleLeft;
                label.lineSpacing = 0.88f;
                label.characterSize = label.text.Split('\n').Length > 2 ? 0.0046f : 0.0055f;
                if (rowThumbnails[row] == null)
                {
                    GameObject slot = GameObject.CreatePrimitive(PrimitiveType.Quad);
                    slot.name = "Library Thumbnail " + row;
                    slot.transform.SetParent(panelObject.transform, false);
                    slot.transform.localScale = new Vector3(0.075f, 0.050f, 1f);
                    slot.GetComponent<Collider>().enabled = false;
                    rowThumbnails[row] = slot.GetComponent<Renderer>();
                    rowThumbnails[row].sharedMaterial = thumbnailMaterial;
                }
                rowThumbnails[row].transform.SetParent(panelObject.transform, false);
                rowThumbnails[row].transform.localPosition = button.transform.localPosition + new Vector3(-0.27f, 0f, -0.019f);
                rowThumbnails[row].transform.localRotation = Quaternion.identity;
                rowThumbnails[row].transform.SetSiblingIndex(button.transform.GetSiblingIndex() + 1);
                if (rowThumbnailAssetIds[row] != asset.Id)
                {
                    rowThumbnails[row].SetPropertyBlock(null);
                    rowThumbnailAssetIds[row] = asset.Id;
                }
                rowThumbnails[row].gameObject.SetActive(true);
                label.transform.localPosition = button.transform.localPosition + new Vector3(-0.215f, 0f, -0.019f);
            }
            string filterName = CategoryLabels[Mathf.Clamp((int)libraryCategory, 0, CategoryLabels.Length - 1)];
            libraryPageText.text = filteredAssets.Count == 0
                ? filterName + " · 暂无模型"
                : filterName + " · " + (libraryOffset + 1) + "–" + Math.Min(libraryOffset + LibraryRows, filteredAssets.Count) + "/" + filteredAssets.Count + " · 摇杆或拖动滚动";
        }

        private void UpdateLibraryThumbnails()
        {
            if (thumbnails == null || menuPages.Count <= LibraryPage || !menuPages[LibraryPage].activeInHierarchy ||
                panelDragging || grabbedAssetId != null || thumbnailMaterial == null) return;
            for (int row = 0; row < LibraryRows; row++)
            {
                int index = libraryOffset + row;
                if (index >= filteredAssets.Count || rowThumbnails[row] == null) continue;
                GrayboxAssetSpec asset = filteredAssets[index];
                if (thumbnails.TryGetCached(asset.Id, out Texture image))
                {
                    ApplyLibraryThumbnail(rowThumbnails[row], image);
                    continue;
                }
                if (thumbnails.IsAttempted(asset.Id) && !thumbnails.NeedsRetry(asset.Id)) continue;
                image = thumbnails.Get(asset, true);
                if (image != null) ApplyLibraryThumbnail(rowThumbnails[row], image);
                // A cache miss renders at most one visible image per frame.
                return;
            }
        }

        private void ApplyLibraryThumbnail(Renderer target, Texture image)
        {
            target.GetPropertyBlock(thumbnailProperties);
            thumbnailProperties.SetTexture("_MainTex", image);
            thumbnailProperties.SetColor("_Color", Color.white);
            target.SetPropertyBlock(thumbnailProperties);
        }

        private bool IsAssetRowAction(string action)
        {
            return action != null && action.StartsWith(LibraryRowPrefix, StringComparison.Ordinal);
        }

        private void UpdateLibraryGesture(Ray ray, Collider hit, bool pressed)
        {
            if (pressed)
            {
                Vector3 localOrigin = panelObject.transform.InverseTransformPoint(ray.origin);
                Vector3 localDirection = panelObject.transform.InverseTransformDirection(ray.direction);
                if (Mathf.Abs(localDirection.z) < 0.0001f) return;
                float distance = (libraryGrabPoint.z - localOrigin.z) / localDirection.z;
                Vector3 local = localOrigin + localDirection * distance;
                float delta = local.y - libraryGrabPoint.y;
                if (Mathf.Abs(delta) >= 0.024f) libraryScrolled = true;
                int targetOffset = Mathf.Clamp(grabbedOffset + Mathf.RoundToInt(-delta / LibraryRowStep), 0,
                    Math.Max(0, filteredAssets.Count - LibraryRows));
                if (targetOffset != libraryOffset)
                {
                    libraryOffset = targetOffset;
                    RefreshModelLibraryPage();
                }
                return;
            }
            string assetId = grabbedAssetId;
            bool scrolled = libraryScrolled;
            grabbedAssetId = null;
            if (scrolled || hit == null || !buttonByCollider.TryGetValue(hit, out string action) || !IsAssetRowAction(action)) return;
            int row = action[action.Length - 1] - '0';
            if (row >= 0 && row < LibraryRows && libraryOffset + row < filteredAssets.Count && filteredAssets[libraryOffset + row].Id == assetId)
                SelectLibraryAsset(row);
        }

        private void SetLibraryCategory(AssetLibraryCategory category)
        {
            if (category == AssetLibraryCategory.Imported) adapter.RequestModelLibrary();
            if (libraryCategory == category) return;
            libraryCategory = category;
            libraryOffset = 0;
            RefreshModelLibraryPage();
        }

        private void ScrollModelLibrary(int direction)
        {
            int maximumOffset = Math.Max(0, filteredAssets.Count - LibraryRows);
            int nextOffset = Mathf.Clamp(libraryOffset + direction, 0, maximumOffset);
            if (nextOffset == libraryOffset) return;
            libraryOffset = nextOffset;
            RefreshModelLibraryPage();
        }
        private void SelectLibraryAsset(int row)
        {
            int assetIndex = libraryOffset + row;
            if (assetIndex < 0 || assetIndex >= filteredAssets.Count) return;
            GrayboxAssetSpec asset = filteredAssets[assetIndex];
            if (fullScaleMode)
            {
                message = "请先回到沙盘，再从模型库选取并放置资产。";
                return;
            }

            selectedAssetId = asset.Id;
            RememberRecentAsset(asset.Id);
            RefreshModelLibraryPage();
            BuildPreviewForAsset();
            if (!adapter.IsReady)
            {
                message = "已选中「" + asset.DisplayName + "」；等待房间快照后即可放置。";
                return;
            }

            placementMode = true;
            ResetPreviewState();
            SetPanelVisible(false);
            message = "已选中「" + asset.DisplayName + "」；菜单已收起，先松开选模扳机，再指向地面确认。";
        }

        private void RememberRecentAsset(string assetId)
        {
            EditorAssetLibraryFilter.Remember(recentAssetIds, assetId);
        }

        private void UpdatePanelDrag(Ray ray)
        {
            if (panelObject == null) return;
            Vector3 grabbedPoint = ray.origin + ray.direction.normalized * panelGrabDistance;
            Vector3 worldOffset = panelObject.transform.TransformVector(panelGrabOffset);
            panelObject.transform.position = grabbedPoint - worldOffset;
            UpdateFoldedMenuHandlePose();
        }

        private void EndPanelDrag()
        {
            panelDragging = false;
            RememberPanelPoseForCurrentMode();
            message = "菜单已固定在新的世界位置。";
        }

        private void FacePanelTowardTrackingCamera()
        {
            if (panelObject == null || trackingCamera == null) return;
            Vector3 forward = Vector3.ProjectOnPlane(trackingCamera.transform.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
            panelObject.transform.rotation = Quaternion.LookRotation(forward.normalized, Vector3.up);
        }

        private void RecallPanelToCurrentView()
        {
            if (panelObject == null || trackingCamera == null) return;
            Vector3 forward = Vector3.ProjectOnPlane(trackingCamera.transform.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
            forward.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            panelObject.transform.SetPositionAndRotation(trackingCamera.transform.position + forward * 1.15f - right * 0.28f - Vector3.up * 0.1f,
                Quaternion.LookRotation(forward, Vector3.up));
            UpdateFoldedMenuHandlePose();
            RememberPanelPoseForCurrentMode();
        }

        private void RememberPanelPoseForCurrentMode()
        {
            if (panelObject == null) return;
            if (fullScaleMode)
            {
                fullScaleMenuPosition = panelObject.transform.position;
                fullScaleMenuRotation = panelObject.transform.rotation;
                fullScaleMenuPoseKnown = true;
            }
            else
            {
                miniatureMenuPosition = panelObject.transform.position;
                miniatureMenuRotation = panelObject.transform.rotation;
                miniatureMenuPoseKnown = true;
            }
        }

        private void RestorePanelPoseForCurrentMode()
        {
            if (panelObject == null) return;
            if (fullScaleMode && fullScaleMenuPoseKnown)
                panelObject.transform.SetPositionAndRotation(fullScaleMenuPosition, fullScaleMenuRotation);
            else if (!fullScaleMode && miniatureMenuPoseKnown)
                panelObject.transform.SetPositionAndRotation(miniatureMenuPosition, miniatureMenuRotation);
            else
                RecallPanelToCurrentView();
            UpdateFoldedMenuHandlePose();
        }

        private void ResetPreviewState()
        {
            previewValid = false;
            placementPreviewTransform = null;
            SetPreviewVisible(false, false);
        }

        private void ResetTransientInteractionForMenu()
        {
            bool keepContinuousPlacement = continuousPlacement && adapter != null && adapter.IsReady && !fullScaleMode;
            bool resumePlacement = placementMode;
            ResetTransientInteraction();
            if (!keepContinuousPlacement) return;
            continuousPlacement = true;
            placementMode = resumePlacement;
            if (buttonLabels.TryGetValue("placement", out TextMesh label)) label.text = "连续：开";
        }

        private TextMesh CreateText(Transform parent, string value, Vector3 localPosition, float characterSize)
        {
            GameObject label = new GameObject("World Text");
            label.transform.SetParent(parent, false);
            label.transform.localPosition = localPosition;
            label.transform.localRotation = Quaternion.identity;
            TextMesh text = label.AddComponent<TextMesh>();
            text.text = value;
            text.characterSize = characterSize;
            text.fontSize = 40;
            text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Center;
            text.color = Color.white;
            text.richText = false;
            if (interfaceFont == null)
                interfaceFont = Resources.Load<Font>("NotoSansCJKsc-Regular") ?? Resources.GetBuiltinResource<Font>("Arial.ttf");
            if (interfaceFont != null)
            {
                text.font = interfaceFont;
                label.GetComponent<MeshRenderer>().sharedMaterial = interfaceFont.material;
            }
            return text;
        }

        private void CreateRayVisual()
        {
            rayMaterial = new Material(Resources.Load<Shader>("GardenLines") ?? Shader.Find("Sprites/Default")) { hideFlags = HideFlags.HideAndDontSave };
            GameObject rayObject = new GameObject("Right Controller Placement Ray");
            rayObject.transform.SetParent(transform, false);
            rightRayLine = rayObject.AddComponent<LineRenderer>();
            rightRayLine.useWorldSpace = true;
            rightRayLine.positionCount = 2;
            rightRayLine.widthMultiplier = 0.006f;
            rightRayLine.sharedMaterial = rayMaterial;
            rightRayLine.startColor = new Color(0.2f, 0.9f, 0.8f, 1f);
            rightRayLine.endColor = new Color(0.95f, 0.75f, 0.25f, 1f);
            rightRayLine.enabled = false;
            selectionLines = new LineRenderer[12];
            for (int index = 0; index < selectionLines.Length; index++)
            {
                GameObject lineObject = new GameObject("XR Selected Entity Outline " + index);
                lineObject.transform.SetParent(transform, false);
                LineRenderer line = lineObject.AddComponent<LineRenderer>();
                line.useWorldSpace = true;
                line.positionCount = 2;
                line.widthMultiplier = 0.012f;
                line.sharedMaterial = rayMaterial;
                line.startColor = new Color(1f, 0.75f, 0.12f, 1f);
                line.endColor = new Color(1f, 0.75f, 0.12f, 1f);
                line.enabled = false;
                selectionLines[index] = line;
            }
        }

        private void CreatePlacementPreview()
        {
            previewObject = new GameObject("XR Provisional Placement Preview");
            previewObject.transform.SetParent(yardRoot, false);
            BuildPreviewForAsset();
            SetPreviewVisible(false, false);
        }

        private void ShowDragGhost(SceneEntity entity, EntityTransform pose)
        {
            if (dragGhostObject == null)
            {
                if (!EditorAssetLibrary.TryGet(entity.assetId, out GrayboxAssetSpec spec)) return;
                dragGhostObject = new GameObject("XR Visual-only Drag Ghost");
                dragGhostObject.transform.SetParent(yardRoot, false);
                presentation.Build(dragGhostObject.transform, entity.assetId, spec, sharedCubeMesh, sharedCubeMaterial);
                foreach (Renderer renderer in PreparePreviewRenderers(dragGhostObject))
                    ApplyRendererColor(renderer, new Color(0.15f, 0.9f, 0.7f, 0.65f));
            }
            ApplyEntityPose(pose, dragGhostObject.transform);
            dragGhostObject.SetActive(true);
        }

        private void HideDragGhost()
        {
            if (dragGhostObject == null) return;
            dragGhostObject.SetActive(false);
            Destroy(dragGhostObject);
            dragGhostObject = null;
        }

        private void BuildPreviewForAsset()
        {
            if (previewObject == null) return;
            for (int index = previewObject.transform.childCount - 1; index >= 0; index--)
            {
                Transform old = previewObject.transform.GetChild(index);
                old.gameObject.SetActive(false);
                old.SetParent(null, false);
                Destroy(old.gameObject);
            }
            if (!EditorAssetLibrary.TryGet(selectedAssetId, out GrayboxAssetSpec spec)) return;
            presentation.Build(previewObject.transform, spec.Id, spec, sharedCubeMesh, sharedCubeMaterial);
            previewRenderers = PreparePreviewRenderers(previewObject);
        }

        private Renderer[] PreparePreviewRenderers(GameObject preview)
        {
            foreach (Collider collider in preview.GetComponentsInChildren<Collider>(true)) collider.enabled = false;
            Renderer[] renderers = preview.GetComponentsInChildren<Renderer>(true);
            foreach (Renderer renderer in renderers)
            {
                // A texture can absorb the feedback tint. Give every ghost slot a shared solid status material.
                Material[] slots = renderer.sharedMaterials;
                for (int index = 0; index < slots.Length; index++)
                    slots[index] = stageMaterial != null ? stageMaterial : sharedCubeMaterial;
                renderer.sharedMaterials = slots;
            }
            return renderers;
        }

        private void UpdatePlacementPreview()
        {
            if (!placementMode || previewObject == null || fullScaleMode || !adapter.IsReady || suppressInputUntilReleased || panelObject.activeSelf)
            {
                if (previewObject != null) SetPreviewVisible(false, false);
                return;
            }

            string error = null;
            EntityTransform pose = null;
            if (!TryGetControllerRay(rightDevice, out Ray ray) || !TryBuildPlacementPose(ray, out pose, out error))
            {
                previewValid = false;
                SetPreviewVisible(false, false);
                if (!string.IsNullOrEmpty(error)) message = error;
                return;
            }
            placementPreviewTransform = pose;
            string validation = ValidatePose(selectedAssetId, pose, null);
            previewValid = validation == null;
            ApplyEntityPose(pose, previewObject.transform);
            SetPreviewVisible(true, previewValid);
            message = previewValid ? "绿色预览有效；右手扳机正式放置。" : validation;
        }

        private bool TryBuildPlacementPose(Ray ray, out EntityTransform pose, out string error)
        {
            pose = null;
            error = null;
            if (!Physics.Raycast(ray, out RaycastHit hit, RayDistance, InteractionLayers, QueryTriggerInteraction.Ignore)) return false;
            if (!EditorAssetLibrary.TryGet(selectedAssetId, out GrayboxAssetSpec selectedSpec) ||
                !EditorAssetLibrary.Catalog.TryGet(selectedAssetId, out AssetDefinition selectedDefinition))
            {
                error = "当前资产不在共享目录中。";
                return false;
            }

            PositionMeters gardenPoint = ToGardenMeters(hit.point);
            float placementY = 0f;
            if (!IsFloor(hit.collider) && entityByCollider.TryGetValue(hit.collider, out string supportId))
            {
                SceneEntity supportEntity = FindEntity(supportId);
                if (supportEntity == null || !EditorAssetLibrary.Catalog.TryGet(supportEntity.assetId, out AssetDefinition supportDefinition))
                {
                    error = "支撑对象已变化，请重新指向院地。";
                    return false;
                }
                if ((selectedDefinition.AllowedSupportSurfaces & supportDefinition.TopSupportSurface) == 0)
                {
                    error = "当前资产不能放在这个支撑面上。";
                    return false;
                }
                placementY = supportEntity.transform.positionMeters.y +
                    supportDefinition.HeightMeters * supportEntity.transform.uniformScale;
            }
            else if (!IsFloor(hit.collider))
            {
                error = "请指向院地或兼容的对象支撑面。";
                return false;
            }

            pose = new EntityTransform
            {
                positionMeters = new PositionMeters(Snap(gardenPoint.x), placementY, Snap(gardenPoint.z)),
                yawDegrees = 0f,
                uniformScale = Mathf.Clamp(1f, selectedSpec.MinimumScale, selectedSpec.MaximumScale)
            };
            error = ValidatePose(selectedAssetId, pose, null);
            return true;
        }

        private void SetPreviewVisible(bool visible, bool valid)
        {
            if (previewObject == null) return;
            previewObject.SetActive(visible);
            if (!visible || previewRenderers == null) return;
            Color tint = valid ? new Color(0.18f, 0.92f, 0.35f, 0.82f) : new Color(0.95f, 0.18f, 0.12f, 0.82f);
            foreach (Renderer renderer in previewRenderers)
                if (renderer != null) ApplyRendererColor(renderer, tint);
        }

        private void ApplyRendererColor(Renderer renderer, Color color)
        {
            if (renderer == null) return;
            if (previewProperties == null) previewProperties = new MaterialPropertyBlock();
            renderer.GetPropertyBlock(previewProperties);
            bool gardenSurface = renderer.sharedMaterial != null && renderer.sharedMaterial.shader.name == "Jiangnan/Garden Surface";
            previewProperties.SetColor("_Color", gardenSurface ? new Color(color.r, color.g, color.b, 0f) : color);
            previewProperties.SetColor("_BaseColor", color);
            previewProperties.SetFloat("_SurfaceDetail", 0f);
            renderer.SetPropertyBlock(previewProperties);
        }

        private void CreatePlacement()
        {
            if (!previewValid || placementPreviewTransform == null || !adapter.IsReady) return;
            if (currentDocument.entities.Count >= placementRules.ForDocument(currentDocument).EntityLimit)
            {
                message = "已达到庭院物件上限。";
                return;
            }
            string validation = ValidatePose(selectedAssetId, placementPreviewTransform, null);
            if (validation != null)
            {
                message = validation;
                return;
            }
            try
            {
                string createdId = adapter.Create(selectedAssetId, placementPreviewTransform.Clone());
                SelectEntity(createdId);
                if (!continuousPlacement)
                {
                    placementMode = false;
                    SetPreviewVisible(false, false);
                }
                message = continuousPlacement
                    ? "物件已提交；连续放置保持开启，可继续指向下一个位置。"
                    : "创建命令已提交；正式对象以房间权威快照为准。";
            }
            catch (Exception exception)
            {
                message = "创建被拒绝：" + exception.Message;
            }
        }

        private void BeginDragLease(string entityId, Ray ray)
        {
            SceneEntity entity = FindEntity(entityId);
            if (entity == null || !adapter.IsReady) return;
            pendingEdit = PendingEdit.Drag;
            pendingLeaseEntityId = entityId;
            pendingTransform = entity.transform.Clone();
            RequestLease(entityId);
            message = "正在申请对象编辑占用；正式状态尚未更改。";
        }

        private void UpdateDragPreview(Ray ray)
        {
            if (pendingEdit != PendingEdit.Drag || pendingTransform == null || string.IsNullOrEmpty(pendingLeaseEntityId)) return;
            SceneEntity entity = FindEntity(pendingLeaseEntityId);
            if (entity == null)
            {
                CancelPendingEdit("对象已从权威快照移除，移动已取消。");
                return;
            }

            Plane plane = new Plane(yardRoot.up, yardRoot.TransformPoint(new Vector3(0f, pendingTransform.positionMeters.y, 0f)));
            if (!plane.Raycast(ray, out float distance)) return;
            PositionMeters point = ToGardenMeters(ray.GetPoint(distance));
            EntityTransform candidate = pendingTransform.Clone();
            candidate.positionMeters.x = Snap(point.x);
            candidate.positionMeters.z = Snap(point.z);
            string validation = ValidatePose(entity.assetId, candidate, entity.entityId);
            if (validation != null)
            {
                message = validation + "（正式位置未改变。）";
                return;
            }

            pendingTransform = candidate;
            ShowDragGhost(entity, candidate);
            if (adapter.IsConnected && Time.unscaledTimeAsDouble >= nextPreviewAt)
            {
                nextPreviewAt = Time.unscaledTimeAsDouble + 0.1d;
                try { adapter.PreviewTransform(entity.entityId, candidate); }
                catch (Exception exception) { message = "临时预览未发送：" + exception.Message; }
            }
            message = "临时移动预览；松开扳机后才提交正式变换。";
        }

        private string pendingLeaseEntityId;

        private void RequestLease(string entityId)
        {
            awaitingLease = true;
            leaseGranted = false;
            leaseReplyReady = false;
            pendingLeaseCommandId = null;
            try
            {
                string commandId = adapter.AcquireEdit(entityId);
                if (awaitingLease) pendingLeaseCommandId = commandId;
            }
            catch (Exception exception)
            {
                awaitingLease = false;
                pendingEdit = PendingEdit.None;
                pendingLeaseEntityId = null;
                pendingTransform = null;
                message = "无法申请编辑占用：" + exception.Message;
            }
        }

        private void OnRoomMessage(RoomWireMessage roomMessage)
        {
            if (roomMessage == null) return;
            if (roomMessage.kind == RoomMessageKind.LeaseResult || roomMessage.kind == RoomMessageKind.PreviewTransform ||
                roomMessage.kind == RoomMessageKind.CommandResult)
            {
                if (roomFeedbackMessages.Count < 256) roomFeedbackMessages.Enqueue(roomMessage.Clone());
            }
            if (roomMessage.kind == RoomMessageKind.CommandResult)
            {
                string author = !string.IsNullOrEmpty(roomMessage.authorClientId) ? roomMessage.authorClientId :
                    !string.IsNullOrEmpty(roomMessage.sourceClientId) ? roomMessage.sourceClientId : roomMessage.clientId;
                if (adapter != null && author == adapter.ClientId) commandReplies.Enqueue(roomMessage.Clone());
            }
            if (roomMessage.kind == RoomMessageKind.LeaseResult && roomMessage.entityId == pendingLeaseEntityId)
            {
                if (roomMessage.leaseAction == RoomMessageKind.AcquireEdit && awaitingLease &&
                    (string.IsNullOrEmpty(pendingLeaseCommandId) || roomMessage.commandId == pendingLeaseCommandId))
                {
                    awaitingLease = false;
                    pendingLeaseCommandId = null;
                    leaseReplyAccepted = roomMessage.accepted;
                    leaseReplyReason = roomMessage.reason;
                    leaseReplyReady = true;
                }
                else if (roomMessage.leaseAction == RoomMessageKind.RenewEdit && awaitingLeaseRenewal &&
                    (string.IsNullOrEmpty(pendingRenewalCommandId) || roomMessage.commandId == pendingRenewalCommandId))
                {
                    awaitingLeaseRenewal = false;
                    pendingRenewalCommandId = null;
                    if (!roomMessage.accepted) leaseRenewalDenied = true;
                }
            }

            if (roomMessage.kind == RoomMessageKind.Error) message = roomMessage.reason ?? "房间返回错误。";
        }

        private void ProcessCommandReplies()
        {
            while (commandReplies.Count > 0)
            {
                RoomWireMessage reply = commandReplies.Dequeue();
                if (reply.commandType == EditCommandType.Workshop)
                {
                    message = reply.accepted ? "工坊进度已同步。" : reply.reason;
                    continue;
                }
                if (!reply.accepted && reply.commandType == EditCommandType.Create && selectedEntityId == reply.entityId)
                    SelectEntity(null);
                message = reply.accepted
                    ? "已获权威确认 · " + reply.commandType + " · revision " + reply.revision
                    : "编辑被拒绝：" + (reply.reason ?? "主机未接受本次命令。");
            }
        }

        private void ProcessRoomFeedbackMessages()
        {
            while (roomFeedbackMessages.Count > 0)
            {
                RoomWireMessage roomMessage = roomFeedbackMessages.Dequeue();
                if (currentDocument == null || roomMessage.documentEpoch != currentDocument.documentEpoch) continue;
                if (roomMessage.kind == RoomMessageKind.LeaseResult)
                {
                    if (string.IsNullOrEmpty(roomMessage.entityId)) continue;
                    string sender = !string.IsNullOrEmpty(roomMessage.sourceClientId) ? roomMessage.sourceClientId : roomMessage.clientId;
                    switch (roomMessage.leaseAction)
                    {
                        case RoomMessageKind.AcquireEdit:
                        case RoomMessageKind.RenewEdit:
                            if (roomMessage.accepted && !string.IsNullOrEmpty(sender)) leaseOwners[roomMessage.entityId] = sender;
                            else if (!string.IsNullOrEmpty(roomMessage.leaseOwnerClientId)) leaseOwners[roomMessage.entityId] = roomMessage.leaseOwnerClientId;
                            else if (leaseOwners.TryGetValue(roomMessage.entityId, out string currentOwner) && currentOwner == sender)
                                leaseOwners.Remove(roomMessage.entityId);
                            break;
                        case RoomMessageKind.ReleaseEdit:
                            if (roomMessage.accepted &&
                                (!leaseOwners.TryGetValue(roomMessage.entityId, out string leaseOwner) ||
                                 string.IsNullOrEmpty(sender) || leaseOwner == sender))
                                leaseOwners.Remove(roomMessage.entityId);
                            ClearRemotePreview(roomMessage.entityId);
                            break;
                    }
                }
                else if (roomMessage.kind == RoomMessageKind.PreviewTransform)
                {
                    string sender = !string.IsNullOrEmpty(roomMessage.sourceClientId) ? roomMessage.sourceClientId : roomMessage.clientId;
                    if (sender == adapter.ClientId || roomMessage.transform == null || string.IsNullOrEmpty(roomMessage.entityId) ||
                        FindEntity(roomMessage.entityId) == null) continue;
                    remotePreviews[roomMessage.entityId] = roomMessage.Clone();
                    remotePreviewReceivedAt[roomMessage.entityId] = Time.unscaledTimeAsDouble;
                }
                else if (roomMessage.accepted && !string.IsNullOrEmpty(roomMessage.entityId) &&
                    (roomMessage.commandType == EditCommandType.SetTransform || roomMessage.commandType == EditCommandType.Delete))
                {
                    ClearRemotePreview(roomMessage.entityId);
                    leaseOwners.Remove(roomMessage.entityId);
                }
            }
        }

        private void ExpireRemotePreviews()
        {
            staleRemotePreviewIds.Clear();
            double now = Time.unscaledTimeAsDouble;
            foreach (KeyValuePair<string, double> entry in remotePreviewReceivedAt)
                if (now - entry.Value > 0.5d) staleRemotePreviewIds.Add(entry.Key);
            foreach (string entityId in staleRemotePreviewIds) ClearRemotePreview(entityId);
        }

        private void RefreshRemotePreviewViews()
        {
            staleRemotePreviewIds.Clear();
            foreach (KeyValuePair<string, RoomWireMessage> entry in remotePreviews)
            {
                SceneEntity entity = FindEntity(entry.Key);
                if (entity == null || !EditorAssetLibrary.TryGet(entity.assetId, out GrayboxAssetSpec spec))
                {
                    staleRemotePreviewIds.Add(entry.Key);
                    continue;
                }

                if (!remotePreviewObjects.TryGetValue(entry.Key, out GameObject ghost) ||
                    !remotePreviewAssetIds.TryGetValue(entry.Key, out string existingAssetId) || existingAssetId != entity.assetId)
                {
                    DestroyRemotePreviewObject(entry.Key);
                    ghost = new GameObject("XR Remote Visual-only Preview " + ShortId(entry.Key));
                    ghost.transform.SetParent(yardRoot, false);
                    presentation.Build(ghost.transform, entity.assetId, spec, sharedCubeMesh, sharedCubeMaterial);
                    foreach (Renderer renderer in PreparePreviewRenderers(ghost))
                        ApplyRendererColor(renderer, new Color(0.12f, 0.48f, 1f, 0.62f));
                    remotePreviewObjects[entry.Key] = ghost;
                    remotePreviewAssetIds[entry.Key] = entity.assetId;
                }

                ApplyEntityPose(entry.Value.transform, ghost.transform);
                ghost.SetActive(true);
            }

            foreach (string entityId in staleRemotePreviewIds) ClearRemotePreview(entityId);
            staleRemotePreviewIds.Clear();
            foreach (KeyValuePair<string, GameObject> entry in remotePreviewObjects)
                if (!remotePreviews.ContainsKey(entry.Key)) staleRemotePreviewIds.Add(entry.Key);
            foreach (string entityId in staleRemotePreviewIds) DestroyRemotePreviewObject(entityId);
        }

        private void ClearRemotePreview(string entityId)
        {
            remotePreviews.Remove(entityId);
            remotePreviewReceivedAt.Remove(entityId);
            DestroyRemotePreviewObject(entityId);
        }

        private void DestroyRemotePreviewObject(string entityId)
        {
            if (remotePreviewObjects.TryGetValue(entityId, out GameObject ghost) && ghost != null) Destroy(ghost);
            remotePreviewObjects.Remove(entityId);
            remotePreviewAssetIds.Remove(entityId);
        }

        private void ClearRemoteRoomState()
        {
            leaseOwners.Clear();
            roomFeedbackMessages.Clear();
            remotePreviews.Clear();
            remotePreviewReceivedAt.Clear();
            foreach (string entityId in new List<string>(remotePreviewObjects.Keys)) DestroyRemotePreviewObject(entityId);
        }

        private void ProcessLeaseReply()
        {
            if (leaseRenewalDenied)
            {
                leaseRenewalDenied = false;
                CancelPendingEdit("编辑占用续期失败；临时预览已取消。");
                return;
            }
            if (!leaseReplyReady || pendingEdit == PendingEdit.None) return;
            leaseReplyReady = false;
            leaseGranted = leaseReplyAccepted;
            if (!leaseGranted)
            {
                string reason = leaseReplyReason;
                ClearPendingState();
                message = "对象占用被拒绝：" + reason;
                return;
            }
            nextLeaseRenewalAt = Time.unscaledTimeAsDouble + LeaseRenewalSeconds;
            if (pendingEdit == PendingEdit.Drag)
            {
                if (!rightTriggerPressed) CancelPendingEdit("取得占用前已释放扳机，移动已取消。");
                else message = "已取得对象占用；拖动预览不会直接写入作品。";
            }
            else CommitOneShotEdit();
        }

        private void CommitPendingTransform()
        {
            if (pendingEdit != PendingEdit.Drag || !leaseGranted || pendingTransform == null ||
                string.IsNullOrEmpty(pendingLeaseEntityId)) return;
            SceneEntity entity = FindEntity(pendingLeaseEntityId);
            if (entity == null)
            {
                CancelPendingEdit("对象已消失，正式变换已取消。");
                return;
            }
            string validation = ValidatePose(entity.assetId, pendingTransform, entity.entityId);
            if (validation != null)
            {
                CancelPendingEdit(validation);
                return;
            }

            string entityId = entity.entityId;
            string assetId = entity.assetId;
            EntityTransform finalTransform = pendingTransform.Clone();
            ClearPendingState();
            try
            {
                adapter.Submit(EditCommandType.SetTransform, entityId, finalTransform, assetId);
                message = "移动命令已提交；正式结果以权威确认快照为准。";
            }
            catch (Exception exception)
            {
                adapter.ReleaseEdit(entityId);
                RestoreEntityFromSnapshot(entityId);
                message = "移动提交失败，已恢复权威位置：" + exception.Message;
            }
        }

        private void BeginOneShotTransform(float yawDelta, float scaleDelta)
        {
            SceneEntity entity = FindEntity(selectedEntityId);
            if (entity == null || !adapter.IsReady)
            {
                message = "请先选择一个可编辑对象。";
                return;
            }
            EntityTransform candidate = entity.transform.Clone();
            float proposedYaw = candidate.yawDegrees + yawDelta;
            candidate.yawDegrees = GardenSpaceMapper.NormalizeYaw(yawDelta != 0f && angleSnapping
                ? Mathf.Round(proposedYaw / ObjectAngleStep) * ObjectAngleStep : proposedYaw);
            candidate.uniformScale += scaleDelta;
            if (!EditorAssetLibrary.TryGet(entity.assetId, out GrayboxAssetSpec spec)) return;
            candidate.uniformScale = Mathf.Clamp(candidate.uniformScale, spec.MinimumScale, spec.MaximumScale);
            string validation = ValidatePose(entity.assetId, candidate, entity.entityId);
            if (validation != null)
            {
                message = validation;
                return;
            }
            pendingEdit = PendingEdit.OneShotTransform;
            pendingLeaseEntityId = entity.entityId;
            pendingTransform = candidate;
            RequestLease(entity.entityId);
        }

        private void BeginDelete()
        {
            SceneEntity entity = FindEntity(selectedEntityId);
            if (entity == null || !adapter.IsReady)
            {
                message = "请先选择一个可编辑对象。";
                return;
            }
            pendingEdit = PendingEdit.Delete;
            pendingLeaseEntityId = entity.entityId;
            pendingTransform = null;
            RequestLease(entity.entityId);
        }

        private void CommitOneShotEdit()
        {
            if (!leaseGranted || string.IsNullOrEmpty(pendingLeaseEntityId)) return;
            string entityId = pendingLeaseEntityId;
            if (pendingEdit == PendingEdit.Delete)
            {
                ClearPendingState();
                try
                {
                    adapter.Delete(entityId);
                    SelectEntity(null);
                    message = "删除命令已提交；权威快照决定对象是否移除。";
                }
                catch (Exception exception)
                {
                    adapter.ReleaseEdit(entityId);
                    message = "删除失败：" + exception.Message;
                }
                return;
            }

            if (pendingEdit != PendingEdit.OneShotTransform || pendingTransform == null)
            {
                CancelPendingEdit("变换请求已失效。");
                return;
            }
            SceneEntity entity = FindEntity(entityId);
            if (entity == null)
            {
                CancelPendingEdit("对象已不存在。");
                return;
            }
            string validation = ValidatePose(entity.assetId, pendingTransform, entityId);
            if (validation != null)
            {
                CancelPendingEdit(validation);
                return;
            }
            EntityTransform finalTransform = pendingTransform.Clone();
            string assetId = entity.assetId;
            ClearPendingState();
            try
            {
                adapter.Submit(EditCommandType.SetTransform, entityId, finalTransform, assetId);
                message = "等比变换命令已提交；正式结果以权威快照为准。";
            }
            catch (Exception exception)
            {
                adapter.ReleaseEdit(entityId);
                message = "变换提交失败：" + exception.Message;
            }
        }

        private void UpdateLeaseRenewal()
        {
            if (pendingEdit != PendingEdit.Drag || !leaseGranted || !adapter.IsReady || awaitingLeaseRenewal ||
                Time.unscaledTimeAsDouble < nextLeaseRenewalAt || string.IsNullOrEmpty(pendingLeaseEntityId)) return;
            awaitingLeaseRenewal = true;
            nextLeaseRenewalAt = Time.unscaledTimeAsDouble + LeaseRenewalSeconds;
            try
            {
                string commandId = adapter.RenewEdit(pendingLeaseEntityId);
                if (awaitingLeaseRenewal) pendingRenewalCommandId = commandId;
            }
            catch (Exception exception)
            {
                awaitingLeaseRenewal = false;
                CancelPendingEdit("占用续期失败：" + exception.Message);
            }
        }

        private void CancelPendingEdit(string reason)
        {
            string entityId = pendingLeaseEntityId;
            bool release = leaseGranted || awaitingLease || awaitingLeaseRenewal;
            ClearPendingState();
            if (release && !string.IsNullOrEmpty(entityId) && adapter != null && adapter.IsReady)
            {
                try { adapter.ReleaseEdit(entityId); } catch { }
            }
            RestoreEntityFromSnapshot(entityId);
            message = reason;
        }

        private void ClearPendingState()
        {
            HideDragGhost();
            awaitingLease = false;
            leaseGranted = false;
            awaitingLeaseRenewal = false;
            pendingLeaseCommandId = null;
            pendingRenewalCommandId = null;
            pendingLeaseEntityId = null;
            pendingTransform = null;
            pendingEdit = PendingEdit.None;
            leaseReplyReady = false;
            leaseReplyAccepted = false;
            leaseReplyReason = null;
            leaseRenewalDenied = false;
        }

        private void RestoreEntityFromSnapshot(string entityId)
        {
            HideDragGhost();
        }

        private void SelectEntity(string entityId)
        {
            selectedEntityId = entityId;
            if (!string.IsNullOrEmpty(entityId))
            {
                SceneEntity entity = FindEntity(entityId);
                if (entity != null)
                {
                    if (assets.Exists(asset => asset.Id == entity.assetId))
                    {
                        selectedAssetId = entity.assetId;
                        BuildPreviewForAsset();
                    }
                }
            }
            UpdateSelectionOutline();
        }

        private void UpdateSelectionOutline()
        {
            if (selectionLines == null) return;
            SceneEntity entity = FindEntity(selectedEntityId);
            if (entity == null || !EditorAssetLibrary.TryGet(entity.assetId, out GrayboxAssetSpec spec))
            {
                foreach (LineRenderer line in selectionLines)
                    if (line != null) line.enabled = false;
                return;
            }

            float halfWidth = spec.WidthMeters * entity.transform.uniformScale * 0.5f;
            float halfDepth = spec.DepthMeters * entity.transform.DepthScale * 0.5f;
            float height = spec.HeightMeters * entity.transform.uniformScale;
            Vector3[] corners =
            {
                new Vector3(-halfWidth, 0f, -halfDepth), new Vector3(halfWidth, 0f, -halfDepth),
                new Vector3(halfWidth, 0f, halfDepth), new Vector3(-halfWidth, 0f, halfDepth),
                new Vector3(-halfWidth, height, -halfDepth), new Vector3(halfWidth, height, -halfDepth),
                new Vector3(halfWidth, height, halfDepth), new Vector3(-halfWidth, height, halfDepth)
            };
            int[] from = { 0, 1, 2, 3, 4, 5, 6, 7, 0, 1, 2, 3 };
            int[] to = { 1, 2, 3, 0, 5, 6, 7, 4, 4, 5, 6, 7 };
            Quaternion yaw = Quaternion.Euler(0f, entity.transform.yawDegrees, 0f);
            Vector3 origin = new Vector3(entity.transform.positionMeters.x,
                entity.transform.positionMeters.y, entity.transform.positionMeters.z) - RenderOrigin;
            for (int index = 0; index < selectionLines.Length; index++)
            {
                selectionLines[index].SetPosition(0, yardRoot.TransformPoint(origin + yaw * corners[from[index]]));
                selectionLines[index].SetPosition(1, yardRoot.TransformPoint(origin + yaw * corners[to[index]]));
                selectionLines[index].enabled = true;
            }
        }

        private void OnSnapshotChanged(SpaceDocument document)
        {
            if (document == null || document.entities == null) return;
            SpaceDocument previousDocument = currentDocument;
            string previousTemplate = currentDocument == null ? null : currentDocument.templateId;
            bool epochChanged = !string.IsNullOrEmpty(lastDocumentEpoch) && lastDocumentEpoch != document.documentEpoch;
            bool templateChanged = previousTemplate != null && previousTemplate != document.templateId;
            if (epochChanged || templateChanged)
            {
                workshopId = nearbyPrompt = null;
                craftButtonVersion = -1;
                localMap = false;
                mapCenter = Vector3.zero;
                fullScaleMenuPoseKnown = false;
                guideActive = false;
                visitedGuideStops = 0;
                guideCompleted = false;
                RefreshGuideMarker();
                ClearRemoteRoomState();
                commandReplies.Clear();
                snapshotResetPending = true;
                snapshotReturnPending = snapshotReturnPending || fullScaleMode;
                suppressInputUntilReleased = true;
                previewValid = false;
                hasEntryAnchor = false;
                selectedEntityId = null;
                SetPreviewVisible(false, false);
                HideDragGhost();
            }
            lastDocumentEpoch = document.documentEpoch;
            currentDocument = document;
            if (!epochChanged && previousDocument != null && previousDocument.revision != document.revision)
            {
                foreach (string entityId in new List<string>(remotePreviews.Keys)) ClearRemotePreview(entityId);
            }
            bool previousChallengeHistorical = challengeState.IsHistorical;
            challengeState.OnDocumentChanged(document.documentEpoch, document.revision);
            if (challengeState.IsHistorical) guideCompleted = false;
            if (!previousChallengeHistorical && challengeState.IsHistorical)
                message = "布局已更新；先前透窗结果仅供回顾，请按当前布局重查。";
            if (pendingChallengeRequestId != null && previousDocument != null &&
                (epochChanged || previousDocument.revision != document.revision)) pendingChallengeHistorical = true;
            SceneEntity changed = Workshop.ChangedSurface(previousDocument, currentDocument);
            if (changed != null)
            {
                if (entityViews.TryGetValue(changed.entityId, out GameObject station))
                    WorkshopVisual.Sync(station, changed, sharedCubeMesh, sharedCubeMaterial, adapter.ClientId);
                return;
            }
            RefreshStage();
        }

        private void RefreshStage()
        {
            SpaceDocument document = currentDocument;
            bool open = WorldMap.IsOpen(document);
            if (localMap && document.Tile(WorldMap.TileAt(mapCenter.x), WorldMap.TileAt(mapCenter.z)) == null)
            {
                localMap = false;
                mapCenter = Vector3.zero;
            }
            if (!fullScaleMode && yardRoot.localScale.x != TableScale)
            {
                yardRoot.localScale = Vector3.one * TableScale;
                RememberMiniaturePose();
            }
            Vector3 focus = fullScaleMode ? visitorCenter : mapCenter;
            worldStage.Refresh(document, focus, focus, fullScaleMode ? 4 : 0, !fullScaleMode, !fullScaleMode && !localMap);
            HashSet<string> retained = new HashSet<string>(StringComparer.Ordinal);
            foreach (SceneEntity entity in document.entities)
            {
                if (open && !worldStage.IsDetailed(entity.entityId)) continue;
                if (entity == null || !EditorAssetLibrary.TryGet(entity.assetId, out GrayboxAssetSpec spec)) continue;
                retained.Add(entity.entityId);
                if (entityViews.TryGetValue(entity.entityId, out GameObject existingView) &&
                    (!entityAssetIds.TryGetValue(entity.entityId, out string existingAssetId) || existingAssetId != entity.assetId ||
                     !EntityViewMatchesAsset(existingView, spec)))
                    RemoveEntityView(entity.entityId, existingView);
                if (!entityViews.TryGetValue(entity.entityId, out GameObject view))
                {
                    view = CreateEntityView(entity, spec);
                    entityViews.Add(entity.entityId, view);
                    entityAssetIds.Add(entity.entityId, entity.assetId);
                }
                ApplyEntityPose(entity.transform, view.transform);
                WorkshopVisual.Sync(view, entity, sharedCubeMesh, sharedCubeMaterial, adapter.ClientId);
            }

            staleEntityIds.Clear();
            foreach (KeyValuePair<string, GameObject> item in entityViews)
                if (!retained.Contains(item.Key)) staleEntityIds.Add(item.Key);
            foreach (string entityId in staleEntityIds)
            {
                RemoveEntityView(entityId, entityViews[entityId]);
                if (selectedEntityId == entityId) selectedEntityId = null;
            }
            foreach (string entityId in new List<string>(leaseOwners.Keys))
                if (!retained.Contains(entityId)) leaseOwners.Remove(entityId);
            foreach (string entityId in new List<string>(remotePreviews.Keys))
                if (!retained.Contains(entityId)) ClearRemotePreview(entityId);
            UpdateBackdrop(document);
            presentation.UpdateGroundShade(stageMaterial, document, new Vector2(focus.x, focus.z),
                fullScaleMode ? 36f : localMap ? 12f : 60f);
            walkMotor?.Rebuild(currentDocument, yardRoot, RenderOrigin);
            if (!placementMode && previewObject != null) SetPreviewVisible(false, false);
        }

        private bool EntityViewMatchesAsset(GameObject view, GrayboxAssetSpec spec)
        {
            if (view == null || spec == null) return false;
            BoxCollider collider = view.GetComponent<BoxCollider>();
            Vector3 expectedSize = new Vector3(spec.WidthMeters, spec.HeightMeters, spec.DepthMeters);
            Vector3 expectedCenter = new Vector3(0f, spec.HeightMeters * 0.5f, 0f);
            return collider != null && Vector3.Distance(collider.size, expectedSize) < 0.0001f &&
                Vector3.Distance(collider.center, expectedCenter) < 0.0001f;
        }

        private void RemoveEntityView(string entityId, GameObject view)
        {
            if (view != null)
            {
                BoxCollider collider = view.GetComponent<BoxCollider>();
                if (collider != null)
                {
                    collider.enabled = false;
                    entityByCollider.Remove(collider);
                }
                Destroy(view);
            }
            entityViews.Remove(entityId);
            entityAssetIds.Remove(entityId);
        }

        private void ProcessSnapshotTransitions()
        {
            if (!snapshotResetPending) return;
            bool returnToMiniature = snapshotReturnPending;
            snapshotResetPending = false;
            snapshotReturnPending = false;
            if (returnToMiniature && fullScaleMode) ReturnToMiniature();
            else
            {
                UpdateVisitorRegistration(true);
                ResetTransientInteraction();
            }
            message = "作品版本已切换；已返回沙盘并取消未提交预览，请重新选择入园落点。";
        }

        private GameObject CreateEntityView(SceneEntity entity, GrayboxAssetSpec spec)
        {
            GameObject view = new GameObject("XR Editable " + spec.DisplayName + " " + ShortId(entity.entityId));
            view.transform.SetParent(yardRoot, false);
            BoxCollider collider = view.AddComponent<BoxCollider>();
            collider.center = new Vector3(0f, spec.HeightMeters * 0.5f, 0f);
            collider.size = new Vector3(spec.WidthMeters, spec.HeightMeters, spec.DepthMeters);
            entityByCollider.Add(collider, entity.entityId);
            presentation.Build(view.transform, entity.assetId, spec, sharedCubeMesh, sharedCubeMaterial);
            return view;
        }

        private void ApplyEntityPose(EntityTransform pose, Transform target)
        {
            if (pose == null || target == null) return;
            target.localPosition = new Vector3(pose.positionMeters.x, pose.positionMeters.y, pose.positionMeters.z) - RenderOrigin;
            target.localRotation = Quaternion.Euler(0f, pose.yawDegrees, 0f);
            target.localScale = new Vector3(pose.uniformScale, pose.uniformScale, pose.DepthScale);
        }

        private void UpdateBackdrop(SpaceDocument document)
        {
            if (document.templateId != JiangnanCourtyardTemplate.TemplateId)
            {
                if (backdropObject != null) Destroy(backdropObject);
                backdropObject = null;
                return;
            }
            if (backdropObject != null || !EditorAssetLibrary.TryGet(JiangnanCourtyardTemplate.FarTowerBackdropAssetId,
                    out GrayboxAssetSpec spec)) return;
            backdropObject = new GameObject("XR Garden Far Tower Backdrop");
            backdropObject.transform.SetParent(yardRoot, false);
            backdropObject.transform.localPosition = new Vector3(0f, 0f, 8f);
            presentation.Build(backdropObject.transform, spec.Id, spec, sharedCubeMesh, sharedCubeMaterial);
        }

        private SceneEntity FindEntity(string entityId)
        {
            if (string.IsNullOrEmpty(entityId) || currentDocument == null || currentDocument.entities == null) return null;
            return currentDocument.entities.Find(entity => entity != null && entity.entityId == entityId);
        }

        private string ValidatePose(string assetId, EntityTransform pose, string ignoredEntityId)
        {
            if (!EditorAssetLibrary.Catalog.TryGet(assetId, out AssetDefinition definition)) return "资产目录不存在当前资产。";
            return placementRules.ForDocument(currentDocument).ValidateTransform(definition, pose,
                currentDocument == null ? null : currentDocument.entities, ignoredEntityId);
        }

        private PositionMeters ToGardenMeters(Vector3 worldPosition)
        {
            Vector3 local = yardRoot.InverseTransformPoint(worldPosition) + RenderOrigin;
            return new PositionMeters(local.x, local.y, local.z);
        }

        private float Snap(float value)
        {
            return gridSnapping ? Mathf.Round(value / GridStep) * GridStep : value;
        }

        private void InvokePanelAction(string action)
        {
            if (pendingWorkAction != null)
            {
                if (action == "confirm_replace_work") ResolveWorkReplacement(true);
                else if (action == "cancel_replace_work") ResolveWorkReplacement(false);
                return;
            }
            if (pendingHostEntry != null)
            {
                if (action.StartsWith(HostKeyPrefix, StringComparison.Ordinal)) ApplyHostKey(action.Substring(HostKeyPrefix.Length));
                return;
            }
            bool localViewAction = action == "page_prev" || action == "page_next" || action == "model_library" || action == "menu_unfold" ||
                action == "cancel" || action == "menu_hide" || action.StartsWith("library_", StringComparison.Ordinal) ||
                action == "grid_snap" || action == "angle_snap" || action.StartsWith("move_", StringComparison.Ordinal) ||
                action.StartsWith("guide_", StringComparison.Ordinal) || action.StartsWith("mini_", StringComparison.Ordinal);
            bool recoveryAction = localViewAction || action == "host_address" || action == "host_port" || action == "join_pc" || action == "offline_copy" || action == "status" || action == "challenge_reset" ||
                action == "view_toggle" && fullScaleMode;
            if (recoveryAction && pendingEdit != PendingEdit.None) ResetTransientInteraction();
            else if (recoveryAction && placementMode)
            {
                if (continuousPlacement) ResetTransientInteractionForMenu();
                else ResetTransientInteraction();
            }
            if (pendingEdit != PendingEdit.None)
            {
                message = "请先完成或取消当前对象操作，再使用菜单。";
                return;
            }
            if (!adapter.IsReady && !recoveryAction)
            {
                message = "尚未取得权威快照；可编辑 PC 地址、重新加入或保留离线副本。";
                return;
            }
            bool editAction = action == "placement" ||
                action == "copy" || action == "delete" || action == "rotate" || action == "scale_down" || action == "scale_up" || action == "undo" ||
                action == "select_prev" || action == "select_next";
            if (fullScaleMode && editAction)
            {
                message = "园内观察态关闭实体编辑；请先返回沙盘。";
                return;
            }
            if (action.StartsWith("craft_", StringComparison.Ordinal)) { WorkshopButton(action); return; }
            switch (action)
            {
                case "menu_unfold":
                    RestorePanelPoseForCurrentMode();
                    SetPanelVisible(true);
                    message = "菜单已展开并固定在原处。";
                    break;
                case "model_library": SetMenuPage(menuPageIndex == 4 ? 0 : 4); break;
                case "library_all": SetLibraryCategory(AssetLibraryCategory.All); break;
                case "library_structure": SetLibraryCategory(AssetLibraryCategory.Structure); break;
                case "library_landscape": SetLibraryCategory(AssetLibraryCategory.Landscape); break;
                case "library_furniture": SetLibraryCategory(AssetLibraryCategory.Furniture); break;
                case "library_imported": SetLibraryCategory(AssetLibraryCategory.Imported); break;
                case "library_recent": SetLibraryCategory(AssetLibraryCategory.Recent); break;
                case "library_item_0": SelectLibraryAsset(0); break;
                case "library_item_1": SelectLibraryAsset(1); break;
                case "library_item_2": SelectLibraryAsset(2); break;
                case "library_item_3": SelectLibraryAsset(3); break;
                case "library_item_4": SelectLibraryAsset(4); break;
                case "page_prev": SetMenuPage(menuPageIndex - 1); message = "菜单已切换；入园/沙盘按钮在每页保留。"; break;
                case "page_next": SetMenuPage(menuPageIndex + 1); message = "菜单已切换；入园/沙盘按钮在每页保留。"; break;
                case "cancel":
                case "move_cancel": ResetTransientInteraction(); message = "未提交预览已取消，正式数据未改变。"; break;
                case "menu_hide":
                case "move_hide":
                    if (continuousPlacement) ResetTransientInteractionForMenu();
                    else ResetTransientInteraction();
                    SetPanelVisible(false);
                    message = "右手主按钮可随时召回菜单。";
                    break;
                case "select_prev": CycleSelectedEntity(-1); break;
                case "select_next": CycleSelectedEntity(1); break;
                case "grid_snap":
                    gridSnapping = !gridSnapping;
                    buttonLabels["grid_snap"].text = "网格：" + (gridSnapping ? "开" : "关");
                    message = gridSnapping ? "位置按庭院坐标 0.25m 吸附。" : "位置使用连续庭院坐标；沙盘比例不变。";
                    break;
                case "angle_snap":
                    angleSnapping = !angleSnapping;
                    buttonLabels["angle_snap"].text = "角度：" + (angleSnapping ? "开" : "关");
                    buttonLabels["rotate"].text = angleSnapping ? "旋转30°" : "旋转5°";
                    message = angleSnapping ? "对象旋转吸附到 30°；原有对象不自动变化。" : "对象旋转改为 5°细调，不吸附原角度。";
                    break;
                case "mini_left": AdjustMiniature(new Vector3(-0.1f, 0f, 0f), 0f, false); break;
                case "mini_right": AdjustMiniature(new Vector3(0.1f, 0f, 0f), 0f, false); break;
                case "mini_forward": AdjustMiniature(new Vector3(0f, 0f, 0.1f), 0f, false); break;
                case "mini_back": AdjustMiniature(new Vector3(0f, 0f, -0.1f), 0f, false); break;
                case "mini_up": AdjustMiniature(new Vector3(0f, 0.1f, 0f), 0f, false); break;
                case "mini_down": AdjustMiniature(new Vector3(0f, -0.1f, 0f), 0f, false); break;
                case "mini_rotate_left": AdjustMiniature(Vector3.zero, -15f, false); break;
                case "mini_rotate_right": AdjustMiniature(Vector3.zero, 15f, false); break;
                case "mini_recall": AdjustMiniature(Vector3.zero, 0f, true); break;
                case "placement":
                    continuousPlacement = !continuousPlacement;
                    placementMode = false;
                    SetPreviewVisible(false, false);
                    buttonLabels["placement"].text = continuousPlacement ? "连续：开" : "连续放置";
                    message = continuousPlacement ? "连续放置已开启；选择模型后自动收起菜单。" : "连续放置已关闭。";
                    break;
                case "template_open":
                case "template_blocked":
                case "street_ancient":
                case "street_city":
                case "street_demo":
                case "street_demo_load":
                case "world_new":
                case "world_copy":
                case "world_load":
                case "new_work":
                case "load": BeginWorkReplacement(action); break;
                case "street_blank": BeginWorkReplacement("world_new"); break;
                case "street_load": BeginWorkReplacement("world_load"); break;
                case "street_save": SaveWork(); break;
                case "pin_narrow": StreetFeedback(StreetKit.Narrow); break;
                case "pin_blocked": StreetFeedback(StreetKit.Blocked); break;
                case "pin_wish": StreetFeedback(StreetKit.Wish); break;
                case "pin_close": StreetFeedback(null); break;
                case "pin_help": message = "入场后在脚下留下标记。现场复核后回到标记两米内，点关闭标记。"; break;
                case "world_sky":
                    if (adapter.IsReady) adapter.SetSky(currentDocument.environmentPreset == WorldMap.Dusk ? WorldMap.Day : WorldMap.Dusk);
                    break;
                case "world_budget":
                    worldStage.ResidentLimit = worldStage.ResidentLimit >= 640 ? 160 : worldStage.ResidentLimit * 2;
                    RefreshStage();
                    message = "近景精细物件预算 " + worldStage.ResidentLimit + " 件";
                    break;
                case "world_overview": SetMapView(false); break;
                case "world_local": SetMapView(true); break;
                case "world_west": ExtendMap(-1, 0); break;
                case "world_east": ExtendMap(1, 0); break;
                case "world_north": ExtendMap(0, 1); break;
                case "world_south": ExtendMap(0, -1); break;
                case "world_help": message = "左扳机选地块，切局部细调，入场进入实景。铺地从选点沿指定方向延伸。"; break;
                case "view_toggle": if (fullScaleMode) ReturnToMiniature(); else EnterFullScale(); break;
                case "challenge": EvaluateChallenge(); break;
                case "challenge_reset": CancelChallengeCheck(); challengeState.Reset(); guideCompleted = false; message = "透窗任务结果已重置。"; break;
                case "copy": CopySelected(); break;
                case "delete": BeginDelete(); break;
                case "rotate": BeginOneShotTransform(angleSnapping ? ObjectAngleStep : 5f, 0f); break;
                case "scale_down": BeginOneShotTransform(0f, -0.1f); break;
                case "scale_up": BeginOneShotTransform(0f, 0.1f); break;
                case "undo": message = adapter.UndoLatest() ?? "已请求撤销本人最近一次正式修改。"; break;
                case "save": SaveWork(); break;
                case "host_address": BeginHostEntry(false); break;
                case "host_port": BeginHostEntry(true); break;
                case "join_pc": JoinPcHost(); break;
                case "offline_copy": MakeOfflineCopy(); break;
                case "move_mode":
                    locomotionMode = (locomotionMode + 1) % 3;
                    buttonLabels["move_mode"].text = "移动：" + (locomotionMode == 0 ? "瞬移" : locomotionMode == 1 ? "摇杆" : "两者");
                    ResetTransientInteraction();
                    message = "移动设置已更新；收起菜单并松开摇杆后生效。右摇杆固定30°转向。";
                    break;
                case "move_speed":
                    walkSpeedIndex = (walkSpeedIndex + 1) % WalkSpeeds.Length;
                    buttonLabels["move_speed"].text = "速度：" + (walkSpeedIndex == 0 ? "低" : walkSpeedIndex == 1 ? "中" : "高");
                    ResetTransientInteraction();
                    message = "连续移动速度 " + WalkSpeeds[walkSpeedIndex].ToString("0.0") + "m/s；未改变追踪尺度。";
                    break;
                case "move_deadzone":
                    stickDeadzone = stickDeadzone < 0.25f ? 0.3f : stickDeadzone < 0.35f ? 0.4f : 0.2f;
                    buttonLabels["move_deadzone"].text = "死区：" + Mathf.RoundToInt(stickDeadzone * 100f) + "%";
                    ResetTransientInteraction();
                    message = "摇杆死区已调整；收起菜单并回中后可移动。";
                    break;
                case "move_help":
                case "teleport_hint": message = "入园：左摇杆前后/侧移，右摇杆30°转向；左扳机瞬移；右手主键召回菜单。"; break;
                case "guide_start": StartVisitGuide(); break;
                case "guide_spot": MoveToGuidePoint(); break;
                case "guide_next": NextGuidePoint(); break;
                case "guide_adjust": SelectGuideOccluder(); break;
                case "guide_check":
                    if (!guideActive)
                    {
                        StartVisitGuide();
                        break;
                    }
                    if (visitedGuideStops != 0b11)
                    {
                        message = "先依次到达铺地与水岸、亭内与竹石两站，再检查中央透窗。";
                        break;
                    }
                    guidePointIndex = 2;
                    if (MoveToGuidePoint()) EvaluateChallenge();
                    break;
                case "guide_reset":
                    CancelChallengeCheck(); challengeState.Reset(); guideCompleted = false; guidePointIndex = 0; visitedGuideStops = 0;
                    RefreshGuideMarker(); message = "引导和任务记录已重置；作品布局、修订和存档未改变。";
                    break;
            }
        }

        private void StartVisitGuide()
        {
            if (currentDocument == null || currentDocument.templateId != JiangnanCourtyardTemplate.TemplateId)
            {
                message = "请先在任务页加载小院；练习可选遮挡布局，已有作品请先保存。";
                return;
            }
            guideActive = true;
            guidePointIndex = 0;
            visitedGuideStops = 0;
            guideCompleted = false;
            CancelChallengeCheck();
            challengeState.Reset();
            RefreshGuideMarker();
            message = "第1站：铺地与水岸。选到观察位或自行走到金色环；右手主键召回菜单。";
        }

        private bool MoveToGuidePoint()
        {
            if (!guideActive || !adapter.IsReady || !HasNormalTrackingScale())
            {
                message = "请先开始游园；连接恢复、摇杆松开后可继续。";
                return false;
            }
            Vector3 point = GuidePoints[guidePointIndex];
            PositionMeters anchor = new PositionMeters(point.x, 0f, point.z);
            string error = ValidateStandingAnchor(anchor);
            if (error != null) { message = "观察位被当前布局占用；可在沙盘移开实体后重试。"; return false; }
            if (!fullScaleMode)
            {
                entryAnchorMeters = anchor;
                hasEntryAnchor = true;
                EnterFullScale();
                if (!fullScaleMode) return false;
            }
            else
            {
                walkMotor.SetActive(false);
                Vector3 offset = point - trackingCamera.transform.position;
                offset.y = 0f;
                xrOrigin.position += offset;
                float yaw = Mathf.Atan2(trackingCamera.transform.forward.x, trackingCamera.transform.forward.z) * Mathf.Rad2Deg;
                Vector3 headBefore = trackingCamera.transform.position;
                xrOrigin.rotation = Quaternion.AngleAxis(-yaw, Vector3.up) * xrOrigin.rotation;
                xrOrigin.position += headBefore - trackingCamera.transform.position;
                walkMotor.SetActive(true);
            }
            ResetTransientInteraction();
            UpdateVisitorRegistration(false, true);
            RefreshGuideMarker();
            message = guidePointIndex == 0 ? "观察石铺地的接缝和右侧池岸；菜单下一站继续。" :
                guidePointIndex == 1 ? "亭内可行走，亭柱阻挡；看梁枋、檐角与竹石轮廓，然后下一站。" :
                "面向月洞看塔，选择入园复查；被遮挡时可定位遮挡并返回沙盘调整。";
            return true;
        }

        private void NextGuidePoint()
        {
            if (!guideActive || !fullScaleMode) { message = "开始游园并到达观察位后再继续。"; return; }
            Vector3 feet = trackingCamera.transform.position; feet.y = 0f;
            if (Vector3.Distance(feet, GuidePoints[guidePointIndex]) > 0.75f)
            {
                message = "先走近金色观察环；或选择到观察位使用安全瞬移。";
                return;
            }
            if (guidePointIndex < 2) visitedGuideStops |= 1 << guidePointIndex;
            if (guidePointIndex < 2) guidePointIndex++;
            RefreshGuideMarker();
            message = "下一站：" + GuideNames[guidePointIndex] + "。可自行漫游或选择到观察位。";
        }

        private void SelectGuideOccluder()
        {
            string blocker = challengeState.CurrentResult?.MainOccluderEntityId;
            if (challengeState.IsHistorical || string.IsNullOrEmpty(blocker) || FindEntity(blocker) == null)
            {
                message = "请先按当前视点检查透窗，得到有效的主要遮挡物。";
                return;
            }
            if (fullScaleMode) ReturnToMiniature();
            SelectEntity(blocker);
            SetMenuPage(0);
            message = "已选中主要遮挡物；在沙盘移动它，随后到引导页入园复查。";
        }

        private void RefreshGuideMarker()
        {
            if (guideMarker != null) { guideMarker.SetActive(false); Destroy(guideMarker); guideMarker = null; }
            if (!guideActive || yardRoot == null || rayMaterial == null) return;
            guideMarker = new GameObject("Visit observation ring " + (guidePointIndex + 1));
            guideMarker.transform.SetParent(yardRoot, false);
            guideMarker.transform.localPosition = GuidePoints[guidePointIndex] + Vector3.up * 0.20f;
            LineRenderer line = guideMarker.AddComponent<LineRenderer>();
            line.useWorldSpace = false;
            line.sharedMaterial = rayMaterial;
            line.loop = true;
            line.positionCount = 32;
            line.widthMultiplier = 0.016f;
            line.startColor = line.endColor = new Color(0.92f, 0.68f, 0.27f, 1f);
            for (int i = 0; i < 32; i++)
            {
                float angle = i * Mathf.PI * 2f / 32f;
                line.SetPosition(i, new Vector3(Mathf.Cos(angle) * 0.48f, 0f, Mathf.Sin(angle) * 0.48f));
            }
        }

        private void BeginWorkReplacement(string action)
        {
            if (!adapter.CanControlWork || fullScaleMode)
            {
                message = fullScaleMode ? "请先回到沙盘再替换作品。" : "共享作品只能由 PC 主持端替换。";
                return;
            }
            ResetTransientInteraction();
            pendingWorkAction = action;
            RefreshMenuPage();
            message = "确认后才会替换当前作品；如需保留请先取消，然后保存。";
        }

        private void ResolveWorkReplacement(bool confirm)
        {
            string action = pendingWorkAction;
            pendingWorkAction = null;
            RefreshMenuPage();
            if (!confirm || !adapter.CanControlWork || !adapter.IsReady || fullScaleMode)
            {
                message = "已取消替换，当前作品未改变。";
                return;
            }
            switch (action)
            {
                case "load": LoadWork(); break;
                case "street_demo":
                    adapter.CreateExhibition();
                    message = "锦市灯会 · 西绣旗、东青陶，东侧新区看纪念旗。保存使用独立灯会槽。";
                    break;
                case "street_demo_load": LoadSlot(UnityWorkStoreFactory.ExhibitionWorkId); break;
                case "street_ancient":
                case "street_city":
                    adapter.CreateStreet(action == "street_city");
                    message = "街区已载入，左扳机选落点后入场。";
                    break;
                case "world_load": LoadSlot(UnityWorkStoreFactory.WorldWorkId); break;
                case "world_new":
                case "world_copy":
                    adapter.CreateOpenWorld(action == "world_copy");
                    if (action == "world_copy") SaveWork();
                    break;
                case "template_open": LoadCourtyardTemplate(false); break;
                case "template_blocked": LoadCourtyardTemplate(true); break;
                case "new_work":
                    try
                    {
                        adapter.ResetWork();
                        CancelChallengeCheck();
                        challengeState.Reset();
                        guideActive = false;
                        visitedGuideStops = 0;
                        guideCompleted = false;
                        RefreshGuideMarker();
                        message = "已新建空院，当前编辑对象为零。";
                    }
                    catch (Exception exception) { message = "新建空院失败：" + exception.Message; }
                    break;
            }
        }

        private void StreetFeedback(string kind)
        {
            if (!fullScaleMode || !WorldMap.IsOpen(currentDocument) || trackingCamera == null || !adapter.IsReady)
            {
                message = "请先进入街区，在现场操作反馈标记。";
                return;
            }
            PositionMeters feet = ToGardenMeters(trackingCamera.transform.position);
            feet.y = 0;
            SceneEntity nearest = null;
            float distance = 4.0001f;
            foreach (SceneEntity item in currentDocument.entities)
            {
                if (!StreetKit.IsPin(item.assetId)) continue;
                PositionMeters p = item.transform.positionMeters;
                float squared = (p.x - feet.x) * (p.x - feet.x) + (p.z - feet.z) * (p.z - feet.z);
                if (squared >= distance) continue;
                nearest = item;
                distance = squared;
            }
            var plan = new StreetPlan();
            if (kind == null)
            {
                if (nearest == null) { message = "两米内没有待复核标记。"; return; }
                plan.remove = true;
                plan.edits.Add(nearest.Clone());
            }
            else
            {
                if (distance < .16f) { message = "此处已有反馈，请先复核或换个位置。"; return; }
                plan.Place(kind, feet.x, feet.z, trackingCamera.transform.eulerAngles.y);
            }
            CommandResult result = adapter.BuildPlan(plan);
            message = result == null ? "已发送现场反馈，等待主机确认。" : !result.accepted ? result.reason :
                kind == null ? "已关闭最近的标记。" : "已留下反馈，PC 规划页可定位。";
        }

        private void CycleSelectedEntity(int direction)
        {
            if (currentDocument == null || currentDocument.entities == null || currentDocument.entities.Count == 0)
            {
                SelectEntity(null);
                message = "当前没有可选择的对象；先放置一个资产。";
                return;
            }
            ResetTransientInteraction();
            List<SceneEntity> selectable = currentDocument.entities.FindAll(entity => entity != null &&
                entity.assetId != JiangnanCourtyardTemplate.FarTowerBackdropAssetId && EditorAssetLibrary.TryGet(entity.assetId, out _));
            if (selectable.Count == 0) { SelectEntity(null); message = "当前没有可编辑对象。"; return; }
            int selectedIndex = selectable.FindIndex(entity => entity.entityId == selectedEntityId);
            int nextIndex = selectedIndex < 0 ? direction < 0 ? selectable.Count - 1 : 0 :
                (selectedIndex + direction + selectable.Count) % selectable.Count;
            SceneEntity selected = selectable[nextIndex];
            SelectEntity(selected.entityId);
            EditorAssetLibrary.TryGet(selected.assetId, out GrayboxAssetSpec spec);
            message = "列表选中 " + (nextIndex + 1) + "/" + selectable.Count + "：" + spec.DisplayName + " · " + ShortId(selected.entityId);
        }

        private void AdjustMiniature(Vector3 cameraOffset, float yawDelta, bool recall)
        {
            if (fullScaleMode) { message = "请先返回沙盘，再调整沙盘的位置和高度。"; return; }
            if (!HasNormalTrackingScale()) { message = "XR Origin 追踪尺度异常，沙盘调整已拒绝。"; return; }
            ResetTransientInteraction();
            Vector3 forward = Vector3.ProjectOnPlane(trackingCamera.transform.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.ProjectOnPlane(xrOrigin.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.0001f) forward = Vector3.forward;
            forward.Normalize();
            Vector3 right = Vector3.Cross(Vector3.up, forward);
            Vector3 position = recall ? trackingCamera.transform.position + forward * 0.75f :
                yardRoot.position + right * cameraOffset.x + Vector3.up * cameraOffset.y + forward * cameraOffset.z;
            float requestedHeight = recall ? trackingCamera.transform.position.y - xrOrigin.position.y - 0.45f :
                position.y - xrOrigin.position.y;
            position.y = xrOrigin.position.y + Mathf.Clamp(requestedHeight, 0.35f, 1.25f);
            Vector3 horizontalOffset = Vector3.ProjectOnPlane(position - trackingCamera.transform.position, Vector3.up);
            float horizontalDistance = horizontalOffset.magnitude;
            Vector3 boundedDirection = horizontalDistance > 0.0001f ? horizontalOffset / horizontalDistance : forward;
            Vector3 boundedOffset = boundedDirection * Mathf.Clamp(horizontalDistance, 0.55f, 1.5f);
            position.x = trackingCamera.transform.position.x + boundedOffset.x;
            position.z = trackingCamera.transform.position.z + boundedOffset.z;
            float yaw = recall ? Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg : yardRoot.eulerAngles.y + yawDelta;
            yardRoot.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
            if (yardRoot.parent != null && !HasUnitWorldScale(yardRoot.parent)) yardRoot.SetParent(null, true);
            yardRoot.localScale = Vector3.one * TableScale;
            RememberMiniaturePose();
            UpdateSelectionOutline();
            message = recall ? "沙盘已召回眼前；高度适配当前头部，仍为 1:15。" :
                "已调整沙盘视图；高度限于追踪原点上方 0.35–1.25m，庭院数据不变。";
        }

        private void RememberMiniaturePose()
        {
            miniRootParent = yardRoot.parent;
            miniRootLocalPosition = yardRoot.localPosition;
            miniRootLocalRotation = yardRoot.localRotation;
            miniRootLocalScale = yardRoot.localScale;
            viewTransition = new GardenViewTransitionState(new GardenViewFrame(
                new PositionMeters(yardRoot.position.x, yardRoot.position.y, yardRoot.position.z), yardRoot.eulerAngles.y, TableScale), currentDocument);
        }

        private void CopySelected()
        {
            SceneEntity selected = FindEntity(selectedEntityId);
            if (selected == null || !adapter.IsReady) { message = "请先选择一个对象。"; return; }
            if (currentDocument.entities.Count >= placementRules.ForDocument(currentDocument).EntityLimit) { message = "已达到庭院物件上限。"; return; }
            EntityTransform candidate = selected.transform.Clone();
            candidate.positionMeters.x = Snap(candidate.positionMeters.x + 0.5f);
            string validation = ValidatePose(selected.assetId, candidate, null);
            if (validation != null) { message = "院落内无法放置副本：" + validation; return; }
            try
            {
                string copyId = adapter.Duplicate(selected, candidate);
                SelectEntity(copyId);
                message = "复制命令已提交；等待权威快照确认。";
            }
            catch (Exception exception) { message = "复制被拒绝：" + exception.Message; }
        }

        private void LoadCourtyardTemplate(bool blocked)
        {
            if (!adapter.CanControlWork)
            {
                message = "共享房间模板由 PC 主持端控制。";
                return;
            }
            try
            {
                adapter.LoadCourtyardReference(blocked);
                challengeState.Reset();
                guideActive = false;
                visitedGuideStops = 0;
                guideCompleted = false;
                RefreshGuideMarker();
                placementMode = false;
                message = blocked ? "已加载遮挡参考布局。" : "已加载成功参考布局。";
            }
            catch (Exception exception) { message = "庭院模板加载失败：" + exception.Message; }
        }

        private void SetMapView(bool local)
        {
            if (fullScaleMode || !WorldMap.IsOpen(currentDocument)) { message = "请在开放世界沙盘中操作。"; return; }
            if (local && !hasEntryAnchor) { message = "先用左扳机选择街坊内的落点。"; return; }
            ResetTransientInteraction();
            localMap = local;
            mapCenter = local ? WorldStage.TileCenter(new Vector3(entryAnchorMeters.x, 0, entryAnchorMeters.z)) : Vector3.zero;
            RefreshStage();
            message = local ? "局部沙盘 1:15，可编辑当前地块。" : "已返回全景沙盘。";
        }

        private void ExtendMap(int dx, int dz)
        {
            if (fullScaleMode || !WorldMap.IsOpen(currentDocument) || !adapter.IsReady) { message = "请在开放世界沙盘中操作。"; return; }
            int x = hasEntryAnchor ? WorldMap.TileAt(entryAnchorMeters.x) : 0;
            int z = hasEntryAnchor ? WorldMap.TileAt(entryAnchorMeters.z) : 0;
            while (currentDocument.Tile(x, z) != null) { x += dx; z += dz; }
            CommandResult result = adapter.ExtendTile(x, z);
            message = result == null ? "已请求主持端确认铺地。" : result.accepted ? $"已铺设地块 ({x}, {z})。" : result.reason;
        }

        private void RecenterVisitor()
        {
            if (!fullScaleMode || !WorldMap.IsOpen(currentDocument)) return;
            Vector3 head = trackingCamera.transform.position;
            // Leave half a tile of hysteresis before moving the rendering origin again.
            float threshold = WorldMap.TileSize - .001f;
            if (Mathf.Abs(head.x) < threshold && Mathf.Abs(head.z) < threshold) return;
            Vector3 delta = WorldStage.TileCenter(head);
            walkMotor.SetActive(false);
            visitorCenter += delta;
            xrOrigin.position -= delta;
            panelObject.transform.position -= delta;
            fullScaleMenuPosition -= delta;
            UpdateFoldedMenuHandlePose();
            RefreshStage();
            walkMotor.SetActive(true);
        }

        private void EnterFullScale()
        {
            if (fullScaleMode || adapter == null || !adapter.IsReady || trackingCamera == null || xrOrigin == null) return;
            if (!HasNormalTrackingScale())
            {
                message = "XR Origin 必须保持正常 1:1 追踪尺度，不能进入院内。";
                return;
            }
            if (!TryChooseEntryAnchor(out PositionMeters anchor, out string anchorError))
            {
                message = "不能入园：" + anchorError;
                return;
            }
            UpdateVisitorRegistration(true);
            ResetTransientInteraction();
            RememberPanelPoseForCurrentMode();
            savedOriginRotation = xrOrigin.rotation;
            savedOriginPosition = xrOrigin.position;
            Vector3 trackedHeadLocal = xrOrigin.InverseTransformPoint(trackingCamera.transform.position);
            Vector3 trackedForward = xrOrigin.InverseTransformDirection(trackingCamera.transform.forward);
            float trackedHeadYaw = Mathf.Atan2(trackedForward.x, trackedForward.z) * Mathf.Rad2Deg;
            if (!viewTransition.TryEnterFullScale(anchor, 0f,
                    new PositionMeters(trackedHeadLocal.x, trackedHeadLocal.y, trackedHeadLocal.z), trackedHeadYaw,
                    0f, out string error))
            {
                message = error;
                return;
            }
            GardenViewFrame fullFrame = viewTransition.FullScaleFrame;
            Vector3 priorCenter = visitorCenter;
            visitorCenter = WorldMap.IsOpen(currentDocument) ? WorldStage.TileCenter(new Vector3(anchor.x, 0, anchor.z)) : Vector3.zero;
            if (fullScaleMenuPoseKnown) fullScaleMenuPosition += priorCenter - visitorCenter;
            xrOrigin.SetPositionAndRotation(new Vector3(fullFrame.OriginMeters.x, fullFrame.OriginMeters.y, fullFrame.OriginMeters.z) - visitorCenter,
                Quaternion.Euler(0f, fullFrame.YawDegrees, 0f));
            yardRoot.SetParent(null, true);
            yardRoot.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            yardRoot.localScale = Vector3.one;
            fullScaleMode = true;
            if (WorldMap.IsOpen(currentDocument)) RefreshStage();
            walkMotor.SetActive(true);
            if (fullScaleMenuPoseKnown) RestorePanelPoseForCurrentMode();
            else RecallPanelToCurrentView();
            SetPanelVisible(false);
            UpdateVisitorRegistration(false, true);
            message = "已进入1:1；左摇杆移动、右摇杆30°转向；左手扳机瞬移，右手主键召回菜单。";
        }

        private void ReturnToMiniature()
        {
            if (!fullScaleMode) return;
            LeaveWorkshop();
            walkMotor?.SetActive(false);
            CancelChallengeCheck();
            challengeState.MarkHistorical();
            guideCompleted = false;
            UpdateVisitorRegistration(true);
            ResetTransientInteraction();
            viewTransition.TryReturnToMiniature(out _, out _);
            xrOrigin.SetPositionAndRotation(savedOriginPosition, savedOriginRotation);
            if (yardRoot.parent != miniRootParent) yardRoot.SetParent(miniRootParent, false);
            yardRoot.localPosition = miniRootLocalPosition;
            yardRoot.localRotation = miniRootLocalRotation;
            yardRoot.localScale = miniRootLocalScale;
            fullScaleMode = false;
            RefreshStage();
            RestorePanelPoseForCurrentMode();
            SetPanelVisible(true);
            message = "已返回 1:" + Mathf.RoundToInt(1f / TableScale) + " 沙盘。";
        }

        private void SelectEntryAnchor(Ray ray)
        {
            if (!adapter.IsReady || !Physics.Raycast(ray, out RaycastHit hit, RayDistance, InteractionLayers, QueryTriggerInteraction.Ignore) || !IsFloor(hit.collider))
            {
                message = "在沙盘中用左手指向合法院地，选择入园落点。";
                return;
            }
            PositionMeters candidate = ToGardenMeters(hit.point);
            candidate.y = 0f;
            string error = ValidateStandingAnchor(candidate);
            if (error != null)
            {
                message = "入园落点无效：" + error;
                return;
            }
            entryAnchorMeters = candidate;
            hasEntryAnchor = true;
            message = "已选择入园落点；点击入园前会再次校验站立空间。";
        }

        private bool TryChooseEntryAnchor(out PositionMeters anchor, out string error)
        {
            anchor = entryAnchorMeters;
            error = null;
            if (hasEntryAnchor)
            {
                error = ValidateStandingAnchor(anchor);
                return error == null;
            }
            PositionMeters[] candidates =
            {
                new PositionMeters(0f, 0f, 0f), new PositionMeters(1f, 0f, 0f),
                new PositionMeters(-1f, 0f, 0f), new PositionMeters(0f, 0f, -1f),
                new PositionMeters(0f, 0f, 1f), new PositionMeters(1f, 0f, -1f),
                new PositionMeters(-1f, 0f, -1f)
            };
            foreach (PositionMeters candidate in candidates)
            {
                error = ValidateStandingAnchor(candidate);
                if (error != null) continue;
                anchor = candidate;
                return true;
            }
            error = "默认候选点均无安全站立空间；请先在沙盘选取合法落点。";
            return false;
        }

        private string ValidateStandingAnchor(PositionMeters anchor)
        {
            string floorError = VisitorSafety.ValidateFloorPosition(anchor, currentDocument);
            if (floorError != null) return floorError;
            if (currentDocument == null) return "尚无已确认作品快照。";
            return VisitorSafety.ValidateStandingPosition(EditorAssetLibrary.Catalog, currentDocument.entities, anchor, currentDocument);
        }

        private void TryTeleport(Ray ray)
        {
            if (!fullScaleMode || !adapter.IsReady || !HasNormalTrackingScale() ||
                !Physics.Raycast(ray, out RaycastHit hit, RayDistance, InteractionLayers, QueryTriggerInteraction.Ignore) || !IsFloor(hit.collider) ||
                Vector3.Dot(hit.normal, Vector3.up) < 0.95f)
            {
                message = "瞬移目标必须落在可达院地上。";
                return;
            }
            PositionMeters gardenPoint = ToGardenMeters(hit.point);
            gardenPoint.y = 0f;
            string error = ValidateStandingAnchor(gardenPoint);
            if (error != null)
            {
                message = "瞬移被拒绝：" + error;
                return;
            }
            Vector3 offset = hit.point - trackingCamera.transform.position;
            offset.y = 0f;
            walkMotor?.SetActive(false);
            xrOrigin.position += offset;
            walkMotor?.SetActive(true);
            UpdateVisitorRegistration(false, true);
            message = "已瞬移到有效院地。";
        }

        private void SnapTurn(float degrees)
        {
            walkMotor?.SetActive(false);
            Vector3 headBefore = trackingCamera.transform.position;
            xrOrigin.rotation = Quaternion.AngleAxis(degrees, Vector3.up) * xrOrigin.rotation;
            xrOrigin.position += headBefore - trackingCamera.transform.position;
            walkMotor?.SetActive(true);
            UpdateVisitorRegistration(false, true);
        }

        private void UpdateVisitorRegistration(bool inactive, bool force = false)
        {
            if (adapter == null) return;
            if (inactive)
            {
                nextVisitorPoseAt = 0d;
                try
                {
                    adapter.UpdateVisitorPose(false, new PositionMeters(0f, 0f, 0f));
                    visitorInactivePending = false;
                }
                catch (Exception exception)
                {
                    visitorInactivePending = true;
                    message = "离开观察态的通知待重试：" + exception.Message;
                }
                return;
            }
            if (visitorInactivePending || !fullScaleMode || !adapter.IsReady || trackingCamera == null || yardRoot == null ||
                !force && Time.unscaledTimeAsDouble < nextVisitorPoseAt) return;
            PositionMeters floorPosition = ToGardenMeters(trackingCamera.transform.position);
            floorPosition.y = 0f;
            nextVisitorPoseAt = Time.unscaledTimeAsDouble + 0.2d;
            if (VisitorSafety.ValidateFloorPosition(floorPosition, currentDocument) != null)
            {
                message = "当前位置超出安全站立范围；请用左手瞬移返回院地，或返回沙盘。";
                return;
            }
            try { adapter.UpdateVisitorPose(true, floorPosition); }
            catch (Exception exception) { message = "观察者位置未发送，将重试：" + exception.Message; }
        }

        private void EvaluateChallenge()
        {
            if (!fullScaleMode || trackingCamera == null || yardRoot == null)
            {
                message = "透窗借塔请在 1:1 入园模式中检查。";
                return;
            }
            if (pendingChallengeRequestId != null)
            {
                message = "正在等待透窗检查结果；可重置任务后重新检查。";
                return;
            }
            try
            {
                ReadChallengeObservation(out PositionMeters observer, out float yaw, out float pitch);
                RoomChallengeObservation observation = new RoomChallengeObservation
                {
                    positionMeters = observer,
                    yawDegrees = yaw,
                    pitchUpDegrees = pitch
                };
                pendingChallengeRequestId = adapter.RequestChallenge(observation);
                pendingChallengeObservation = observation;
                pendingChallengeHistorical = false;
                challengeReplyDeadline = Time.unscaledTimeAsDouble + 4d;
                message = "正在检查发起时的观察位姿；以最后确认的布局为准。";
                ProcessChallengeReply();
            }
            catch (Exception exception) { message = "透窗检查不可用：" + exception.Message; }
        }

        private void ProcessChallengeReply()
        {
            if (pendingChallengeRequestId == null) return;
            if (!fullScaleMode || !adapter.IsReady || !adapter.CanControlWork && !adapter.IsConnected)
            {
                CancelChallengeCheck();
                challengeState.MarkHistorical();
                message = "透窗检查已取消；没有可用的权威结果。";
                return;
            }
            if (Time.unscaledTimeAsDouble >= challengeReplyDeadline)
            {
                CancelChallengeCheck();
                message = "未收到权威透窗结果；检查连接后重试。";
                return;
            }
            RoomWireMessage reply = adapter.TakeChallengeReply(pendingChallengeRequestId);
            if (reply == null) return;
            bool wasMoved = pendingChallengeHistorical;
            CancelChallengeCheck();
            if (!reply.accepted)
            {
                message = "透窗检查未执行：" + reply.reason;
                return;
            }

            RoomChallengeObservation observation = reply.challengeObservation;
            ThroughWindowEvaluation result = challengeState.RecordEvaluation(reply.challengeOutcome.ToEvaluation(), observation.positionMeters,
                observation.yawDegrees, observation.pitchUpDegrees, reply.documentEpoch, reply.revision);
            if (wasMoved) challengeState.MarkHistorical();
            if (currentDocument != null) challengeState.OnDocumentChanged(currentDocument.documentEpoch, currentDocument.revision);
            UpdateChallengeObserver();
            if (challengeState.IsHistorical)
            {
                guideCompleted = false;
                message = "发起检查后布局或视点已变；收到的结果仅供回顾。";
                return;
            }

            string source = adapter.CanControlWork ? "本机检查" : "PC 主机检查";
            string count = "可见 " + result.VisibleSampleCount + "/" + result.TotalSampleCount;
            if (result.Kind != ThroughWindowResultKind.Visible) guideCompleted = false;
            switch (result.Kind)
            {
                case ThroughWindowResultKind.OutsideObservationZone:
                    message = source + "：请到庭院中央观察区面向月洞，再次检查。";
                    break;
                case ThroughWindowResultKind.NotVisibleThroughOpening:
                    message = source + "：" + count + "；请调整视点并对准月洞。";
                    break;
                case ThroughWindowResultKind.Occluded:
                    SceneEntity occluder = FindEntity(result.MainOccluderEntityId);
                    string blocker = occluder != null && EditorAssetLibrary.TryGet(occluder.assetId, out GrayboxAssetSpec spec)
                        ? spec.DisplayName + "（" + ShortId(result.MainOccluderEntityId) + "）" : ShortId(result.MainOccluderEntityId);
                    message = source + "：" + count + "；主要遮挡 " + blocker + "。";
                    break;
                case ThroughWindowResultKind.Visible:
                    if (guideActive && guidePointIndex == 2 && visitedGuideStops == 0b11) guideCompleted = true;
                    message = source + "：" + count + "；透窗借塔通过（几何提示，不是审美评分）。";
                    break;
            }
        }

        private void CancelChallengeCheck()
        {
            if (adapter != null && pendingChallengeRequestId != null) adapter.CancelChallengeRequest(pendingChallengeRequestId);
            pendingChallengeRequestId = null;
            pendingChallengeObservation = null;
            pendingChallengeHistorical = false;
        }

        private void UpdateChallengeObserver()
        {
            if (!fullScaleMode || trackingCamera == null || yardRoot == null ||
                (challengeState.CurrentResult == null || challengeState.IsHistorical) && pendingChallengeObservation == null) return;
            ReadChallengeObservation(out PositionMeters observer, out float yaw, out float pitch);
            if (pendingChallengeObservation != null && !pendingChallengeHistorical &&
                ThroughWindowChallengeState.HasMeaningfulObserverChange(pendingChallengeObservation.positionMeters,
                    pendingChallengeObservation.yawDegrees, pendingChallengeObservation.pitchUpDegrees, observer, yaw, pitch))
                pendingChallengeHistorical = true;
            bool previousHistorical = challengeState.IsHistorical;
            challengeState.OnObserverChanged(observer, yaw, pitch);
            if (!previousHistorical && challengeState.IsHistorical)
            {
                guideCompleted = false;
                message = "观察位姿已变；先前透窗结果仅供回顾，请按当前视点重查。";
            }
        }

        private void ReadChallengeObservation(out PositionMeters observer, out float yaw, out float pitch)
        {
            observer = ToGardenMeters(trackingCamera.transform.position);
            Vector3 forward = yardRoot.InverseTransformDirection(trackingCamera.transform.forward);
            yaw = GardenSpaceMapper.NormalizeYaw(Mathf.Atan2(forward.x, forward.z) * Mathf.Rad2Deg);
            pitch = Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        }

        private void SaveWork()
        {
            if (!adapter.CanControlWork)
            {
                message = "PC 主持端负责共享存档；客户端不能写入主机作品。";
                return;
            }
            WorkSaveResult result = adapter.SaveCurrentWork(workStore, UnityWorkStoreFactory.SlotFor(currentDocument));
            message = result.Succeeded ? "作品已保存到设备本地数据目录。" : "保存失败：" + result.Error;
        }

        private void LoadWork()
        {
            LoadSlot(UnityWorkStoreFactory.MainWorkId);
        }

        private void LoadSlot(string slot)
        {
            if (!adapter.CanControlWork)
            {
                message = "PC 主持端负责加载共享作品。";
                return;
            }
            WorkLoadResult result = adapter.LoadWork(workStore, slot);
            message = result.Succeeded ? result.RecoveredFromBackup ? "当前存档损坏，已载入上一版本。" : "已载入作品。" : "读取失败：" + result.Error;
        }

        private void BeginHostEntry(bool portEntry)
        {
            editingHostPort = portEntry;
            pendingHostEntry = portEntry ? pcHostPort : pcHostAddress;
            RefreshMenuPage();
            message = portEntry ? "使用面板数字键输入 PC 端口 1–65535。" : "使用面板数字键输入 PC 主机 IPv4。";
        }

        private void ApplyHostKey(string key)
        {
            switch (key)
            {
                case "confirm":
                    if (!ApplyHostEntry(pendingHostEntry, editingHostPort)) return;
                    pendingHostEntry = null;
                    ResetTransientInteraction();
                    break;
                case "cancel":
                    pendingHostEntry = null;
                    ResetTransientInteraction();
                    message = "输入已取消；PC 主机仍为 " + pcHostAddress + ":" + pcHostPort;
                    break;
                case "clear": pendingHostEntry = string.Empty; break;
                case "back":
                    if (pendingHostEntry.Length > 0) pendingHostEntry = pendingHostEntry.Substring(0, pendingHostEntry.Length - 1);
                    break;
                default:
                    bool digit = key.Length == 1 && key[0] >= '0' && key[0] <= '9';
                    if (!digit && (editingHostPort || key != ".")) return;
                    if (pendingHostEntry.Length < (editingHostPort ? 5 : 15)) pendingHostEntry += key;
                    break;
            }
            RefreshMenuPage();
        }

        private bool ApplyHostEntry(string value, bool portEntry)
        {
            string candidate = value == null ? string.Empty : value.Trim();
            if (portEntry)
            {
                if (!int.TryParse(candidate, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
                        out int port) || port < 1 || port > 65535)
                {
                    message = "端口无效；请输入 1–65535，原端口未改变。";
                    return false;
                }
                pcHostPort = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
            }
            else
            {
                if (candidate.Split('.').Length != 4 || !System.Net.IPAddress.TryParse(candidate, out System.Net.IPAddress address) ||
                    address.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork || address.ToString() != candidate)
                {
                    message = "地址无效；请输入数字 IPv4 地址，原地址未改变。";
                    return false;
                }
                pcHostAddress = address.ToString();
            }
            message = "PC 主机：" + pcHostAddress + ":" + pcHostPort;
            return true;
        }

        private void JoinPcHost()
        {
            if (string.IsNullOrWhiteSpace(pcHostAddress))
            {
                message = "先编辑 PC 主机 IPv4 地址。";
                return;
            }
            if (!int.TryParse(pcHostPort, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture,
                    out int roomPort) || roomPort < 1 || roomPort > 65535)
            {
                message = "PC 主机端口无效；请在连接页输入 1–65535。";
                return;
            }
            try
            {
                ResetTransientInteraction();
                if (fullScaleMode) ReturnToMiniature();
                else UpdateVisitorRegistration(true);
                adapter.Join(pcHostAddress.Trim(), roomPort);
                wasJoining = true;
                message = "正在加入 PC 房间 " + pcHostAddress + ":" + roomPort;
            }
            catch (Exception exception) { message = "加入 PC 房间失败：" + exception.Message; }
        }

        private void MakeOfflineCopy()
        {
            try
            {
                ResetTransientInteraction();
                if (fullScaleMode) ReturnToMiniature();
                else UpdateVisitorRegistration(true);
                adapter.UseOfflineCopy();
                challengeState.Reset();
                guideActive = false;
                visitedGuideStops = 0;
                guideCompleted = false;
                RefreshGuideMarker();
                message = "已将最近确认的状态保留为独立离线作品；不会合并到原房间。";
            }
            catch (Exception exception) { message = "无法创建离线副本：" + exception.Message; }
        }

        private void RefreshStatusText()
        {
            if (statusText == null) return;
            string selectedName = EditorAssetLibrary.TryGet(selectedAssetId, out GrayboxAssetSpec spec) ? spec.DisplayName : selectedAssetId;
            string viewName = fullScaleMode ? "1:1 入场" : "1:" + Mathf.RoundToInt(1f / TableScale) + " 沙盘";
            string connection = adapter.ShowingWorldPreview ? adapter.Status : adapter.IsConnected ? "PC 已连接" : adapter.IsHosting ? "本机主持" : adapter.Status;
            string occupancy = "未选对象";
            if (!string.IsNullOrEmpty(selectedEntityId))
            {
                occupancy = leaseOwners.TryGetValue(selectedEntityId, out string owner)
                    ? owner == adapter.ClientId ? "本人编辑中" : owner == "pc" ? "PC 编辑中" : "VR 端编辑中"
                    : "对象空闲";
            }
            ThroughWindowEvaluation challenge = challengeState.CurrentResult;
            string task = pendingChallengeRequestId != null ? "任务检查中" : challenge == null ? "任务未检查" :
                (challengeState.IsHistorical ? "先前记录 " : "当前可见 ") + challenge.VisibleSampleCount + "/" + challenge.TotalSampleCount;
            int count = currentDocument?.entities?.Count ?? 0;
            string viewLine = viewName + " · " + connection;
            string assetLine = occupancy + " · " + count + (WorldMap.IsOpen(currentDocument) ? "件 · " : "/60 · ") + selectedName + " · " + ShortId(selectedEntityId);
            string taskLine = (guideActive ? (guideCompleted ? "游园已完成 · " : "游园" + (guidePointIndex + 1) + "/3 " + GuideNames[guidePointIndex] + " · ") : "") + task +
                (remotePreviews.Count > 0 ? " · 远端拖动预览" : string.Empty);
            string hostLine = "PC " + pcHostAddress + ":" + pcHostPort + " · 短按收放 长按召回";
            SceneEntity workshop = FindEntity(workshopId);
            if (fullScaleMode && workshop?.craft != null && menuPageIndex >= 7)
            {
                WorkshopState state = workshop.craft;
                string operatorName = string.IsNullOrEmpty(state.owner) ? "可接手" : state.owner == adapter.ClientId ? "本人操作" : "对方操作";
                assetLine = state.Title + " · " + Workshop.Colors[state.color] + " · " + operatorName;
                taskLine = state.Status + (state.done ? " · 已完成" : state.hint ? " · 引导开" : "");
                hostLine = state.kind == 3 ? Workshop.Clue(state) : state.prompt;
                if (state.kind == 3 && state.glide && state.owner == adapter.ClientId)
                    viewLine = "左摇杆左右缓行 · 松开即停 · 点观演模式切定点";
            }
            string source = message + "\n" + viewLine + "\n" + assetLine + "\n" + taskLine + "\n" + hostLine;
            if (source == statusSource) return;
            statusSource = source;
            statusText.text = WrapStatusText("提示 " + message, StatusHintMaximumLines) + "\n" + WrapStatusText(viewLine, 1) +
                "\n" + WrapStatusText(assetLine, 1) + "\n" + WrapStatusText(taskLine, 1) + "\n" + WrapStatusText(hostLine, 1);
        }

        private string WrapStatusText(string value, int maximumLines) =>
            WrapText(statusText, value, maximumLines, 0.625f, statusText.characterSize);

        private static string WrapText(TextMesh label, string value, int maximumLines, float width, float characterSize)
        {
            Font font = label.font;
            int size = label.fontSize;
            if (font.dynamic) font.RequestCharactersInTexture(value + "…", size, FontStyle.Normal);
            float maxAdvance = width * 10f / characterSize;
            float advance = 0f;
            System.Text.StringBuilder result = new System.Text.StringBuilder(Math.Min(value.Length, maximumLines * (StatusMaximumLineUnits + 1)));
            int lineCount = 1;
            int displayUnits = 0;
            int ellipsisOffset = 0;
            System.Globalization.TextElementEnumerator elements = System.Globalization.StringInfo.GetTextElementEnumerator(value);
            while (elements.MoveNext())
            {
                string element = (string)elements.Current;
                if ((element.Length == 1 && char.IsControl(element[0])) || element == "\r\n") element = " ";
                int elementUnits = element.Length > 1 || element[0] > 0xff ? 2 : 1;
                float glyphAdvance = font.GetCharacterInfo(element[0], out CharacterInfo glyph, size) ? glyph.advance : size;
                if (displayUnits + elementUnits > StatusMaximumLineUnits || advance + glyphAdvance > maxAdvance)
                {
                    if (lineCount == maximumLines)
                    {
                        result.Length = ellipsisOffset;
                        result.Append('…');
                        break;
                    }
                    result.Append('\n');
                    lineCount++;
                    displayUnits = 0;
                    advance = 0f;
                    ellipsisOffset = result.Length;
                }
                result.Append(element);
                advance += glyphAdvance;
                displayUnits += elementUnits;
                if (displayUnits <= StatusMaximumLineUnits - 2 && advance + size <= maxAdvance) ellipsisOffset = result.Length;
            }
            return result.ToString();
        }

        private void OnEnable()
        {
            if (initialized && adapter != null)
            {
                adapter.SnapshotChanged += OnSnapshotChanged;
                adapter.WorldPreviewChanged += OnSnapshotChanged;
                adapter.MessageReceived += OnRoomMessage;
                OnSnapshotChanged(adapter.CurrentSnapshot);
                if (panelObject != null) panelObject.SetActive(panelVisibleBeforeDisable);
                if (foldedMenuHandle != null) foldedMenuHandle.SetActive(!panelVisibleBeforeDisable);
            }
        }

        private void OnDisable()
        {
            if (!initialized || adapter == null) return;
            panelVisibleBeforeDisable = panelObject != null && panelObject.activeSelf;
            adapter.SnapshotChanged -= OnSnapshotChanged;
            adapter.WorldPreviewChanged -= OnSnapshotChanged;
            adapter.MessageReceived -= OnRoomMessage;
            if (fullScaleMode) ReturnToMiniature();
            else
            {
                UpdateVisitorRegistration(true);
                ResetTransientInteraction();
            }
            if (panelObject != null) panelObject.SetActive(false);
            if (foldedMenuHandle != null) foldedMenuHandle.SetActive(false);
        }

        private void OnDestroy()
        {
            if (adapter != null)
            {
                adapter.SnapshotChanged -= OnSnapshotChanged;
                adapter.WorldPreviewChanged -= OnSnapshotChanged;
                adapter.MessageReceived -= OnRoomMessage;
            }
            if (fullScaleMode) ReturnToMiniature();
            else UpdateVisitorRegistration(true);
            walkMotor?.Dispose();
            worldStage?.Dispose();
            if (rayMaterial != null) Destroy(rayMaterial);
            if (stageMaterial != null) Destroy(stageMaterial);
            if (primitiveSource != null) Destroy(primitiveSource);
            if (panelObject != null) Destroy(panelObject);
            thumbnails?.Dispose();
            if (thumbnailMaterial != null) Destroy(thumbnailMaterial);
            if (foldedMenuHandle != null) Destroy(foldedMenuHandle);
            if (ownsPresentation && presentation != null)
            {
                presentation.Dispose();
                presentation = null;
                ownsPresentation = false;
            }
        }

        private void OnApplicationFocus(bool focused)
        {
            if (focused || !initialized) return;
            if (fullScaleMode) ReturnToMiniature();
            else ResetTransientInteraction();
        }

        private void OnApplicationPause(bool paused)
        {
            if (!paused || !initialized) return;
            if (fullScaleMode) ReturnToMiniature();
            else ResetTransientInteraction();
        }

        private void ResetTransientInteraction()
        {
            if (pendingWorkAction != null)
            {
                pendingWorkAction = null;
                RefreshMenuPage();
            }
            if (pendingEdit != PendingEdit.None) CancelPendingEdit("视图或会话切换，未提交编辑已取消。");
            placementMode = false;
            previewValid = false;
            placementPreviewTransform = null;
            SetPreviewVisible(false, false);
            HideDragGhost();
            rightTriggerPressed = false;
            rightTriggerWasPressed = false;
            primaryButton.Cancel();
            panelDragging = false;
            grabbedAssetId = null;
            libraryScrolled = false;
            continuousPlacement = false;
            if (buttonLabels.TryGetValue("placement", out TextMesh placementLabel) && placementLabel != null)
                placementLabel.text = "连续放置";
            leftTriggerWasPressed = false;
            rightThumbstickWasTurned = false;
            leftMovementRequiresRelease = true;
            rightTurnRequiresRelease = true;
            suppressInputUntilReleased = true;
        }

        private void RefreshInputSuppression()
        {
            if (!suppressInputUntilReleased) return;
            bool rightHeld = ReadTrigger(rightDevice);
            bool leftHeld = ReadTrigger(leftDevice);
            bool primaryHeld = rightDevice.isValid && rightDevice.TryGetFeatureValue(CommonUsages.primaryButton, out bool primaryPressed) && primaryPressed;
            bool stickHeld = ReadStick(leftDevice).sqrMagnitude > stickDeadzone * stickDeadzone ||
                ReadStick(rightDevice).sqrMagnitude > stickDeadzone * stickDeadzone;
            if (!rightHeld && !leftHeld && !primaryHeld && !stickHeld) suppressInputUntilReleased = false;
        }

        private bool HasNormalTrackingScale()
        {
            return xrOrigin != null && HasUnitWorldScale(xrOrigin);
        }

        private static bool HasUnitWorldScale(Transform target)
        {
            Vector3 scale = target.lossyScale;
            return Mathf.Abs(scale.x - 1f) < 0.0001f && Mathf.Abs(scale.y - 1f) < 0.0001f && Mathf.Abs(scale.z - 1f) < 0.0001f;
        }

        private static string ShortId(string id)
        {
            return string.IsNullOrEmpty(id) ? "—" : id.Substring(0, Math.Min(8, id.Length));
        }
    }
}
