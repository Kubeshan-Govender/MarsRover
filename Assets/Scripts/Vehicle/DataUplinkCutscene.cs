using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The end-of-mission transmission, sent from wherever the rover is. Four shots:
/// 1. Mars: data packets stream up from the rover's high-gain antenna into the sky.
/// 2. Orbit: the relay orbiter, with Mars below, catches the stream and turns its dish to Earth.
/// 3. Earth: the signal arrives at the blue planet.
/// 4. Mission control: the big screen lights up with the results and the team cheers.
/// The space and control-room sets are built in code the first time, far from the terrain
/// (beyond the camera's normal draw distance) and hidden the rest of the time.
/// Space skips to the end.
/// </summary>
[RequireComponent(typeof(RoverController))]
public sealed class DataUplinkCutscene : MonoBehaviour
{
    private enum Shot { None, Antenna, Orbiter, Earth, Control }
    private const float AntennaTime = 5f, OrbiterTime = 7f, EarthTime = 3.5f, ControlTime = 8.5f;
    private const float ReceiveEnd = 2.6f, TurnEnd = 4.4f; // orbiter shot: receive, then turn, then relay

    // Sets live far away from the survey area and from each other.
    private static readonly Vector3 SpaceOrigin = new Vector3(6000f, 3000f, 0f);
    private static readonly Vector3 RoomOrigin = new Vector3(-6000f, 3000f, 0f);
    private static readonly Vector3 HgaLocal = new Vector3(-0.62f, 1.6f, -0.72f); // the rover's high-gain dish
    private static readonly Vector3 EarthDirection = new Vector3(-0.55f, 0.32f, 0.77f).normalized;
    private const float EarthDistance = 1500f, EarthRadius = 70f;

    private RoverController rover;
    private RoverCameraController cameraRig;
    private MissionProgressTracker mission;
    private Camera cam;

    private Shot shot;
    private float shotTime;
    private float totalTime;
    private Action onFinished;
    private Vector3 shotStartPos;
    private Quaternion shotStartRot;

    // Saved scene state, restored when the cutscene ends.
    private bool savedFog;
    private CameraClearFlags savedClear;
    private Color savedBackground;
    private float savedFar, savedFov;
    private Color savedAmbientSky, savedAmbientEquator, savedAmbientGround;

    private Transform spaceSet, roomSet, orbiter, orbiterDish, orbiterBlinker, earth, wallScreen;
    private static readonly Quaternion orbiterBase = Quaternion.Euler(0f, 30f, 0f); // dish straight down at Mars
    private Quaternion orbiterToEarth;
    private bool receiveCut, relayStarted, holding, spinBurnPlayed, brakeBurnPlayed;

    /// <summary>The front of the orbiter's one high-gain dish.</summary>
    private Vector3 DishFace() => orbiterDish.position + orbiterDish.rotation * Vector3.down * 2.2f;
    private readonly List<Transform> crew = new List<Transform>();
    private readonly List<Transform> crewArms = new List<Transform>();
    private PacketStream marsStream, orbitInStream, orbitOutStream, earthStream;
    private readonly LineRenderer[] rings = new LineRenderer[3];
    private Material packetMaterial;
    private float nextChirp;
    private bool cheered;

    private static Texture2D white;
    private GUIStyle captionStyle, subStyle, screenTitleStyle, screenTextStyle, skipStyle;

    public bool Playing => shot != Shot.None;

    private void Awake()
    {
        rover = GetComponent<RoverController>();
        mission = GetComponent<MissionProgressTracker>();
    }

    private void Start()
    {
        cameraRig = GetComponent<RoverCameraController>();
        cam = cameraRig != null && cameraRig.ViewCamera != null ? cameraRig.ViewCamera : Camera.main;
    }

    /// <summary>Plays the transmission, then calls <paramref name="finished"/>.</summary>
    public void Play(Action finished)
    {
        onFinished = finished;
        if (cam == null) { finished(); onFinished = null; return; }
        EnsureSets();
        rover.CinematicHold = true;
        if (cameraRig != null) cameraRig.CinematicOverride = true;
        savedFog = RenderSettings.fog;
        savedClear = cam.clearFlags;
        savedBackground = cam.backgroundColor;
        savedFar = cam.farClipPlane;
        savedFov = cam.fieldOfView;
        savedAmbientSky = RenderSettings.ambientSkyColor;
        savedAmbientEquator = RenderSettings.ambientEquatorColor;
        savedAmbientGround = RenderSettings.ambientGroundColor;
        totalTime = 0f;
        cheered = false;
        Vector3 hga = transform.TransformPoint(HgaLocal);
        marsStream.Configure(hga, hga + UplinkDirection() * 140f, 26f, 0.09f, 0.16f);
        RoverAudio.Play(Sfx.BeamCharge, 0.8f);
        SetShot(Shot.Antenna);
    }

    private Vector3 UplinkDirection() => (Vector3.up * 1f + transform.right * 0.18f - transform.forward * 0.12f).normalized;

    private void SetShot(Shot next)
    {
        shot = next;
        shotTime = 0f;
        if (cam != null)
        {
            shotStartPos = cam.transform.position;
            shotStartRot = cam.transform.rotation;
        }
        bool space = next == Shot.Orbiter || next == Shot.Earth;
        bool room = next == Shot.Control;
        if (spaceSet != null) spaceSet.gameObject.SetActive(space);
        if (roomSet != null) roomSet.gameObject.SetActive(room);
        if (space || room)
        {
            // Off Mars: no dusty haze or butterscotch sky.
            RenderSettings.fog = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.farClipPlane = 5000f;
            Color ambient = room ? new Color(0.08f, 0.09f, 0.12f) : new Color(0.03f, 0.03f, 0.04f);
            RenderSettings.ambientSkyColor = RenderSettings.ambientEquatorColor = RenderSettings.ambientGroundColor = ambient;
        }
        switch (next)
        {
            case Shot.Orbiter:
                RoverAudio.Play(Sfx.Whoosh, 0.6f);
                orbiter.rotation = orbiterBase;
                orbiterDish.localRotation = Quaternion.identity;
                receiveCut = relayStarted = false;
                spinBurnPlayed = brakeBurnPlayed = false;
                orbitInStream.Configure(orbiter.position + Vector3.down * 120f, DishFace(), 40f, 0.06f, 0.7f);
                orbitOutStream.Configure(DishFace(), earth.position, 160f, 0.07f, 0.9f);
                orbitOutStream.Active = false;
                break;
            case Shot.Earth:
                RoverAudio.Play(Sfx.Whoosh, 0.5f);
                earthStream.Configure(earth.position - EarthDirection * 420f, earth.position - EarthDirection * EarthRadius, 120f, 0.05f, 1.2f);
                break;
            case Shot.Control:
                RoverAudio.SetLoop(Loop.BeamHum, 0f);
                RoverAudio.Play(Sfx.Restored, 0.7f);
                break;
        }
    }

