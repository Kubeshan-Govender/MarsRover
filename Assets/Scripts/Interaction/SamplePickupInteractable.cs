using UnityEngine;

/// <summary>Collectible rock sample; the rover's inventory enforces its capacity.</summary>
public sealed class SamplePickupInteractable : InteractableBehaviour
{
    private bool collected;
    public override bool IsAvailable => !collected;
    public override string UnavailableReason => collected ? "This sample has already been collected." : base.UnavailableReason;
    public override Vector3 InteractionPoint => transform.position + Vector3.up * 0.65f;

    private void Awake() => SetInteractionText("Rock Sample", "Collect", "Sample cannot be collected.");

    public override void Interact(RoverInteractor interactor)
    {
        if (collected) return;
        MissionProgressTracker progress = interactor.GetComponent<MissionProgressTracker>();
        if (progress == null || !progress.TryCollectSample())
        {
            interactor.ShowFeedback("Sample storage is full.");
            return;
        }
        collected = true;
        gameObject.SetActive(false);
        interactor.ShowFeedback($"Rock sample collected  {progress.SamplesCollected}/{progress.SampleCapacity}");
    }

    public void ResetForMission()
    {
        collected = false;
        gameObject.SetActive(true);
    }
}
