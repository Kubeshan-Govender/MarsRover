using UnityEngine;

public enum RoverSurfaceType
{
    HardPackedSoil,
    Rock,
    Sand
}

/// <summary>Traction profile read by each WheelCollider from the collider it contacts.</summary>
public sealed class RoverSurface : MonoBehaviour
{
    [SerializeField] private RoverSurfaceType surfaceType = RoverSurfaceType.HardPackedSoil;

    public RoverSurfaceType SurfaceType => surfaceType;

    public float ForwardGrip => surfaceType switch
    {
        RoverSurfaceType.Rock => 1.5f,
        RoverSurfaceType.Sand => 0.9f,
        _ => 1.4f
    };

    public float SidewaysGrip => surfaceType switch
    {
        RoverSurfaceType.Rock => 1.55f,
        RoverSurfaceType.Sand => 0.95f,
        _ => 1.45f
    };

    public static string DisplayName(RoverSurfaceType type) => type switch
    {
        RoverSurfaceType.Rock => "Rock",
        RoverSurfaceType.Sand => "Sand",
        _ => "Hard Soil"
    };
}
