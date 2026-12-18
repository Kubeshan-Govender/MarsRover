using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The rover's solar-powered scout helicopter. It travels folded up inside a launch bay in the
/// rover's rear deck.
///
/// Press H with the rover stopped. The bay lid flips open and, with a puff of smoke, a launch
/// charge pops the folded helicopter up out of the top of the rover. In mid-air its legs swing
/// down and its rotor blades fold out, the rotors catch it, and it climbs away. You then fly it
/// yourself through its camera. With the thermal camera on (F), warm targets glow in the feed;
/// keep one in view for a moment and the camera locks on and marks it. Marked targets stay
/// highlighted on screen for the rover in every camera view, which is how samples and science
/// sites are found (there are no flags in the world).
///
/// Press H again, or run the battery down to what the trip home needs, and it flies back, hovers
/// over the bay, folds up and drops back inside. The rover stays parked while it is out.
/// </summary>
[RequireComponent(typeof(RoverController))]
public sealed class MarsHelicopter : MonoBehaviour
{
    [Header("Flying")]
    [SerializeField, Min(1f)] private float flySpeed = 6f;
    [SerializeField, Min(0.5f)] private float climbRate = 3f;
    [SerializeField, Min(1f)] private float cruiseSpeed = 7f;
    [SerializeField, Min(0.5f)] private float minAltitude = 1.2f;
    [SerializeField, Min(5f)] private float maxAltitude = 35f;
    [SerializeField, Min(10f), Tooltip("How far the helicopter can fly from the rover before the radio link limits it.")]
    private float radioRange = 60f;
    [SerializeField, Min(0f)] private float lookSensitivity = 0.12f;

    [Header("Thermal camera")]
    [SerializeField, Min(5f)] private float detectionRange = 22f;
    [SerializeField, Min(0.1f), Tooltip("Seconds a target must stay in view before the camera locks on and marks it.")]
    private float lockSeconds = 1f;

    [Header("Solar battery (percent)")]
    [SerializeField, Range(0f, 100f)] private float startCharge = 100f;
    [SerializeField, Min(0f), Tooltip("Charge gained per second while stowed in the rover.")]
    private float solarChargePerSecond = 1.25f;
    [SerializeField, Min(0f), Tooltip("Charge used per second while the rotors turn.")]
    private float flightDrainPerSecond = 1f;
    [SerializeField, Range(0f, 100f)] private float minLaunchCharge = 30f;
    [SerializeField, Min(0f), Tooltip("Extra charge kept back on top of what the flight home needs.")]
    private float reserveMargin = 4f;

    private enum Phase { Docked, Launch, Climb, Pilot, Return, Settle, Stow, Boomerang }

    /// <summary>The launch bay: a hatch in the rear deck, right of centre (rover space, on the deck top).</summary>
    private static readonly Vector3 BayLocal = new Vector3(0.3f, 1.12f, -0.75f);
    private const float ModelScale = 0.95f;
    private const float LaunchTime = 2.4f;    // lid opens, pop, unfold, rotors catch it
    private const float StowTime = 1.4f;      // fold up over the bay, drop in, lid closes
    private const float PopHeight = 3f;       // how high the launch charge throws it above the deck
    private const float SettleHeight = 1.1f;  // where it hovers over the bay before folding up
    private const float SpinTime = 1.5f;
    private const float ClimbHeight = 6f;
    private const float ReturnHeight = 3f;
    private const float RotorDegreesPerSecond = 1500f;
    private const float MapLimit = 42f;
    private const float StaticFlashTime = 0.4f;

    private sealed class Target
    {
        public InteractableBehaviour Interactable;
        public bool IsSample;
        public bool Revealed;
        public float Lock;
        public bool InView;
        public bool Available => Interactable != null && Interactable.gameObject.activeInHierarchy && Interactable.IsAvailable;
        public Vector3 Position => Interactable.transform.position;
        public Vector3 AimPoint => Position + Vector3.up * (IsSample ? 0.25f : 0.9f);
        public string Name => IsSample ? "SAMPLE" : "SCIENCE SITE";
    }

    private RoverController rover;
    private RoverCameraController cameraRig;
    private CommsRangeMonitor comms;
    private RoverInstrumentArm arm;
    private RoverEmotes emotes;
    private RoverInteractor interactor;
    private MissionProgressTracker mission;
    private Camera cam;

    private Transform heli, rotorUpper, rotorLower, bayLid;
    private readonly List<Transform> legs = new List<Transform>();
    private readonly List<Quaternion> legOpen = new List<Quaternion>();
    private readonly List<Transform> blades = new List<Transform>();
    private readonly List<float> bladeFoldSign = new List<float>();
    private readonly List<Quaternion> bladeOpen = new List<Quaternion>();
    private SmokePuffs smoke;
    private readonly List<Target> targets = new List<Target>();

    private Phase phase = Phase.Docked;
    private float phaseTime;
    private float rotorSpeed;   // 0..1
    private float rotorAngle;
    private bool returningForBattery;
    private float staticFlashUntil = -100f;
    private bool popped, droppedIn;
    private Vector3 shotAnchor;    // world: fixed camera spot for the launch and landing shots

    // Piloting.
    private float yaw;
    private float cameraPitch = 25f;
    private Vector3 velocity;
    private bool onboardView = true;
    private bool thermal = true;
    private float defaultFieldOfView = 60f;
    private bool cameraOwned;

    private static Texture2D white, heat, legend;
    private GUIStyle titleStyle, textStyle, labelStyle, markerStyle, warnStyle;

    /// <summary>Battery charge, 0 to 100.</summary>
    public float Charge { get; private set; }
    /// <summary>True whenever the helicopter is out of its launch bay.</summary>
    public bool IsDeployed => phase != Phase.Docked;
    public int TargetsFound { get { int n = 0; foreach (Target t in targets) if (t.Revealed) n++; return n; } }
    public int SamplesFound { get { int n = 0; foreach (Target t in targets) if (t.Revealed && t.IsSample) n++; return n; } }

    /// <summary>True while the player is flying the helicopter.</summary>
    public bool IsFlying => phase == Phase.Pilot;
    /// <summary>True while the thermal camera is on.</summary>
    public bool ThermalOn => thermal;
    /// <summary>Charge needed before the helicopter may take off.</summary>
    public float MinLaunchCharge => minLaunchCharge;
    /// <summary>Horizontal distance from the rover, while deployed.</summary>
    public float RangeFromRover
    {
        get
        {
            if (heli == null || !IsDeployed) return 0f;
            Vector3 off = heli.position - transform.position;
            off.y = 0f;
            return off.magnitude;
        }
    }

    /// <summary>Marked targets still waiting for the rover (position, and whether it is a sample).</summary>
    public void GetMarkedTargets(List<(Vector3 position, bool sample)> into)
    {
        into.Clear();
        foreach (Target t in targets)
            if (t.Revealed && t.Available) into.Add((t.Position, t.IsSample));
    }

