using UnityEngine;

/// <summary>Reusable configuration for an expedition mission.</summary>
[CreateAssetMenu(menuName = "Mars Rover/Mission Definition")]
public sealed class MissionDefinition : ScriptableObject
{
    public string missionId = "first_footprints";
    public string missionTitle = "First Footprints";
    [TextArea] public string briefing = "Survey three science sites, collect two rock samples, then transmit your findings at the landing zone.";
    [Min(1)] public int requiredScans = 3;
    [Min(0)] public int requiredSamples = 2;
    public bool requireReturnToBase = true;
}
