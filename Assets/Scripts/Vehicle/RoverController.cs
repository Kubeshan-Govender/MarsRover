using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Builds and drives a simple six wheel rocker-bogie rover. Rocker and bogie
/// members are rigid bodies joined by hinges; the wheels use hinged capsule
/// colliders and motor torque, with no WheelColliders or suspension springs.
/// </summary>
[RequireComponent(typeof(Rigidbody))]
public sealed class RoverController : MonoBehaviour
{
    [Header("Drive")]
    [SerializeField, Min(0f), Tooltip("Wheel motor torque (N·m). Kept above what tyre grip can transmit, so grip, not the motor, limits traction.")]
    private float wheelMotorForce = 2200f;
    [SerializeField, Min(0.1f)] private float maximumSpeedKph = 5f;
    [SerializeField, Min(0f)] private float brakeForce = 3000f;
    [SerializeField, Min(0f), Tooltip("Hold torque with no input; real rover drive motors do not freewheel")] private float idleHoldForce = 3000f;
    [SerializeField, Min(0.1f), Tooltip("Commanded speed ramp (m/s²). Gentle ramps keep the bogies from pitching under drive torque.")]
    private float driveAcceleration = 1.2f;
    [SerializeField, Min(1f), Tooltip("Commanded turn-rate ramp (deg/s²)")] private float turnAcceleration = 60f;
    [SerializeField, Range(20f, 80f), Tooltip("Fault protection: past this pitch/roll, drive that would tip further is cut")]
    private float tiltProtectionDegrees = 40f;
    [SerializeField, Min(0f), Tooltip("How far (m/s) the wheels may run ahead of the body's actual speed. 0 disables.")]
    private float wheelSlipAllowance = 0.35f;
    [SerializeField, Min(0f), Tooltip("How fast (m/s per second) the slip cap relaxes while stalled against an obstacle")]
    private float stallCreepRate = 0.6f;
    [SerializeField, Min(0f), Tooltip("Extra wheel speed (m/s) allowed after a long stall, to creep over obstacles")]
    private float maxStallCreep = 1.2f;
    private float stallCreep;
    [SerializeField, Min(0f), Tooltip("Seconds of stalled pushing before drive cuts out (0 disables)")]
    private float stallFaultSeconds = 2.5f;
    private float stallTimer;
    private float smoothedBodySpeed;
    private float backOffRemaining;
    private bool stallFault;
    private float stallFaultDirection;    [Header("Rocker-bogie pivots")]
    [SerializeField, Range(5f, 60f)] private float rockerLimitDegrees = 38f;
    [SerializeField, Range(5f, 80f)] private float bogieLimitDegrees = 55f;
    [SerializeField, Range(5f, 45f)] private float differentialLimitDegrees = 25f;
    [SerializeField, Min(0f), Tooltip("Damping on the bogie pivot. Slows sudden drive-torque kicks that flick the middle wheel up, while still letting the bogie follow terrain.")]
    private float bogieDamping = 60f;
    [SerializeField, Range(0f, 1f), Tooltip("Torque left on a bogie's trailing wheel while its leading wheel is off the ground. Lower values settle a lifted middle wheel faster.")]
    private float bogieLiftTorqueScale = 0.3f;

    // Like Curiosity/Perseverance, the four corner wheels steer about a vertical axis and
    // the middle pair stays fixed. Steering angles are held by hard hinge limits (no spring).
    [Header("Corner-wheel steering")]
    [SerializeField, Range(10f, 60f)] private float maxSteerDegrees = 45f;
    [SerializeField, Min(10f)] private float steerRateDegrees = 120f;
    [SerializeField, Min(1f)] private float minimumTurnRadius = 4f;
    [SerializeField, Min(1f)] private float pointTurnDegreesPerSecond = 30f;

    // Geometry in rover-local metres (+Z forward, X mirrored per side). Proportions follow
    // Curiosity/Perseverance: rocker pivot high on the body side, front wheel on the rocker's
    // front leg, bogie hanging from the rocker's rear leg with the middle and rear wheels.
    // With the rocker pivot above the middle wheel and the bogie pivot midway between the
    // middle and rear wheels, each wheel carries roughly a third of its side's load.
    [Header("Rocker-bogie geometry")]
    [SerializeField] private float wheelTrackX = 1.70f;
    [SerializeField] private float armX = 1.40f;
    [SerializeField] private float hubY = 0.08f;
    [SerializeField] private float frontWheelZ = 1.40f;
    [SerializeField] private float middleWheelZ = 0f;
    [SerializeField] private float rearWheelZ = -1.40f;
    [SerializeField, Tooltip("Rocker pivot (y, z) on the chassis side")] private Vector2 rockerPivotYZ = new Vector2(0.90f, 0f);
    // Kept low and slightly ahead of centre: wheel traction acts at ground level, so the higher
    // the pivot, the harder drive torque tips the bogie nose-up and lifts the middle wheel.
    [SerializeField, Tooltip("Bogie pivot (y, z) at the rear of the rocker")] private Vector2 bogiePivotPosition = new Vector2(0.24f, -0.62f);
    [SerializeField, Tooltip("Height of the corner steering heads above the wheel tops")] private float steerHeadClearance = 0.08f;
    [SerializeField, Tooltip("Differential bar pivot on top of the body; z must be ahead of the rocker pivot")]
    private Vector3 differentialPivot = new Vector3(0f, 1.45f, 0.55f);
    [SerializeField, Min(0.1f)] private float wheelRadius = 0.36f;
    [Header("Recovery")]
    [SerializeField, Min(0f)] private float recoveryCooldown = 2f;
    [SerializeField, Min(0f)] private float safePositionUpdateInterval = 1f;

    private Rigidbody chassisBody;
    private HingeJoint[] wheelMotors = new HingeJoint[6];
    private Rigidbody[] articulatedBodies;
    private CapsuleCollider[] wheelColliders = new CapsuleCollider[6];
    private int[] wheelAxisSigns = new int[6];
    private bool[] grounded = new bool[6];
    private readonly bool[] wheelLoaded = new bool[6];
    private readonly float[] bogieTorqueScale = { 1f, 1f };
    private float driveInput;
    private float steerInput;
    private bool brakeInput;
    private bool wasdInputReceived;
    private bool recoveryRequested;
    private bool recoveryInputLock;
    private Vector3 safePosition;
    private Quaternion safeRotation;
    private float nextSafePositionTime;
    private float lastRecoveryTime = -10f;
    private float recoveryMessageUntil;
    private int sandContactCount;
    private ParticleSystem sandDust;
    private RoverSurfaceType currentSurface = RoverSurfaceType.HardPackedSoil;
    [Header("Appearance")]
    [SerializeField, Tooltip("Material slots used by RoverLook: body, titanium, black, gold foil, wheel, lens.")]
    private Material[] palette;
    private Material hardwareMaterial; // titanium frame
    private Material accentMaterial;   // black joints and pivots
    private Material bodyMaterial;     // white body panels

