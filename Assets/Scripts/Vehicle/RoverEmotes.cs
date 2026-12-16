using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// Just-for-fun emotes on the number keys. The wheels do the footwork (through RoverController's
/// emote input) while the visual body, mast, head and arm bounce, sway and nod on top of the
/// physics rig. Only visual meshes move, so the suspension and colliders are never disturbed.
/// Pressing W/A/S/D cancels an emote straight away.
/// </summary>
[DefaultExecutionOrder(200)] // after RoverCameraController has posed the camera head
[RequireComponent(typeof(RoverController))]
public sealed class RoverEmotes : MonoBehaviour
{
    private enum Emote { None, Dance, Spin, Bow, Shimmy, Moonwalk }

    private static readonly string[] EmoteNames = { "", "Dance", "Spin", "Bow", "Shimmy", "Moonwalk" };
    // Musical emotes last exactly one pass of their 4-bar (16-beat) track; Bow lasts as long as the bow.
    private static readonly float[] Durations =
    {
        0f, TrackSeconds(Loop.MusicDance), TrackSeconds(Loop.MusicSpin), 3.2f,
        TrackSeconds(Loop.MusicShimmy), TrackSeconds(Loop.MusicMoonwalk)
    };
    private static readonly float MoonwalkBeatsPerSecond = SoundSynth.TrackBpm(Loop.MusicMoonwalk) / 60f;
    private static readonly float ShimmyEighthsPerSecond = SoundSynth.TrackBpm(Loop.MusicShimmy) / 30f;

    private static float TrackSeconds(Loop track) => 16f * 60f / SoundSynth.TrackBpm(track);
    /// <summary>How long an emote lasts. Spin runs for the whole recorded track when there is one.</summary>
    private static float Duration(Emote emote)
    {
        float sample = emote == Emote.Spin ? RoverAudio.SampleLength(Loop.MusicSpin) : 0f;
        return sample > 0f ? sample : Durations[(int)emote];
    }
    private static readonly string[] PartNames =
        { RoverLook.BodyObjectName, RoverLook.MastName, RoverLook.HeadName, "Instrument Arm" };
    private const int HeadIndex = 2;
    private static readonly Vector3 Pivot = new Vector3(0f, 0.6f, 0f);

    private RoverController rover;
    private RoverInstrumentArm arm;
    private CommsRangeMonitor comms;
    private bool headPosedByCamera;

    private Emote current;
    private float time;
    private readonly Transform[] parts = new Transform[PartNames.Length];
    private readonly Vector3[] restPositions = new Vector3[PartNames.Length];
    private readonly Quaternion[] restRotations = new Quaternion[PartNames.Length];
    private GUIStyle noteStyle;

    public bool Playing => current != Emote.None;

    private void Start()
    {
        rover = GetComponent<RoverController>();
        arm = GetComponent<RoverInstrumentArm>();
        comms = GetComponent<CommsRangeMonitor>();
        headPosedByCamera = GetComponent<RoverCameraController>() != null;
    }

