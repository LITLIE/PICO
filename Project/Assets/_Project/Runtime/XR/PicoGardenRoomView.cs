using System;
using System.Collections.Generic;
using Jiangnan.Domain;
using Jiangnan.Networking;
using Jiangnan.Persistence;
using UnityEngine;
using UnityEngine.XR;

namespace Jiangnan.XR
{
    public sealed class PicoGardenRoomView : MonoBehaviour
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
        private static readonly string[] MenuPageNames = { "对象编辑", "沙盘与吸附", "任务与连接", "漫游与引导" };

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
        private GameObject workConfirmationPage;
        private string pendingWorkAction;
        private GameObject menuNavigation;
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
        private TextMesh menuRecallText;
        private LineRenderer rightRayLine;
        private LineRenderer[] selectionLines;
        private Material rayMaterial;
        private Material stageMaterial;
        private Collider floorCollider;
        private InputDevice rightDevice;
        private InputDevice leftDevice;
        private bool rightDeviceReady;
        private bool leftDeviceReady;
        private bool rightTriggerWasPressed;
        private bool rightPrimaryWasPressed;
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
        private bool previewHasHit;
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
        private int selectedAssetIndex;
        private int modelRevision;
        private PositionMeters entryAnchorMeters;
        private bool hasEntryAnchor;
        private bool lastRoomConnected;
        private bool gridSnapping = true;
        private bool angleSnapping = true;
        private bool editingHostPort;
        private int menuPageIndex;
        private string pcHostPort = "47777";
        private string pendingHostEntry;

        private enum PendingEdit { None, Drag, OneShotTransform, Delete }

        public string Status => message;
        public bool IsFullScale => fullScaleMode;
        public bool IsMenuVisible => panelObject != null && panelObject.activeSelf;
        public int MovementMode => locomotionMode;
        public float WalkSpeedMetersPerSecond => WalkSpeeds[walkSpeedIndex];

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
            yardRoot.localScale = Vector3.one * MiniatureScale;
            RememberMiniaturePose();

