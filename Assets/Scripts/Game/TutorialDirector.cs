using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Step-by-step coach for the training level ("Landing Day"). Each step shows one short
/// instruction with its keys, and moves on as soon as the player has actually done it:
/// drive, steer, brake, cameras, launch and fly the scout, thermal lock-on, recall, scan,
/// collect, emote and transmit. Everything else on screen stays quiet.
/// </summary>
[RequireComponent(typeof(MissionProgressTracker))]
public sealed class TutorialDirector : MonoBehaviour
{
    private sealed class Step
    {
        public string Text;
        public string Hint;
        public string[] Keys;
        public Func<bool> Done;
        public bool NeedsScout;   // falls back to "launch the scout again" if it is stowed
        public float AutoSkip;    // optional steps finish on their own after this many seconds
    }

    private MissionProgressTracker mission;
    private RoverController rover;
    private RoverCameraController cameraRig;
    private MarsHelicopter helicopter;
    private RoverEmotes emotes;
    private readonly List<Step> steps = new List<Step>();

    private int index = -1;
    private float stepTime;
    private float doneFlash = -10f;
    private bool wasRunning;
    private float lastElapsed;

    // Per-step measurements.
    private Vector3 stepStartPosition;
    private float stepStartYaw, yawTravel;
    private int stepStartViews;
    private float stepStartLook;
    private bool pressedA, pressedB;

    public bool Active => mission != null && mission.IsTutorial && mission.IsMissionStarted && index >= 0 && index < steps.Count;

    private void Start()
    {
        mission = GetComponent<MissionProgressTracker>();
        rover = GetComponent<RoverController>();
        cameraRig = GetComponent<RoverCameraController>();
        helicopter = GetComponent<MarsHelicopter>();
        emotes = GetComponent<RoverEmotes>();
        BuildSteps();
    }

    private Keyboard Keys => Keyboard.current;

    private void BuildSteps()
    {
        steps.Add(new Step
        {
            Text = "Welcome to Mars. Hold W to drive forward.", Hint = "Esc pauses at any time.", Keys = new[] { "W" },
            Done = () => Flat(transform.position - stepStartPosition).magnitude > 4f
        });
        steps.Add(new Step
        {
            Text = "Steer with A and D.", Hint = "Stopped, the rover turns on the spot.", Keys = new[] { "A", "D" },
            Done = () => yawTravel > 75f
        });
        steps.Add(new Step
        {
            Text = "S reverses. Space brakes.", Hint = "Stuck on a rock? R recovers the rover.", Keys = new[] { "S", "SPACE" },
            Done = () => pressedA && pressedB
        });
        steps.Add(new Step
        {
            Text = "Press C to change camera view.", Hint = "Mastcam, chase, survey and free roam.", Keys = new[] { "C" },
            Done = () => cameraRig == null || cameraRig.ViewChanges - stepStartViews >= 2
        });
        steps.Add(new Step
        {
            Text = "Hold the right mouse button and drag to look around.", Hint = "The mouse wheel zooms.", Keys = new[] { "RMB" },
            Done = () => cameraRig == null || cameraRig.LookDistance - stepStartLook > 700f
        });
        steps.Add(new Step
        {
            Text = "Stop the rover, then press H to launch the scout helicopter.", Hint = "It charges from the sun while stowed.", Keys = new[] { "H" },
            Done = () => helicopter == null || helicopter.IsDeployed
        });
        steps.Add(new Step
        {
            Text = "Fly with W A S D. Space climbs, Ctrl sinks.", Hint = "Right-drag or the arrow keys turn and tilt the camera.",
            Keys = new[] { "W", "A", "S", "D", "SPACE", "CTRL" }, NeedsScout = true,
            Done = () => helicopter == null || (helicopter.IsFlying && helicopter.RangeFromRover > 12f)
        });
        steps.Add(new Step
        {
            Text = "F switches the thermal camera. Leave it on to see heat.", Hint = "V swaps the nose camera for a chase view.", Keys = new[] { "F" },
            NeedsScout = true, Done = () => helicopter == null || (pressedA && helicopter.ThermalOn)
        });
        steps.Add(new Step
        {
            Text = "Find a glowing heat signature and hold it in the centre to lock on.", Keys = new string[0], NeedsScout = true,
            Done = () => helicopter == null || (helicopter.SamplesFound >= 1 && helicopter.TargetsFound - helicopter.SamplesFound >= 1)
        });
        steps.Add(new Step
        {
            Text = "Press H to fly the scout home.", Hint = "Marked targets stay on your HUD.", Keys = new[] { "H" },
            Done = () => helicopter == null || !helicopter.IsDeployed
        });
        steps.Add(new Step
        {
            Text = "Drive to the marked science site and press E to scan it.", Hint = "Follow the SITE marker on the heading tape.", Keys = new[] { "E" },
            Done = () => mission.ScansCompleted >= mission.RequiredScans
        });
        steps.Add(new Step
        {
            Text = "Drive to the marked sample, stop with it just ahead, and press E.", Hint = "The arm reaches about 1.7 m.", Keys = new[] { "E" },
            Done = () => mission.SamplesCollected >= mission.RequiredSamples
        });
        steps.Add(new Step
        {
            Text = "Nice work. Celebrate: press 1.", Hint = "Keys 1 to 6 are emotes. Driving cancels them.", Keys = new[] { "1" },
            Done = () => emotes == null || emotes.Playing, AutoSkip = 14f
        });
        steps.Add(new Step
        {
            Text = "Press T to send your science home to Earth.", Keys = new[] { "T" },
            Done = () => mission.Transmitting || mission.State == MissionState.Completed
        });
    }