    private void Update()
    {
        if (Time.timeScale == 0f) return;
        Keyboard keyboard = Keyboard.current;
        bool blocked = rover.CinematicHold || rover.HoldPosition || (arm != null && arm.IsBusy)
            || (comms != null && comms.CutscenePlaying);

        if (keyboard != null && !blocked)
        {
            if (keyboard.digit1Key.wasPressedThisFrame) Play(Emote.Dance);
            else if (keyboard.digit2Key.wasPressedThisFrame) Play(Emote.Spin);
            else if (keyboard.digit3Key.wasPressedThisFrame) Play(Emote.Bow);
            else if (keyboard.digit4Key.wasPressedThisFrame) Play(Emote.Shimmy);
            else if (keyboard.digit5Key.wasPressedThisFrame) Play(Emote.Moonwalk);
        }
        if (!Playing) return;

        time += Time.deltaTime;
        if (blocked || rover.PlayerSteering || time >= Duration(current))
        {
            Stop();
            return;
        }

        if (current == Emote.Bow && !bowCheered && time >= 1.2f)
        {
            bowCheered = true;
            RoverAudio.Play(Sfx.Gong); // struck at the bottom of the bow
        }

        // Wheel footwork.
        float drive = 0f, steer = 0f;
        switch (current)
        {
            case Emote.Dance:
                steer = Mathf.FloorToInt(time * 2f) % 2 == 0 ? 0.55f : -0.55f; // left-right on the beat
                break;
            case Emote.Spin:
                steer = time < Duration(Emote.Spin) - 0.6f ? 1f : 0f;
                break;
            case Emote.Shimmy:
                drive = Mathf.FloorToInt(time * ShimmyEighthsPerSecond) % 2 == 0 ? 0.3f : -0.3f;
                break;
            case Emote.Moonwalk:
                drive = -0.35f;
                break;
        }
        rover.EmoteDrive = drive;
        rover.EmoteSteer = steer;
    }

    private void Play(Emote emote)
    {
        if (Playing) Stop();
        for (int i = 0; i < PartNames.Length; i++)
        {
            parts[i] = transform.Find(PartNames[i]);
            if (parts[i] == null) continue;
            restPositions[i] = parts[i].localPosition;
            restRotations[i] = parts[i].localRotation;
        }
        current = emote;
        time = 0f;
        rover.EmoteActive = true;
        bowCheered = false;

        // Each musical emote has its own track, started from the top; Bow gets a gong.
        Loop? track = emote switch
        {
            Emote.Dance => Loop.MusicDance,
            Emote.Spin => Loop.MusicSpin,
            Emote.Shimmy => Loop.MusicShimmy,
            Emote.Moonwalk => Loop.MusicMoonwalk,
            _ => (Loop?)null
        };
        if (track.HasValue)
        {
            RoverAudio.SetLoop(track.Value, 1f);
            RoverAudio.Restart(track.Value);
        }
        // The synth whoosh only accompanies the generated track; a recorded track stands alone.
        if (emote == Emote.Spin && RoverAudio.SampleLength(Loop.MusicSpin) <= 0f) RoverAudio.Play(Sfx.Spin, 0.8f);
    }

    private bool bowCheered;

    private void Stop()
    {
        for (int i = 0; i < parts.Length; i++)
        {
            if (parts[i] == null || (i == HeadIndex && headPosedByCamera)) continue;
            parts[i].localPosition = restPositions[i];
            parts[i].localRotation = restRotations[i];
        }
        current = Emote.None;
        if (arm != null) arm.ClearEmotePose();
        RoverAudio.SetLoop(Loop.MusicDance, 0f);
        RoverAudio.SetLoop(Loop.MusicShimmy, 0f);
        RoverAudio.SetLoop(Loop.MusicMoonwalk, 0f);
        RoverAudio.SetLoop(Loop.MusicSpin, 0f);
        rover.EmoteActive = false;
        rover.EmoteDrive = rover.EmoteSteer = 0f;
    }

    private void OnDisable()
    {
        if (Playing) Stop();
    }

