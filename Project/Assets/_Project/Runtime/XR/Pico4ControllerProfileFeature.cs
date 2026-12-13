using System.Collections.Generic;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.InputSystem.Layouts;
using UnityEngine.InputSystem.XR;
using UnityEngine.Scripting;
using UnityEngine.XR;
using UnityEngine.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR.Input;
using PoseControl = UnityEngine.XR.OpenXR.Input.PoseControl;

#if UNITY_EDITOR
using UnityEditor;
#endif

namespace Jiangnan.XR
{
#if UNITY_EDITOR
    [UnityEditor.XR.OpenXR.Features.OpenXRFeature(
        UiName = "PICO 4 Controller Profile",
        BuildTargetGroups = new[] { BuildTargetGroup.Android },
        Company = "Jiangnan",
        Desc = "Maps the Khronos XR_BD_controller_interaction profile to the project Input System layout.",
        OpenxrExtensionStrings = "XR_BD_controller_interaction",
        Version = "1.0.0",
        Category = UnityEditor.XR.OpenXR.Features.FeatureCategory.Interaction,
        FeatureId = FeatureId)]
#endif
    public sealed class Pico4ControllerProfileFeature : OpenXRInteractionFeature
    {
        public const string FeatureId = "com.jiangnan.openxr.feature.input.pico4controller";
        public const string ProfilePath = "/interaction_profiles/bytedance/pico4_controller";
        private const string DeviceName = "Jiangnan PICO4 Controller OpenXR";

        protected override void RegisterDeviceLayout()
        {
            InputSystem.RegisterLayout(typeof(Pico4TouchController),
                matches: new InputDeviceMatcher().WithInterface(XRUtilities.InterfaceMatchAnyVersion).WithProduct(DeviceName));
        }

        protected override void UnregisterDeviceLayout()
        {
            InputSystem.RemoveLayout(typeof(Pico4TouchController).Name);
        }

        protected override void RegisterActionMapsWithRuntime()
        {
            ActionMapConfig actionMap = new ActionMapConfig
            {
                name = "pico4controller",
                localizedName = DeviceName,
                desiredInteractionProfile = ProfilePath,
                manufacturer = "PICO",
                serialNumber = string.Empty,
                deviceInfos = new List<DeviceConfig>
                {
                    CreateDevice(InputDeviceCharacteristics.Left, UserPaths.leftHand),
                    CreateDevice(InputDeviceCharacteristics.Right, UserPaths.rightHand)
                },
                actions = new List<ActionConfig>
                {
                    CreateAction("trigger", "Trigger", ActionType.Axis1D, "/input/trigger/value", "Trigger"),
                    CreateAction("triggerclick", "Trigger Click", ActionType.Binary, "/input/trigger/click", "TriggerButton"),
                    CreateAction("triggertouch", "Trigger Touch", ActionType.Binary, "/input/trigger/touch", "TriggerTouch"),
                    CreateAction("squeeze", "Squeeze", ActionType.Axis1D, "/input/squeeze/value", "Grip"),
                    CreateAction("squeezeclick", "Squeeze Click", ActionType.Binary, "/input/squeeze/click", "GripButton"),
                    CreateAction("thumbstick", "Thumbstick", ActionType.Axis2D, "/input/thumbstick", "Primary2DAxis"),
                    CreateAction("thumbstickx", "Thumbstick X", ActionType.Axis1D, "/input/thumbstick/x"),
                    CreateAction("thumbsticky", "Thumbstick Y", ActionType.Axis1D, "/input/thumbstick/y"),
                    CreateAction("thumbstickclick", "Thumbstick Click", ActionType.Binary, "/input/thumbstick/click"),
                    CreateAction("thumbsticktouch", "Thumbstick Touch", ActionType.Binary, "/input/thumbstick/touch"),
                    CreateAction("x", "X", ActionType.Binary, "/input/x/click", "PrimaryButton", UserPaths.leftHand),
                    CreateAction("xtouch", "X Touch", ActionType.Binary, "/input/x/touch", null, UserPaths.leftHand),
                    CreateAction("y", "Y", ActionType.Binary, "/input/y/click", "SecondaryButton", UserPaths.leftHand),
                    CreateAction("ytouch", "Y Touch", ActionType.Binary, "/input/y/touch", null, UserPaths.leftHand),
                    CreateAction("a", "A", ActionType.Binary, "/input/a/click", "PrimaryButton", UserPaths.rightHand),
                    CreateAction("atouch", "A Touch", ActionType.Binary, "/input/a/touch", null, UserPaths.rightHand),
                    CreateAction("b", "B", ActionType.Binary, "/input/b/click", "SecondaryButton", UserPaths.rightHand),
                    CreateAction("btouch", "B Touch", ActionType.Binary, "/input/b/touch", null, UserPaths.rightHand),
                    CreateAction("menu", "Menu", ActionType.Binary, "/input/menu/click", "MenuButton", UserPaths.leftHand),
                    CreateAction("system", "System", ActionType.Binary, "/input/system/click", null),
                    CreateAction("gripPose", "Grip Pose", ActionType.Pose, "/input/grip/pose", "Device"),
                    CreateAction("aimPose", "Aim Pose", ActionType.Pose, "/input/aim/pose", "Pointer"),
                    CreateAction("haptic", "Haptic Output", ActionType.Vibrate, "/output/haptic", "Haptic")
                }
            };

            AddActionMap(actionMap);
        }

