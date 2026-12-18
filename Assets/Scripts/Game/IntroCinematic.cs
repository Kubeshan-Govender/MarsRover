using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The opening cinematic: entry, descent and landing in the style of the real Mars rovers.
/// Cruise-stage separation above Mars, a fiery atmospheric entry, the supersonic parachute and
/// heat-shield drop, powered descent, and the sky crane lowering the rover on its bridles to
/// the landing site, cutting the cables and flying away. The real rover is lowered onto its
/// start position, so the cinematic hands over to the game seamlessly.
///
/// Runs on unscaled time with the game paused; every pose is a function of the timeline, so
/// frame drops and skipping are safe. Props are built in code when it plays and destroyed after.
/// </summary>
[RequireComponent(typeof(RoverController))]
public sealed class IntroCinematic : MonoBehaviour
{
    // Timeline (seconds).
    private const float EntryStart = 7f, ChuteStart = 14f, ChuteDeploy = 14.25f, ShieldDrop = 16.5f;
    private const float PoweredStart = 21f, CraneStart = 28f, Touchdown = 35f, CableCut = 35.8f;
    private const float LandedStart = 38f, FadeStart = 42.6f, TotalTime = 44f;
    private const float CruiseSeparation = 4f;
    private const float CableLength = 7.5f, StowedCable = 1.75f, ChuteLines = 16f;

    private static readonly Vector3 SpaceOrigin = new Vector3(0f, 3000f, 9000f);
    private static readonly Vector3 ApproachDirection = new Vector3(0f, -1f, 0.45f).normalized;

    private RoverController rover;
    private RoverCameraController cameraRig;
    private Camera cam;
    private Action onFinished;

    private bool playing;
    private float time;
    private float skipAt = -1f;
    private int cueIndex;
    private float nextThrusterSound;

    // Where the rover lands (its start position).
    private Vector3 ground;
    private Quaternion groundRotation, yawOnly;

    // Saved render state, restored afterwards.
    private bool savedFog;
    private CameraClearFlags savedClear;
    private Color savedBackground, savedAmbientSky, savedAmbientEquator, savedAmbientGround;
    private float savedFar, savedFov;
    private bool inSpace;

    // Props.
    private Transform root, spaceSet, heatShield, backshell, cruiseStage, chute, descentStage, plasma, plasmaCore;
    private Material heatShieldMaterial, plasmaMaterial, plasmaCoreMaterial;
    private readonly List<Transform> flames = new List<Transform>();
    private readonly List<Vector3> thrusterPoints = new List<Vector3>(); // descent-stage local
    private LineRenderer[] chuteLines, bridles;
    private Vector3[] chuteRim;
    private Puffs dust, embers;
    private Vector3 stageAtCut;
    private float groundY;

    public bool Playing => playing;

    private struct Cue
    {
        public float Time; public Sfx Sound; public float Volume, Pitch;
        public Cue(float t, Sfx s, float v, float p) { Time = t; Sound = s; Volume = v; Pitch = p; }
    }

    private static readonly Cue[] Cues =
    {
        new Cue(0.3f, Sfx.CameraStatic, 0.25f, 1f),
        new Cue(EntryStart, Sfx.Whoosh, 0.8f, 0.6f),
        new Cue(10f, Sfx.Whoosh, 0.8f, 0.5f),
        new Cue(12.8f, Sfx.Whoosh, 0.6f, 0.5f),
        new Cue(ChuteStart, Sfx.Land, 0.9f, 0.7f),
        new Cue(Touchdown, Sfx.Land, 1f, 1f),
        new Cue(Touchdown + 0.25f, Sfx.Found, 0.6f, 1f),
        new Cue(LandedStart + 1.2f, Sfx.MissionStart, 0.7f, 1f),
    };

    // Every time a part comes off the spacecraft: cruise stage, heat shield, backshell, bridles.
    private static readonly float[] Separations = { CruiseSeparation, ShieldDrop, PoweredStart, CableCut };

    // Recorded sounds in Assets/Resources/Audio. A missing file falls back to a synthesised one.
    private const string SeparationClipPath = "Audio/separation", EngineClipPath = "Audio/rocket_engine";
    private AudioClip separationClip, engineClip;
    private AudioSource effectSource, engineSource;
    private int separationIndex;

    private void Awake() => rover = GetComponent<RoverController>();

    private void EnsureAudio()
    {
        if (separationClip == null) separationClip = Resources.Load<AudioClip>(SeparationClipPath);
        if (engineClip == null) engineClip = Resources.Load<AudioClip>(EngineClipPath);
        if (effectSource == null) effectSource = NewSource("Intro Effects", false);
        if (engineSource == null) engineSource = NewSource("Intro Descent Engines", true);
    }

    private AudioSource NewSource(string name, bool loop)
    {
        var go = new GameObject(name);
        go.transform.SetParent(transform, false);
        AudioSource source = go.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.loop = loop;
        source.spatialBlend = 0f;
        source.ignoreListenerPause = true;
        return source;
    }

    private void PlaySeparation()
    {
        if (separationClip != null) effectSource.PlayOneShot(separationClip, 0.9f);
        else RoverAudio.Play(Sfx.ArmStop, 0.7f, 0.7f);
    }

    /// <summary>Descent-engine loudness: ignition, throttled back for the sky crane, full power to fly away, then fading into the distance.</summary>
    private float EngineVolume(float t)
    {
        float ignite = PoweredStart + 0.5f;
        if (t < ignite) return 0f;
        float v = Mathf.Lerp(0f, 0.75f, (t - ignite) / 0.6f);
        if (t > CraneStart) v = Mathf.Lerp(0.75f, 0.55f, (t - CraneStart) / 1.5f);
        if (t > CableCut) v = Mathf.Lerp(0.55f, 0.95f, (t - CableCut) / 0.5f) * (1f - Smooth((t - CableCut - 0.6f) / 3.5f));
        float skipFade = skipAt >= 0f ? 1f - Mathf.Clamp01((t - skipAt) / 0.4f) : 1f;
        return Mathf.Clamp01(v) * skipFade;
    }

    private void UpdateEngineSound(float t)
    {
        float volume = EngineVolume(t);
        if (engineClip == null)
        {
            // No recording: retrigger the synthesised thruster while the engines burn.
            if (volume > 0.05f && t >= nextThrusterSound)
            {
                RoverAudio.Play(Sfx.Thruster, volume, UnityEngine.Random.Range(0.62f, 0.78f));
                nextThrusterSound = t + 0.55f;
            }
            return;
        }
        if (volume > 0.001f && !engineSource.isPlaying)
        {
            engineSource.clip = engineClip;
            engineSource.time = 0f;
            engineSource.Play();
        }
        engineSource.volume = volume;
        // A touch lower while throttled back on the crane, rising as it powers away.
        engineSource.pitch = t > CableCut ? 1.05f : t > CraneStart ? 0.94f : 1f;
        if (volume <= 0.001f && engineSource.isPlaying && t > CableCut) engineSource.Stop();
    }

