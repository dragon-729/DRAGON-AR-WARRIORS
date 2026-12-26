using System.Collections;
using System.Collections.Generic;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.XR;
using UnityEngine.XR.ARFoundation;
using UnityEngine.XR.ARSubsystems;
using UnityEngine.UI;
#if UNITY_ANDROID
using UnityEngine.Android;
#endif

namespace DAW.Game
{
    /// <summary>
    /// Builds the AR Foundation rig and owns placement, tracking state, light estimation and occlusion.
    /// The arena is a child of an AR anchor, so fighters stay put while the player walks around.
    /// </summary>
    public class ARStage : MonoBehaviour
    {
        public Camera Camera { get; private set; }
        public Transform Arena { get; private set; }     // arena space; its scale is the chosen fighter size
        public Transform Content { get; private set; }   // child of Arena, shaken on heavy hits
        public bool Placed { get; private set; }
        public bool Unsupported => false;           // every phone can play now
        /// <summary>No ARCore: camera picture + motion sensor, arena on a virtual floor.</summary>
        public bool GyroMode { get; private set; }
        public string StatusKey { get; private set; } = "st_camera";
        public bool HasReticle { get; private set; }
        /// <summary>Align to the printed marker instead of a tapped floor point (friend mode).</summary>
        public bool UseMarker { get; set; }
        /// <summary>True while the player is choosing where the arena goes (shows the floor ring).</summary>
        public bool Aiming { get; set; }
        public float ArenaRadius { get; set; } = DAW.Core.Rules.ArenaRadius;

        ARSession session;
        ARRaycastManager raycaster;
        Light sun;
        Transform reticle;
        Pose reticlePose;
        GameObject anchorObject;
        readonly List<ARRaycastHit> hits = new List<ARRaycastHit>();
        float shake;
        AROcclusionManager occlusion;
        ARTrackedImageManager images;
        bool markerRequested;

        public void Build(Light directional, Material ringMaterial)
        {
            sun = directional;

            var sessionObject = new GameObject("AR Session");
            sessionObject.SetActive(false);
            session = sessionObject.AddComponent<ARSession>();
            session.attemptUpdate = false;
            sessionObject.AddComponent<ARInputManager>();

            var originObject = new GameObject("XR Origin");
            originObject.SetActive(false);
            var origin = originObject.AddComponent<XROrigin>();
            raycaster = originObject.AddComponent<ARRaycastManager>();
            var planes = originObject.AddComponent<ARPlaneManager>();
            planes.requestedDetectionMode = PlaneDetectionMode.Horizontal;
            originObject.AddComponent<ARAnchorManager>();
            images = originObject.AddComponent<ARTrackedImageManager>();
            images.enabled = false;          // switched on only when marker alignment is chosen

            var offset = new GameObject("Camera Offset");
            offset.transform.SetParent(originObject.transform, false);
            var cameraObject = new GameObject("AR Camera") { tag = "MainCamera" };
            cameraObject.transform.SetParent(offset.transform, false);
            Camera = cameraObject.AddComponent<Camera>();
            Camera.clearFlags = CameraClearFlags.SolidColor;
            Camera.backgroundColor = Color.black;
            Camera.nearClipPlane = 0.05f;
            Camera.farClipPlane = 60f;
            cameraObject.AddComponent<AudioListener>();

            var driver = cameraObject.AddComponent<TrackedPoseDriver>();
            driver.positionInput = new InputActionProperty(new InputAction("position", binding: "<HandheldARInputDevice>/devicePosition", expectedControlType: "Vector3"));
            driver.rotationInput = new InputActionProperty(new InputAction("rotation", binding: "<HandheldARInputDevice>/deviceRotation", expectedControlType: "Quaternion"));
            driver.ignoreTrackingState = true;

            var cameraManager = cameraObject.AddComponent<ARCameraManager>();
            cameraManager.requestedLightEstimation = LightEstimation.AmbientIntensity | LightEstimation.AmbientColor;
            cameraManager.frameReceived += OnFrame;
            cameraObject.AddComponent<ARCameraBackground>();
            occlusion = cameraObject.AddComponent<AROcclusionManager>();
            ApplyOcclusion();

            origin.Camera = Camera;
            origin.CameraFloorOffsetObject = offset;

            Arena = new GameObject("Arena").transform;
            Content = new GameObject("Content").transform;
            Content.SetParent(Arena, false);
            Arena.gameObject.SetActive(false);

            reticle = Ring("Reticle", 0.18f, 0.012f, ringMaterial, new Color(0.3f, 0.9f, 1f, 0.9f)).transform;
            reticle.gameObject.SetActive(false);

            StartCoroutine(StartAR(originObject, sessionObject));
        }