    private void Update()
    {
        if (!Playing) return;
        float dt = Time.deltaTime;
        shotTime += dt;
        totalTime += dt;
        Keyboard keyboard = Keyboard.current;
        if (!holding && keyboard != null && keyboard.spaceKey.wasPressedThisFrame && totalTime > 0.5f) EnterResults();

        marsStream.Active = shot == Shot.Antenna && shotTime > 0.6f;
        marsStream.Update(dt);
        if (shot != Shot.Orbiter) orbitInStream.Active = false;
        if (shot != Shot.Orbiter) orbitOutStream.Active = false;
        orbitInStream.Update(dt);
        orbitOutStream.Update(dt);
        earthStream.Active = shot == Shot.Earth;
        earthStream.Update(dt);

        switch (shot)
        {
            case Shot.Antenna:
                RoverAudio.SetLoop(Loop.BeamHum, shotTime > 0.6f ? 0.22f : 0f, 1.6f);
                Chirp();
                UpdateRings();
                if (shotTime >= AntennaTime) SetShot(Shot.Orbiter);
                break;
            case Shot.Orbiter:
            {
                Chirp();
                orbiterBlinker.gameObject.SetActive(Mathf.Repeat(Time.time, 1.2f) < 0.15f);
                // One dish does both jobs: listen to Mars, stop, turn the whole spacecraft, talk to Earth.
                if (shotTime >= ReceiveEnd && !receiveCut)
                {
                    receiveCut = true;
                    orbitInStream.Active = false;
                    orbitInStream.Clear();
                    RoverAudio.Play(Sfx.Found, 0.5f);
                }
                float turn = Mathf.SmoothStep(0f, 1f, (shotTime - ReceiveEnd - 0.2f) / (TurnEnd - ReceiveEnd - 0.2f));
                orbiter.rotation = Quaternion.Slerp(orbiterBase, orbiterToEarth, turn);
                UpdateThrusters();
                if (shotTime >= TurnEnd && !relayStarted)
                {
                    relayStarted = true;
                    RoverAudio.Play(Sfx.BeamCharge, 0.6f);
                }
                orbitOutStream.Active = relayStarted;
                orbitOutStream.SetEnds(DishFace(), earth.position);
                if (shotTime >= OrbiterTime) SetShot(Shot.Earth);
                break;
            }
            case Shot.Earth:
                earth.Rotate(Vector3.up, 4f * dt, Space.Self);
                if (shotTime >= EarthTime) SetShot(Shot.Control);
                break;
            case Shot.Control:
                AnimateCrew();
                UpdateWallScreen();
                if (shotTime >= ControlTime) EnterResults();
                break;
        }
    }

    private void Chirp()
    {
        if (Time.time < nextChirp) return;
        nextChirp = Time.time + 0.18f;
        RoverAudio.Play(Sfx.Click, 0.18f, 1.6f + UnityEngine.Random.value * 0.6f);
    }

    /// <summary>Radio rings spreading out from the rover's high-gain dish.</summary>
    private void UpdateRings()
    {
        Vector3 hga = transform.TransformPoint(HgaLocal);
        Vector3 axis = UplinkDirection();
        Vector3 u = Vector3.Cross(axis, Vector3.forward).sqrMagnitude > 0.01f ? Vector3.Cross(axis, Vector3.forward).normalized : Vector3.right;
        Vector3 v = Vector3.Cross(axis, u);
        for (int i = 0; i < rings.Length; i++)
        {
            LineRenderer ring = rings[i];
            float phase = Mathf.Repeat(shotTime * 0.8f + i / (float)rings.Length, 1f);
            ring.enabled = shotTime > 0.6f;
            float radius = 0.3f + phase * 2.6f;
            Vector3 centre = hga + axis * (0.2f + phase * 2.5f);
            for (int p = 0; p < ring.positionCount; p++)
            {
                float a = p * Mathf.PI * 2f / (ring.positionCount - 1);
                ring.SetPosition(p, centre + (u * Mathf.Cos(a) + v * Mathf.Sin(a)) * radius);
            }
            Color c = new Color(0.45f, 0.95f, 1f, (1f - phase) * 0.8f);
            ring.startColor = ring.endColor = c;
        }
    }

    /// <summary>
    /// The team sits hunched at their consoles while the data decodes, then jumps up when it
    /// arrives: standing, bouncing and waving both arms in the air.
    /// </summary>
    private void AnimateCrew()
    {
        if (!cheered && shotTime > ReceivedAt)
        {
            cheered = true;
            RoverAudio.Play(Sfx.MissionComplete, 1f);
        }
        float since = shotTime - ReceivedAt;
        for (int i = 0; i < crew.Count; i++)
        {
            Transform person = crew[i];
            float seed = i * 1.37f;
            // Each person reacts a moment apart.
            float stand = Mathf.SmoothStep(0f, 1f, (since - (seed % 0.5f)) / 0.35f);
            float hop = stand >= 1f ? Mathf.Abs(Mathf.Sin((since - 0.5f) * (5f + seed % 2f) + seed)) * 0.2f : 0f;
            // Seated: lower and leaning towards the console a little.
            float typing = (1f - stand) * Mathf.Sin(Time.time * 14f + seed) * 0.01f;
            person.localPosition = new Vector3(0f, Mathf.Lerp(-0.42f, 0f, stand) + hop + typing, Mathf.Lerp(0.12f, 0f, stand));
            person.localRotation = Quaternion.Euler(Mathf.Lerp(12f, 0f, stand), 0f, 0f);
        }
        for (int i = 0; i < crewArms.Count; i++)
        {
            Transform armPivot = crewArms[i];
            float seed = (i / 2) * 1.37f;
            float raise = Mathf.SmoothStep(0f, 1f, (since - (seed % 0.5f) - 0.15f) / 0.35f);
            float side = armPivot.localPosition.x > 0f ? 1f : -1f;
            // Seated: forearms forward on the desk. Cheering: both arms up, waving.
            Quaternion seated = Quaternion.Euler(-70f, 0f, side * 6f);
            Quaternion cheer = Quaternion.Euler(0f, 0f, side * (160f + Mathf.Sin(shotTime * 9f + i * 0.7f) * 12f));
            armPivot.localRotation = Quaternion.Slerp(seated, cheer, raise);
        }
    }

