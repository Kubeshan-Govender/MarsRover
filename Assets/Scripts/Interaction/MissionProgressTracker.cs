using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public enum MissionState { NotStarted, Active, ReadyToReturn, Completed }

/// <summary>
/// Authoritative mission progress for the level being played: objectives, the mission clock
/// (and the dust storm on timed levels), best times, and the pause, results and failure screens.
/// The main menu and level select live in <see cref="GameFlow"/>; the HUD in <see cref="RoverHud"/>.
/// </summary>
public sealed class MissionProgressTracker : MonoBehaviour
{
    /// <summary>The game's name, shown on the main menu.</summary>
    public const string GameTitle = "Resilliance the Rover";

    [SerializeField] private MissionDefinition mission;
    [SerializeField, Min(1)] private int fallbackRequiredScans = 3;
    [SerializeField, Min(1)] private int sampleCapacity = 2;
    private readonly HashSet<string> completedScanIds = new HashSet<string>();
    private int samplesCollected;
    private bool missionStarted;
    private bool isPaused;
    private bool showControls;
    private bool usedTestShortcut; // editor F9/F10: the run does not count towards saved progress

    public MissionState State { get; private set; } = MissionState.NotStarted;
    public bool IsMissionStarted => missionStarted;
    public bool IsPaused => isPaused;
    public int ScansCompleted => completedScanIds.Count;
    public int RequiredScans => mission == null ? fallbackRequiredScans : mission.requiredScans;
    public int SamplesCollected => samplesCollected;
    public int RequiredSamples => mission == null ? sampleCapacity : mission.requiredSamples;
    public int SampleCapacity => sampleCapacity;
    public string MissionTitle => mission == null ? "First Footprints" : mission.missionTitle;
    public string Briefing => mission == null ? "Find and scan science sites, collect rock samples, then transmit your findings to Earth." : mission.briefing;
    public bool ScienceObjectivesComplete => ScansCompleted >= RequiredScans && SamplesCollected >= RequiredSamples;
    public MissionDefinition Definition => mission;
    public bool IsTutorial => mission != null && mission.tutorial;

    /// <summary>Mission clock in seconds (stops while paused and once the data is sent).</summary>
    public float Elapsed { get; private set; }
    public float TimeLimit => mission == null ? 0f : mission.timeLimitSeconds;
    public bool HasTimeLimit => TimeLimit > 0f;
    public float TimeRemaining => Mathf.Max(0f, TimeLimit - Elapsed);
    /// <summary>The clock ran out on a timed level: the mission failed.</summary>
    public bool TimedOut { get; private set; }
    /// <summary>Set when the last completion beat the level's best time.</summary>
    public bool NewRecord { get; private set; }

    private Vector3 startPosition;
    private Quaternion startRotation;
    private float baseFogDensity;
    private Color baseFogColour;
    private static readonly Color StormColour = new Color(0.55f, 0.36f, 0.22f);

    private void Awake()
    {
        State = MissionState.NotStarted;
        missionStarted = false;
        startPosition = transform.position;
        startRotation = transform.rotation;
        baseFogDensity = RenderSettings.fogDensity;
        baseFogColour = RenderSettings.fogColor;
    }

    private void Start() => Time.timeScale = 0f;

    private void Update()
    {
        if (!missionStarted || State == MissionState.Completed || Transmitting || TimedOut) return;
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null) return;
        if (keyboard.escapeKey.wasPressedThisFrame) SetPaused(!isPaused);