        IEnumerator StartAR(GameObject originObject, GameObject sessionObject)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!Permission.HasUserAuthorizedPermission(Permission.Camera))
            {
                StatusKey = "st_permission";
                Permission.RequestUserPermission(Permission.Camera);
                while (!Permission.HasUserAuthorizedPermission(Permission.Camera))
                    yield return new WaitForSeconds(0.3f);
            }
#endif
            originObject.SetActive(true);
#if UNITY_EDITOR
            Camera.transform.SetPositionAndRotation(new Vector3(0, 1.4f, -2f), Quaternion.Euler(22, 0, 0));
            yield break;
#else
            StatusKey = "st_checking";
            yield return ARSession.CheckAvailability();
            if (ARSession.state == ARSessionState.NeedsInstall)
            {
                StatusKey = "st_installing";
                yield return ARSession.Install();
            }
            if (ARSession.state < ARSessionState.Ready)   // unsupported, or ARCore install refused/failed
            {
                StartGyroMode();
                yield break;
            }
            sessionObject.SetActive(true);
#endif
        }

        // ---------------------------------------------------------------- gyro fallback

        const float EyeHeight = 1.4f;
        WebCamTexture webcam;
        RawImage feed;
        AttitudeSensor gyro;

        void StartGyroMode()
        {
            GyroMode = true;
            Camera.GetComponent<TrackedPoseDriver>().enabled = false;
            Camera.GetComponent<ARCameraBackground>().enabled = false;
            Camera.GetComponent<ARCameraManager>().enabled = false;
            occlusion.enabled = false;
            Camera.fieldOfView = 50f;
            Camera.transform.SetPositionAndRotation(new Vector3(0, EyeHeight, 0), Quaternion.Euler(30, 0, 0));

            gyro = AttitudeSensor.current;       // null on phones without a gyroscope: the view stays fixed
            if (gyro != null) InputSystem.EnableDevice(gyro);

            foreach (var device in WebCamTexture.devices)
            {
                if (device.isFrontFacing) continue;
                webcam = new WebCamTexture(device.name, 1280, 720, 30);
                break;
            }
            if (webcam == null) return;

            var canvas = new GameObject("Camera Feed").AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceCamera;
            canvas.worldCamera = Camera;
            canvas.planeDistance = 50f;          // behind the fighters
            canvas.sortingOrder = -100;
            feed = new GameObject("Picture").AddComponent<RawImage>();
            feed.transform.SetParent(canvas.transform, false);
            feed.texture = webcam;
            feed.raycastTarget = false;
            webcam.Play();
        }

        void UpdateGyroMode()
        {
            var position = new Vector3(0, EyeHeight, 0);
            var rotation = Quaternion.Euler(30, 0, 0);
            if (gyro != null && gyro.lastUpdateTime > 0)
            {
                var a = gyro.attitude.ReadValue();
                rotation = Quaternion.Euler(90, 0, 0) * new Quaternion(a.x, a.y, -a.z, -a.w);
            }
            Camera.transform.SetPositionAndRotation(position, rotation);

            if (feed == null || webcam.width < 100) return;   // first frame not here yet
            int angle = webcam.videoRotationAngle;
            var screen = ((RectTransform)feed.canvas.transform).rect.size;
            float w = webcam.width, h = webcam.height;
            bool sideways = angle % 180 != 0;
            float fill = Mathf.Max(screen.x / (sideways ? h : w), screen.y / (sideways ? w : h));
            feed.rectTransform.sizeDelta = new Vector2(w, h) * fill;
            feed.rectTransform.localEulerAngles = new Vector3(0, 0, -angle);
            feed.uvRect = webcam.videoVerticallyMirrored ? new Rect(0, 1, 1, -1) : new Rect(0, 0, 1, 1);
        }

        void OnFrame(ARCameraFrameEventArgs args)
        {
            var light = args.lightEstimation;
            if (sun == null) return;
            if (light.averageBrightness.HasValue)
            {
                float b = light.averageBrightness.Value;
                sun.intensity = Mathf.Clamp(b * 2.2f, 0.35f, 1.6f);
                RenderSettings.ambientLight = Color.white * Mathf.Clamp(b * 1.4f, 0.25f, 0.8f);
            }
            if (light.colorCorrection.HasValue)
            {
                var c = light.colorCorrection.Value;
                float max = Mathf.Max(0.01f, c.r, c.g, c.b);
                sun.color = new Color(c.r / max, c.g / max, c.b / max);
            }
        }

        void Update()
        {
            if (Camera == null || Unsupported) return;
            if (GyroMode) UpdateGyroMode();
            UpdateStatus();

            if (!Placed)
            {
                if (UseMarker && !GyroMode)
                {
                    PrepareMarker();
                    HasReticle = TryMarker(out reticlePose);
                }
                else HasReticle = TryFloorHit(new Vector2(Screen.width * 0.5f, Screen.height * 0.45f), out reticlePose);
                reticle.gameObject.SetActive(HasReticle && Aiming);
                if (HasReticle) reticle.SetPositionAndRotation(reticlePose.position, reticlePose.rotation);
            }

            if (shake > 0)
            {
                shake = Mathf.Max(0, shake - Time.deltaTime * 0.6f);
                Content.localPosition = Random.insideUnitSphere * shake;
            }
            else Content.localPosition = Vector3.zero;
        }

        /// <summary>Real furniture hides the fighters on phones with depth support; ignored elsewhere.</summary>
        public void ApplyOcclusion()
        {
            if (occlusion != null)
                occlusion.requestedEnvironmentDepthMode = Settings.Occlusion ? EnvironmentDepthMode.Fastest : EnvironmentDepthMode.Disabled;
        }

        void UpdateStatus()
        {
#if UNITY_EDITOR
            StatusKey = "";
#else
            if (GyroMode) { StatusKey = Placed ? "" : HasReticle ? "st_floor" : "st_move"; return; }
            if (ARSession.state < ARSessionState.SessionInitializing) return;   // keep the start-up message
            if (ARSession.state == ARSessionState.SessionTracking)
                StatusKey = Placed ? ""
                          : UseMarker ? (HasReticle ? "st_marker_found" : "st_marker")
                          : HasReticle ? "st_floor" : "st_move";
            else
                switch (ARSession.notTrackingReason)
                {
                    case NotTrackingReason.InsufficientLight: StatusKey = "st_dark"; break;
                    case NotTrackingReason.ExcessiveMotion: StatusKey = "st_motion"; break;
                    case NotTrackingReason.InsufficientFeatures: StatusKey = "st_features"; break;
                    default: StatusKey = "st_looking"; break;
                }
#endif
        }

        /// <summary>Teaches ARCore the printed marker at run time (no build-time image database needed).</summary>
        void PrepareMarker()
        {
            if (markerRequested || ARSession.state != ARSessionState.SessionTracking) return;
            markerRequested = true;
            var texture = Resources.Load<Texture2D>("Marker/arena_marker");
            if (texture == null) return;
            try
            {
                var library = images.CreateRuntimeLibrary() as MutableRuntimeReferenceImageLibrary;
                if (library == null) return;
                library.ScheduleAddImageWithValidationJob(texture, "arena", 0.2f);   // printed 20 cm wide
                images.referenceLibrary = library;
                images.requestedMaxNumberOfMovingImages = 0;
                images.enabled = true;
            }
            catch (System.NotSupportedException e) { Debug.LogWarning("Marker tracking: " + e.Message); }
        }

        bool TryMarker(out Pose pose)
        {
            pose = default;
            if (images == null || !images.enabled) return false;
            foreach (var image in images.trackables)
            {
                if (image.trackingState != TrackingState.Tracking) continue;
                // The top edge of the printed picture is the arena's forward direction on both phones.
                var forward = Vector3.ProjectOnPlane(image.transform.forward, Vector3.up);
                if (forward.sqrMagnitude < 0.05f) continue;
                pose = new Pose(image.transform.position, Quaternion.LookRotation(forward.normalized, Vector3.up));
                return true;
            }
            return false;
        }

        bool TryFloorHit(Vector2 screen, out Pose pose)
        {
#if UNITY_EDITOR
            var plane = new Plane(Vector3.up, Vector3.zero);
            var ray = Camera.ScreenPointToRay(screen);
            bool ok = plane.Raycast(ray, out float d);
            pose = new Pose(ok ? ray.GetPoint(d) : Vector3.zero, Quaternion.identity);
            return ok;
#else
            pose = default;
            if (GyroMode)
            {
                var look = Camera.ScreenPointToRay(screen);
                if (!new Plane(Vector3.up, Vector3.zero).Raycast(look, out float far) || far > 7f) return false;
                pose = new Pose(look.GetPoint(far), Quaternion.identity);
                return true;
            }
            if (ARSession.state != ARSessionState.SessionTracking) return false;
            if (!raycaster.Raycast(screen, hits, TrackableType.PlaneWithinPolygon)) return false;
            pose = hits[0].pose;
            return true;
#endif
        }

        /// <summary>
        /// Anchors the arena at the reticle. Without a marker it faces away from the player; a guest's arena
        /// is turned round so that their own fighter starts on their side.
        /// </summary>
        public bool Place(float scale, bool guest)
        {
            if (!HasReticle) return false;
            var forward = Vector3.ProjectOnPlane(Camera.transform.forward, Vector3.up);
            if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
            var rotation = UseMarker && !GyroMode ? reticlePose.rotation
                         : Quaternion.LookRotation((guest ? -forward : forward).normalized, Vector3.up);

            anchorObject = new GameObject("Arena Anchor");
            anchorObject.transform.SetPositionAndRotation(reticlePose.position, rotation);
#if !UNITY_EDITOR
            if (!GyroMode) anchorObject.AddComponent<ARAnchor>();
#endif
            Arena.SetParent(anchorObject.transform, false);
            Arena.localPosition = Vector3.zero;
            Arena.localRotation = Quaternion.identity;
            Arena.localScale = Vector3.one * scale;
            Arena.gameObject.SetActive(true);
            reticle.gameObject.SetActive(false);
            Placed = true;
            return true;
        }

        public void Unplace()
        {
            if (!Placed) return;
            Placed = false;
            Arena.SetParent(null, false);
            Arena.gameObject.SetActive(false);
            if (anchorObject != null) Destroy(anchorObject);
        }

        public void Shake(float amount) => shake = Mathf.Max(shake, amount);

        /// <summary>
        /// Where should the fighter fly when the screen is tapped? A real floor plane or the virtual floor
        /// if the ray points down, otherwise a vertical flight plane through the fighter.
        /// </summary>
        public bool TryTapTarget(Vector2 screen, Vector3 fighterLocal, out Vector3 local)
        {
            var world = Camera.ScreenPointToRay(screen);
            var origin = Arena.InverseTransformPoint(world.origin);
            var direction = Arena.InverseTransformDirection(world.direction).normalized;
            var ray = new Ray(origin, direction);

            var floor = new Plane(Vector3.up, Vector3.zero);
            if (floor.Raycast(ray, out float d))
            {
                local = ray.GetPoint(d);
                if (new Vector2(local.x, local.z).magnitude <= ArenaRadius) return true;
            }

            var facing = Vector3.ProjectOnPlane(-direction, Vector3.up);
            if (facing.sqrMagnitude > 0.001f && new Plane(facing.normalized, fighterLocal).Raycast(ray, out d))
            {
                local = ray.GetPoint(d);
                local.y = Mathf.Clamp(local.y, 0, DAW.Core.Rules.ArenaCeiling);
                return true;
            }
            local = default;
            return false;
        }

        public static LineRenderer Ring(string name, float radius, float width, Material material, Color color)
        {
            var line = new GameObject(name).AddComponent<LineRenderer>();
            line.useWorldSpace = false;
            line.loop = true;
            line.positionCount = 64;
            line.widthMultiplier = width;
            line.sharedMaterial = material;
            line.startColor = line.endColor = color;
            for (int i = 0; i < 64; i++)
            {
                float a = i / 64f * Mathf.PI * 2;
                line.SetPosition(i, new Vector3(Mathf.Cos(a) * radius, 0.005f, Mathf.Sin(a) * radius));
            }
            return line;
        }
    }
}
