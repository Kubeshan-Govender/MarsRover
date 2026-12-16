using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The rover's solar-powered scout helicopter. It rides on the rover's rear deck and charges
/// its battery from its solar panel. Press H (with the rover stopped) and it spins up, climbs
/// to survey altitude above the rover and runs a thermal scan: the camera switches to its
/// downward heat-map view and a sweep ring spreads out across the ground, lighting up the
/// heat signatures of rock samples and science sites within range. It then flies back and
/// lands on the deck. Targets it has found stay marked on screen in every camera view,
/// which is how the player finds the samples (there are no flags in the world).
///
/// Flying drains the battery. The helicopter always keeps enough charge to get home: when the
/// battery falls to what the return flight needs, it ends the scan and comes back.
/// </summary>
[RequireComponent(typeof(RoverController))]
public sealed class MarsHelicopter : MonoBehaviour
{
    [Header("Thermal survey")]
    [SerializeField, Min(5f)] private float scanAltitude = 30f;
    [SerializeField, Min(5f), Tooltip("Ground distance from the rover the thermal camera can resolve targets.")]
    private float scanRadius = 26f;
    [SerializeField, Min(1f)] private float scanSeconds = 7f;
    [SerializeField, Min(0.5f)] private float climbSpeed = 5f;
    [SerializeField, Min(0.5f)] private float cruiseSpeed = 7f;

    [Header("Solar battery (percent)")]
    [SerializeField, Range(0f, 100f)] private float startCharge = 100f;
    [SerializeField, Min(0f), Tooltip("Charge gained per second from the solar panel while parked on the rover.")]
    private float solarChargePerSecond = 1.25f;
    [SerializeField, Min(0f), Tooltip("Charge used per second in flight.")]
    private float flightDrainPerSecond = 2.6f;
    [SerializeField, Range(0f, 100f)] private float minLaunchCharge = 35f;
    [SerializeField, Min(0f), Tooltip("Extra charge kept back on top of what the flight home needs.")]
    private float reserveMargin = 4f;

    private enum Phase { Docked, SpinUp, Climb, Scan, Return, Land, SpinDown }

    private static readonly Vector3 DockLocal = new Vector3(0.35f, 1.12f, -0.72f);
    private const float ModelScale = 1.25f;
    private const float SpinTime = 1.5f;      // rotors spinning up or down on the deck
    private const float LandHeight = 2f;      // final vertical descent onto the deck
    private const float LandSpeed = 0.9f;
    private const float RotorDegreesPerSecond = 1500f;
    private const float StaticFlashTime = 0.45f;

    private sealed class Target
    {
        public InteractableBehaviour Interactable;
        public bool IsSample;
        public bool Revealed;
        public float RevealedAt;
        public bool Available => Interactable != null && Interactable.gameObject.activeInHierarchy && Interactable.IsAvailable;
        public Vector3 Position => Interactable.transform.position;
    }

    private RoverController rover;
    private RoverCameraController cameraRig;
    private CommsRangeMonitor comms;
    private RoverInstrumentArm arm;
    private RoverEmotes emotes;
    private RoverInteractor interactor;
    private MissionProgressTracker mission;
    private Camera cam;

    private Transform heli, rotorUpper, rotorLower;
    private readonly List<Target> targets = new List<Target>();

    private Phase phase = Phase.Docked;
    private float phaseTime;
    private float rotorSpeed;   // 0..1
    private float rotorAngle;
    private Vector3 scanCentre;
    private float scanTime;
    private float scanEndTime = -100f;
    private bool returningForBattery;
    private float staticFlashUntil = -100f;
    private float bob;

    private static Texture2D white, heat, legend;
    private GUIStyle titleStyle, textStyle, labelStyle, markerStyle;

    /// <summary>Battery charge, 0 to 100.</summary>
    public float Charge { get; private set; }
    public bool Flying => phase != Phase.Docked;
    public bool ScanViewActive => phase == Phase.Scan;
    public int TargetsFound { get { int n = 0; foreach (Target t in targets) if (t.Revealed) n++; return n; } }
    public int SamplesFound { get { int n = 0; foreach (Target t in targets) if (t.Revealed && t.IsSample) n++; return n; } }

    /// <summary>True if a found sample (or science site) is still waiting to be collected (or scanned).</summary>
    public bool HasMarkedTargets(bool samples)
    {
        foreach (Target t in targets)
            if (t.Revealed && t.IsSample == samples && t.Available) return true;
        return false;
    }

