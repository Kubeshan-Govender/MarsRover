using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Rover cameras: a steerable mast camera, chase and survey orbit views, and a free-roam
/// camera that flies anywhere, passing through terrain and obstacles.
/// </summary>
public sealed class RoverCameraController : MonoBehaviour
{
    private enum CameraView { Mast, Chase, Survey, FreeRoam }
    private const int ViewCount = 4;

    [SerializeField] private Camera roverCamera;
    [SerializeField] private Transform mastCameraMount;
    [SerializeField, Min(0.1f)] private float chaseDistance = 7f;
    [SerializeField, Min(0.1f)] private float surveyDistance = 12f;
    [SerializeField, Min(0f)] private float followSmoothTime = 0.16f;
    [SerializeField, Min(0f)] private float orbitSensitivity = 0.12f;
    [SerializeField, Min(0f)] private float collisionRadius = 0.28f;

    [Header("Mast camera")]
    [SerializeField, Min(0f)] private float mastLookSensitivity = 0.1f;
    [SerializeField, Range(10f, 89f)] private float mastMaxTilt = 60f;
    [SerializeField, Range(10f, 60f)] private float mastMinFieldOfView = 20f;
    [SerializeField, Min(0f), Tooltip("Distance in front of the head's lenses, so the view never clips into the head.")]
    private float mastLensClearance = 0.08f;

    [Header("Free-roam camera")]
    [SerializeField, Min(0.1f)] private float freeRoamSpeed = 8f;
    [SerializeField, Min(1f)] private float freeRoamFastMultiplier = 3f;
    [SerializeField, Min(0f)] private float freeRoamLookSensitivity = 0.12f;

    private CameraView currentView = CameraView.Mast;
    private Vector3 followVelocity;
    private float orbitYaw;
    private float orbitPitch = 12f;
    private float zoomedChaseDistance;
    private float zoomedSurveyDistance;
    private readonly RaycastHit[] cameraHits = new RaycastHit[16];

    // Mast: pan (yaw about the mast) and tilt, plus zoom by narrowing the field of view.
    private Transform mastHead;
    private Vector3 mastPivotLocal;
    private Vector3 mountOffsetLocal;
    private Quaternion mountRotationLocal;
    private Vector3 headOffsetLocal;
    private Quaternion headRotationLocal;
    private float mastPan;
    private float mastTilt;
    private float defaultFieldOfView = 60f;
    private float mastFieldOfView;

    // Free roam keeps its own world-space pose, independent of the rover.
    private Vector3 freePosition;
    private float freeYaw;
    private float freePitch;
    private float freeSpeedScale = 1f;

    public string CurrentViewName => currentView switch
    {
        CameraView.Chase => "Chase",
        CameraView.Survey => "Survey",
        CameraView.FreeRoam => "Free Roam",
        _ => "Mast"
    };

    /// <summary>True while the steerable mast camera is the live view.</summary>
    public bool IsMastView => currentView == CameraView.Mast;
    /// <summary>Mast camera optical zoom relative to its widest setting.</summary>
    public float ZoomFactor => currentView == CameraView.Mast && mastFieldOfView > 0.1f ? defaultFieldOfView / mastFieldOfView : 1f;
    /// <summary>How many times the player has changed view (the tutorial watches this).</summary>
    public int ViewChanges { get; private set; }
    /// <summary>Accumulated right-drag look distance in pixels (the tutorial watches this).</summary>
    public float LookDistance { get; private set; }

    /// <summary>Back to the mast camera, centred and unzoomed (new mission).</summary>
    public void ResetToMastView()
    {
        currentView = CameraView.Mast;
        mastPan = mastTilt = 0f;
        mastFieldOfView = defaultFieldOfView;
        followVelocity = Vector3.zero;
    }

