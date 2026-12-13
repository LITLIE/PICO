using System;
using UnityEngine;

namespace Jiangnan.Graybox
{
    public sealed class GrayboxBootstrap : MonoBehaviour
    {
        [SerializeField] private Transform cube;
        [SerializeField] private Camera sceneCamera;

        private static readonly Rect MenuBounds = new Rect(16f, 16f, 440f, 124f);
        private const float GroundHalfExtent = 6f;

        private Vector3 initialPosition;
        private Vector3 dragOffset;
        private bool dragging;
        private bool automatedSmoke;

        public Vector3 CubePosition => cube.position;
        public float CubeYaw => cube.eulerAngles.y;
        public float CubeScale => cube.localScale.x;

        public void Configure(Transform editableCube, Camera viewCamera)
        {
            cube = editableCube;
            sceneCamera = viewCamera;
        }

        private void Awake()
        {
            if (cube == null || sceneCamera == null)
            {
                Debug.LogError("The M1 graybox scene is missing its cube or camera reference.");
                enabled = false;
                return;
            }

            initialPosition = cube.position;
            Application.runInBackground = true;
            Application.targetFrameRate = 60;
        }

        private void Start()
        {
            if (Array.IndexOf(Environment.GetCommandLineArgs(), "--graybox-smoke") >= 0)
            {
                automatedSmoke = true;
                StartCoroutine(GrayboxSmokeTest.Run(this));
            }
        }

        private void Update()
        {
            if (automatedSmoke)
            {
                return;
            }

            if (Input.GetMouseButtonDown(0))
            {
                dragging = false;
                Vector3 pointerPosition = Input.mousePosition;
                Vector2 guiPointer = new Vector2(pointerPosition.x, Screen.height - pointerPosition.y);
                if (!MenuBounds.Contains(guiPointer))
                {
                    Ray ray = sceneCamera.ScreenPointToRay(pointerPosition);
                    if (Physics.Raycast(ray, out RaycastHit hit) && hit.transform == cube && TryGetGroundPoint(ray, out Vector3 groundPoint))
                    {
                        dragOffset = cube.position - groundPoint;
                        dragOffset.y = 0f;
                        dragging = true;
                    }
                }
            }

            if (Input.GetMouseButtonUp(0))
            {
                dragging = false;
            }

            if (dragging && Input.GetMouseButton(0))
            {
                Ray ray = sceneCamera.ScreenPointToRay(Input.mousePosition);
                if (TryGetGroundPoint(ray, out Vector3 groundPoint))
                {
                    MoveCubeTo(groundPoint + dragOffset);
                }
            }

            if (Input.GetKeyDown(KeyCode.Q))
            {
                RotateCubeBy(-15f);
            }

            if (Input.GetKeyDown(KeyCode.E))
            {
                RotateCubeBy(15f);
            }

            if (Input.GetKeyDown(KeyCode.Equals) || Input.GetKeyDown(KeyCode.KeypadPlus))
            {
                AdjustScale(0.1f);
            }

            if (Input.GetKeyDown(KeyCode.Minus) || Input.GetKeyDown(KeyCode.KeypadMinus))
            {
                AdjustScale(-0.1f);
            }
        }

        private void OnGUI()
        {
            if (cube == null)
            {
                return;
            }

            GUI.Box(MenuBounds, "Jiangnan M1 Graybox | Unity 2022.3");
            GUI.Label(new Rect(32f, 44f, 400f, 22f), "Drag cube: move   Q/E: rotate   +/-: uniform scale");
            GUI.Label(new Rect(32f, 68f, 300f, 22f), "Click the button to restore its starting pose.");

            if (GUI.Button(new Rect(32f, 90f, 168f, 24f), "Reset cube"))
            {
                ResetCube();
            }
        }

        public void AdjustScale(float amount)
        {
            RequireFinite(amount);
            float nextScale = Mathf.Clamp(cube.localScale.x + amount, 0.5f, 2f);
            cube.localScale = Vector3.one * nextScale;
            ConstrainToGround();
        }

        public void MoveCubeTo(Vector3 position)
        {
            RequireFinite(position.x);
            RequireFinite(position.y);
            RequireFinite(position.z);
            cube.position = position;
            ConstrainToGround();
        }

        public void RotateCubeBy(float degrees)
        {
            RequireFinite(degrees);
            cube.Rotate(Vector3.up, degrees % 360f, Space.World);
            ConstrainToGround();
        }

        public void ResetCube()
        {
            dragging = false;
            cube.position = initialPosition;
            cube.rotation = Quaternion.identity;
            cube.localScale = Vector3.one;
        }

        private static void RequireFinite(float value)
        {
            if (float.IsNaN(value) || float.IsInfinity(value))
            {
                throw new ArgumentException("Graybox transforms require finite values.");
            }
        }

        private void ConstrainToGround()
        {
            float yawRadians = cube.eulerAngles.y * Mathf.Deg2Rad;
            float horizontalExtent = cube.localScale.x * 0.5f * (Mathf.Abs(Mathf.Cos(yawRadians)) + Mathf.Abs(Mathf.Sin(yawRadians)));
            float positionLimit = GroundHalfExtent - horizontalExtent;
            cube.position = new Vector3(
                Mathf.Clamp(cube.position.x, -positionLimit, positionLimit),
                cube.localScale.y * 0.5f,
                Mathf.Clamp(cube.position.z, -positionLimit, positionLimit));
        }

        private static bool TryGetGroundPoint(Ray pointerRay, out Vector3 point)
        {
            Plane groundPlane = new Plane(Vector3.up, Vector3.zero);
            if (groundPlane.Raycast(pointerRay, out float distance))
            {
                point = pointerRay.GetPoint(distance);
                return true;
            }

            point = Vector3.zero;
            return false;
        }

        private void OnApplicationFocus(bool focused)
        {
            if (!focused)
            {
                dragging = false;
            }
        }

        private void OnDisable()
        {
            dragging = false;
        }
    }
}
