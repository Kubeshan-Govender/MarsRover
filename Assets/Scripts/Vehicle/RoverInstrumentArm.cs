using System;
using UnityEngine;

public enum ArmTool
{
    /// <summary>Points the turret's spectrometer at a target from a short standoff.</summary>
    Spectrometer,
    /// <summary>Lowers the turret straight down onto a target to scoop it up.</summary>
    Scoop
}

/// <summary>One job for the instrument arm: deploy to a target, work there, then stow.</summary>
public sealed class ArmTask
{
    public Vector3 Target;
    public ArmTool Tool;
    public float WorkSeconds = 1f;
    public string WorkLabel = "Instrument arm working";
    /// <summary>Called once the work time at the target has elapsed, before the arm stows.</summary>
    public Action OnWorkComplete;
    /// <summary>Called once the arm is folded away again after a completed task.</summary>
    public Action OnStowed;
    /// <summary>Called if the task is cancelled before it completes.</summary>
    public Action OnCancelled;
    /// <summary>After the work, swing back over the deck and drop the carried item into the sample hatch.</summary>
    public bool DepositInHatch;
}

/// <summary>
/// Five-joint robotic instrument arm on the rover's front face, modelled on the arms on
/// Curiosity and Perseverance: an azimuth joint, shoulder, elbow and wrist carry a tool turret
/// with a spectrometer and a sampling scoop. It is purely kinematic (no colliders or
/// rigidbodies), so it never disturbs the suspension physics, and it holds the rover
/// in place while it is deployed, as the real rovers do.
/// </summary>
[DisallowMultipleComponent]
public sealed class RoverInstrumentArm : MonoBehaviour
{
    [Header("Geometry (rover-local metres)")]
    [SerializeField] private Vector3 mountPosition = new Vector3(0f, 0.86f, 1.58f);
    [SerializeField, Min(0.2f)] private float upperArmLength = 1.05f;
    [SerializeField, Min(0.2f)] private float forearmLength = 0.95f;
    [SerializeField, Min(0.1f)] private float turretLength = 0.42f;
    [SerializeField, Range(30f, 180f)] private float azimuthLimitDegrees = 110f;

    [Header("Motion")]
    [SerializeField, Min(0.1f)] private float unfoldSeconds = 0.9f;
    [SerializeField, Min(0.1f)] private float reachSeconds = 1.1f;
    [SerializeField, Min(0f), Tooltip("Spectrometer standoff from the scan target")] private float spectrometerStandoff = 0.35f;
    [SerializeField, Min(0f), Tooltip("Turret spin speed while scooping (deg/s)")] private float turretSpinSpeed = 220f;

    // Joint pose: azimuth yaw, shoulder elevation (up +), elbow bend (folding down +), and the
    // turret's pitch below the horizontal. All motion is in the vertical plane set by the yaw.
    private struct Pose
    {
        public float Yaw, Elevation, Bend, ToolPitch;

        public Pose(float yaw, float elevation, float bend, float toolPitch)
        {
            Yaw = yaw; Elevation = elevation; Bend = bend; ToolPitch = toolPitch;
        }

        public static Pose Lerp(Pose a, Pose b, float t) => new Pose(
            Mathf.LerpAngle(a.Yaw, b.Yaw, t), Mathf.Lerp(a.Elevation, b.Elevation, t),
            Mathf.Lerp(a.Bend, b.Bend, t), Mathf.Lerp(a.ToolPitch, b.ToolPitch, t));
    }

    // Folded across the front of the body, turret pointing down; and a raised "ready" pose
    // between stow and target so the arm unfolds clear of the body and wheels.
    private static readonly Pose StowPose = new Pose(90f, 0f, 165f, 90f);
    private static readonly Pose ReadyPose = new Pose(0f, 25f, 95f, 45f);

    private enum PoseKey { Stow, Ready, Target, Snapshot }
    private enum Phase { Idle, Unfolding, Reaching, Working, Retracting, Folding, ToHatch, Depositing, FromHatch }

    private Transform mount, azimuth, shoulder, elbow, wrist, turretHead, toolTip, hatchLid;
    private LineRenderer laser;
    private RoverController rover;
    private RoverInteractor interactor;