    private void Awake()
    {
        rover = GetComponent<RoverController>();
        Charge = startCharge;
    }

    private void Start()
    {
        cameraRig = GetComponent<RoverCameraController>();
        comms = GetComponent<CommsRangeMonitor>();
        arm = GetComponent<RoverInstrumentArm>();
        emotes = GetComponent<RoverEmotes>();
        interactor = GetComponent<RoverInteractor>();
        mission = GetComponent<MissionProgressTracker>();
        cam = cameraRig != null && cameraRig.ViewCamera != null ? cameraRig.ViewCamera : Camera.main;
        BuildHelicopter();
        FindTargets();
    }

    private void OnDestroy()
    {
        if (heli != null) Destroy(heli.gameObject);
    }

    private void FindTargets()
    {
        targets.Clear();
        foreach (SamplePickupInteractable s in FindObjectsByType<SamplePickupInteractable>(FindObjectsInactive.Include))
            targets.Add(new Target { Interactable = s, IsSample = true });
        foreach (ScanSiteInteractable s in FindObjectsByType<ScanSiteInteractable>(FindObjectsInactive.Include))
            targets.Add(new Target { Interactable = s, IsSample = false });
    }

    /// <summary>Lands the helicopter back on the deck with a full battery and forgets what it found.</summary>
    public void ResetForMission()
    {
        if (phase == Phase.Scan) ExitScanView();
        SetPhase(Phase.Docked);
        rotorSpeed = 0f;
        returningForBattery = false;
        Charge = startCharge;
        scanEndTime = -100f;
        foreach (Target t in targets) t.Revealed = false;
        Dock();
        RoverAudio.SetLoop(Loop.Rotor, 0f);
    }

    // ---- Flight --------------------------------------------------------------------------

    private void Update()
    {
        if (heli == null || Time.timeScale == 0f) return;
        float dt = Time.deltaTime;
        phaseTime += dt;

        Keyboard keyboard = Keyboard.current;
        bool hPressed = keyboard != null && keyboard.hKey.wasPressedThisFrame
            && mission != null && mission.IsMissionStarted && mission.State != MissionState.Completed;

        // Battery: solar charging on the deck, draining while the rotors turn.
        if (phase == Phase.Docked)
            Charge = Mathf.Min(100f, Charge + solarChargePerSecond * dt);
        else
            Charge = Mathf.Max(0f, Charge - flightDrainPerSecond * rotorSpeed * dt);

        switch (phase)
        {
            case Phase.Docked:
                if (hPressed) TryLaunch();
                break;

            case Phase.SpinUp:
                rotorSpeed = Mathf.Clamp01(phaseTime / SpinTime);
                if (phaseTime >= SpinTime)
                {
                    heli.SetParent(null, true);
                    scanCentre = transform.position;
                    SetPhase(Phase.Climb);
                }
                break;

            case Phase.Climb:
            {
                Vector3 hover = HoverPoint();
                // Lift straight off the deck first, then climb towards the survey point.
                Vector3 goal = heli.position.y < DockWorld().y + LandHeight ? heli.position + Vector3.up * 5f : hover;
                Fly(goal, climbSpeed, dt);
                if (Vector3.Distance(heli.position, hover) < 0.2f) EnterScanView();
                else if (hPressed || NeedsToReturn()) BeginReturn(!hPressed);
                break;
            }

            case Phase.Scan:
            {
                Vector3 hover = HoverPoint() + Vector3.up * (Mathf.Sin(Time.time * 1.3f) * 0.25f);
                Fly(hover, 1.5f, dt);
                heli.rotation = Quaternion.Euler(0f, heli.eulerAngles.y + 6f * dt, 0f);
                float previous = scanTime;
                scanTime = Mathf.Min(scanTime + dt, scanSeconds);
                RevealTargets(SweepRadius(scanTime));
                if (previous < scanSeconds && scanTime >= scanSeconds) OnSweepComplete();
                bool done = scanTime >= scanSeconds && phaseTime >= scanSeconds + 1.6f;
                if (done || hPressed) BeginReturn(false);
                else if (NeedsToReturn()) BeginReturn(true);
                break;
            }

            case Phase.Return:
            {
                Vector3 above = DockWorld() + Vector3.up * LandHeight;
                Fly(above, cruiseSpeed, dt);
                if (Vector3.Distance(heli.position, above) < 0.15f) SetPhase(Phase.Land);
                break;
            }

            case Phase.Land:
            {
                // Follow the deck down, matching the rover's heading.
                Vector3 dock = DockWorld();
                Vector3 p = heli.position;
                Vector3 overDock = new Vector3(dock.x, p.y, dock.z);
                p = Vector3.MoveTowards(overDock, dock, LandSpeed * dt);
                heli.position = p;
                heli.rotation = Quaternion.Slerp(heli.rotation, transform.rotation, 1f - Mathf.Exp(-4f * dt));
                if (Vector3.Distance(p, dock) < 0.01f)
                {
                    Dock();
                    RoverAudio.Play(Sfx.Land, 0.5f);
                    SetPhase(Phase.SpinDown);
                }
                break;
            }

            case Phase.SpinDown:
                rotorSpeed = 1f - Mathf.Clamp01(phaseTime / SpinTime);
                if (phaseTime >= SpinTime)
                {
                    rotorSpeed = 0f;
                    SetPhase(Phase.Docked);
                    if (returningForBattery && interactor != null)
                        interactor.ShowFeedback($"Helicopter docked. Solar charging: {Charge:0}%.");
                    returningForBattery = false;
                }
                break;
        }

        // Spin the coaxial rotors in opposite directions.
        rotorAngle = Mathf.Repeat(rotorAngle + rotorSpeed * RotorDegreesPerSecond * dt, 360f);
        if (rotorUpper != null) rotorUpper.localRotation = Quaternion.Euler(0f, rotorAngle, 0f);
        if (rotorLower != null) rotorLower.localRotation = Quaternion.Euler(0f, -rotorAngle * 0.97f + 90f, 0f);
        UpdateRotorSound();
    }

