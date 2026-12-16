using System;
using System.IO;
using System.Collections.Generic;
using Jiangnan.Domain;
using Jiangnan.Graybox;
using Jiangnan.Networking;
using Jiangnan.XR;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEditor.XR.OpenXR.Features;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features;
using UnityEngine.XR.OpenXR.Features.Interactions;

namespace Jiangnan.Editor
{
    public static class BuildAutomation
    {
        private const string ScenePath = "Assets/_Project/Scenes/M1-Graybox.unity";
        private const string OutputPath = @"D:\VR_PICO\Builds\Windows\M1\Jiangnan.exe";
        private const string EditorProductName = "咫尺江南";
        private const string EditorProductVersion = "1.0.16";

        public static void BuildWindowsGraybox()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
            {
                throw new BuildFailedException("Start Unity with -buildTarget Win64 before running the Windows graybox build.");
            }

            ConfigureWindowsWithoutXr();

            string projectRoot = Directory.GetParent(Application.dataPath).FullName;
            string sceneAbsolutePath = Path.Combine(projectRoot, ScenePath.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(sceneAbsolutePath));

            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            CreateGrayboxScene();
            if (!EditorSceneManager.SaveScene(scene, ScenePath))
            {
                throw new BuildFailedException("Could not save the M1 graybox scene inside the Unity project.");
            }

            PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.productName = "Jiangnan Spatial Editor M1 Graybox";
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 800;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.runInBackground = true;