    private ArmTask task;
    private Phase phase = Phase.Idle;
    private float phaseTime;
    private Pose currentPose = StowPose;
    private Pose snapshotPose;
    private PoseKey retractFrom = PoseKey.Target;
    private Transform carried;
    private Vector3 targetLocal; // task target in rover space, so it stays fixed if the body settles

    public bool IsBusy => phase != Phase.Idle;
    public bool LaserActive => laser != null && laser.enabled;
    /// <summary>True while the joints are travelling (deploying or stowing), not while working at the target.</summary>
    public bool JointsMoving => phase != Phase.Idle && phase != Phase.Working;
    public Transform ToolTip => toolTip;
    private float MaxWristReach => upperArmLength + forearmLength - 0.05f;

    private void Start()
    {
        rover = GetComponent<RoverController>();
        interactor = GetComponent<RoverInteractor>();
        BuildVisuals();
        ApplyPose(StowPose);
    }

    /// <summary>True if the scoop can reach down onto <paramref name="worldPoint"/> from where the rover is now.</summary>
    public bool CanReach(Vector3 worldPoint, out float shortfall)
    {
        shortfall = 0f;
        if (mount == null) return false;
        Vector3 local = mount.InverseTransformPoint(worldPoint);
        float yaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
        if (Mathf.Abs(yaw) > azimuthLimitDegrees)
        {
            shortfall = float.PositiveInfinity;
            return false;
        }
        // Scoop approaches from straight above, so the wrist sits a turret length over the target.
        Vector3 wristPoint = local + Vector3.up * turretLength;
        float reach = wristPoint.magnitude;
        shortfall = Mathf.Max(0f, reach - MaxWristReach);
        return reach <= MaxWristReach && reach >= Mathf.Abs(upperArmLength - forearmLength) + 0.15f;
    }

    /// <summary>Starts a task. Returns false (and does nothing) if the arm is already busy.</summary>
    public bool Begin(ArmTask newTask)
    {
        if (IsBusy || newTask == null || mount == null) return false;
        task = newTask;
        targetLocal = transform.InverseTransformPoint(task.Target);
        SetPhase(Phase.Unfolding);
        SetRoverHold(true);
        return true;
    }

    /// <summary>Aborts the current task (if any) and folds the arm away.</summary>
    public void Cancel()
    {
        if (!IsBusy || phase == Phase.Folding || phase == Phase.Retracting && task == null) return;
        ArmTask cancelled = task;
        task = null;
        DropCarried();
        snapshotPose = currentPose;
        retractFrom = PoseKey.Snapshot;
        SetPhase(Phase.Retracting);
        cancelled?.OnCancelled?.Invoke();
    }

    /// <summary>Instantly stows the arm with no callbacks; used when the mission is reset.</summary>
    public void ResetToStowed()
    {
        task = null;
        DropCarried();
        phase = Phase.Idle;
        currentPose = StowPose;
        if (mount != null) ApplyPose(StowPose);
        if (laser != null) laser.enabled = false;
        SetHatchOpen(0f);
        if (interactor != null) interactor.ClearProgressFeedback();
        SetRoverHold(false);
    }

    /// <summary>Holds <paramref name="item"/> in the scoop until <see cref="ReleaseCarried"/>.</summary>
    public void Grab(Transform item)
    {
        if (toolTip == null || item == null) return;
        carried = item;
        item.SetParent(toolTip, true);
        item.localPosition = Vector3.forward * 0.06f;
    }

    /// <summary>Lets go of the carried item, leaving it where it is in the world.</summary>
    public void ReleaseCarried() => DropCarried();

    private void DropCarried()
    {
        if (carried != null && (carried.parent == toolTip || carried.parent == transform)) carried.SetParent(null, true);
        carried = null;
    }

    private void SetPhase(Phase next)
    {
        phase = next;
        phaseTime = 0f;
    }

    private void SetRoverHold(bool hold)
    {
        if (rover != null) rover.HoldPosition = hold;
    }

