using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Switches between the rover's mast camera and two external driving views.</summary>
public sealed class RoverCameraController : MonoBehaviour
{
    private enum CameraView { Mast, Chase, Survey }

    [SerializeField] private Camera roverCamera;
    [SerializeField] private Transform mastCameraMount;
    [SerializeField, Min(0.1f)] private float chaseDistance = 7f;
    [SerializeField, Min(0.1f)] private float surveyDistance = 12f;
    [SerializeField, Min(0f)] private float followSmoothTime = 0.16f;
    [SerializeField, Min(0f)] private float orbitSensitivity = 0.12f;
    [SerializeField, Min(0f)] private float collisionRadius = 0.28f;

    private CameraView currentView = CameraView.Mast;
    private Vector3 followVelocity;
    private float orbitYaw;
    private float orbitPitch = 12f;
    private float zoomedChaseDistance;
    private float zoomedSurveyDistance;
    private readonly RaycastHit[] cameraHits = new RaycastHit[12];

    public string CurrentViewName => currentView switch
    {
        CameraView.Chase => "Chase",
        CameraView.Survey => "Survey",
        _ => "Mast"
    };

    private void Awake()
    {
        if (roverCamera == null) roverCamera = GetComponentInChildren<Camera>();
        if (mastCameraMount == null) Debug.LogWarning("RoverCameraController needs a mast camera mount.", this);
        orbitYaw = transform.eulerAngles.y;
        zoomedChaseDistance = chaseDistance;
        zoomedSurveyDistance = surveyDistance;
    }

    private void Update()
    {
        if (Time.timeScale == 0f) return;
        if (Keyboard.current != null && Keyboard.current.cKey.wasPressedThisFrame)
        {
            currentView = (CameraView)(((int)currentView + 1) % 3);
            orbitYaw = transform.eulerAngles.y;
            orbitPitch = currentView == CameraView.Survey ? 48f : 12f;
        }

        if (currentView == CameraView.Mast || Mouse.current == null) return;
        if (Mouse.current.rightButton.isPressed)
        {
            Vector2 mouseDelta = Mouse.current.delta.ReadValue();
            orbitYaw += mouseDelta.x * orbitSensitivity;
            orbitPitch = Mathf.Clamp(orbitPitch - mouseDelta.y * orbitSensitivity, -5f, 78f);
        }

        float scroll = Mouse.current.scroll.ReadValue().y;
        if (currentView == CameraView.Chase)
            zoomedChaseDistance = Mathf.Clamp(zoomedChaseDistance - scroll * 0.01f, 3.5f, 14f);
        else
            zoomedSurveyDistance = Mathf.Clamp(zoomedSurveyDistance - scroll * 0.01f, 6f, 24f);
    }

    private void LateUpdate()
    {
        if (roverCamera == null || Time.timeScale == 0f) return;
        Transform roverCameraTransform = roverCamera.transform;

        if (currentView == CameraView.Mast && mastCameraMount != null)
        {
            roverCameraTransform.SetPositionAndRotation(mastCameraMount.position, mastCameraMount.rotation);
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
            if (hitCollider == null || hitCollider.transform == transform || hitCollider.transform.IsChildOf(transform)) continue;
            nearestDistance = Mathf.Min(nearestDistance, cameraHits[i].distance - collisionRadius);
        }
        return focus + direction * Mathf.Max(0.5f, nearestDistance);
    }

    private void OnGUI()
    {
        GUI.Label(new Rect(16f, 90f, 260f, 24f), $"Camera: {CurrentViewName}   C: Change View");
    }
}