    private void Awake()
    {
        if (roverCamera == null) roverCamera = GetComponentInChildren<Camera>();
        if (mastCameraMount == null) Debug.LogWarning("RoverCameraController needs a mast camera mount.", this);
        orbitYaw = transform.eulerAngles.y;
        zoomedChaseDistance = chaseDistance;
        zoomedSurveyDistance = surveyDistance;
        if (roverCamera != null) defaultFieldOfView = roverCamera.fieldOfView;
        mastFieldOfView = defaultFieldOfView;
    }

    // In Start, not Awake: RoverController may rebuild the mast and head during its own Awake.
    private void Start() => CaptureMastGeometry();

    /// <summary>Records the mast head and camera mount relative to the mast's vertical axis.</summary>
    private void CaptureMastGeometry()
    {
        if (mastCameraMount == null) return;
        Transform mast = transform.Find("Sensor Mast");
        mastHead = transform.Find("Camera Head");
        Vector3 mountLocal = transform.InverseTransformPoint(mastCameraMount.position);
        Vector3 axisLocal = mast != null ? mast.localPosition : mastHead != null ? mastHead.localPosition : mountLocal;
        mastPivotLocal = new Vector3(axisLocal.x, 0f, axisLocal.z);
        mountOffsetLocal = mountLocal - mastPivotLocal;
        mountRotationLocal = Quaternion.Inverse(transform.rotation) * mastCameraMount.rotation;
        if (mastHead != null)
        {
            headOffsetLocal = mastHead.localPosition - mastPivotLocal;
            headRotationLocal = mastHead.localRotation;
            // The camera rides on the head: store it in head space, pushed clear of the lenses
            // (the front of the SuperCam housing is ~0.22 m ahead of the head's centre).
            Quaternion toHead = Quaternion.Inverse(headRotationLocal);
            mountInHead = toHead * (mountLocal - mastHead.localPosition);
            mountInHead.z = Mathf.Max(mountInHead.z, 0.23f) + mastLensClearance;
            mountRotationInHead = toHead * mountRotationLocal;
        }
    }

    private Vector3 mountInHead;
    private Quaternion mountRotationInHead = Quaternion.identity;

    /// <summary>While set (e.g. during a cutscene), another script drives the camera.</summary>
    public bool CinematicOverride { get; set; }
    public Camera ViewCamera => roverCamera;

    private void Update()
    {
        if (Time.timeScale == 0f || CinematicOverride)
        {
            // Whoever holds the override (e.g. the helicopter pilot view) manages the cursor.
            if (Time.timeScale == 0f) ReleaseCursor();
            return;
        }
        Keyboard keyboard = Keyboard.current;
        Mouse mouse = Mouse.current;
        if (keyboard != null && keyboard.cKey.wasPressedThisFrame) NextView();

        bool looking = mouse != null && mouse.rightButton.isPressed;
        Vector2 mouseDelta = looking ? mouse.delta.ReadValue() : Vector2.zero;
        LookDistance += mouseDelta.magnitude;
        float scroll = mouse == null ? 0f : mouse.scroll.ReadValue().y;
        // Lock the cursor while dragging so the view can turn freely.
        if (looking) { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; }
        else ReleaseCursor();

        switch (currentView)
        {
            case CameraView.Mast:
                mastPan = Mathf.Repeat(mastPan + mouseDelta.x * mastLookSensitivity + 180f, 360f) - 180f;
                mastTilt = Mathf.Clamp(mastTilt - mouseDelta.y * mastLookSensitivity, -mastMaxTilt, mastMaxTilt);
                mastFieldOfView = Mathf.Clamp(mastFieldOfView - scroll * 0.02f, mastMinFieldOfView, defaultFieldOfView);
                if (mouse != null && mouse.middleButton.wasPressedThisFrame)
                {
                    mastPan = mastTilt = 0f;
                    mastFieldOfView = defaultFieldOfView;
                }
                break;

            case CameraView.FreeRoam:
                UpdateFreeRoam(keyboard, mouse, mouseDelta, scroll);
                break;

            default:
                if (looking)
                {
                    orbitYaw += mouseDelta.x * orbitSensitivity;
                    orbitPitch = Mathf.Clamp(orbitPitch - mouseDelta.y * orbitSensitivity, -5f, 78f);
                }
                if (currentView == CameraView.Chase)
                    zoomedChaseDistance = Mathf.Clamp(zoomedChaseDistance - scroll * 0.01f, 3.5f, 14f);
                else
                    zoomedSurveyDistance = Mathf.Clamp(zoomedSurveyDistance - scroll * 0.01f, 6f, 24f);
                break;
        }
    }