    private void Update()
    {
        if (mount == null || phase == Phase.Idle) return;
        float dt = Time.deltaTime;
        if (dt <= 0f) return;
        phaseTime += dt;

        switch (phase)
        {
            case Phase.Unfolding:
                Move(PoseKey.Stow, PoseKey.Ready, unfoldSeconds, Phase.Reaching);
                Status("Instrument arm deploying…");
                break;
            case Phase.Reaching:
                Move(PoseKey.Ready, PoseKey.Target, reachSeconds, Phase.Working);
                Status("Instrument arm deploying…");
                break;
            case Phase.Working:
                currentPose = GetPose(PoseKey.Target);
                ApplyPose(currentPose);
                float progress = Mathf.Clamp01(phaseTime / Mathf.Max(task.WorkSeconds, 0.01f));
                Status($"{task.WorkLabel}  {progress:P0}");
                AnimateTool(true);
                if (progress >= 1f)
                {
                    AnimateTool(false);
                    retractFrom = PoseKey.Target;
                    if (task.DepositInHatch && hatchLid != null)
                    {
                        // Lift high, spin round over the left of the deck (away from the mast), then lower straight into the hatch.
                        hatchPose = SolveTarget(transform.TransformPoint(HatchLocal + Vector3.up * 0.3f), ArmTool.Scoop, false);
                        if (hatchPose.Yaw > 0f) hatchPose.Yaw -= 360f;
                        Pose target = GetPose(PoseKey.Target);
                        hatchHighPose = SolveTarget(transform.TransformPoint(HatchLocal + Vector3.up * 0.8f), ArmTool.Scoop, false);
                        if (hatchHighPose.Yaw > 0f) hatchHighPose.Yaw -= 360f;
                        route = new[] { target, Lift(target.Yaw), Lift(hatchPose.Yaw), hatchHighPose, hatchPose };
                        routeIndex = 0;
                        SetPhase(Phase.ToHatch);
                    }
                    else SetPhase(Phase.Retracting);
                    task.OnWorkComplete?.Invoke();
                }
                break;
            case Phase.ToHatch:
                FollowRoute(Phase.Depositing);
                Status("Carrying the sample to the sample hatch…");
                break;
            case Phase.Depositing:
                Deposit();
                Status("Storing the sample…");
                break;
            case Phase.FromHatch:
                FollowRoute(Phase.Idle);
                Status("Instrument arm stowing…");
                if (phase == Phase.Idle) FinishTask();
                break;
            case Phase.Retracting:
                AnimateTool(false);
                Move(retractFrom, PoseKey.Ready, reachSeconds, Phase.Folding);
                Status("Instrument arm stowing…");
                break;
            case Phase.Folding:
                Move(PoseKey.Ready, PoseKey.Stow, unfoldSeconds, Phase.Idle);
                Status("Instrument arm stowing…");
                if (phase == Phase.Idle) FinishTask();
                break;
        }
    }

    // ---- Sample hatch --------------------------------------------------------------------

    /// <summary>Front of the warm-electronics box, in rover space.</summary>
    private const float BodyFrontZ = 1.45f;
    /// <summary>Sample hatch on top of the gold instrument box at the front of the deck.</summary>
    private static readonly Vector3 HatchLocal = new Vector3(-0.15f, 1.18f, 1.12f);
    private const float LegSeconds = 0.8f;
    private const float DepositSeconds = 1.6f;

    private Pose[] route;
    private int routeIndex;
    private Pose hatchPose, hatchHighPose;
    private Vector3 dropStartLocal;
    private bool dropped;

    /// <summary>
    /// Arm raised high with the forearm tilted up and the scoop hanging straight down: the sample
    /// is carried about a metre above the deck, so the arm swings round clear of the body and mast.
    /// </summary>
    private static Pose Lift(float yaw) => new Pose(yaw, 85f, 60f, 90f);

    /// <summary>Steps through <see cref="route"/>; yaw is interpolated linearly so the swing direction is fixed.</summary>
    private void FollowRoute(Phase next)
    {
        float t = Mathf.Clamp01(phaseTime / LegSeconds);
        float s = Mathf.SmoothStep(0f, 1f, t);
        Pose a = route[routeIndex], b = route[routeIndex + 1];
        currentPose = new Pose(Mathf.Lerp(a.Yaw, b.Yaw, s), Mathf.Lerp(a.Elevation, b.Elevation, s),
            Mathf.Lerp(a.Bend, b.Bend, s), Mathf.Lerp(a.ToolPitch, b.ToolPitch, s));
        ApplyPose(currentPose);
        if (t < 1f) return;
        routeIndex++;
        phaseTime = 0f;
        if (routeIndex < route.Length - 1) return;
        if (next == Phase.Depositing) dropped = false;
        SetPhase(next);
    }