    // Smoothed flight velocity for the HUD tapes and flight-path marker.
    private Vector3 hudVelocity, hudLastPosition;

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
        if (cam != null) defaultFieldOfView = cam.fieldOfView;
        BuildHelicopter();
        BuildBay();
        smoke = new SmokePuffs(28);
        Stow();
        FindTargets();
    }

    private void OnDestroy()
    {
        if (heli != null) Destroy(heli.gameObject);
        smoke?.Destroy();
    }

    private void FindTargets()
    {
        targets.Clear();
        foreach (SamplePickupInteractable s in FindObjectsByType<SamplePickupInteractable>(FindObjectsInactive.Include))
            targets.Add(new Target { Interactable = s, IsSample = true });
        foreach (ScanSiteInteractable s in FindObjectsByType<ScanSiteInteractable>(FindObjectsInactive.Include))
            targets.Add(new Target { Interactable = s, IsSample = false });
    }

    /// <summary>Stows the helicopter with a full battery and forgets what it found.</summary>
    public void ResetForMission()
    {
        if (phase == Phase.Boomerang) EndBoomerangHold();
        if (phase != Phase.Docked) ReleaseRoverAndCamera();
        SetPhase(Phase.Docked);
        velocity = Vector3.zero;
        returningForBattery = false;
        Charge = startCharge;
        foreach (Target t in targets) { t.Revealed = false; t.Lock = 0f; }
        Stow();
        RoverAudio.SetLoop(Loop.Rotor, 0f);
    }

    // ---- Flight --------------------------------------------------------------------------

    private void Update()
    {
        if (heli == null || Time.timeScale == 0f) return;
        float dt = Time.deltaTime;
        phaseTime += dt;
        if (dt > 0f)
            hudVelocity = Vector3.Lerp(hudVelocity, (heli.position - hudLastPosition) / dt, 1f - Mathf.Exp(-6f * dt));
        hudLastPosition = heli.position;

        Keyboard keyboard = Keyboard.current;
        bool missionLive = mission != null && mission.IsMissionStarted && mission.State != MissionState.Completed;
        bool hPressed = keyboard != null && keyboard.hKey.wasPressedThisFrame && missionLive;

        if (phase == Phase.Docked)
            Charge = Mathf.Min(100f, Charge + solarChargePerSecond * dt);
        else
            Charge = Mathf.Max(0f, Charge - flightDrainPerSecond * rotorSpeed * dt);

        switch (phase)
        {
            case Phase.Docked:
                if (hPressed) TryLaunch();
                else if (missionLive && keyboard != null && keyboard.digit6Key.wasPressedThisFrame) TryBoomerang();
                break;

            case Phase.Boomerang:
                UpdateBoomerang(dt);
                break;

            case Phase.Launch:
                if (UpdateLaunch(phaseTime))
                {
                    yaw = heli.eulerAngles.y;
                    SetPhase(Phase.Climb);
                }
                break;

            case Phase.Climb:
            {
                Vector3 p = heli.position;
                Vector3 goal = new Vector3(p.x, GroundHeight(p) + ClimbHeight, p.z);
                Fly(goal, climbRate, dt, yaw);
                if (Vector3.Distance(heli.position, goal) < 0.05f)
                {
                    velocity = Vector3.zero;
                    staticFlashUntil = Time.unscaledTime + StaticFlashTime;
                    if (interactor != null) interactor.ShowFeedback("Helicopter airborne. You have control.");
                    SetPhase(Phase.Pilot);
                }
                break;
            }

            case Phase.Pilot:
                Pilot(keyboard, dt);
                UpdateDetection(dt);
                if (hPressed) BeginReturn(false);
                else if (NeedsToReturn()) BeginReturn(true);
                break;

            case Phase.Return:
            {
                Vector3 goal = BayWorld() + Vector3.up * ReturnHeight;
                // Clear the ground on the way home.
                Vector3 p = heli.position;
                float floor = GroundHeight(p) + minAltitude;
                if (p.y < floor) goal.y = Mathf.Max(goal.y, floor);
                Fly(goal, cruiseSpeed, dt, transform.eulerAngles.y);
                if (Vector3.Distance(heli.position, goal) < 0.1f)
                {
                    SetLandingShot();
                    SetPhase(Phase.Settle);
                }
                break;
            }

            case Phase.Settle:
            {
                // Down to a hover just over the bay, lined up with the rover.
                Vector3 goal = BayWorld() + Vector3.up * SettleHeight;
                Fly(goal, 1.2f, dt, transform.eulerAngles.y);
                if (Vector3.Distance(heli.position, goal) < 0.02f) SetPhase(Phase.Stow);
                break;
            }

            case Phase.Stow:
                if (UpdateBayStow(phaseTime))
                {
                    Stow();
                    ReleaseRoverAndCamera();
                    SetPhase(Phase.Docked);
                    if (interactor != null)
                        interactor.ShowFeedback(returningForBattery
                            ? $"Helicopter stowed. Solar charging: {Charge:0}%."
                            : $"Helicopter stowed. {SamplesFound} sample(s) and {TargetsFound - SamplesFound} site(s) marked.");
                    returningForBattery = false;
                }
                break;
        }

        // Coaxial rotors turn in opposite directions.
        rotorAngle = Mathf.Repeat(rotorAngle + rotorSpeed * RotorDegreesPerSecond * dt, 360f);
        if (rotorUpper != null) rotorUpper.localRotation = Quaternion.Euler(0f, rotorAngle, 0f);
        if (rotorLower != null) rotorLower.localRotation = Quaternion.Euler(0f, 180f - rotorAngle, 0f);
        smoke.Update(dt, cam);
        UpdateRotorSound();
    }

    // ---- Launch bay ------------------------------------------------------------------------

    private Vector3 BayWorld() => transform.TransformPoint(BayLocal);

    /// <summary>
    /// The launch, <paramref name="t"/> seconds in: the lid flips open, a puff of smoke and the
    /// folded helicopter pops up out of the deck, unfolds in mid-air, dips, and the rotors catch it.
    /// Returns true when it is hovering under its own power.
    /// </summary>
    private bool UpdateLaunch(float t)
    {
        Vector3 bay = BayWorld();
        Vector3 up = transform.up;
        float heading = transform.eulerAngles.y;
        SetLid(Smooth(t, 0f, 0.35f) * (1f - Smooth(t, 1.0f, 1.4f)));
        if (t < 0.35f)
        {
            heli.gameObject.SetActive(false);
            return false;
        }
        if (!popped)
        {
            popped = true;
            heli.gameObject.SetActive(true);
            SetFold(1f);
            smoke.Burst(bay, Vector3.up, 18, 1f);
            RoverAudio.Play(Sfx.Thruster, 0.9f, 0.55f); // the gas charge
            RoverAudio.Play(Sfx.Land, 0.45f);
        }
        // Thrown up fast, slowing at the top; falls back a little until the rotors bite.
        float rise = 1f - Mathf.Pow(1f - Mathf.Clamp01((t - 0.35f) / 0.8f), 3f);
        float dip = t > 1.15f ? -0.35f * Mathf.Sin(Mathf.Clamp01((t - 1.15f) / 0.9f) * Mathf.PI) : 0f;
        Vector3 p = Vector3.Lerp(bay - up * 0.45f, bay + Vector3.up * PopHeight, rise) + Vector3.up * dip;
        // A little tumble from the launch, steadied once the rotors are turning.
        float wobble = 1f - Smooth(t, 0.9f, 1.9f);
        Quaternion r = Quaternion.Euler(Mathf.Sin(t * 9f) * 12f * wobble, heading + 120f * rise * wobble, Mathf.Cos(t * 7f) * 12f * wobble);
        heli.SetPositionAndRotation(p, r);
        SetFold(1f - Smooth(t, 0.7f, 1.5f));
        rotorSpeed = Smooth(t, 1.05f, 1.9f);
        return t >= LaunchTime;
    }

    /// <summary>
    /// Landing, <paramref name="t"/> seconds after reaching the hover over the bay: the lid opens,
    /// it folds up, drops inside, and the lid closes. Returns true when done.
    /// </summary>
    private bool UpdateBayStow(float t)
    {
        Vector3 bay = BayWorld();
        SetLid(Smooth(t, 0.1f, 0.4f) * (1f - Smooth(t, 1.0f, 1.4f)));
        SetFold(Smooth(t, 0f, 0.5f));
        rotorSpeed = 1f - Smooth(t, 0f, 0.6f);
        float drop = Mathf.Clamp01((t - 0.45f) / 0.5f);
        Vector3 p = Vector3.Lerp(bay + Vector3.up * SettleHeight, bay - transform.up * 0.5f, drop * drop);
        heli.SetPositionAndRotation(p, Quaternion.Slerp(heli.rotation, Quaternion.Euler(0f, transform.eulerAngles.y, 0f), 0.2f));
        if (t >= 0.95f && !droppedIn)
        {
            droppedIn = true;
            heli.gameObject.SetActive(false);
            smoke.Burst(bay, Vector3.up, 8, 0.5f);
            RoverAudio.Play(Sfx.Land, 0.4f);
        }
        return t >= StowTime;
    }

    private void SetLid(float open)
    {
        if (bayLid != null) bayLid.localRotation = Quaternion.Euler(-115f * Mathf.Clamp01(open), 0f, 0f);
    }

    /// <summary>Folds (1) or unfolds (0) the legs and rotor blades.</summary>
    private void SetFold(float folded)
    {
        folded = Mathf.Clamp01(folded);
        // Legs swing up alongside the body.
        for (int i = 0; i < legs.Count; i++)
            legs[i].localRotation = legOpen[i] * Quaternion.Euler(-120f * folded, 0f, 0f);
        // Upper blades fold up and lower blades fold down along the mast, like a closed umbrella.
        for (int i = 0; i < blades.Count; i++)
            blades[i].localRotation = bladeOpen[i] * Quaternion.Euler(0f, 0f, 82f * folded * bladeFoldSign[i]);
    }

    /// <summary>Folded away and hidden inside the rover, lid shut.</summary>
    private void Stow()
    {
        if (heli == null) return;
        heli.gameObject.SetActive(false);
        heli.position = BayWorld();
        heli.localScale = Vector3.one * ModelScale;
        rotorSpeed = 0f;
        SetFold(1f);
        SetLid(0f);
        popped = droppedIn = false;
    }

    private void SetLaunchShot()
    {
        // From the right-hand side, a little behind and above, looking up at the deck.
        shotAnchor = transform.position + transform.right * 5.5f - transform.forward * 2.5f;
        shotAnchor.y = GroundHeight(shotAnchor) + 2.6f;
    }

    private void SetLandingShot() => SetLaunchShot();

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

        if (interactor != null) interactor.ShowFeedback("Launching the scout helicopter.");
        rover.CinematicHold = true; // the rover stays parked while the helicopter is out
        TakeCamera();
        SetLaunchShot();
        popped = droppedIn = false;
        SetPhase(Phase.Launch);
    }

    private void TakeCamera()
    {
        if (cameraRig != null) cameraRig.CinematicOverride = true;
        cameraOwned = true;
        rover.HideHud = true;
    }

    private void BeginReturn(bool lowBattery)
    {
        if (lowBattery && !returningForBattery)
        {
            RoverAudio.Play(Sfx.WarningBeep, 0.8f);
            if (interactor != null) interactor.ShowFeedback("Helicopter battery low. Flying back to the rover.");
        }
        else if (!lowBattery && interactor != null) interactor.ShowFeedback("Helicopter returning to the rover.");
        returningForBattery |= lowBattery;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
        staticFlashUntil = Time.unscaledTime + StaticFlashTime;
        droppedIn = false;
        SetPhase(Phase.Return);
    }

    private void ReleaseRoverAndCamera()
    {
        rover.CinematicHold = false;
        if (cameraRig != null && cameraOwned) cameraRig.CinematicOverride = false;
        if (cam != null) cam.fieldOfView = defaultFieldOfView;
        cameraOwned = false;
        rover.HideHud = false;
        Cursor.lockState = CursorLockMode.None;
        Cursor.visible = true;
    }

    /// <summary>True once the battery holds only what the flight home needs (plus a margin).</summary>
    private bool NeedsToReturn()
    {
        Vector3 home = BayWorld() + Vector3.up * ReturnHeight;
        float seconds = Vector3.Distance(heli.position, home) / cruiseSpeed + (ReturnHeight - SettleHeight) / 1.2f + StowTime;
        return Charge <= seconds * flightDrainPerSecond + reserveMargin;
    }

    private void SetPhase(Phase next)
    {
        phase = next;
        phaseTime = 0f;
    }

    private static float Smooth(float t, float from, float to) => Mathf.SmoothStep(0f, 1f, (t - from) / (to - from));

    // ---- Emote 6: boomerang ----------------------------------------------------------------

    // Timeline (seconds into the emote).
    private const float BoomHover = LaunchTime + 1f, BoomWindup = BoomHover + 0.8f, BoomRelease = BoomWindup + 0.25f,
        BoomCatch = BoomRelease + 4.6f, BoomRecoil = BoomCatch + 0.6f, BoomHome = BoomRecoil + 1.3f, BoomEnd = BoomHome + StowTime;
    private const float HeldBelowTip = 0.8f; // the scoop grips the helicopter by the top of its mast

    // Arm poses: (yaw, elevation, elbow bend, tool pitch).
    private static readonly Vector4 HoldPose = new Vector4(0f, 70f, 70f, 90f);
    private static readonly Vector4 WindupPose = new Vector4(-75f, 60f, 70f, 90f);
    private static readonly Vector4 ThrowPose = new Vector4(55f, 50f, 55f, 90f);

    private Vector3 releasePoint, boomRight, boomForward, boomLook, flyStart;
    private float spinYaw;
    private bool released, caught, homing;

    private void TryBoomerang()
    {
        string reason = null;
        if (Charge < 10f) reason = "The helicopter's battery is too low to play.";
        else if (rover.SpeedKph > 1f) reason = "Stop the rover first.";
        else if (rover.CinematicHold || rover.HoldPosition || (comms != null && comms.CutscenePlaying)) reason = "Not now.";
        else if (arm == null || arm.IsBusy) reason = "Wait for the instrument arm to stow.";
        else if (emotes != null && emotes.Playing) reason = "Finish the other emote first.";
        if (reason != null)
        {
            RoverAudio.Play(Sfx.Error, 0.6f);
            if (interactor != null) interactor.ShowFeedback(reason);
            return;
        }

        rover.HoldPosition = true; // brakes on, and the other emotes stay locked out
        TakeCamera();
        released = caught = homing = false;
        popped = droppedIn = false;
        boomRight = Vector3.ProjectOnPlane(transform.right, Vector3.up).normalized;
        boomForward = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
        // A wide shot from behind and to the left, to take in the whole loop out in front.
        shotAnchor = transform.position - boomForward * 4f - boomRight * 6.5f;
        shotAnchor.y = GroundHeight(shotAnchor) + 3.2f;
        boomLook = transform.position + boomForward * 4f + boomRight * 1.5f + Vector3.up * 1.2f;
        SetPhase(Phase.Boomerang);
    }

    private void UpdateBoomerang(float dt)
    {
        float t = phaseTime;
        float yawNow = transform.eulerAngles.y;

        if (t < LaunchTime)
        {
            // Out of the top with a puff, while the arm lifts up ready.
            UpdateLaunch(t);
            SetArm(HoldPose, Smooth(t, 0.4f, 1.8f));
            return;
        }
        if (t < BoomHover)
        {
            // Fly over to the scoop and be grabbed by the mast.
            SetArm(HoldPose, 1f);
            if (flyStart == Vector3.zero) flyStart = heli.position;
            Vector3 grab = arm.ToolTip.position - Vector3.up * HeldBelowTip * ModelScale;
            heli.SetPositionAndRotation(Vector3.Lerp(flyStart, grab, Smooth(t, LaunchTime, BoomHover)),
                Quaternion.Slerp(heli.rotation, Quaternion.Euler(0f, yawNow, 0f), 0.2f));
            rotorSpeed = 1f;
            return;
        }
        if (t < BoomRelease)
        {
            // Wind up to the left, then the throw across to the right.
            if (t < BoomWindup) SetArm(Vector4.Lerp(HoldPose, WindupPose, Smooth(t, BoomHover, BoomWindup)), 1f);
            else SetArm(Vector4.Lerp(WindupPose, ThrowPose, (t - BoomWindup) / (BoomRelease - BoomWindup)), 1f);
            HoldInScoop(yawNow);
            return;
        }
        if (t < BoomCatch)
        {
            if (!released)
            {
                released = true;
                releasePoint = heli.position;
                spinYaw = yawNow;
                RoverAudio.Play(Sfx.Whoosh, 0.7f);
            }
            rotorSpeed = 1f;
            // The arm follows through, then comes back to the catching pose.
            SetArm(Vector4.Lerp(ThrowPose, HoldPose, Smooth(t, BoomRelease + 0.2f, BoomRelease + 1.2f)), 1f);

            // A spinning loop out to the front right and back round, like a boomerang.
            float u = Mathf.Clamp01((t - BoomRelease) / (BoomCatch - BoomRelease));
            float s = u * u * (3f - 2f * u) * 0.25f + u * 0.75f; // a little slower at the ends
            Vector3 centre = releasePoint + boomForward * 5f;
            Vector3 p = centre + boomRight * Mathf.Sin(s * Mathf.PI * 2f) * 4.5f - boomForward * Mathf.Cos(s * Mathf.PI * 2f) * 5f;
            p.y = releasePoint.y + Mathf.Sin(s * Mathf.PI) * 2.5f;
            // Home in on the scoop for the catch.
            Vector3 catchPoint = arm.ToolTip.position - Vector3.up * HeldBelowTip * ModelScale;
            p = Vector3.Lerp(p, catchPoint, Mathf.SmoothStep(0f, 1f, (u - 0.85f) / 0.15f));
            p.y = Mathf.Max(p.y, GroundHeight(p) + 0.3f);
            spinYaw += 900f * dt * (1f - 0.6f * u);
            heli.SetPositionAndRotation(p, Quaternion.AngleAxis(spinYaw, Vector3.up) * Quaternion.Euler(22f * (1f - u), 0f, 0f));
            return;
        }
        if (!caught)
        {
            caught = true;
            RoverAudio.Play(Sfx.Land, 0.5f);
            RoverAudio.Play(Sfx.Found, 0.5f);
            if (interactor != null) interactor.ShowFeedback("Caught it!");
        }
        if (t < BoomRecoil)
        {
            // The arm gives a little with the catch, and the spin settles.
            Vector4 recoil = HoldPose + new Vector4(0f, -12f, 8f, 0f) * Mathf.Sin(Mathf.Clamp01((t - BoomCatch) / (BoomRecoil - BoomCatch)) * Mathf.PI);
            SetArm(recoil, 1f);
            HoldInScoop(Mathf.LerpAngle(spinYaw, yawNow, Smooth(t, BoomCatch, BoomRecoil)));
            return;
        }
        if (t < BoomHome)
        {
            // Let go: it flies back over the bay while the arm folds away.
            if (!homing) { homing = true; flyStart = heli.position; }
            SetArm(HoldPose, 1f - Smooth(t, BoomRecoil, BoomHome));
            Vector3 over = BayWorld() + Vector3.up * SettleHeight;
            heli.SetPositionAndRotation(Vector3.Lerp(flyStart, over, Smooth(t, BoomRecoil, BoomHome)),
                Quaternion.Slerp(heli.rotation, Quaternion.Euler(0f, yawNow, 0f), 0.15f));
            return;
        }
        arm.ClearEmotePose();
        if (UpdateBayStow(t - BoomHome))
        {
            Stow();
            EndBoomerangHold();
            ReleaseRoverAndCamera();
            SetPhase(Phase.Docked);
        }
    }

    private void SetArm(Vector4 pose, float weight) => arm.SetEmotePose(pose.x, pose.y, pose.z, pose.w, weight);

    /// <summary>Hangs the helicopter from the scoop by the top of its mast.</summary>
    private void HoldInScoop(float heading)
    {
        Vector3 tip = arm.ToolTip.position;
        heli.SetPositionAndRotation(tip - Vector3.up * HeldBelowTip * ModelScale, Quaternion.Euler(0f, heading, 0f));
    }

    private void EndBoomerangHold()
    {
        rover.HoldPosition = false;
        flyStart = Vector3.zero;
        if (arm != null) arm.ClearEmotePose();
    }

    /// <summary>The player's flying: WASD move, Space / Ctrl climb and sink, right-drag or arrows turn.</summary>
    private void Pilot(Keyboard keyboard, float dt)
    {
        Mouse mouse = Mouse.current;
        Vector2 look = mouse != null && mouse.rightButton.isPressed ? mouse.delta.ReadValue() * lookSensitivity : Vector2.zero;
        float scroll = mouse == null ? 0f : mouse.scroll.ReadValue().y;
        Vector3 move = Vector3.zero;
        float lift = 0f, turn = 0f;
        if (keyboard != null)
        {
            if (keyboard.wKey.isPressed) move.z += 1f;
            if (keyboard.sKey.isPressed) move.z -= 1f;
            if (keyboard.dKey.isPressed) move.x += 1f;
            if (keyboard.aKey.isPressed) move.x -= 1f;
            if (keyboard.spaceKey.isPressed) lift += 1f;
            if (keyboard.leftCtrlKey.isPressed || keyboard.cKey.isPressed) lift -= 1f;
            if (keyboard.rightArrowKey.isPressed) turn += 1f;
            if (keyboard.leftArrowKey.isPressed) turn -= 1f;
            if (keyboard.upArrowKey.isPressed) cameraPitch -= 40f * dt;
            if (keyboard.downArrowKey.isPressed) cameraPitch += 40f * dt;
            if (keyboard.fKey.wasPressedThisFrame) { thermal = !thermal; RoverAudio.Play(Sfx.Click, 0.5f); }
            if (keyboard.vKey.wasPressedThisFrame) { onboardView = !onboardView; RoverAudio.Play(Sfx.Click, 0.5f); }
        }
        if (mouse != null && mouse.rightButton.isPressed) { Cursor.lockState = CursorLockMode.Locked; Cursor.visible = false; }
        else if (Cursor.lockState != CursorLockMode.None) { Cursor.lockState = CursorLockMode.None; Cursor.visible = true; }

        yaw += look.x + turn * 70f * dt;
        cameraPitch = Mathf.Clamp(cameraPitch - look.y - scroll * 0.02f, 0f, 85f);

        Vector3 wish = Quaternion.Euler(0f, yaw, 0f) * Vector3.ClampMagnitude(move, 1f) * flySpeed + Vector3.up * lift * climbRate;
        velocity = Vector3.MoveTowards(velocity, wish, 9f * dt);
        Vector3 p = heli.position + velocity * dt;

        // Stay inside the radio range of the rover, the survey area, and the safe altitude band.
        Vector3 fromRover = p - transform.position;
        fromRover.y = 0f;
        if (fromRover.magnitude > radioRange)
            p = new Vector3(transform.position.x, p.y, transform.position.z) + fromRover.normalized * radioRange;
        p.x = Mathf.Clamp(p.x, -MapLimit, MapLimit);
        p.z = Mathf.Clamp(p.z, -MapLimit, MapLimit);
        float ground = GroundHeight(p);
        p.y = Mathf.Clamp(p.y, ground + minAltitude, ground + maxAltitude);
        heli.position = p;
        Lean(velocity, yaw, dt);
    }

    /// <summary>Autopilot: fly straight towards a point, facing <paramref name="heading"/>.</summary>
    private void Fly(Vector3 goal, float speed, float dt, float heading)
    {
        Vector3 before = heli.position;
        heli.position = Vector3.MoveTowards(before, goal, speed * dt);
        Lean((heli.position - before) / Mathf.Max(dt, 1e-4f), heading, dt);
    }


    private void Lean(Vector3 v, float heading, float dt)
    {
        // Tilt into the direction of travel, like a real multirotor.
        Vector3 flat = new Vector3(v.x, 0f, v.z);
        Quaternion lean = flat.sqrMagnitude > 0.01f
            ? Quaternion.AngleAxis(Mathf.Clamp(flat.magnitude * 2.2f, 0f, 14f), Vector3.Cross(Vector3.up, flat.normalized))
            : Quaternion.identity;
        heli.rotation = Quaternion.Slerp(heli.rotation, lean * Quaternion.Euler(0f, heading, 0f), 1f - Mathf.Exp(-5f * dt));
    }

    private static float GroundHeight(Vector3 p)
    {
        Terrain terrain = Terrain.activeTerrain;
        return terrain == null ? p.y : terrain.SampleHeight(p) + terrain.transform.position.y;
    }


    // ---- Camera and spotting -------------------------------------------------------------

    private void LateUpdate()
    {
        if (!cameraOwned || cam == null || Time.timeScale == 0f || heli == null) return;
        if (comms != null && comms.CutscenePlaying) return;

        Vector3 pos;
        Quaternion rot;
        float fov = defaultFieldOfView;
        bool snap = false;
        switch (phase)
        {
            case Phase.Pilot when onboardView:
                // Gimballed nose camera: stays level whatever the airframe does.
                rot = Quaternion.Euler(cameraPitch, yaw, 0f);
                pos = heli.position + Vector3.up * 0.2f * ModelScale + Quaternion.Euler(0f, yaw, 0f) * Vector3.forward * 0.36f;
                fov = 70f;
                snap = phaseTime > 0.6f;
                break;
            case Phase.Pilot:
            case Phase.Return:
            case Phase.Climb:
            {
                // Chase view behind and above the helicopter.
                float heading = phase == Phase.Pilot ? yaw : heli.eulerAngles.y;
                float pitch = phase == Phase.Pilot ? Mathf.Clamp(cameraPitch * 0.6f, 8f, 50f) : 18f;
                rot = Quaternion.Euler(pitch, heading, 0f);
                pos = heli.position + Vector3.up * 0.4f - rot * Vector3.forward * 3.6f;
                pos.y = Mathf.Max(pos.y, GroundHeight(pos) + 0.6f);
                break;
            }
            case Phase.Boomerang:
                // Wide shot of the whole throw, leaning towards the helicopter as it flies.
                pos = shotAnchor;
                rot = Quaternion.LookRotation(Vector3.Lerp(boomLook, heli.position, 0.4f) - pos, Vector3.up);
                fov = 60f;
                break;
            default:
            {
                // A camera fixed beside the rover, looking at the deck and the helicopter over it.
                pos = shotAnchor;
                Vector3 focus = heli.gameObject.activeSelf ? Vector3.Lerp(heli.position + Vector3.up * 0.35f, BayWorld(), 0.35f) : BayWorld() + Vector3.up * 0.6f;
                rot = Quaternion.LookRotation(focus - pos, Vector3.up);
                fov = 50f;
                break;
            }
        }

        Transform c = cam.transform;
        if (snap) c.SetPositionAndRotation(pos, rot);
        else
        {
            float k = 1f - Mathf.Exp(-5f * Time.deltaTime);
            c.SetPositionAndRotation(Vector3.Lerp(c.position, pos, k), Quaternion.Slerp(c.rotation, rot, k));
        }
        cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, fov, 1f - Mathf.Exp(-6f * Time.deltaTime));
    }

    /// <summary>
    /// A target is locked (marked) once it has stayed in the camera's view, in thermal mode,
    /// within range and with a clear line of sight, for <see cref="lockSeconds"/>.
    /// </summary>
    private void UpdateDetection(float dt)
    {
        if (cam == null) return;
        Vector3 eye = cam.transform.position;
        foreach (Target t in targets)
        {
            t.InView = false;
            if (!t.Available) { t.Lock = 0f; continue; }
            Vector3 aim = t.AimPoint;
            float distance = Vector3.Distance(eye, aim);
            Vector3 vp = cam.WorldToViewportPoint(aim);
            bool framed = vp.z > 0f && vp.x > 0.04f && vp.x < 0.96f && vp.y > 0.04f && vp.y < 0.96f;
            t.InView = thermal && framed && distance <= detectionRange * 1.6f && ClearView(eye, aim, t);
            if (t.Revealed) continue;
            // Lock only on what you are actually looking at: near the middle of the frame.
            bool centred = Mathf.Abs(vp.x - 0.5f) < 0.3f && Mathf.Abs(vp.y - 0.5f) < 0.3f;
            bool locking = t.InView && centred && distance <= detectionRange;
            t.Lock = locking ? t.Lock + dt : Mathf.Max(0f, t.Lock - dt * 2f);
            if (t.Lock >= lockSeconds)
            {
                t.Revealed = true;
                RoverAudio.Play(Sfx.Found, t.IsSample ? 0.85f : 0.6f);
                if (interactor != null) interactor.ShowFeedback($"Heat signature locked: {t.Name}. Marked for the rover.");
            }
        }
    }

    private bool ClearView(Vector3 eye, Vector3 aim, Target t)
    {
        if (!Physics.Linecast(eye, aim, out RaycastHit hit, Physics.DefaultRaycastLayers, QueryTriggerInteraction.Ignore))
            return true;
        Transform h = hit.transform;
        return h.IsChildOf(t.Interactable.transform) || h == transform || h.IsChildOf(transform)
            || (hit.collider.attachedRigidbody != null && !hit.collider.attachedRigidbody.isKinematic);
    }

    private void UpdateRotorSound()
    {
        if (rotorSpeed <= 0f)
        {
            RoverAudio.SetLoop(Loop.Rotor, 0f);
            return;
        }
        float near = 1f;
        if (!(phase == Phase.Pilot && onboardView) && cam != null)
            near = Mathf.Lerp(1f, 0.25f, Mathf.InverseLerp(4f, 40f, Vector3.Distance(cam.transform.position, heli.position)));
        RoverAudio.SetLoop(Loop.Rotor, rotorSpeed * 0.5f * near, 0.6f + 0.45f * rotorSpeed);
    }


    // ---- Model ---------------------------------------------------------------------------

    /// <summary>
    /// A small coaxial Mars helicopter: boxy body, mast, solar panel on top, with folding parts:
    /// four legs that swing up alongside the body and rotor blades that fold along the mast.
    /// </summary>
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
        // Insulated fuselage with a dark avionics band and a forward-looking camera.
        body.Box(RoverLook.Gold, Matrix4x4.TRS(new Vector3(0f, 0.3f, 0f), Quaternion.identity, new Vector3(0.2f, 0.15f, 0.18f)));
        body.Box(RoverLook.Body, Matrix4x4.TRS(new Vector3(0f, 0.385f, 0f), Quaternion.identity, new Vector3(0.21f, 0.025f, 0.19f)));
        body.Box(RoverLook.Dark, Matrix4x4.TRS(new Vector3(0f, 0.22f, 0f), Quaternion.identity, new Vector3(0.21f, 0.02f, 0.19f)));
        body.Box(RoverLook.Lens, Matrix4x4.TRS(new Vector3(0f, 0.25f, 0.095f), Quaternion.identity, new Vector3(0.05f, 0.04f, 0.02f)));
        // Mast through both rotor hubs to the solar panel.
        body.Tube(RoverLook.Metal, m, new Vector3(0f, 0.39f, 0f), new Vector3(0f, 0.8f, 0f), 0.012f, 8);
        body.Cylinder(RoverLook.Dark, Matrix4x4.TRS(new Vector3(0f, 0.5f, 0f), Quaternion.identity, new Vector3(0.07f, 0.05f, 0.07f)), 12);
        body.Box(RoverLook.Metal, Matrix4x4.TRS(new Vector3(0f, 0.805f, 0f), Quaternion.identity, new Vector3(0.36f, 0.01f, 0.2f)));
        body.Box(Solar, Matrix4x4.TRS(new Vector3(0f, 0.813f, 0f), Quaternion.identity, new Vector3(0.34f, 0.008f, 0.18f)));
        // Leg hinges under the body.
        for (int i = 0; i < 4; i++)
        {
            Quaternion around = Quaternion.Euler(0f, 45f + i * 90f, 0f);
            body.Box(RoverLook.Dark, Matrix4x4.TRS(around * new Vector3(0f, 0.24f, 0.1f), around, new Vector3(0.03f, 0.03f, 0.03f)));
        }
        body.ToGameObject("Fuselage", heli, materials);

        // Folding legs: each on a hinge at the body, pointing down and out to a round foot.
        for (int i = 0; i < 4; i++)
        {
            Quaternion around = Quaternion.Euler(0f, 45f + i * 90f, 0f);
            var hinge = new GameObject("Leg " + i).transform;
            hinge.SetParent(heli, false);
            hinge.localPosition = around * new Vector3(0f, 0.24f, 0.1f);
            hinge.localRotation = around;
            var leg = new ProceduralMeshKit(materials.Length);
            Vector3 foot = new Vector3(0f, -0.225f, 0.2f);
            leg.Tube(RoverLook.Metal, m, Vector3.zero, foot, 0.007f, 6);
            leg.Cylinder(RoverLook.Dark, Matrix4x4.TRS(foot, Quaternion.identity, new Vector3(0.05f, 0.012f, 0.05f)), 10);
            leg.ToGameObject("Leg Mesh", hinge, materials);
            legs.Add(hinge);
            legOpen.Add(around);
        }

        rotorLower = BuildRotor("Lower Rotor", 0.56f, materials, -1f);
        rotorUpper = BuildRotor("Upper Rotor", 0.7f, materials, 1f);
        // Markers are drawn on screen, not in the world: no colliders anywhere.
    }

    /// <summary>A rotor hub with two blades, each on its own fold hinge (upper rotor folds up, lower down).</summary>
    private Transform BuildRotor(string name, float height, Material[] materials, float foldDirection)
    {
        var rotor = new GameObject(name).transform;
        rotor.SetParent(heli, false);
        rotor.localPosition = new Vector3(0f, height, 0f);
        var hub = new ProceduralMeshKit(materials.Length);
        hub.Cylinder(RoverLook.Metal, Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(0.05f, 0.03f, 0.05f)), 12);
        hub.ToGameObject(name + " Hub", rotor, materials);
        for (int side = 0; side < 2; side++)
        {
            // Each blade is built along +x from its hinge; the second hinge is turned half a turn.
            Quaternion open = Quaternion.Euler(0f, side * 180f, 0f);
            var hinge = new GameObject("Blade Hinge").transform;
            hinge.SetParent(rotor, false);
            hinge.localPosition = Vector3.zero;
            hinge.localRotation = open;
            var blade = new ProceduralMeshKit(materials.Length);
            // Slightly twisted, wide near the root and tapered at the tip.
            Quaternion twist = Quaternion.Euler(6f, 0f, 0f);
            blade.Box(RoverLook.Dark, Matrix4x4.TRS(new Vector3(0.2f, 0f, 0f), twist, new Vector3(0.34f, 0.006f, 0.075f)));
            blade.Box(RoverLook.Dark, Matrix4x4.TRS(new Vector3(0.5f, 0f, 0f), twist, new Vector3(0.26f, 0.005f, 0.05f)));
            blade.ToGameObject("Blade", hinge, materials);
            blades.Add(hinge);
            bladeOpen.Add(open);
            bladeFoldSign.Add(foldDirection);
        }
        return rotor;
    }

    /// <summary>The launch bay in the rear deck: a dark well with a lid hinged along its back edge.</summary>
    private void BuildBay()
    {
        Material[] rp = rover.Palette;
        Transform old = transform.Find("Helicopter Bay");
        if (old != null) Destroy(old.gameObject);
        var bay = new GameObject("Helicopter Bay").transform;
        bay.SetParent(transform, false);
        bay.localPosition = BayLocal;

        var frame = new ProceduralMeshKit(RoverLook.SlotCount);
        frame.Box(RoverLook.Dark, Matrix4x4.TRS(new Vector3(0f, 0.012f, 0.26f), Quaternion.identity, new Vector3(0.56f, 0.025f, 0.04f)));
        frame.Box(RoverLook.Dark, Matrix4x4.TRS(new Vector3(0f, 0.012f, -0.26f), Quaternion.identity, new Vector3(0.56f, 0.025f, 0.04f)));
        frame.Box(RoverLook.Dark, Matrix4x4.TRS(new Vector3(0.26f, 0.012f, 0f), Quaternion.identity, new Vector3(0.04f, 0.025f, 0.56f)));
        frame.Box(RoverLook.Dark, Matrix4x4.TRS(new Vector3(-0.26f, 0.012f, 0f), Quaternion.identity, new Vector3(0.04f, 0.025f, 0.56f)));
        frame.Box(RoverLook.Lens, Matrix4x4.TRS(new Vector3(0f, 0.004f, 0f), Quaternion.identity, new Vector3(0.48f, 0.004f, 0.48f)));
        frame.ToGameObject("Bay Frame", bay, rp);

        bayLid = new GameObject("Bay Lid").transform;
        bayLid.SetParent(bay, false);
        bayLid.localPosition = new Vector3(0f, 0.03f, -0.25f); // hinge along the back edge
        var lid = new ProceduralMeshKit(RoverLook.SlotCount);
        lid.Box(RoverLook.Body, Matrix4x4.TRS(new Vector3(0f, 0f, 0.25f), Quaternion.identity, new Vector3(0.5f, 0.02f, 0.5f)));
        lid.Box(RoverLook.Gold, Matrix4x4.TRS(new Vector3(0f, 0.012f, 0.25f), Quaternion.identity, new Vector3(0.3f, 0.006f, 0.3f)));
        lid.Tube(RoverLook.Metal, Matrix4x4.identity, new Vector3(-0.24f, 0f, 0f), new Vector3(0.24f, 0f, 0f), 0.014f, 8);
        lid.ToGameObject("Lid", bayLid, rp);
    }

    /// <summary>
    /// Soft puffs of dust-coloured smoke: camera-facing quads that billow outwards, grow and fade.
    /// </summary>
    private sealed class SmokePuffs
    {
        private readonly Transform[] quads;
        private readonly Vector3[] velocity;
        private readonly float[] age, life, size;
        private readonly MeshRenderer[] renderers;
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        private readonly Transform root;
        private static readonly Color Colour = new Color(0.86f, 0.78f, 0.7f);

        public SmokePuffs(int count)
        {
            root = new GameObject("Helicopter Launch Smoke").transform;
            Shader shader = Shader.Find("Sprites/Default");
            var material = new Material(shader) { name = "Smoke Puff", mainTexture = SoftDisc() };
            quads = new Transform[count];
            renderers = new MeshRenderer[count];
            velocity = new Vector3[count];
            age = new float[count];
            life = new float[count];
            size = new float[count];
            for (int i = 0; i < count; i++)
            {
                GameObject q = GameObject.CreatePrimitive(PrimitiveType.Quad);
                UnityEngine.Object.Destroy(q.GetComponent<Collider>());
                q.transform.SetParent(root, false);
                renderers[i] = q.GetComponent<MeshRenderer>();
                renderers[i].sharedMaterial = material;
                renderers[i].shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                renderers[i].receiveShadows = false;
                q.SetActive(false);
                quads[i] = q.transform;
                life[i] = -1f;
            }
        }

        public void Burst(Vector3 origin, Vector3 up, int count, float strength)
        {
            for (int n = 0, i = 0; n < count && i < quads.Length; i++)
            {
                if (life[i] > 0f) continue;
                n++;
                Vector2 flat = Random.insideUnitCircle;
                velocity[i] = (up * Random.Range(0.6f, 2.2f) + new Vector3(flat.x, 0f, flat.y) * Random.Range(0.8f, 2.2f)) * strength;
                age[i] = 0f;
                life[i] = Random.Range(1.1f, 1.8f);
                size[i] = Random.Range(0.25f, 0.45f) * (0.6f + 0.4f * strength);
                quads[i].position = origin + new Vector3(flat.x, 0f, flat.y) * 0.15f;
                quads[i].gameObject.SetActive(true);
            }
        }

        public void Update(float dt, Camera camera)
        {
            for (int i = 0; i < quads.Length; i++)
            {
                if (life[i] <= 0f) continue;
                age[i] += dt;
                float u = age[i] / life[i];
                if (u >= 1f)
                {
                    life[i] = -1f;
                    quads[i].gameObject.SetActive(false);
                    continue;
                }
                velocity[i] *= Mathf.Exp(-2.2f * dt); // thin air still slows the puff down
                velocity[i] += Vector3.up * 0.15f * dt;
                quads[i].position += velocity[i] * dt;
                float s = size[i] * (1f + u * 2.8f);
                quads[i].localScale = Vector3.one * s;
                if (camera != null) quads[i].rotation = Quaternion.LookRotation(quads[i].position - camera.transform.position, camera.transform.up);
                Color c = Colour;
                c.a = 0.75f * (1f - u) * Mathf.Clamp01(u * 8f);
                block.SetColor("_Color", c);
                renderers[i].SetPropertyBlock(block);
            }
        }

        public void Destroy()
        {
            if (root != null) UnityEngine.Object.Destroy(root.gameObject);
        }

        private static Texture2D SoftDisc()
        {
            const int n = 64;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Smoke Disc" };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), Vector2.one * n * 0.5f) / (n * 0.5f);
                    // Lumpy edge so puffs don't look like perfect circles.
                    float lump = Mathf.PerlinNoise(x * 0.15f, y * 0.15f) * 0.35f;
                    float a = Mathf.Clamp01(1f - d - lump * d);
                    t.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
                }
            t.Apply();
            return t;
        }
    }

    // ---- HUD -----------------------------------------------------------------------------

    private void OnGUI()
    {
        if (Time.timeScale == 0f || mission == null || !mission.IsMissionStarted) return;
        if (mission.State == MissionState.Completed || mission.Transmitting) return;
        if (comms != null && comms.CutscenePlaying) return;
        EnsureStyles();
        bool roverCamera = cameraRig == null || !cameraRig.CinematicOverride;

        if (phase == Phase.Pilot) DrawPilotView();
        else if (roverCamera) DrawTargetMarkers();
        else if (phase != Phase.Docked) DrawDeployBanner();

        if (Time.unscaledTime < staticFlashUntil)
            CommsRangeMonitor.DrawStatic((staticFlashUntil - Time.unscaledTime) / StaticFlashTime);
    }

    /// <summary>Short status for the HUD and the launch/landing shots.</summary>
    public string StatusText() => phase switch
    {
        Phase.Docked when Charge >= 99.95f => "STOWED · FULL",
        Phase.Docked when Charge >= minLaunchCharge => "STOWED · READY",
        Phase.Docked => "STOWED · CHARGING",
        Phase.Launch => "LAUNCH",
        Phase.Climb => "CLIMB",
        Phase.Pilot => "FLIGHT",
        Phase.Return => returningForBattery ? "LOW BATTERY · RTB" : "RETURNING",
        Phase.Stow => "STOWING",
        Phase.Boomerang => "BOOMERANG!",
        _ => "ALIGNING OVER BAY"
    };

    private void DrawDeployBanner()
    {
        float s = FlightHud.Scale;
        FlightHud.Text(new Rect(24f * s, 20f * s, 400f * s, 22f * s), "SCOUT", Mathf.RoundToInt(18f * s), FlightHud.Green, TextAnchor.MiddleLeft, true);
        FlightHud.Text(new Rect(24f * s, 42f * s, 400f * s, 18f * s), StatusText(), Mathf.RoundToInt(13f * s), FlightHud.Green);
    }

    private readonly List<HudCaret> carets = new List<HudCaret>();

    /// <summary>
    /// The helicopter's camera feed while you fly it: a flight HUD (heading tape, conformal pitch
    /// ladder, ground-speed and altitude tapes, battery and range), plus the thermal palette and lock-ons.
    /// </summary>
    private void DrawPilotView()
    {
        if (cam == null) return;
        float w = Screen.width, h = Screen.height, s = FlightHud.Scale;
        Color hud = FlightHud.Green;
        if (thermal)
        {
            // Cold ground: wash the image deep blue-violet, with faint scan lines.
            Fill(new Rect(0f, 0f, w, h), new Color(0.05f, 0.02f, 0.3f, 0.55f));
            for (float y = (Time.time * 40f) % 4f; y < h; y += 4f)
                Fill(new Rect(0f, y, w, 1f), new Color(0.4f, 0.6f, 1f, 0.035f));
            // The rover's radioisotope generator runs hot, so the rover itself glows.
            DrawHeatBlob(transform.position - transform.forward * 1.9f + Vector3.up * 1.2f, 0.5f, 0.7f, "ROVER", null, 60f);
            foreach (Target t in targets)
            {
                if (!t.InView) continue;
                float pulse = 0.8f + 0.2f * Mathf.Sin(Time.time * 5f);
                float distance = Vector3.Distance(cam.transform.position, t.AimPoint);
                string label = t.Revealed ? $"{t.Name} · MARKED"
                    : t.Lock > 0f ? $"LOCK {Mathf.Clamp01(t.Lock / lockSeconds) * 100f:0}%"
                    : distance > detectionRange ? $"HEAT · {distance:0} m"
                    : "HEAT · CENTRE TO LOCK";
                // Faint until close enough to lock.
                float strength = pulse * Mathf.Lerp(1f, 0.45f, Mathf.InverseLerp(detectionRange, detectionRange * 1.6f, distance));
                DrawHeatBlob(t.AimPoint, t.IsSample ? 1.4f : 2.6f, strength, label, t.Revealed || t.Lock <= 0f ? null : (float?)(t.Lock / lockSeconds));
            }
        }

        Vector2 centre = new Vector2(w * 0.5f, h * 0.5f);
        float altitude = heli.position.y - GroundHeight(heli.position);
        Vector3 off = heli.position - transform.position; off.y = 0f;
        float range = off.magnitude;
        Vector3 flat = new Vector3(hudVelocity.x, 0f, hudVelocity.z);
        float heading = cam.transform.eulerAngles.y;

        // Viewfinder frame, conformal horizon and pitch ladder, boresight and flight path.
        FlightHud.CornerFrame(new Rect(w * 0.04f, h * 0.06f, w * 0.92f, h * 0.88f), 36f * s, 2f, FlightHud.GreenDim);
        FlightHud.PitchLadder(cam, hud, s);
        if (onboardView) FlightHud.Boresight(centre, s, hud);
        else FlightHud.Circle(centre, 4f * s, 1.5f, hud, 10);
        FlightHud.FlightPathMarker(cam, hudVelocity, s, hud);

        // Heading tape with the bearing home and to marked targets.
        carets.Clear();
        if (range > 2f)
        {
            Vector3 home = transform.position - heli.position;
            carets.Add(new HudCaret(Mathf.Atan2(home.x, home.z) * Mathf.Rad2Deg, FlightHud.Cyan, "HOME"));
        }
        foreach (Target t in targets)
        {
            if (!t.Revealed || !t.Available) continue;
            Vector3 d = t.Position - heli.position;
            carets.Add(new HudCaret(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, FlightHud.Amber, t.IsSample ? "SMP" : "SITE"));
        }
        FlightHud.HeadingTape(new Rect(centre.x - 230f * s, 46f * s, 460f * s, 34f * s), heading, hud, s, carets);

        // Ground speed (left) and height above ground (right).
        float tapeH = h * 0.42f;
        FlightHud.VerticalTape(new Rect(centre.x - h * 0.5f - 20f * s, centre.y - tapeH * 0.5f, 10f * s, tapeH),
            flat.magnitude, 34f * s, 0.5f, 2, "0.0", false, "GS m/s", hud, s, 0f);
        FlightHud.VerticalTape(new Rect(centre.x + h * 0.5f + 10f * s, centre.y - tapeH * 0.5f, 10f * s, tapeH),
            altitude, 9f * s, 1f, 5, "0", true, "AGL m", hud, s, 0f);
        float vs = hudVelocity.y;
        FlightHud.Text(new Rect(centre.x + h * 0.5f + 20f * s, centre.y + tapeH * 0.5f + 6f * s, 120f * s, 18f * s),
            $"VS {(vs >= 0f ? "+" : "")}{vs:0.0}", Mathf.RoundToInt(13f * s), hud);

        // Mode block, top left.
        float x0 = w * 0.04f + 18f * s, y0 = h * 0.06f + 14f * s;
        FlightHud.Text(new Rect(x0, y0, 300f * s, 22f * s), thermal ? "SCOUT · IR" : "SCOUT · EO", Mathf.RoundToInt(18f * s), hud, TextAnchor.MiddleLeft, true);
        FlightHud.Text(new Rect(x0, y0 + 22f * s, 300f * s, 18f * s), $"{(onboardView ? "NOSE CAM" : "CHASE")}   TILT {cameraPitch:0}°", Mathf.RoundToInt(13f * s), hud);
        if (Mathf.Repeat(Time.unscaledTime, 1f) < 0.6f)
            FlightHud.Text(new Rect(w * 0.96f - 120f * s, y0, 100f * s, 22f * s), "● REC", Mathf.RoundToInt(14f * s), FlightHud.Red, TextAnchor.MiddleRight, true);

        // Battery and range, bottom left.
        float yb = h * 0.94f - 70f * s;
        float frac = Charge / 100f;
        Color battery = frac < 0.2f ? FlightHud.Red : frac < 0.4f ? FlightHud.Amber : hud;
        FlightHud.Text(new Rect(x0, yb, 90f * s, 18f * s), "BATT", Mathf.RoundToInt(12f * s), hud, TextAnchor.MiddleLeft, true);
        FlightHud.Bar(new Rect(x0 + 52f * s, yb + 3f * s, 150f * s, 12f * s), frac, battery, hud);
        FlightHud.Text(new Rect(x0 + 210f * s, yb, 60f * s, 18f * s), $"{Charge:0}%", Mathf.RoundToInt(13f * s), battery, TextAnchor.MiddleLeft, true);
        float rangeFrac = range / radioRange;
        Color rangeColour = rangeFrac > 0.85f ? FlightHud.Amber : hud;
        FlightHud.Text(new Rect(x0, yb + 22f * s, 90f * s, 18f * s), "LINK", Mathf.RoundToInt(12f * s), hud, TextAnchor.MiddleLeft, true);
        FlightHud.Bar(new Rect(x0 + 52f * s, yb + 25f * s, 150f * s, 12f * s), 1f - rangeFrac, rangeColour, hud);
        FlightHud.Text(new Rect(x0 + 210f * s, yb + 22f * s, 80f * s, 18f * s), $"{range:0} m", Mathf.RoundToInt(13f * s), rangeColour, TextAnchor.MiddleLeft, true);
        if (returningForBattery)
            FlightHud.Text(new Rect(x0, yb + 44f * s, 300f * s, 18f * s), "AUTO RTB · LOW BATTERY", Mathf.RoundToInt(13f * s), FlightHud.Red, TextAnchor.MiddleLeft, true);

        // Marked targets, bottom right.
        float xr = w * 0.96f - 18f * s;
        FlightHud.Text(new Rect(xr - 260f * s, yb, 260f * s, 18f * s), "MARKED", Mathf.RoundToInt(12f * s), hud, TextAnchor.MiddleRight, true);
        FlightHud.Text(new Rect(xr - 260f * s, yb + 22f * s, 260f * s, 18f * s),
            $"SMP {SamplesFound}   SITE {TargetsFound - SamplesFound}", Mathf.RoundToInt(15f * s), hud, TextAnchor.MiddleRight, true);

        if (rangeFrac > 0.85f && Mathf.Repeat(Time.unscaledTime, 0.7f) < 0.45f)
            FlightHud.Text(new Rect(0f, h * 0.22f, w, 26f * s), "RANGE LIMIT", Mathf.RoundToInt(20f * s), FlightHud.Amber, TextAnchor.MiddleCenter, true);

        if (thermal)
        {
            Rect bar = new Rect(w * 0.5f - 120f * s, h * 0.94f - 18f * s, 240f * s, 8f * s);
            GUI.DrawTexture(bar, legend);
            FlightHud.Outline(bar, 1f, FlightHud.GreenDim);
        }
    }

    private void DrawHeatBlob(Vector3 world, float metres, float intensity, string label, float? lockProgress, float maxRadius = 110f)
    {
        if (!ToGui(world, out Vector2 centre)) return;
        if (!ToGui(world + cam.transform.right * metres, out Vector2 edge)) return;
        float r = Mathf.Clamp(Vector2.Distance(centre, edge), 12f, maxRadius);
        GUI.color = new Color(1f, 1f, 1f, intensity);
        GUI.DrawTexture(new Rect(centre.x - r, centre.y - r, r * 2f, r * 2f), heat);
        GUI.color = Color.white;
        if (lockProgress.HasValue)
        {
            // Corner brackets close in as the lock completes.
            float s = Mathf.Lerp(r * 1.8f, r * 0.9f, Mathf.Clamp01(lockProgress.Value)) + 10f;
            Color c = new Color(0.6f, 1f, 1f, 0.9f);
            for (int i = 0; i < 4; i++)
            {
                float sx = (i & 1) == 0 ? -1f : 1f, sy = (i & 2) == 0 ? -1f : 1f;
                Vector2 corner = centre + new Vector2(sx * s, sy * s);
                Fill(new Rect(sx < 0 ? corner.x : corner.x - 12f, corner.y - (sy < 0 ? 0f : 2f), 12f, 2f), c);
                Fill(new Rect(corner.x - (sx < 0 ? 0f : 2f), sy < 0 ? corner.y : corner.y - 12f, 2f, 12f), c);
            }
        }
        GUI.Label(new Rect(centre.x - 100f, centre.y + r * 0.6f + 6f, 200f, 22f), label, labelStyle);
    }

    /// <summary>Found targets, marked in every rover camera view (clamped to the screen edge when out of view).</summary>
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
                g = behind ? c + d * s : c + d * Mathf.Min(1f, s);
            }
            float distance = Vector3.Distance(transform.position, t.Position);
            float pulse = 0.75f + 0.25f * Mathf.Sin(Time.time * 4f + t.Position.x);
            float size = onScreen ? Mathf.Lerp(46f, 26f, Mathf.InverseLerp(5f, 40f, distance)) : 26f;
            GUI.color = new Color(1f, 1f, 1f, pulse);
            GUI.DrawTexture(new Rect(g.x - size * 0.5f, g.y - size * 0.5f, size, size), heat);
            GUI.color = Color.white;
            GUI.Label(new Rect(g.x - 90f, g.y + size * 0.45f, 180f, 20f), $"{t.Name}  {distance:0} m", markerStyle);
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
        warnStyle = new GUIStyle(labelStyle) { fontSize = 20 };
        warnStyle.normal.textColor = new Color(1f, 0.45f, 0.3f);
    }
}