    private void TryLaunch()
    {
        string reason = null;
        if (Charge < minLaunchCharge)
            reason = $"Helicopter battery {Charge:0}%. It needs {minLaunchCharge:0}% to fly. Charging from the sun...";
        else if (rover.SpeedKph > 1f) reason = "Stop the rover before launching the helicopter.";
        else if (rover.CinematicHold || (comms != null && (comms.CutscenePlaying || comms.Signal < 1f)))
            reason = "Uplink too weak to fly the helicopter. Drive back into range.";
        else if (arm != null && arm.IsBusy) reason = "Wait for the instrument arm to stow.";
        else if (emotes != null && emotes.Playing) reason = "Finish the emote before launching the helicopter.";

        if (reason != null)
        {
            RoverAudio.Play(Sfx.Error, 0.6f);
            if (interactor != null) interactor.ShowFeedback(reason);
            return;
        }
        RoverAudio.Play(Sfx.Click, 0.7f);
        if (interactor != null) interactor.ShowFeedback("Scout helicopter launching. Thermal scan in progress.");
        scanTime = 0f;
        SetPhase(Phase.SpinUp);
    }

    private void BeginReturn(bool lowBattery)
    {
        if (phase == Phase.Scan) ExitScanView();
        if (lowBattery && !returningForBattery)
        {
            RoverAudio.Play(Sfx.WarningBeep, 0.8f);
            if (interactor != null) interactor.ShowFeedback("Helicopter battery low. Returning to the rover.");
        }
        returningForBattery |= lowBattery;
        SetPhase(Phase.Return);
    }

    /// <summary>True once the battery holds only what the flight home needs (plus a margin).</summary>
    private bool NeedsToReturn()
    {
        Vector3 above = DockWorld() + Vector3.up * LandHeight;
        float seconds = Vector3.Distance(heli.position, above) / cruiseSpeed + LandHeight / LandSpeed + SpinTime * 0.5f;
        return Charge <= seconds * flightDrainPerSecond + reserveMargin;
    }

    private void SetPhase(Phase next)
    {
        phase = next;
        phaseTime = 0f;
    }