    public Material[] Palette
    {
        get
        {
            if (palette == null || palette.Length < RoverLook.SlotCount) palette = RoverLook.CreatePalette();
            return palette;
        }
    }

    /// <summary>Set by the instrument arm while it is deployed: drive input is ignored and the brakes are held.</summary>
    public bool HoldPosition { get; set; }
    /// <summary>Set during cutscenes: the player has no control and the brakes are held.</summary>
    public bool CinematicHold { get; set; }
    /// <summary>Hides the driving help while another system (e.g. the helicopter) has the screen.</summary>
    public bool HideHud { get; set; }
    /// <summary>Set by RoverEmotes: drive/steer used while the player isn't pressing WASD.</summary>
    public bool EmoteActive { get; set; }
    public float EmoteDrive { get; set; }
    public float EmoteSteer { get; set; }
    /// <summary>True while any of W, A, S or D is held.</summary>
    public bool PlayerSteering { get; private set; }
    public float SpeedKph => chassisBody == null ? 0f : chassisBody.linearVelocity.magnitude * 3.6f;
    public string CurrentSurfaceName => RoverSurface.DisplayName(currentSurface);
    /// <summary>Drive cut out after stalling against an obstacle (shown as a HUD caution).</summary>
    public bool StallFault => stallFault;
    /// <summary>True for a moment after the rover was recovered to its last safe position.</summary>
    public bool RecentlyRecovered => Time.time < recoveryMessageUntil;
    /// <summary>Linear velocity of the chassis, for the HUD's flight-path marker.</summary>
    public Vector3 Velocity => chassisBody == null ? Vector3.zero : chassisBody.linearVelocity;

    private static readonly string[] WheelNames =
    {
        "Left Front Wheel", "Left Middle Wheel", "Left Rear Wheel",
        "Right Front Wheel", "Right Middle Wheel", "Right Rear Wheel"
    };

    // Body slots: 0-3 rockers/bogies, 4-9 wheels, 10 differential bar, 11-16 steering knuckles (by wheel index).
    private const int BodySlotCount = 17;
    private static readonly string[] LinkNames =
    {
        "Left Rocker", "Left Bogie", "Right Rocker", "Right Bogie"
    };
    private const string DifferentialBarName = "Differential Bar";
    private static readonly string[] LegacyPartNames = { "Left Differential Link", "Right Differential Link" };
    private static readonly string[] FixedMountNames = { "Differential Mount", "Left Rocker Mount", "Right Rocker Mount" };

    private readonly HingeJoint[] steerHinges = new HingeJoint[6];
    private readonly float[] steerAngles = new float[6];
    private readonly float[] steerTargets = new float[6];
    private readonly float[] wheelRollSpeed = new float[6];

    private static bool IsCornerWheel(int wheelIndex) => wheelIndex % 3 != 1;
    private static string KnuckleName(int wheelIndex) => WheelNames[wheelIndex].Replace(" Wheel", " Steering");
    private float SteerHeadY => hubY + wheelRadius + steerHeadClearance;

    private void Awake()
    {
        Time.timeScale = 1f;
        chassisBody = GetComponent<Rigidbody>();
        chassisBody.mass = 1000f;
        chassisBody.centerOfMass = new Vector3(0f, -0.22f, 0f);
        chassisBody.angularDamping = 3f;
        EnsureAppearance();
        // Older prefabs lack the current linkage; rebuild them so the rover always matches the code.
        if (!BindArticulatedSuspension()) BuildArticulatedSuspension();
        foreach (CapsuleCollider wheel in wheelColliders)
            if (wheel != null) wheel.material = GetWheelPhysicsMaterial();
        ConfigureSolver();
        IgnoreInternalCollisions();
        CaptureRestPose();
        DetachArticulatedBodiesForPhysics();
        CreateDustEffect();
        // The map edge is a satellite-coverage warning rather than a hard wall.
        if (GetComponent<RoverAudio>() == null) gameObject.AddComponent<RoverAudio>();
        if (GetComponent<CameraBootEffect>() == null) gameObject.AddComponent<CameraBootEffect>();
        if (GetComponent<CommsRangeMonitor>() == null) gameObject.AddComponent<CommsRangeMonitor>();
        if (GetComponent<RoverEmotes>() == null) gameObject.AddComponent<RoverEmotes>();
        if (GetComponent<MarsHelicopter>() == null) gameObject.AddComponent<MarsHelicopter>();
        if (GetComponent<DataUplinkCutscene>() == null) gameObject.AddComponent<DataUplinkCutscene>();
        // Front end and presentation: landing intro, main menu, tutorial coach and camera HUD.
        if (GetComponent<RoverHud>() == null) gameObject.AddComponent<RoverHud>();
        if (GetComponent<TutorialDirector>() == null) gameObject.AddComponent<TutorialDirector>();
        if (GetComponent<IntroCinematic>() == null) gameObject.AddComponent<IntroCinematic>();
        if (GetComponent<GameFlow>() == null) gameObject.AddComponent<GameFlow>();
        safePosition = chassisBody.position;
        safeRotation = UprightRotation(chassisBody.rotation);
    }

    /// <summary>Rebuilds and serializes the physical rig as children of the prefab root.</summary>
    public void BuildArticulatedRigForEditor()
    {
        chassisBody = GetComponent<Rigidbody>();
        if (chassisBody == null) chassisBody = gameObject.AddComponent<Rigidbody>();
        EnsureAppearance();
        BuildArticulatedSuspension();
    }

    /// <summary>
    /// Makes sure the rover has its detailed body and material palette. The editor builder
    /// bakes both into the prefab; older prefabs get them generated here at runtime.
    /// </summary>
    private void EnsureAppearance()
    {
        if (palette == null || palette.Length < RoverLook.SlotCount || System.Array.IndexOf(palette, null) >= 0)
            palette = RoverLook.CreatePalette();
        if (!RoverLook.HasBody(transform)) RoverLook.BuildBody(transform, palette);
        hardwareMaterial = palette[RoverLook.Metal];
        accentMaterial = palette[RoverLook.Dark];
        bodyMaterial = palette[RoverLook.Body];
    }

    /// <summary>Editor hook: rebuilds the detailed body (used when baking the prefab).</summary>
    public void BuildAppearanceForEditor(Material[] materials)
    {
        palette = materials;
        RoverLook.BuildBody(transform, palette);
    }

