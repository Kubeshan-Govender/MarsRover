using UnityEngine;

/// <summary>
/// Plays the game's sounds (all synthesised by <see cref="SoundSynth"/>). It drives the
/// ambient and vehicle loops itself (wind, motors, wheel crunch, arm servos) from the rover's
/// state; other scripts call <see cref="Play"/> for one-shots and <see cref="SetLoop"/> for
/// loops they own (radio static, the recovery beam, emote music). All sounds are 2D, so they
/// stay audible wherever a cutscene puts the camera. Loops fall silent while the game is paused.
/// </summary>
[RequireComponent(typeof(RoverController))]
public sealed class RoverAudio : MonoBehaviour
{
    [SerializeField, Range(0f, 1f)] private float masterVolume = 0.8f;
    [SerializeField, Range(0f, 1f)] private float effectsVolume = 0.9f;
    [SerializeField, Range(0f, 1f)] private float musicVolume = 0.55f;

    private static RoverAudio instance;

    private RoverController rover;
    private RoverInstrumentArm arm;
    private AudioSource effects;
    private readonly AudioSource[] loops = new AudioSource[System.Enum.GetValues(typeof(Loop)).Length];
    private readonly float[] targetVolume = new float[System.Enum.GetValues(typeof(Loop)).Length];
    private readonly float[] targetPitch = new float[System.Enum.GetValues(typeof(Loop)).Length];

    // Recorded samples in Assets/Resources/Audio replace the synthesised sounds they're mapped to.
    // A missing file just falls back to the generated sound.
    private const string ArmSamplePath = "Audio/robot_arm";
    private static readonly (Sfx sfx, string path)[] SfxSamplePaths = { (Sfx.Gong, "Audio/gong") };
    private static readonly (Loop loop, string path)[] LoopSamplePaths = { (Loop.MusicSpin, "Audio/spin") };

    private readonly System.Collections.Generic.Dictionary<Sfx, AudioClip> sfxSamples =
        new System.Collections.Generic.Dictionary<Sfx, AudioClip>();
    private readonly bool[] loopHasSample = new bool[System.Enum.GetValues(typeof(Loop)).Length];
    private AudioClip armSample;
    private AudioSource armSource;

    /// <summary>Length in seconds of the recorded sample used for a loop, or 0 if it is synthesised.</summary>
    public static float SampleLength(Loop loop) =>
        instance != null && instance.loopHasSample[(int)loop] ? instance.loops[(int)loop].clip.length : 0f;

    /// <summary>Plays a one-shot effect, if the rover's audio is present.</summary>
    public static void Play(Sfx sfx, float volume = 1f, float pitch = 1f)
    {
        if (instance == null || instance.effects == null) return;
        instance.effects.pitch = pitch;
        AudioClip clip = instance.sfxSamples.TryGetValue(sfx, out AudioClip sample) ? sample : SoundSynth.Get(sfx);
        instance.effects.PlayOneShot(clip, volume * instance.effectsVolume * instance.masterVolume);
    }

    private void LoadSamples()
    {
        foreach (var (sfx, path) in SfxSamplePaths)
        {
            AudioClip clip = Resources.Load<AudioClip>(path);
            if (clip != null) sfxSamples[sfx] = clip;
        }
        foreach (var (loop, path) in LoopSamplePaths)
        {
            AudioClip clip = Resources.Load<AudioClip>(path);
            if (clip == null) continue;
            loopHasSample[(int)loop] = true;
            AudioSource source = loops[(int)loop];
            source.clip = clip;
            source.loop = true;
            source.Play();
        }
        armSample = Resources.Load<AudioClip>(ArmSamplePath);
        if (armSample != null)
        {
            armSource = NewSource("Arm Sample");
            armSource.clip = armSample;
        }
    }

    /// <summary>Sets where a loop's volume (0..1) and pitch should glide to. It stays there until set again.</summary>
    public static void SetLoop(Loop loop, float volume, float pitch = 1f)
    {
        if (instance == null) return;
        instance.targetVolume[(int)loop] = volume;
        instance.targetPitch[(int)loop] = pitch;
    }

    /// <summary>Jumps a loop back to its start (e.g. so a music track begins on its first beat).</summary>
    public static void Restart(Loop loop)
    {
        if (instance == null) return;
        AudioSource source = instance.loops[(int)loop];
        source.pitch = instance.targetPitch[(int)loop];
        if (source.clip != null) source.time = 0f; // a track still rendering will start from the top anyway
    }

    // Sounds are rendered on a worker thread at start-up (a few seconds of DSP) and turned into
    // AudioClips here on the main thread as they arrive, so starting the game never stalls.
    private readonly System.Collections.Concurrent.ConcurrentQueue<(int id, bool isLoop, float[] samples)> rendered =
        new System.Collections.Concurrent.ConcurrentQueue<(int, bool, float[])>();

