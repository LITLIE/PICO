using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace Jiangnan.XR
{
    // Only reports real Unity callback stages. It does not change XR lifecycle or simulate tracking.
    public static class XrStartupDiagnostics
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void SubsystemsReady() { Record("subsystem_registration"); }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        private static void AssembliesReady() { Record("after_assemblies_loaded"); }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSplashScreen)]
        private static void BeforeSplash() { Record("before_splash_screen"); }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void BeforeScene() { Record("before_scene_load"); }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AfterScene()
        {
            Record("after_scene_load");
        }

        private static void Record(string stage)
        {
            if (Application.platform != RuntimePlatform.Android) return;
            Debug.Log("JIANGNAN_STARTUP_STAGE " + stage + " build=" + Application.buildGUID +
                " elapsed=" + Time.realtimeSinceStartupAsDouble.ToString("F3", System.Globalization.CultureInfo.InvariantCulture) +
                " splashFinished=" + SplashScreen.isFinished + " scenes=" + SceneManager.sceneCount);
        }
    }
}
