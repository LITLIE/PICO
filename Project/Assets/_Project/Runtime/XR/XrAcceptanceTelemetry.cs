using System;
using System.Collections.Generic;
using Jiangnan.Networking;
using UnityEngine;
using UnityEngine.XR;

namespace Jiangnan.XR
{
    // Observations only. Availability flags distinguish unsupported metrics from a measured zero.
    public sealed class XrAcceptanceTelemetry : MonoBehaviour
    {
        private readonly List<XRDisplaySubsystem> displays = new List<XRDisplaySubsystem>();
        private readonly FrameTiming[] timings = new FrameTiming[1];
        private PicoGardenRoomView view;
        private GrayboxRoomAdapter adapter;
        private Camera trackedCamera;
        private Transform origin;
        private double nextSample;
        private double intervalStart;
        private double previousFrame, longestFrame;
        private long peakUnityBytes;
        private int frames, sampleNumber;
        private string session;

        public void Configure(PicoGardenRoomView gardenView, GrayboxRoomAdapter room, Camera suppliedCamera, Transform rig)
        {
            view = gardenView; adapter = room; trackedCamera = suppliedCamera; origin = rig;
            session = Guid.NewGuid().ToString("N");
            frames = sampleNumber = 0;
            longestFrame = peakUnityBytes = 0;
            intervalStart = Time.realtimeSinceStartupAsDouble;
            previousFrame = intervalStart;
            nextSample = intervalStart + 1d;
        }

        private void Update()
        {
            if (view == null || adapter == null) return;
            frames++;
            FrameTimingManager.CaptureFrameTimings();
            double now = Time.realtimeSinceStartupAsDouble;
            longestFrame = Math.Max(longestFrame, (now - previousFrame) * 1000d);
            previousFrame = now;
            if (now < nextSample) return;
            // Read the displayed counts directly. A full snapshot would clone every object each second.
            long allocated = UnityEngine.Profiling.Profiler.GetTotalAllocatedMemoryLong();
            peakUnityBytes = Math.Max(peakUnityBytes, allocated);
            Sample sample = new Sample
            {
                sessionId = session, sample = ++sampleNumber, buildGuid = Application.buildGUID, utc = DateTime.UtcNow.ToString("o"),
                elapsedSeconds = now, intervalSeconds = now - intervalStart,
                updateCadenceHz = frames / (now - intervalStart), // application Update cadence, NOT display refresh rate.
                fullScale = view.IsFullScale, menuVisible = view.IsMenuVisible,
                movementMode = view.MovementMode, speedMetersPerSecond = view.WalkSpeedMetersPerSecond,
                originPosition = origin.position, originScale = origin.lossyScale, headLocal = origin.InverseTransformPoint(trackedCamera.transform.position),
                headWorld = trackedCamera.transform.position, headForward = trackedCamera.transform.forward, stereo = trackedCamera.stereoEnabled,
                focused = Application.isFocused, connected = adapter.IsConnected, ready = adapter.IsReady,
                templateId = view.VisibleTemplate, templateVersion = view.VisibleTemplateVersion,
                documentEpoch = view.VisibleEpoch, revision = view.VisibleRevision, entityCount = view.VisibleEntityCount,
                activeTiles = view.ActiveTiles, totalTiles = view.VisibleTileCount, detailedObjects = view.DetailedObjects,
                nearPreview = adapter.ShowingWorldPreview,
                renderOrigin = view.RenderCenter, residentModels = RuntimeModels.ResidentCount, libraryModels = RuntimeModels.Count,
                unityAllocatedBytes = allocated, peakSampledUnityBytes = peakUnityBytes,
                longestFrameMilliseconds = longestFrame, lastJoinMilliseconds = adapter.LastJoinMilliseconds,
                head = ReadDevice(XRNode.Head), left = ReadDevice(XRNode.LeftHand), right = ReadDevice(XRNode.RightHand)
            };
            displays.Clear();
            SubsystemManager.GetInstances(displays);
            foreach (XRDisplaySubsystem display in displays)
            {
                if (!display.running) continue;
                sample.displayRunning = true;
                sample.refreshRateAvailable = display.TryGetDisplayRefreshRate(out sample.refreshRateHz);
                sample.xrGpuAvailable = display.TryGetAppGPUTimeLastFrame(out float gpuSeconds);
                sample.xrGpuMilliseconds = sample.xrGpuAvailable ? gpuSeconds * 1000f : -1f;
                sample.droppedFramesAvailable = display.TryGetDroppedFrameCount(out sample.droppedFrames);
                break;
            }
            uint timingCount = FrameTimingManager.GetLatestTimings(1, timings);
            sample.frameTimingAvailable = timingCount > 0;
            sample.cpuMilliseconds = timingCount > 0 ? timings[0].cpuFrameTime : -1d;
            sample.gpuMilliseconds = timingCount > 0 ? timings[0].gpuFrameTime : -1d;
            XrRuntimeProbe.LogChunks("JIANGNAN_ACCEPTANCE_CHUNK ", JsonUtility.ToJson(sample), sample.sample, session);
            frames = 0; longestFrame = 0; intervalStart = now; nextSample = now + 1d;
        }

        private static Device ReadDevice(XRNode node)
        {
            InputDevice input = InputDevices.GetDeviceAtXRNode(node);
            Device result = new Device { valid = input.isValid };
            if (!input.isValid) return result;
            result.trackedAvailable = input.TryGetFeatureValue(CommonUsages.isTracked, out result.tracked);
            result.presenceAvailable = input.TryGetFeatureValue(CommonUsages.userPresence, out result.present);
            result.positionAvailable = input.TryGetFeatureValue(CommonUsages.devicePosition, out result.localPosition);
            result.axisAvailable = input.TryGetFeatureValue(CommonUsages.primary2DAxis, out result.axis);
            result.triggerAvailable = input.TryGetFeatureValue(CommonUsages.triggerButton, out result.trigger);
            result.primaryAvailable = input.TryGetFeatureValue(CommonUsages.primaryButton, out result.primary);
            return result;
        }

        [Serializable] private sealed class Device
        {
            public bool valid, trackedAvailable, tracked, positionAvailable, axisAvailable, triggerAvailable, trigger, primaryAvailable, primary;
            public bool presenceAvailable, present;
            public Vector3 localPosition;
            public Vector2 axis;
        }

        [Serializable] private sealed class Sample
        {
            public string sessionId, buildGuid, utc, templateId, documentEpoch;
            public double elapsedSeconds, intervalSeconds, updateCadenceHz, cpuMilliseconds = -1d, gpuMilliseconds = -1d;
            public bool fullScale, menuVisible, stereo, focused, connected, ready, displayRunning, nearPreview;
            public bool refreshRateAvailable, xrGpuAvailable, droppedFramesAvailable, frameTimingAvailable;
            public int sample, movementMode, templateVersion, entityCount, droppedFrames = -1;
            public int activeTiles, totalTiles, detailedObjects, residentModels, libraryModels;
            public double longestFrameMilliseconds, lastJoinMilliseconds;
            public long unityAllocatedBytes, peakSampledUnityBytes;
            public Vector3 renderOrigin;
            public long revision;
            public float speedMetersPerSecond, refreshRateHz = -1f, xrGpuMilliseconds = -1f;
            public Vector3 originPosition, originScale, headLocal, headWorld, headForward;
            public Device head, left, right;
        }
    }
}
