using UnityEngine;

/// <summary>Base component for collidable world objects that expose an interaction.</summary>
public abstract class InteractableBehaviour : MonoBehaviour, IInteractable
{
    [SerializeField] private string displayName = "Field Object";
    [SerializeField] private string actionLabel = "Inspect";
    [SerializeField] private string unavailableReason = "This interaction is unavailable.";

    public string InteractionPrompt => $"E — {actionLabel} {displayName}";
    public virtual string UnavailableReason => unavailableReason;
    public virtual Vector3 InteractionPoint => transform.position + Vector3.up;
    public abstract bool IsAvailable { get; }
    public abstract void Interact(RoverInteractor interactor);

    protected void SetInteractionText(string objectName, string action, string unavailable)
    {
        displayName = objectName;
        actionLabel = action;
        unavailableReason = unavailable;
    }
}
