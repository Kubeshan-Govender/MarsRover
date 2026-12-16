using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public enum MissionState { NotStarted, Active, ReadyToReturn, Completed }

/// <summary>Authoritative mission progress, briefing, pause menu, and results UI.</summary>
public sealed class MissionProgressTracker : MonoBehaviour
{
    /// <summary>The game's name, shown on the briefing screen.</summary>
    public const string GameTitle = "Resilliance the Rover";

    [SerializeField] private MissionDefinition mission;
    [SerializeField, Min(1)] private int fallbackRequiredScans = 3;
    [SerializeField, Min(1)] private int sampleCapacity = 2;
    private readonly HashSet<string> completedScanIds = new HashSet<string>();
    private int samplesCollected;
    private bool missionStarted;
    private bool isPaused;

    public MissionState State { get; private set; } = MissionState.NotStarted;
    public bool IsMissionStarted => missionStarted;
    public int ScansCompleted => completedScanIds.Count;
    public int RequiredScans => mission == null ? fallbackRequiredScans : mission.requiredScans;
    public int SamplesCollected => samplesCollected;
    public int RequiredSamples => mission == null ? sampleCapacity : mission.requiredSamples;
    public int SampleCapacity => sampleCapacity;
    public bool RequiresReturn => mission == null || mission.requireReturnToBase;
    public string MissionTitle => mission == null ? "First Footprints" : mission.missionTitle;
    public string Briefing => mission == null ? "Survey scan sites, collect rock samples, and return to transmit." : mission.briefing;
    public bool ScienceObjectivesComplete => ScansCompleted >= RequiredScans && SamplesCollected >= RequiredSamples;
    public bool ReturnedToBase { get; private set; }

    private Vector3 startPosition;
    private Quaternion startRotation;

    private void Awake()
    {
        State = MissionState.NotStarted;
        missionStarted = false;
        startPosition = transform.position;
        startRotation = transform.rotation;
    }

    private void Start() => Time.timeScale = 0f;

