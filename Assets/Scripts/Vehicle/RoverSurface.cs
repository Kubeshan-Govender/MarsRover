using UnityEngine;

public enum RoverSurfaceType
{
    HardPackedSoil,
    Rock,
    Sand
}

/// <summary>Traction profile used by the rover's physical wheel contacts.</summary>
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

    /// <summary>
    /// Terrain layer index → surface type, in the order the Mars world builder adds them:
    /// regolith, sand, bedrock, gravel.
    /// </summary>
    private static readonly RoverSurfaceType[] TerrainLayerSurfaces =
        { RoverSurfaceType.HardPackedSoil, RoverSurfaceType.Sand, RoverSurfaceType.Rock, RoverSurfaceType.HardPackedSoil };

    /// <summary>
    /// Surface under a wheel. For terrain, this is the dominant painted layer at that point;
    /// for other colliders, the <see cref="RoverSurface"/> on the object (hard soil if none).
    /// </summary>
    public static RoverSurfaceType Resolve(Collider ground, Vector3 worldPoint)
    {
        if (ground is TerrainCollider && ground.TryGetComponent(out Terrain terrain) && terrain.terrainData != null)
        {
            TerrainData data = terrain.terrainData;
            if (data.alphamapLayers == 0) return RoverSurfaceType.HardPackedSoil;
            Vector3 local = worldPoint - terrain.transform.position;
            int x = Mathf.Clamp(Mathf.FloorToInt(local.x / data.size.x * data.alphamapWidth), 0, data.alphamapWidth - 1);
            int z = Mathf.Clamp(Mathf.FloorToInt(local.z / data.size.z * data.alphamapHeight), 0, data.alphamapHeight - 1);
            float[,,] weights = data.GetAlphamaps(x, z, 1, 1);
            int best = 0;
            for (int i = 1; i < data.alphamapLayers; i++)
                if (weights[0, 0, i] > weights[0, 0, best]) best = i;
            return best < TerrainLayerSurfaces.Length ? TerrainLayerSurfaces[best] : RoverSurfaceType.HardPackedSoil;
        }
        RoverSurface surface = ground.GetComponentInParent<RoverSurface>();
        return surface == null ? RoverSurfaceType.HardPackedSoil : surface.SurfaceType;
    }

    public static string DisplayName(RoverSurfaceType type) => type switch
    {
        RoverSurfaceType.Rock => "Rock",
        RoverSurfaceType.Sand => "Sand",
        _ => "Hard Soil"
    };
}