    private void LateUpdate()
    {
        if (!Playing || Time.timeScale == 0f) return;

        // Ease in and out so the moves never snap.
        float duration = Duration(current);
        float envelope = Mathf.SmoothStep(0f, 1f, time / 0.3f) * Mathf.SmoothStep(0f, 1f, (duration - time) / 0.4f);
        Vector3 offset = Vector3.zero;
        Vector3 tiltEuler = Vector3.zero;   // pitch, yaw, roll of the whole upper body
        Vector3 headEuler = Vector3.zero;   // extra head motion on top

        switch (current)
        {
            case Emote.Dance:
            {
                float beat = time * 2f;
                offset.y = 0.09f * Mathf.Abs(Mathf.Sin(beat * Mathf.PI));
                tiltEuler.z = 8f * Mathf.Sin(beat * Mathf.PI * 0.5f);
                tiltEuler.x = 3f * Mathf.Sin(beat * Mathf.PI);
                headEuler = new Vector3(14f * Mathf.Sin(beat * Mathf.PI), 25f * Mathf.Sin(beat * Mathf.PI * 0.5f), 0f);
                break;
            }
            case Emote.Spin:
                tiltEuler.z = -6f;
                offset.y = 0.04f * Mathf.Abs(Mathf.Sin(time * 3f * Mathf.PI));
                headEuler.y = 360f * Mathf.SmoothStep(0f, 1f, time / duration);
                break;
            case Emote.Bow:
            {
                // Two cheerful nods, then a deep bow.
                if (time < 1.2f) headEuler.x = 22f * Mathf.Abs(Mathf.Sin(time / 0.6f * Mathf.PI));
                float bow = Mathf.Sin(Mathf.Clamp01((time - 1.2f) / 1.5f) * Mathf.PI);
                tiltEuler.x = 9f * bow;
                headEuler.x += 30f * bow;
                break;
            }
            case Emote.Shimmy:
                tiltEuler.y = 7f * Mathf.Sin(time * 10f * Mathf.PI);
                tiltEuler.z = 3f * Mathf.Sin(time * 5f * Mathf.PI);
                offset.y = 0.03f * Mathf.Abs(Mathf.Sin(time * 8f * Mathf.PI));
                headEuler.y = -tiltEuler.y * 2f;
                break;
            case Emote.Moonwalk:
                offset.y = 0.05f * Mathf.Abs(Mathf.Sin(time * MoonwalkBeatsPerSecond * Mathf.PI));
                tiltEuler.x = -5f;
                headEuler.y = 20f * Mathf.Sin(time * MoonwalkBeatsPerSecond * 0.5f * Mathf.PI);
                break;
        }

        AnimateArm(duration);

        Quaternion tilt = Quaternion.Euler(tiltEuler * envelope);
        Quaternion head = Quaternion.Euler(headEuler * envelope);
        offset *= envelope;
        for (int i = 0; i < parts.Length; i++)
        {
            Transform part = parts[i];
            if (part == null) continue;
            bool live = i == HeadIndex && headPosedByCamera; // the camera rig re-poses the head every frame
            Vector3 basePosition = live ? part.localPosition : restPositions[i];
            Quaternion baseRotation = live ? part.localRotation : restRotations[i];
            part.localPosition = Pivot + tilt * (basePosition - Pivot) + offset;
            part.localRotation = tilt * baseRotation * (i == HeadIndex ? head : Quaternion.identity);
        }
    }