    private void Update()
    {
        if (!missionStarted || State == MissionState.Completed) return;
        if (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
        {
            isPaused = !isPaused;
            Time.timeScale = isPaused ? 0f : 1f;
        }
    }

    public void Configure(MissionDefinition definition) => mission = definition;

    public void StartMission()
    {
        State = MissionState.Active;
        missionStarted = true;
        isPaused = false;
        Time.timeScale = 1f;
        CameraBootEffect.Play(); // camera static, then "signal locked" and the start chime
    }

    public bool RegisterScan(string uniqueId)
    {
        if (!missionStarted || State == MissionState.Completed || string.IsNullOrWhiteSpace(uniqueId)) return false;
        bool added = completedScanIds.Add(uniqueId);
        UpdateState();
        if (added) RoverAudio.Play(Sfx.ScanComplete);
        return added;
    }

    public bool CanCollectSample => missionStarted && State != MissionState.Completed
        && samplesCollected < sampleCapacity && samplesCollected < RequiredSamples;

    public bool TryCollectSample()
    {
        if (!CanCollectSample) return false;
        samplesCollected++;
        UpdateState();
        RoverAudio.Play(Sfx.SampleStored);
        return true;
    }

    public bool TryTransmit(bool atBase, out string result)
    {
        if (State == MissionState.Completed)
        {
            result = "Mission data has already been transmitted.";
            return false;
        }
        if (!missionStarted)
        {
            result = "Start the mission before transmitting data.";
            return false;
        }

        ReturnedToBase = atBase;
        if (RequiresReturn && !ReturnedToBase)
        {
            result = "Return to the landing zone before transmitting.";
            return false;
        }
        if (!ScienceObjectivesComplete)
        {
            result = $"Transmission blocked. Scans: {ScansCompleted}/{RequiredScans}; samples: {SamplesCollected}/{RequiredSamples}.";
            return false;
        }

        State = MissionState.Completed;
        isPaused = false;
        Time.timeScale = 1f;
        RoverController controller = GetComponent<RoverController>();
        if (controller != null) controller.StopForMissionCompletion();
        RoverAudio.Play(Sfx.MissionComplete);
        result = "Transmission complete. First Footprints mission successful!";
        return true;
    }

    public void RestartMission()
    {
        ResetProgressAndWorld();
        missionStarted = true;
        State = MissionState.Active;
        isPaused = false;
        Time.timeScale = 1f;
        CameraBootEffect.Play();
    }

    public void ReturnToMainMenu()
    {
        ResetProgressAndWorld();
        missionStarted = false;
        isPaused = false;
        State = MissionState.NotStarted;
        Time.timeScale = 0f;
    }

    private void ResetProgressAndWorld()
    {
        completedScanIds.Clear();
        samplesCollected = 0;
        ReturnedToBase = false;
        foreach (ScanSiteInteractable scan in FindObjectsByType<ScanSiteInteractable>(FindObjectsInactive.Include)) scan.ResetForMission();
        RoverInstrumentArm arm = GetComponent<RoverInstrumentArm>();
        if (arm != null) arm.ResetToStowed(); // drop anything carried before the samples go home
        foreach (SamplePickupInteractable sample in FindObjectsByType<SamplePickupInteractable>(FindObjectsInactive.Include)) sample.ResetForMission();
        MarsHelicopter helicopter = GetComponent<MarsHelicopter>();
        if (helicopter != null) helicopter.ResetForMission(); // back on the deck, full battery, nothing found yet
        RoverController controller = GetComponent<RoverController>();
        if (controller != null) controller.ResetMechanicalAssembly(startPosition, startRotation);
        else
        {
            transform.SetPositionAndRotation(startPosition, startRotation);
            Rigidbody body = GetComponent<Rigidbody>();
            if (body != null) { body.linearVelocity = Vector3.zero; body.angularVelocity = Vector3.zero; }
        }
        if (controller != null) controller.enabled = true;
        Physics.SyncTransforms();
    }

    private void UpdateState()
    {
        if (State != MissionState.Completed)
            State = ScienceObjectivesComplete ? MissionState.ReadyToReturn : MissionState.Active;
    }

    private void OnGUI()
    {
        if (!missionStarted && State != MissionState.Completed)
        {
            DrawBriefingMenu();
            return;
        }

        if (State == MissionState.Completed)
        {
            DrawHud();
            DrawResultsMenu();
            return;
        }

        DrawHud();
        if (isPaused) DrawPauseMenu();
    }

    /// <summary>What to do next. Targets are found by the helicopter's thermal scan, so point at marked ones first.</summary>
    private string CurrentObjective()
    {
        if (ScienceObjectivesComplete) return "Return to the landing zone to transmit";
        bool needScans = ScansCompleted < RequiredScans;
        bool needSamples = SamplesCollected < RequiredSamples;
        MarsHelicopter helicopter = GetComponent<MarsHelicopter>();
        if (helicopter == null)
            return needScans ? "Explore and scan the science sites" : "Collect the remaining rock samples";
        if (needSamples && helicopter.HasMarkedTargets(samples: true)) return "Collect the marked rock samples";
        if (needScans && helicopter.HasMarkedTargets(samples: false)) return "Scan the marked science sites";
        return helicopter.TargetsFound == 0 ? "Press H: helicopter thermal scan" : "Drive on, then scan again (H)";
    }

    private void DrawHud()
    {
        const float width = 340f;
        float x = Mathf.Max(12f, Screen.width - width - 16f);
        RoverController rover = GetComponent<RoverController>();
        string speed = rover == null ? "0.0" : rover.SpeedKph.ToString("0.0");
        string surface = rover == null ? "—" : rover.CurrentSurfaceName;
        string objective = CurrentObjective();

        GUI.Box(new Rect(x, 16f, width, 170f), "EXPEDITION STATUS");
        GUI.Label(new Rect(x + 14f, 45f, width - 28f, 23f), MissionTitle);
        GUI.Label(new Rect(x + 14f, 69f, width - 28f, 23f), $"Science scans     {ScansCompleted}/{RequiredScans}");
        GUI.Label(new Rect(x + 14f, 92f, width - 28f, 23f), $"Rock samples     {SamplesCollected}/{RequiredSamples}");
        GUI.Label(new Rect(x + 14f, 115f, width - 28f, 23f), $"Objective: {objective}");
        GUI.Label(new Rect(x + 14f, 138f, width - 28f, 23f), $"Speed {speed} km/h   ·   {surface}");
        GUI.Label(new Rect(x + 14f, 160f, width - 28f, 20f), "Power: Radioisotope generator");
    }

    private void DrawBriefingMenu()
    {
        DrawDimScreen();
        float width = Mathf.Min(620f, Screen.width - 32f);
        float height = Mathf.Min(500f, Screen.height - 32f);
        Rect panel = new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height);
        GUILayout.BeginArea(panel, GUI.skin.window);
        GUILayout.FlexibleSpace();
        GUILayout.Label(GameTitle.ToUpperInvariant(), LargeCenteredLabel());
        GUILayout.Space(6f);
        GUILayout.Label(MissionTitle, LargeCenteredLabel());
        GUILayout.Space(16f);
        GUILayout.Label(Briefing, CenteredLabel(), GUILayout.MinHeight(44f));
        GUILayout.Space(14f);
        GUILayout.Label($"MISSION OBJECTIVES   ·   {RequiredScans} science scans   ·   {RequiredSamples} rock samples", CenteredLabel());
        GUILayout.Label("Return to the landing beacon and transmit your data to complete the mission.", CenteredLabel());
        GUILayout.Label("No flags mark the targets: launch the solar-powered scout helicopter (H) to find them with its thermal camera.", CenteredLabel());
        GUILayout.Label("The helicopter recharges from the sun while it rides on the rover. Watch its battery.", CenteredLabel());
        GUILayout.Space(14f);
        GUILayout.Label("W / S  Drive     A / D  Steer     Space  Brake     E  Interact", CenteredLabel());
        GUILayout.Label("H  Helicopter scan     R  Recover     C  Camera view     Esc  Pause", CenteredLabel());
        GUILayout.Space(18f);
        if (GUILayout.Button("Start Mission", GUILayout.Height(42f))) StartMission();
        GUILayout.FlexibleSpace();
        GUILayout.EndArea();
    }