    /// <summary>Plays the landing, then calls <paramref name="finished"/>.</summary>
    public void Play(Action finished)
    {
        cameraRig = GetComponent<RoverCameraController>();
        cam = cameraRig != null && cameraRig.ViewCamera != null ? cameraRig.ViewCamera : Camera.main;
        if (cam == null || rover == null) { finished?.Invoke(); return; }
        onFinished = finished;
        playing = true;
        time = 0f;
        skipAt = -1f;
        cueIndex = 0;
        separationIndex = 0;
        nextThrusterSound = PoweredStart + 0.4f;
        EnsureAudio();
        Time.timeScale = 0f;

        ground = transform.position;
        groundRotation = transform.rotation;
        yawOnly = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
        groundY = GroundHeight(ground);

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
        inSpace = false;
        BuildProps();
        SetSpace(true);
    }

    private void Finish()
    {
        if (!playing) return;
        playing = false;
        if (engineSource != null) engineSource.Stop();
        SetSpace(false);
        cam.fieldOfView = savedFov;
        rover.ResetMechanicalAssembly(ground, groundRotation);
        rover.CinematicHold = false;
        if (cameraRig != null) cameraRig.CinematicOverride = false;
        if (root != null) Destroy(root.gameObject);
        root = null;
        flames.Clear();
        thrusterPoints.Clear();
        Action done = onFinished;
        onFinished = null;
        done?.Invoke();
    }

    private void OnDestroy()
    {
        if (root != null) Destroy(root.gameObject);
    }

    private void SetSpace(bool space)
    {
        if (space == inSpace) return;
        inSpace = space;
        if (space)
        {
            RenderSettings.fog = false;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = Color.black;
            cam.farClipPlane = 6000f;
            Color ambient = new Color(0.05f, 0.045f, 0.05f);
            RenderSettings.ambientSkyColor = RenderSettings.ambientEquatorColor = RenderSettings.ambientGroundColor = ambient;
        }
        else
        {
            RenderSettings.fog = savedFog;
            cam.clearFlags = savedClear;
            cam.backgroundColor = savedBackground;
            cam.farClipPlane = savedFar;
            RenderSettings.ambientSkyColor = savedAmbientSky;
            RenderSettings.ambientEquatorColor = savedAmbientEquator;
            RenderSettings.ambientGroundColor = savedAmbientGround;
        }
        if (spaceSet != null) spaceSet.gameObject.SetActive(space);
    }

    // ---- Timeline ------------------------------------------------------------------------

    private void LateUpdate()
    {
        if (!playing) return;
        float dt = Mathf.Min(Time.unscaledDeltaTime, 0.1f);
        time += dt;

        if (skipAt < 0f && time > 0.6f && SkipPressed()) skipAt = time;
        if (time >= TotalTime || (skipAt >= 0f && time - skipAt > 0.5f))
        {
            Finish();
            return;
        }

        while (cueIndex < Cues.Length && time >= Cues[cueIndex].Time)
        {
            Cue c = Cues[cueIndex++];
            if (skipAt < 0f) RoverAudio.Play(c.Sound, c.Volume, c.Pitch);
        }
        while (separationIndex < Separations.Length && time >= Separations[separationIndex])
        {
            separationIndex++;
            if (skipAt < 0f) PlaySeparation();
        }
        UpdateEngineSound(time);

        if (time < ChuteStart) UpdateSpace(time, dt);
        else UpdateMars(time, dt);
        dust.Update(dt, cam);
        embers.Update(dt, cam);
    }

    private static bool SkipPressed()
    {
        Keyboard k = Keyboard.current;
        Mouse m = Mouse.current;
        return (k != null && (k.spaceKey.wasPressedThisFrame || k.escapeKey.wasPressedThisFrame || k.enterKey.wasPressedThisFrame))
               || (m != null && m.leftButton.wasPressedThisFrame);
    }

