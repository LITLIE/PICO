using System;
using System.Collections.Generic;
using System.IO;
using Jiangnan.Validation;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Management;

namespace Jiangnan.Validation.Editor
{
    public static class XrViewSmokeBuild
    {
        public static void Build()
        {
            if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.StandaloneWindows64)
                throw new BuildFailedException("Start this isolated regression build with -buildTarget Win64.");
            string projectPath = Path.GetFullPath(Directory.GetParent(Application.dataPath).FullName);
            if (!projectPath.StartsWith(@"D:\VR_PICO\.agent_tmp\xr-view-smoke\", StringComparison.OrdinalIgnoreCase))
                throw new BuildFailedException("The XR view smoke builder may only run inside its isolated workspace clone.");
            string output = Path.GetFullPath(Environment.GetEnvironmentVariable("JIANGNAN_XR_VIEW_SMOKE_OUTPUT") ?? string.Empty);
            if (!output.StartsWith(@"D:\VR_PICO\Builds\Windows\XrViewSmoke\", StringComparison.OrdinalIgnoreCase) ||
                !output.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || File.Exists(output))
                throw new BuildFailedException("Select a new explicit D: regression Player output path.");
            if (File.Exists(Path.Combine(Application.dataPath, "Resources/PICOProjectSetting.asset")) ||
                File.Exists(Path.Combine(Application.dataPath, "Resources/PXR_PlatformSetting.asset")) ||
                File.Exists(Path.Combine(Application.dataPath, "Resources/PXR_ProjectSetting.asset")))
                throw new BuildFailedException("PICO SDK script-backed Resources settings remain in the smoke clone.");
            string manifest = File.ReadAllText(Path.Combine(projectPath, "Packages/manifest.json"));
            if (manifest.Contains("com.unity.xr.picoxr"))
                throw new BuildFailedException("The isolated Windows regression clone must not reference the PICO Integration SDK.");
            string packageLock = File.ReadAllText(Path.Combine(projectPath, "Packages/packages-lock.json"));
            if (packageLock.Contains("com.unity.xr.picoxr"))
                throw new BuildFailedException("The isolated Windows regression clone must not resolve the PICO Integration SDK package.");
            XRGeneralSettings settings = XRGeneralSettingsPerBuildTarget.XRGeneralSettingsForBuildTarget(BuildTargetGroup.Standalone);
            if (settings != null)
            {
                settings.InitManagerOnStart = false;
                if (settings.Manager != null)
                {
                    settings.Manager.TrySetLoaders(new List<XRLoader>());
                    EditorUtility.SetDirty(settings.Manager);
                }
                EditorUtility.SetDirty(settings);
            }
            PlayerSettings.SetScriptingDefineSymbolsForGroup(BuildTargetGroup.Standalone, string.Empty);
            PlayerSettings.SetScriptingBackend(BuildTargetGroup.Standalone, ScriptingImplementation.Mono2x);
            PlayerSettings.SetManagedStrippingLevel(BuildTargetGroup.Standalone, ManagedStrippingLevel.Disabled);
            PlayerSettings.productName = "Jiangnan M2 Room Graybox";
            PlayerSettings.runInBackground = true;
            PlayerSettings.fullScreenMode = FullScreenMode.Windowed;
            PlayerSettings.defaultScreenWidth = 1280;
            PlayerSettings.defaultScreenHeight = 800;
            string scenePath = "Assets/_Project/Scenes/XrViewSyntheticSmoke.unity";
            Directory.CreateDirectory(Path.Combine(Application.dataPath, "_Project/Scenes"));
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            GameObject regressionRoot = new GameObject("XR View Synthetic Runtime Regression");
            regressionRoot.AddComponent<GardenPresentationAudit>();
            regressionRoot.AddComponent<XrViewPlayModeSmoke>();
            Jiangnan.Editor.BuildAutomation.BakeGardenPresentation();
            if (!EditorSceneManager.SaveScene(scene, scenePath)) throw new BuildFailedException("Could not save the isolated regression scene.");
            AssetDatabase.SaveAssets();
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = new[] { scenePath },
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            });
            if (report.summary.result != BuildResult.Succeeded) throw new BuildFailedException("XR view regression Player build failed: " + report.summary.result);
            Debug.Log("JIANGNAN_XR_VIEW_BUILD PASSED " + report.summary.guid + " " + output);
        }
    }
}