    private bool BindArticulatedSuspension()
    {
        articulatedBodies = new Rigidbody[BodySlotCount];
        wheelMotors = new HingeJoint[6];
        wheelColliders = new CapsuleCollider[6];
        wheelAxisSigns = new int[6];
        for (int i = 0; i < LinkNames.Length; i++)
        {
            Rigidbody link = FindBody(LinkNames[i]);
            if (link == null) return false;
            articulatedBodies[i] = link;
        }
        for (int i = 0; i < WheelNames.Length; i++)
        {
            Transform wheel = transform.Find(WheelNames[i]);
            if (wheel == null) return false;
            wheelMotors[i] = wheel.GetComponent<HingeJoint>();
            wheelColliders[i] = wheel.GetComponent<CapsuleCollider>();
            if (wheelMotors[i] == null || wheelColliders[i] == null) return false;
            articulatedBodies[i + 4] = wheel.GetComponent<Rigidbody>();
            wheelAxisSigns[i] = i < 3 ? -1 : 1;
            steerHinges[i] = null;
            if (!IsCornerWheel(i)) continue;
            Rigidbody knuckle = FindBody(KnuckleName(i));
            if (knuckle == null) return false;
            articulatedBodies[11 + i] = knuckle;
            steerHinges[i] = knuckle.GetComponent<HingeJoint>();
            if (steerHinges[i] == null) return false;
        }
        articulatedBodies[10] = FindBody(DifferentialBarName);
        return articulatedBodies[10] != null && articulatedBodies[0].GetComponent<ConfigurableJoint>() != null
            && builtRigVersion == RigVersion;
    }

    // Bump when the generated geometry changes so saved prefabs rebuild instead of binding stale parts.
    private const int RigVersion = 9;
    [SerializeField, HideInInspector] private int builtRigVersion;

    private Rigidbody FindBody(string childName)
    {
        Transform child = transform.Find(childName);
        return child == null ? null : child.GetComponent<Rigidbody>();
    }

    private void ClearArticulatedRig()
    {
        var names = new System.Collections.Generic.List<string>(LinkNames);
        names.AddRange(WheelNames);
        for (int i = 0; i < WheelNames.Length; i++) names.Add(KnuckleName(i));
        names.Add(DifferentialBarName);
        names.AddRange(LegacyPartNames);
        names.AddRange(FixedMountNames);
        foreach (string partName in names)
        {
            Transform part;
            while ((part = transform.Find(partName)) != null) DestroyImmediate(part.gameObject);
        }
    }

    /// <summary>
    /// Builds the spring-free rocker-bogie: per side a rocker (front wheel) pinned to the
    /// body, a bogie (middle + rear wheels) pinned to the rocker's rear leg, and a
    /// differential bar on the deck coupled to both rockers so one can only rise as the
    /// other falls. The body therefore pitches by the average of the two rocker angles.
    /// Corner wheels hang from steering knuckles under actuator heads, as on the real rovers.
    /// </summary>
    private void BuildArticulatedSuspension()
    {
        ClearArticulatedRig();
        builtRigVersion = RigVersion;
        articulatedBodies = new Rigidbody[BodySlotCount];
        wheelMotors = new HingeJoint[6];
        wheelColliders = new CapsuleCollider[6];
        wheelAxisSigns = new int[6];

        if (differentialPivot.z <= rockerPivotYZ.y + 0.05f)
            Debug.LogWarning("Differential pivot should sit ahead of the rocker pivot, or the coupling has no lever arm.", this);

        // Differential bar: a see-saw across the deck, pivoting about the forward axis.
        Rigidbody bar = CreateLinkBody(DifferentialBarName, differentialPivot, 30f);
        AddBeam(bar.transform, "Bar", differentialPivot + Vector3.left * armX, differentialPivot + Vector3.right * armX,
            0.1f, hardwareMaterial, true);
        AddCylinder(bar.transform, "Bar Pivot Boss", differentialPivot, Vector3.forward, 0.16f, 0.2f, hardwareMaterial);
        ConnectHinge(bar, chassisBody, transform.TransformPoint(differentialPivot), transform.forward, differentialLimitDegrees);
        articulatedBodies[10] = bar;
        Transform mount = new GameObject(FixedMountNames[0]).transform;
        mount.SetParent(transform, false);
        AddBeam(mount, "Pylon", new Vector3(0f, 1.28f, differentialPivot.z), differentialPivot - Vector3.up * 0.06f,
            0.16f, hardwareMaterial, false);

        float headY = SteerHeadY;
        int wheelIndex = 0;
        for (int side = -1; side <= 1; side += 2)
        {
            string prefix = side < 0 ? "Left" : "Right";
            float ax = side * armX;
            Vector3 axis = transform.right * side;
            Vector3 rockerPivot = new Vector3(ax, rockerPivotYZ.x, rockerPivotYZ.y);
            Vector3 bogiePivot = new Vector3(ax, bogiePivotPosition.x, bogiePivotPosition.y);
            Vector3 frontHead = new Vector3(ax, headY, frontWheelZ);
            Vector3 middleHub = new Vector3(ax, hubY, middleWheelZ);
            Vector3 rearHead = new Vector3(ax, headY, rearWheelZ);

            // Rocker: front leg out to the front steering head, rear leg back to the bogie pivot.
            Rigidbody rocker = CreateLinkBody(prefix + " Rocker", rockerPivot, 80f);
            AddBeam(rocker.transform, "Front Leg", rockerPivot, frontHead, 0.12f, hardwareMaterial, true);
            AddBeam(rocker.transform, "Rear Leg", rockerPivot, bogiePivot, 0.12f, hardwareMaterial, true);
            AddCylinder(rocker.transform, "Pivot Boss", rockerPivot, Vector3.right, 0.22f, 0.18f, accentMaterial);
            ConnectHinge(rocker, chassisBody, transform.TransformPoint(rockerPivot), axis, rockerLimitDegrees);
            articulatedBodies[side < 0 ? 0 : 2] = rocker;

            Transform rockerMount = new GameObject(prefix + " Rocker Mount").transform;
            rockerMount.SetParent(transform, false);
            AddCylinder(rockerMount, "Pivot Shaft", new Vector3(side * (armX - 0.12f), rockerPivotYZ.x, rockerPivotYZ.y),
                Vector3.right, 0.12f, 0.2f, hardwareMaterial);

            // Bogie: front leg down to the fixed middle wheel, rear leg to the rear steering head.
            Rigidbody bogie = CreateLinkBody(prefix + " Bogie", bogiePivot, 60f);
            AddBeam(bogie.transform, "Front Leg", bogiePivot, middleHub, 0.11f, hardwareMaterial, true);
            AddBeam(bogie.transform, "Rear Leg", bogiePivot, rearHead, 0.11f, hardwareMaterial, true);
            AddCylinder(bogie.transform, "Pivot Boss", bogiePivot, Vector3.right, 0.18f, 0.2f, hardwareMaterial);
            AddStubAxle(bogie.transform, middleHub, side * wheelTrackX);
            ConnectHinge(bogie, rocker, transform.TransformPoint(bogiePivot), axis, bogieLimitDegrees);
            articulatedBodies[side < 0 ? 1 : 3] = bogie;

            // Differential coupling: a lever ahead of the rocker pivot is tied to the bar end by a
            // rigid vertical constraint (one locked axis, no spring), standing in for the push rod.
            Vector3 barEnd = new Vector3(ax, differentialPivot.y, differentialPivot.z);
            Vector3 lever = new Vector3(ax, rockerPivotYZ.x, differentialPivot.z);
            AddBeam(rocker.transform, "Differential Lever", rockerPivot, lever, 0.09f, hardwareMaterial, false);
            AddBeam(bar.transform, prefix + " Link Rod", barEnd, lever, 0.06f, hardwareMaterial, false);
            ConnectDifferential(rocker, bar, transform.TransformPoint(lever));

            CreateCornerWheel(wheelIndex++, rocker, side, frontWheelZ);
            CreateWheel(wheelIndex++, prefix + " Middle Wheel", new Vector3(side * wheelTrackX, hubY, middleWheelZ), bogie, side);
            CreateCornerWheel(wheelIndex++, bogie, side, rearWheelZ);
        }
    }