    /// <summary>Open the hatch, lower the sample in, close the hatch, then head home.</summary>
    private void Deposit()
    {
        float t = phaseTime;
        float open = Mathf.SmoothStep(0f, 1f, t / 0.4f) * (1f - Mathf.SmoothStep(0f, 1f, (t - 1.05f) / 0.45f));
        SetHatchOpen(open);
        if (t >= 0.45f && !dropped && carried != null)
        {
            dropped = true;
            carried.SetParent(transform, true); // rides with the rover from now on
            dropStartLocal = carried.localPosition;
        }
        if (dropped && carried != null)
        {
            float d = Mathf.SmoothStep(0f, 1f, (t - 0.45f) / 0.45f);
            carried.localPosition = Vector3.Lerp(dropStartLocal, HatchLocal + Vector3.down * 0.08f, d);
        }
        if (t < DepositSeconds) return;
        SetHatchOpen(0f);
        route = new[] { hatchPose, hatchHighPose, Lift(hatchPose.Yaw), Lift(0f), StowPose };
        routeIndex = 0;
        SetPhase(Phase.FromHatch);
    }

    private void SetHatchOpen(float amount)
    {
        if (hatchLid != null) hatchLid.localRotation = Quaternion.Euler(0f, 0f, -115f * Mathf.Clamp01(amount));
    }

    private void BuildHatch(Material[] palette)
    {
        Transform old = transform.Find("Sample Hatch");
        if (old != null) Destroy(old.gameObject);
        Transform hatch = Node("Sample Hatch", transform, HatchLocal);
        // Dark frame around an opening, with the lid hinged along its right-hand edge.
        Material dark = palette[RoverLook.Dark];
        Box(hatch, "Hatch Frame Front", new Vector3(-0.19f, 0.012f, 0.15f), new Vector3(0.19f, 0.012f, 0.15f), 0.03f, dark);
        Box(hatch, "Hatch Frame Back", new Vector3(-0.19f, 0.012f, -0.15f), new Vector3(0.19f, 0.012f, -0.15f), 0.03f, dark);
        Box(hatch, "Hatch Frame Left", new Vector3(-0.19f, 0.012f, -0.15f), new Vector3(-0.19f, 0.012f, 0.15f), 0.03f, dark);
        Box(hatch, "Hatch Frame Right", new Vector3(0.19f, 0.012f, -0.15f), new Vector3(0.19f, 0.012f, 0.15f), 0.03f, dark);
        Transform well = Visual(hatch, "Hatch Well", PrimitiveType.Cube, palette[RoverLook.Lens]);
        well.localPosition = new Vector3(0f, 0.004f, 0f);
        well.localScale = new Vector3(0.34f, 0.004f, 0.26f);
        hatchLid = Node("Hatch Lid", hatch, new Vector3(0.17f, 0.03f, 0f));
        Transform lid = Visual(hatchLid, "Lid", PrimitiveType.Cube, palette[RoverLook.Body]);
        lid.localPosition = new Vector3(-0.17f, 0f, 0f);
        lid.localScale = new Vector3(0.34f, 0.02f, 0.28f);
        Cylinder(hatchLid, "Hinge", Vector3.zero, Vector3.forward, 0.025f, 0.28f, palette[RoverLook.Metal]);
    }

    private void FinishTask()
    {
        ArmTask finished = task;
        task = null;
        if (interactor != null) interactor.ClearProgressFeedback();
        SetRoverHold(false);
        finished?.OnStowed?.Invoke();
    }

    private void Status(string message)
    {
        if (interactor != null) interactor.SetProgressFeedback(message + "   (driving paused)");
    }