    private static float Smooth(float x) => Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(x));

    /// <summary>Above Mars: cruise-stage separation, then the plunge into the atmosphere.</summary>
    private void UpdateSpace(float t, float dt)
    {
        SetSpace(true);
        Vector3 d = ApproachDirection;
        Quaternion capRot = Quaternion.FromToRotation(Vector3.down, d);
        bool entry = t >= EntryStart;
        float travel = entry ? 35f + (t - EntryStart) * 14f : t * 5f;
        Vector3 cap = SpaceOrigin + d * travel;

        heatShield.SetPositionAndRotation(cap, capRot);
        backshell.SetPositionAndRotation(cap, capRot);
        backshell.gameObject.SetActive(t < CraneStart + 4f); // long gone on the wind by then
        chute.gameObject.SetActive(false);
        descentStage.gameObject.SetActive(false);
        SetLines(chuteLines, false);
        SetLines(bridles, false);

        // Cruise stage: attached, then pushed off with a puff of its thrusters.
        cruiseStage.gameObject.SetActive(t < EntryStart);
        if (t < CruiseSeparation) cruiseStage.SetPositionAndRotation(cap, capRot);
        else
        {
            float tau = t - CruiseSeparation;
            cruiseStage.SetPositionAndRotation(cap + capRot * Vector3.up * (tau * 1.6f + 0.4f * tau * tau),
                capRot * Quaternion.Euler(tau * 6f, tau * 22f, tau * 4f));
            if (tau < 0.3f)
                for (int i = 0; i < 4; i++)
                {
                    Vector3 rim = capRot * (Quaternion.Euler(0f, i * 90f + tau * 400f, 0f) * new Vector3(2f, 3.3f, 0f));
                    embers.Emit(cap + rim, rim.normalized * UnityEngine.Random.Range(2f, 4f), 0.5f, 0.9f, new Color(1f, 1f, 1f, 0.7f));
                }
        }

        // Entry: the heat shield glows, a plasma sheath trails behind, embers stream off the rim.
        float heat = entry ? Mathf.Sin(Mathf.Clamp01((t - EntryStart) / (ChuteStart - EntryStart)) * Mathf.PI) : 0f;
        heat = Mathf.Pow(heat, 0.8f);
        heatShieldMaterial.SetColor("_EmissionColor", Color.Lerp(new Color(1f, 0.35f, 0.08f), new Color(1f, 0.85f, 0.6f), heat) * heat * 6f);
        float flicker = 0.85f + 0.15f * Mathf.PerlinNoise(t * 12f, 0.3f);
        plasma.gameObject.SetActive(heat > 0.02f);
        plasmaCore.gameObject.SetActive(heat > 0.02f);
        plasma.SetPositionAndRotation(cap + capRot * Vector3.down * 0.9f, capRot);
        plasma.localScale = new Vector3(1f, 0.6f + heat * flicker, 1f);
        plasmaCore.SetPositionAndRotation(cap + capRot * Vector3.down * 0.9f, capRot);
        plasmaCore.localScale = new Vector3(0.85f, 0.4f + 0.8f * heat * flicker, 0.85f);
        plasmaMaterial.color = new Color(1f, 0.45f, 0.15f, 0.32f * heat * flicker);
        plasmaCoreMaterial.color = new Color(1f, 0.85f, 0.55f, 0.55f * heat * flicker);
        int emit = Mathf.RoundToInt(heat * 160f * dt + UnityEngine.Random.value);
        for (int i = 0; i < emit; i++)
        {
            Vector3 rim = capRot * (Quaternion.Euler(0f, UnityEngine.Random.Range(0f, 360f), 0f) * new Vector3(2.6f, -0.2f, 0f));
            embers.Emit(cap + rim, capRot * Vector3.up * UnityEngine.Random.Range(18f, 32f) + UnityEngine.Random.insideUnitSphere * 2f,
                UnityEngine.Random.Range(0.25f, 0.6f), UnityEngine.Random.Range(0.3f, 0.7f),
                Color.Lerp(new Color(1f, 0.5f, 0.1f, 0.9f), new Color(1f, 0.9f, 0.6f, 0.9f), UnityEngine.Random.value));
        }

        // The sky warms from black to a deep ember glow by the end of entry.
        cam.backgroundColor = Color.Lerp(Color.black, new Color(0.32f, 0.15f, 0.07f), Smooth((t - 10f) / 4f));

        Vector3 camPos;
        Vector3 look;
        if (!entry)
        {
            camPos = SpaceOrigin + new Vector3(16f, 3f, -10f) + d * (t * 4.2f);
            look = cap + d * 1.5f;
            cam.fieldOfView = 45f;
        }
        else
        {
            camPos = cap + capRot * new Vector3(13f, 9f, 7f);
            look = cap + d * 4f;
            cam.fieldOfView = 55f;
            camPos += Shake(t, 0.25f * heat);
        }
        cam.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(look - camPos, Vector3.up));
    }

    // ---- Mars: parachute, powered descent, sky crane ----------------------------------------

    /// <summary>Capsule (and later backshell) height above the landing site.</summary>
    private static float CapsuleHeight(float t) =>
        t <= PoweredStart ? Mathf.Lerp(300f, 180f, (t - ChuteStart) / (PoweredStart - ChuteStart)) : 180f - 10f * (t - PoweredStart);

    /// <summary>Rover height above its landing spot.</summary>
    private static float RoverHeight(float t)
    {
        if (t <= PoweredStart) return CapsuleHeight(t);
        const float drop = 180f - 23.25f;
        if (t <= CraneStart)
        {
            float u = (t - PoweredStart) / (CraneStart - PoweredStart);
            return 180f - drop * (0.85f * (1f - (1f - u) * (1f - u)) + 0.15f * u);
        }
        if (t >= Touchdown) return 0f;
        {
            // Hermite from the powered-descent speed down to a gentle 0.75 m/s touchdown.
            float u = (t - CraneStart) / (Touchdown - CraneStart);
            float span = Touchdown - CraneStart;
            float m0 = -(drop * 0.15f / (CraneStart - PoweredStart)) * span, m1 = -0.75f * span;
            float u2 = u * u, u3 = u2 * u;
            return (2f * u3 - 3f * u2 + 1f) * 23.25f + (u3 - 2f * u2 + u) * m0 + (u3 - u2) * m1;
        }
    }

    private static float Cable(float t)
    {
        if (t < CraneStart) return StowedCable;
        if (t < Touchdown) return Mathf.Lerp(StowedCable, CableLength, Smooth((t - CraneStart) / 4f));
        return CableLength - 0.5f * Smooth((t - Touchdown) / (CableCut - Touchdown));
    }

    private Vector3 Drift(float t) => yawOnly * new Vector3(5f, 0f, -8f) * (1f - Smooth((t - ChuteStart) / (CraneStart - ChuteStart)));

    private Vector3 RoverPosition(float t) => ground + Vector3.up * RoverHeight(t) + Drift(t);

    private Quaternion Sway(float t, float amount) =>
        yawOnly * Quaternion.Euler(Mathf.Sin(t * 1.3f) * amount, Mathf.Sin(t * 0.45f) * amount * 0.6f, Mathf.Cos(t * 1.1f) * amount * 0.8f);

    private Vector3 StagePosition(float t)
    {
        if (t <= CableCut) return RoverPosition(t) + Vector3.up * Cable(t);
        float tau = t - CableCut;
        Vector3 away = (yawOnly * new Vector3(0.75f, 0.55f, 0.35f)).normalized;
        return stageAtCut + Vector3.up * (1.2f * tau) + away * (2.4f * tau * tau);
    }

    private void UpdateMars(float t, float dt)
    {
        SetSpace(false);
        cruiseStage.gameObject.SetActive(false);
        plasma.gameObject.SetActive(false);
        plasmaCore.gameObject.SetActive(false);
        float hR = RoverHeight(t);
        float landing = Mathf.Clamp01(hR / 23f);

        // Capsule: rover, descent stage and backshell together under the parachute.
        Quaternion capRot = Sway(t, t < PoweredStart ? 4f : 0f);
        Vector3 cap = ground + Vector3.up * CapsuleHeight(t) + Drift(Mathf.Min(t, PoweredStart));
        if (t > PoweredStart) cap += yawOnly * new Vector3(3f, 0f, 2f) * (t - PoweredStart); // drifting off on the wind

        // Rover: inside the capsule, then hanging on the bridles, then on the ground.
        Quaternion roverRot = t < PoweredStart ? capRot * Quaternion.Inverse(yawOnly) * groundRotation
            : Quaternion.Slerp(groundRotation, Sway(t, 2.5f) * Quaternion.Inverse(yawOnly) * groundRotation, landing);
        Vector3 roverPos = t < PoweredStart ? cap : RoverPosition(t);
        if (t >= Touchdown) { roverPos = ground; roverRot = groundRotation; }
        rover.ResetMechanicalAssembly(roverPos, roverRot);

        // Backshell and chute.
        backshell.SetPositionAndRotation(cap, capRot);
        backshell.gameObject.SetActive(t < CraneStart + 4f); // long gone on the wind by then
        chute.gameObject.SetActive(t >= ChuteDeploy && t < CraneStart + 4f);
        if (chute.gameObject.activeSelf)
        {
            float k = EaseOutBack(Mathf.Clamp01((t - ChuteDeploy) / 0.9f));
            Vector3 riser = cap + capRot * Vector3.up * 3.3f;
            chute.SetPositionAndRotation(riser + capRot * Vector3.up * (ChuteLines * Mathf.Clamp01(k)),
                capRot * Quaternion.Euler(Mathf.Sin(t * 0.8f) * 3f, t * 6f, 0f));
            chute.localScale = new Vector3(Mathf.Max(0.05f, k), Mathf.Max(0.05f, Mathf.Lerp(1.6f, 1f, Mathf.Clamp01(k))), Mathf.Max(0.05f, k));
            for (int i = 0; i < chuteLines.Length; i++)
            {
                chuteLines[i].enabled = true;
                chuteLines[i].SetPosition(0, chute.TransformPoint(chuteRim[i]));
                chuteLines[i].SetPosition(1, riser);
            }
        }
        else SetLines(chuteLines, false);

        // Heat shield: attached, then dropping away and tumbling.
        if (t < ShieldDrop) heatShield.SetPositionAndRotation(cap, capRot);
        else
        {
            float tau = t - ShieldDrop;
            heatShield.SetPositionAndRotation(cap - Vector3.up * (0.6f * tau + 3.5f * tau * tau) + yawOnly * new Vector3(0.6f * tau, 0f, 0.3f * tau),
                capRot * Quaternion.Euler(tau * 25f, tau * 40f, tau * 10f));
            heatShield.gameObject.SetActive(tau < 6f);
        }

        // Descent stage.
        descentStage.gameObject.SetActive(true);
        if (t <= CableCut) stageAtCut = StagePosition(t);
        Vector3 stage = t < PoweredStart ? cap + capRot * Vector3.up * StowedCable : StagePosition(t);
        Quaternion stageRot = t < PoweredStart ? capRot : Sway(t, 1.5f);
        if (t > CableCut)
        {
            float tau = t - CableCut;
            Vector3 away = (yawOnly * new Vector3(0.75f, 0.55f, 0.35f)).normalized;
            stageRot = Quaternion.Slerp(yawOnly, Quaternion.FromToRotation(Vector3.up, (Vector3.up + away).normalized) * yawOnly, Smooth(tau / 1.2f));
        }
        descentStage.SetPositionAndRotation(stage, stageRot);
        bool burning = t >= PoweredStart + 0.5f;
        float throttle = t > CableCut ? 1.35f : t > CraneStart ? 0.75f : 1f;
        for (int i = 0; i < flames.Count; i++)
        {
            flames[i].gameObject.SetActive(burning);
            float f = throttle * (0.8f + 0.35f * Mathf.PerlinNoise(t * 18f, i * 3.1f));
            flames[i].localScale = new Vector3(1f, f, 1f);
        }

        // Bridles and umbilical.
        bool hanging = t >= PoweredStart && t < CableCut;
        for (int i = 0; i < bridles.Length; i++)
        {
            bridles[i].enabled = hanging;
            if (!hanging) continue;
            Vector3 top = descentStage.TransformPoint(BridleTop(i));
            Vector3 bottom = rover.transform.TransformPoint(BridleBottom(i));
            float slack = t > Touchdown ? 0.35f * Smooth((t - Touchdown) / 0.6f) : 0f;
            bridles[i].SetPosition(0, top);
            bridles[i].SetPosition(1, Vector3.Lerp(top, bottom, 0.5f) + Vector3.down * slack);
            bridles[i].SetPosition(2, bottom);
        }
        if (t >= CableCut && t < CableCut + 0.1f)
            for (int i = 0; i < 10; i++)
                embers.Emit(stage + Vector3.down * 0.4f, UnityEngine.Random.insideUnitSphere * 4f, 0.35f, 0.4f, new Color(1f, 0.9f, 0.6f, 0.9f));

        // Rocket wash kicks up dust once the stage is low.
        float stageHeight = stage.y - GroundHeight(stage);
        if (burning && stageHeight < 30f)
        {
            float strength = 1f - stageHeight / 30f;
            foreach (Vector3 local in thrusterPoints)
            {
                Vector3 nozzle = descentStage.TransformPoint(local);
                Vector3 hit = new Vector3(nozzle.x, GroundHeight(nozzle) + 0.3f, nozzle.z);
                int n = Mathf.RoundToInt(strength * 28f * dt + UnityEngine.Random.value * strength);
                for (int j = 0; j < n; j++)
                {
                    Vector2 r = UnityEngine.Random.insideUnitCircle.normalized;
                    Vector3 radial = new Vector3(r.x, 0f, r.y);
                    dust.Emit(hit + radial * UnityEngine.Random.Range(0f, 1.5f),
                        radial * UnityEngine.Random.Range(5f, 12f) * (0.4f + strength) + Vector3.up * UnityEngine.Random.Range(0.5f, 2.5f),
                        UnityEngine.Random.Range(1.2f, 2.6f), UnityEngine.Random.Range(2f, 3.6f), new Color(0.74f, 0.52f, 0.34f, 0.65f));
                }
            }
        }
        if (t >= Touchdown && t < Touchdown + 0.12f)
            for (int i = 0; i < 6; i++)
            {
                Vector2 r = UnityEngine.Random.insideUnitCircle.normalized;
                dust.Emit(ground + new Vector3(r.x, 0f, r.y) * 1.5f, new Vector3(r.x, 0.3f, r.y) * 2f, 1.2f, 2.5f, new Color(0.74f, 0.52f, 0.34f, 0.6f));
            }

        UpdateMarsCamera(t, roverPos, stage, cap, hR);
    }

    private void UpdateMarsCamera(float t, Vector3 roverPos, Vector3 stage, Vector3 cap, float hR)
    {
        Vector3 camPos, look;
        float fov = 55f;
        if (t < PoweredStart)
        {
            // Below and off to the side, looking up at the capsule swinging under its chute.
            float u = (t - ChuteStart) / (PoweredStart - ChuteStart);
            camPos = cap + yawOnly * Vector3.Lerp(new Vector3(-20f, -4f, -16f), new Vector3(-24f, -9f, -12f), u);
            look = cap + Vector3.up * Mathf.Lerp(8f, 10f, u);
        }
        else if (t < CraneStart)
        {
            // Chasing the descent stage as it drops away from the backshell.
            float u = (t - PoweredStart) / (CraneStart - PoweredStart);
            camPos = stage + yawOnly * Vector3.Lerp(new Vector3(9f, 6f, 8f), new Vector3(14f, 1.5f, 10f), Smooth(u));
            look = stage - Vector3.up * Mathf.Lerp(0.5f, 2.5f, u);
            fov = 50f;
        }
        else if (t < LandedStart)
        {
            // On the ground, looking up as the rover is lowered, then following the stage away.
            camPos = ground + yawOnly * new Vector3(-12f, 0f, 9f);
            camPos.y = GroundHeight(camPos) + 1.4f;
            Vector3 mid = Vector3.Lerp(roverPos + Vector3.up * 1f, stage, 0.45f);
            if (t > CableCut) mid = Vector3.Lerp(mid, stage, 0.55f * Smooth((t - CableCut) / 1.6f));
            look = mid;
            fov = Mathf.Lerp(58f, 46f, Smooth((t - CraneStart) / 6f));
            camPos += Shake(t, 0.03f * Mathf.Clamp01(1f - (stage.y - groundY) / 25f));
        }
        else
        {
            // Wheels down: a slow arc round to the front of the rover.
            float u = Smooth((t - LandedStart) / (TotalTime - LandedStart));
            camPos = ground + yawOnly * (Quaternion.Euler(0f, Mathf.Lerp(-40f, 22f, u), 0f) * new Vector3(0f, 0f, 7.2f));
            camPos.y = Mathf.Max(GroundHeight(camPos) + 0.9f, ground.y + 0.6f);
            look = ground + Vector3.up * 1f;
            fov = 44f;
        }
        cam.fieldOfView = fov;
        cam.transform.SetPositionAndRotation(camPos, Quaternion.LookRotation(look - camPos, Vector3.up));
    }

    private static Vector3 Shake(float t, float amount) => amount <= 0f ? Vector3.zero : new Vector3(
        Mathf.PerlinNoise(t * 22f, 0.1f) - 0.5f, Mathf.PerlinNoise(0.7f, t * 22f) - 0.5f, Mathf.PerlinNoise(t * 19f, 3.3f) - 0.5f) * 2f * amount;

    private static float EaseOutBack(float x)
    {
        const float c1 = 1.70158f, c3 = c1 + 1f;
        return 1f + c3 * Mathf.Pow(x - 1f, 3f) + c1 * Mathf.Pow(x - 1f, 2f);
    }

    private static float GroundHeight(Vector3 p)
    {
        Terrain terrain = Terrain.activeTerrain;
        return terrain == null ? 0f : terrain.SampleHeight(p) + terrain.transform.position.y;
    }

    private static void SetLines(LineRenderer[] lines, bool on)
    {
        if (lines == null) return;
        foreach (LineRenderer l in lines) if (l != null) l.enabled = on;
    }

    // Bridles: two at the front corners and one at the back, as on the real sky crane.
    private static Vector3 BridleTop(int i) => i switch { 0 => new Vector3(-0.8f, -0.3f, 0.7f), 1 => new Vector3(0.8f, -0.3f, 0.7f), 2 => new Vector3(0f, -0.3f, -0.8f), _ => new Vector3(0.2f, -0.3f, 0f) };
    private static Vector3 BridleBottom(int i) => i switch { 0 => new Vector3(-0.7f, 1.25f, 0.8f), 1 => new Vector3(0.7f, 1.25f, 0.8f), 2 => new Vector3(0f, 1.25f, -0.9f), _ => new Vector3(0.25f, 1.3f, 0f) };

    // ---- Overlay -------------------------------------------------------------------------

    private static readonly (float from, float to, string text)[] Captions =
    {
        (0.8f, 3.8f, "APPROACH · MARS"),
        (4.0f, 6.8f, "CRUISE STAGE SEPARATION"),
        (7.6f, 13.6f, "ATMOSPHERIC ENTRY · PEAK HEATING"),
        (14.4f, 16.4f, "PARACHUTE DEPLOY"),
        (16.6f, 20.6f, "HEAT SHIELD SEPARATION"),
        (21.2f, 27.6f, "POWERED DESCENT"),
        (28.3f, 34.8f, "SKY CRANE"),
        (35.1f, 37.8f, "TOUCHDOWN CONFIRMED"),
    };

    // Telemetry keyframes: time, altitude (m), speed (km/h).
    private static readonly Vector3[] Telemetry =
    {
        new Vector3(0f, 200000f, 21000f), new Vector3(EntryStart, 125000f, 20800f), new Vector3(ChuteStart, 11000f, 1500f),
        new Vector3(PoweredStart, 2100f, 290f), new Vector3(CraneStart, 23f, 11f),
    };

    private void OnGUI()
    {
        if (!playing) return;
        GUI.depth = -150;
        float w = Screen.width, h = Screen.height, s = FlightHud.Scale;
        float bar = h * 0.09f;
        FlightHud.Fill(new Rect(0f, 0f, w, bar), Color.black);
        FlightHud.Fill(new Rect(0f, h - bar, w, bar), Color.black);

        Color hud = new Color(1f, 0.82f, 0.62f, 0.95f);
        foreach (var (from, to, text) in Captions)
        {
            if (time < from || time > to) continue;
            float a = Mathf.Clamp01((time - from) / 0.4f) * Mathf.Clamp01((to - time) / 0.4f);
            FlightHud.Text(new Rect(40f * s, h - bar + 12f * s, w, 24f * s), text, Mathf.RoundToInt(18f * s), new Color(hud.r, hud.g, hud.b, a), TextAnchor.MiddleLeft, true);
        }
        if (time < Touchdown)
        {
            Vector2 telemetry = SampleTelemetry(time);
            string alt = telemetry.x >= 1000f ? $"{telemetry.x / 1000f:0.0} km" : $"{telemetry.x:0} m";
            FlightHud.Text(new Rect(40f * s, h - bar + 40f * s, w, 20f * s), $"ALT {alt}    VEL {telemetry.y:N0} km/h",
                Mathf.RoundToInt(13f * s), new Color(hud.r, hud.g, hud.b, 0.75f));
        }
        FlightHud.Text(new Rect(0f, h - bar + 12f * s, w - 40f * s, 20f * s), "SPACE  SKIP", Mathf.RoundToInt(12f * s),
            new Color(1f, 1f, 1f, 0.45f), TextAnchor.MiddleRight, true);

        // Title over the landed rover.
        if (time > LandedStart + 1f)
        {
            float a = Mathf.Clamp01((time - LandedStart - 1f) / 1.2f);
            Vector2 v = MenuSkin.Begin();
            MenuSkin.Label(new Rect(0f, v.y * 0.5f - 70f, v.x, 70f), "RESILLIANCE", 64, new Color(1f, 1f, 1f, a), TextAnchor.MiddleCenter, true);
            MenuSkin.Label(new Rect(0f, v.y * 0.5f + 2f, v.x, 30f), "H A S   L A N D E D", 20, new Color(1f, 0.56f, 0.26f, a), TextAnchor.MiddleCenter, true);
            MenuSkin.End();
        }

        // Flash into the Martian sky, and fades out at the end or on skip.
        float flash = time >= ChuteStart ? 1f - Mathf.Clamp01((time - ChuteStart) / 0.6f) : 0f;
        if (flash > 0f) FlightHud.Fill(new Rect(0f, 0f, w, h), new Color(1f, 0.92f, 0.82f, flash));
        float fade = Mathf.Max(Mathf.Clamp01(1f - time / 1.2f), Mathf.Clamp01((time - FadeStart) / (TotalTime - FadeStart)),
            skipAt >= 0f ? Mathf.Clamp01((time - skipAt) / 0.5f) : 0f);
        if (fade > 0f) FlightHud.Fill(new Rect(0f, 0f, w, h), new Color(0f, 0f, 0f, fade));
    }

    private Vector2 SampleTelemetry(float t)
    {
        if (t >= CraneStart)
        {
            float hR = RoverHeight(t);
            float speed = Mathf.Abs(RoverHeight(t - 0.1f) - hR) * 36f;
            return new Vector2(hR, speed);
        }
        for (int i = 0; i < Telemetry.Length - 1; i++)
        {
            Vector3 a = Telemetry[i], b = Telemetry[i + 1];
            if (t > b.x) continue;
            float u = Mathf.InverseLerp(a.x, b.x, t);
            float alt = Mathf.Exp(Mathf.Lerp(Mathf.Log(a.y), Mathf.Log(b.y), u));
            return new Vector2(alt, Mathf.Lerp(a.z, b.z, u * u * (3f - 2f * u)));
        }
        return new Vector2(Telemetry[Telemetry.Length - 1].y, Telemetry[Telemetry.Length - 1].z);
    }

    // ---- Props ---------------------------------------------------------------------------

    private void BuildProps()
    {
        if (root != null) Destroy(root.gameObject);
        root = new GameObject("Landing Intro (cinematic)").transform;
        Material[] rp = rover.Palette;
        Material white = RoverLook.MakeMaterial("Backshell", new Color(0.86f, 0.85f, 0.82f), 0.1f, 0.35f);
        heatShieldMaterial = RoverLook.MakeMaterial("Heat Shield", new Color(0.2f, 0.14f, 0.1f), 0f, 0.15f);
        heatShieldMaterial.EnableKeyword("_EMISSION");
        heatShieldMaterial.SetColor("_EmissionColor", Color.black);
        Material solar = RoverLook.MakeMaterial("Cruise Solar Cells", new Color(0.05f, 0.08f, 0.22f), 0.6f, 0.85f);

        // Space set: Mars below and a star field.
        spaceSet = new GameObject("Intro Space Set").transform;
        spaceSet.SetParent(root, false);
        spaceSet.position = SpaceOrigin;
        var mars = new GameObject("Mars");
        mars.transform.SetParent(spaceSet, false);
        mars.transform.position = SpaceOrigin + Vector3.down * 1000f + Vector3.forward * 200f;
        mars.transform.localScale = Vector3.one * 650f;
        mars.transform.rotation = Quaternion.Euler(20f, 40f, 0f);
        mars.AddComponent<MeshFilter>().sharedMesh = DataUplinkCutscene.UvSphere(140, 70);
        mars.AddComponent<MeshRenderer>().sharedMaterial = DataUplinkCutscene.PlanetMaterial("Intro Mars", DataUplinkCutscene.MarsTexture(), 0.06f);
        BuildStars(spaceSet);

        // Aeroshell: blunt heat shield below, conical backshell above with the parachute cone.
        heatShield = Part("Heat Shield", root);
        Solid(heatShield, Frustum(0.35f, 2.7f, 0.7f, 40, true, false), heatShieldMaterial, new Vector3(0f, -0.85f, 0f));
        backshell = Part("Backshell", root);
        Solid(backshell, Frustum(2.7f, 1.35f, 2.6f, 40, false, false), white, new Vector3(0f, -0.15f, 0f));
        Solid(backshell, Frustum(1.35f, 0.65f, 0.8f, 32, false, true), white, new Vector3(0f, 2.45f, 0f));
        cruiseStage = Part("Cruise Stage", root);
        Solid(cruiseStage, Frustum(2.1f, 2.1f, 0.35f, 40, true, true), solar, new Vector3(0f, 3.35f, 0f));
        Solid(cruiseStage, Frustum(0.7f, 0.7f, 0.3f, 20, false, true), rp[RoverLook.Metal], new Vector3(0f, 3.7f, 0f));

        // Plasma sheath trailing behind the heat shield during entry.
        Shader sprites = Shader.Find("Sprites/Default");
        plasmaMaterial = new Material(sprites) { name = "Plasma Sheath" };
        plasmaCoreMaterial = new Material(sprites) { name = "Plasma Core" };
        plasma = Part("Plasma Sheath", root);
        Solid(plasma, Frustum(3.3f, 0.4f, 11f, 32, false, false), plasmaMaterial, Vector3.zero, false);
        plasmaCore = Part("Plasma Core", root);
        Solid(plasmaCore, Frustum(2.9f, 0.2f, 6f, 32, false, false), plasmaCoreMaterial, Vector3.zero, false);

        // Parachute: striped disc-gap-band canopy with suspension lines.
        chute = Part("Parachute", root);
        Material canopy = RoverLook.MakeMaterial("Parachute Canopy", Color.white, 0f, 0.2f);
        Texture2D gores = CanopyTexture();
        canopy.mainTexture = gores;
        if (canopy.HasProperty("_BaseMap")) canopy.SetTexture("_BaseMap", gores);
        Solid(chute, Dome(8f, 4.5f, 48, 12), canopy, Vector3.zero);
        chuteRim = new Vector3[12];
        chuteLines = new LineRenderer[12];
        for (int i = 0; i < chuteRim.Length; i++)
        {
            float a = i / (float)chuteRim.Length * Mathf.PI * 2f;
            chuteRim[i] = new Vector3(Mathf.Cos(a) * 8f, 0f, Mathf.Sin(a) * 8f);
            chuteLines[i] = Line("Suspension Line " + i, 2, 0.03f, new Color(0.9f, 0.88f, 0.84f));
        }

        // Descent stage: gold-foiled frame, propellant tanks, and four clusters of downward thrusters.
        descentStage = Part("Descent Stage", root);
        Material gold = rp[RoverLook.Gold], metal = rp[RoverLook.Metal], dark = rp[RoverLook.Dark];
        GameObject frame = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Prop(frame, descentStage, new Vector3(0f, 0f, 0f), new Vector3(2.3f, 0.45f, 1.9f), gold);
        GameObject deck = GameObject.CreatePrimitive(PrimitiveType.Cube);
        Prop(deck, descentStage, new Vector3(0f, 0.28f, 0f), new Vector3(1.6f, 0.12f, 1.4f), metal);
        for (int i = 0; i < 4; i++)
        {
            float sx = (i & 1) == 0 ? -1f : 1f, sz = (i & 2) == 0 ? -1f : 1f;
            GameObject tank = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Prop(tank, descentStage, new Vector3(sx * 0.75f, 0.32f, sz * 0.62f), Vector3.one * 0.62f, rp[RoverLook.Body]);
            GameObject arm = GameObject.CreatePrimitive(PrimitiveType.Cube);
            Prop(arm, descentStage, new Vector3(sx * 1.25f, -0.05f, sz * 1.0f), new Vector3(0.5f, 0.12f, 0.5f), dark);
            for (int n = 0; n < 2; n++)
            {
                Vector3 nozzle = new Vector3(sx * (1.3f + n * 0.12f), -0.15f, sz * (1.02f - n * 0.18f));
                Solid(descentStage, Frustum(0.16f, 0.07f, 0.32f, 12, false, false), dark, nozzle - new Vector3(0f, 0.32f, 0f), true);
                thrusterPoints.Add(nozzle + Vector3.down * 0.35f);
                Transform flame = Part("Flame", descentStage);
                flame.localPosition = nozzle - new Vector3(0f, 0.32f, 0f);
                flame.localRotation = Quaternion.Euler(180f + sz * 10f, 0f, -sx * 10f);
                Material flameMat = new Material(sprites) { name = "Thruster Flame", color = new Color(1f, 0.68f, 0.35f, 0.75f) };
                Solid(flame, Frustum(0.14f, 0.01f, 2.2f, 12, false, false), flameMat, Vector3.zero, false);
                Material coreMat = new Material(sprites) { name = "Thruster Core", color = new Color(1f, 0.95f, 0.85f, 0.9f) };
                Solid(flame, Frustum(0.08f, 0.01f, 0.9f, 10, false, false), coreMat, Vector3.zero, false);
                flames.Add(flame);
            }
        }

        bridles = new LineRenderer[4];
        for (int i = 0; i < bridles.Length; i++)
            bridles[i] = Line(i < 3 ? "Bridle " + i : "Umbilical", 3, i < 3 ? 0.025f : 0.045f, new Color(0.2f, 0.2f, 0.22f));

        dust = new Puffs("Intro Dust", 260, root, 1.6f, Vector3.up * 0.15f);
        embers = new Puffs("Intro Embers", 220, root, 0.4f, Vector3.zero);
    }

    private static Transform Part(string name, Transform parent)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        return go.transform;
    }

    private static void Solid(Transform parent, Mesh mesh, Material material, Vector3 localPosition, bool shadows = true)
    {
        var go = new GameObject(mesh.name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPosition;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = material;
        if (!shadows) { r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off; r.receiveShadows = false; }
    }

    private static void Prop(GameObject go, Transform parent, Vector3 position, Vector3 scale, Material material)
    {
        Destroy(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.localPosition = position;
        go.transform.localScale = scale;
        go.GetComponent<MeshRenderer>().sharedMaterial = material;
    }

    private LineRenderer Line(string name, int points, float width, Color colour)
    {
        LineRenderer line = CommsRangeMonitor.CreateLine(name, points);
        line.transform.SetParent(root, false);
        line.widthMultiplier = width;
        line.startColor = line.endColor = colour;
        line.enabled = false;
        return line;
    }

    private static void BuildStars(Transform parent)
    {
        var verts = new List<Vector3>();
        var tris = new List<int>();
        var rng = new System.Random(11);
        for (int i = 0; i < 900; i++)
        {
            Vector3 d = new Vector3((float)rng.NextDouble() * 2f - 1f, (float)rng.NextDouble() * 2f - 1f, (float)rng.NextDouble() * 2f - 1f);
            if (d.sqrMagnitude < 0.01f || d.sqrMagnitude > 1f) continue;
            d.Normalize();
            Vector3 centre = d * 4000f;
            float size = 3f + (float)rng.NextDouble() * 5f;
            Vector3 u = Vector3.Cross(d, Mathf.Abs(d.y) < 0.9f ? Vector3.up : Vector3.right).normalized * size;
            Vector3 v = Vector3.Cross(d, u).normalized * size;
            int b = verts.Count;
            verts.Add(centre - u - v); verts.Add(centre - u + v); verts.Add(centre + u + v); verts.Add(centre + u - v);
            tris.Add(b); tris.Add(b + 1); tris.Add(b + 2); tris.Add(b); tris.Add(b + 2); tris.Add(b + 3);
            tris.Add(b); tris.Add(b + 2); tris.Add(b + 1); tris.Add(b); tris.Add(b + 3); tris.Add(b + 2);
        }
        var mesh = new Mesh { name = "Intro Stars", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateBounds();
        var go = new GameObject("Star Field");
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        var r = go.AddComponent<MeshRenderer>();
        r.sharedMaterial = DataUplinkCutscene.Unlit("Intro Stars", Color.white);
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    private static Texture2D CanopyTexture()
    {
        const int w = 256, h = 64;
        var t = new Texture2D(w, h, TextureFormat.RGBA32, true) { name = "Canopy Gores", wrapMode = TextureWrapMode.Repeat };
        Color orange = new Color(0.92f, 0.42f, 0.14f), white = new Color(0.95f, 0.94f, 0.9f);
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                int gore = x * 24 / w;
                bool band = y > h * 0.78f;            // the band at the rim
                bool gap = y > h * 0.7f && y <= h * 0.78f;
                Color c = ((gore + (band ? 1 : 0)) % 2 == 0) ? orange : white;
                if (gap) c = white * 0.8f;
                t.SetPixel(x, y, c);
            }
        t.Apply();
        return t;
    }

    // ---- Meshes --------------------------------------------------------------------------

    /// <summary>A double-sided cone frustum along +Y from radius r0 at y=0 to r1 at y=h.</summary>
    private static Mesh Frustum(float r0, float r1, float h, int segments, bool capBottom, bool capTop)
    {
        var v = new List<Vector3>();
        var tris = new List<int>();
        for (int i = 0; i <= segments; i++)
        {
            float a = i / (float)segments * Mathf.PI * 2f;
            float c = Mathf.Cos(a), s = Mathf.Sin(a);
            v.Add(new Vector3(c * r0, 0f, s * r0));
            v.Add(new Vector3(c * r1, h, s * r1));
        }
        for (int i = 0; i < segments; i++)
        {
            int b = i * 2;
            tris.Add(b); tris.Add(b + 1); tris.Add(b + 2);
            tris.Add(b + 2); tris.Add(b + 1); tris.Add(b + 3);
        }
        if (capBottom) Cap(v, tris, r0, 0f, segments, false);
        if (capTop) Cap(v, tris, r1, h, segments, true);
        return DoubleSided("Frustum", v, tris, null);
    }

    private static void Cap(List<Vector3> v, List<int> tris, float r, float y, int segments, bool up)
    {
        int centre = v.Count;
        v.Add(new Vector3(0f, y, 0f));
        for (int i = 0; i <= segments; i++)
        {
            float a = i / (float)segments * Mathf.PI * 2f;
            v.Add(new Vector3(Mathf.Cos(a) * r, y, Mathf.Sin(a) * r));
        }
        for (int i = 0; i < segments; i++)
        {
            if (up) { tris.Add(centre); tris.Add(centre + i + 2); tris.Add(centre + i + 1); }
            else { tris.Add(centre); tris.Add(centre + i + 1); tris.Add(centre + i + 2); }
        }
    }

    /// <summary>A double-sided dome (canopy) with its rim at y=0 and crown at y=height.</summary>
    private static Mesh Dome(float radius, float height, int segments, int rings)
    {
        var v = new List<Vector3>();
        var uv = new List<Vector2>();
        var tris = new List<int>();
        for (int j = 0; j <= rings; j++)
        {
            float p = j / (float)rings * Mathf.PI * 0.5f; // 0 at the crown, 90° at the rim
            for (int i = 0; i <= segments; i++)
            {
                float a = i / (float)segments * Mathf.PI * 2f;
                v.Add(new Vector3(Mathf.Cos(a) * Mathf.Sin(p) * radius, Mathf.Cos(p) * height, Mathf.Sin(a) * Mathf.Sin(p) * radius));
                uv.Add(new Vector2(i / (float)segments, j / (float)rings));
            }
        }
        int row = segments + 1;
        for (int j = 0; j < rings; j++)
            for (int i = 0; i < segments; i++)
            {
                int a = j * row + i, b = a + row;
                tris.Add(a); tris.Add(a + 1); tris.Add(b);
                tris.Add(a + 1); tris.Add(b + 1); tris.Add(b);
            }
        return DoubleSided("Canopy", v, tris, uv);
    }

    /// <summary>Duplicates the surface with flipped winding and normals so it renders from both sides.</summary>
    private static Mesh DoubleSided(string name, List<Vector3> v, List<int> tris, List<Vector2> uv)
    {
        var front = new Mesh();
        front.SetVertices(v);
        front.SetTriangles(tris, 0);
        front.RecalculateNormals();
        Vector3[] normals = front.normals;
        UnityEngine.Object.Destroy(front);

        int n = v.Count;
        var verts = new List<Vector3>(v); verts.AddRange(v);
        var norms = new List<Vector3>(normals);
        foreach (Vector3 nrm in normals) norms.Add(-nrm);
        var all = new List<int>(tris);
        for (int i = 0; i < tris.Count; i += 3) { all.Add(tris[i] + n); all.Add(tris[i + 2] + n); all.Add(tris[i + 1] + n); }
        var mesh = new Mesh { name = name };
        mesh.SetVertices(verts);
        mesh.SetNormals(norms);
        if (uv != null) { var uvs = new List<Vector2>(uv); uvs.AddRange(uv); mesh.SetUVs(0, uvs); }
        mesh.SetTriangles(all, 0);
        mesh.RecalculateBounds();
        return mesh;
    }

    /// <summary>Camera-facing soft puffs (rocket-wash dust, entry embers), animated on unscaled time.</summary>
    private sealed class Puffs
    {
        private readonly Transform[] quads;
        private readonly MeshRenderer[] renderers;
        private readonly Vector3[] velocity;
        private readonly float[] age, life, size;
        private readonly Color[] colour;
        private readonly MaterialPropertyBlock block = new MaterialPropertyBlock();
        private readonly float drag;
        private readonly Vector3 lift;
        private int cursor;

        public Puffs(string name, int count, Transform parent, float drag, Vector3 lift)
        {
            this.drag = drag;
            this.lift = lift;
            Transform root = new GameObject(name).transform;
            root.SetParent(parent, false);
            var material = new Material(Shader.Find("Sprites/Default")) { name = name, mainTexture = SoftDisc() };
            quads = new Transform[count];
            renderers = new MeshRenderer[count];
            velocity = new Vector3[count];
            age = new float[count];
            life = new float[count];
            size = new float[count];
            colour = new Color[count];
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

        public void Emit(Vector3 position, Vector3 v, float startSize, float lifetime, Color c)
        {
            int i = cursor;
            cursor = (cursor + 1) % quads.Length;
            quads[i].position = position;
            quads[i].gameObject.SetActive(true);
            velocity[i] = v;
            age[i] = 0f;
            life[i] = lifetime;
            size[i] = startSize;
            colour[i] = c;
        }

        public void Update(float dt, Camera camera)
        {
            for (int i = 0; i < quads.Length; i++)
            {
                if (life[i] <= 0f) continue;
                age[i] += dt;
                float u = age[i] / life[i];
                if (u >= 1f) { life[i] = -1f; quads[i].gameObject.SetActive(false); continue; }
                velocity[i] *= Mathf.Exp(-drag * dt);
                velocity[i] += lift * dt;
                quads[i].position += velocity[i] * dt;
                quads[i].localScale = Vector3.one * size[i] * (1f + u * 2.2f);
                if (camera != null) quads[i].rotation = Quaternion.LookRotation(quads[i].position - camera.transform.position, camera.transform.up);
                Color c = colour[i];
                c.a *= (1f - u) * Mathf.Clamp01(u * 10f);
                block.SetColor("_Color", c);
                renderers[i].SetPropertyBlock(block);
            }
        }

        private static Texture2D SoftDisc()
        {
            const int n = 64;
            var t = new Texture2D(n, n, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Soft Puff" };
            for (int y = 0; y < n; y++)
                for (int x = 0; x < n; x++)
                {
                    float d = Vector2.Distance(new Vector2(x + 0.5f, y + 0.5f), Vector2.one * n * 0.5f) / (n * 0.5f);
                    float lump = Mathf.PerlinNoise(x * 0.15f, y * 0.15f) * 0.35f;
                    float a = Mathf.Clamp01(1f - d - lump * d);
                    t.SetPixel(x, y, new Color(1f, 1f, 1f, a * a));
                }
            t.Apply();
            return t;
        }
    }
}
