using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.XR;

namespace Jiangnan.XR
{
    public sealed class XrRuntimeProbe : MonoBehaviour
    {
        private const double SampleIntervalSeconds = 2d;
        private const int MaximumTextLength = 96;
        private const int MaximumJsonLength = 6000;
        private const int EncodedChunkLength = 640;

        [SerializeField] private Camera observedCamera;
        [SerializeField] private int sampleLimit;
        [SerializeField] private bool observeGardenBoot;

        private readonly List<XRDisplaySubsystem> displaySubsystems = new List<XRDisplaySubsystem>();
        private readonly List<XRInputSubsystem> inputSubsystems = new List<XRInputSubsystem>();
        private double startedAt;
        private double nextSampleAt;
        private int sampleCount;
        private int displayRunningSampleCount;
        private int inputRunningSampleCount;
        private int stereoEnabledSampleCount;
        private int headTrackedSampleCount;
        private int leftHandTrackedSampleCount;
        private int rightHandTrackedSampleCount;

        public void Configure(Camera cameraToObserve, int maximumSamples = 0, bool recordGardenBoot = false)
        {
            observedCamera = cameraToObserve;
            sampleLimit = maximumSamples;
            observeGardenBoot = recordGardenBoot;
        }

        private void Awake()
        {
            if (observeGardenBoot) LogGardenBoot("scene_awake");
        }

        private void Start()
        {
            if (observeGardenBoot) LogGardenBoot("scene_start");
        }

        private void OnEnable()
        {
            startedAt = Time.realtimeSinceStartupAsDouble;
            nextSampleAt = startedAt;
            sampleCount = 0;
            displayRunningSampleCount = 0;
            inputRunningSampleCount = 0;
            stereoEnabledSampleCount = 0;
            headTrackedSampleCount = 0;
            leftHandTrackedSampleCount = 0;
            rightHandTrackedSampleCount = 0;
            if (observeGardenBoot) Camera.onPostRender += ObserveCameraRender;
        }

        private void OnDisable()
        {
            if (observeGardenBoot) Camera.onPostRender -= ObserveCameraRender;
        }

        private void ObserveCameraRender(Camera renderedCamera)
        {
            if (renderedCamera != observedCamera) return;
            Camera.onPostRender -= ObserveCameraRender;
            LogGardenBoot(renderedCamera.stereoEnabled ? "stereo_camera_render_callback" : "mono_camera_render_callback");
        }

        private void LogGardenBoot(string stage)
        {
            Debug.Log("JIANGNAN_GARDEN_CALLBACK " + stage + " build=" + Application.buildGUID +
                " scene=" + gameObject.scene.name + " focused=" + Application.isFocused);
        }

        private void Update()
        {
            if (sampleLimit > 0 && sampleCount >= sampleLimit) return;
            double currentTime = Time.realtimeSinceStartupAsDouble;
            if (currentTime < nextSampleAt) return;
            nextSampleAt = currentTime + SampleIntervalSeconds;
            EmitObservation(currentTime);
        }

