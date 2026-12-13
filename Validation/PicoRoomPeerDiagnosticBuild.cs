#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using Jiangnan.Networking;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Management;

namespace Jiangnan.Validation
{
    public static class PicoRoomPeerDiagnosticBuild
    {
        private const string DiagnosticIdentifier = "com.jiangnan.zhichijiangnan.roomdiag";
        private const string DiagnosticScenePath = "Assets/_Project/Scenes/PicoRoomPeerDiagnostic.unity";
        private const string DiagnosticTypeName = "Jiangnan.Validation.PicoRoomPeerDiagnostic";

        public static void Build()
        {
            Debug.Log("JIANGNAN_PEER_DIAG_BUILD BEGIN");
            bool previousAppBundle = EditorUserBuildSettings.buildAppBundle;
            bool previousInternetPermission = PlayerSettings.Android.forceInternetPermission;
            bool previousCustomKeystore = PlayerSettings.Android.useCustomKeystore;
            AndroidArchitecture previousArchitecture = PlayerSettings.Android.targetArchitectures;
            ScriptingImplementation previousBackend = PlayerSettings.GetScriptingBackend(BuildTargetGroup.Android);
            string previousIdentifier = PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android);
            string previousProductName = PlayerSettings.productName;
            string previousBundleVersion = PlayerSettings.bundleVersion;
            int previousVersionCode = PlayerSettings.Android.bundleVersionCode;
            XRBuildState xrState = null;

            try
            {
                if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
                    throw new InvalidOperationException("The isolated diagnostic build must start with the Android target.");

                string configuredOutput = Environment.GetEnvironmentVariable("JIANGNAN_ROOM_DIAG_APK_OUTPUT");
                if (string.IsNullOrWhiteSpace(configuredOutput))
                    throw new InvalidOperationException("The runner must supply JIANGNAN_ROOM_DIAG_APK_OUTPUT.");
                string outputPath = Path.GetFullPath(configuredOutput);
                string workspacePrefix = @"D:\VR_PICO\Builds\PICO\Diagnostics\";
                if (!outputPath.StartsWith(workspacePrefix, StringComparison.OrdinalIgnoreCase) ||
                    !outputPath.EndsWith(".apk", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("The diagnostic APK output must be a unique file under D:\\VR_PICO\\Builds\\PICO\\Diagnostics.");
                if (File.Exists(outputPath)) throw new IOException("Refusing to overwrite a diagnostic APK: " + outputPath);

                Debug.Log("JIANGNAN_PEER_DIAG_BUILD PROGRESS CONFIGURE_X86_64_IL2CPP");
                DisableAndroidXr(out xrState);
                string defineSymbols = PlayerSettings.GetScriptingDefineSymbols(NamedBuildTarget.Android);
                List<string> symbols = new List<string>(defineSymbols.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
                symbols.RemoveAll(symbol => symbol == "PICO_OPENXR_SDK");
                PlayerSettings.SetScriptingDefineSymbols(NamedBuildTarget.Android, string.Join(";", symbols));
                AssetDatabase.SaveAssets();
                PlayerSettings.Android.targetArchitectures = AndroidArchitecture.X86_64;
                PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, ScriptingImplementation.IL2CPP);
                PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, DiagnosticIdentifier);
                PlayerSettings.productName = "Jiangnan Room Peer Diagnostic";
                PlayerSettings.bundleVersion = "0.1.0-diagnostic";
                string versionCodeText = Environment.GetEnvironmentVariable("JIANGNAN_ROOM_DIAG_VERSION_CODE");
                int versionCode = 1;
                if (!string.IsNullOrWhiteSpace(versionCodeText) &&
                    (!int.TryParse(versionCodeText, out versionCode) || versionCode < 1))
                    throw new InvalidOperationException("The runner supplied an invalid diagnostic version code.");
                PlayerSettings.Android.bundleVersionCode = versionCode;
                PlayerSettings.Android.forceInternetPermission = true;
                PlayerSettings.Android.useCustomKeystore = false;
                EditorUserBuildSettings.buildAppBundle = false;

                Debug.Log("JIANGNAN_PEER_DIAG_BUILD PROGRESS CREATE_VISIBLE_SCENE");
                string scenePath = CreateDiagnosticScene();
                EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(scenePath, true) };
                AssetDatabase.SaveAssets();

                Debug.Log("JIANGNAN_PEER_DIAG_BUILD PROGRESS BUILD_PIPELINE");
                BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = new[] { scenePath },
                    locationPathName = outputPath,
                    target = BuildTarget.Android,
                    options = BuildOptions.Development | BuildOptions.AllowDebugging
                });
                if (report.summary.result != BuildResult.Succeeded)
                    throw new InvalidOperationException("Unity BuildPipeline failed: " + report.summary.result + ". " + report.summary.totalErrors + " errors.");
                if (!File.Exists(outputPath)) throw new FileNotFoundException("Unity reported success but the diagnostic APK is missing.", outputPath);