            workStore = UnityWorkStoreFactory.Create(EditorAssetLibrary.Catalog, placementRules);
            RefreshAssetChoices();
            stageMaterial = RegisteredAssetPresentation.CreateSolidMaterial();
            CreateFloor();
            CreateWorldPanel();
            CreateRayVisual();
            CreatePlacementPreview();
            walkMotor = new XrGardenMotor(xrOrigin, trackingCamera);
            if (Application.platform == RuntimePlatform.Android)
                gameObject.AddComponent<XrAcceptanceTelemetry>().Configure(this, adapter, trackingCamera, xrOrigin);
            adapter.SnapshotChanged += OnSnapshotChanged;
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
                if (asset.Id != JiangnanCourtyardTemplate.FarTowerBackdropAssetId && adapter.CanUseAsset(asset.Id)) assets.Add(asset);
            selectedAssetIndex = Math.Max(0, assets.FindIndex(asset => asset.Id == selectedAssetId));
            string next = assets[selectedAssetIndex].Id;
            if (selectedAssetId == next) return;
            selectedAssetId = next;
            if (initialized) BuildPreviewForAsset();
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
                ClearRemoteRoomState();
                CancelChallengeCheck();
                challengeState.MarkHistorical();
                guideCompleted = false;
                message = "PC 连接已断开；联机透窗结果仅供回顾，请重连后检查。";
            }
            lastRoomConnected = adapter.IsConnected;
            if (!adapter.IsReady && pendingEdit != PendingEdit.None)
                CancelPendingEdit("房间连接已中断；未提交的 XR 预览已取消。可重连或保留离线副本。");
            if (!adapter.IsReady && placementMode) ResetTransientInteraction();
            UpdateWorldPanelPose();
            UpdateDeviceHandles();
            RefreshInputSuppression();
            UpdateMenuToggle();
            UpdateRightController();
            ProcessSnapshotTransitions();
            UpdateLeftController();
            UpdateLocomotion();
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
            ProcessChallengeReply();
            RefreshStatusText();
        }

        private void UpdateMenuToggle()
        {
            bool pressed = rightDevice.isValid && rightDevice.TryGetFeatureValue(CommonUsages.primaryButton, out bool primaryPressed) && primaryPressed;
            if (!suppressInputUntilReleased && pressed && !rightPrimaryWasPressed && panelObject != null)
            {
                bool visible = !panelObject.activeSelf;
                ResetTransientInteraction();
                SetPanelVisible(visible);
                message = visible ? "菜单已召回；右手主按钮可再次收起。" : "菜单已收起；按右手主按钮可随时召回。";
            }
            rightPrimaryWasPressed = pressed;
        }

        private void SetPanelVisible(bool visible)
        {
            suppressInputUntilReleased = true;
            if (panelObject != null) panelObject.SetActive(visible);
            if (menuRecallText != null) menuRecallText.gameObject.SetActive(!visible);
        }

        private void UpdateDeviceHandles()
        {
            if (!rightDevice.isValid) rightDeviceReady = InputDevices.GetDeviceAtXRNode(XRNode.RightHand).isValid;
            if (!leftDevice.isValid) leftDeviceReady = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand).isValid;
            if (rightDeviceReady) rightDevice = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
            if (leftDeviceReady) leftDevice = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        }

        private void UpdateRightController()
        {
            if (!TryGetControllerRay(rightDevice, out Ray ray))
            {
                rightRayLine.enabled = false;
                rightTriggerPressed = false;
                rightTriggerWasPressed = false;
                if (pendingEdit == PendingEdit.Drag && !awaitingLease) CancelPendingEdit("右手控制器追踪中断，预览已取消。");
                else message = "右手指向追踪暂不可用；请确认控制器已连接并可见。";
                return;
            }

            rightTriggerPressed = ReadTrigger(rightDevice);
            bool triggerDown = !suppressInputUntilReleased && rightTriggerPressed && !rightTriggerWasPressed;
            bool triggerUp = !suppressInputUntilReleased && !rightTriggerPressed && rightTriggerWasPressed;
            rightTriggerWasPressed = rightTriggerPressed;

            RaycastHit hit;
            bool didHit = Physics.Raycast(ray, out hit, RayDistance, InteractionLayers, QueryTriggerInteraction.Ignore);
            Vector3 end = didHit ? hit.point : ray.origin + ray.direction * RayDistance;
            rightRayLine.enabled = true;
            rightRayLine.SetPosition(0, ray.origin);
            rightRayLine.SetPosition(1, end);

            if (triggerDown) HandleRightTriggerDown(didHit, hit, ray);
            if (pendingEdit == PendingEdit.Drag && leaseGranted && rightTriggerPressed) UpdateDragPreview(ray);
            if (pendingEdit == PendingEdit.Drag && triggerUp)
            {
                if (leaseGranted) CommitPendingTransform();
                else if (awaitingLease) CancelPendingEdit("释放控制器前尚未取得对象占用，移动已取消。");
            }
        }

        private void HandleRightTriggerDown(bool didHit, RaycastHit hit, Ray ray)
        {
            if (didHit && buttonByCollider.TryGetValue(hit.collider, out string action))
            {
                InvokePanelAction(action);
                return;
            }
            if (pendingHostEntry != null) return;

            if (!adapter.IsReady)
            {
                message = "房间尚未收到可编辑快照；请等待连接或选择离线副本。";
                return;
            }

            if (fullScaleMode)
            {
                message = "园内观察态不移动实体；请返回沙盘编辑。";
                return;
            }

            if (placementMode)
            {
                if (!previewValid || !previewHasHit)
                {
                    message = "红色或无效预览不能提交；请指向院地或兼容支撑面。";
                    return;
                }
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
            panelObject.transform.localPosition = new Vector3(0f, -0.13f, 0.72f);
            panelObject.transform.localRotation = Quaternion.identity;

            GameObject backing = GameObject.CreatePrimitive(PrimitiveType.Cube);
            backing.name = "Menu Backing";
            backing.transform.SetParent(panelObject.transform, false);
            backing.transform.localPosition = new Vector3(0f, 0f, 0.045f);
            backing.transform.localScale = new Vector3(0.78f, 0.76f, 0.025f);
            Collider backingCollider = backing.GetComponent<Collider>();
            if (backingCollider != null)
            {
                backingCollider.enabled = false;
                Destroy(backingCollider);
            }
            MeshRenderer backingRenderer = backing.GetComponent<MeshRenderer>();
            backingRenderer.sharedMaterial = stageMaterial != null ? stageMaterial : sharedCubeMaterial;
            RegisteredAssetPresentation.ApplySolidTint(backingRenderer, new Color(0.12f, 0.16f, 0.18f, 0.88f));

            CreateText(panelObject.transform, "咫尺江南 · PICO 沙盘", new Vector3(0f, 0.315f, -0.018f), 0.010f)
                .gameObject.name = "Garden Menu Heading";
            GameObject statusPanelObject = GameObject.CreatePrimitive(PrimitiveType.Cube);
            statusPanelObject.name = "Garden Status Panel";
            statusPanelObject.transform.SetParent(panelObject.transform, false);
            statusPanelObject.transform.localPosition = new Vector3(0f, -0.29f, 0.024f);
            statusPanelObject.transform.localScale = new Vector3(0.72f, 0.18f, 0.012f);
            Collider statusPanelCollider = statusPanelObject.GetComponent<Collider>();
            if (statusPanelCollider != null)
            {
                statusPanelCollider.enabled = false;
                Destroy(statusPanelCollider);
            }
            MeshRenderer statusPanelRenderer = statusPanelObject.GetComponent<MeshRenderer>();
            statusPanelRenderer.sharedMaterial = stageMaterial != null ? stageMaterial : sharedCubeMaterial;
            RegisteredAssetPresentation.ApplySolidTint(statusPanelRenderer, new Color(0.08f, 0.11f, 0.13f, 1f));
            statusText = CreateText(panelObject.transform, message, new Vector3(0f, -0.29f, 0.010f), 0.0045f);
            statusText.fontSize = 36;
            statusText.lineSpacing = 0.9f;

            string[][] pageActions =
            {
                new[] { "asset_prev", "asset_next", "placement", "select_prev", "select_next", "copy",
                    "delete", "rotate", "undo", "scale_down", "scale_up", "cancel" },
                new[] { "mini_left", "mini_right", "mini_forward", "mini_back", "mini_up", "mini_down",
                    "mini_rotate_left", "mini_rotate_right", "mini_recall", "grid_snap", "angle_snap", "teleport_hint" },
                new[] { "template_open", "template_blocked", "challenge", "challenge_reset", "save", "load",
                    "host_address", "host_port", "join_pc", "offline_copy", "new_work", "menu_hide" },
                new[] { "move_mode", "move_speed", "move_deadzone", "move_help", "move_hide", "move_cancel",
                    "guide_start", "guide_spot", "guide_next", "guide_adjust", "guide_check", "guide_reset" }
            };
            string[][] pageLabels =
            {
                new[] { "资产−", "资产+", "放置", "上项", "下项", "复制",
                    "删除", "旋转30°", "撤销", "缩小", "放大", "取消" },
                new[] { "沙盘左", "沙盘右", "沙盘远", "沙盘近", "沙盘升", "沙盘降",
                    "左转15°", "右转15°", "召回", "网格：开", "角度：开", "瞬移提示" },
                new[] { "成功布局", "遮挡布局", "透窗", "重置", "保存", "读取",
                    "PC地址", "PC端口", "加入PC", "离线副本", "新建空院", "收起菜单" },
                new[] { "移动：两者", "速度：中", "死区：20%", "操作提示", "收起菜单", "取消",
                    "开始游园", "到观察位", "下一站", "定位遮挡", "入园复查", "重置引导" }
            };
            menuPageText = CreateText(panelObject.transform, "", new Vector3(0f, 0.265f, -0.018f), 0.0065f);
            menuPageText.fontSize = 40;
            for (int pageIndex = 0; pageIndex < pageActions.Length; pageIndex++)
            {
                GameObject page = new GameObject("Garden Menu Page " + pageIndex);
                page.transform.SetParent(panelObject.transform, false);
                menuPages.Add(page);
                panelButtonsRoot = page.transform;
                for (int index = 0; index < pageActions[pageIndex].Length; index++)
                {
                    int column = index % 3;
                    int row = index / 3;
                    Vector3 localPosition = new Vector3((column - 1) * 0.245f, 0.20f - row * 0.085f, 0.005f);
                    CreatePanelButton(pageActions[pageIndex][index], pageLabels[pageIndex][index], localPosition);
                }
            }
            menuNavigation = new GameObject("Garden Menu Navigation");
            menuNavigation.transform.SetParent(panelObject.transform, false);
            panelButtonsRoot = menuNavigation.transform;
            CreatePanelButton("page_prev", "上一页", new Vector3(-0.245f, -0.15f, 0.005f));
            CreatePanelButton("view_toggle", "入园/沙盘", new Vector3(0f, -0.15f, 0.005f));
            CreatePanelButton("page_next", "下一页", new Vector3(0.245f, -0.15f, 0.005f));
            hostEntryPage = new GameObject("Garden Host Entry Keypad");
            hostEntryPage.transform.SetParent(panelObject.transform, false);
            panelButtonsRoot = hostEntryPage.transform;
            string[] keyActions = { "1", "2", "3", "4", "5", "6", "7", "8", "9", ".", "0", "back", "clear", "confirm", "cancel" };
            string[] keyLabels = { "1", "2", "3", "4", "5", "6", "7", "8", "9", ".", "0", "退格", "清空", "确认", "取消" };
            for (int index = 0; index < keyActions.Length; index++)
            {
                Vector3 localPosition = new Vector3((index % 3 - 1) * 0.245f, 0.20f - index / 3 * 0.085f, 0.005f);
                CreatePanelButton(HostKeyPrefix + keyActions[index], keyLabels[index], localPosition);
            }
            workConfirmationPage = new GameObject("Garden Work Replacement Confirmation");
            workConfirmationPage.transform.SetParent(panelObject.transform, false);
            panelButtonsRoot = workConfirmationPage.transform;
            CreateText(workConfirmationPage.transform, "未保存的编辑会被替换", new Vector3(0f, 0.17f, -0.018f), 0.007f);
            CreatePanelButton("confirm_replace_work", "确认替换", new Vector3(-0.124f, 0.02f, 0.005f));
            CreatePanelButton("cancel_replace_work", "取消", new Vector3(0.124f, 0.02f, 0.005f));
            SetMenuPage(0);
            menuRecallText = CreateText(trackingCamera.transform, "右手主按钮：召回菜单", new Vector3(0f, -0.34f, 0.72f), 0.006f);
            menuRecallText.gameObject.name = "XR Menu Recall Hint";
            menuRecallText.gameObject.SetActive(false);
        }

        private void CreatePanelButton(string action, string label, Vector3 localPosition)
        {
            GameObject button = GameObject.CreatePrimitive(PrimitiveType.Cube);
            button.name = "Garden Menu Button " + action;
            button.transform.SetParent(panelButtonsRoot, false);
            button.transform.localPosition = localPosition;
            button.transform.localScale = new Vector3(0.225f, 0.064f, 0.026f);
            MeshRenderer renderer = button.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = stageMaterial != null ? stageMaterial : sharedCubeMaterial;
            RegisteredAssetPresentation.ApplySolidTint(renderer, new Color(0.28f, 0.39f, 0.38f, 1f));
            Collider collider = button.GetComponent<Collider>();
            buttonByCollider.Add(collider, action);
            TextMesh text = CreateText(panelButtonsRoot, label, localPosition + new Vector3(0f, 0f, -0.022f), 0.0055f);
            text.fontSize = 40;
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
            for (int pageIndex = 0; pageIndex < menuPages.Count; pageIndex++) menuPages[pageIndex].SetActive(!editing && !confirming && pageIndex == menuPageIndex);
            menuNavigation.SetActive(!editing && !confirming);
            hostEntryPage.SetActive(editing);
            workConfirmationPage.SetActive(confirming);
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
            if (!placementMode || previewObject == null || fullScaleMode || !adapter.IsReady || suppressInputUntilReleased)
            {
                if (previewObject != null) SetPreviewVisible(false, false);
                return;
            }

            string error = null;
            EntityTransform pose = null;
            if (!TryGetControllerRay(rightDevice, out Ray ray) || !TryBuildPlacementPose(ray, out pose, out error))
            {
                previewHasHit = false;
                previewValid = false;
                SetPreviewVisible(false, false);
                if (!string.IsNullOrEmpty(error)) message = error;
                return;
            }

            previewHasHit = true;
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
            if (entityByCollider.TryGetValue(hit.collider, out string supportId))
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
            else if (hit.collider != floorCollider)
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
            if (adapter.CurrentSnapshot.entities.Count >= 60)
            {
                message = "已达到首版 60 个对象上限。";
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
                placementMode = false;
                SetPreviewVisible(false, false);
                message = "创建命令已提交；正式对象以房间权威快照为准。";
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
                    int index = assets.FindIndex(asset => asset.Id == entity.assetId);
                    if (index >= 0)
                    {
                        selectedAssetIndex = index;
                        selectedAssetId = assets[index].Id;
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
            float halfDepth = spec.DepthMeters * entity.transform.uniformScale * 0.5f;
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
                entity.transform.positionMeters.y, entity.transform.positionMeters.z);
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
                guideActive = false;
                visitedGuideStops = 0;
                guideCompleted = false;
                RefreshGuideMarker();
                ClearRemoteRoomState();
                commandReplies.Clear();
                snapshotResetPending = true;
                snapshotReturnPending = snapshotReturnPending || fullScaleMode;
                suppressInputUntilReleased = true;
                previewHasHit = false;
                previewValid = false;
                hasEntryAnchor = false;
                selectedEntityId = null;
                SetPreviewVisible(false, false);
                HideDragGhost();
            }
            lastDocumentEpoch = document.documentEpoch;
            currentDocument = document.Clone();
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
            HashSet<string> retained = new HashSet<string>(StringComparer.Ordinal);
            foreach (SceneEntity entity in document.entities)
            {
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
            presentation.UpdateGroundShade(stageMaterial, document);
            walkMotor?.Rebuild(currentDocument, yardRoot);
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
            target.localPosition = new Vector3(pose.positionMeters.x, pose.positionMeters.y, pose.positionMeters.z);
            target.localRotation = Quaternion.Euler(0f, pose.yawDegrees, 0f);
            target.localScale = Vector3.one * pose.uniformScale;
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
            return placementRules.ValidateTransform(definition, pose,
                currentDocument == null ? null : currentDocument.entities, ignoredEntityId);
        }

        private PositionMeters ToGardenMeters(Vector3 worldPosition)
        {
            Vector3 local = yardRoot.InverseTransformPoint(worldPosition);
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
            bool localViewAction = action == "page_prev" || action == "page_next" || action == "cancel" || action == "menu_hide" ||
                action == "grid_snap" || action == "angle_snap" || action.StartsWith("move_", StringComparison.Ordinal) ||
                action.StartsWith("guide_", StringComparison.Ordinal) || action.StartsWith("mini_", StringComparison.Ordinal);
            bool recoveryAction = localViewAction || action == "host_address" || action == "host_port" || action == "join_pc" || action == "offline_copy" || action == "status" || action == "challenge_reset" ||
                action == "view_toggle" && fullScaleMode;
            if (recoveryAction && (pendingEdit != PendingEdit.None || placementMode)) ResetTransientInteraction();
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
            bool editAction = action == "asset_prev" || action == "asset_next" || action == "placement" ||
                action == "copy" || action == "delete" || action == "rotate" || action == "scale_down" || action == "scale_up" || action == "undo" ||
                action == "select_prev" || action == "select_next";
            if (fullScaleMode && editAction)
            {
                message = "园内观察态关闭实体编辑；请先返回沙盘。";
                return;
            }
            switch (action)
            {
                case "asset_prev": CycleAsset(-1); break;
                case "asset_next": CycleAsset(1); break;
                case "page_prev": SetMenuPage(menuPageIndex - 1); message = "菜单已切换；入园/沙盘按钮在每页保留。"; break;
                case "page_next": SetMenuPage(menuPageIndex + 1); message = "菜单已切换；入园/沙盘按钮在每页保留。"; break;
                case "cancel":
                case "move_cancel": ResetTransientInteraction(); message = "未提交预览已取消，正式数据未改变。"; break;
                case "menu_hide":
                case "move_hide": ResetTransientInteraction(); SetPanelVisible(false); message = "右手主按钮可随时召回菜单。"; break;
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
                    placementMode = !placementMode;
                    previewHasHit = false;
                    SetPreviewVisible(false, false);
                    message = placementMode ? "放置预览已开启；右手扳机在绿色位置提交。" : "放置预览已关闭。";
                    break;
                case "template_open":
                case "template_blocked":
                case "new_work":
                case "load": BeginWorkReplacement(action); break;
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

        private void CycleAsset(int direction)
        {
            if (assets.Count == 0) return;
            selectedAssetIndex = (selectedAssetIndex + direction + assets.Count) % assets.Count;
            selectedAssetId = assets[selectedAssetIndex].Id;
            BuildPreviewForAsset();
            message = "当前资产：" + assets[selectedAssetIndex].DisplayName;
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
            yardRoot.localScale = Vector3.one * MiniatureScale;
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
                new PositionMeters(yardRoot.position.x, yardRoot.position.y, yardRoot.position.z), yardRoot.eulerAngles.y, MiniatureScale));
        }

        private void CopySelected()
        {
            SceneEntity selected = FindEntity(selectedEntityId);
            if (selected == null || !adapter.IsReady) { message = "请先选择一个对象。"; return; }
            if (adapter.CurrentSnapshot.entities.Count >= 60) { message = "已达到首版 60 个对象上限。"; return; }
            EntityTransform candidate = selected.transform.Clone();
            candidate.positionMeters.x = Snap(candidate.positionMeters.x + 0.5f);
            string validation = ValidatePose(selected.assetId, candidate, null);
            if (validation != null) { message = "院落内无法放置副本：" + validation; return; }
            try
            {
                string copyId = adapter.Create(selected.assetId, candidate);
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
            xrOrigin.SetPositionAndRotation(new Vector3(fullFrame.OriginMeters.x, fullFrame.OriginMeters.y, fullFrame.OriginMeters.z),
                Quaternion.Euler(0f, fullFrame.YawDegrees, 0f));
            yardRoot.SetParent(null, true);
            yardRoot.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
            yardRoot.localScale = Vector3.one;
            fullScaleMode = true;
            walkMotor.SetActive(true);
            SetPanelVisible(false);
            UpdateVisitorRegistration(false, true);
            message = "已进入1:1；左摇杆移动、右摇杆30°转向；左手扳机瞬移，右手主键召回菜单。";
        }

        private void ReturnToMiniature()
        {
            if (!fullScaleMode) return;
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
            SetPanelVisible(true);
            message = "已返回 1:15 沙盘；观察结果保留原始位姿记录。";
        }

        private void SelectEntryAnchor(Ray ray)
        {
            if (!adapter.IsReady || !Physics.Raycast(ray, out RaycastHit hit, RayDistance, InteractionLayers, QueryTriggerInteraction.Ignore) || hit.collider != floorCollider)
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
            string floorError = VisitorSafety.ValidateFloorPosition(anchor);
            if (floorError != null) return floorError;
            if (currentDocument == null) return "尚无已确认作品快照。";
            return VisitorSafety.ValidateStandingPosition(EditorAssetLibrary.Catalog, currentDocument.entities, anchor);
        }

        private void TryTeleport(Ray ray)
        {
            if (!fullScaleMode || !adapter.IsReady || !HasNormalTrackingScale() ||
                !Physics.Raycast(ray, out RaycastHit hit, RayDistance, InteractionLayers, QueryTriggerInteraction.Ignore) || hit.collider != floorCollider ||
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
            if (VisitorSafety.ValidateFloorPosition(floorPosition) != null)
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
            WorkSaveResult result = adapter.SaveCurrentWork(workStore, UnityWorkStoreFactory.MainWorkId);
            message = result.Succeeded ? "作品已保存到设备本地数据目录。" : "保存失败：" + result.Error;
        }

        private void LoadWork()
        {
            if (!adapter.CanControlWork)
            {
                message = "PC 主持端负责加载共享作品。";
                return;
            }
            WorkLoadResult result = adapter.LoadWork(workStore, UnityWorkStoreFactory.MainWorkId);
            message = result.Succeeded ? "作品已加载；以新权威快照重建场景。" : "读取失败：" + result.Error;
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
                message = "正在加入 PC 权威房间：" + pcHostAddress + ":" + roomPort;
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

        private void UpdateWorldPanelPose()
        {
            if (panelObject != null && trackingCamera != null)
            {
                panelObject.transform.localPosition = new Vector3(0f, -0.13f, 0.72f);
                panelObject.transform.localRotation = Quaternion.identity;
            }
        }

        private void RefreshStatusText()
        {
            if (statusText == null) return;
            string selectedName = EditorAssetLibrary.TryGet(selectedAssetId, out GrayboxAssetSpec spec) ? spec.DisplayName : selectedAssetId;
            string viewName = fullScaleMode ? "1:1 入园" : "1:15 沙盘";
            string connection = adapter.IsConnected ? "PC 已连接" : adapter.IsHosting ? "本机主持" : adapter.Status;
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
            string assetLine = "资产 " + selectedName + " · " + count + "/60 · " + occupancy + " · " + ShortId(selectedEntityId);
            string taskLine = (guideActive ? (guideCompleted ? "游园已完成 · " : "游园" + (guidePointIndex + 1) + "/3 " + GuideNames[guidePointIndex] + " · ") : "") + task +
                (remotePreviews.Count > 0 ? " · 远端拖动预览" : string.Empty);
            string hostLine = "PC " + pcHostAddress + ":" + pcHostPort + " · 右手主键召回";
            string source = message + "\n" + viewLine + "\n" + assetLine + "\n" + taskLine + "\n" + hostLine;
            if (source == statusSource) return;
            statusSource = source;
            statusText.text = WrapStatusText("提示 " + message, StatusHintMaximumLines) + "\n" + WrapStatusText(viewLine, 1) +
                "\n" + WrapStatusText(assetLine, 1) + "\n" + WrapStatusText(taskLine, 1) + "\n" + WrapStatusText(hostLine, 1);
        }

        private static string WrapStatusText(string value, int maximumLines)
        {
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
                if (displayUnits + elementUnits > StatusMaximumLineUnits)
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
                }
                result.Append(element);
                displayUnits += elementUnits;
                if (displayUnits <= StatusMaximumLineUnits - 2) ellipsisOffset = result.Length;
            }
            return result.ToString();
        }

        private void OnEnable()
        {
            if (initialized && adapter != null)
            {
                adapter.SnapshotChanged += OnSnapshotChanged;
                adapter.MessageReceived += OnRoomMessage;
                OnSnapshotChanged(adapter.CurrentSnapshot);
            }
        }

        private void OnDisable()
        {
            if (!initialized || adapter == null) return;
            adapter.SnapshotChanged -= OnSnapshotChanged;
            adapter.MessageReceived -= OnRoomMessage;
            if (fullScaleMode) ReturnToMiniature();
            else
            {
                UpdateVisitorRegistration(true);
                ResetTransientInteraction();
            }
        }

        private void OnDestroy()
        {
            if (adapter != null)
            {
                adapter.SnapshotChanged -= OnSnapshotChanged;
                adapter.MessageReceived -= OnRoomMessage;
            }
            if (fullScaleMode) ReturnToMiniature();
            else UpdateVisitorRegistration(true);
            walkMotor?.Dispose();
            if (rayMaterial != null) Destroy(rayMaterial);
            if (stageMaterial != null) Destroy(stageMaterial);
            if (primitiveSource != null) Destroy(primitiveSource);
            if (menuRecallText != null) Destroy(menuRecallText.gameObject);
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
            previewHasHit = false;
            previewValid = false;
            placementPreviewTransform = null;
            SetPreviewVisible(false, false);
            HideDragGhost();
            rightTriggerPressed = false;
            rightTriggerWasPressed = false;
            rightPrimaryWasPressed = false;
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
