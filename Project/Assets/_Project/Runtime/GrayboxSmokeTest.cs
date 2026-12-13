using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace Jiangnan.Graybox
{
    public static class GrayboxSmokeTest
    {
        private const string OutputRoot = @"D:\VR_PICO\Documents\TestEvidence\M1-PlayerScripted";

        public static IEnumerator Run(GrayboxBootstrap graybox)
        {
            string runId = DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ");
            string directory = Path.Combine(OutputRoot, runId);
            SmokeReport report = new SmokeReport
            {
                kind = "Windows Player scripted logic and offscreen camera rendering; not visible-window UI, OS input, XR, or performance verification",
                timestampUtc = DateTime.UtcNow.ToString("o"),
                unityVersion = Application.unityVersion,
                graphicsDevice = SystemInfo.graphicsDeviceName,
                graphicsApi = SystemInfo.graphicsDeviceType.ToString(),
                buildGuid = Application.buildGUID,
                status = "FAILED"
            };

            try
            {
                Directory.CreateDirectory(directory);
                graybox.ResetCube();
                Check(Vector3.Distance(graybox.CubePosition, new Vector3(0f, 0.5f, 0f)) < 0.001f, "initial pose", report);
                graybox.MoveCubeTo(new Vector3(2f, 0f, -1f));
                Check(Vector3.Distance(graybox.CubePosition, new Vector3(2f, 0.5f, -1f)) < 0.001f, "floor move", report);
                graybox.RotateCubeBy(45f);
                Check(Mathf.Abs(graybox.CubeYaw - 45f) < 0.001f, "yaw rotation", report);
                graybox.AdjustScale(100f);
                Check(Mathf.Abs(graybox.CubeScale - 2f) < 0.001f && Mathf.Abs(graybox.CubePosition.y - 1f) < 0.001f, "upper scale and floor contact", report);
                graybox.MoveCubeTo(new Vector3(100f, 0f, 100f));
                float footprint = Mathf.Sqrt(2f);
                Check(graybox.CubePosition.x + footprint <= 6.001f && graybox.CubePosition.z + footprint <= 6.001f, "rotated complete footprint constraint", report);
                graybox.AdjustScale(-100f);
                Check(Mathf.Abs(graybox.CubeScale - 0.5f) < 0.001f && Mathf.Abs(graybox.CubePosition.y - 0.25f) < 0.001f, "lower scale and floor contact", report);
                graybox.ResetCube();
                Check(Vector3.Distance(graybox.CubePosition, new Vector3(0f, 0.5f, 0f)) < 0.001f &&
                    Mathf.Abs(graybox.CubeYaw) < 0.001f && Mathf.Abs(graybox.CubeScale - 1f) < 0.001f, "reset", report);
                report.status = "PASSED";
            }
            catch (Exception exception)
            {
                report.error = exception.ToString();
            }

            yield return null;
            yield return new WaitForEndOfFrame();

            Texture2D screenshot = null;
            RenderTexture renderTarget = null;
            RenderTexture previousActive = RenderTexture.active;
            Camera camera = Camera.main;
            RenderTexture previousTarget = camera == null ? null : camera.targetTexture;
            try
            {
                if (camera == null)
                {
                    throw new InvalidOperationException("The graybox camera is missing.");
                }

                renderTarget = new RenderTexture(1280, 800, 24);
                renderTarget.Create();
                camera.targetTexture = renderTarget;
                camera.Render();
                RenderTexture.active = renderTarget;
                screenshot = new Texture2D(1280, 800, TextureFormat.RGB24, false);
                screenshot.ReadPixels(new Rect(0f, 0f, 1280f, 800f), 0, 0);
                screenshot.Apply();
                Color32[] pixels = screenshot.GetPixels32();
                int darkest = 765;
                int brightest = 0;
                for (int index = 0; index < pixels.Length; index += 31)
                {
                    int brightness = pixels[index].r + pixels[index].g + pixels[index].b;
                    darkest = Math.Min(darkest, brightness);
                    brightest = Math.Max(brightest, brightness);
                }

                Check(brightest - darkest > 30, "offscreen camera has nonuniform rendered scene pixels", report);
                string imagePath = Path.Combine(directory, "OffscreenCamera.png");
                File.WriteAllBytes(imagePath, screenshot.EncodeToPNG());
                report.renderedFrame = imagePath;
                report.width = screenshot.width;
                report.height = screenshot.height;
                File.WriteAllText(Path.Combine(directory, "Result.json"), JsonUtility.ToJson(report, true));
                Debug.Log("JIANGNAN_GRAYBOX_SMOKE " + report.status + " " + directory);
            }
            catch (Exception exception)
            {
                report.status = "FAILED";
                report.error = exception.ToString();
                File.WriteAllText(Path.Combine(directory, "Result.json"), JsonUtility.ToJson(report, true));
                Debug.LogError(report.error);
            }
            finally
            {
                if (camera != null)
                {
                    camera.targetTexture = previousTarget;
                }

                RenderTexture.active = previousActive;
                if (screenshot != null)
                {
                    UnityEngine.Object.Destroy(screenshot);
                }

                if (renderTarget != null)
                {
                    renderTarget.Release();
                    UnityEngine.Object.Destroy(renderTarget);
                }
            }

            Application.Quit(report.status == "PASSED" ? 0 : 1);
        }

        private static void Check(bool condition, string label, SmokeReport report)
        {
            if (!condition)
            {
                throw new InvalidOperationException("Scripted graybox check failed: " + label);
            }

            report.checks.Add(label);
        }

        [Serializable]
        private sealed class SmokeReport
        {
            public string kind;
            public string timestampUtc;
            public string unityVersion;
            public string graphicsDevice;
            public string graphicsApi;
            public string buildGuid;
            public string status;
            public string error;
            public string renderedFrame;
            public string visibleWindowAndKeyboard = "NOT_EXECUTED";
            public int width;
            public int height;
            public List<string> checks = new List<string>();
        }
    }
}
