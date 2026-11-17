using UnityEngine;

/// <summary>Validates and transmits completed expedition science data at the landing zone.</summary>
public sealed class BaseTransmitterInteractable : InteractableBehaviour
{
    private MissionProgressTracker mission;
    public override bool IsAvailable => mission == null || mission.State != MissionState.Completed;
    public override string UnavailableReason => "Mission data has already been transmitted.";
    public override Vector3 InteractionPoint => transform.position + Vector3.up * 1.5f;

    private void Awake()
    {
        SetInteractionText("Base Transmitter", "Transmit Data", "Science objectives are incomplete.");
        mission = FindAnyObjectByType<MissionProgressTracker>();
    }

    public override void Interact(RoverInteractor interactor)
    {
        if (mission == null)
        {
            interactor.ShowFeedback("Mission system is unavailable.");
            return;
        }
        mission.TryTransmit(true, out string result);
        interactor.ShowFeedback(result);
    }
}
