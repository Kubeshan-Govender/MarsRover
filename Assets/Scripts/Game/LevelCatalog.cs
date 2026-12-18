using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// The game's levels, in menu order, plus saved progress (completion and best times in
/// PlayerPrefs). Each level unlocks when the one before it is completed.
/// </summary>
public static class LevelCatalog
{
    private static List<MissionDefinition> levels;

    public static IReadOnlyList<MissionDefinition> Levels
    {
        get
        {
            if (levels == null) Build();
            return levels;
        }
    }

    private static void Build()
    {
        levels = new List<MissionDefinition>
        {
            Make("training", "Landing Day", "Learn to drive, fly the scout and send your first science home.",
                scans: 1, samples: 1, tutorial: true),
            Make("first_footprints", "First Footprints", "Find three science sites and two rock samples, then transmit to Earth.",
                scans: 3, samples: 2),
            Make("dust_storm", "Storm Front", "A dust storm is closing in. Finish the survey and transmit before it hits.",
                scans: 3, samples: 2, timeLimit: 12f * 60f, dustStorm: true),
        };
    }

    private static MissionDefinition Make(string id, string title, string briefing, int scans, int samples,
        float timeLimit = 0f, bool tutorial = false, bool dustStorm = false)
    {
        MissionDefinition d = ScriptableObject.CreateInstance<MissionDefinition>();
        d.name = title;
        d.hideFlags = HideFlags.DontSave;
        d.missionId = id;
        d.missionTitle = title;
        d.briefing = briefing;
        d.requiredScans = scans;
        d.requiredSamples = samples;
        d.timeLimitSeconds = timeLimit;
        d.tutorial = tutorial;
        d.dustStorm = dustStorm;
        return d;
    }

    private static string Key(string id, string field) => $"resilliance.level.{id}.{field}";

    public static bool IsCompleted(int index) => PlayerPrefs.GetInt(Key(Levels[index].missionId, "done"), 0) == 1;

    public static bool IsUnlocked(int index) => index <= 0 || IsCompleted(index - 1);

    /// <summary>Best completion time in seconds, or 0 if never completed.</summary>
    public static float BestTime(int index) => PlayerPrefs.GetFloat(Key(Levels[index].missionId, "best"), 0f);

    public static int IndexOf(string missionId)
    {
        for (int i = 0; i < Levels.Count; i++)
            if (Levels[i].missionId == missionId) return i;
        return -1;
    }

    /// <summary>Records a completed run. Returns true if it set a new best time.</summary>
    public static bool RecordCompletion(string missionId, float seconds)
    {
        int index = IndexOf(missionId);
        if (index < 0) return false;
        PlayerPrefs.SetInt(Key(missionId, "done"), 1);
        float best = BestTime(index);
        bool record = best <= 0f || seconds < best;
        if (record) PlayerPrefs.SetFloat(Key(missionId, "best"), seconds);
        PlayerPrefs.Save();
        return record;
    }

    /// <summary>The first level not yet completed (or the last level once all are done).</summary>
    public static int SuggestedLevel()
    {
        for (int i = 0; i < Levels.Count; i++)
            if (!IsCompleted(i)) return i;
        return Levels.Count - 1;
    }
}
