using UnityEngine;

/// <summary>
/// Soft edge of the map, framed as the rover's satellite uplink. Near the edge of the survey
/// area the relay link weakens and a warning appears. Beyond it the signal drops, and a short
/// cutscene plays: the camera flies up to the relay orbiter, which looks puzzled, finds the
/// rover, and beams it back by force to its last position with a good uplink.
/// Invisible failsafe walls sit further out (see MarsWorldBuilder) so the rover can never
/// actually leave the terrain.
/// </summary>
[RequireComponent(typeof(RoverController))]
public sealed class CommsRangeMonitor : MonoBehaviour
{
    [SerializeField, Tooltip("Centre of the survey area on the XZ plane.")]
    private Vector2 surveyCentre = Vector2.zero;
    [SerializeField, Min(1f), Tooltip("Half-size of the square area with a full-strength uplink.")]
    private float fullSignalHalfSize = 34f;
    [SerializeField, Min(1f), Tooltip("Half-size at which the uplink drops out completely.")]
    private float signalLostHalfSize = 43f;
    [SerializeField, Min(0f), Tooltip("Seconds without signal before the satellite steps in.")]
    private float signalLostGrace = 2f;
    [SerializeField, Min(10f), Tooltip("Height of the relay orbiter above the rover in the cutscene.")]
    private float satelliteAltitude = 40f;

    // Cutscene timeline, in seconds per stage.
    private enum Stage { None, Rise, Puzzled, Beam, Tow, Land }
    private const float RiseTime = 3f, PuzzledTime = 2.8f, BeamTime = 2.4f, TowTime = 3.6f, LandTime = 1.1f;

    private RoverController rover;
    private RoverCameraController cameraRig;
    private Camera cam;

    private Vector3 lastGoodPosition;
    private Quaternion lastGoodRotation;
    private float nextGoodSampleTime;
    private float lostTimer;
    private float returnedMessageUntil;
    private float flashUntil;

    private Stage stage;
    private float stageTime;
    private Vector3 stageCamPos;
    private Quaternion stageCamRot;
    private Vector3 satPos, side;
    private Vector3 towStart;
    private Quaternion towStartRotation;

    private Transform satellite, satelliteDish, satelliteBlinker;
    private LineRenderer beam, beamGlow;

    private static Texture2D white, disc;
    private GUIStyle bannerStyle, detailStyle, captionStyle, bubbleStyle;

    /// <summary>Uplink quality from 1 (full) to 0 (lost).</summary>
    public float Signal { get; private set; } = 1f;
    public bool SignalLost => Signal <= 0f;
    public bool CutscenePlaying => stage != Stage.None;

    private void Awake()
    {
        rover = GetComponent<RoverController>();
        lastGoodPosition = transform.position;
        lastGoodRotation = Flatten(transform.rotation);
    }

    private void Start()
    {
        cameraRig = GetComponent<RoverCameraController>();
        cam = cameraRig != null && cameraRig.ViewCamera != null ? cameraRig.ViewCamera : Camera.main;
    }

    private void OnDestroy()
    {
        if (satellite != null) Destroy(satellite.gameObject);
        if (beam != null) Destroy(beam.gameObject);
        if (beamGlow != null) Destroy(beamGlow.gameObject);
    }

    private void Update()
    {
        Vector3 p = transform.position;
        float edge = Mathf.Max(Mathf.Abs(p.x - surveyCentre.x), Mathf.Abs(p.z - surveyCentre.y));
        Signal = 1f - Mathf.Clamp01(Mathf.InverseLerp(fullSignalHalfSize, signalLostHalfSize, edge));

        if (CutscenePlaying)
        {
            RoverAudio.SetLoop(Loop.Static, 0f);
            AdvanceCutscene();
            return;
        }
        UpdateWarningSounds();

        // Remember where the link was solid, but only from a calm, upright pose.
        if (Signal >= 1f && Time.time >= nextGoodSampleTime &&
            Vector3.Dot(transform.up, Vector3.up) > 0.9f && rover.SpeedKph < 8f)
        {
            nextGoodSampleTime = Time.time + 1f;
            lastGoodPosition = p;
            lastGoodRotation = Flatten(transform.rotation);
        }

        if (!SignalLost)
        {
            lostTimer = 0f;
            return;
        }
        lostTimer += Time.deltaTime;
        if (lostTimer >= signalLostGrace) StartCutscene();
    }