    private void Move(PoseKey from, PoseKey to, float seconds, Phase next)
    {
        float t = Mathf.Clamp01(phaseTime / seconds);
        currentPose = Pose.Lerp(GetPose(from), GetPose(to), Mathf.SmoothStep(0f, 1f, t));
        ApplyPose(currentPose);
        if (t >= 1f) SetPhase(next);
    }

    private Pose GetPose(PoseKey key)
    {
        switch (key)
        {
            case PoseKey.Stow: return StowPose;
            case PoseKey.Ready: return ReadyPose;
            case PoseKey.Snapshot: return snapshotPose;
            default: return task == null ? ReadyPose : SolveTarget(transform.TransformPoint(targetLocal), task.Tool);
        }
    }

    /// <summary>Two-link inverse kinematics in the vertical plane that the azimuth joint points along.</summary>
    private Pose SolveTarget(Vector3 worldTarget, ArmTool tool, bool clampYaw = true)
    {
        Vector3 local = mount.InverseTransformPoint(worldTarget);
        float yaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
        if (clampYaw) yaw = Mathf.Clamp(yaw, -azimuthLimitDegrees, azimuthLimitDegrees);
        float distance = new Vector2(local.x, local.z).magnitude; // horizontal distance in the arm plane
        float height = local.y;

        float toolPitch; // degrees below horizontal
        float tipDistance, tipHeight;
        if (tool == ArmTool.Scoop)
        {
            toolPitch = 90f;
            tipDistance = distance;
            tipHeight = height;
        }
        else
        {
            // Point the spectrometer at the target from a short standoff, keeping a bend in the
            // elbow even for distant targets so the arm doesn't lock out straight.
            float range = Mathf.Sqrt(distance * distance + height * height);
            toolPitch = -Mathf.Atan2(height, distance) * Mathf.Rad2Deg;
            float maxTip = 0.85f * (upperArmLength + forearmLength) + turretLength;
            float tipRange = Mathf.Clamp(range - spectrometerStandoff, turretLength + 0.4f, maxTip);
            float scale = range > 0.001f ? tipRange / range : 0f;
            tipDistance = distance * scale;
            tipHeight = height * scale;
        }

        float pitchRad = toolPitch * Mathf.Deg2Rad;
        float wristDistance = tipDistance - turretLength * Mathf.Cos(pitchRad);
        float wristHeight = tipHeight + turretLength * Mathf.Sin(pitchRad);

        float l1 = upperArmLength, l2 = forearmLength;
        float reach = Mathf.Clamp(Mathf.Sqrt(wristDistance * wristDistance + wristHeight * wristHeight),
            Mathf.Abs(l1 - l2) + 0.05f, l1 + l2 - 0.001f);
        float interior = Mathf.Acos(Mathf.Clamp((l1 * l1 + l2 * l2 - reach * reach) / (2f * l1 * l2), -1f, 1f));
        float alpha = Mathf.Acos(Mathf.Clamp((l1 * l1 + reach * reach - l2 * l2) / (2f * l1 * reach), -1f, 1f));
        float elevation = (Mathf.Atan2(wristHeight, wristDistance) + alpha) * Mathf.Rad2Deg; // elbow-up
        float bend = 180f - interior * Mathf.Rad2Deg;
        return new Pose(yaw, elevation, bend, toolPitch);
    }

    private void ApplyPose(Pose pose)
    {
        azimuth.localRotation = Quaternion.Euler(0f, pose.Yaw, 0f);
        // Positive X rotation pitches +Z downward in Unity.
        shoulder.localRotation = Quaternion.Euler(-pose.Elevation, 0f, 0f);
        elbow.localRotation = Quaternion.Euler(pose.Bend, 0f, 0f);
        float forearmPitch = pose.Bend - pose.Elevation; // forearm angle below horizontal
        wrist.localRotation = Quaternion.Euler(pose.ToolPitch - forearmPitch, 0f, 0f);
    }