    private void Fly(Vector3 goal, float speed, float dt)
    {
        Vector3 before = heli.position;
        heli.position = Vector3.MoveTowards(before, goal, speed * dt);
        // Lean into the direction of travel, like a real multirotor.
        Vector3 v = (heli.position - before) / Mathf.Max(dt, 1e-4f);
        Vector3 flat = new Vector3(v.x, 0f, v.z);
        float yaw = heli.eulerAngles.y;
        Quaternion lean = flat.sqrMagnitude > 0.01f
            ? Quaternion.AngleAxis(Mathf.Clamp(flat.magnitude * 2.2f, 0f, 14f), Vector3.Cross(Vector3.up, flat.normalized))
            : Quaternion.identity;
        Quaternion target = lean * Quaternion.Euler(0f, yaw, 0f);
        heli.rotation = Quaternion.Slerp(heli.rotation, target, 1f - Mathf.Exp(-5f * dt));
    }

    private Vector3 DockWorld() => transform.TransformPoint(DockLocal);

    private Vector3 HoverPoint() => new Vector3(scanCentre.x, GroundHeight(scanCentre) + scanAltitude, scanCentre.z);

    private static float GroundHeight(Vector3 p)
    {
        Terrain terrain = Terrain.activeTerrain;
        return terrain == null ? p.y : terrain.SampleHeight(p) + terrain.transform.position.y;
    }

    private void Dock()
    {
        if (heli == null) return;
        heli.SetParent(transform, false);
        heli.localPosition = DockLocal;
        heli.localRotation = Quaternion.identity;
        heli.localScale = Vector3.one * ModelScale / Mathf.Max(0.0001f, transform.lossyScale.x);
    }

    // ---- Thermal scan --------------------------------------------------------------------

    private float SweepRadius(float time) => scanRadius * Mathf.SmoothStep(0f, 1f, time / scanSeconds);

    private void EnterScanView()
    {
        SetPhase(Phase.Scan);
        scanTime = 0f;
        rover.CinematicHold = true; // hold the brakes while the operator watches the feed
        if (cameraRig != null) cameraRig.CinematicOverride = true;
        staticFlashUntil = Time.unscaledTime + StaticFlashTime;
        RoverAudio.Play(Sfx.CameraStatic, 0.35f);
    }

    private void ExitScanView()
    {
        rover.CinematicHold = false;
        if (cameraRig != null) cameraRig.CinematicOverride = false;
        staticFlashUntil = Time.unscaledTime + StaticFlashTime;
        scanEndTime = Time.time;
    }

    private void RevealTargets(float radius)
    {
        foreach (Target t in targets)
        {
            if (t.Revealed || t.Interactable == null || !t.Available) continue;
            Vector3 d = t.Position - scanCentre;
            float distance = new Vector2(d.x, d.z).magnitude;
            if (distance > radius || distance > scanRadius) continue;
            t.Revealed = true;
            t.RevealedAt = Time.time;
            RoverAudio.Play(Sfx.Found, t.IsSample ? 0.8f : 0.55f);
        }
    }

    private void OnSweepComplete()
    {
        int found = 0, samples = 0;
        foreach (Target t in targets)
            if (t.Revealed && t.Available) { found++; if (t.IsSample) samples++; }
        RoverAudio.Play(found > 0 ? Sfx.ScanComplete : Sfx.Click, 0.7f);
        if (interactor != null)
            interactor.ShowFeedback(found == 0
                ? "Thermal scan complete. Nothing in range. Drive somewhere new and scan again."
                : $"Thermal scan complete. {samples} sample(s) and {found - samples} science site(s) marked.");
    }

    private void LateUpdate()
    {
        if (phase != Phase.Scan || cam == null || Time.timeScale == 0f) return;
        // Look straight down from under the body. The top of the screen is the rover's heading.
        Vector3 forward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
        if (forward.sqrMagnitude < 0.01f) forward = Vector3.forward;
        cam.transform.SetPositionAndRotation(heli.position - Vector3.up * 0.3f,
            Quaternion.LookRotation(Vector3.down, forward.normalized));
        float height = Mathf.Max(5f, heli.position.y - GroundHeight(scanCentre));
        cam.fieldOfView = 2f * Mathf.Atan(scanRadius * 1.1f / height) * Mathf.Rad2Deg;
    }

    private void UpdateRotorSound()
    {
        if (rotorSpeed <= 0f)
        {
            RoverAudio.SetLoop(Loop.Rotor, 0f);
            return;
        }
        float near = 1f;
        if (phase != Phase.Scan && cam != null)
            near = Mathf.Lerp(1f, 0.25f, Mathf.InverseLerp(4f, 40f, Vector3.Distance(cam.transform.position, heli.position)));
        RoverAudio.SetLoop(Loop.Rotor, rotorSpeed * 0.55f * near, 0.6f + 0.45f * rotorSpeed);
    }

