using UnityEngine;

/// <summary>Milestone 5 example interaction; later milestones replace it with science actions.</summary>
public sealed class BeaconCalibrationInteractable : InteractableBehaviour
{
    private bool calibrated;

    public override bool IsAvailable => !calibrated;
    public override string UnavailableReason => calibrated
        ? "Landing beacon is already calibrated."
        : base.UnavailableReason;
    public override Vector3 InteractionPoint => transform.position + Vector3.up * 1.5f;

    private void Awake()
    {
        SetInteractionText("Landing Beacon", "Calibrate", "Landing beacon is offline.");
    }

    public override void Interact(RoverInteractor interactor)
    {
        if (!IsAvailable) return;
        calibrated = true;
        interactor.ShowFeedback("Landing beacon calibrated. Signal is ready.");
    }
}