        if (!isPaused)
        {
            Elapsed += Time.deltaTime;
            if (HasTimeLimit)
            {
                UpdateStorm();
                if (Elapsed >= TimeLimit) { TimeOut(); return; }
            }
        }
#if UNITY_EDITOR
        // Editor-only test shortcut: F9 completes the science objectives (never in builds).
        if (keyboard.f9Key.wasPressedThisFrame)
        {
            usedTestShortcut = true;
            for (int i = 0; i < RequiredScans; i++) completedScanIds.Add("debug_" + i);
            samplesCollected = RequiredSamples;
            UpdateState();
        }
        // F10 parks the rover in front of the nearest sample, ready to collect it.
        if (keyboard.f10Key.wasPressedThisFrame)
        {
            SamplePickupInteractable nearest = null;
            float best = float.MaxValue;
            foreach (SamplePickupInteractable s in FindObjectsByType<SamplePickupInteractable>(FindObjectsInactive.Exclude))
            {
                float d = (s.transform.position - transform.position).sqrMagnitude;
                if (s.IsAvailable && d < best) { best = d; nearest = s; }
            }
            RoverController rover = GetComponent<RoverController>();
            if (nearest != null && rover != null)
            {
                Vector3 to = nearest.transform.position - transform.position;
                to.y = 0f;
                Vector3 spot = nearest.transform.position - to.normalized * 2.9f;
                Terrain terrain = Terrain.activeTerrain;
                if (terrain != null) spot.y = terrain.SampleHeight(spot) + terrain.transform.position.y + 0.55f;
                rover.ResetMechanicalAssembly(spot, Quaternion.LookRotation(to.normalized, Vector3.up));
            }
        }
#endif
        if (!isPaused && keyboard.tKey.wasPressedThisFrame)
        {
            bool sent = TryTransmit(out string result);
            RoverAudio.Play(sent ? Sfx.Click : Sfx.Error, 0.7f);
            RoverInteractor interactor = GetComponent<RoverInteractor>();
            if (interactor != null && !sent) interactor.ShowFeedback(result);
        }
    }

    private void SetPaused(bool paused)
    {
        isPaused = paused;
        showControls = false;
        Time.timeScale = paused ? 0f : 1f;
    }

    public void Configure(MissionDefinition definition) => mission = definition;

    /// <summary>Starts a level from the main menu (or restarts the current one).</summary>
    public void BeginLevel(MissionDefinition definition)
    {
        if (definition != null) mission = definition;
        ResetProgressAndWorld();
        missionStarted = true;
        State = MissionState.Active;
        SetPaused(false);
        CameraBootEffect.Play(); // camera static, then "signal locked" and the start chime
    }

    /// <summary>Starts the currently configured mission.</summary>
    public void StartMission() => BeginLevel(mission);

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

    /// <summary>True while the uplink cutscene is sending the data to Earth.</summary>
    public bool Transmitting { get; private set; }

    /// <summary>
    /// Sends the science data from wherever the rover is: up to the relay orbiter, which
    /// forwards it to mission control on Earth. Completes the mission when the cutscene ends.
    /// </summary>
    public bool TryTransmit(out string result)
    {
        if (State == MissionState.Completed || Transmitting)
        {
            result = "Data already sent.";
            return false;
        }
        if (!missionStarted || TimedOut)
        {
            result = "No mission in progress.";
            return false;
        }
        if (!ScienceObjectivesComplete)
        {
            result = $"Not enough science yet · scans {ScansCompleted}/{RequiredScans} · samples {SamplesCollected}/{RequiredSamples}";
            return false;
        }
        MarsHelicopter helicopter = GetComponent<MarsHelicopter>();
        if (helicopter != null && helicopter.IsDeployed)
        {
            result = "Bring the scout home first (H).";
            return false;
        }
        CommsRangeMonitor comms = GetComponent<CommsRangeMonitor>();
        if (comms != null && (comms.CutscenePlaying || comms.Signal < 0.5f))
        {
            result = "Uplink too weak · drive back towards the survey area.";
            return false;
        }
        RoverInstrumentArm arm = GetComponent<RoverInstrumentArm>();
        if (arm != null && arm.IsBusy)
        {
            result = "Wait for the arm to stow.";
            return false;
        }

        isPaused = false;
        Time.timeScale = 1f;
        RoverController controller = GetComponent<RoverController>();
        if (controller != null) controller.StopForMissionCompletion();
        DataUplinkCutscene uplink = GetComponent<DataUplinkCutscene>();
        result = "Transmitting...";
        if (uplink == null)
        {
            RoverAudio.Play(Sfx.MissionComplete);
            CompleteMission();
            return true;
        }
        Transmitting = true;
        FreeCursor(); // a right-drag look may have locked it; the cutscene keeps the camera until the results
        uplink.Play(CompleteMission);
        return true;
    }

    private void CompleteMission()
    {
        Transmitting = false;
        State = MissionState.Completed;
        RoverController controller = GetComponent<RoverController>();
        if (controller != null) controller.StopForMissionCompletion();
        NewRecord = mission != null && !usedTestShortcut && LevelCatalog.RecordCompletion(mission.missionId, Elapsed);
    }

    private void TimeOut()
    {
        TimedOut = true;
        RoverController controller = GetComponent<RoverController>();
        if (controller != null) controller.StopForMissionCompletion();
        RoverAudio.Play(Sfx.SignalLost);
        Time.timeScale = 0f;
    }

    /// <summary>Timed levels: the haze thickens and browns as the storm front arrives.</summary>
    private void UpdateStorm()
    {
        if (mission == null || !mission.dustStorm || !RenderSettings.fog) return;
        float storm = Mathf.Clamp01(Elapsed / TimeLimit);
        float k = storm * storm;
        RenderSettings.fogDensity = baseFogDensity * Mathf.Lerp(1f, 5f, k);
        RenderSettings.fogColor = Color.Lerp(baseFogColour, StormColour, k * 0.8f);
    }

    private void ResetStorm()
    {
        RenderSettings.fogDensity = baseFogDensity;
        RenderSettings.fogColor = baseFogColour;
    }

    /// <summary>Retries the level being played.</summary>
    public void RestartMission() => BeginLevel(mission);

    public void ReturnToMainMenu()
    {
        ResetProgressAndWorld();
        missionStarted = false;
        isPaused = false;
        showControls = false;
        State = MissionState.NotStarted;
        Time.timeScale = 0f;
    }

    private void ResetProgressAndWorld()
    {
        DataUplinkCutscene uplink = GetComponent<DataUplinkCutscene>();
        if (uplink != null) uplink.Release(); // back from mission control to Mars
        Transmitting = false;
        TimedOut = false;
        NewRecord = false;
        usedTestShortcut = false;
        Elapsed = 0f;
        ResetStorm();
        completedScanIds.Clear();
        samplesCollected = 0;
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
        RoverCameraController cameraRig = GetComponent<RoverCameraController>();
        if (cameraRig != null) cameraRig.ResetToMastView();
        Physics.SyncTransforms();
    }

    private void UpdateState()
    {
        if (State != MissionState.Completed)
            State = ScienceObjectivesComplete ? MissionState.ReadyToReturn : MissionState.Active;
    }

    /// <summary>What to do next, kept short for the HUD. Targets are found by the scout's thermal scan.</summary>
    public string ObjectiveText()
    {
        if (ScienceObjectivesComplete) return "TRANSMIT TO EARTH";
        bool needScans = ScansCompleted < RequiredScans;
        bool needSamples = SamplesCollected < RequiredSamples;
        MarsHelicopter helicopter = GetComponent<MarsHelicopter>();
        if (helicopter == null) return needScans ? "SCAN SCIENCE SITES" : "COLLECT SAMPLES";
        if (needSamples && helicopter.HasMarkedTargets(samples: true)) return "COLLECT MARKED SAMPLE";
        if (needScans && helicopter.HasMarkedTargets(samples: false)) return "SCAN MARKED SITE";
        return helicopter.TargetsFound == 0 ? "SCOUT FOR TARGETS" : "SCOUT FURTHER";
    }

    private void OnGUI()
    {
        // Before a level starts, GameFlow owns the screen (intro and main menu).
        if (!missionStarted && State != MissionState.Completed) return;
        GUI.depth = -50;
        if (TimedOut || isPaused || State == MissionState.Completed) FreeCursor();

        if (TimedOut)
        {
            DrawFailedMenu();
            return;
        }

        if (State == MissionState.Completed)
        {
            DataUplinkCutscene uplink = GetComponent<DataUplinkCutscene>();
            if (uplink != null && uplink.HoldingResults)
            {
                // The results are on mission control's big screen; just offer the buttons.
                DrawResultsButtons();
                return;
            }
            DrawResultsMenu();
            return;
        }

        if (Transmitting) return; // the uplink cutscene has the screen
        if (isPaused) DrawPauseMenu();
    }

    private int NextLevelIndex()
    {
        int index = mission == null ? -1 : LevelCatalog.IndexOf(mission.missionId);
        return index >= 0 && index + 1 < LevelCatalog.Levels.Count ? index + 1 : -1;
    }

    private void PlayNextLevel()
    {
        int next = NextLevelIndex();
        if (next >= 0) BeginLevel(LevelCatalog.Levels[next]);
    }

    private void DrawPauseMenu()
    {
        Vector2 v = MenuSkin.Begin();
        MenuSkin.Dim(0.6f);
        if (showControls)
        {
            DrawControlsCard(v);
            MenuSkin.End();
            return;
        }
        Rect panel = new Rect((v.x - 360f) * 0.5f, (v.y - 400f) * 0.5f, 360f, 400f);
        MenuSkin.Panel(panel);
        MenuSkin.Label(new Rect(panel.x, panel.y + 24f, panel.width, 30f), "PAUSED", 26, MenuSkin.Ink, TextAnchor.MiddleCenter, true);
        MenuSkin.Label(new Rect(panel.x, panel.y + 56f, panel.width, 20f), MissionTitle.ToUpperInvariant(), 13, MenuSkin.Accent, TextAnchor.MiddleCenter, true);
        float x = panel.x + 40f, w = panel.width - 80f, y = panel.y + 100f;
        if (MenuSkin.Button(new Rect(x, y, w, 46f), "Resume", true)) SetPaused(false);
        y += 58f;
        if (MenuSkin.Button(new Rect(x, y, w, 40f), "Restart Mission")) RestartMission();
        y += 50f;
        if (MenuSkin.Button(new Rect(x, y, w, 40f), "Controls")) showControls = true;
        y += 50f;
        if (MenuSkin.Button(new Rect(x, y, w, 40f), "Main Menu")) ReturnToMainMenu();
        y += 50f;
        if (MenuSkin.Button(new Rect(x, y, w, 40f), "Quit Game")) QuitGame();
        MenuSkin.End();
    }

    /// <summary>A compact key reference, only on request from the pause menu.</summary>
    private void DrawControlsCard(Vector2 v)
    {
        string[,] rows =
        {
            { "W / S", "Drive / reverse" }, { "A / D", "Steer" }, { "Space", "Brake" }, { "E", "Scan / collect" },
            { "C", "Camera view" }, { "Right-drag", "Look around" }, { "H", "Launch / recall scout" }, { "T", "Transmit" },
            { "R", "Recover rover" }, { "1 – 6", "Emotes" },
            { "Scout: W A S D", "Fly" }, { "Scout: Space / Ctrl", "Climb / sink" }, { "Scout: F", "Thermal camera" }, { "Scout: V", "Nose / chase view" },
        };
        int n = rows.GetLength(0);
        float height = 120f + n * 26f;
        Rect panel = new Rect((v.x - 460f) * 0.5f, (v.y - height) * 0.5f, 460f, height);
        MenuSkin.Panel(panel);
        MenuSkin.Label(new Rect(panel.x, panel.y + 18f, panel.width, 30f), "CONTROLS", 22, MenuSkin.Ink, TextAnchor.MiddleCenter, true);
        for (int i = 0; i < n; i++)
        {
            float y = panel.y + 60f + i * 26f;
            MenuSkin.Label(new Rect(panel.x + 40f, y, 180f, 24f), rows[i, 0], 15, MenuSkin.Accent, TextAnchor.MiddleLeft, true);
            MenuSkin.Label(new Rect(panel.x + 220f, y, 220f, 24f), rows[i, 1], 15, MenuSkin.Ink);
        }
        if (MenuSkin.Button(new Rect(panel.x + 140f, panel.yMax - 54f, 180f, 38f), "Back")) showControls = false;
    }

    private void DrawResultsButtons()
    {
        Vector2 v = MenuSkin.Begin();
        bool hasNext = NextLevelIndex() >= 0;
        const float bw = 190f, h = 44f, gap = 14f;
        int count = hasNext ? 4 : 3;
        float total = bw * count + gap * (count - 1);
        float x = (v.x - total) * 0.5f, y = v.y - h - 28f;
        if (hasNext)
        {
            if (MenuSkin.Button(new Rect(x, y, bw, h), "Next Mission", true)) PlayNextLevel();
            x += bw + gap;
        }
        if (MenuSkin.Button(new Rect(x, y, bw, h), "Retry", !hasNext)) RestartMission();
        x += bw + gap;
        if (MenuSkin.Button(new Rect(x, y, bw, h), "Main Menu")) ReturnToMainMenu();
        x += bw + gap;
        if (MenuSkin.Button(new Rect(x, y, bw, h), "Quit Game")) QuitGame();
        MenuSkin.End();
    }

    private void DrawResultsMenu()
    {
        Vector2 v = MenuSkin.Begin();
        MenuSkin.Dim(0.65f);
        Rect panel = new Rect((v.x - 440f) * 0.5f, (v.y - 380f) * 0.5f, 440f, 380f);
        MenuSkin.Panel(panel);
        MenuSkin.Label(new Rect(panel.x, panel.y + 26f, panel.width, 34f), "MISSION COMPLETE", 28, MenuSkin.Ink, TextAnchor.MiddleCenter, true);
        MenuSkin.Label(new Rect(panel.x, panel.y + 62f, panel.width, 20f), MissionTitle.ToUpperInvariant(), 14, MenuSkin.Accent, TextAnchor.MiddleCenter, true);
        DrawStats(new Rect(panel.x, panel.y + 100f, panel.width, 90f));
        float x = panel.x + 50f, w = panel.width - 100f, y = panel.y + 210f;
        bool hasNext = NextLevelIndex() >= 0;
        if (hasNext)
        {
            if (MenuSkin.Button(new Rect(x, y, w, 44f), "Next Mission", true)) PlayNextLevel();
            y += 54f;
        }
        if (MenuSkin.Button(new Rect(x, y, w, 40f), "Retry", !hasNext)) RestartMission();
        y += 50f;
        if (MenuSkin.Button(new Rect(x, y, w, 40f), "Main Menu")) ReturnToMainMenu();
        MenuSkin.End();
    }

    private void DrawStats(Rect r)
    {
        float third = r.width / 3f;
        void Stat(int i, string value, string caption, Color c)
        {
            MenuSkin.Label(new Rect(r.x + third * i, r.y, third, 36f), value, 28, c, TextAnchor.MiddleCenter, true);
            MenuSkin.Label(new Rect(r.x + third * i, r.y + 38f, third, 18f), caption, 12, MenuSkin.InkDim, TextAnchor.MiddleCenter, true);
        }
        Stat(0, FlightHud.Clock(Elapsed), NewRecord ? "NEW BEST" : "TIME", NewRecord ? MenuSkin.Accent : MenuSkin.Ink);
        Stat(1, $"{ScansCompleted}/{RequiredScans}", "SCANS", MenuSkin.Ink);
        Stat(2, $"{SamplesCollected}/{RequiredSamples}", "SAMPLES", MenuSkin.Ink);
    }

    private void DrawFailedMenu()
    {
        Vector2 v = MenuSkin.Begin();
        MenuSkin.Fill(new Rect(0f, 0f, v.x, v.y), new Color(0.25f, 0.13f, 0.06f, 0.85f));
        Rect panel = new Rect((v.x - 440f) * 0.5f, (v.y - 300f) * 0.5f, 440f, 300f);
        MenuSkin.Panel(panel);
        MenuSkin.Label(new Rect(panel.x, panel.y + 28f, panel.width, 34f), "UPLINK LOST", 28, MenuSkin.Ink, TextAnchor.MiddleCenter, true);
        MenuSkin.Label(new Rect(panel.x + 30f, panel.y + 70f, panel.width - 60f, 44f),
            "The storm reached the rover before the data got home.", 15, MenuSkin.InkDim, TextAnchor.MiddleCenter, false, true);
        MenuSkin.Label(new Rect(panel.x, panel.y + 120f, panel.width, 20f),
            $"SCANS {ScansCompleted}/{RequiredScans}   ·   SAMPLES {SamplesCollected}/{RequiredSamples}", 13, MenuSkin.Accent, TextAnchor.MiddleCenter, true);
        float x = panel.x + 50f, w = panel.width - 100f;
        if (MenuSkin.Button(new Rect(x, panel.y + 166f, w, 44f), "Retry", true)) RestartMission();
        if (MenuSkin.Button(new Rect(x, panel.y + 220f, w, 40f), "Main Menu")) ReturnToMainMenu();
        MenuSkin.End();
    }

    /// <summary>Unlocks and shows the mouse cursor for menus.</summary>
    public static void FreeCursor()
    {
        if (Cursor.lockState != CursorLockMode.None) Cursor.lockState = CursorLockMode.None;
        if (!Cursor.visible) Cursor.visible = true;
    }

    public static void QuitGame()
    {
#if UNITY_EDITOR
        UnityEditor.EditorApplication.isPlaying = false;
#else
        Application.Quit();
#endif
    }

    private void OnDisable()
    {
        ResetStorm();
        if (Time.timeScale == 0f) Time.timeScale = 1f;
    }
}