    private static Quaternion Flatten(Quaternion rotation) => Quaternion.Euler(0f, rotation.eulerAngles.y, 0f);

    private float nextBeepTime;
    private bool wasLost;

    /// <summary>Beeps that speed up as the link weakens, an alarm when it drops, and radio static.</summary>
    private void UpdateWarningSounds()
    {
        if (SignalLost && !wasLost) RoverAudio.Play(Sfx.SignalLost, 0.9f);
        wasLost = SignalLost;

        if (Signal < 1f && !SignalLost && Time.time >= nextBeepTime)
        {
            RoverAudio.Play(Sfx.WarningBeep, 0.45f + 0.35f * (1f - Signal));
            nextBeepTime = Time.time + Mathf.Lerp(0.45f, 1.8f, Signal);
        }
        float hiss = SignalLost ? 0.4f : Mathf.Clamp01((0.6f - Signal) / 0.6f) * 0.3f;
        hiss = Mathf.Max(hiss, CameraBootEffect.StaticVolume); // the boot screen shares this hiss
        RoverAudio.SetLoop(Loop.Static, hiss, 1f);
    }

    /// <summary>True on the frame the current stage's clock passes <paramref name="at"/> seconds.</summary>
    private bool Cue(float previous, float at) => previous < at && stageTime >= at;

    private void PlayCutsceneSounds(float previous)
    {
        switch (stage)
        {
            case Stage.Rise:
                if (Cue(previous, 0.01f)) RoverAudio.Play(Sfx.Whoosh, 0.8f);
                break;
            case Stage.Puzzled:
                if (Cue(previous, 0.2f)) RoverAudio.Play(Sfx.Chatter, 0.8f); // beep bee-beep... boop boop?
                if (Cue(previous, 1.9f)) RoverAudio.Play(Sfx.Found);
                break;
            case Stage.Beam:
                if (Cue(previous, 0.4f)) RoverAudio.Play(Sfx.BeamCharge, 0.8f);
                if (Cue(previous, 0.9f)) RoverAudio.SetLoop(Loop.BeamHum, 0.55f, 1f);
                break;
            case Stage.Tow:
                // The hum strains a little higher while it carries the rover.
                RoverAudio.SetLoop(Loop.BeamHum, 0.65f, 1f + 0.15f * Mathf.Sin(stageTime / TowTime * Mathf.PI));
                break;
            case Stage.Land:
                if (Cue(previous, 0.01f)) RoverAudio.Play(Sfx.Land);
                RoverAudio.SetLoop(Loop.BeamHum, 0f, 0.8f);
                break;
        }
    }

    // ---- Cutscene --------------------------------------------------------------------------

    private void StartCutscene()
    {
        if (cam == null)
        {
            // No camera to film with: just put the rover back.
            rover.ResetMechanicalAssembly(lastGoodPosition + Vector3.up * 0.55f, lastGoodRotation);
            returnedMessageUntil = Time.time + 4f;
            return;
        }

        EnsureSatellite();
        rover.CinematicHold = true;
        if (cameraRig != null) cameraRig.CinematicOverride = true;

        // Park the orbiter high above, a little towards the survey area, and film from the side.
        Vector3 toCentre = new Vector3(surveyCentre.x, 0f, surveyCentre.y) - transform.position;
        toCentre.y = 0f;
        toCentre = toCentre.sqrMagnitude > 0.01f ? toCentre.normalized : Vector3.forward;
        side = Vector3.Cross(Vector3.up, toCentre).normalized;
        satPos = transform.position + toCentre * 12f + Vector3.up * satelliteAltitude;
        satellite.position = satPos;
        satellite.rotation = Quaternion.LookRotation(side, Vector3.up);
        satellite.gameObject.SetActive(true);
        AimDish(transform.position + Vector3.down * 10f);

        towStart = transform.position;
        towStartRotation = transform.rotation;
        SetStage(Stage.Rise);
    }

    private void SetStage(Stage next)
    {
        stage = next;
        stageTime = 0f;
        if (cam != null)
        {
            stageCamPos = cam.transform.position;
            stageCamRot = cam.transform.rotation;
        }
    }