    private void NextView()
    {
        currentView = (CameraView)(((int)currentView + 1) % ViewCount);
        ViewChanges++;
        orbitYaw = transform.eulerAngles.y;
        orbitPitch = currentView == CameraView.Survey ? 48f : 12f;
        followVelocity = Vector3.zero;
        if (currentView == CameraView.FreeRoam && roverCamera != null)
        {
            // Start flying from wherever the previous view left the camera.
            Transform cam = roverCamera.transform;
            freePosition = cam.position;
            Vector3 euler = cam.rotation.eulerAngles;
            freeYaw = euler.y;
            freePitch = Mathf.DeltaAngle(0f, euler.x);
        }
    }

    /// <summary>
    /// Arrow keys fly, Page Up / Page Down rise and sink, Shift goes faster, the mouse wheel
    /// sets speed, and right-drag looks around. WASD stays on the rover, so you can drive and
    /// watch at once. No collision: the camera passes straight through rocks and terrain.
    /// </summary>
    private void UpdateFreeRoam(Keyboard keyboard, Mouse mouse, Vector2 mouseDelta, float scroll)
    {
        freeYaw += mouseDelta.x * freeRoamLookSensitivity;
        freePitch = Mathf.Clamp(freePitch - mouseDelta.y * freeRoamLookSensitivity, -89f, 89f);
        if (Mathf.Abs(scroll) > 0.01f)
            freeSpeedScale = Mathf.Clamp(freeSpeedScale * Mathf.Pow(1.1f, Mathf.Sign(scroll)), 0.2f, 6f);
        if (mouse != null && mouse.middleButton.wasPressedThisFrame) freeSpeedScale = 1f;
        if (keyboard == null) return;

        Vector3 move = Vector3.zero;
        if (keyboard.upArrowKey.isPressed) move.z += 1f;
        if (keyboard.downArrowKey.isPressed) move.z -= 1f;
        if (keyboard.rightArrowKey.isPressed) move.x += 1f;
        if (keyboard.leftArrowKey.isPressed) move.x -= 1f;
        if (keyboard.pageUpKey.isPressed) move.y += 1f;
        if (keyboard.pageDownKey.isPressed) move.y -= 1f;
        if (move.sqrMagnitude < 0.001f) return;

        Quaternion look = Quaternion.Euler(freePitch, freeYaw, 0f);
        Vector3 direction = look * new Vector3(move.x, 0f, move.z) + Vector3.up * move.y;
        float speed = freeRoamSpeed * freeSpeedScale * (keyboard.leftShiftKey.isPressed ? freeRoamFastMultiplier : 1f);
        // Unscaled so flying keeps working at any game speed.
        freePosition += direction.normalized * speed * Time.unscaledDeltaTime;
    }