    /// <summary>Steering head on the arm, a fork knuckle that yaws under it, and the wheel on the fork.</summary>
    private void CreateCornerWheel(int index, Rigidbody arm, int side, float z)
    {
        float ax = side * armX;
        float wx = side * wheelTrackX;
        float headY = SteerHeadY;
        float forkX = wx - side * (0.2f + 0.07f);
        float forkTopY = headY - 0.02f;
        Vector3 steerAxisPoint = new Vector3(wx, headY, z);

        AddBeam(arm.transform, "Steering Bracket", new Vector3(ax, headY, z), steerAxisPoint, 0.11f, hardwareMaterial, false);
        AddCylinder(arm.transform, "Steering Actuator", steerAxisPoint + Vector3.up * 0.05f, Vector3.up, 0.2f, 0.12f, bodyMaterial);

        Rigidbody knuckle = CreateLinkBody(KnuckleName(index), steerAxisPoint, 25f);
        AddBeam(knuckle.transform, "Fork Top", new Vector3(wx, forkTopY, z), new Vector3(forkX, forkTopY, z), 0.08f, hardwareMaterial, false);
        AddBeam(knuckle.transform, "Fork Leg", new Vector3(forkX, forkTopY, z), new Vector3(forkX, hubY, z), 0.08f, hardwareMaterial, true);
        AddBeam(knuckle.transform, "Axle", new Vector3(forkX, hubY, z), new Vector3(wx, hubY, z), 0.07f, hardwareMaterial, false);
        HingeJoint steer = ConnectHinge(knuckle, arm, transform.TransformPoint(steerAxisPoint), transform.up, 0f);
        SetSteerLimit(steer, 0f);
        steerHinges[index] = steer;
        articulatedBodies[11 + index] = knuckle;

        CreateWheel(index, WheelNames[index], new Vector3(wx, hubY, z), knuckle, side);
    }

    private void ConfigureSolver()
    {
        // The differential closes a kinematic loop (body-rocker-bar-body); extra
        // iterations keep the rigid joints from drifting.
        chassisBody.solverIterations = 24;
        chassisBody.solverVelocityIterations = 8;
        foreach (Rigidbody part in articulatedBodies)
        {
            if (part == null) continue;
            part.solverIterations = 24;
            part.solverVelocityIterations = 8;
            part.maxDepenetrationVelocity = 2f;
            foreach (Joint joint in part.GetComponents<Joint>()) BalanceJointMasses(joint);
        }

        // Damper only (no spring), so the bogie keeps no preferred angle on rough ground.
        for (int slot = 1; slot <= 3; slot += 2)
        {
            HingeJoint bogiePivot = articulatedBodies[slot] == null ? null : articulatedBodies[slot].GetComponent<HingeJoint>();
            if (bogiePivot == null) continue;
            JointSpring damper = bogiePivot.spring;
            damper.spring = 0f;
            damper.damper = bogieDamping;
            damper.targetPosition = 0f;
            bogiePivot.spring = damper;
            bogiePivot.useSpring = bogieDamping > 0f;
        }
    }

    /// <summary>
    /// PhysX joints go soft when the two bodies differ hugely in mass (a 1000 kg body on a
    /// 25 kg knuckle). Present the heavier body as lighter to each joint so the effective
    /// ratio stays small; the joints then hold the arms rigid instead of letting them flex.
    /// </summary>
    private static void BalanceJointMasses(Joint joint)
    {
        const float maxRatio = 2f;
        Rigidbody self = joint.GetComponent<Rigidbody>();
        Rigidbody other = joint.connectedBody;
        joint.massScale = 1f;
        joint.connectedMassScale = 1f;
        if (self == null || other == null) return;
        float ratio = other.mass / self.mass;
        if (ratio > maxRatio) joint.connectedMassScale = ratio / maxRatio;
        else if (ratio < 1f / maxRatio) joint.massScale = 1f / (ratio * maxRatio);
    }

    private void IgnoreInternalCollisions()
    {
        var colliders = new System.Collections.Generic.List<Collider>();
        foreach (Collider c in GetComponentsInChildren<Collider>())
            if (c.enabled && !c.isTrigger) colliders.Add(c);
        for (int i = 0; i < colliders.Count; i++)
            for (int j = i + 1; j < colliders.Count; j++)
                Physics.IgnoreCollision(colliders[i], colliders[j], true);
    }

    private Vector3[] restLocalPositions;
    private Quaternion[] restLocalRotations;

    private void CaptureRestPose()
    {
        Quaternion inverse = Quaternion.Inverse(transform.rotation);
        restLocalPositions = new Vector3[articulatedBodies.Length];
        restLocalRotations = new Quaternion[articulatedBodies.Length];
        for (int i = 0; i < articulatedBodies.Length; i++)
        {
            Rigidbody part = articulatedBodies[i];
            if (part == null) continue;
            restLocalPositions[i] = inverse * (part.transform.position - transform.position);
            restLocalRotations[i] = inverse * part.transform.rotation;
        }
    }

    private void DetachArticulatedBodiesForPhysics()
    {
        if (articulatedBodies == null) return;
        foreach (Rigidbody part in articulatedBodies)
            if (part != null && part.transform.parent == transform)
                part.transform.SetParent(null, true);
    }