    private void AdvanceCutscene()
    {
        float previous = stageTime;
        stageTime += Time.deltaTime;
        PlayCutsceneSounds(previous);
        satellite.Rotate(Vector3.up, 4f * Time.deltaTime, Space.World);
        satelliteBlinker.gameObject.SetActive(Mathf.Repeat(Time.time, 1.2f) < 0.15f);

        switch (stage)
        {
            case Stage.Rise:
                if (stageTime >= RiseTime) SetStage(Stage.Puzzled);
                break;
            case Stage.Puzzled:
                // The dish sweeps back and forth, hunting for the rover.
                AimDish(transform.position + side * Mathf.Sin(stageTime * 2.6f) * 25f);
                if (stageTime >= PuzzledTime) SetStage(Stage.Beam);
                break;
            case Stage.Beam:
                if (stageTime >= BeamTime) SetStage(Stage.Tow);
                break;
            case Stage.Tow:
                if (stageTime >= TowTime) SetStage(Stage.Land);
                break;
            case Stage.Land:
                if (stageTime >= LandTime) EndCutscene();
                break;
        }
        if (stage == Stage.Beam || stage == Stage.Tow || stage == Stage.Land) AimDish(transform.position);
        UpdateBeam();
    }

    private void FixedUpdate()
    {
        if (stage != Stage.Tow) return;
        // Carry the rover through the air along a gentle arc back into coverage.
        float t = Mathf.Clamp01(stageTime / TowTime);
        float e = Mathf.SmoothStep(0f, 1f, t);
        Vector3 xz = Vector3.Lerp(towStart, lastGoodPosition, e);
        float lift = 3.2f * Mathf.SmoothStep(0f, 1f, t / 0.22f) * (1f - Mathf.SmoothStep(0f, 1f, (t - 0.8f) / 0.2f));
        Vector3 position = new Vector3(xz.x, GroundHeight(xz) + 0.55f + lift, xz.z);
        float wobble = lift / 3.2f;
        Quaternion rotation = Quaternion.Slerp(towStartRotation, lastGoodRotation, e)
            * Quaternion.Euler(Mathf.Sin(t * 11f) * 4f * wobble, 0f, Mathf.Sin(t * 8f) * 7f * wobble);
        rover.ResetMechanicalAssembly(position, rotation);
    }

    private void EndCutscene()
    {
        stage = Stage.None;
        rover.CinematicHold = false;
        if (cameraRig != null) cameraRig.CinematicOverride = false;
        satellite.gameObject.SetActive(false);
        beam.enabled = beamGlow.enabled = false;
        lostTimer = 0f;
        wasLost = false;
        returnedMessageUntil = Time.time + 4f;
        flashUntil = Time.time + 0.6f;
        RoverAudio.SetLoop(Loop.BeamHum, 0f);
        RoverAudio.Play(Sfx.Restored);
    }

    private float GroundHeight(Vector3 p)
    {
        Terrain terrain = Terrain.activeTerrain;
        return terrain != null ? terrain.SampleHeight(p) + terrain.GetPosition().y : p.y;
    }

