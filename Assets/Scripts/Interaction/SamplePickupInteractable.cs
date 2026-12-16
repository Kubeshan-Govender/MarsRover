using UnityEngine;

/// <summary>Collectible rock sample; the rover's inventory enforces its capacity.</summary>
public sealed class SamplePickupInteractable : InteractableBehaviour
{
    [SerializeField, Min(0.1f)] private float scoopSeconds = 1.2f;

    private bool collected;
    private bool beingCollected;
    private Transform homeParent;
    private Vector3 homePosition;
    private Quaternion homeRotation;
    private Vector3 homeScale;
    private Collider[] colliders;

    public override bool IsAvailable => !collected && !beingCollected;
    public override string UnavailableReason => collected ? "This sample has already been collected."
        : beingCollected ? "The instrument arm is collecting this sample." : base.UnavailableReason;
    public override Vector3 InteractionPoint => transform.position + Vector3.up * 0.65f;

    private void Awake()
    {
        SetInteractionText("Rock Sample", "Collect", "Sample cannot be collected.");
        homeParent = transform.parent;
        homePosition = transform.localPosition;
        homeRotation = transform.localRotation;
        homeScale = transform.localScale;
        colliders = GetComponentsInChildren<Collider>(true);
    }

    public override void Interact(RoverInteractor interactor)
    {
        if (collected || beingCollected) return;
        MissionProgressTracker progress = interactor.GetComponent<MissionProgressTracker>();
        if (progress == null || !progress.CanCollectSample)
        {
            interactor.ShowFeedback("Sample storage is full.");
            return;
        }

        RoverInstrumentArm arm = interactor.GetComponent<RoverInstrumentArm>();
        if (arm == null)
        {
            Store(interactor, progress);
            return;
        }
        if (arm.IsBusy)
        {
            interactor.ShowFeedback("The instrument arm is busy.");
            return;
        }
        if (!arm.CanReach(transform.position, out float shortfall))
        {
            interactor.ShowFeedback(float.IsInfinity(shortfall)
                ? "Sample is outside the arm's swing. Face the rover towards it."
                : $"Sample is {shortfall:0.0} m beyond the arm's reach. Drive closer.");
            return;
        }

        beingCollected = true;
        arm.Begin(new ArmTask
        {
            Target = transform.position + Vector3.up * TopOffset(),
            Tool = ArmTool.Scoop,
            WorkSeconds = scoopSeconds,
            WorkLabel = "Collecting rock sample",
            DepositInHatch = true, // carried over the deck and dropped into the sample hatch
            OnWorkComplete = () =>
            {
                SetCollidersEnabled(false);
                arm.Grab(transform);
            },
            OnStowed = () =>
            {
                arm.ReleaseCarried();
                beingCollected = false;
                Store(interactor, progress);
            },
            OnCancelled = () =>
            {
                beingCollected = false;
                ReturnHome();
            }
        });
    }

    /// <summary>Puts the sample in the rover's sample store (or back on the ground if that fails).</summary>
    private void Store(RoverInteractor interactor, MissionProgressTracker progress)
    {
        if (!progress.TryCollectSample())
        {
            ReturnHome();
            interactor.ShowFeedback("Sample storage is full.");
            return;
        }
        collected = true;
        ReturnHome();
        gameObject.SetActive(false);
        interactor.ShowFeedback($"Rock sample stored  {progress.SamplesCollected}/{progress.RequiredSamples}");
    }

    private float TopOffset()
    {
        Collider c = colliders.Length > 0 ? colliders[0] : null;
        return c == null ? 0.2f : Mathf.Max(0f, c.bounds.max.y - transform.position.y);
    }

    private void ReturnHome()
    {
        transform.SetParent(homeParent, false);
        transform.localPosition = homePosition;
        transform.localRotation = homeRotation;
        transform.localScale = homeScale;
        SetCollidersEnabled(true);
    }

    private void SetCollidersEnabled(bool enabled)
    {
        foreach (Collider c in colliders)
            if (c != null) c.enabled = enabled;
    }

    public void ResetForMission()
    {
        collected = false;
        beingCollected = false;
        ReturnHome();
        gameObject.SetActive(true);
    }
}
