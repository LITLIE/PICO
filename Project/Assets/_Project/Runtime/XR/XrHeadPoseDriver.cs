using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace Jiangnan.XR
{
    [DefaultExecutionOrder(-200)]
    public sealed class XrHeadPoseDriver : MonoBehaviour
    {
        [SerializeField] private Transform trackingCamera;
        private readonly List<XRInputSubsystem> inputSubsystems = new List<XRInputSubsystem>();
        private double nextOriginCheck;

        public void Configure(Transform cameraTransform)
        {
            trackingCamera = cameraTransform;
        }

        private void OnEnable()
        {
            Application.onBeforeRender += ApplyTrackedPose;
        }

        private void OnDisable()
        {
            Application.onBeforeRender -= ApplyTrackedPose;
        }

        private void Update()
        {
            if (Time.unscaledTimeAsDouble >= nextOriginCheck)
            {
                nextOriginCheck = Time.unscaledTimeAsDouble + 1d;
                inputSubsystems.Clear();
                SubsystemManager.GetInstances(inputSubsystems);
                foreach (XRInputSubsystem subsystem in inputSubsystems)
                {
                    if (!subsystem.running || subsystem.GetTrackingOriginMode() == TrackingOriginModeFlags.Floor) continue;
                    if ((subsystem.GetSupportedTrackingOriginModes() & TrackingOriginModeFlags.Floor) != 0 &&
                        subsystem.TrySetTrackingOriginMode(TrackingOriginModeFlags.Floor))
                        Debug.Log("JIANGNAN_XR_TRACKING_ORIGIN Floor accepted by runtime; device eye-height validation remains required.");
                }
            }
            ApplyTrackedPose();
        }

        private void ApplyTrackedPose()
        {
            if (trackingCamera == null) return;
            InputDevice headDevice = InputDevices.GetDeviceAtXRNode(XRNode.Head);
            if (!headDevice.isValid || !headDevice.TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) || !tracked) return;
            if (headDevice.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 headPosition))
                trackingCamera.localPosition = headPosition;
            if (headDevice.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion headRotation))
                trackingCamera.localRotation = headRotation;
        }
    }
}