        private void EmitObservation(double currentTime)
        {
            displaySubsystems.Clear();
            inputSubsystems.Clear();
            SubsystemManager.GetInstances(displaySubsystems);
            SubsystemManager.GetInstances(inputSubsystems);

            int runningDisplayCount = 0;
            foreach (XRDisplaySubsystem display in displaySubsystems)
            {
                if (display.running) runningDisplayCount++;
            }

            int runningInputCount = 0;
            foreach (XRInputSubsystem input in inputSubsystems)
            {
                if (input.running) runningInputCount++;
            }

            DeviceObservation head = ObserveDevice(XRNode.Head);
            DeviceObservation leftHand = ObserveDevice(XRNode.LeftHand);
            DeviceObservation rightHand = ObserveDevice(XRNode.RightHand);
            Camera cameraToObserve = observedCamera != null ? observedCamera : Camera.main;
            bool cameraPresent = cameraToObserve != null;
            bool stereoEnabled = cameraPresent && cameraToObserve.stereoEnabled;

            Increment(ref sampleCount);
            if (runningDisplayCount > 0) Increment(ref displayRunningSampleCount);
            if (runningInputCount > 0) Increment(ref inputRunningSampleCount);
            if (stereoEnabled) Increment(ref stereoEnabledSampleCount);
            if (head.isTrackedAvailable && head.isTracked) Increment(ref headTrackedSampleCount);
            if (leftHand.isTrackedAvailable && leftHand.isTracked) Increment(ref leftHandTrackedSampleCount);
            if (rightHand.isTrackedAvailable && rightHand.isTracked) Increment(ref rightHandTrackedSampleCount);

            ProbeSummary observation = new ProbeSummary
            {
                buildGuid = Bounded(Application.buildGUID),
                elapsedSeconds = currentTime - startedAt,
                sampleCount = sampleCount,
                displaySubsystemCount = displaySubsystems.Count,
                runningDisplaySubsystemCount = runningDisplayCount,
                inputSubsystemCount = inputSubsystems.Count,
                runningInputSubsystemCount = runningInputCount,
                cameraStereoEnabled = stereoEnabled,
                headTracked = head.isTrackedAvailable && head.isTracked,
                headPositionAvailable = head.positionAvailable,
                headPositionMeters = head.positionMeters,
                headRotationAvailable = head.rotationAvailable,
                headRotation = head.rotation,
                leftHandTracked = leftHand.isTrackedAvailable && leftHand.isTracked,
                leftHandPositionAvailable = leftHand.positionAvailable,
                leftHandPositionMeters = leftHand.positionMeters,
                leftTriggerAvailable = leftHand.triggerAvailable,
                leftTrigger = leftHand.trigger,
                leftThumbstickAvailable = leftHand.primaryAxisAvailable,
                leftThumbstick = leftHand.primaryAxis,
                rightHandTracked = rightHand.isTrackedAvailable && rightHand.isTracked,
                rightHandPositionAvailable = rightHand.positionAvailable,
                rightHandPositionMeters = rightHand.positionMeters,
                rightTriggerAvailable = rightHand.triggerAvailable,
                rightTrigger = rightHand.trigger,
                rightThumbstickAvailable = rightHand.primaryAxisAvailable,
                rightThumbstick = rightHand.primaryAxis
            };

            string json = JsonUtility.ToJson(observation);
            if (json.Length > MaximumJsonLength)
            {
                Debug.Log("JIANGNAN_XR_STATE " + JsonUtility.ToJson(new ProbeFailure
                {
                    buildGuid = Bounded(Application.buildGUID),
                    sampleCount = sampleCount,
                    error = "Observation exceeded the bounded log size and was not emitted."
                }));
                return;
            }
            LogChunks("JIANGNAN_XR_CHUNK ", json, sampleCount);
        }

        // Keep each UTF-8 log message below the Unity Android logger's observed 1 KiB cutoff.
        internal static void LogChunks(string marker, string json, int number, string session = null)
        {
            string encoded = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(json));
            int partCount = (encoded.Length + EncodedChunkLength - 1) / EncodedChunkLength;
            for (int part = 0; part < partCount; part++)
            {
                int offset = part * EncodedChunkLength;
                Debug.Log(marker + JsonUtility.ToJson(new ProbeChunk
                {
                    sessionId = session,
                    sample = number,
                    part = part,
                    count = partCount,
                    data = encoded.Substring(offset, Math.Min(EncodedChunkLength, encoded.Length - offset))
                }));
            }
        }

