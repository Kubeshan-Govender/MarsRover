using UnityEngine;

/// <summary>Reusable configuration for an expedition mission (one level on the main menu).</summary>
[CreateAssetMenu(menuName = "Mars Rover/Mission Definition")]
public sealed class MissionDefinition : ScriptableObject
{
    public string missionId = "first_footprints";
    public string missionTitle = "First Footprints";
    [TextArea] public string briefing = "Survey three science sites, collect two rock samples, then transmit your findings to Earth from anywhere.";
    [Min(1)] public int requiredScans = 3;
    [Min(0)] public int requiredSamples = 2;
    [Min(0f), Tooltip("Seconds to finish the mission in; 0 means no limit.")] public float timeLimitSeconds;
    [Tooltip("Runs the step-by-step tutorial coach (TutorialDirector).")] public bool tutorial;
    [Tooltip("A dust storm rolls in as the clock runs down (timed missions only).")] public bool dustStorm;
}
