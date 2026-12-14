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
    private RoverInstrumentArm scanningArm;

    public override bool IsAvailable => !scanned;
    public override string UnavailableReason => scanned ? "This site has already been scanned." : base.UnavailableReason;
    public override Vector3 InteractionPoint => transform.position + Vector3.up * 1.5f;
    /// <summary>Where the arm's spectrometer aims: the rock face, rather than the marker above it.</summary>
    private Vector3 SpectrometerTarget => transform.position + Vector3.up * 0.6f;

    private void Awake() => SetInteractionText("Science Site", "Scan", "Scanner is unavailable.");

    public override void Interact(RoverInteractor interactor)
    {
        if (scanned || scanningInteractor != null) return;

        RoverInstrumentArm arm = interactor.GetComponent<RoverInstrumentArm>();
        if (arm != null)
        {
            if (arm.IsBusy)
            {
                interactor.ShowFeedback("The instrument arm is busy.");
                return;
            }
            scanningInteractor = interactor;
            scanningArm = arm;
            arm.Begin(new ArmTask
            {
                Target = SpectrometerTarget,
                Tool = ArmTool.Spectrometer,
                WorkSeconds = scanDuration,
                WorkLabel = $"Scanning {description}",
                OnWorkComplete = CompleteScan,
                OnCancelled = () =>
                {
                    if (scanningInteractor != null) scanningInteractor.ShowFeedback("Scan interrupted.");
                    scanningInteractor = null;
                    scanningArm = null;
                }
            });
            interactor.ShowFeedback($"Deploying instrument arm: {description}");
            return;
        }

        // No arm fitted: scan directly from the rover.
        scanningInteractor = interactor;
        scanEndsAt = Time.time + scanDuration;
        interactor.ShowFeedback($"Scanning: {description}");
    }

    private void Update()
    {
        if (scanningInteractor == null) return;
        if (scanningArm != null) return; // the arm drives progress and completion

        if (!scanningInteractor.IsTargeting(this))
        {
            scanningInteractor.ClearProgressFeedback();
            scanningInteractor = null;
            return;
        }
        scanningInteractor.SetProgressFeedback($"Scanning {description}  {Mathf.Clamp01(1f - (scanEndsAt - Time.time) / scanDuration):P0}");
        if (Time.time < scanEndsAt) return;
        scanningInteractor.ClearProgressFeedback();
        CompleteScan();
    }

    private void CompleteScan()
    {
        if (scanningInteractor == null) return;
        MissionProgressTracker progress = scanningInteractor.GetComponent<MissionProgressTracker>();
        bool recorded = progress != null && progress.RegisterScan(uniqueId);
        scanned = true;
        scanningInteractor.ShowFeedback(recorded ? $"Scan complete: {description}" : "Scan recorded.");
        scanningInteractor = null;
        scanningArm = null;
    }

    private void OnDisable()
    {
        if (scanningArm != null) scanningArm.Cancel();
        else if (scanningInteractor != null) scanningInteractor.ClearProgressFeedback();
        scanningInteractor = null;
        scanningArm = null;
    }

    public void ResetForMission()
    {
        scanned = false;
        scanningInteractor = null;
        scanningArm = null;
    }
}