    private void DrawPauseMenu()
    {
        DrawDimScreen();
        const float width = 380f;
        const float height = 360f;
        Rect panel = new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height);
        GUILayout.BeginArea(panel, GUI.skin.window);
        GUILayout.FlexibleSpace();
        GUILayout.Label("EXPEDITION PAUSED", LargeCenteredLabel());
        GUILayout.Space(22f);
        if (GUILayout.Button("Resume  (Esc)", GUILayout.Height(40f)))
        {
            isPaused = false;
            Time.timeScale = 1f;
        }
        GUILayout.Space(10f);
        if (GUILayout.Button("Restart Mission", GUILayout.Height(36f))) RestartMission();
        GUILayout.Space(10f);
        if (GUILayout.Button("Main Menu", GUILayout.Height(36f))) ReturnToMainMenu();
        GUILayout.FlexibleSpace();
        GUILayout.Label("W / S Drive · A / D Steer · Space Brake · E Interact · H Helicopter", CenteredLabel());
        GUILayout.EndArea();
    }

    private void DrawResultsMenu()
    {
        DrawDimScreen();
        float width = Mathf.Min(500f, Screen.width - 32f);
        const float height = 360f;
        Rect panel = new Rect((Screen.width - width) * 0.5f, (Screen.height - height) * 0.5f, width, height);
        GUILayout.BeginArea(panel, GUI.skin.window);
        GUILayout.FlexibleSpace();
        GUILayout.Label("MISSION COMPLETE", LargeCenteredLabel());
        GUILayout.Label(MissionTitle, CenteredLabel());
        GUILayout.Space(16f);
        GUILayout.Label($"Science sites scanned     {ScansCompleted}/{RequiredScans}", CenteredLabel());
        GUILayout.Label($"Rock samples collected     {SamplesCollected}/{RequiredSamples}", CenteredLabel());
        GUILayout.Label("Data transmitted at the landing zone", CenteredLabel());
        GUILayout.Label("Rover power: Radioisotope generator", CenteredLabel());
        GUILayout.Space(18f);
        if (GUILayout.Button("Retry Mission", GUILayout.Height(40f))) RestartMission();
        GUILayout.Space(8f);
        if (GUILayout.Button("Main Menu", GUILayout.Height(36f))) ReturnToMainMenu();
        GUILayout.FlexibleSpace();
        GUILayout.EndArea();
    }

    private static void DrawDimScreen()
    {
        Color old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, 0.72f);
        GUI.DrawTexture(new Rect(0f, 0f, Screen.width, Screen.height), Texture2D.whiteTexture);
        GUI.color = old;
    }

    private static GUIStyle CenteredLabel() => new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, wordWrap = true };
    private static GUIStyle LargeCenteredLabel() => new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter, fontSize = 22, fontStyle = FontStyle.Bold, wordWrap = true };

    private void OnDisable()
    {
        if (Time.timeScale == 0f) Time.timeScale = 1f;
    }
}