        private static DeviceObservation ObserveDevice(XRNode node)
        {
            InputDevice device = InputDevices.GetDeviceAtXRNode(node);
            DeviceObservation observation = new DeviceObservation
            {
                node = node.ToString(),
                valid = device.isValid,
                name = device.isValid ? Bounded(device.name) : null,
                characteristics = device.isValid ? Bounded(device.characteristics.ToString()) : null
            };
            if (!device.isValid) return observation;

            observation.isTrackedAvailable = device.TryGetFeatureValue(CommonUsages.isTracked, out observation.isTracked);
            observation.trackingStateAvailable = device.TryGetFeatureValue(CommonUsages.trackingState, out InputTrackingState trackingState);
            observation.trackingState = observation.trackingStateAvailable ? Bounded(trackingState.ToString()) : null;
            observation.positionAvailable = device.TryGetFeatureValue(CommonUsages.devicePosition, out Vector3 position) && IsFinite(position);
            if (observation.positionAvailable) observation.positionMeters = position;
            observation.rotationAvailable = device.TryGetFeatureValue(CommonUsages.deviceRotation, out Quaternion rotation) && IsFinite(rotation);
            if (observation.rotationAvailable) observation.rotation = rotation;
            observation.triggerAvailable = device.TryGetFeatureValue(CommonUsages.trigger, out float trigger) && IsFinite(trigger);
            if (observation.triggerAvailable) observation.trigger = trigger;
            observation.gripAvailable = device.TryGetFeatureValue(CommonUsages.grip, out float grip) && IsFinite(grip);
            if (observation.gripAvailable) observation.grip = grip;
            observation.primaryAxisAvailable = device.TryGetFeatureValue(CommonUsages.primary2DAxis, out Vector2 primaryAxis) && IsFinite(primaryAxis);
            if (observation.primaryAxisAvailable) observation.primaryAxis = primaryAxis;
            observation.primaryButtonAvailable = device.TryGetFeatureValue(CommonUsages.primaryButton, out observation.primaryButton);
            observation.secondaryButtonAvailable = device.TryGetFeatureValue(CommonUsages.secondaryButton, out observation.secondaryButton);
            observation.triggerButtonAvailable = device.TryGetFeatureValue(CommonUsages.triggerButton, out observation.triggerButton);
            observation.gripButtonAvailable = device.TryGetFeatureValue(CommonUsages.gripButton, out observation.gripButton);
            return observation;
        }

        private static string Bounded(string text)
        {
            if (text == null || text.Length <= MaximumTextLength) return text;
            return text.Substring(0, MaximumTextLength);
        }

        private static void Increment(ref int counter)
        {
            if (counter < int.MaxValue) counter++;
        }

        private static bool IsFinite(float value)
        {
            return !float.IsNaN(value) && !float.IsInfinity(value);
        }

        private static bool IsFinite(Vector2 value)
        {
            return IsFinite(value.x) && IsFinite(value.y);
        }

        private static bool IsFinite(Vector3 value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z);
        }

        private static bool IsFinite(Quaternion value)
        {
            return IsFinite(value.x) && IsFinite(value.y) && IsFinite(value.z) && IsFinite(value.w);
        }

        [Serializable]
        private sealed class ProbeSummary
        {
            public string buildGuid;
            public double elapsedSeconds;
            public int sampleCount;
            public int displaySubsystemCount;
            public int runningDisplaySubsystemCount;
            public int inputSubsystemCount;
            public int runningInputSubsystemCount;
            public bool cameraStereoEnabled;
            public bool headTracked;
            public bool headPositionAvailable;
            public Vector3 headPositionMeters;
            public bool headRotationAvailable;
            public Quaternion headRotation;
            public bool leftHandTracked;
            public bool leftHandPositionAvailable;
            public Vector3 leftHandPositionMeters;
            public bool leftTriggerAvailable;
            public float leftTrigger;
            public bool leftThumbstickAvailable;
            public Vector2 leftThumbstick;
            public bool rightHandTracked;
            public bool rightHandPositionAvailable;
            public Vector3 rightHandPositionMeters;
            public bool rightTriggerAvailable;
            public float rightTrigger;
            public bool rightThumbstickAvailable;
            public Vector2 rightThumbstick;
        }

        [Serializable]
        private sealed class DeviceObservation
        {
            public string node;
            public bool valid;
            public string name;
            public string characteristics;
            public bool isTrackedAvailable;
            public bool isTracked;
            public bool trackingStateAvailable;
            public string trackingState;
            public bool positionAvailable;
            public Vector3 positionMeters;
            public bool rotationAvailable;
            public Quaternion rotation;
            public bool triggerAvailable;
            public float trigger;
            public bool gripAvailable;
            public float grip;
            public bool primaryAxisAvailable;
            public Vector2 primaryAxis;
            public bool primaryButtonAvailable;
            public bool primaryButton;
            public bool secondaryButtonAvailable;
            public bool secondaryButton;
            public bool triggerButtonAvailable;
            public bool triggerButton;
            public bool gripButtonAvailable;
            public bool gripButton;
        }

        [Serializable]
        private sealed class ProbeFailure
        {
            public string buildGuid;
            public int sampleCount;
            public string error;
        }

        [Serializable]
        private sealed class ProbeChunk
        {
            public string sessionId;
            public int sample;
            public int part;
            public int count;
            public string data;
        }
    }
}