    private void LateUpdate()
    {
        if (!CutscenePlaying || cam == null) return;
        Vector3 roverPos = transform.position;
        Vector3 desiredPos, lookAt;
        float blend = 1.2f;

        switch (stage)
        {
            case Stage.Rise:
            {
                // Pull back from the rover, then swing up into the sky to find the orbiter.
                float t = Mathf.SmoothStep(0f, 1f, stageTime / RiseTime);
                Vector3 p1 = roverPos + Vector3.up * 7f - side * 9f;
                Vector3 p2 = SatelliteViewPoint(0f);
                Vector3 a = Vector3.Lerp(stageCamPos, p1, t), b = Vector3.Lerp(p1, p2, t);
                desiredPos = Vector3.Lerp(a, b, t);
                lookAt = Vector3.Lerp(roverPos + Vector3.up, satPos, Mathf.SmoothStep(0f, 1f, (t - 0.25f) / 0.6f));
                blend = 0f;
                break;
            }
            case Stage.Puzzled:
                desiredPos = SatelliteViewPoint(stageTime);
                lookAt = satPos + Vector3.up * 1.5f;
                blend = 0.3f;
                break;
            case Stage.Beam:
            {
                // Wide shot with both the orbiter and the rover in frame.
                Vector3 mid = (satPos + roverPos) * 0.5f;
                float span = Vector3.Distance(satPos, roverPos);
                desiredPos = mid + side * span * 0.95f + Vector3.up * 4f;
                lookAt = mid;
                blend = 1.4f;
                break;
            }
            default:
                // Track the rover as it's hauled back.
                desiredPos = roverPos - side * 15f + Vector3.up * 7f;
                lookAt = roverPos + Vector3.up * 2.5f;
                desiredPos.y = Mathf.Max(desiredPos.y, GroundHeight(desiredPos) + 2f);
                blend = stage == Stage.Tow ? 1.1f : 0.01f;
                break;
        }

        Quaternion desiredRot = Quaternion.LookRotation(lookAt - desiredPos, Vector3.up);
        float k = blend <= 0f ? 1f : Mathf.SmoothStep(0f, 1f, stageTime / blend);
        if (stage == Stage.Rise)
        {
            // The Rise path already starts at the player's camera; ease the rotation in.
            k = Mathf.SmoothStep(0f, 1f, stageTime / 0.8f);
            cam.transform.SetPositionAndRotation(desiredPos, Quaternion.Slerp(stageCamRot, desiredRot, k));
            return;
        }
        cam.transform.SetPositionAndRotation(Vector3.Lerp(stageCamPos, desiredPos, k), Quaternion.Slerp(stageCamRot, desiredRot, k));
        cam.fieldOfView = Mathf.Lerp(cam.fieldOfView, 55f, 1f - Mathf.Exp(-4f * Time.deltaTime));
    }

    /// <summary>A spot just below and beside the orbiter, slowly circling it.</summary>
    private Vector3 SatelliteViewPoint(float time) =>
        satPos + Quaternion.Euler(0f, time * 7f, 0f) * (side * 13f + Vector3.down * 5f);

    private void AimDish(Vector3 target)
    {
        Vector3 dir = target - satelliteDish.position;
        if (dir.sqrMagnitude < 0.01f) return;
        Quaternion goal = Quaternion.FromToRotation(Vector3.down, dir.normalized);
        satelliteDish.rotation = Quaternion.Slerp(satelliteDish.rotation, goal, 1f - Mathf.Exp(-5f * Time.deltaTime));
    }

    private void UpdateBeam()
    {
        bool on = stage == Stage.Beam || stage == Stage.Tow || stage == Stage.Land;
        beam.enabled = beamGlow.enabled = on;
        if (!on) return;

        // Grow down from the dish, pulse while towing, fade out on landing.
        float reach = stage == Stage.Beam ? Mathf.SmoothStep(0f, 1f, (stageTime - 0.5f) / 0.9f) : 1f;
        float fade = stage == Stage.Land ? 1f - stageTime / LandTime : 1f;
        Vector3 from = satelliteDish.position + satelliteDish.rotation * Vector3.down * 1.6f;
        Vector3 to = Vector3.Lerp(from, transform.position + Vector3.up * 1.2f, reach);
        Vector3 axis = (to - from);
        Vector3 perpA = Vector3.Cross(axis, Vector3.up).normalized;
        if (perpA.sqrMagnitude < 0.01f) perpA = Vector3.right;
        Vector3 perpB = Vector3.Cross(axis.normalized, perpA);

        int n = beam.positionCount;
        for (int i = 0; i < n; i++)
        {
            float u = i / (n - 1f);
            float phase = u * 26f - Time.time * 14f;
            float amp = 0.55f * Mathf.Sin(u * Mathf.PI);
            beam.SetPosition(i, Vector3.Lerp(from, to, u) + (perpA * Mathf.Sin(phase) + perpB * Mathf.Cos(phase)) * amp);
        }
        beamGlow.SetPosition(0, from);
        beamGlow.SetPosition(1, to);

        float pulse = 0.75f + 0.25f * Mathf.Sin(Time.time * 18f);
        beam.widthMultiplier = 0.18f * pulse;
        beamGlow.widthMultiplier = (stage == Stage.Tow ? 2.6f : 1.6f) * (0.9f + 0.1f * pulse);
        beam.startColor = beam.endColor = new Color(0.55f, 0.95f, 1f, 0.95f * fade);
        beamGlow.startColor = new Color(0.3f, 0.8f, 1f, 0.08f * fade);
        beamGlow.endColor = new Color(0.3f, 0.8f, 1f, 0.32f * fade);
    }