    // ---- Model ---------------------------------------------------------------------------

    /// <summary>A small coaxial Mars helicopter: boxy body on four legs, two rotors, solar panel on top.</summary>
    private void BuildHelicopter()
    {
        Material[] rp = rover.Palette;
        var materials = new Material[RoverLook.SlotCount + 1];
        for (int i = 0; i < RoverLook.SlotCount; i++) materials[i] = rp[i];
        int Solar = RoverLook.SlotCount;
        materials[Solar] = RoverLook.MakeMaterial("Helicopter Solar Cells", new Color(0.05f, 0.08f, 0.2f), 0.6f, 0.85f);
        Matrix4x4 m = Matrix4x4.identity;

        heli = new GameObject("Scout Helicopter").transform;

        var body = new ProceduralMeshKit(materials.Length);
        // Insulated fuselage with a dark avionics band and a downward camera.
        body.Box(RoverLook.Gold, Matrix4x4.TRS(new Vector3(0f, 0.3f, 0f), Quaternion.identity, new Vector3(0.2f, 0.15f, 0.18f)));
        body.Box(RoverLook.Body, Matrix4x4.TRS(new Vector3(0f, 0.385f, 0f), Quaternion.identity, new Vector3(0.21f, 0.025f, 0.19f)));
        body.Box(RoverLook.Dark, Matrix4x4.TRS(new Vector3(0f, 0.22f, 0f), Quaternion.identity, new Vector3(0.21f, 0.02f, 0.19f)));
        body.Box(RoverLook.Lens, Matrix4x4.TRS(new Vector3(0f, 0.215f, 0.05f), Quaternion.identity, new Vector3(0.04f, 0.02f, 0.04f)));
        // Four splayed legs with round feet.
        for (int i = 0; i < 4; i++)
        {
            Quaternion around = Quaternion.Euler(0f, 45f + i * 90f, 0f);
            Vector3 hip = around * new Vector3(0f, 0.24f, 0.1f);
            Vector3 foot = around * new Vector3(0f, 0.015f, 0.3f);
            body.Tube(RoverLook.Metal, m, hip, foot, 0.007f, 6);
            body.Cylinder(RoverLook.Dark, Matrix4x4.TRS(foot, Quaternion.identity, new Vector3(0.05f, 0.012f, 0.05f)), 10);
        }
        // Mast through both rotor hubs to the solar panel.
        body.Tube(RoverLook.Metal, m, new Vector3(0f, 0.39f, 0f), new Vector3(0f, 0.8f, 0f), 0.012f, 8);
        body.Cylinder(RoverLook.Dark, Matrix4x4.TRS(new Vector3(0f, 0.5f, 0f), Quaternion.identity, new Vector3(0.07f, 0.05f, 0.07f)), 12);
        body.Box(RoverLook.Metal, Matrix4x4.TRS(new Vector3(0f, 0.805f, 0f), Quaternion.identity, new Vector3(0.36f, 0.01f, 0.2f)));
        body.Box(Solar, Matrix4x4.TRS(new Vector3(0f, 0.813f, 0f), Quaternion.identity, new Vector3(0.34f, 0.008f, 0.18f)));
        body.ToGameObject("Fuselage", heli, materials);

        rotorLower = BuildRotor("Lower Rotor", 0.56f, materials);
        rotorUpper = BuildRotor("Upper Rotor", 0.7f, materials);

        // Thermal-camera markers are drawn on screen, not in the world: no colliders anywhere.
        Dock();
    }

