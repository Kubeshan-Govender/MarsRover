using UnityEngine;

/// <summary>A uniquely identified science site that requires a short uninterrupted scan.</summary>
public sealed class ScanSiteInteractable : InteractableBehaviour
{
    [SerializeField] private string uniqueId = "scan_site";
    [SerializeField, TextArea] private string description = "Survey this geological feature.";
    [SerializeField, Min(0.25f)] private float scanDuration = 2.5f;
    private bool scanned;
    private float scanEndsAt;
    private RoverInteractor scanningInteractor;

    public override bool IsAvailable => !scanned;
    public override string UnavailableReason => scanned ? "This site has already been scanned." : base.UnavailableReason;
    public override Vector3 InteractionPoint => transform.position + Vector3.up * 1.5f;

    private void Awake() => SetInteractionText("Science Site", "Scan", "Scanner is unavailable.");

    public override void Interact(RoverInteractor interactor)
    {
        if (scanned || scanningInteractor != null) return;
        scanningInteractor = interactor;
        scanEndsAt = Time.time + scanDuration;
        interactor.ShowFeedback($"Scanning: {description}");
    }

    private void Update()
    {
        if (scanningInteractor == null) return;
        if (!scanningInteractor.IsTargeting(this))
        {
            scanningInteractor = null;
            return;
        }
        scanningInteractor.SetProgressFeedback($"Scanning {description}  {Mathf.Clamp01(1f - (scanEndsAt - Time.time) / scanDuration):P0}");
        if (Time.time < scanEndsAt) return;

        MissionProgressTracker progress = scanningInteractor.GetComponent<MissionProgressTracker>();
        bool recorded = progress != null && progress.RegisterScan(uniqueId);
        scanned = true;
        scanningInteractor.ClearProgressFeedback();
        scanningInteractor.ShowFeedback(recorded ? $"Scan complete: {description}" : "Scan recorded.");
        scanningInteractor = null;
    }

    private void OnDisable()
    {
        if (scanningInteractor != null) scanningInteractor.ClearProgressFeedback();
        scanningInteractor = null;
    }

    public void ResetForMission() => scanned = false;
}