    /// <summary>
    /// The cutscene ends in mission control: the big screen shows the mission results and the team
    /// keeps celebrating, while the results buttons are shown. <see cref="Release"/> returns to Mars.
    /// </summary>
    private void EnterResults()
    {
        if (holding) return;
        if (shot != Shot.Control)
        {
            // Skipped early: jump straight to the control room.
            marsStream?.Clear();
            orbitInStream?.Clear();
            orbitOutStream?.Clear();
            earthStream?.Clear();
            foreach (LineRenderer ring in rings) if (ring != null) ring.enabled = false;
            SetShot(Shot.Control);
            shotTime = ControlTime;
        }
        if (!cheered)
        {
            cheered = true;
            RoverAudio.Play(Sfx.MissionComplete, 1f);
        }
        holding = true;
        RoverAudio.SetLoop(Loop.BeamHum, 0f);
        Action done = onFinished;
        onFinished = null;
        done?.Invoke();
    }

    /// <summary>True while mission control is showing the results after the transmission.</summary>
    public bool HoldingResults => holding;

    /// <summary>Leaves mission control and puts the scene back as it was on Mars.</summary>
    public void Release()
    {
        if (shot == Shot.None) return;
        if (onFinished != null) EnterResults();
        holding = false;
        shot = Shot.None;
        marsStream?.Clear();
        orbitInStream?.Clear();
        orbitOutStream?.Clear();
        earthStream?.Clear();
        foreach (LineRenderer ring in rings) if (ring != null) ring.enabled = false;
        if (spaceSet != null) spaceSet.gameObject.SetActive(false);
        if (roomSet != null) roomSet.gameObject.SetActive(false);
        RoverAudio.SetLoop(Loop.BeamHum, 0f);
        if (cam != null)
        {
            RenderSettings.fog = savedFog;
            cam.clearFlags = savedClear;
            cam.backgroundColor = savedBackground;
            cam.farClipPlane = savedFar;
            cam.fieldOfView = savedFov;
            RenderSettings.ambientSkyColor = savedAmbientSky;
            RenderSettings.ambientEquatorColor = savedAmbientEquator;
            RenderSettings.ambientGroundColor = savedAmbientGround;
        }
        rover.CinematicHold = false;
        if (cameraRig != null) cameraRig.CinematicOverride = false;
    }

    // ---- Camera --------------------------------------------------------------------------