    /// <summary>
    /// The instrument arm joins in: it unfolds from stow, performs, and folds away again.
    /// Angles are the arm's joint pose: yaw (0 = straight ahead), shoulder elevation (up +),
    /// elbow bend (folding down +) and turret pitch below the horizontal (negative points up).
    /// </summary>
    private void AnimateArm(float duration)
    {
        if (arm == null) return;
        // Slower than the body's ease so the unfold and fold read as deliberate robot moves.
        float weight = Mathf.SmoothStep(0f, 1f, time / 0.9f) * Mathf.SmoothStep(0f, 1f, (duration - time) / 0.9f);
        float yaw, elevation, bend, pitch, roll = 0f;
        const float Pi = Mathf.PI;

        switch (current)
        {
            case Emote.Dance:
            {
                // Arm up in the air, waving side to side on the beat with a wrist flick.
                float beat = time * 2f;
                yaw = 25f * Mathf.Sin(beat * Pi * 0.5f);
                elevation = 60f + 6f * Mathf.Sin(beat * Pi);
                bend = 45f + 20f * Mathf.Sin(beat * Pi);
                pitch = -35f + 25f * Mathf.Sin(beat * Pi);
                roll = 30f * Mathf.Sin(beat * Pi * 0.5f);
                break;
            }
            case Emote.Spin:
                // Held straight out like a figure skater, turret twirling.
                yaw = 10f;
                elevation = 18f;
                bend = 15f + 10f * Mathf.Sin(time * 2f * Pi);
                pitch = 0f;
                roll = 720f * time;
                break;
            case Emote.Bow:
            {
                // A wave hello during the nods, then the arm sweeps across the front for the bow.
                float sweep = Mathf.SmoothStep(0f, 1f, (time - 1.0f) / 0.6f);
                float waveYaw = 15f * Mathf.Sin(time * 2.5f * Pi);
                yaw = Mathf.Lerp(waveYaw, 60f, sweep);
                elevation = Mathf.Lerp(55f, 5f, sweep);
                bend = Mathf.Lerp(40f, 115f, sweep);
                pitch = Mathf.Lerp(-40f, 75f, sweep);
                break;
            }
            case Emote.Shimmy:
            {
                // Low and jiggly, shaking on every eighth note.
                float shake = Mathf.Sin(time * ShimmyEighthsPerSecond * Pi);
                yaw = 12f * shake;
                elevation = 22f + 6f * shake;
                bend = 75f;
                pitch = 30f - 15f * shake;
                roll = 25f * shake;
                break;
            }
            case Emote.Moonwalk:
            {
                // Turret held high like a hand on a hat brim, with a sharp point to the sky
                // at the end of every bar.
                float beatInBar = Mathf.Repeat(time * MoonwalkBeatsPerSecond, 4f);
                float point = Mathf.SmoothStep(0f, 1f, (beatInBar - 3f) / 0.25f) * Mathf.SmoothStep(0f, 1f, (4f - beatInBar) / 0.35f);
                yaw = Mathf.Lerp(-15f, 25f, point);
                elevation = Mathf.Lerp(70f, 80f, point);
                bend = Mathf.Lerp(115f, 10f, point);
                pitch = Mathf.Lerp(-55f, -70f, point);
                roll = 8f * Mathf.Sin(time * MoonwalkBeatsPerSecond * Pi);
                break;
            }
            default:
                return;
        }
        arm.SetEmotePose(yaw, elevation, bend, pitch, weight, roll);
    }

    private void OnGUI()
    {
        if (Time.timeScale == 0f || rover == null || rover.CinematicHold) return;
        GUI.Label(new Rect(16f, Screen.height - 34f, 600f, 24f),
            "Emotes:  1 Dance   2 Spin   3 Bow   4 Shimmy   5 Moonwalk   6 Boomerang   (C: Chase view to watch)");
        if (!Playing) return;

        noteStyle ??= new GUIStyle(GUI.skin.label) { fontSize = 26, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
        Camera cam = Camera.main;
        Vector3 screen = cam != null ? cam.WorldToScreenPoint(transform.position + Vector3.up * 2.6f) : Vector3.back;
        bool roverOnScreen = screen.z > 0f && screen.x > 0f && screen.x < Screen.width && screen.y > 0f && screen.y < Screen.height;
        Vector2 anchor = roverOnScreen ? new Vector2(screen.x, Screen.height - screen.y)
                                       : new Vector2(Screen.width * 0.5f, Screen.height - 220f);

        // Floating music notes drifting up and fading.
        for (int i = 0; i < 4; i++)
        {
            float t = Mathf.Repeat(time * 0.8f + i * 0.25f, 1f);
            float x = anchor.x + Mathf.Sin((t + i) * 6f) * 30f + (i - 1.5f) * 26f;
            float y = anchor.y - t * 80f;
            GUI.color = new Color(1f, 0.85f + 0.15f * (i % 2), 0.4f + 0.5f * (i % 2), 1f - t);
            GUI.Label(new Rect(x - 20f, y - 20f, 40f, 40f), i % 2 == 0 ? "♪" : "♫", noteStyle);
        }
        GUI.color = Color.white;
        GUI.Label(new Rect(anchor.x - 100f, anchor.y + 6f, 200f, 30f), EmoteNames[(int)current] + "!", noteStyle);
    }
}