    // ---- Relay orbiter model ---------------------------------------------------------------

    private void EnsureSatellite()
    {
        if (satellite != null) return;
        satellite = BuildOrbiter("Relay Orbiter (cutscene)", rover.Palette, out satelliteDish, out satelliteBlinker);
        beam = CreateLine("Recovery Signal", 48);
        beamGlow = CreateLine("Recovery Signal Glow", 2);
        satellite.gameObject.SetActive(false);
    }

    /// <summary>The relay orbiter model: gold bus, two solar wings, a steerable dish and a blinking light. Shared with the data uplink cutscene.</summary>
    public static Transform BuildOrbiter(string name, Material[] rp, out Transform satelliteDish, out Transform satelliteBlinker)
    {
        Material solar = RoverLook.MakeMaterial("Orbiter Solar Cells", new Color(0.05f, 0.09f, 0.22f), 0.6f, 0.85f);
        var materials = new Material[RoverLook.SlotCount + 1];
        for (int i = 0; i < RoverLook.SlotCount; i++) materials[i] = rp[i];
        int Solar = RoverLook.SlotCount;
        materials[Solar] = solar;

        Transform satellite = new GameObject(name).transform;
        satellite.localScale = Vector3.one * 2.2f;

        var kit = new ProceduralMeshKit(materials.Length);
        Matrix4x4 m = Matrix4x4.identity;
        // Gold-foil bus with a white radiator top and a dark equipment band.
        kit.Box(RoverLook.Gold, Matrix4x4.TRS(Vector3.zero, Quaternion.identity, new Vector3(1.2f, 1.4f, 1.2f)));
        kit.Box(RoverLook.Body, Matrix4x4.TRS(new Vector3(0f, 0.72f, 0f), Quaternion.identity, new Vector3(1.24f, 0.08f, 1.24f)));
        kit.Box(RoverLook.Dark, Matrix4x4.TRS(new Vector3(0f, -0.45f, 0f), Quaternion.identity, new Vector3(1.24f, 0.18f, 1.24f)));
        // Two solar wings on booms.
        for (int s = -1; s <= 1; s += 2)
        {
            kit.Tube(RoverLook.Metal, m, new Vector3(s * 0.6f, 0.1f, 0f), new Vector3(s * 1.3f, 0.1f, 0f), 0.05f, 10);
            kit.Box(RoverLook.Metal, Matrix4x4.TRS(new Vector3(s * 1.3f, 0.1f, 0f), Quaternion.identity, new Vector3(0.12f, 0.12f, 0.2f)));
            kit.Box(Solar, Matrix4x4.TRS(new Vector3(s * 2.95f, 0.1f, 0f), Quaternion.identity, new Vector3(3.2f, 0.04f, 1.3f)));
            for (int g = 0; g <= 4; g++)
                kit.Box(RoverLook.Metal, Matrix4x4.TRS(new Vector3(s * (1.35f + g * 0.8f), 0.1f, 0f), Quaternion.identity, new Vector3(0.03f, 0.06f, 1.32f)));
            kit.Box(RoverLook.Metal, Matrix4x4.TRS(new Vector3(s * 2.95f, 0.1f, 0.66f), Quaternion.identity, new Vector3(3.2f, 0.06f, 0.03f)));
            kit.Box(RoverLook.Metal, Matrix4x4.TRS(new Vector3(s * 2.95f, 0.1f, -0.66f), Quaternion.identity, new Vector3(3.2f, 0.06f, 0.03f)));
        }
        // Whip antenna on top.
        kit.Tube(RoverLook.Metal, m, new Vector3(0.35f, 0.76f, 0.35f), new Vector3(0.35f, 1.7f, 0.35f), 0.025f, 8);
        kit.ToGameObject("Bus", satellite, materials);

        // Steerable high-gain dish underneath, facing the ground.
        satelliteDish = new GameObject("Dish").transform;
        satelliteDish.SetParent(satellite, false);
        satelliteDish.localPosition = new Vector3(0f, -0.75f, 0f);
        var dishKit = new ProceduralMeshKit(materials.Length);
        dishKit.Tube(RoverLook.Metal, m, Vector3.zero, Vector3.down * 0.3f, 0.06f, 10);
        dishKit.Cylinder(RoverLook.Body, Matrix4x4.TRS(Vector3.down * 0.38f, Quaternion.identity, new Vector3(1.7f, 0.1f, 1.7f)), 24);
        dishKit.Cylinder(RoverLook.Dark, Matrix4x4.TRS(Vector3.down * 0.44f, Quaternion.identity, new Vector3(1.4f, 0.02f, 1.4f)), 24);
        dishKit.Tube(RoverLook.Metal, m, Vector3.down * 0.44f, Vector3.down * 0.95f, 0.04f, 8);
        dishKit.Cylinder(RoverLook.Gold, Matrix4x4.TRS(Vector3.down * 0.98f, Quaternion.identity, new Vector3(0.14f, 0.1f, 0.14f)), 12);
        dishKit.ToGameObject("Dish Mesh", satelliteDish, materials);

        // Blinking status light on the antenna tip.
        Material blink = RoverLook.MakeMaterial("Orbiter Light", new Color(1f, 0.2f, 0.15f), 0f, 0.5f);
        blink.EnableKeyword("_EMISSION");
        blink.SetColor("_EmissionColor", new Color(1f, 0.15f, 0.1f) * 6f);
        var light = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Destroy(light.GetComponent<Collider>());
        light.name = "Status Light";
        light.transform.SetParent(satellite, false);
        light.transform.localPosition = new Vector3(0.35f, 1.74f, 0.35f);
        light.transform.localScale = Vector3.one * 0.12f;
        light.GetComponent<MeshRenderer>().sharedMaterial = blink;
        satelliteBlinker = light.transform;

        return satellite;
    }