    private Transform BuildRotor(string name, float height, Material[] materials)
    {
        var rotor = new GameObject(name).transform;
        rotor.SetParent(heli, false);
        rotor.localPosition = new Vector3(0f, height, 0f);
        var kit = new ProceduralMeshKit(materials.Length);
        kit.Cylinder(RoverLook.Metal, Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(0.05f, 0.03f, 0.05f)), 12);
        for (int side = -1; side <= 1; side += 2)
        {
            // Slightly twisted blade, wide near the root and tapered at the tip.
            Quaternion twist = Quaternion.Euler(0f, 0f, side * 6f);
            kit.Box(RoverLook.Dark, Matrix4x4.TRS(new Vector3(side * 0.2f, 0f, 0f), twist, new Vector3(0.34f, 0.006f, 0.075f)));
            kit.Box(RoverLook.Dark, Matrix4x4.TRS(new Vector3(side * 0.5f, 0f, 0f), twist, new Vector3(0.26f, 0.005f, 0.05f)));
        }
        kit.ToGameObject(name + " Mesh", rotor, materials);
        return rotor;
    }

    // ---- HUD -----------------------------------------------------------------------------

    private void OnGUI()
    {
        if (Time.timeScale == 0f || mission == null || !mission.IsMissionStarted) return;
        EnsureStyles();
        if (phase == Phase.Scan) DrawThermalView();
        else if (cameraRig == null || !cameraRig.CinematicOverride) DrawTargetMarkers();

        if (Time.unscaledTime < staticFlashUntil)
            CommsRangeMonitor.DrawStatic((staticFlashUntil - Time.unscaledTime) / StaticFlashTime);

        if (mission.State != MissionState.Completed && phase != Phase.Scan
            && (cameraRig == null || !cameraRig.CinematicOverride)) DrawStatusPanel();
    }

    private void DrawStatusPanel()
    {
        const float width = 340f;
        float x = Mathf.Max(12f, Screen.width - width - 16f);
        Rect box = new Rect(x, 194f, width, 92f);
        GUI.Box(box, "SCOUT HELICOPTER");
        DrawBattery(new Rect(x + 14f, 222f, width - 28f, 16f));
        GUI.Label(new Rect(x + 14f, 242f, width - 28f, 22f), StatusText());
        GUI.Label(new Rect(x + 14f, 262f, width - 28f, 22f), HintText());
    }

    private string StatusText() => phase switch
    {
        Phase.Docked when Charge >= 99.95f => "Docked on the rover · battery full",
        Phase.Docked => $"Docked · solar charging +{solarChargePerSecond:0.0}%/s",
        Phase.SpinUp => "Spinning up the rotors",
        Phase.Climb => "Climbing to survey altitude",
        Phase.Scan => "Thermal survey in progress",
        Phase.Return => returningForBattery ? "Low battery · returning to the rover" : "Returning to the rover",
        Phase.Land => "Landing on the deck",
        _ => "Rotors spinning down"
    };

    private string HintText()
    {
        if (phase != Phase.Docked) return phase == Phase.Climb ? "H  Recall helicopter" : $"Targets marked: {SamplesFound} samples, {TargetsFound - SamplesFound} sites";
        if (Charge >= minLaunchCharge) return "H  Launch thermal scan (rover stopped)";
        float seconds = (minLaunchCharge - Charge) / Mathf.Max(0.01f, solarChargePerSecond);
        return $"Ready to fly in {seconds:0}s (needs {minLaunchCharge:0}%)";
    }

    private void DrawBattery(Rect r)
    {
        Fill(r, new Color(0f, 0f, 0f, 0.6f));
        float f = Charge / 100f;
        Color c = f < minLaunchCharge / 100f ? new Color(0.95f, 0.3f, 0.2f) : f < 0.6f ? new Color(0.95f, 0.75f, 0.2f) : new Color(0.35f, 0.9f, 0.45f);
        Fill(new Rect(r.x + 2f, r.y + 2f, (r.width - 4f) * f, r.height - 4f), c);
        // Launch threshold tick.
        Fill(new Rect(r.x + 2f + (r.width - 4f) * minLaunchCharge / 100f, r.y, 1f, r.height), new Color(1f, 1f, 1f, 0.7f));
        GUI.Label(new Rect(r.x + 6f, r.y - 3f, r.width, r.height + 6f), $"Solar battery {Charge:0}%", textStyle);
    }

    /// <summary>The helicopter's downward thermal feed: cold ground, hot targets, a spreading sweep ring.</summary>
    private void DrawThermalView()
    {
        if (cam == null) return;
        float w = Screen.width, h = Screen.height;
        // Cold ground: wash the camera image deep blue-violet, with faint scan lines.
        Fill(new Rect(0f, 0f, w, h), new Color(0.05f, 0.02f, 0.3f, 0.62f));
        for (float y = (Time.time * 40f) % 4f; y < h; y += 4f)
            Fill(new Rect(0f, y, w, 1f), new Color(0.4f, 0.6f, 1f, 0.035f));

        float sweep = SweepRadius(scanTime);
        float groundY = GroundHeight(scanCentre);
        DrawGroundCircle(scanRadius, groundY, new Color(0.6f, 0.8f, 1f, 0.35f), 96, 2f);
        if (scanTime < scanSeconds) DrawGroundCircle(sweep, groundY, new Color(0.6f, 1f, 1f, 0.9f), 128, 3f);

        // The rover's radioisotope generator runs hot, so the rover itself glows.
        DrawHeatBlob(transform.position - transform.forward * 1.6f, 1.8f, 0.75f, "ROVER (RTG)");
        foreach (Target t in targets)
        {
            if (!t.Revealed || !t.Available) continue;
            float age = Mathf.Clamp01((Time.time - t.RevealedAt) / 0.6f);
            float pulse = 0.85f + 0.15f * Mathf.Sin(Time.time * 5f);
            DrawHeatBlob(t.Position, (t.IsSample ? 2.6f : 3.4f) * (0.4f + 0.6f * age), pulse, t.IsSample ? "SAMPLE" : "SCIENCE SITE");
        }

        // Readouts.
        float altitude = heli.position.y - groundY;
        Rect panel = new Rect(16f, 16f, 380f, 112f);
        Fill(panel, new Color(0f, 0f, 0.08f, 0.55f));
        GUI.Label(new Rect(28f, 22f, 360f, 28f), "SCOUT · THERMAL SURVEY", titleStyle);
        GUI.Label(new Rect(28f, 50f, 360f, 22f), $"ALT {altitude:0} m   ·   RANGE {scanRadius:0} m   ·   SWEEP {Mathf.Clamp01(scanTime / scanSeconds) * 100f:0}%", textStyle);
        GUI.Label(new Rect(28f, 70f, 360f, 22f), $"Heat signatures: {SamplesFound} samples, {TargetsFound - SamplesFound} science sites", textStyle);
        DrawBattery(new Rect(28f, 96f, 356f, 16f));

        // Colour scale.
        Rect bar = new Rect(w * 0.5f - 160f, h - 46f, 320f, 12f);
        GUI.DrawTexture(bar, legend);
        GUI.Label(new Rect(bar.x - 50f, bar.y - 5f, 46f, 22f), "COLD", textStyle);
        GUI.Label(new Rect(bar.xMax + 8f, bar.y - 5f, 46f, 22f), "HOT", textStyle);
        GUI.Label(new Rect(w * 0.5f - 160f, h - 28f, 320f, 22f), "H  End scan and recall the helicopter", labelStyle);
    }

    private void DrawGroundCircle(float radius, float y, Color color, int points, float size)
    {
        for (int i = 0; i < points; i++)
        {
            float a = i * Mathf.PI * 2f / points;
            Vector3 p = new Vector3(scanCentre.x + Mathf.Cos(a) * radius, y, scanCentre.z + Mathf.Sin(a) * radius);
            if (!ToGui(p, out Vector2 g)) continue;
            Fill(new Rect(g.x - size * 0.5f, g.y - size * 0.5f, size, size), color);
        }
    }

    private void DrawHeatBlob(Vector3 world, float metres, float intensity, string label)
    {
        if (!ToGui(world, out Vector2 centre)) return;
        if (!ToGui(world + cam.transform.right * metres, out Vector2 edge)) return;
        float r = Mathf.Max(10f, Vector2.Distance(centre, edge));
        GUI.color = new Color(1f, 1f, 1f, intensity);
        GUI.DrawTexture(new Rect(centre.x - r, centre.y - r, r * 2f, r * 2f), heat);
        GUI.color = Color.white;
        GUI.Label(new Rect(centre.x - 80f, centre.y + r * 0.55f, 160f, 22f), label, labelStyle);
    }

    /// <summary>Found targets, marked in every camera view (clamped to the screen edge when out of view).</summary>
    private void DrawTargetMarkers()
    {
        if (cam == null) return;
        float w = Screen.width, h = Screen.height;
        const float margin = 34f;
        foreach (Target t in targets)
        {
            if (!t.Revealed || !t.Available) continue;
            Vector3 world = t.Position + Vector3.up * (t.IsSample ? 1.6f : 3f);
            Vector3 sp = cam.WorldToScreenPoint(world);
            bool behind = sp.z < 0f;
            Vector2 g = new Vector2(sp.x, h - sp.y);
            if (behind) g = new Vector2(w - g.x, h - g.y); // mirror points behind the camera
            bool onScreen = !behind && g.x > margin && g.x < w - margin && g.y > margin && g.y < h - margin;
            if (!onScreen)
            {
                // Push the marker to the screen edge along the direction from the centre.
                Vector2 c = new Vector2(w * 0.5f, h * 0.5f);
                Vector2 d = g - c;
                if (d.sqrMagnitude < 1f) d = Vector2.down;
                float s = Mathf.Min((w * 0.5f - margin) / Mathf.Max(0.001f, Mathf.Abs(d.x)), (h * 0.5f - margin) / Mathf.Max(0.001f, Mathf.Abs(d.y)));
                g = c + d * Mathf.Min(1f, s);
                if (behind) g = c + d * s;
            }
            float distance = Vector3.Distance(transform.position, t.Position);
            float pulse = 0.75f + 0.25f * Mathf.Sin(Time.time * 4f + t.Position.x);
            float size = onScreen ? Mathf.Lerp(46f, 26f, Mathf.InverseLerp(5f, 40f, distance)) : 26f;
            GUI.color = new Color(1f, 1f, 1f, pulse);
            GUI.DrawTexture(new Rect(g.x - size * 0.5f, g.y - size * 0.5f, size, size), heat);
            GUI.color = Color.white;
            string name = t.IsSample ? "SAMPLE" : "SCIENCE SITE";
            GUI.Label(new Rect(g.x - 90f, g.y + size * 0.45f, 180f, 20f), $"{name}  {distance:0} m", markerStyle);
        }
    }

    private bool ToGui(Vector3 world, out Vector2 gui)
    {
        Vector3 sp = cam.WorldToScreenPoint(world);
        gui = new Vector2(sp.x, Screen.height - sp.y);
        return sp.z > 0f;
    }

    private static void Fill(Rect r, Color c)
    {
        GUI.color = c;
        GUI.DrawTexture(r, white);
        GUI.color = Color.white;
    }

    /// <summary>Thermal-camera palette: transparent violet, through red and orange, to a white-hot core.</summary>
    private static Color HeatColour(float f)
    {
        Color[] stops =
        {
            new Color(0.25f, 0.05f, 0.5f), new Color(0.85f, 0.1f, 0.25f), new Color(1f, 0.5f, 0.05f),
            new Color(1f, 0.9f, 0.2f), new Color(1f, 1f, 0.95f)
        };
        float x = Mathf.Clamp01(f) * (stops.Length - 1);
        int i = Mathf.Min(stops.Length - 2, Mathf.FloorToInt(x));
        return Color.Lerp(stops[i], stops[i + 1], x - i);
    }

    private void EnsureStyles()
    {
        if (white == null)
        {
            white = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            white.SetPixel(0, 0, Color.white);
            white.Apply();
        }
        if (heat == null)
        {
            const int size = 64;
            heat = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), Vector2.one * size * 0.5f) / (size * 0.5f);
                    float f = Mathf.Clamp01(1f - d);
                    Color c = HeatColour(Mathf.Pow(f, 0.8f));
                    c.a = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(f * 2.2f));
                    heat.SetPixel(x, y, c);
                }
            heat.Apply();
        }
        if (legend == null)
        {
            const int size = 128;
            legend = new Texture2D(size, 1, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            for (int x = 0; x < size; x++)
                legend.SetPixel(x, 0, x < size * 0.2f
                    ? Color.Lerp(new Color(0.05f, 0.05f, 0.3f), HeatColour(0f), x / (size * 0.2f))
                    : HeatColour((x - size * 0.2f) / (size * 0.8f)));
            legend.Apply();
        }
        if (titleStyle != null) return;
        titleStyle = new GUIStyle(GUI.skin.label) { fontSize = 18, fontStyle = FontStyle.Bold };
        titleStyle.normal.textColor = new Color(0.75f, 0.9f, 1f);
        textStyle = new GUIStyle(GUI.skin.label) { fontSize = 13 };
        textStyle.normal.textColor = Color.white;
        labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        labelStyle.normal.textColor = Color.white;
        markerStyle = new GUIStyle(labelStyle) { fontSize = 12 };
        markerStyle.normal.textColor = new Color(1f, 0.85f, 0.55f);
    }
}