    private void Update()
    {
        if (mission == null) return;
        bool running = mission.IsTutorial && mission.IsMissionStarted;
        bool restarted = running && mission.Elapsed + 0.01f < lastElapsed;
        if (running && (!wasRunning || restarted)) Begin(0);
        wasRunning = running;
        lastElapsed = mission.Elapsed;
        if (!Active || Time.timeScale == 0f) return;

        // Ran ahead and launched the scout? Skip the remaining driving and camera basics.
        if (index < 5 && helicopter != null && helicopter.IsDeployed) Begin(5);
        stepTime += Time.deltaTime;
        TrackInput();
        Step step = steps[index];
        if (Time.unscaledTime - doneFlash < 0.9f) return; // let the tick show
        if (step.Done() || (step.AutoSkip > 0f && stepTime > step.AutoSkip))
        {
            doneFlash = Time.unscaledTime;
            RoverAudio.Play(Sfx.Found, 0.55f);
            Begin(index + 1);
        }
    }

    private void Begin(int next)
    {
        index = next;
        stepTime = 0f;
        stepStartPosition = transform.position;
        stepStartYaw = transform.eulerAngles.y;
        yawTravel = 0f;
        stepStartViews = cameraRig != null ? cameraRig.ViewChanges : 0;
        stepStartLook = cameraRig != null ? cameraRig.LookDistance : 0f;
        pressedA = pressedB = false;
    }

    private void TrackInput()
    {
        float yaw = transform.eulerAngles.y;
        yawTravel += Mathf.Abs(Mathf.DeltaAngle(stepStartYaw, yaw));
        stepStartYaw = yaw;
        Keyboard k = Keys;
        if (k == null) return;
        switch (index)
        {
            case 2:
                if (k.sKey.wasPressedThisFrame) pressedA = true;
                if (k.spaceKey.wasPressedThisFrame) pressedB = true;
                break;
            case 7:
                if (k.fKey.wasPressedThisFrame) pressedA = true;
                break;
        }
    }

    private static Vector3 Flat(Vector3 v) => new Vector3(v.x, 0f, v.z);

    // ---- Coach card ----------------------------------------------------------------------

    private void OnGUI()
    {
        if (!Active || Time.timeScale == 0f || mission.Transmitting) return;
        GUI.depth = -30; // above the camera HUDs and the thermal wash
        Step step = steps[index];
        bool scoutStowed = step.NeedsScout && helicopter != null && !helicopter.IsDeployed;
        string text = scoutStowed ? "Press H to launch the scout again." : step.Text;
        string[] keys = scoutStowed ? new[] { "H" } : step.Keys;
        string hint = scoutStowed ? null : step.Hint;
        if (index == 8 && !scoutStowed && helicopter != null)
            hint = $"Marked: {helicopter.SamplesFound} sample · {helicopter.TargetsFound - helicopter.SamplesFound} site. Find one of each within 22 m.";

        Vector2 v = MenuSkin.Begin();
        float width = 620f;
        float height = hint == null ? 112f : 134f;
        // Under the heading tape and cautions, clear of the interaction prompts lower down.
        Rect card = new Rect((v.x - width) * 0.5f, 150f, width, height);
        float flash = Mathf.Clamp01(1f - (Time.unscaledTime - doneFlash) / 0.9f);
        MenuSkin.Panel(card);
        if (flash > 0f) MenuSkin.Fill(card, new Color(0.4f, 1f, 0.55f, 0.18f * flash));
        MenuSkin.Label(new Rect(card.x + 20f, card.y + 10f, 300f, 20f), $"TRAINING  {index + 1}/{steps.Count}", 12, MenuSkin.Accent, TextAnchor.MiddleLeft, true);
        // Progress pips.
        for (int i = 0; i < steps.Count; i++)
            MenuSkin.Fill(new Rect(card.xMax - 20f - (steps.Count - i) * 12f, card.y + 17f, 8f, 5f), i < index ? MenuSkin.Accent : i == index ? MenuSkin.Ink : MenuSkin.AccentDim);

        MenuSkin.Label(new Rect(card.x + 20f, card.y + 34f, width - 40f, 30f), text, 19, MenuSkin.Ink, TextAnchor.MiddleLeft, true);
        float kx = card.x + 20f, ky = card.y + 72f;
        foreach (string key in keys) kx += KeyCap(new Vector2(kx, ky), key) + 8f;
        if (hint != null)
            MenuSkin.Label(new Rect(card.x + 20f, card.y + (keys.Length > 0 ? 104f : 74f), width - 40f, 20f), hint, 13, MenuSkin.InkDim);
        MenuSkin.End();
    }

    /// <summary>Draws a keyboard key; returns its width.</summary>
    private static float KeyCap(Vector2 at, string label)
    {
        GUIStyle style = MenuSkin.Text(14, TextAnchor.MiddleCenter, true);
        float w = Mathf.Max(30f, style.CalcSize(new GUIContent(label)).x + 18f);
        Rect r = new Rect(at.x, at.y, w, 26f);
        MenuSkin.Fill(new Rect(r.x, r.y + 3f, r.width, r.height), new Color(0f, 0f, 0f, 0.5f));
        MenuSkin.Fill(r, new Color(0.92f, 0.9f, 0.86f));
        MenuSkin.Label(r, label, 14, new Color(0.12f, 0.1f, 0.09f), TextAnchor.MiddleCenter, true);
        return w;
    }
}