    private Rigidbody CreateLinkBody(string name, Vector3 localPosition, float mass)
    {
        GameObject link = new GameObject(name);
        link.transform.SetParent(transform, false);
        link.transform.localPosition = localPosition;
        link.transform.localRotation = Quaternion.identity;
        Rigidbody rigidbody = link.AddComponent<Rigidbody>();
        rigidbody.mass = mass;
        rigidbody.angularDamping = 0.2f; // low, so arms swing freely to follow the ground
        rigidbody.interpolation = RigidbodyInterpolation.Interpolate;
        rigidbody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        return rigidbody;
    }

    private void CreateWheel(int index, string name, Vector3 localPosition, Rigidbody support, int side)
    {
        GameObject wheel = new GameObject(name);
        wheel.transform.SetParent(transform, false);
        wheel.transform.localPosition = localPosition;
        wheel.transform.localRotation = Quaternion.identity;
        CapsuleCollider capsule = wheel.AddComponent<CapsuleCollider>();
        capsule.direction = 0;
        capsule.radius = wheelRadius;
        capsule.height = wheelRadius * 2.25f;
        Rigidbody rigidbody = wheel.AddComponent<Rigidbody>();
        rigidbody.mass = 40f;
        rigidbody.angularDamping = 1.4f;
        rigidbody.interpolation = RigidbodyInterpolation.Interpolate;
        rigidbody.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        // Aluminium wheel with chevron grousers and curved spokes (the grousers show it turning).
        GameObject tire = new GameObject(name + " Tire");
        tire.transform.SetParent(wheel.transform, false);
        tire.AddComponent<MeshFilter>().sharedMesh = RoverLook.WheelMesh(side, wheelRadius);
        tire.AddComponent<MeshRenderer>().sharedMaterials = Palette;

        HingeJoint axle = ConnectHinge(rigidbody, support, rigidbody.position, transform.right * side, 0f);
        JointMotor motor = axle.motor;
        motor.force = wheelMotorForce;
        motor.freeSpin = false;
        axle.motor = motor;
        axle.useMotor = true;
        wheelMotors[index] = axle;
        wheelAxisSigns[index] = side;
        wheelColliders[index] = capsule;
        articulatedBodies[index + 4] = rigidbody;
    }

    private HingeJoint ConnectHinge(Rigidbody moving, Rigidbody support, Vector3 worldAnchor, Vector3 worldAxis, float limit)
    {
        HingeJoint hinge = moving.gameObject.AddComponent<HingeJoint>();
        hinge.connectedBody = support;
        hinge.autoConfigureConnectedAnchor = false;
        hinge.anchor = moving.transform.InverseTransformPoint(worldAnchor);
        hinge.connectedAnchor = support.transform.InverseTransformPoint(worldAnchor);
        hinge.axis = moving.transform.InverseTransformDirection(worldAxis).normalized;
        hinge.enableCollision = false;
        if (limit > 0f)
        {
            JointLimits limits = hinge.limits;
            limits.min = -limit;
            limits.max = limit;
            limits.bounciness = 0f;
            limits.contactDistance = 2f;
            hinge.limits = limits;
            hinge.useLimits = true;
        }
        hinge.enablePreprocessing = true;
        return hinge;
    }

    /// <summary>Pins a steering hinge to one angle with a hard limit band: rigid, no spring.</summary>
    private static void SetSteerLimit(HingeJoint hinge, float angle)
    {
        JointLimits limits = hinge.limits;
        if (hinge.useLimits && Mathf.Abs(limits.min - (angle - 0.25f)) < 0.001f) return;
        limits.min = angle - 0.25f;
        limits.max = angle + 0.25f;
        limits.bounciness = 0f;
        limits.contactDistance = 0f;
        hinge.limits = limits;
        hinge.useLimits = true;
    }

    /// <summary>
    /// Rigid one-axis tie between a rocker lever point and the matching point on the
    /// differential bar: their vertical separation is locked, everything else is free.
    /// </summary>
    private void ConnectDifferential(Rigidbody rocker, Rigidbody bar, Vector3 worldPoint)
    {
        ConfigurableJoint joint = rocker.gameObject.AddComponent<ConfigurableJoint>();
        joint.connectedBody = bar;
        joint.autoConfigureConnectedAnchor = false;
        joint.anchor = rocker.transform.InverseTransformPoint(worldPoint);
        joint.connectedAnchor = bar.transform.InverseTransformPoint(worldPoint);
        joint.axis = rocker.transform.InverseTransformDirection(transform.right);
        joint.secondaryAxis = rocker.transform.InverseTransformDirection(transform.up);
        joint.xMotion = ConfigurableJointMotion.Free;
        joint.yMotion = ConfigurableJointMotion.Locked;
        joint.zMotion = ConfigurableJointMotion.Free;
        joint.angularXMotion = joint.angularYMotion = joint.angularZMotion = ConfigurableJointMotion.Free;
        joint.enableCollision = false;
    }

    /// <summary>Adds a box primitive spanning two rover-local points as a child of <paramref name="parent"/>.</summary>
    private void AddBeam(Transform parent, string name, Vector3 localFrom, Vector3 localTo, float thickness,
        Material material, bool keepCollider)
    {
        Vector3 from = transform.TransformPoint(localFrom);
        Vector3 to = transform.TransformPoint(localTo);
        Vector3 direction = to - from;
        Vector3 up = Mathf.Abs(Vector3.Dot(direction.normalized, transform.up)) > 0.99f ? transform.forward : transform.up;
        Transform beam = CreatePrimitiveVisual(parent, name, PrimitiveType.Cube,
            new Vector3(thickness, thickness, (localTo - localFrom).magnitude), Quaternion.identity, material, keepCollider);
        beam.position = (from + to) * 0.5f;
        beam.rotation = Quaternion.LookRotation(direction, up);
    }

    private void AddCylinder(Transform parent, string name, Vector3 localCenter, Vector3 localAxis, float diameter,
        float length, Material material)
    {
        Transform cylinder = CreatePrimitiveVisual(parent, name, PrimitiveType.Cylinder,
            new Vector3(diameter, length * 0.5f, diameter), Quaternion.identity, material);
        cylinder.position = transform.TransformPoint(localCenter);
        cylinder.rotation = transform.rotation * Quaternion.FromToRotation(Vector3.up, localAxis);
    }

    private void AddStubAxle(Transform parent, Vector3 localHub, float wheelX)
    {
        AddBeam(parent, "Stub Axle", localHub, new Vector3(wheelX, localHub.y, localHub.z), 0.08f, hardwareMaterial, false);
    }