    private void LateUpdate()
    {
        if (!Playing || cam == null) return;
        Vector3 pos, look;
        float fov = 55f;
        switch (shot)
        {
            case Shot.Antenna:
            {
                // Low beside the rover, looking at the dish, then tilting up after the data.
                Vector3 hga = transform.TransformPoint(HgaLocal);
                pos = transform.position + transform.right * 6.5f - transform.forward * 6.5f + Vector3.up * 2.2f;
                float g = GroundHeight(pos) + 0.6f;
                pos.y = Mathf.Max(pos.y, g);
                float tilt = Mathf.SmoothStep(0f, 1f, (shotTime - 3f) / 2f);
                look = Vector3.Lerp(hga - Vector3.up * 0.8f, hga + UplinkDirection() * 7f, tilt);
                float k = Mathf.SmoothStep(0f, 1f, shotTime / 1.6f);
                cam.transform.SetPositionAndRotation(Vector3.Lerp(shotStartPos, pos, k),
                    Quaternion.Slerp(shotStartRot, Quaternion.LookRotation(look - pos, Vector3.up), k));
                cam.fieldOfView = Mathf.Lerp(savedFov, 50f, k);
                return;
            }
            case Shot.Orbiter:
            {
                // Circle the orbiter with Mars filling the bottom of the frame.
                float a = shotTime * 6f;
                Vector3 around = Quaternion.Euler(0f, 200f + a, 0f) * Vector3.forward;
                pos = orbiter.position + around * 15f + Vector3.up * 2.5f;
                // Pull back once it starts relaying, so Earth's direction opens up.
                pos += EarthDirection * -Mathf.SmoothStep(0f, 9f, (shotTime - 2.4f) / 2.5f);
                look = orbiter.position + Vector3.down * 2f;
                break;
            }
            case Shot.Earth:
                pos = earth.position - EarthDirection * 260f + Vector3.Cross(EarthDirection, Vector3.up).normalized * 70f + Vector3.up * 25f;
                pos += EarthDirection * shotTime * 14f; // slow push in
                look = earth.position;
                fov = 45f;
                break;
            default:
            {
                // Dolly from the back of the room towards the big screen.
                float t = Mathf.SmoothStep(0f, 1f, shotTime / ControlTime);
                pos = RoomOrigin + new Vector3(Mathf.Lerp(-2.5f, 0f, t), Mathf.Lerp(3.9f, 3.4f, t), Mathf.Lerp(-7.4f, -2.6f, t));
                look = RoomOrigin + new Vector3(0f, 2.6f, 7.5f);
                fov = 60f;
                break;
            }
        }
        cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, Vector3.up));
        cam.fieldOfView = fov;
    }

    private static float GroundHeight(Vector3 p)
    {
        Terrain terrain = Terrain.activeTerrain;
        return terrain == null ? p.y : terrain.SampleHeight(p) + terrain.transform.position.y;
    }

    // ---- Overlay -------------------------------------------------------------------------

    private void OnGUI()
    {
        if (!Playing || holding) return; // the results stay on the big screen itself
        EnsureStyles();
        GUI.depth = -50;
        float w = Screen.width, h = Screen.height;
        // Letterbox bars.
        float bar = h * 0.08f;
        Fill(new Rect(0f, 0f, w, bar), Color.black);
        Fill(new Rect(0f, h - bar, w, bar), Color.black);

        string title, sub;
        float progress = Mathf.Clamp01(totalTime / (AntennaTime + OrbiterTime + EarthTime));
        switch (shot)
        {
            case Shot.Antenna:
                title = "UPLINK · RESILLIANCE TO RELAY ORBITER";
                sub = $"Sending science data: {ScienceSummary()}";
                break;
            case Shot.Orbiter:
                title = shotTime < ReceiveEnd ? "RELAY ORBITER · RECEIVING FROM RESILLIANCE"
                    : shotTime < TurnEnd ? "RELAY ORBITER · DOWNLINK COMPLETE · TURNING TO EARTH" : "RELAY ORBITER · TRANSMITTING TO EARTH";
                sub = "Data stored and forwarded over the deep-space link";
                break;
            case Shot.Earth:
                title = "DEEP SPACE NETWORK · SIGNAL ACQUIRED";
                sub = "Signal from Mars, after about 12 minutes at the speed of light";
                break;
            default:
                title = "MISSION CONTROL · EARTH";
                sub = cheered ? "Science data received. The team celebrates!" : "Decoding telemetry...";
                break;
        }
        GUI.Label(new Rect(40f, bar + 14f, w - 80f, 30f), title, captionStyle);
        GUI.Label(new Rect(40f, bar + 44f, w - 80f, 24f), sub, subStyle);
        if (shot != Shot.Control)
        {
            Rect r = new Rect(40f, bar + 72f, 320f, 8f);
            Fill(r, new Color(0f, 0f, 0f, 0.6f));
            Fill(new Rect(r.x, r.y, r.width * progress, r.height), new Color(0.45f, 0.95f, 1f, 0.9f));
        }
        GUI.Label(new Rect(0f, h - bar + 6f, w - 30f, 22f), "Space  Skip", skipStyle);
    }

    private string ScienceSummary() => mission == null ? "science data"
        : $"{mission.ScansCompleted} scans · {mission.SamplesCollected} samples · {mission.ScansCompleted * 41 + mission.SamplesCollected * 63} MB";

    // ---- Mission control big screen (real text on the screen surface) ---------------------

    private const float ReceivedAt = 2.2f; // seconds into the control-room shot when decoding finishes
    private TextMesh screenTitle, screenMission, screenSummary, screenStatus;
    private Transform barFill, barBack;

    private void BuildWallScreenContent()
    {
        // Content sits a hair in front of the glowing screen, facing into the room (-z).
        var root = new GameObject("Main Screen Content").transform;
        root.SetParent(roomSet, false);
        root.localPosition = new Vector3(0f, 2.9f, 7.86f);
        screenTitle = ScreenText(root, "Title", new Vector3(0f, 1.15f, 0f), 0.42f, FontStyle.Bold);
        screenMission = ScreenText(root, "Mission", new Vector3(0f, 0.45f, 0f), 0.3f, FontStyle.Normal);
        screenSummary = ScreenText(root, "Summary", new Vector3(-0.3f, -0.05f, 0f), 0.26f, FontStyle.Normal);
        screenStatus = ScreenText(root, "Status", new Vector3(0f, -1.2f, 0f), 0.32f, FontStyle.Bold);
        barBack = Primitive(PrimitiveType.Cube, root, new Vector3(0f, -0.6f, 0.005f), new Vector3(5f, 0.2f, 0.005f),
            Glow("Screen Bar Back", new Color(0.1f, 0.2f, 0.35f), 1f)).transform;
        barFill = Primitive(PrimitiveType.Cube, root, new Vector3(-2.5f, -0.6f, 0f), new Vector3(0.01f, 0.16f, 0.005f),
            Glow("Screen Bar Fill", new Color(0.4f, 0.9f, 1f), 2.5f)).transform;
    }

    private static TextMesh ScreenText(Transform parent, string name, Vector3 local, float height, FontStyle style)
    {
        var go = new GameObject("Screen " + name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = local;
        TextMesh text = go.AddComponent<TextMesh>();
        Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        text.font = font;
        text.fontSize = 96;
        text.fontStyle = style;
        text.characterSize = height / 9.6f; // a 96-point line is about ten units at characterSize 1
        text.anchor = TextAnchor.MiddleCenter;
        text.alignment = TextAlignment.Center;
        text.text = "";
        go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
        return text;
    }

    /// <summary>
    /// The big screen: an incoming transmission is decoded (progress bar), then the results type
    /// out and MISSION SUCCESS flashes.
    /// </summary>
    private void UpdateWallScreen()
    {
        if (screenTitle == null) return;
        float t = shotTime;
        bool on = t > 0.25f; // screen flickers on as the shot opens
        bool received = t >= ReceivedAt;
        Color cyan = new Color(0.55f, 0.9f, 1f), green = new Color(0.45f, 1f, 0.55f), white = new Color(0.9f, 0.95f, 1f);
        string missionLine = $"RESILLIANCE  ·  {(mission == null ? "" : mission.MissionTitle.ToUpperInvariant())}";

        if (!on)
        {
            screenTitle.text = screenMission.text = screenSummary.text = screenStatus.text = "";
            barBack.gameObject.SetActive(false);
            barFill.gameObject.SetActive(false);
            return;
        }
        if (!received)
        {
            float progress = Mathf.Clamp01((t - 0.4f) / (ReceivedAt - 0.6f));
            bool blink = Mathf.Repeat(t, 0.6f) < 0.42f;
            screenTitle.text = blink ? "INCOMING TRANSMISSION" : "";
            screenTitle.color = cyan;
            screenMission.text = "SOURCE: MARS RELAY ORBITER";
            screenMission.color = white;
            screenSummary.text = $"DECODING TELEMETRY   {progress * 100f:0}%";
            screenSummary.color = white;
            screenStatus.text = "";
            barBack.gameObject.SetActive(true);
            barFill.gameObject.SetActive(true);
            barFill.localScale = new Vector3(Mathf.Max(0.01f, 5f * progress), 0.16f, 0.005f);
            barFill.localPosition = new Vector3(-2.5f + 2.5f * progress, -0.6f, 0f);
            return;
        }

        float since = t - ReceivedAt;
        barBack.gameObject.SetActive(false);
        barFill.gameObject.SetActive(false);
        if (holding)
        {
            // Mission results, on the screen itself.
            screenTitle.text = "MISSION COMPLETE";
            screenTitle.color = green;
            screenMission.text = mission == null ? "" : mission.MissionTitle.ToUpperInvariant();
            screenMission.color = white;
            screenSummary.text = mission == null ? "" :
                $"{mission.ScansCompleted}/{mission.RequiredScans} SCIENCE SITES  ·  {mission.SamplesCollected}/{mission.RequiredSamples} ROCK SAMPLES";
            screenSummary.color = white;
            screenStatus.text = "WELL DONE, RESILLIANCE";
            screenStatus.color = cyan;
            return;
        }
        screenTitle.text = "SCIENCE DATA RECEIVED";
        screenTitle.color = green;
        screenMission.text = TypeOut(missionLine, since, 0.1f);
        screenMission.color = white;
        screenSummary.text = TypeOut(ScienceSummary().ToUpperInvariant(), since, 0.7f);
        screenSummary.color = white;
        screenStatus.text = since > 1.4f && Mathf.Repeat(since, 0.8f) < 0.55f ? "MISSION SUCCESS" : "";
        screenStatus.color = green;
    }

    private static string TypeOut(string text, float time, float startAt)
    {
        int count = Mathf.Clamp(Mathf.FloorToInt((time - startAt) * 40f), 0, text.Length);
        return text.Substring(0, count);
    }

    private static void Fill(Rect r, Color c)
    {
        GUI.color = c;
        GUI.DrawTexture(r, white);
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
        if (captionStyle != null) return;
        captionStyle = new GUIStyle(GUI.skin.label) { fontSize = 22, fontStyle = FontStyle.Bold };
        captionStyle.normal.textColor = new Color(0.75f, 0.95f, 1f);
        subStyle = new GUIStyle(GUI.skin.label) { fontSize = 15 };
        subStyle.normal.textColor = Color.white;
        screenTitleStyle = new GUIStyle(GUI.skin.label) { fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        screenTitleStyle.normal.textColor = Color.white;
        screenTextStyle = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.MiddleCenter };
        screenTextStyle.normal.textColor = new Color(0.85f, 0.95f, 1f);
        skipStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, alignment = TextAnchor.MiddleRight };
        skipStyle.normal.textColor = new Color(1f, 1f, 1f, 0.6f);
    }

    // ---- Sets ----------------------------------------------------------------------------

    private void EnsureSets()
    {
        if (spaceSet != null) return;
        packetMaterial = Glow("Data Packet", new Color(0.45f, 0.95f, 1f), 6f);
        marsStream = new PacketStream("Uplink Packets", packetMaterial, 40);
        orbitInStream = new PacketStream("Orbiter Inbound Packets", packetMaterial, 40);
        orbitOutStream = new PacketStream("Orbiter Relay Packets", packetMaterial, 40);
        earthStream = new PacketStream("Earth Packets", packetMaterial, 40);
        for (int i = 0; i < rings.Length; i++)
        {
            rings[i] = CommsRangeMonitor.CreateLine("Uplink Ring " + i, 33);
            rings[i].widthMultiplier = 0.035f;
        }
        BuildSpaceSet();
        BuildControlRoom();
        spaceSet.gameObject.SetActive(false);
        roomSet.gameObject.SetActive(false);
    }

    private void BuildSpaceSet()
    {
        spaceSet = new GameObject("Uplink Space Set (cutscene)").transform;
        spaceSet.position = SpaceOrigin;

        orbiter = CommsRangeMonitor.BuildOrbiter("Relay Orbiter (uplink)", rover.Palette, out orbiterDish, out orbiterBlinker);
        orbiter.SetParent(spaceSet, true);
        orbiter.position = SpaceOrigin;
        orbiter.rotation = orbiterBase;
        // Turned so the dish (its down axis) faces Earth.
        orbiterToEarth = Quaternion.FromToRotation(orbiterBase * Vector3.down, EarthDirection) * orbiterBase;

        // Mars below, filling the lower half of the frame.
        Sphere("Mars", SpaceOrigin + Vector3.down * 680f, 650f, PlanetMaterial("Mars Globe", MarsTexture(), 0.05f));
        earth = Sphere("Earth", SpaceOrigin + EarthDirection * EarthDistance, EarthRadius, PlanetMaterial("Earth Globe", EarthTexture(), 0.35f)).transform;
        BuildThrusters();

        // Star field on a big sphere around the set.
        var stars = new Mesh { name = "Stars", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        var verts = new List<Vector3>();
        var tris = new List<int>();
        var rng = new System.Random(7);
        for (int i = 0; i < 900; i++)
        {
            Vector3 d = new Vector3((float)rng.NextDouble() * 2f - 1f, (float)rng.NextDouble() * 2f - 1f, (float)rng.NextDouble() * 2f - 1f);
            if (d.sqrMagnitude < 0.01f || d.sqrMagnitude > 1f) continue;
            d.Normalize();
            Vector3 centre = d * 3200f;
            float size = 2.5f + (float)rng.NextDouble() * 4.5f;
            Vector3 u = Vector3.Cross(d, Mathf.Abs(d.y) < 0.9f ? Vector3.up : Vector3.right).normalized * size;
            Vector3 v = Vector3.Cross(d, u).normalized * size;
            int b = verts.Count;
            verts.Add(centre - u - v); verts.Add(centre - u + v); verts.Add(centre + u + v); verts.Add(centre + u - v);
            tris.Add(b); tris.Add(b + 1); tris.Add(b + 2); tris.Add(b); tris.Add(b + 2); tris.Add(b + 3);
            tris.Add(b); tris.Add(b + 2); tris.Add(b + 1); tris.Add(b); tris.Add(b + 3); tris.Add(b + 2);
        }
        stars.SetVertices(verts);
        stars.SetTriangles(tris, 0);
        stars.RecalculateBounds();
        var starObject = new GameObject("Star Field");
        starObject.transform.SetParent(spaceSet, false);
        starObject.AddComponent<MeshFilter>().sharedMesh = stars;
        var starRenderer = starObject.AddComponent<MeshRenderer>();
        starRenderer.sharedMaterial = Unlit("Stars", Color.white);
        starRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    private void BuildControlRoom()
    {
        roomSet = new GameObject("Mission Control Set (cutscene)").transform;
        roomSet.position = RoomOrigin;
        Material wall = RoverLook.MakeMaterial("Control Room Wall", new Color(0.16f, 0.18f, 0.22f), 0f, 0.2f);
        Material floor = RoverLook.MakeMaterial("Control Room Carpet", new Color(0.1f, 0.11f, 0.14f), 0f, 0.05f);
        Material desk = RoverLook.MakeMaterial("Console Desk", new Color(0.22f, 0.23f, 0.26f), 0.3f, 0.45f);
        Material bezel = RoverLook.MakeMaterial("Monitor Bezel", new Color(0.04f, 0.04f, 0.05f), 0.2f, 0.5f);
        Material shirt = RoverLook.MakeMaterial("Team Shirt", new Color(0.18f, 0.32f, 0.6f), 0f, 0.3f);
        Material polo = RoverLook.MakeMaterial("Team Polo", new Color(0.65f, 0.65f, 0.7f), 0f, 0.3f);
        Material skin = RoverLook.MakeMaterial("Skin", new Color(0.72f, 0.52f, 0.4f), 0f, 0.35f);
        Material skinDark = RoverLook.MakeMaterial("Skin Dark", new Color(0.42f, 0.28f, 0.2f), 0f, 0.35f);
        Material[] screens =
        {
            Glow("Console Screen Blue", new Color(0.2f, 0.5f, 1f), 1.6f),
            Glow("Console Screen Green", new Color(0.2f, 0.9f, 0.45f), 1.4f),
            Glow("Console Screen Amber", new Color(1f, 0.6f, 0.15f), 1.4f),
        };

        // Shell: 18 m wide, 16 m deep, 5.5 m high. The big screen is on the far (+z) wall.
        Block("Floor", new Vector3(0f, -0.1f, 0f), new Vector3(18f, 0.2f, 16f), floor);
        Block("Ceiling", new Vector3(0f, 5.6f, 0f), new Vector3(18f, 0.2f, 16f), wall);
        Block("Front Wall", new Vector3(0f, 2.75f, 8.1f), new Vector3(18f, 5.5f, 0.2f), wall);
        Block("Back Wall", new Vector3(0f, 2.75f, -8.1f), new Vector3(18f, 5.5f, 0.2f), wall);
        Block("Left Wall", new Vector3(-9.1f, 2.75f, 0f), new Vector3(0.2f, 5.5f, 16f), wall);
        Block("Right Wall", new Vector3(9.1f, 2.75f, 0f), new Vector3(0.2f, 5.5f, 16f), wall);

        // Big wall screen with a Mars image on it, plus two side screens.
        Block("Main Screen Frame", new Vector3(0f, 2.9f, 7.95f), new Vector3(9.4f, 4.2f, 0.1f), bezel);
        GameObject main = Block("Main Screen", new Vector3(0f, 2.9f, 7.88f), new Vector3(9f, 3.8f, 0.02f),
            GlowTexture("Main Screen", ScreenTexture(), 1.3f));
        wallScreen = main.transform;
        BuildWallScreenContent();
        Block("Side Screen L", new Vector3(-6.6f, 3.2f, 7.9f), new Vector3(3f, 2f, 0.05f), screens[0]);
        Block("Side Screen R", new Vector3(6.6f, 3.2f, 7.9f), new Vector3(3f, 2f, 0.05f), screens[1]);

        // Three tiered rows of consoles, each with a person in front of it.
        var rng = new System.Random(11);
        for (int row = 0; row < 3; row++)
        {
            float z = 3.2f - row * 3.3f;
            float riser = row * 0.35f;
            if (row > 0) Block("Riser " + row, new Vector3(0f, riser * 0.5f, z - 0.6f), new Vector3(16f, riser, 3.2f), floor);
            for (int seat = 0; seat < 5; seat++)
            {
                float x = -6f + seat * 3f;
                Block("Desk", new Vector3(x, riser + 0.38f, z), new Vector3(2.4f, 0.76f, 0.9f), desk);
                for (int m = -1; m <= 1; m += 2)
                {
                    Block("Monitor", new Vector3(x + m * 0.5f, riser + 1.05f, z + 0.25f), new Vector3(0.8f, 0.52f, 0.05f), bezel);
                    Block("Monitor Screen", new Vector3(x + m * 0.5f, riser + 1.05f, z + 0.22f), new Vector3(0.74f, 0.46f, 0.01f),
                        screens[rng.Next(screens.Length)]);
                }
                Person(new Vector3(x + (float)(rng.NextDouble() - 0.5) * 0.6f, riser, z - 0.85f),
                    rng.Next(2) == 0 ? shirt : polo, rng.Next(2) == 0 ? skin : skinDark);
            }
        }

        // Ceiling light strips and room lights.
        Material strip = Glow("Ceiling Light", new Color(1f, 0.95f, 0.85f), 2.5f);
        for (int i = -1; i <= 1; i++) Block("Light Strip", new Vector3(i * 5f, 5.48f, 0f), new Vector3(0.3f, 0.04f, 12f), strip);
        RoomLight(new Vector3(0f, 4.6f, 4f), new Color(0.55f, 0.75f, 1f), 14f, 3f);
        RoomLight(new Vector3(-5f, 4.8f, -2f), new Color(1f, 0.92f, 0.8f), 12f, 2.2f);
        RoomLight(new Vector3(5f, 4.8f, -2f), new Color(1f, 0.92f, 0.8f), 12f, 2.2f);
        RoomLight(new Vector3(0f, 4.8f, -6f), new Color(1f, 0.92f, 0.8f), 12f, 1.8f);
    }

    private void Person(Vector3 local, Material clothes, Material skin)
    {
        // A simple standing figure facing the big screen (+z): legs, torso, head, two arms on shoulder pivots.
        var person = new GameObject("Team Member").transform;
        person.SetParent(roomSet, false);
        person.localPosition = local;
        var root = new GameObject("Figure").transform; // bobs up and down when cheering
        root.SetParent(person, false);
        crew.Add(root);

        Material trousers = RoverLook.MakeMaterial("Trousers", new Color(0.12f, 0.12f, 0.15f), 0f, 0.3f);
        Primitive(PrimitiveType.Cube, root, new Vector3(-0.1f, 0.42f, 0f), new Vector3(0.14f, 0.84f, 0.16f), trousers);
        Primitive(PrimitiveType.Cube, root, new Vector3(0.1f, 0.42f, 0f), new Vector3(0.14f, 0.84f, 0.16f), trousers);
        Primitive(PrimitiveType.Capsule, root, new Vector3(0f, 1.18f, 0f), new Vector3(0.42f, 0.36f, 0.26f), clothes);
        Primitive(PrimitiveType.Sphere, root, new Vector3(0f, 1.66f, 0f), new Vector3(0.22f, 0.25f, 0.23f), skin);
        for (int s = -1; s <= 1; s += 2)
        {
            var pivot = new GameObject("Shoulder").transform;
            pivot.SetParent(root, false);
            pivot.localPosition = new Vector3(s * 0.25f, 1.42f, 0f);
            pivot.localRotation = Quaternion.Euler(0f, 0f, s * 8f);
            Primitive(PrimitiveType.Cube, pivot, new Vector3(0f, -0.3f, 0f), new Vector3(0.1f, 0.6f, 0.11f), clothes);
            Primitive(PrimitiveType.Sphere, pivot, new Vector3(0f, -0.64f, 0f), Vector3.one * 0.1f, skin);
            crewArms.Add(pivot);
        }
    }

    private void RoomLight(Vector3 local, Color colour, float range, float intensity)
    {
        var go = new GameObject("Room Light");
        go.transform.SetParent(roomSet, false);
        go.transform.localPosition = local;
        Light light = go.AddComponent<Light>();
        light.type = LightType.Point;
        light.color = colour;
        light.range = range;
        light.intensity = intensity;
        light.shadows = LightShadows.None;
    }

    private GameObject Block(string name, Vector3 local, Vector3 size, Material material) =>
        Primitive(PrimitiveType.Cube, roomSet, local, size, material, name);

    private static GameObject Primitive(PrimitiveType type, Transform parent, Vector3 local, Vector3 size, Material material, string name = null)
    {
        GameObject go = GameObject.CreatePrimitive(type);
        UnityEngine.Object.Destroy(go.GetComponent<Collider>());
        if (name != null) go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = local;
        go.transform.localScale = size;
        go.GetComponent<MeshRenderer>().sharedMaterial = material;
        return go;
    }

    private static Mesh planetMesh;

    private GameObject Sphere(string name, Vector3 position, float radius, Material material)
    {
        // Unity's built-in sphere is too coarse at planet size; use a fine UV sphere instead.
        if (planetMesh == null) planetMesh = UvSphere(160, 80);
        var go = new GameObject(name);
        go.transform.SetParent(spaceSet, true);
        go.transform.position = position;
        go.transform.localScale = Vector3.one * radius;
        go.AddComponent<MeshFilter>().sharedMesh = planetMesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = material;
        return go;
    }

    /// <summary>A unit-radius sphere with longitude/latitude UVs and smooth normals.</summary>
    internal static Mesh UvSphere(int segments, int rings)
    {
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        for (int r = 0; r <= rings; r++)
        {
            float v = r / (float)rings;
            float lat = (v - 0.5f) * Mathf.PI;
            for (int s = 0; s <= segments; s++)
            {
                float u = s / (float)segments;
                float lon = u * Mathf.PI * 2f;
                verts.Add(new Vector3(Mathf.Cos(lat) * Mathf.Cos(lon), Mathf.Sin(lat), Mathf.Cos(lat) * Mathf.Sin(lon)));
                uvs.Add(new Vector2(u, v));
            }
        }
        int row = segments + 1;
        for (int r = 0; r < rings; r++)
            for (int s = 0; s < segments; s++)
            {
                int a = r * row + s, b = a + row;
                tris.Add(a); tris.Add(b); tris.Add(a + 1);
                tris.Add(a + 1); tris.Add(b); tris.Add(b + 1);
            }
        var mesh = new Mesh { name = "Planet Sphere", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(verts);
        mesh.SetUVs(0, uvs);
        mesh.SetTriangles(tris, 0);
        mesh.SetNormals(verts); // unit sphere: the normal is the position
        mesh.RecalculateTangents();
        mesh.RecalculateBounds();
        return mesh;
    }

    // ---- Materials and textures ----------------------------------------------------------

    internal static Material Glow(string name, Color colour, float strength)
    {
        Material m = RoverLook.MakeMaterial(name, colour * 0.2f, 0f, 0.6f);
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", colour * strength);
        m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
        return m;
    }

    private static Material GlowTexture(string name, Texture2D texture, float strength)
    {
        Material m = RoverLook.MakeMaterial(name, Color.black, 0f, 0.6f);
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", Color.white * strength);
        if (m.HasProperty("_EmissionMap")) m.SetTexture("_EmissionMap", texture);
        return m;
    }

    internal static Material Unlit(string name, Color colour)
    {
        Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
        if (shader == null) return Glow(name, colour, 3f);
        var m = new Material(shader) { name = name };
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", colour);
        return m;
    }

    internal static Material PlanetMaterial(string name, Texture2D texture, float glow)
    {
        Material m = RoverLook.MakeMaterial(name, Color.white, 0f, 0.15f);
        if (m.HasProperty("_BaseMap")) m.SetTexture("_BaseMap", texture);
        m.mainTexture = texture;
        if (glow > 0f)
        {
            // A little self-light so the night side still reads against black space.
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", Color.white * glow);
            if (m.HasProperty("_EmissionMap")) m.SetTexture("_EmissionMap", texture);
        }
        return m;
    }

    internal static Texture2D MarsTexture()
    {
        const int w = 512, h = 256;
        var t = new Texture2D(w, h, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, name = "Mars Globe" };
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = x / (float)w, v = y / (float)h;
                float n = Fbm(u * 8f, v * 4f, 3);
                Color c = Color.Lerp(new Color(0.62f, 0.3f, 0.16f), new Color(0.8f, 0.5f, 0.3f), n);
                if (Fbm(u * 5f + 11f, v * 3f, 2) > 0.62f) c *= 0.7f;                                    // dark plains
                if (v > 0.92f || v < 0.06f) c = Color.Lerp(c, new Color(0.95f, 0.92f, 0.9f), 0.85f);    // polar caps
                t.SetPixel(x, y, c);
            }
        t.Apply();
        return t;
    }

    private static Texture2D EarthTexture()
    {
        const int w = 512, h = 256;
        var t = new Texture2D(w, h, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Repeat, name = "Earth Globe" };
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float u = x / (float)w, v = y / (float)h;
                float land = Fbm(u * 6f, v * 3f, 4);
                Color c = land > 0.56f
                    ? Color.Lerp(new Color(0.2f, 0.45f, 0.18f), new Color(0.55f, 0.48f, 0.3f), Fbm(u * 12f, v * 6f, 2))
                    : Color.Lerp(new Color(0.03f, 0.12f, 0.4f), new Color(0.08f, 0.3f, 0.6f), land);
                float cloud = Fbm(u * 10f + 5f, v * 5f + 3f, 3);
                if (cloud > 0.6f) c = Color.Lerp(c, Color.white, (cloud - 0.6f) * 3f);
                if (v > 0.9f || v < 0.08f) c = Color.Lerp(c, Color.white, 0.9f);
                t.SetPixel(x, y, c);
            }
        t.Apply();
        return t;
    }

    /// <summary>The control room's big screen background: dark panel, an orange Mars disc and data bars.</summary>
    private static Texture2D ScreenTexture()
    {
        const int w = 256, h = 108;
        var t = new Texture2D(w, h, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Main Screen" };
        var rng = new System.Random(3);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                Color c = new Color(0.02f, 0.05f, 0.12f);
                if (y % 12 == 0 || x % 16 == 0) c += new Color(0.02f, 0.05f, 0.08f);          // grid
                float d = Vector2.Distance(new Vector2(x, y), new Vector2(28f, 54f));
                if (d < 20f) c = Color.Lerp(new Color(0.85f, 0.4f, 0.15f), new Color(0.5f, 0.2f, 0.08f), d / 20f); // Mars
                if (x > 210 && y < 90 && y > 14 && (y / 6) % 2 == 0 && x < 210 + ((y * 37) % 40)) c = new Color(0.2f, 0.8f, 0.5f);
                t.SetPixel(x, y, c);
            }
        t.Apply();
        return t;
    }

    private static float Fbm(float x, float y, int octaves)
    {
        float sum = 0f, amp = 0.5f, f = 1f;
        for (int i = 0; i < octaves; i++)
        {
            sum += Mathf.PerlinNoise(x * f + 31.7f * i, y * f + 17.3f * i) * amp;
            amp *= 0.5f; f *= 2f;
        }
        return sum / (1f - Mathf.Pow(0.5f, octaves));
    }

    // ---- Orbiter attitude thrusters -------------------------------------------------------

    private sealed class Jet
    {
        public Transform Plume;
        public Vector3 LocalPosition, LocalDirection;
    }

    private readonly List<Jet> jets = new List<Jet>();

    /// <summary>
    /// Small cold-gas thruster clusters on the eight corners of the orbiter's bus, each with
    /// three nozzles pointing outwards along the bus axes. The plumes are hidden until they fire.
    /// </summary>
    private void BuildThrusters()
    {
        Material nozzle = rover.Palette[RoverLook.Dark];
        Material gas = Glow("Thruster Plume", new Color(0.8f, 0.88f, 1f), 3.5f);
        for (int sx = -1; sx <= 1; sx += 2)
            for (int sy = -1; sy <= 1; sy += 2)
                for (int sz = -1; sz <= 1; sz += 2)
                {
                    Vector3 corner = new Vector3(sx * 0.6f, sy * 0.62f, sz * 0.6f);
                    Primitive(PrimitiveType.Cube, orbiter, corner, Vector3.one * 0.13f, nozzle, "Thruster Block");
                    foreach (Vector3 axis in new[] { Vector3.right * sx, Vector3.up * sy, Vector3.forward * sz })
                    {
                        Primitive(PrimitiveType.Cylinder, orbiter, corner + axis * 0.09f, new Vector3(0.05f, 0.03f, 0.05f), nozzle, "Nozzle")
                            .transform.localRotation = Quaternion.FromToRotation(Vector3.up, axis);
                        var pivot = new GameObject("Plume").transform;
                        pivot.SetParent(orbiter, false);
                        pivot.localPosition = corner + axis * 0.12f;
                        pivot.localRotation = Quaternion.LookRotation(axis, Mathf.Abs(axis.y) > 0.5f ? Vector3.forward : Vector3.up);
                        GameObject cone = Primitive(PrimitiveType.Cube, pivot, new Vector3(0f, 0f, 0.5f), new Vector3(0.07f, 0.07f, 1f), gas, "Gas");
                        cone.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        pivot.gameObject.SetActive(false);
                        jets.Add(new Jet { Plume = pivot, LocalPosition = corner, LocalDirection = axis });
                    }
                }
    }

    /// <summary>
    /// Fires the jets that twist the orbiter round towards Earth, then the opposite set to stop
    /// the turn, with a hiss of gas for each burn.
    /// </summary>
    private void UpdateThrusters()
    {
        float turnStart = ReceiveEnd + 0.2f;
        bool spinBurn = shotTime >= turnStart - 0.05f && shotTime < turnStart + 0.4f;
        bool brakeBurn = shotTime >= TurnEnd - 0.45f && shotTime < TurnEnd;
        if (spinBurn && !spinBurnPlayed) { spinBurnPlayed = true; RoverAudio.Play(Sfx.Thruster, 0.7f); }
        if (brakeBurn && !brakeBurnPlayed) { brakeBurnPlayed = true; RoverAudio.Play(Sfx.Thruster, 0.6f, 0.9f); }

        // The axis the orbiter turns about; the braking burn pushes the other way.
        Vector3 axis = Vector3.Cross(orbiterBase * Vector3.down, EarthDirection).normalized;
        if (brakeBurn) axis = -axis;
        bool firing = spinBurn || brakeBurn;
        Vector3 centre = orbiter.position;
        foreach (Jet jet in jets)
        {
            bool on = false;
            if (firing)
            {
                // Exhaust goes out along the nozzle, so the push is the other way; keep jets whose push turns us the right way.
                Vector3 r = orbiter.TransformPoint(jet.LocalPosition) - centre;
                Vector3 push = -orbiter.TransformDirection(jet.LocalDirection);
                Vector3 torque = Vector3.Cross(r, push);
                on = torque.sqrMagnitude > 1e-4f && Vector3.Dot(torque.normalized, axis) > 0.45f;
            }
            jet.Plume.gameObject.SetActive(on);
            if (on) jet.Plume.localScale = new Vector3(1f, 1f, 0.35f + UnityEngine.Random.value * 0.3f);
        }
    }

    // ---- Packet streams ------------------------------------------------------------------

    /// <summary>Glowing data packets flying from one point to another, plus a faint beam between them.</summary>
    private sealed class PacketStream
    {
        private readonly List<Transform> packets = new List<Transform>();
        private readonly List<float> progress = new List<float>();
        private readonly LineRenderer beam;
        private Vector3 from, to;
        private float speed, interval, size, spawnTimer;
        public bool Active;

        public PacketStream(string name, Material material, int count)
        {
            var root = new GameObject(name).transform;
            for (int i = 0; i < count; i++)
            {
                GameObject p = GameObject.CreatePrimitive(PrimitiveType.Cube);
                UnityEngine.Object.Destroy(p.GetComponent<Collider>());
                p.transform.SetParent(root, false);
                p.GetComponent<MeshRenderer>().sharedMaterial = material;
                p.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                p.SetActive(false);
                packets.Add(p.transform);
                progress.Add(-1f);
            }
            beam = CommsRangeMonitor.CreateLine(name + " Beam", 2);
            beam.widthMultiplier = 0.05f;
        }

        public void Configure(Vector3 start, Vector3 end, float packetSpeed, float spawnEvery, float packetSize)
        {
            from = start; to = end; speed = packetSpeed; interval = spawnEvery; size = packetSize;
            beam.widthMultiplier = packetSize * 0.25f;
            Clear();
            Active = true;
        }

        public void SetEnds(Vector3 start, Vector3 end) { from = start; to = end; }

        public void Update(float dt)
        {
            if (packets.Count == 0) return;
            float length = Mathf.Max(0.01f, Vector3.Distance(from, to));
            if (Active)
            {
                spawnTimer -= dt;
                if (spawnTimer <= 0f)
                {
                    spawnTimer = interval;
                    int free = progress.FindIndex(p => p < 0f);
                    if (free >= 0) { progress[free] = 0f; packets[free].gameObject.SetActive(true); }
                }
            }
            bool any = false;
            if ((to - from).sqrMagnitude < 1e-4f) return;
            Quaternion facing = Quaternion.LookRotation(to - from, Vector3.up);
            for (int i = 0; i < packets.Count; i++)
            {
                if (progress[i] < 0f) continue;
                progress[i] += speed * dt / length;
                if (progress[i] >= 1f) { progress[i] = -1f; packets[i].gameObject.SetActive(false); continue; }
                any = true;
                Transform p = packets[i];
                p.SetPositionAndRotation(Vector3.Lerp(from, to, progress[i]), facing);
                // Packets are stretched dashes that swell slightly mid-flight.
                float swell = 0.8f + 0.4f * Mathf.Sin(progress[i] * Mathf.PI);
                p.localScale = new Vector3(size, size, size * 4f) * swell;
            }
            beam.enabled = Active || any;
            if (beam.enabled)
            {
                beam.SetPosition(0, from);
                beam.SetPosition(1, to);
                Color c = new Color(0.45f, 0.95f, 1f, 0.22f);
                beam.startColor = beam.endColor = c;
            }
        }

        public void Clear()
        {
            for (int i = 0; i < packets.Count; i++) { progress[i] = -1f; packets[i].gameObject.SetActive(false); }
            beam.enabled = false;
            spawnTimer = 0f;
        }
    }
}