    /// <summary>
    /// Poses the idle arm for an emote: <paramref name="weight"/> blends from the stowed pose
    /// (0) to the given joint angles (1), and the turret is spun to <paramref name="turretRoll"/>
    /// degrees. Ignored while the arm is busy with a real task.
    /// </summary>
    public void SetEmotePose(float yaw, float elevation, float bend, float toolPitch, float weight, float turretRoll = 0f)
    {
        if (IsBusy || mount == null) return;
        Pose next = Pose.Lerp(StowPose, new Pose(yaw, elevation, bend, toolPitch), Mathf.Clamp01(weight));
        float change = Mathf.Abs(Mathf.DeltaAngle(next.Yaw, currentPose.Yaw)) + Mathf.Abs(next.Elevation - currentPose.Elevation)
                     + Mathf.Abs(next.Bend - currentPose.Bend) + Mathf.Abs(next.ToolPitch - currentPose.ToolPitch);
        if (Time.deltaTime > 0f && change / Time.deltaTime > 15f) lastEmoteMoveTime = Time.time; // deg/s, summed over joints
        currentPose = next;
        ApplyPose(currentPose);
        turretHead.localRotation = Quaternion.Euler(0f, 0f, turretRoll * Mathf.Clamp01(weight));
    }

    /// <summary>Puts the arm back in its stowed pose after an emote.</summary>
    public void ClearEmotePose()
    {
        lastEmoteMoveTime = -100f;
        if (mount == null) return;
        turretHead.localRotation = Quaternion.identity;
        if (IsBusy) return; // a real task now owns the joints
        currentPose = StowPose;
        ApplyPose(StowPose);
    }

    private float lastEmoteMoveTime = -100f;

    /// <summary>True while an emote is visibly moving the arm (for the servo sound).</summary>
    public bool EmoteMoving => Time.time - lastEmoteMoveTime < 0.1f;

    private void AnimateTool(bool working)
    {
        if (!working) laser.enabled = false;
        if (task == null) return;
        if (task.Tool == ArmTool.Scoop)
        {
            if (working) turretHead.Rotate(0f, 0f, turretSpinSpeed * Time.deltaTime, Space.Self);
            return;
        }
        laser.enabled = working;
        if (!working) return;
        laser.SetPosition(0, toolTip.position);
        laser.SetPosition(1, task.Target);
        float pulse = 0.012f + 0.008f * Mathf.Sin(Time.time * 18f);
        laser.startWidth = laser.endWidth = pulse;
    }

    // ---- Visuals -------------------------------------------------------------------------

    private void BuildVisuals()
    {
        Transform old = transform.Find("Instrument Arm");
        if (old != null) Destroy(old.gameObject);

        // Same finishes as the rover: white links, black actuators, titanium and gold-foil tools.
        Material[] palette = rover != null ? rover.Palette : RoverLook.CreatePalette();
        Material body = palette[RoverLook.Body];
        Material dark = palette[RoverLook.Dark];
        Material accent = palette[RoverLook.Metal];

        mount = Node("Instrument Arm", transform, mountPosition);
        // Bracket from the body's front face out to the azimuth joint.
        // Bracket from the body's front face out to the azimuth joint, so the arm is visibly attached.
        float faceZ = BodyFrontZ - mountPosition.z - 0.03f;
        Box(mount, "Mount Bracket", new Vector3(0f, 0f, faceZ), Vector3.zero, 0.24f, dark);
        Box(mount, "Mount Plate", new Vector3(-0.2f, 0f, faceZ), new Vector3(0.2f, 0f, faceZ), 0.3f, dark);
        BuildHatch(palette);

        azimuth = Node("Arm Azimuth", mount, Vector3.zero);
        Cylinder(azimuth, "Azimuth Actuator", Vector3.zero, Vector3.up, 0.22f, 0.16f, accent);

        shoulder = Node("Arm Shoulder", azimuth, Vector3.zero);
        Cylinder(shoulder, "Shoulder Actuator", Vector3.zero, Vector3.right, 0.2f, 0.24f, dark);
        Box(shoulder, "Upper Arm", Vector3.zero, Vector3.forward * upperArmLength, 0.11f, body);

        elbow = Node("Arm Elbow", shoulder, Vector3.forward * upperArmLength);
        Cylinder(elbow, "Elbow Actuator", Vector3.zero, Vector3.right, 0.17f, 0.22f, dark);
        Box(elbow, "Forearm", Vector3.zero, Vector3.forward * forearmLength, 0.09f, body);

        wrist = Node("Arm Wrist", elbow, Vector3.forward * forearmLength);
        Cylinder(wrist, "Wrist Actuator", Vector3.zero, Vector3.right, 0.14f, 0.18f, accent);

        // Tool turret: a hub carrying a drill/scoop on the arm axis and a spectrometer beside it.
        turretHead = Node("Turret", wrist, Vector3.forward * 0.12f);
        Cylinder(turretHead, "Turret Hub", Vector3.zero, Vector3.forward, 0.3f, 0.14f, dark);
        Cylinder(turretHead, "Drill", Vector3.forward * 0.17f, Vector3.forward, 0.05f, 0.2f, accent);
        Box(turretHead, "Scoop", new Vector3(0f, -0.1f, 0.12f), new Vector3(0f, -0.1f, turretLength - 0.12f), 0.09f, body);
        Cylinder(turretHead, "Spectrometer", new Vector3(0.12f, 0.06f, 0.14f), Vector3.forward, 0.09f, 0.16f, accent);
        Box(turretHead, "Contact Camera", new Vector3(-0.13f, 0.04f, 0.08f), new Vector3(-0.13f, 0.04f, 0.18f), 0.08f, dark);

        toolTip = Node("Tool Tip", wrist, Vector3.forward * turretLength);

        laser = new GameObject("Spectrometer Beam").AddComponent<LineRenderer>();
        laser.transform.SetParent(mount, false);
        laser.positionCount = 2;
        laser.useWorldSpace = true;
        laser.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        laser.receiveShadows = false;
        Shader beamShader = Shader.Find("Sprites/Default");
        if (beamShader != null) laser.material = new Material(beamShader);
        laser.startColor = new Color(1f, 0.35f, 0.15f, 0.9f);
        laser.endColor = new Color(1f, 0.55f, 0.2f, 0.35f);
        laser.enabled = false;
    }

