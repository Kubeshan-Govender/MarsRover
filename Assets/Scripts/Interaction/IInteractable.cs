using UnityEngine;

/// <summary>Contract for actions the rover can perform on nearby world objects.</summary>
public interface IInteractable
{
    string InteractionPrompt { get; }
    string UnavailableReason { get; }
    Vector3 InteractionPoint { get; }
    bool IsAvailable { get; }
    void Interact(RoverInteractor interactor);
}