    private Transform CreatePrimitiveVisual(Transform parent, string name, PrimitiveType type,
        Vector3 scale, Quaternion rotation, Material material, bool keepCollider = false)
    {
        GameObject visual = GameObject.CreatePrimitive(type);
        visual.name = name;
        visual.transform.SetParent(parent, false);
        visual.transform.localScale = scale;
        visual.transform.localRotation = rotation;
        Collider collider = visual.GetComponent<Collider>();
        if (collider != null && !keepCollider) DestroyImmediate(collider);
        Renderer renderer = visual.GetComponent<Renderer>();
        if (renderer != null && material != null) renderer.sharedMaterial = material;
        return visual.transform;
    }

    private static PhysicsMaterial GetWheelPhysicsMaterial()
    {
        PhysicsMaterial material = new PhysicsMaterial("Rover tire grip");
        // Grousered wheels bite well into the ground. Climbing steep faces is still limited by
        // the stall and tilt fault protection, not by low grip. Per-surface values: SetWheelGrip.
        material.dynamicFriction = 1.45f;
        material.staticFriction = 1.6f;
        material.frictionCombine = PhysicsMaterialCombine.Maximum;
        material.bounciness = 0f;
        return material;
    }

    private void Update()
    {
        Keyboard keyboard = Keyboard.current;
        if (keyboard == null || Time.timeScale == 0f)
        {
            driveInput = steerInput = 0f;
            brakeInput = false;
            wasdInputReceived = false;
            return;
        }

        driveInput = (keyboard.wKey.isPressed ? 1f : 0f) - (keyboard.sKey.isPressed ? 1f : 0f);
        steerInput = (keyboard.dKey.isPressed ? 1f : 0f) - (keyboard.aKey.isPressed ? 1f : 0f);
        if (recoveryInputLock)
        {
            bool held = keyboard.wKey.isPressed || keyboard.sKey.isPressed || keyboard.aKey.isPressed || keyboard.dKey.isPressed;
            if (!held) recoveryInputLock = false;
            else driveInput = steerInput = 0f;
        }
        brakeInput = keyboard.spaceKey.isPressed;
        PlayerSteering = keyboard.wKey.isPressed || keyboard.sKey.isPressed || keyboard.aKey.isPressed || keyboard.dKey.isPressed;
        if (EmoteActive && !PlayerSteering)
        {
            driveInput = EmoteDrive;
            steerInput = EmoteSteer;
        }
        if (HoldPosition || CinematicHold)
        {
            // Like the real rovers, never drive with the instrument arm deployed.
            driveInput = steerInput = 0f;
            brakeInput = true;
        }
        recoveryRequested |= keyboard.rKey.wasPressedThisFrame && !HoldPosition && !CinematicHold;
        wasdInputReceived = driveInput != 0f || steerInput != 0f;
    }