    public static LineRenderer CreateLine(string name, int points)
    {
        var line = new GameObject(name).AddComponent<LineRenderer>();
        line.positionCount = points;
        line.useWorldSpace = true;
        line.numCapVertices = 4;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        Shader shader = Shader.Find("Sprites/Default");
        if (shader != null) line.material = new Material(shader);
        line.enabled = false;
        return line;
    }

    // ---- HUD -------------------------------------------------------------------------------

    private void OnGUI()
    {
        if (Time.timeScale == 0f) return;
        EnsureStyles();
        GUI.depth = -100; // draw over the other HUDs

        if (CutscenePlaying)
        {
            DrawCutsceneOverlay();
            return;
        }

        if (Time.time < flashUntil)
            Fill(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0.85f, 0.97f, 1f, (flashUntil - Time.time) / 0.6f));

        bool showReturned = Time.time < returnedMessageUntil;
        if (Signal >= 1f && !showReturned) return;

        float w = Mathf.Min(620f, Screen.width - 32f);
        var banner = new Rect((Screen.width - w) * 0.5f, 18f, w, 92f);

        if (showReturned && Signal >= 1f)
        {
            DrawPanel(banner, new Color(0.08f, 0.16f, 0.12f, 0.82f), new Color(0.45f, 0.95f, 0.6f));
            Label(banner, 10f, "UPLINK RESTORED", new Color(0.55f, 1f, 0.7f), bannerStyle);
            Label(banner, 44f, "The relay orbiter hauled the rover back into coverage. Stay in the survey area!", Color.white, detailStyle);
            return;
        }

        if (SignalLost) DrawStatic(0.35f);
        else if (Signal < 0.5f) DrawStatic((0.5f - Signal) * 0.25f);

        if (SignalLost)
        {
            bool flash = Mathf.Repeat(Time.unscaledTime, 0.8f) < 0.5f;
            Color red = new Color(1f, 0.28f, 0.22f);
            DrawPanel(banner, new Color(0.22f, 0.03f, 0.02f, 0.88f), flash ? red : red * 0.6f);
            Label(banner, 8f, "SIGNAL LOST: OUT OF SATELLITE RANGE", flash ? red : new Color(1f, 0.6f, 0.55f), bannerStyle);
            Label(banner, 40f, $"No command link via the relay orbiter. {TurnHint()}", Color.white, detailStyle);
            Label(banner, 62f, "Relay orbiter searching for the rover...", new Color(1f, 0.8f, 0.75f), detailStyle);
        }
        else
        {
            Color amber = new Color(1f, 0.72f, 0.2f);
            DrawPanel(banner, new Color(0.2f, 0.12f, 0.02f, 0.82f), amber);
            Label(banner, 8f, "WARNING: WEAK SATELLITE UPLINK", amber, bannerStyle);
            Label(banner, 40f, $"Approaching the edge of relay coverage. {TurnHint()}", Color.white, detailStyle);
            Label(banner, 62f, "Leaving the survey area will drop the command link.", new Color(1f, 0.88f, 0.7f), detailStyle);
        }

