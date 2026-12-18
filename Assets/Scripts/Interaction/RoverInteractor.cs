using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Selects and activates the nearest visible interactable in rover range.</summary>
public sealed class RoverInteractor : MonoBehaviour
{
    [SerializeField, Min(0.1f)] private float interactionRange = 3.5f;
    [SerializeField, Min(0f)] private float forwardOffset = 1.25f;
    [SerializeField, Min(0f)] private float verticalOffset = 0.8f;

    private readonly Collider[] nearbyColliders = new Collider[32];
    private InteractableBehaviour currentTarget;
    private float feedbackUntil;
    private string feedbackMessage;
    private string progressMessage;

    private Vector3 InteractionOrigin => transform.position + transform.forward * forwardOffset + Vector3.up * verticalOffset;

    private void Awake()
    {
        // Scans and sample pickups are carried out with the instrument arm; fit one if the
        // rover prefab doesn't already have it.
        if (GetComponent<RoverController>() != null && GetComponent<RoverInstrumentArm>() == null)
            gameObject.AddComponent<RoverInstrumentArm>();
    }

    private void Update()
    {
        MissionProgressTracker mission = GetComponent<MissionProgressTracker>();
        if (mission != null && !mission.IsMissionStarted)
        {
            currentTarget = null;
            return;
        }
        if (Time.timeScale == 0f)
        {
            return;
        }

        FindNearestTarget();
        if (Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame && currentTarget != null)
        {
            if (!currentTarget.IsAvailable)
            {
                RoverAudio.Play(Sfx.Error, 0.6f);
                ShowFeedback(currentTarget.UnavailableReason);
            }
            else
            {
                RoverAudio.Play(Sfx.Click, 0.7f);
                currentTarget.Interact(this);
            }
        }
    }

    private void FindNearestTarget()
    {
        currentTarget = null;
        Vector3 origin = InteractionOrigin;
        int count = Physics.OverlapSphereNonAlloc(origin, interactionRange, nearbyColliders,
            Physics.DefaultRaycastLayers, QueryTriggerInteraction.Collide);
        float closestDistance = float.PositiveInfinity;

        for (int i = 0; i < count; i++)
        {
            Collider candidateCollider = nearbyColliders[i];
            if (candidateCollider == null) continue;
            InteractableBehaviour candidate = candidateCollider.GetComponentInParent<InteractableBehaviour>();
            if (candidate == null) continue;

            float distance = Vector3.Distance(origin, candidate.InteractionPoint);
            if (distance > interactionRange || distance >= closestDistance || IsBlocked(origin, candidate)) continue;
            closestDistance = distance;
            currentTarget = candidate;
        }
    }

    private bool IsBlocked(Vector3 origin, InteractableBehaviour target)
    {
        Vector3 offset = target.InteractionPoint - origin;
        float distance = offset.magnitude;
        if (distance < 0.01f) return false;
        if (!Physics.Raycast(origin, offset / distance, out RaycastHit hit, distance,
                Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore)) return false;

        Transform hitTransform = hit.collider.transform;
        return hitTransform != target.transform && !hitTransform.IsChildOf(target.transform) && !target.transform.IsChildOf(hitTransform);
    }

    public void ShowFeedback(string message)
    {
        feedbackMessage = message;
        feedbackUntil = Time.unscaledTime + 2.5f;
    }

    public bool IsTargeting(InteractableBehaviour target) => currentTarget == target;

    public void SetProgressFeedback(string message) => progressMessage = message;

    public void ClearProgressFeedback() => progressMessage = null;

    private void OnGUI()
    {
        if (Time.timeScale == 0f) return;
        float s = FlightHud.Scale;
        float y = Screen.height * 0.78f;
        if (currentTarget != null)
        {
            string prompt = currentTarget.IsAvailable
                ? currentTarget.InteractionPrompt.ToUpperInvariant()
                : $"{currentTarget.InteractionPrompt.ToUpperInvariant()} · UNAVAILABLE";
            DrawHudBox(y, prompt, currentTarget.IsAvailable ? FlightHud.Green : FlightHud.Amber, s);
        }

        if (Time.unscaledTime < feedbackUntil) DrawHudBox(y - 36f * s, feedbackMessage, FlightHud.Cyan, s);
        if (!string.IsNullOrEmpty(progressMessage)) DrawHudBox(y - 72f * s, progressMessage, FlightHud.Green, s);
    }

    private static void DrawHudBox(float y, string text, Color colour, float s)
    {
        GUIStyle style = FlightHud.Style(Mathf.RoundToInt(14f * s), TextAnchor.MiddleCenter, true);
        float width = style.CalcSize(new GUIContent(text)).x + 36f * s;
        Rect box = new Rect((Screen.width - width) * 0.5f, y, width, 28f * s);
        FlightHud.Fill(box, new Color(0f, 0f, 0f, 0.5f));
        FlightHud.Outline(box, 1.5f, colour);
        FlightHud.Text(box, text, Mathf.RoundToInt(14f * s), colour, TextAnchor.MiddleCenter, true);
    }

    private void OnDrawGizmosSelected()
    {
        Gizmos.color = Color.cyan;
        Gizmos.DrawWireSphere(transform.position + transform.forward * forwardOffset + Vector3.up * verticalOffset, interactionRange);
    }
}