    private static Transform Node(string name, Transform parent, Vector3 localPosition)
    {
        Transform node = new GameObject(name).transform;
        node.SetParent(parent, false);
        node.localPosition = localPosition;
        node.localRotation = Quaternion.identity;
        return node;
    }

    /// <summary>Box spanning two points in <paramref name="parent"/>'s local space.</summary>
    private static void Box(Transform parent, string name, Vector3 from, Vector3 to, float thickness, Material material)
    {
        Vector3 span = to - from;
        Transform box = Visual(parent, name, PrimitiveType.Cube, material);
        box.localPosition = (from + to) * 0.5f;
        box.localRotation = span.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(span) : Quaternion.identity;
        box.localScale = new Vector3(thickness, thickness, Mathf.Max(span.magnitude, thickness));
    }

    private static void Cylinder(Transform parent, string name, Vector3 center, Vector3 axis, float diameter, float length, Material material)
    {
        Transform cylinder = Visual(parent, name, PrimitiveType.Cylinder, material);
        cylinder.localPosition = center;
        cylinder.localRotation = Quaternion.FromToRotation(Vector3.up, axis);
        cylinder.localScale = new Vector3(diameter, length * 0.5f, diameter); // Unity's cylinder is 2 units tall
    }

    // Visual-only mesh with no collider, so it never joins the chassis' compound collider.
    private static Transform Visual(Transform parent, string name, PrimitiveType type, Material material)
    {
        GameObject visual = new GameObject(name);
        visual.transform.SetParent(parent, false);
        visual.AddComponent<MeshFilter>().sharedMesh = PrimitiveMesh(type);
        visual.AddComponent<MeshRenderer>().sharedMaterial = material;
        return visual.transform;
    }

    private static Mesh cubeMesh, cylinderMesh;

    private static Mesh PrimitiveMesh(PrimitiveType type)
    {
        ref Mesh cached = ref type == PrimitiveType.Cube ? ref cubeMesh : ref cylinderMesh;
        if (cached != null) return cached;
        GameObject temp = GameObject.CreatePrimitive(type);
        cached = temp.GetComponent<MeshFilter>().sharedMesh;
        DestroyImmediate(temp);
        return cached;
    }

    private void OnDisable()
    {
        if (IsBusy) ResetToStowed();
    }
}