    private void Awake()
    {
        instance = this;
        rover = GetComponent<RoverController>();
        effects = NewSource("SFX");
        effects.volume = 1f; // one-shots are scaled by the source volume
        for (int i = 0; i < loops.Length; i++)
        {
            loops[i] = NewSource(((Loop)i).ToString());
            targetPitch[i] = 1f;
        }
        LoadSamples();

        var queue = rendered;
        System.Threading.Tasks.Task.Run(() =>
        {
            // Ambience first, then effects, then the music (needed only once an emote plays).
            var allLoops = (Loop[])System.Enum.GetValues(typeof(Loop));
            foreach (Loop loop in allLoops)
                if (!SoundSynth.IsMusic(loop)) queue.Enqueue(((int)loop, true, SoundSynth.Render(loop)));
            // The start-up static plays the moment the mission begins, so it goes first.
            queue.Enqueue(((int)Sfx.CameraStatic, false, SoundSynth.Render(Sfx.CameraStatic)));
            foreach (Sfx sfx in (Sfx[])System.Enum.GetValues(typeof(Sfx)))
                if (sfx != Sfx.CameraStatic) queue.Enqueue(((int)sfx, false, SoundSynth.Render(sfx)));
            foreach (Loop loop in allLoops)
                if (SoundSynth.IsMusic(loop)) queue.Enqueue(((int)loop, true, SoundSynth.Render(loop)));
        });
    }

    private void TakeRenderedSounds()
    {
        while (rendered.TryDequeue(out var item))
        {
            if (!item.isLoop)
            {
                if (!SoundSynth.IsReady((Sfx)item.id)) SoundSynth.Store((Sfx)item.id, item.samples);
                continue;
            }
            if (loopHasSample[item.id]) continue; // a recorded sample already plays here
            AudioSource source = loops[item.id];
            source.clip = SoundSynth.Store((Loop)item.id, item.samples);
            source.loop = true;
            source.Play();
        }
    }

    private void Start() => arm = GetComponent<RoverInstrumentArm>();

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    private AudioSource NewSource(string name)
    {
        var source = gameObject.AddComponent<AudioSource>();
        source.playOnAwake = false;
        source.spatialBlend = 0f;
        source.dopplerLevel = 0f;
        source.volume = 0f;
        return source;
    }

    private void Update()
    {
        TakeRenderedSounds();
        UpdateVehicleLoops();

        bool paused = Time.timeScale == 0f;
        float dt = Time.unscaledDeltaTime;
        for (int i = 0; i < loops.Length; i++)
        {
            float gain = SoundSynth.IsMusic((Loop)i) ? musicVolume : effectsVolume;
            float target = paused ? 0f : targetVolume[i] * gain * masterVolume;
            AudioSource source = loops[i];
            source.volume = Mathf.MoveTowards(source.volume, target, dt * 2.5f);
            source.pitch = Mathf.Lerp(source.pitch, targetPitch[i], 1f - Mathf.Exp(-6f * dt));
        }
    }

    private void UpdateVehicleLoops()
    {
        if (!rover.enabled)
        {
            SetLoop(Loop.Motor, 0f);
            SetLoop(Loop.Gravel, 0f);
            SetLoop(Loop.Servo, 0f);
            SetLoop(Loop.Wind, 0.3f);
            return;
        }

        float speed = rover.SpeedKph;
        float moving = Mathf.Clamp01(speed / 5f);
        bool commanded = rover.PlayerSteering || rover.EmoteActive;
        SetLoop(Loop.Wind, 0.3f);
        SetLoop(Loop.Motor, moving * 0.38f + (commanded ? 0.1f : 0f), 0.75f + Mathf.Clamp01(speed / 6f) * 0.55f);

        bool sand = rover.CurrentSurfaceName == "Sand";
        bool rock = rover.CurrentSurfaceName == "Rock";
        float crunch = Mathf.Clamp01(speed / 4f) * (sand ? 0.22f : rock ? 0.45f : 0.35f);
        SetLoop(Loop.Gravel, crunch, (sand ? 0.7f : rock ? 1.15f : 1f) * (0.85f + moving * 0.25f));

        bool laser = arm != null && arm.LaserActive;
        if (armSource != null)
        {
            // Recorded arm sound: replayed back to back for as long as the joints keep moving,
            // quieter under emote music, and left to ring out naturally when they stop.
            bool taskMove = arm != null && arm.JointsMoving;
            bool emoteMove = arm != null && arm.EmoteMoving;
            if ((taskMove || emoteMove) && !armSource.isPlaying && Time.timeScale > 0f)
            {
                armSource.volume = (taskMove ? 0.9f : 0.45f) * effectsVolume * masterVolume;
                armSource.Play();
            }
            if (Time.timeScale == 0f && armSource.isPlaying) armSource.Stop();
            SetLoop(Loop.Servo, 0f);
        }
        else UpdateSynthArmSounds(laser);
        // The spectrometer laser reuses the beam hum, pitched up, unless the cutscene owns it.
        if (laser) SetLoop(Loop.BeamHum, 0.25f, 2.2f);
        else if (laserWasOn) SetLoop(Loop.BeamHum, 0f, 1f);
        laserWasOn = laser;
    }

    private void UpdateSynthArmSounds(bool laser)
    {
        bool armMoving = arm != null && arm.IsBusy;
        // Robotic arm: spin-up clunk when it starts, servo whirr while it moves, latch when it stows.
        if (armMoving && !armWasMoving) Play(Sfx.ArmStart, 0.8f);
        else if (!armMoving && armWasMoving) Play(Sfx.ArmStop, 0.8f);
        armWasMoving = armMoving;
        float servo = armMoving && !laser ? 0.35f : (arm != null && arm.EmoteMoving ? 0.18f : 0f); // softer under emote music
        SetLoop(Loop.Servo, servo, 1f);
    }

    private bool laserWasOn;
    private bool armWasMoving;
}