                string buildGuid = report.summary.guid.ToString();
                if (string.IsNullOrWhiteSpace(buildGuid)) throw new InvalidOperationException("Unity did not provide the diagnostic APK build GUID.");
                Debug.Log("JIANGNAN_PEER_DIAG_BUILD RESULT status=PASSED buildGuid=" + buildGuid +
                    " apk=" + outputPath + " package=" + DiagnosticIdentifier + " architecture=x86_64 backend=IL2CPP");
            }
            catch (Exception exception)
            {
                Debug.LogError("JIANGNAN_PEER_DIAG_BUILD RESULT status=FAILED error=" + exception.GetType().Name + ": " + exception.Message);
                throw;
            }
            finally
            {
                if (xrState != null) xrState.Restore();
                EditorUserBuildSettings.buildAppBundle = previousAppBundle;
                PlayerSettings.Android.forceInternetPermission = previousInternetPermission;
                PlayerSettings.Android.useCustomKeystore = previousCustomKeystore;
                PlayerSettings.productName = previousProductName;
                PlayerSettings.bundleVersion = previousBundleVersion;
                PlayerSettings.Android.bundleVersionCode = previousVersionCode;
                PlayerSettings.SetApplicationIdentifier(BuildTargetGroup.Android, previousIdentifier);
                PlayerSettings.SetScriptingBackend(BuildTargetGroup.Android, previousBackend);
                PlayerSettings.Android.targetArchitectures = previousArchitecture;
                AssetDatabase.SaveAssets();
            }
        }

        private static void DisableAndroidXr(out XRBuildState state)
        {
            state = null;
            string[] guids = AssetDatabase.FindAssets("t:XRGeneralSettingsPerBuildTarget");
            foreach (string guid in guids)
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                XRGeneralSettingsPerBuildTarget perTarget = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(assetPath);
                XRGeneralSettings generalSettings = perTarget == null ? null : perTarget.SettingsForBuildTarget(BuildTargetGroup.Android);
                XRManagerSettings manager = generalSettings == null ? null : generalSettings.Manager;
                if (generalSettings == null || manager == null) continue;
                state = new XRBuildState(generalSettings, manager);
                generalSettings.InitManagerOnStart = false;
                manager.automaticLoading = false;
                manager.automaticRunning = false;
                if (!manager.TrySetLoaders(new List<XRLoader>()))
                    throw new InvalidOperationException("Could not disable Android XR loaders for the non-XR peer diagnostic.");
                EditorUtility.SetDirty(generalSettings);
                EditorUtility.SetDirty(manager);
                Debug.Log("JIANGNAN_PEER_DIAG_BUILD PROGRESS XR_DISABLED");
                return;
            }
        }

        private static string CreateDiagnosticScene()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RenderSettings.ambientLight = new Color(0.52f, 0.56f, 0.62f);

            GameObject cameraObject = new GameObject("Main Camera");
            cameraObject.tag = "MainCamera";
            cameraObject.transform.position = new Vector3(0f, 3.0f, -8.5f);
            cameraObject.transform.rotation = Quaternion.LookRotation(new Vector3(0f, 1.1f, 0.3f) - cameraObject.transform.position);
            Camera camera = cameraObject.AddComponent<Camera>();
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = new Color(0.08f, 0.12f, 0.19f);
            camera.nearClipPlane = 0.05f;
            camera.farClipPlane = 80f;
            camera.fieldOfView = 58f;

            GameObject lightObject = new GameObject("Diagnostic Directional Light");
            Light light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.2f;
            lightObject.transform.rotation = Quaternion.Euler(48f, -32f, 0f);

            GameObject floor = GameObject.CreatePrimitive(PrimitiveType.Plane);
            floor.name = "Visible Peer Diagnostic Floor";
            floor.transform.localScale = new Vector3(1.6f, 1f, 1.6f);
            for (int index = 0; index < 3; index++)
            {
                GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
                marker.name = "Room Revision Marker " + index;
                marker.transform.position = new Vector3((index - 1) * 1.35f, 0.45f, 0.35f);
                marker.transform.localScale = new Vector3(0.8f, 0.9f, 0.8f);
            }

            GameObject instructions = new GameObject("Peer Diagnostic Instructions");
            instructions.transform.position = new Vector3(0f, 2.25f, 0.8f);
            instructions.transform.rotation = Quaternion.LookRotation(cameraObject.transform.position - instructions.transform.position);
            TextMesh text = instructions.AddComponent<TextMesh>();
            text.text = "JIANGNAN ROOM PEER DIAGNOSTIC\nConnects to PC 127.0.0.1:47886\nDevelopment build · no XR · x86_64\nKeep this app in foreground";
            text.fontSize = 52;
            text.characterSize = 0.075f;
            text.anchor = TextAnchor.MiddleCenter;
            text.alignment = TextAlignment.Center;
            text.color = Color.white;

            GameObject adapterObject = new GameObject("Production Room Adapter and Peer Diagnostic");
            adapterObject.AddComponent<GrayboxRoomAdapter>();
            Type diagnosticType = typeof(PicoRoomPeerDiagnostic);
            if (diagnosticType == null || !typeof(MonoBehaviour).IsAssignableFrom(diagnosticType))
                throw new InvalidOperationException(DiagnosticTypeName + " must be a Unity MonoBehaviour in the isolated build project.");
            adapterObject.AddComponent(diagnosticType);

            string directory = Path.GetDirectoryName(DiagnosticScenePath);
            if (!AssetDatabase.IsValidFolder(directory)) Directory.CreateDirectory(directory);
            if (!EditorSceneManager.SaveScene(scene, DiagnosticScenePath))
                throw new IOException("Could not save the isolated peer diagnostic scene.");
            AssetDatabase.Refresh();
            return DiagnosticScenePath;
        }

        private sealed class XRBuildState
        {
            private readonly XRGeneralSettings generalSettings;
            private readonly XRManagerSettings manager;
            private readonly bool initializeOnStart;
            private readonly bool automaticLoading;
            private readonly bool automaticRunning;
            private readonly List<XRLoader> loaders;

            public XRBuildState(XRGeneralSettings settings, XRManagerSettings managerSettings)
            {
                generalSettings = settings;
                manager = managerSettings;
                initializeOnStart = settings.InitManagerOnStart;
                automaticLoading = managerSettings.automaticLoading;
                automaticRunning = managerSettings.automaticRunning;
                loaders = new List<XRLoader>(managerSettings.activeLoaders);
            }

            public void Restore()
            {
                generalSettings.InitManagerOnStart = initializeOnStart;
                manager.automaticLoading = automaticLoading;
                manager.automaticRunning = automaticRunning;
                manager.TrySetLoaders(loaders);
                EditorUtility.SetDirty(generalSettings);
                EditorUtility.SetDirty(manager);
            }
        }
    }
}
#endif