        DrawSignalBars(new Rect(banner.xMax - 74f, banner.y + 12f, 58f, 26f));
    }

    private void DrawCutsceneOverlay()
    {
        // Letterbox bars slide in at the start and out at the end.
        float inT = stage == Stage.Rise ? Mathf.Clamp01(stageTime / 0.6f) : 1f;
        float outT = stage == Stage.Land ? 1f - Mathf.Clamp01((stageTime - LandTime + 0.5f) / 0.5f) : 1f;
        float bar = Screen.height * 0.11f * Mathf.Min(inT, outT);
        Fill(new Rect(0f, 0f, Screen.width, bar), Color.black);
        Fill(new Rect(0f, Screen.height - bar, Screen.width, bar), Color.black);

        string caption = stage switch
        {
            Stage.Rise => "Contacting relay orbiter...",
            Stage.Puzzled => stageTime < 1.9f ? "RELAY ORBITER: \"Rover? Where did you go?\"" : "RELAY ORBITER: \"Found you!\"",
            Stage.Beam => "Locking on... sending recovery signal",
            Stage.Tow => "Hauling the rover back into coverage",
            _ => "Uplink re-established"
        };
        if (bar > 20f)
        {
            GUI.color = new Color(0.8f, 0.95f, 1f);
            GUI.Label(new Rect(0f, Screen.height - bar, Screen.width, bar), caption, captionStyle);
            GUI.color = Color.white;
        }

        if (stage == Stage.Puzzled) DrawSpeechBubble();
    }

    /// <summary>Thought bubble over the orbiter: a "?" that turns into "!" once it spots the rover.</summary>
    private void DrawSpeechBubble()
    {
        float x = Mathf.Clamp01((stageTime - 0.3f) / 0.35f);
        if (x <= 0f) return;
        Vector3 screen = cam.WorldToScreenPoint(satPos);
        if (screen.z <= 0f) return;
        Vector2 anchor = new Vector2(screen.x, Screen.height - screen.y);

        float pop = x < 1f ? 1f + 2.70158f * Mathf.Pow(x - 1f, 3f) + 1.70158f * Mathf.Pow(x - 1f, 2f)
                           : 1f + 0.04f * Mathf.Sin(Time.time * 6f);
        bool found = stageTime >= 1.9f;
        if (found) pop *= 1f + 0.25f * Mathf.Exp(-(stageTime - 1.9f) * 8f);

        Vector2 centre = anchor + new Vector2(90f, -120f);
        Vector2 size = new Vector2(110f, 96f) * pop;
        Color outline = new Color(0.15f, 0.15f, 0.18f, 0.9f);

        // Trailing thought dots from the orbiter up to the bubble.
        for (int i = 0; i < 2; i++)
        {
            Vector2 dot = Vector2.Lerp(anchor + new Vector2(28f, -36f), centre, 0.35f + i * 0.25f);
            float r = (9f + i * 6f) * pop;
            Disc(dot, r + 2f, outline);
            Disc(dot, r, Color.white);
        }
        Disc(centre, size + Vector2.one * 5f, outline);
        Disc(centre, size, Color.white);

        GUI.color = found ? new Color(0.85f, 0.2f, 0.15f) : new Color(0.15f, 0.2f, 0.35f);
        float wiggle = found ? 0f : Mathf.Sin(Time.time * 5f) * 6f;
        Matrix4x4 saved = GUI.matrix;
        GUIUtility.RotateAroundPivot(wiggle, centre);
        GUI.Label(new Rect(centre.x - size.x * 0.5f, centre.y - size.y * 0.5f, size.x, size.y), found ? "!" : "?", bubbleStyle);
        GUI.matrix = saved;
        GUI.color = Color.white;
    }

    /// <summary>Which way to steer to head back into coverage, relative to the rover's heading.</summary>
    private string TurnHint()
    {
        Vector3 toCentre = new Vector3(surveyCentre.x, 0f, surveyCentre.y) - transform.position;
        Vector3 forward = transform.forward;
        toCentre.y = forward.y = 0f;
        float angle = Vector3.SignedAngle(forward, toCentre, Vector3.up);
        if (Mathf.Abs(angle) < 35f) return "Keep heading this way.";
        if (Mathf.Abs(angle) > 135f) return "Turn around.";
        return angle > 0f ? "Turn right." : "Turn left.";
    }

    private void DrawSignalBars(Rect area)
    {
        const int bars = 5;
        int lit = Mathf.CeilToInt(Signal * bars);
        float gap = 4f, barWidth = (area.width - gap * (bars - 1)) / bars;
        for (int i = 0; i < bars; i++)
        {
            float h = area.height * (i + 1) / bars;
            var r = new Rect(area.x + i * (barWidth + gap), area.yMax - h, barWidth, h);
            Color c = i < lit ? (Signal < 0.4f ? new Color(1f, 0.35f, 0.25f) : new Color(1f, 0.75f, 0.25f))
                              : new Color(1f, 1f, 1f, 0.18f);
            Fill(r, c);
        }
    }

    /// <summary>Flickering scan lines, like a degrading video feed. Shared with the camera boot screen.</summary>
    public static void DrawStatic(float strength)
    {
        if (white == null)
        {
            white = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            white.SetPixel(0, 0, Color.white);
            white.Apply();
        }
        int lines = Mathf.RoundToInt(strength * 90f);
        var random = new System.Random(Mathf.FloorToInt(Time.unscaledTime * 24f));
        Fill(new Rect(0f, 0f, Screen.width, Screen.height), new Color(0.05f, 0.02f, 0.02f, strength * 0.45f));
        for (int i = 0; i < lines; i++)
        {
            float y = (float)random.NextDouble() * Screen.height;
            float h = 1f + (float)random.NextDouble() * 3f;
            float a = 0.05f + (float)random.NextDouble() * 0.2f;
            Fill(new Rect(0f, y, Screen.width, h), new Color(1f, 1f, 1f, a * strength * 2f));
        }
    }

    private static void DrawPanel(Rect r, Color background, Color border)
    {
        Fill(r, background);
        Fill(new Rect(r.x, r.y, r.width, 2f), border);
        Fill(new Rect(r.x, r.yMax - 2f, r.width, 2f), border);
        Fill(new Rect(r.x, r.y, 2f, r.height), border);
        Fill(new Rect(r.xMax - 2f, r.y, 2f, r.height), border);
    }

    private static void Label(Rect banner, float y, string text, Color color, GUIStyle style)
    {
        GUI.color = color;
        GUI.Label(new Rect(banner.x + 16f, banner.y + y, banner.width - 100f, 30f), text, style);
        GUI.color = Color.white;
    }

    private static void Fill(Rect r, Color c)
    {
        GUI.color = c;
        GUI.DrawTexture(r, white);
        GUI.color = Color.white;
    }

    private static void Disc(Vector2 centre, float radius, Color c) => Disc(centre, Vector2.one * radius * 2f, c);

    private static void Disc(Vector2 centre, Vector2 size, Color c)
    {
        GUI.color = c;
        GUI.DrawTexture(new Rect(centre.x - size.x * 0.5f, centre.y - size.y * 0.5f, size.x, size.y), disc);
        GUI.color = Color.white;
    }

    private void EnsureStyles()
    {
        if (white == null)
        {
            white = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            white.SetPixel(0, 0, Color.white);
            white.Apply();
        }
        if (disc == null)
        {
            const int size = 128;
            disc = new Texture2D(size, size, TextureFormat.RGBA32, false) { hideFlags = HideFlags.HideAndDontSave, wrapMode = TextureWrapMode.Clamp };
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), Vector2.one * size * 0.5f);
                    disc.SetPixel(x, y, new Color(1f, 1f, 1f, Mathf.Clamp01(size * 0.5f - d)));
                }
            disc.Apply();
        }
        if (bannerStyle != null) return;
        bannerStyle = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold };
        bannerStyle.normal.textColor = Color.white;
        detailStyle = new GUIStyle(GUI.skin.label) { fontSize = 14 };
        detailStyle.normal.textColor = Color.white;
        captionStyle = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Italic, alignment = TextAnchor.MiddleCenter };
        captionStyle.normal.textColor = Color.white;
        bubbleStyle = new GUIStyle(GUI.skin.label) { fontSize = 60, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        bubbleStyle.normal.textColor = Color.white;
    }
}