            string outputDirectory = Path.GetDirectoryName(OutputPath);
            Directory.CreateDirectory(outputDirectory);

            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { ScenePath },
                locationPathName = OutputPath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            });

            if (report.summary.result != BuildResult.Succeeded)
            {
                throw new BuildFailedException($"Windows graybox build failed: {report.summary.result}");
            }
        }

        public static void BuildWindowsRoomGraybox()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
            {
                throw new BuildFailedException("Start Unity with -buildTarget Win64.");
            }

            ConfigureWindowsWithoutXr();

            const string roomScene = "Assets/_Project/Scenes/M2-RoomGraybox.unity";
            Directory.CreateDirectory(Path.Combine(Application.dataPath, "_Project/Scenes"));
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            CreateGrayboxScene();
            GrayboxBootstrap graybox = UnityEngine.Object.FindObjectOfType<GrayboxBootstrap>();
            GameObject root = graybox.gameObject;
            UnityEngine.Object.DestroyImmediate(graybox);
            GrayboxRoomAdapter adapter = root.AddComponent<GrayboxRoomAdapter>();
            RoomGrayboxView view = root.AddComponent<RoomGrayboxView>();
            view.Configure(GameObject.Find("Editable Cube").transform, adapter);
            if (!EditorSceneManager.SaveScene(scene, roomScene)) throw new BuildFailedException("Could not save M2 scene.");
            BakeGardenPresentation();
            PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.productName = EditorProductName;
            PlayerSettings.bundleVersion = EditorProductVersion;
            PlayerSettings.runInBackground = true;
            PlayerSettings.resizableWindow = true;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 800;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            string configuredOutput = Environment.GetEnvironmentVariable("JIANGNAN_WINDOWS_ROOM_OUTPUT");
            string output = Path.GetFullPath(string.IsNullOrWhiteSpace(configuredOutput)
                ? @"D:\VR_PICO\Builds\Windows\M2\Jiangnan.exe" : configuredOutput);
            if (!output.StartsWith(@"D:\VR_PICO\Builds\Windows\", StringComparison.OrdinalIgnoreCase) ||
                !output.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
                throw new BuildFailedException("Windows room Player output must stay inside D:\\VR_PICO\\Builds\\Windows.");
            if (File.Exists(output)) throw new BuildFailedException("Refusing to overwrite a Windows room Player: " + output);
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { roomScene }, locationPathName = output,
                target = BuildTarget.StandaloneWindows64, options = BuildOptions.None
            });
            if (report.summary.result != BuildResult.Succeeded || report.summary.totalErrors > 0)
                throw new BuildFailedException("Windows scene editor build failed: " + report.summary.result);
            Debug.Log("JIANGNAN_WINDOWS_ROOM_BUILD " + report.summary.guid + " " + EditorProductVersion);
        }

        public static void BuildAndroidEmulatorGraybox()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                throw new BuildFailedException("Start Unity with -buildTarget Android.");

            const string emulatorOutput = @"D:\VR_PICO\Builds\PICO\Emulator\Jiangnan-Emulator-X86_64.apk";
            const string emulatorScene = "Assets/_Project/Scenes/M1-Graybox.unity";
            AndroidArchitecture previousArchitectures = PlayerSettings.Android.targetArchitectures;
            ScriptingImplementation previousBackend = PlayerSettings.GetScriptingBackend(BuildTargetGroup.Android);
            string previousIdentifier = PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android);
            string previousProductName = PlayerSettings.productName;
            bool previousAppBundle = EditorUserBuildSettings.buildAppBundle;
            try
            {
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.X86_64;
                PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
                PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, "com.jiangnan.emulatorsmoke");
                PlayerSettings.productName = "Jiangnan Emulator Smoke";
                EditorUserBuildSettings.buildAppBundle = false;
                Directory.CreateDirectory(Path.GetDirectoryName(emulatorOutput));
                BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { emulatorScene },
                    locationPathName = emulatorOutput,
                    target = BuildTarget.Android,
                    options = BuildOptions.Development
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new BuildFailedException("PICO emulator x86_64 software-smoke APK build failed: " + report.summary.result);
            }
            finally
            {
                EditorUserBuildSettings.buildAppBundle = previousAppBundle;
                PlayerSettings.productName = previousProductName;
                PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, previousIdentifier);
                PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, previousBackend);
                PlayerSettings.Android.targetArchitectures = previousArchitectures;
                AssetDatabase.SaveAssets();
            }
        }

        public static void BuildAndroidOpenXrEmulatorProbe()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                throw new BuildFailedException("Start Unity with -buildTarget Android.");

            const string probeScene = "Assets/_Project/Scenes/M1-OpenXR-Probe.unity";
            const string output = @"D:\VR_PICO\Builds\PICO\Emulator\Jiangnan-OpenXR-ARM64-Probe3.apk";
            AndroidArchitecture previousArchitectures = PlayerSettings.Android.targetArchitectures;
            AndroidSdkVersions previousMinimumSdk = PlayerSettings.Android.minSdkVersion;
            int previousInputHandler = GetActiveInputHandler();
            ColorSpace previousColorSpace = PlayerSettings.colorSpace;
            bool previousDefaultGraphicsApis = PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.Android);
            GraphicsDeviceType[] previousGraphicsApis = PlayerSettings.GetGraphicsAPIs(BuildTarget.Android);
            ScriptingImplementation previousBackend = PlayerSettings.GetScriptingBackend(BuildTargetGroup.Android);
            string previousIdentifier = PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android);
            string previousProductName = PlayerSettings.productName;
            bool previousAppBundle = EditorUserBuildSettings.buildAppBundle;

            try
            {
                CreateOpenXrProbeScene(probeScene);
                ConfigureOpenXrBuildTarget(BuildTargetGroup.Android);
                SetActiveInputHandler(1);
                PlayerSettings.colorSpace = ColorSpace.Linear;
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
                PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
                PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, "com.jiangnan.openxrprobe");
                PlayerSettings.productName = "Jiangnan OpenXR Probe";
                EditorUserBuildSettings.buildAppBundle = false;
                Directory.CreateDirectory(Path.GetDirectoryName(output));

                BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { probeScene },
                    locationPathName = output,
                    target = BuildTarget.Android,
                    options = BuildOptions.None
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new BuildFailedException("OpenXR ARM64 emulator candidate build failed: " + report.summary.result);
            }
            finally
            {
                EditorUserBuildSettings.buildAppBundle = previousAppBundle;
                PlayerSettings.productName = previousProductName;
                PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, previousIdentifier);
                PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, previousBackend);
                PlayerSettings.Android.minSdkVersion = previousMinimumSdk;
                PlayerSettings.Android.targetArchitectures = previousArchitectures;
                SetActiveInputHandler(previousInputHandler);
                PlayerSettings.colorSpace = previousColorSpace;
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, previousDefaultGraphicsApis);
                if (!previousDefaultGraphicsApis)
                    PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, previousGraphicsApis);
                AssetDatabase.SaveAssets();
            }
        }

        public static void PreparePicoIntegrationOpenXrCompilation()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                throw new BuildFailedException("Start Unity with -buildTarget Android.");
            ConfigureOpenXrBuildTarget(BuildTargetGroup.Android);
            NamedBuildTarget androidTarget = NamedBuildTarget.Android;
            List<string> symbols = new List<string>(PlayerSettings.GetScriptingDefineSymbols(androidTarget)
                .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
            if (!symbols.Contains("PICO_OPENXR_SDK")) symbols.Add("PICO_OPENXR_SDK");
            PlayerSettings.SetScriptingDefineSymbols(androidTarget, string.Join(";", symbols));
            AssetDatabase.SaveAssets();
            Debug.Log("JIANGNAN_PICO_OPENXR_PREPARED PICO_OPENXR_SDK is enabled for Android; relaunch Unity to compile the official PICO OpenXR features.");
        }

        public static void BuildAndroidPicoIntegrationOpenXrProbe()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                throw new BuildFailedException("Start Unity with -buildTarget Android.");
            if (Array.IndexOf(PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Android)
                    .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries), "PICO_OPENXR_SDK") < 0)
                throw new BuildFailedException("Run PreparePicoIntegrationOpenXrCompilation, then relaunch Unity before building the PICO OpenXR candidate.");

            const string probeScene = "Assets/_Project/Scenes/M1-OpenXR-Probe.unity";
            const string defaultOutput = @"D:\VR_PICO\Builds\PICO\Emulator\Jiangnan-PICO-Integration-OpenXR-ARM64-Probe2.apk";
            string configuredOutput = Environment.GetEnvironmentVariable("JIANGNAN_PICO_APK_OUTPUT");
            string output = string.IsNullOrWhiteSpace(configuredOutput) ? defaultOutput : Path.GetFullPath(configuredOutput);
            if (!output.StartsWith(@"D:\VR_PICO\Builds\PICO\", StringComparison.OrdinalIgnoreCase))
                throw new BuildFailedException(@"PICO probe APK output must remain under D:\VR_PICO\Builds\PICO.");
            if (File.Exists(output))
                throw new BuildFailedException("Refusing to overwrite an existing PICO probe APK: " + output);
            AndroidArchitecture previousArchitectures = PlayerSettings.Android.targetArchitectures;
            AndroidSdkVersions previousMinimumSdk = PlayerSettings.Android.minSdkVersion;
            int previousInputHandler = GetActiveInputHandler();
            ColorSpace previousColorSpace = PlayerSettings.colorSpace;
            bool previousDefaultGraphicsApis = PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.Android);
            GraphicsDeviceType[] previousGraphicsApis = PlayerSettings.GetGraphicsAPIs(BuildTarget.Android);
            ScriptingImplementation previousBackend = PlayerSettings.GetScriptingBackend(BuildTargetGroup.Android);
            string previousIdentifier = PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android);
            string previousProductName = PlayerSettings.productName;
            bool previousAppBundle = EditorUserBuildSettings.buildAppBundle;

            try
            {
                CreateOpenXrProbeScene(probeScene);
                ConfigurePicoIntegrationOpenXrBuildTarget(BuildTargetGroup.Android);
                SetActiveInputHandler(1);
                PlayerSettings.colorSpace = ColorSpace.Linear;
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
                PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
                PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, "com.jiangnan.picointegrationprobe");
                PlayerSettings.productName = "Jiangnan PICO Integration OpenXR Probe";
                EditorUserBuildSettings.buildAppBundle = false;
                Directory.CreateDirectory(Path.GetDirectoryName(output));

                BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { probeScene },
                    locationPathName = output,
                    target = BuildTarget.Android,
                    options = BuildOptions.None
                });
                if (report.summary.result != BuildResult.Succeeded || report.summary.totalErrors > 0)
                    throw new BuildFailedException("PICO Integration OpenXR ARM64 candidate build failed: " + report.summary.result);
            }
            finally
            {
                EditorUserBuildSettings.buildAppBundle = previousAppBundle;
                PlayerSettings.productName = previousProductName;
                PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, previousIdentifier);
                PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, previousBackend);
                PlayerSettings.Android.minSdkVersion = previousMinimumSdk;
                PlayerSettings.Android.targetArchitectures = previousArchitectures;
                SetActiveInputHandler(previousInputHandler);
                PlayerSettings.colorSpace = previousColorSpace;
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, previousDefaultGraphicsApis);
                if (!previousDefaultGraphicsApis)
                    PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, previousGraphicsApis);
                AssetDatabase.SaveAssets();
            }
        }

        public static void BuildAndroidPicoGardenRoom()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                throw new BuildFailedException("Start Unity with -buildTarget Android.");
            if (Array.IndexOf(PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Android)
                    .Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries), "PICO_OPENXR_SDK") < 0)
                throw new BuildFailedException("The Android project must enable PICO_OPENXR_SDK before building the PICO garden room.");

            const string roomScene = "Assets/_Project/Scenes/M4-PicoGardenRoom.unity";
            string configuredOutput = Environment.GetEnvironmentVariable("JIANGNAN_PICO_APK_OUTPUT");
            string output = Path.GetFullPath(string.IsNullOrWhiteSpace(configuredOutput)
                ? @"D:\VR_PICO\Builds\PICO\Candidate\Jiangnan-PICO-GardenRoom-ARM64.apk" : configuredOutput);
            if (!output.StartsWith(@"D:\VR_PICO\Builds\PICO\", StringComparison.OrdinalIgnoreCase) ||
                !output.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                throw new BuildFailedException("PICO APK output must stay in the workspace PICO build directory.");
            int requestedVersionCode = int.TryParse(Environment.GetEnvironmentVariable("JIANGNAN_ANDROID_VERSION_CODE"),
                out int parsedVersionCode) && parsedVersionCode > 0 ? parsedVersionCode : 16;
            AndroidArchitecture previousArchitectures = PlayerSettings.Android.targetArchitectures;
            AndroidSdkVersions previousMinimumSdk = PlayerSettings.Android.minSdkVersion;
            int previousInputHandler = GetActiveInputHandler();
            ColorSpace previousColorSpace = PlayerSettings.colorSpace;
            bool previousDefaultGraphicsApis = PlayerSettings.GetUseDefaultGraphicsAPIs(BuildTarget.Android);
            GraphicsDeviceType[] previousGraphicsApis = PlayerSettings.GetGraphicsAPIs(BuildTarget.Android);
            ScriptingImplementation previousBackend = PlayerSettings.GetScriptingBackend(BuildTargetGroup.Android);
            string previousIdentifier = PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android);
            string previousProductName = PlayerSettings.productName;
            string previousProductVersion = PlayerSettings.bundleVersion;
            int previousVersionCode = PlayerSettings.Android.bundleVersionCode;
            bool previousAppBundle = EditorUserBuildSettings.buildAppBundle;
            bool previousFrameTimingStats = PlayerSettings.enableFrameTimingStats;

            try
            {
                PlayerSettings.enableFrameTimingStats = true;
                CreatePicoGardenRoomScene(roomScene);
                BakeGardenPresentation();
                ConfigurePicoIntegrationOpenXrBuildTarget(BuildTargetGroup.Android);
                SetActiveInputHandler(1);
                PlayerSettings.colorSpace = ColorSpace.Linear;
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, false);
                PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, new[] { GraphicsDeviceType.Vulkan });
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.ARM64;
                PlayerSettings.Android.minSdkVersion = AndroidSdkVersions.AndroidApiLevel29;
                PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
                PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, "com.jiangnan.zhichijiangnan");
                PlayerSettings.productName = EditorProductName;
                PlayerSettings.bundleVersion = EditorProductVersion;
                PlayerSettings.Android.bundleVersionCode = Math.Max(previousVersionCode, requestedVersionCode);
                EditorUserBuildSettings.buildAppBundle = false;
                string outputDirectory = Path.GetDirectoryName(output);
                if (File.Exists(output))
                    throw new BuildFailedException("Refusing to overwrite an existing PICO garden APK: " + output);
                Directory.CreateDirectory(outputDirectory);

                BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { roomScene },
                    locationPathName = output,
                    target = BuildTarget.Android,
                    options = BuildOptions.None
                });
                if (report.summary.result != BuildResult.Succeeded || report.summary.totalErrors > 0)
                    throw new BuildFailedException("PICO garden ARM64 APK build failed: " + report.summary.result);
                Debug.Log("JIANGNAN_PICO_GARDEN_BUILD " + report.summary.guid);
            }
            finally
            {
                PlayerSettings.enableFrameTimingStats = previousFrameTimingStats;
                EditorUserBuildSettings.buildAppBundle = previousAppBundle;
                PlayerSettings.Android.bundleVersionCode = previousVersionCode;
                PlayerSettings.bundleVersion = previousProductVersion;
                PlayerSettings.productName = previousProductName;
                PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, previousIdentifier);
                PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, previousBackend);
                PlayerSettings.Android.minSdkVersion = previousMinimumSdk;
                PlayerSettings.Android.targetArchitectures = previousArchitectures;
                SetActiveInputHandler(previousInputHandler);
                PlayerSettings.colorSpace = previousColorSpace;
                PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.Android, previousDefaultGraphicsApis);
                if (!previousDefaultGraphicsApis)
                    PlayerSettings.SetGraphicsAPIs(BuildTarget.Android, previousGraphicsApis);
                AssetDatabase.SaveAssets();
            }
        }

        public static void BakeGardenPresentation()
        {
            EnsureAssetFolder("Assets/Resources/GardenModels");
            GameObject source = GameObject.CreatePrimitive(PrimitiveType.Cube);
            source.hideFlags = HideFlags.HideAndDontSave;
            try
            {
                Mesh unitCube = source.GetComponent<MeshFilter>().sharedMesh;
                using (RegisteredAssetPresentation presentation = RegisteredAssetPresentation.CreateDefault())
                    foreach (GrayboxAssetSpec spec in EditorAssetLibrary.Items)
                    {
                        string path = "Assets/Resources/" + RegisteredAssetPresentation.BakedResourceKey(spec.Id) + ".asset";
                        Mesh baked = presentation.CreateBakedMesh(spec, unitCube);
                        Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
                        if (existing == null) AssetDatabase.CreateAsset(baked, path);
                        else
                        {
                            EditorUtility.CopySerialized(baked, existing);
                            UnityEngine.Object.DestroyImmediate(baked);
                        }
                        Debug.Log("JIANGNAN_GARDEN_BAKED " + spec.Id + " " + (existing != null ? existing.vertexCount : baked.vertexCount));
                    }
            }
            finally { UnityEngine.Object.DestroyImmediate(source); }
            AssetDatabase.SaveAssets();
        }

        private static void ConfigureOpenXrBuildTarget(BuildTargetGroup buildTargetGroup)
        {
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey,
                    out XRGeneralSettingsPerBuildTarget generalSettings))
            {
                string[] settingsGuids = AssetDatabase.FindAssets("t:XRGeneralSettingsPerBuildTarget");
                if (settingsGuids.Length > 0)
                {
                    string existingPath = AssetDatabase.GUIDToAssetPath(settingsGuids[0]);
                    generalSettings = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(existingPath);
                }
                if (generalSettings == null)
                {
                    EnsureAssetFolder("Assets/XR/Settings");
                    generalSettings = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
                    AssetDatabase.CreateAsset(generalSettings, "Assets/XR/Settings/XRGeneralSettingsPerBuildTarget.asset");
                    AssetDatabase.SaveAssets();
                }
                EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, generalSettings, true);
            }

            if (!generalSettings.HasSettingsForBuildTarget(buildTargetGroup))
                generalSettings.CreateDefaultSettingsForBuildTarget(buildTargetGroup);
            if (!generalSettings.HasManagerSettingsForBuildTarget(buildTargetGroup))
                generalSettings.CreateDefaultManagerSettingsForBuildTarget(buildTargetGroup);

            XRGeneralSettings settings = generalSettings.SettingsForBuildTarget(buildTargetGroup);
            settings.InitManagerOnStart = true;
            XRManagerSettings manager = generalSettings.ManagerSettingsForBuildTarget(buildTargetGroup);
            manager.TrySetLoaders(new List<XRLoader>());
            if (!XRPackageMetadataStore.AssignLoader(manager, typeof(OpenXRLoader).FullName, buildTargetGroup))
                throw new BuildFailedException("Could not assign the Unity OpenXR loader to Android XR settings.");

            FeatureHelpers.RefreshFeatures(buildTargetGroup);
            OpenXRFeature simpleController = FeatureHelpers.GetFeatureWithIdForBuildTarget(
                buildTargetGroup, KHRSimpleControllerProfile.featureId);
            if (simpleController == null)
                throw new BuildFailedException("The Khronos Simple Controller profile feature was not discovered.");
            simpleController.enabled = false;
            EditorUtility.SetDirty(simpleController);

            OpenXRFeature picoController = FeatureHelpers.GetFeatureWithIdForBuildTarget(
                buildTargetGroup, Pico4ControllerProfileFeature.FeatureId);
            if (picoController == null)
                throw new BuildFailedException("The project PICO4 controller profile feature was not discovered.");
            picoController.enabled = true;
            EditorUtility.SetDirty(picoController);
            EditorUtility.SetDirty(settings);
            EditorUtility.SetDirty(manager);
            EditorUtility.SetDirty(generalSettings);
            AssetDatabase.SaveAssets();
        }

        private static void ConfigurePicoIntegrationOpenXrBuildTarget(BuildTargetGroup buildTargetGroup)
        {
            if (buildTargetGroup != BuildTargetGroup.Android)
                throw new BuildFailedException("The PICO integration build target must be Android.");
            EnsurePicoBuildSettings();
            if (!EditorBuildSettings.TryGetConfigObject(XRGeneralSettings.k_SettingsKey,
                    out XRGeneralSettingsPerBuildTarget generalSettings))
            {
                string[] settingsGuids = AssetDatabase.FindAssets("t:XRGeneralSettingsPerBuildTarget");
                if (settingsGuids.Length > 0)
                {
                    string existingPath = AssetDatabase.GUIDToAssetPath(settingsGuids[0]);
                    generalSettings = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(existingPath);
                }
            }
            if (generalSettings == null || !generalSettings.HasSettingsForBuildTarget(buildTargetGroup) ||
                !generalSettings.HasManagerSettingsForBuildTarget(buildTargetGroup))
                throw new BuildFailedException("PICO OpenXR settings are missing; run the PICO OpenXR preparation step first.");

            XRGeneralSettings settings = generalSettings.SettingsForBuildTarget(buildTargetGroup);
            settings.InitManagerOnStart = true;
            XRManagerSettings manager = generalSettings.ManagerSettingsForBuildTarget(buildTargetGroup);
            FeatureHelpers.RefreshFeatures(buildTargetGroup);
            if (!XRPackageMetadataStore.AssignLoader(manager, typeof(OpenXRLoader).FullName, buildTargetGroup))
                throw new BuildFailedException("Could not assign Unity OpenXR loader for the PICO integration candidate.");

            SetOpenXrFeature(buildTargetGroup, KHRSimpleControllerProfile.featureId, false,
                "The Khronos Simple Controller profile feature was not discovered.");
            SetOpenXrFeature(buildTargetGroup, Pico4ControllerProfileFeature.FeatureId, false,
                "The temporary project PICO4 interaction profile feature was not discovered.");
            SetOpenXrFeature(buildTargetGroup, "com.unity.openxr.feature.pico", true,
                "The PICO Integration OpenXR support feature was not discovered.");
            SetOpenXrFeature(buildTargetGroup, "com.unity.openxr.pico.features", true,
                "The PICO Integration OpenXR extension feature was not discovered.");
            SetOpenXrFeature(buildTargetGroup, "com.unity.openxr.feature.input.PICO4touch", true,
                "The PICO Integration PICO4 Touch Controller profile was not discovered.");
            EditorUtility.SetDirty(settings);
            EditorUtility.SetDirty(manager);
            EditorUtility.SetDirty(generalSettings);
            AssetDatabase.SaveAssets();
        }

        private static void EnsurePicoBuildSettings()
        {
            const string settingsKey = "Unity.XR.PXR.Settings";
            const string settingsTypeName = "Unity.XR.PXR.PXR_Settings";
            const string settingsPath = "Assets/XR/Settings/PXR_Settings.asset";
            Type settingsType = null;
            foreach (System.Reflection.Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type candidate = assembly.GetType(settingsTypeName, false);
                if (candidate == null) continue;
                if (settingsType != null && settingsType != candidate)
                    throw new BuildFailedException("Multiple PICO settings types are loaded; resolve the SDK conflict before building.");
                settingsType = candidate;
            }
            if (settingsType == null || !typeof(ScriptableObject).IsAssignableFrom(settingsType))
                throw new BuildFailedException("The installed PICO SDK settings type is unavailable; finish SDK compilation before building.");

            UnityEngine.Object picoSettings;
            EditorBuildSettings.TryGetConfigObject(settingsKey, out picoSettings);
            if (picoSettings != null && !settingsType.IsInstanceOfType(picoSettings))
                throw new BuildFailedException("The registered PICO build settings have an unexpected type.");
            if (picoSettings == null)
            {
                string[] settingsGuids = AssetDatabase.FindAssets("t:PXR_Settings", new[] { "Assets" });
                if (settingsGuids.Length > 1)
                    throw new BuildFailedException("Multiple PICO settings assets exist; choose the intended settings before building.");
                if (settingsGuids.Length == 1)
                {
                    string existingPath = AssetDatabase.GUIDToAssetPath(settingsGuids[0]);
                    picoSettings = AssetDatabase.LoadAssetAtPath(existingPath, settingsType);
                }
                else
                {
                    EnsureAssetFolder("Assets/XR/Settings");
                    if (AssetDatabase.LoadMainAssetAtPath(settingsPath) != null || File.Exists(settingsPath))
                        throw new BuildFailedException("The PICO settings asset path is occupied by an unexpected asset.");
                    picoSettings = ScriptableObject.CreateInstance(settingsType);
                    AssetDatabase.CreateAsset(picoSettings, settingsPath);
                }
                if (picoSettings == null || !settingsType.IsInstanceOfType(picoSettings))
                    throw new BuildFailedException("Could not load or create the PICO settings asset.");
                EditorBuildSettings.AddConfigObject(settingsKey, picoSettings, true);
            }

            EditorUtility.SetDirty(picoSettings);
            AssetDatabase.SaveAssets();
            UnityEngine.Object registeredSettings;
            if (!EditorBuildSettings.TryGetConfigObject(settingsKey, out registeredSettings) ||
                registeredSettings != picoSettings || !settingsType.IsInstanceOfType(registeredSettings) ||
                !AssetDatabase.GetAssetPath(registeredSettings).StartsWith("Assets/", StringComparison.Ordinal))
                throw new BuildFailedException("The PICO build settings registration could not be verified.");
            Debug.Log("JIANGNAN_PICO_SETTINGS_REGISTERED " + AssetDatabase.GetAssetPath(registeredSettings));
        }

        private static void SetOpenXrFeature(BuildTargetGroup buildTargetGroup, string featureId, bool enabled, string missingMessage)
        {
            OpenXRFeature feature = FeatureHelpers.GetFeatureWithIdForBuildTarget(buildTargetGroup, featureId);
            if (feature == null) throw new BuildFailedException(missingMessage);
            feature.enabled = enabled;
            EditorUtility.SetDirty(feature);
        }

        private static void CreatePicoGardenRoomScene(string scenePath)
        {
            EnsureAssetFolder("Assets/_Project/Scenes");
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientLight = new Color(0.38f, 0.39f, 0.4f);

            GameObject origin = new GameObject("PICO XR Origin · tracking remains unit scale");
            origin.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);

            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.transform.SetParent(origin.transform, false);
            cameraObject.transform.localPosition = new Vector3(0f, 1.65f, 0f);
            cameraObject.transform.localRotation = Quaternion.identity;
            cameraObject.tag = "MainCamera";
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.12f, 0.17f, 0.22f);
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 80f;
            camera.stereoTargetEye = StereoTargetEyeMask.Both;
            origin.AddComponent<XrHeadPoseDriver>().Configure(camera.transform);
            origin.AddComponent<XrRuntimeProbe>().Configure(camera, 12, true);

            GameObject yardRootObject = new GameObject("PICO Garden Meter Space · miniature root only");
            yardRootObject.transform.SetPositionAndRotation(origin.transform.TransformPoint(new Vector3(0f, 0.72f, 0.9f)),
                origin.transform.rotation);
            yardRootObject.transform.localScale = Vector3.one * GardenSpaceMapper.MiniatureScale;

            GameObject primitiveSource = GameObject.CreatePrimitive(PrimitiveType.Cube);
            primitiveSource.name = "Shared presentation primitive source";
            primitiveSource.hideFlags = HideFlags.HideAndDontSave;
            primitiveSource.SetActive(false);
            MeshFilter meshFilter = primitiveSource.GetComponent<MeshFilter>();
            MeshRenderer meshRenderer = primitiveSource.GetComponent<MeshRenderer>();
            Collider sourceCollider = primitiveSource.GetComponent<Collider>();
            if (sourceCollider != null) UnityEngine.Object.DestroyImmediate(sourceCollider);

            GrayboxRoomAdapter adapter = origin.AddComponent<GrayboxRoomAdapter>();
            PicoGardenRoomView gardenView = origin.AddComponent<PicoGardenRoomView>();
            SerializedObject serializedView = new SerializedObject(gardenView);
            serializedView.FindProperty("adapter").objectReferenceValue = adapter;
            serializedView.FindProperty("trackingCamera").objectReferenceValue = camera;
            serializedView.FindProperty("xrOrigin").objectReferenceValue = origin.transform;
            serializedView.FindProperty("yardRoot").objectReferenceValue = yardRootObject.transform;
            serializedView.FindProperty("sharedCubeMesh").objectReferenceValue = meshFilter.sharedMesh;
            serializedView.FindProperty("sharedCubeMaterial").objectReferenceValue = meshRenderer.sharedMaterial;
            serializedView.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(gardenView);
            UnityEngine.Object.DestroyImmediate(primitiveSource);

            GameObject lightObject = new GameObject("PICO Garden Light");
            lightObject.transform.SetParent(origin.transform, false);
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1f;
            light.shadows = LightShadows.None;

            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene, scenePath))
                throw new BuildFailedException("Could not save the PICO garden room scene in the Unity project.");
        }

        private static void CreateOpenXrProbeScene(string scenePath)
        {
            EnsureAssetFolder("Assets/_Project/Scenes");
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObject rig = new GameObject("OpenXR Probe Origin · 1:1 tracking space");

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Meter-scale ground";
            ground.transform.SetParent(rig.transform, false);
            ground.transform.localScale = new Vector3(1.2f, 1f, 1.2f);

            GameObject target = GameObject.CreatePrimitive(PrimitiveType.Cube);
            target.name = "OpenXR smoke target";
            target.transform.SetParent(rig.transform, false);
            target.transform.localPosition = new Vector3(0f, 1.25f, 3f);
            target.transform.localScale = Vector3.one * 0.35f;

            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.transform.SetParent(rig.transform, false);
            cameraObject.transform.localPosition = new Vector3(0f, 1.6f, 0f);
            cameraObject.transform.localRotation = Quaternion.identity;
            cameraObject.tag = "MainCamera";
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.12f, 0.17f, 0.22f);
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 80f;
            camera.stereoTargetEye = StereoTargetEyeMask.Both;
            rig.AddComponent<XrHeadPoseDriver>().Configure(camera.transform);
            rig.AddComponent<XrRuntimeProbe>().Configure(camera);

            GameObject lightObject = new GameObject("OpenXR Probe Light");
            lightObject.transform.SetParent(rig.transform, false);
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1f;
            light.shadows = LightShadows.None;
            RenderSettings.ambientLight = new Color(0.4f, 0.4f, 0.4f);

            if (!EditorSceneManager.SaveScene(scene, scenePath))
                throw new BuildFailedException("Could not save the OpenXR probe scene in the Unity project.");
        }

        private static void EnsureAssetFolder(string folderPath)
        {
            string[] components = folderPath.Split('/');
            string current = components[0];
            for (int index = 1; index < components.Length; index++)
            {
                string next = current + "/" + components[index];
                if (!AssetDatabase.IsValidFolder(next)) AssetDatabase.CreateFolder(current, components[index]);
                current = next;
            }
        }

        private static int GetActiveInputHandler()
        {
            PlayerSettings playerSettings = Resources.FindObjectsOfTypeAll<PlayerSettings>()[0];
            SerializedObject serializedSettings = new SerializedObject(playerSettings);
            SerializedProperty inputHandler = serializedSettings.FindProperty("activeInputHandler");
            if (inputHandler == null) throw new BuildFailedException("The Player Settings input handler property was not found.");
            return inputHandler.intValue;
        }

        private static void SetActiveInputHandler(int value)
        {
            PlayerSettings[] playerSettingsAssets = Resources.FindObjectsOfTypeAll<PlayerSettings>();
            if (playerSettingsAssets.Length == 0) throw new BuildFailedException("The Player Settings asset is not loaded.");
            SerializedObject serializedSettings = new SerializedObject(playerSettingsAssets[0]);
            SerializedProperty inputHandler = serializedSettings.FindProperty("activeInputHandler");
            if (inputHandler == null) throw new BuildFailedException("The Player Settings input handler property was not found.");
            inputHandler.intValue = value;
            serializedSettings.ApplyModifiedProperties();
        }

        private static void CreateGrayboxScene()
        {
            GameObject root = new GameObject("Jiangnan M1 Graybox");

            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.SetParent(root.transform);
            ground.transform.localScale = new Vector3(1.2f, 1f, 1.2f);

            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.name = "Editable Cube";
            cube.transform.SetParent(root.transform);
            cube.transform.position = new Vector3(0f, 0.5f, 0f);

            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.transform.SetParent(root.transform);
            cameraObject.tag = "MainCamera";
            cameraObject.transform.position = new Vector3(0f, 10f, -12f);
            cameraObject.transform.rotation = Quaternion.LookRotation(Vector3.zero - cameraObject.transform.position);
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.18f, 0.22f, 0.27f);
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 100f;

            GameObject lightObject = new GameObject("Directional Light");
            lightObject.transform.SetParent(root.transform);
            lightObject.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            light.shadows = LightShadows.None;
            RenderSettings.ambientLight = new Color(0.45f, 0.45f, 0.45f);

            GrayboxBootstrap graybox = root.AddComponent<GrayboxBootstrap>();
            graybox.Configure(cube.transform, camera);
        }

        private static void ConfigureWindowsWithoutXr()
        {
            FeatureHelpers.RefreshFeatures(BuildTargetGroup.Standalone);
            XRGeneralSettings settings = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Standalone);
            if (settings != null)
            {
                settings.InitManagerOnStart = false;
                if (settings.Manager != null)
                {
                    settings.Manager.TrySetLoaders(new System.Collections.Generic.List<XRLoader>());
                    EditorUtility.SetDirty(settings.Manager);
                }
                EditorUtility.SetDirty(settings);
            }
            AssetDatabase.SaveAssets();
        }
    }
}