    private void LateUpdate()
    {
        if (roverCamera == null || Time.timeScale == 0f || CinematicOverride) return;
        Transform roverCameraTransform = roverCamera.transform;
        roverCamera.fieldOfView = currentView == CameraView.Mast ? mastFieldOfView : defaultFieldOfView;
        UpdateMastHead();

        switch (currentView)
        {
            case CameraView.Mast when mastCameraMount != null:
                roverCameraTransform.SetPositionAndRotation(MastCameraPosition(), MastCameraRotation());
                return;
            case CameraView.FreeRoam:
                roverCameraTransform.SetPositionAndRotation(freePosition, Quaternion.Euler(freePitch, freeYaw, 0f));
                return;
        }

        Vector3 lookTarget = transform.position + Vector3.up * 1.2f;
        float distance = currentView == CameraView.Chase ? zoomedChaseDistance : zoomedSurveyDistance;
        Vector3 orbitDirection = Quaternion.Euler(orbitPitch, orbitYaw, 0f) * Vector3.back;
        Vector3 desiredPosition = AvoidObstacles(lookTarget, lookTarget + orbitDirection * distance);

        roverCameraTransform.position = Vector3.SmoothDamp(
            roverCameraTransform.position, desiredPosition, ref followVelocity, followSmoothTime);
        Quaternion desiredRotation = Quaternion.LookRotation(lookTarget - roverCameraTransform.position, Vector3.up);
        roverCameraTransform.rotation = Quaternion.Slerp(roverCameraTransform.rotation, desiredRotation,
            1f - Mathf.Exp(-10f * Time.deltaTime));
    }

    private Quaternion MastPanRotation => Quaternion.Euler(0f, mastPan, 0f);

    // Pan and tilt the head, then place the camera rigidly on it, so tilting swings the camera
    // with the head instead of turning it in place inside the head's geometry.
    private Quaternion HeadRotationLocal => MastPanRotation * headRotationLocal * Quaternion.Euler(mastTilt, 0f, 0f);

    private Vector3 MastCameraPosition() => mastHead == null
        ? transform.TransformPoint(mastPivotLocal + MastPanRotation * mountOffsetLocal)
        : transform.TransformPoint(mastPivotLocal + MastPanRotation * headOffsetLocal + HeadRotationLocal * mountInHead);

    private Quaternion MastCameraRotation() => mastHead == null
        ? transform.rotation * MastPanRotation * mountRotationLocal * Quaternion.Euler(mastTilt, 0f, 0f)
        : transform.rotation * HeadRotationLocal * mountRotationInHead;

    /// <summary>Turns the visible camera head on the mast to match where the mast camera is looking.</summary>
    private void UpdateMastHead()
    {
        if (mastHead == null) return;
        mastHead.localPosition = mastPivotLocal + MastPanRotation * headOffsetLocal;
        mastHead.localRotation = HeadRotationLocal;
    }

    private Vector3 AvoidObstacles(Vector3 focus, Vector3 destination)
    {
        Vector3 offset = destination - focus;
        float distance = offset.magnitude;
        if (distance < 0.01f) return destination;
        Vector3 direction = offset / distance;
        int count = Physics.SphereCastNonAlloc(focus, collisionRadius, direction, cameraHits, distance,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore);
        float nearestDistance = distance;
        for (int i = 0; i < count; i++)
        {
            Collider hitCollider = cameraHits[i].collider;
            if (hitCollider == null || IsRoverPart(hitCollider)) continue;
            nearestDistance = Mathf.Min(nearestDistance, cameraHits[i].distance - collisionRadius);
        }
        return focus + direction * Mathf.Max(0.5f, nearestDistance);
    }

    /// <summary>
    /// The rover's wheels, rockers and bogies are separate physics bodies that are not children
    /// of the rover at runtime, so check for any moving body, not just the rover's own hierarchy.
    /// Terrain and rocks are static and have no Rigidbody.
    /// </summary>
    private bool IsRoverPart(Collider candidate) =>
        candidate.transform == transform || candidate.transform.IsChildOf(transform)
        || (candidate.attachedRigidbody != null && !candidate.attachedRigidbody.isKinematic);

    private static void ReleaseCursor()
    {
        if (Cursor.lockState == CursorLockMode.None) return;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    private void OnDisable() => ReleaseCursor();
    // The camera mode and zoom are shown on the flight-style HUD (RoverHud).
}