        private static DeviceConfig CreateDevice(InputDeviceCharacteristics hand, string userPath)
        {
            return new DeviceConfig
            {
                characteristics = InputDeviceCharacteristics.HeldInHand |
                    InputDeviceCharacteristics.TrackedDevice |
                    InputDeviceCharacteristics.Controller | hand,
                userPath = userPath
            };
        }

        private static ActionConfig CreateAction(string name, string localizedName, ActionType type,
            string interactionPath, string usage = null, string userPath = null)
        {
            List<string> userPaths = string.IsNullOrEmpty(userPath) ? null : new List<string> { userPath };
            return new ActionConfig
            {
                name = name,
                localizedName = localizedName,
                type = type,
                usages = string.IsNullOrEmpty(usage) ? new List<string>() : new List<string> { usage },
                bindings = new List<ActionBinding>
                {
                    new ActionBinding
                    {
                        interactionProfileName = ProfilePath,
                        interactionPath = interactionPath,
                        userPaths = userPaths
                    }
                }
            };
        }

        [Preserve, InputControlLayout(displayName = "PICO 4 Controller (OpenXR)", commonUsages = new[] { "LeftHand", "RightHand" })]
        public sealed class Pico4TouchController : XRControllerWithRumble
        {
            [Preserve, InputControl(usage = "Trigger")]
            public AxisControl trigger { get; private set; }
            [Preserve, InputControl(usage = "TriggerButton")]
            public ButtonControl triggerClick { get; private set; }
            [Preserve, InputControl(usage = "TriggerTouch")]
            public ButtonControl triggerTouch { get; private set; }
            [Preserve, InputControl(usage = "Grip")]
            public AxisControl squeeze { get; private set; }
            [Preserve, InputControl(usage = "GripButton")]
            public ButtonControl squeezeClick { get; private set; }
            [Preserve, InputControl(usage = "Primary2DAxis")]
            public Vector2Control thumbstick { get; private set; }
            [Preserve]
            public AxisControl thumbstickX { get; private set; }
            [Preserve]
            public AxisControl thumbstickY { get; private set; }
            [Preserve]
            public ButtonControl thumbstickClick { get; private set; }
            [Preserve]
            public ButtonControl thumbstickTouch { get; private set; }
            [Preserve, InputControl(usage = "PrimaryButton")]
            public ButtonControl primaryButton { get; private set; }
            [Preserve, InputControl(usage = "SecondaryButton")]
            public ButtonControl secondaryButton { get; private set; }
            [Preserve, InputControl(usage = "MenuButton")]
            public ButtonControl menu { get; private set; }
            [Preserve]
            public ButtonControl system { get; private set; }
            [Preserve, InputControl(usage = "Device")]
            public PoseControl gripPose { get; private set; }
            [Preserve, InputControl(usage = "Pointer")]
            public PoseControl aimPose { get; private set; }
            [Preserve, InputControl(usage = "Haptic")]
            public HapticControl haptic { get; private set; }

            protected override void FinishSetup()
            {
                base.FinishSetup();
                trigger = GetChildControl<AxisControl>("trigger");
                triggerClick = GetChildControl<ButtonControl>("triggerClick");
                triggerTouch = GetChildControl<ButtonControl>("triggerTouch");
                squeeze = GetChildControl<AxisControl>("squeeze");
                squeezeClick = GetChildControl<ButtonControl>("squeezeClick");
                thumbstick = GetChildControl<Vector2Control>("thumbstick");
                thumbstickX = GetChildControl<AxisControl>("thumbstickX");
                thumbstickY = GetChildControl<AxisControl>("thumbstickY");
                thumbstickClick = GetChildControl<ButtonControl>("thumbstickClick");
                thumbstickTouch = GetChildControl<ButtonControl>("thumbstickTouch");
                primaryButton = GetChildControl<ButtonControl>("primaryButton");
                secondaryButton = GetChildControl<ButtonControl>("secondaryButton");
                menu = GetChildControl<ButtonControl>("menu");
                system = GetChildControl<ButtonControl>("system");
                gripPose = GetChildControl<PoseControl>("gripPose");
                aimPose = GetChildControl<PoseControl>("aimPose");
                haptic = GetChildControl<HapticControl>("haptic");
            }
        }
    }
}