    private void FixedUpdate()
    {
        if (wheelMotors == null || wheelMotors.Length != 6) return;
        UpdateGroundContacts();
        UpdateSafePosition();
        if (recoveryRequested)
        {
            recoveryRequested = false;
            if (TryRecover()) return;
        }

        // Desired body motion: forward speed (m/s) and yaw rate (rad/s, positive turns right).
        // Driving gives an arc no tighter than minimumTurnRadius; steering alone turns in place.
        // Commands ramp rather than jump: a sudden torque step pitches the bogies and lifts the
        // middle wheels. Ramps also pause while the corner wheels are still swinging round.
        bool driving = Mathf.Abs(driveInput) > 0.01f;
        float dt = Time.fixedDeltaTime;
        // Fault protection, as on the real rovers: refuse drive that would pitch or roll the
        // body further past the safe limit. Backing away from the hazard is still allowed.
        float pitch = Mathf.Asin(Mathf.Clamp(transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg; // + = nose up
        float roll = Mathf.Asin(Mathf.Clamp(transform.right.y, -1f, 1f)) * Mathf.Rad2Deg;
        float allowedDrive = driveInput;
        if (Mathf.Abs(pitch) > tiltProtectionDegrees && Mathf.Sign(commandedForward) == Mathf.Sign(pitch)
            && Mathf.Abs(commandedForward) > 0.001f)
            commandedForward = 0f; // fault stop is immediate, not ramped
        if (Mathf.Abs(pitch) > tiltProtectionDegrees && Mathf.Sign(driveInput) == Mathf.Sign(pitch)) allowedDrive = 0f;
        if (Mathf.Abs(roll) > tiltProtectionDegrees) allowedDrive = Mathf.Min(Mathf.Abs(allowedDrive), 0.3f) * Mathf.Sign(allowedDrive);
        // Stall fault: after pushing against something it can't climb for a while, stop driving
        // (as the real rover's fault protection would) until the driver releases or reverses.
        if (stallFault && (Mathf.Abs(driveInput) < 0.01f || Mathf.Sign(driveInput) != stallFaultDirection))
        {
            stallFault = false;
            stallTimer = 0f;
        }
        if (stallFault) allowedDrive = 0f;
        float targetForward = brakeInput ? 0f : allowedDrive * maximumSpeedKph / 3.6f;
        commandedForward = brakeInput ? 0f
            : Mathf.MoveTowards(commandedForward, targetForward, driveAcceleration * lastSteerReady * dt);
        // Slip cap: never let the wheels run far ahead of the body. When the front wheels are
        // stopped by an obstacle, stiff speed-controlled motors would otherwise keep spinning the
        // middle and rear wheels at full speed, shoving the bogie forward along the ground while
        // its pivot is held back, which tips it nose-up and lifts the middle wheel.
        // While stalled against something, the cap relaxes gradually so the wheels can creep the
        // rover up the obstacle, like the real rover, instead of slamming the bogies up on impact.
        if (wheelSlipAllowance > 0f && !brakeInput)
        {
            float bodySpeed = Vector3.Dot(chassisBody.linearVelocity, transform.forward);
            // Smoothed speed, so jostling against an obstacle doesn't keep resetting the stall timer.
            smoothedBodySpeed = Mathf.Lerp(smoothedBodySpeed, bodySpeed, Mathf.Clamp01(dt / 0.6f));
            bool stalled = Mathf.Abs(targetForward) > 0.1f && Mathf.Abs(smoothedBodySpeed) < 0.3f;
            stallTimer = stalled ? stallTimer + dt : 0f;
            if (stallFaultSeconds > 0f && stallTimer > stallFaultSeconds)
            {
                if (!stallFault) RoverAudio.Play(Sfx.Error, 0.8f);
                stallFault = true;
                stallFaultDirection = Mathf.Sign(targetForward);
                commandedForward = 0f;
                stallCreep = 0f;
                stallTimer = 0f;
                // Back away briefly so the bogies unload and settle instead of staying wedged
                // up against the obstacle with the parking hold locking them in place.
                backOffRemaining = 0.8f;
            }
            stallCreep = stalled
                ? Mathf.Min(stallCreep + stallCreepRate * dt, maxStallCreep)
                : Mathf.Max(stallCreep - 4f * stallCreepRate * dt, 0f);
            float allowance = wheelSlipAllowance + stallCreep;
            if (commandedForward > 0f)
                commandedForward = Mathf.Min(commandedForward, Mathf.Max(bodySpeed, 0f) + allowance);
            else if (commandedForward < 0f)
                commandedForward = Mathf.Max(commandedForward, Mathf.Min(bodySpeed, 0f) - allowance);
        }
        if (backOffRemaining > 0f)
        {
            backOffRemaining -= dt;
            commandedForward = -stallFaultDirection * 0.3f;
        }
        float targetYawRate = brakeInput ? 0f : driving
            ? steerInput * commandedForward / minimumTurnRadius
            : steerInput * pointTurnDegreesPerSecond * Mathf.Deg2Rad;
        commandedYawRate = brakeInput ? 0f
            : Mathf.MoveTowards(commandedYawRate, targetYawRate, turnAcceleration * Mathf.Deg2Rad * dt);
        float forward = commandedForward;
        float yawRate = commandedYawRate;
        bool moving = Mathf.Abs(forward) > 0.005f || Mathf.Abs(yawRate) > 0.002f;

        // Each wheel must travel along the velocity of its contact point (rigid-body motion),
        // so corner wheels point along it and every wheel rolls at that point's speed.
        float worstSteerError = 0f;
        for (int i = 0; i < 6; i++)
        {
            Vector2 p = WheelPlanarPosition(i);
            float vx = yawRate * p.y;
            float vz = forward - yawRate * p.x;
            if (steerHinges[i] == null)
            {
                wheelRollSpeed[i] = vz;
                continue;
            }
            if (vx * vx + vz * vz > 1e-4f)
            {
                float target = Mathf.Atan2(vx, vz) * Mathf.Rad2Deg;
                if (target > 90f) target -= 180f;
                else if (target < -90f) target += 180f;
                steerTargets[i] = Mathf.Clamp(target, -maxSteerDegrees, maxSteerDegrees);
            }
            steerAngles[i] = Mathf.MoveTowards(steerAngles[i], steerTargets[i], steerRateDegrees * Time.fixedDeltaTime);
            SetSteerLimit(steerHinges[i], steerAngles[i] * SteerHingeSign);
            worstSteerError = Mathf.Max(worstSteerError, Mathf.Abs(steerTargets[i] - steerAngles[i]));
            float angle = steerAngles[i] * Mathf.Deg2Rad;
            wheelRollSpeed[i] = vx * Mathf.Sin(angle) + vz * Mathf.Cos(angle);
        }

        // Like the real rovers, wait for the corner wheels to reach their angle before driving hard.
        float steerReady = Mathf.Clamp01(1f - worstSteerError / 15f);
        lastSteerReady = Mathf.Max(steerReady, 0.05f);

        // Bogie anti-lift. Traction acts at ground level, below the bogie pivot, so the trailing
        // wheel's drive pushes the bogie's leading end up. If the leading wheel (middle going
        // forward, rear in reverse) leaves the ground while the trailing one still has grip,
        // ease the trailing wheel's torque until the bogie settles back down.
        for (int side = 0; side < 2; side++)
        {
            int middle = side * 3 + 1, rear = side * 3 + 2;
            int leading = forward >= 0f ? middle : rear;
            int trailing = forward >= 0f ? rear : middle;
            bool lifting = moving && !brakeInput && !wheelLoaded[leading] && wheelLoaded[trailing];
            bogieTorqueScale[side] = Mathf.MoveTowards(bogieTorqueScale[side],
                lifting ? bogieLiftTorqueScale : 1f, 4f * dt);
        }

        for (int i = 0; i < wheelMotors.Length; i++)
        {
            HingeJoint hinge = wheelMotors[i];
            if (hinge == null) continue;
            JointMotor motor = hinge.motor;
            if (brakeInput)
            {
                motor.targetVelocity = 0f;
                motor.force = brakeForce;
            }
            else if (moving)
            {
                motor.targetVelocity = WheelDriveSign * wheelAxisSigns[i] * steerReady *
                    wheelRollSpeed[i] / wheelRadius * Mathf.Rad2Deg;
                int slot = i % 3;
                bool trailingBogieWheel = slot != 0 && (forward >= 0f ? slot == 2 : slot == 1);
                motor.force = wheelMotorForce * (trailingBogieWheel ? bogieTorqueScale[i / 3] : 1f);
            }
            else
            {
                motor.targetVelocity = 0f;
                motor.force = idleHoldForce;
            }
            hinge.motor = motor;
            hinge.useMotor = true;
        }
    }

    // Sign conventions between rover-space motion and PhysX hinge angles, verified in a physics probe.
    private float commandedForward;
    private float commandedYawRate;
    private float lastSteerReady = 1f;
    private const float WheelDriveSign = 1f;
    private const float SteerHingeSign = 1f;

    private Vector2 WheelPlanarPosition(int wheelIndex)
    {
        float x = (wheelIndex < 3 ? -1f : 1f) * wheelTrackX;
        int slot = wheelIndex % 3;
        float z = slot == 0 ? frontWheelZ : slot == 1 ? middleWheelZ : rearWheelZ;
        return new Vector2(x, z);
    }

    private void UpdateGroundContacts()
    {
        int hardSoil = 0, rock = 0, sand = 0;
        sandContactCount = 0;
        Vector3 dustPosition = Vector3.zero;
        for (int i = 0; i < wheelColliders.Length; i++)
        {
            CapsuleCollider wheel = wheelColliders[i];
            grounded[i] = false;
            wheelLoaded[i] = false;
            if (wheel == null) continue;
            Rigidbody ownBody = wheel.attachedRigidbody;
            const float castLift = 0.04f;
            float castRadius = wheelRadius * 0.42f;
            RaycastHit[] hits = Physics.SphereCastAll(wheel.transform.position + Vector3.up * castLift,
                castRadius, Vector3.down, wheelRadius + 0.14f, Physics.DefaultRaycastLayers,
                QueryTriggerInteraction.Ignore);
            // SphereCastAll results are unordered: use the nearest ground hit.
            int nearest = -1;
            for (int h = 0; h < hits.Length; h++)
            {
                Collider candidate = hits[h].collider;
                if (candidate == null || candidate.attachedRigidbody == ownBody || IsRoverCollider(candidate)) continue;
                if (nearest < 0 || hits[h].distance < hits[nearest].distance) nearest = h;
            }
            if (nearest >= 0)
            {
                int h = nearest;
                Collider ground = hits[h].collider;
                grounded[i] = true;
                // The cast reaches well below the tyre; "loaded" means the tyre is actually on the
                // ground (within ~4 cm), which is what the bogie anti-lift logic needs.
                float restingDistance = castLift + wheelRadius - castRadius;
                wheelLoaded[i] = hits[h].distance < restingDistance + 0.04f;
                RoverSurfaceType surfaceType = RoverSurface.Resolve(ground, hits[h].point);
                if (surfaceType == RoverSurfaceType.Rock) rock++;
                else if (surfaceType == RoverSurfaceType.Sand)
                {
                    sand++;
                    sandContactCount++;
                    dustPosition += hits[h].point;
                }
                else hardSoil++;
                SetWheelGrip(wheel, surfaceType);
            }
        }

        if (rock > hardSoil && rock >= sand) currentSurface = RoverSurfaceType.Rock;
        else if (sand > hardSoil && sand > rock) currentSurface = RoverSurfaceType.Sand;
        else currentSurface = RoverSurfaceType.HardPackedSoil;

        float activity = Mathf.Max(Mathf.Abs(driveInput), Mathf.Abs(steerInput) * 0.5f);
        var emission = sandDust.emission;
        emission.rateOverTime = sandContactCount > 0 ? activity * 14f : 0f;
        emission.enabled = sandContactCount > 0 && activity > 0.01f;
        if (sandContactCount > 0)
            sandDust.transform.position = dustPosition / sandContactCount + Vector3.up * 0.08f;
    }

    private bool IsRoverCollider(Collider candidate)
    {
        if (candidate.transform.IsChildOf(transform) || candidate.attachedRigidbody == chassisBody) return true;
        if (articulatedBodies == null) return false;
        for (int i = 0; i < articulatedBodies.Length; i++)
            if (articulatedBodies[i] != null && candidate.attachedRigidbody == articulatedBodies[i]) return true;
        return false;
    }

    private static void SetWheelGrip(CapsuleCollider wheel, RoverSurfaceType surface)
    {
        if (wheel == null || wheel.material == null) return;
        PhysicsMaterial material = wheel.material;
        float grip = surface == RoverSurfaceType.Rock ? 1.6f :
            surface == RoverSurfaceType.Sand ? 1.05f : 1.45f;
        material.dynamicFriction = grip;
        material.staticFriction = grip * 1.1f;
    }

    private void CreateDustEffect()
    {
        sandDust = new GameObject("Sand Dust").AddComponent<ParticleSystem>();
        sandDust.transform.SetParent(transform, false);
        var main = sandDust.main;
        main.loop = true;
        main.playOnAwake = false;
        main.simulationSpace = ParticleSystemSimulationSpace.World;
        main.startLifetime = 0.65f;
        main.startSpeed = 0.45f;
        main.startSize = new ParticleSystem.MinMaxCurve(0.08f, 0.24f);
        main.startColor = new Color(0.72f, 0.36f, 0.19f, 0.55f);
        main.gravityModifier = 0.12f;
        var emission = sandDust.emission;
        emission.enabled = false;
        emission.rateOverTime = 0f;
        var shape = sandDust.shape;
        shape.shapeType = ParticleSystemShapeType.Circle;
        shape.radius = 0.35f;
        Shader particleShader = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (particleShader != null) sandDust.GetComponent<ParticleSystemRenderer>().material = new Material(particleShader);
        sandDust.Play();
    }

    private void UpdateSafePosition()
    {
        if (Time.time < nextSafePositionTime) return;
        nextSafePositionTime = Time.time + safePositionUpdateInterval;
        int contacts = 0;
        for (int i = 0; i < grounded.Length; i++) if (grounded[i]) contacts++;
        if (contacts < 4 || Vector3.Dot(transform.up, Vector3.up) < 0.72f || SpeedKph > 10f) return;
        safePosition = chassisBody.position;
        safeRotation = UprightRotation(chassisBody.rotation);
    }

    private bool TryRecover()
    {
        if (Time.time - lastRecoveryTime < recoveryCooldown) return false;
        lastRecoveryTime = Time.time;
        recoveryInputLock = true;
        ResetMechanicalAssembly(safePosition + Vector3.up * 0.55f, safeRotation);
        recoveryMessageUntil = Time.time + 2f;
        RoverAudio.Play(Sfx.Recover);
        return true;
    }

    public void ResetMechanicalAssembly(Vector3 position, Quaternion rotation)
    {
        commandedForward = commandedYawRate = 0f;
        stallCreep = stallTimer = 0f;
        stallFault = false;
        backOffRemaining = 0f;
        // Move transforms and bodies together so SyncTransforms can't push a stale pose back.
        transform.SetPositionAndRotation(position, rotation);
        chassisBody.position = position;
        chassisBody.rotation = rotation;
        chassisBody.linearVelocity = Vector3.zero;
        chassisBody.angularVelocity = Vector3.zero;
        // Put every arm, knuckle and wheel back in its rest pose relative to the body, so a
        // recovery never inherits a jammed or over-articulated suspension.
        if (articulatedBodies != null && restLocalPositions != null)
        {
            for (int i = 0; i < articulatedBodies.Length; i++)
            {
                Rigidbody part = articulatedBodies[i];
                if (part == null) continue;
                Vector3 partPosition = position + rotation * restLocalPositions[i];
                Quaternion partRotation = rotation * restLocalRotations[i];
                part.transform.SetPositionAndRotation(partPosition, partRotation);
                part.position = partPosition;
                part.rotation = partRotation;
                part.linearVelocity = Vector3.zero;
                part.angularVelocity = Vector3.zero;
            }
        }
        for (int i = 0; i < steerHinges.Length; i++)
        {
            steerAngles[i] = steerTargets[i] = 0f;
            if (steerHinges[i] != null) SetSteerLimit(steerHinges[i], 0f);
        }
        Physics.SyncTransforms();
    }

    public void StopForMissionCompletion()
    {
        driveInput = steerInput = 0f;
        chassisBody.linearVelocity = Vector3.zero;
        chassisBody.angularVelocity = Vector3.zero;
        foreach (HingeJoint hinge in wheelMotors)
        {
            if (hinge == null) continue;
            JointMotor motor = hinge.motor;
            motor.targetVelocity = 0f;
            motor.force = brakeForce;
            hinge.motor = motor;
        }
        enabled = false;
    }

    private void OnDestroy()
    {
        if (!Application.isPlaying) return;
        if (articulatedBodies == null) return;
        foreach (Rigidbody part in articulatedBodies)
            if (part != null) Destroy(part.gameObject);
    }

    private static Quaternion UprightRotation(Quaternion rotation) => Quaternion.Euler(0f, rotation.eulerAngles.y, 0f);

    // Driving help moved to the tutorial; faults and recoveries are HUD cautions (RoverHud).

    private void OnDisable()
    {
        if (Time.timeScale == 0f) Time.timeScale = 1f;
    }
}
