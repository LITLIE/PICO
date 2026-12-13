using System;
using System.Collections.Generic;
using System.IO;
using Jiangnan.Networking;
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
            CreateTexturedFixture();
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

        // Generated only in the isolated smoke clone. Never replace one of the team's catalog assets.
        private static void CreateTexturedFixture()
        {
            const string directory = "Assets/Resources/GardenPrefabs";
            if (!AssetDatabase.IsValidFolder(directory)) AssetDatabase.CreateFolder("Assets/Resources", "GardenPrefabs");
            string prefix = "Assets/Resources/" + RegisteredAssetPresentation.PrefabResourceKey(GardenPresentationAudit.FixtureId);
            string fallback = "Assets/Resources/" + RegisteredAssetPresentation.BakedResourceKey(GardenPresentationAudit.FixtureId) + ".asset";
            string cubePath = "Assets/Resources/" + RegisteredAssetPresentation.BakedResourceKey("builtin.graybox.cube") + ".asset";
            if (Directory.GetFiles(directory, Path.GetFileName(prefix) + "*").Length != 0 || File.Exists(fallback))
                throw new BuildFailedException("Reserved smoke fixture path already in use.");
            if (!AssetDatabase.CopyAsset(cubePath, fallback)) throw new BuildFailedException("Could not stage the competing baked mesh.");

            Texture2D texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear };
            texture.SetPixels(new[] { Color.red, Color.green, Color.green, Color.red });
            texture.Apply();
            AssetDatabase.CreateAsset(texture, prefix + "_uv.asset");
            Material unlit = new Material(Shader.Find("Unlit/Texture")) { mainTexture = texture };
            Material standard = new Material(Shader.Find("Standard")) { mainTexture = texture };
            AssetDatabase.CreateAsset(unlit, prefix + "_unlit.mat");
            AssetDatabase.CreateAsset(standard, prefix + "_standard.mat");

            GameObject model = new GameObject("Textured test model");
            try
            {
                model.transform.localScale = Vector3.one * 2f;
                model.AddComponent<Rigidbody>();
                GameObject left = GameObject.CreatePrimitive(PrimitiveType.Cube);
                left.transform.SetParent(model.transform, false);
                left.transform.localPosition = new Vector3(3f, -1f, 2f);
                left.GetComponent<MeshRenderer>().sharedMaterial = unlit;
                GameObject right = GameObject.CreatePrimitive(PrimitiveType.Cube);
                right.transform.SetParent(model.transform, false);
                right.transform.localPosition = new Vector3(4f, -1f, 2f);
                MeshFilter filter = right.GetComponent<MeshFilter>();
                Mesh split = UnityEngine.Object.Instantiate(filter.sharedMesh);
                int[] triangles = split.triangles;
                split.subMeshCount = 2;
                split.SetTriangles(triangles, 0, 18, 0);
                split.SetTriangles(triangles, 18, 18, 1);
                AssetDatabase.CreateAsset(split, prefix + "_mesh.asset");
                filter.sharedMesh = split;
                right.GetComponent<MeshRenderer>().sharedMaterials = new[] { unlit, standard };
                if (PrefabUtility.SaveAsPrefabAsset(model, prefix + ".prefab") == null)
                    throw new BuildFailedException("Could not save the textured presentation fixture.");
                left.SetActive(false);
                right.SetActive(false);
                if (PrefabUtility.SaveAsPrefabAsset(model, prefix + "_empty.prefab") == null)
                    throw new BuildFailedException("Could not save the empty presentation fixture.");
            }
            finally { UnityEngine.Object.DestroyImmediate(model); }
        }
    }
}
