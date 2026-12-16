using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>One-shot sound effects.</summary>
public enum Sfx
{
    Click, Error, WarningBeep, SignalLost, Whoosh, Puzzled, Found, BeamCharge, Land, Restored,
    Recover, ScanComplete, SampleStored, MissionComplete, MissionStart, Spin, Gong, CameraStatic, ArmStart, ArmStop,
    Chatter, Thruster
}

/// <summary>Looping sounds whose volume and pitch follow the game.</summary>
public enum Loop { Wind, Motor, Gravel, Static, BeamHum, Servo, Rotor, MusicDance, MusicShimmy, MusicMoonwalk, MusicSpin }

/// <summary>
/// Synthesises every sound in the game from code, so the project needs no audio files.
/// Effects use modern sound-design building blocks (resonant filters, FM bells, pads, risers,
/// sub drops and reverb) for a clean mission-control feel. The emote tracks are small
/// arrangements played by synthesised instruments: drums, slap bass, electric piano, plucked
/// guitar (Karplus-Strong), brass, strings, percussion and formant "voices".
/// Clips are generated once, on first use, and cached.
/// </summary>
public static partial class SoundSynth
{
    private const int Rate = 44100;
    private static readonly Dictionary<Sfx, AudioClip> Effects = new Dictionary<Sfx, AudioClip>();
    private static readonly Dictionary<Loop, AudioClip> Loops = new Dictionary<Loop, AudioClip>();

    public static bool IsMusic(Loop loop) => loop >= Loop.MusicDance;

    // Render* are pure (no Unity objects), so they can run on a worker thread; Store and Get
    // create the AudioClips and must run on the main thread.
    public static float[] Render(Sfx sfx) => Master(BuildEffect(sfx), 0.9f, 1.2f);
    public static float[] Render(Loop loop) => Master(BuildLoop(loop), 0.9f, IsMusic(loop) ? 1.8f : 1f);

    public static bool IsReady(Sfx sfx) => Effects.TryGetValue(sfx, out AudioClip clip) && clip != null;
    public static void Store(Sfx sfx, float[] samples) => Effects[sfx] = ToClip(sfx.ToString(), samples);
    public static AudioClip Store(Loop loop, float[] samples) => Loops[loop] = ToClip(loop + " Loop", samples);

    /// <summary>The effect's clip, rendered now if the background pre-render hasn't reached it yet.</summary>
    public static AudioClip Get(Sfx sfx)
    {
        if (!IsReady(sfx)) Store(sfx, Render(sfx));
        return Effects[sfx];
    }

    // ---- Effects ---------------------------------------------------------------------------

    private static float[] BuildEffect(Sfx sfx)
    {
        var rng = new System.Random((int)sfx * 7919 + 13);
        float[] b;
        switch (sfx)
        {
            case Sfx.Click:
                // Soft interface confirm: a glassy tick over a tiny low thump.
                b = Buffer(0.4f);
                FmBell(b, 0f, 2093f, 0.35f, 0.05f, 2f, 0.8f);
                Tone(b, 0f, 0.08f, 523f, 0.25f, 0.02f);
                Reverb(b, 0.15f);
                return b;

            case Sfx.Error:
                // Muted two-note "denied".
                b = Buffer(0.9f);
                Tone(b, 0f, 0.14f, 311f, 0.5f, 0.1f, 0.15f);
                Tone(b, 0.13f, 0.3f, 233f, 0.5f, 0.18f, 0.15f);
                Tone(b, 0f, 0.4f, 78f, 0.25f, 0.15f);
                LowPass(b, 2200f);
                Reverb(b, 0.2f);
                return b;

            case Sfx.WarningBeep:
                b = Buffer(0.8f);
                FmBell(b, 0f, 880f, 0.45f, 0.12f, 1f, 0.6f);
                FmBell(b, 0.1f, 1175f, 0.4f, 0.16f, 1f, 0.6f);
                Reverb(b, 0.25f);
                return b;

            case Sfx.SignalLost:
            {
                // Sub pulse, a pad collapsing downwards, and digital dropout stutters.
                b = Buffer(2.4f);
                Glide(b, 0f, 1.2f, 70f, 40f, 0.7f, 0.5f);
                SawPad(b, 0f, 1.3f, new[] { 57, 60, 64 }, 0.25f, 0.01f, 0.5f, t => Mathf.Lerp(2200f, 160f, Mathf.Sqrt(t / 1.3f)), detuneDrop: 7f);
                for (int k = 0; k < 5; k++) NoiseBurst(b, rng, 0.05f + k * 0.07f, 0.035f, 1500f + k * 300f, 2.5f, 0.35f);
                AddGrains(b, rng, 0.4f, 0.0015f, 0.5f, 1.6f);
                Reverb(b, 0.3f);
                return b;
            }

            case Sfx.Whoosh:
                // Cinematic swoosh: a resonant band of air sweeping up and away, with low rumble.
                b = Buffer(3.4f);
                NoiseSweep(b, rng, 0f, 3f, t => 220f * Mathf.Pow(14f, Mathf.Sin(t / 3f * Mathf.PI * 0.75f)), 1.2f, 0.7f,
                    t => Mathf.Pow(Mathf.Sin(t / 3f * Mathf.PI), 1.5f));
                Glide(b, 0f, 2.6f, 48f, 36f, 0.35f, 1.2f, attack: 0.6f);
                Reverb(b, 0.35f, 0.86f);
                return b;

            case Sfx.Puzzled:
                // The orbiter's synthetic "Hm? ...hmmm?"
                b = Buffer(1.6f);
                Voice(b, 0f, 0.22f, 64f, 63f, Vowel.Mm, Vowel.Mm, 0.5f, vibrato: 0f);
                Voice(b, 0.32f, 0.55f, 60f, 69f, Vowel.Uh, Vowel.Ee, 0.55f, vibrato: 0.2f);
                Reverb(b, 0.3f);
                return b;

            case Sfx.Chatter:
            {
                // Robot chatter while the orbiter hunts for the rover: "beep bee-beep... boop boop?"
                b = Buffer(2.2f);
                // (start, length, from Hz, to Hz): short chirps with little pitch bends.
                float[,] notes =
                {
                    { 0.00f, 0.11f, 1760f, 1760f }, { 0.16f, 0.06f, 2090f, 2200f }, { 0.24f, 0.08f, 1570f, 1900f },
                    { 0.48f, 0.16f, 880f, 830f }, { 0.70f, 0.20f, 700f, 520f },
                    { 1.10f, 0.07f, 1980f, 1980f }, { 1.20f, 0.07f, 2350f, 2350f }, { 1.40f, 0.26f, 900f, 1350f },
                };
                for (int k = 0; k < notes.GetLength(0); k++)
                {
                    int s = Index(notes[k, 0]), n = Index(notes[k, 1]);
                    double phase = 0;
                    for (int i = 0; i < n && s + i < b.Length; i++)
                    {
                        float t = i / (float)Rate, u = t / notes[k, 1];
                        phase += Mathf.Lerp(notes[k, 2], notes[k, 3], u) / Rate;
                        float env = Mathf.Clamp01(t / 0.004f) * Mathf.Clamp01((notes[k, 1] - t) / 0.012f);
                        // Soft square-ish wave: a sine plus a little third harmonic, for a chirpy droid tone.
                        float w = (float)(Math.Sin(2.0 * Math.PI * phase) + Math.Sin(6.0 * Math.PI * phase) * 0.25);
                        b[s + i] += w * 0.32f * env;
                    }
                }
                LowPass(b, 5000f);
                Reverb(b, 0.18f);
                return b;
            }

            case Sfx.Thruster:
                // Cold-gas attitude jet: a short, sharp hiss of gas with a soft pop at the start.
                b = Buffer(0.8f);
                NoiseSweep(b, rng, 0f, 0.45f, t => 4200f - t * 2000f, 1.1f, 0.55f,
                    t => Mathf.Clamp01(t / 0.01f) * Mathf.Exp(-t / 0.16f));
                Tone(b, 0f, 0.06f, 140f, 0.25f, 0.02f);
                Reverb(b, 0.12f);
                return b;

            case Sfx.Found:
                b = Buffer(1.6f);
                FmBell(b, 0f, Midi(88), 0.45f, 0.5f, 3.5f, 1.4f);
                FmBell(b, 0.07f, Midi(95), 0.4f, 0.6f, 3.5f, 1.2f);
                FmBell(b, 0.14f, Midi(100), 0.3f, 0.7f, 3.5f, 1f);
                Reverb(b, 0.35f);
                return b;

            case Sfx.BeamCharge:
            {
                // Riser: detuned saws climbing through an opening resonant filter, plus an air riser.
                b = Buffer(2.2f);
                float len = 1.7f;
                var svf = new Svf();
                double p1 = 0, p2 = 0, p3 = 0;
                for (int i = 0; i < Index(len); i++)
                {
                    float t = T(i), u = t / len;
                    float f = Mathf.Lerp(110f, 330f, u * u);
                    p1 += f / Rate; p2 += f * 1.006 / Rate; p3 += f * 0.497 / Rate;
                    float x = (Saw(p1) + Saw(p2) + Saw(p3) * 0.8f) / 2.8f;
                    svf.Run(x, 150f * Mathf.Pow(40f, u), 0.3f);
                    float env = Mathf.Clamp01(t / 0.2f) * Mathf.Clamp01((len - t) / 0.05f);
                    b[i] += svf.Low * env * 0.8f;
                }
                NoiseSweep(b, rng, 0f, len, t => 800f * Mathf.Pow(10f, t / len), 1f, 0.35f, t => (t / len) * (t / len));
                Reverb(b, 0.3f);
                return b;
            }

            case Sfx.Land:
                // Heavy impact: sub boom, a burst of grit and falling debris.
                b = Buffer(2f);
                Glide(b, 0f, 1f, 62f, 30f, 1f, 0.35f);
                NoiseBurst(b, rng, 0f, 0.4f, 700f, 0.8f, 0.7f, decay: 0.12f);
                AddGrains(b, rng, 0.05f, 0.004f, 0.5f, 0.6f);
                Saturate(b, 1.5f);
                Reverb(b, 0.3f);
                return b;

            case Sfx.Restored:
                // Warm "connected" swell with a rising bell triad.
                b = Buffer(2.8f);
                SawPad(b, 0f, 1.3f, new[] { 60, 64, 67, 71, 74 }, 0.18f, 0.15f, 0.7f, t => 1400f);
                FmBell(b, 0.1f, Midi(72), 0.35f, 0.7f, 3.5f, 1f);
                FmBell(b, 0.22f, Midi(79), 0.35f, 0.7f, 3.5f, 1f);
                FmBell(b, 0.34f, Midi(84), 0.4f, 0.9f, 3.5f, 1f);
                Reverb(b, 0.4f, 0.86f);
                return b;

            case Sfx.Recover:
                b = Buffer(1.2f);
                NoiseSweep(b, rng, 0f, 0.35f, t => 400f * Mathf.Pow(8f, t / 0.35f), 2f, 0.3f, t => Mathf.Sin(t / 0.35f * Mathf.PI));
                FmBell(b, 0.25f, Midi(88), 0.4f, 0.35f, 2f, 0.8f);
                Reverb(b, 0.25f);
                return b;

            case Sfx.ScanComplete:
            {
                // Data crunching blips, then a clean two-bell confirmation.
                b = Buffer(2f);
                int[] scale = { 79, 81, 84, 86, 88, 91 };
                for (int k = 0; k < 8; k++)
                    FmBell(b, k * 0.045f, Midi(scale[rng.Next(scale.Length)]), 0.12f, 0.04f, 2f, 0.5f);
                FmBell(b, 0.45f, Midi(79), 0.4f, 0.6f, 3.5f, 1f);
                FmBell(b, 0.45f, Midi(86), 0.3f, 0.6f, 3.5f, 1f);
                Reverb(b, 0.3f);
                return b;
            }

            case Sfx.SampleStored:
                // Latch clunk with a metallic ring, then a soft confirm.
                b = Buffer(1.6f);
                Tone(b, 0f, 0.15f, 90f, 0.7f, 0.06f);
                NoiseBurst(b, rng, 0f, 0.05f, 2500f, 1f, 0.5f, decay: 0.01f);
                FmBell(b, 0.01f, 1100f, 0.2f, 0.15f, 1.41f, 2f);
                FmBell(b, 0.3f, Midi(81), 0.35f, 0.5f, 3.5f, 1f);
                Reverb(b, 0.2f);
                return b;

            case Sfx.MissionComplete:
                // Triumphant swell: timpani hit, brass and strings, cascading bells.
                b = Buffer(5.5f);
                Glide(b, 0f, 1.2f, 75f, 55f, 0.8f, 0.45f);
                NoiseBurst(b, rng, 0f, 0.3f, 400f, 0.7f, 0.4f, decay: 0.08f);
                foreach (int n in new[] { 48, 55, 60, 64, 67 }) Brass(b, 0.05f, 3.4f, n, 0.12f, attack: 0.35f);
                SawPad(b, 0f, 3.6f, new[] { 60, 67, 72, 76, 79, 83 }, 0.08f, 0.6f, 1f, t => 2400f);
                int[] cascade = { 72, 76, 79, 84, 88, 91 };
                for (int k = 0; k < cascade.Length; k++) FmBell(b, 0.4f + k * 0.12f, Midi(cascade[k]), 0.25f, 1.2f, 3.5f, 1f);
                Reverb(b, 0.45f, 0.88f);
                return b;

            case Sfx.MissionStart:
                // "Systems online": a pad opening up, then two bells.
                b = Buffer(3f);
                SawPad(b, 0f, 1.6f, new[] { 50, 57, 62, 66, 69 }, 0.15f, 0.8f, 0.8f, t => Mathf.Lerp(300f, 2600f, Mathf.Clamp01(t / 1.4f)));
                Glide(b, 0f, 1.4f, 45f, 45f, 0.3f, 2f, attack: 0.8f);
                FmBell(b, 0.9f, Midi(74), 0.4f, 0.8f, 3.5f, 1f);
                FmBell(b, 1.05f, Midi(81), 0.4f, 1f, 3.5f, 1f);
                Reverb(b, 0.4f, 0.86f);
                return b;

            case Sfx.Spin:
                // Swirling whoosh and a slide whistle: "wheeee-oo!"
                b = Buffer(2.4f);
                NoiseSweep(b, rng, 0f, 1.8f, t => 600f * Mathf.Pow(5f, t / 1.8f) * (1f + 0.3f * Mathf.Sin(t * 60f)), 2f, 0.4f,
                    t => Mathf.Sin(t / 1.8f * Mathf.PI) * (0.6f + 0.4f * Mathf.Sin(t * 62f)));
                SlideWhistle(b, 0.1f, 0.9f, 72f, 91f, 0.35f);
                SlideWhistle(b, 1.05f, 0.55f, 91f, 79f, 0.3f);
                Reverb(b, 0.2f);
                return b;

            case Sfx.Gong:
            {
                // Big temple gong: a mallet thump, then inharmonic modes that beat against each
                // other. The high modes bloom in slowly (the gong "swells") and the pitch sags
                // slightly as the metal settles.
                b = Buffer(8f);
                float[] ratios = { 1f, 1.52f, 2.03f, 2.71f, 3.14f, 3.82f, 4.6f, 5.3f, 6.2f, 7.4f };
                const float baseFreq = 78f;
                for (int k = 0; k < ratios.Length; k++)
                {
                    float f = baseFreq * ratios[k];
                    float amp = 0.5f / (1f + k * 0.35f);
                    float decay = Mathf.Lerp(6.5f, 1.4f, k / (ratios.Length - 1f));
                    float bloom = Mathf.Lerp(0.005f, 0.5f, k / (ratios.Length - 1f));
                    double pa = 0, pb = 0;
                    for (int i = 0; i < b.Length; i++)
                    {
                        float t = T(i);
                        float sag = 1f + 0.012f * Mathf.Exp(-t / 0.6f);
                        pa += f * sag / Rate; pb += f * sag * 1.0035 / Rate; // close pair: slow beating shimmer
                        float env = (1f - Mathf.Exp(-t / bloom)) * Mathf.Exp(-t / decay);
                        b[i] += (float)(Math.Sin(2.0 * Math.PI * pa) + 0.7 * Math.Sin(2.0 * Math.PI * pb)) * amp * env;
                    }
                }
                NoiseBurst(b, rng, 0f, 0.2f, 220f, 0.9f, 1.2f, decay: 0.05f);
                Reverb(b, 0.35f, 0.88f);
                return b;
            }

            case Sfx.CameraStatic:
            {
                // Video feed powering up: harsh broadband static with crackle and dropouts,
                // a descending "tuning" chirp as it locks, then a clean confirm tone.
                b = Buffer(2.4f);
                var svf = new Svf();
                const float hiss = 1.35f;
                for (int i = 0; i < Index(hiss + 0.2f); i++)
                {
                    float t = T(i);
                    svf.Run(Noise(rng), 3000f + 1500f * Sine(7f, t), 0.6f);
                    float dropout = Mathf.Sin(t * 37f) > 0.92f ? 0.25f : 1f;
                    float env = Mathf.Clamp01(t / 0.03f) * Mathf.Clamp01((hiss + 0.2f - t) / 0.25f);
                    b[i] += (svf.Band * 0.8f + Noise(rng) * 0.35f) * dropout * env;
                }
                AddGrains(b, rng, 0f, 0.002f, 1.2f, 1.2f);
                NoiseSweep(b, rng, hiss - 0.35f, 0.45f, t => 5000f * Mathf.Pow(0.08f, t / 0.45f), 0.4f, 0.6f, t => Mathf.Sin(t / 0.45f * Mathf.PI));
                FmBell(b, hiss + 0.1f, Midi(86), 0.35f, 0.3f, 2f, 0.7f);
                Reverb(b, 0.15f);
                return b;
            }

            case Sfx.ArmStart:
                // Relay click, pneumatic hiss and a servo spinning up.
                b = Buffer(0.9f);
                NoiseBurst(b, rng, 0f, 0.02f, 3500f, 1f, 0.8f, decay: 0.003f);
                NoiseSweep(b, rng, 0.02f, 0.35f, t => 6000f, 1.2f, 0.25f, t => Mathf.Exp(-t / 0.12f));
                ServoGlide(b, 0.04f, 0.4f, 140f, 460f, 0.6f);
                Reverb(b, 0.12f);
                return b;

            case Sfx.ArmStop:
                // Servo winding down and a mechanical latch.
                b = Buffer(0.8f);
                ServoGlide(b, 0f, 0.32f, 460f, 110f, 0.55f);
                Tone(b, 0.3f, 0.12f, 95f, 0.6f, 0.04f);
                NoiseBurst(b, rng, 0.3f, 0.04f, 2800f, 1f, 0.7f, decay: 0.006f);
                Reverb(b, 0.12f);
                return b;
        }
        return Buffer(0.1f);
    }

    // ---- Loops -----------------------------------------------------------------------------

    private static float[] BuildLoop(Loop loop)
    {
        if (IsMusic(loop)) return BuildTrack(loop);

        var rng = new System.Random((int)loop * 104729 + 7);
        float seconds = loop switch { Loop.Wind => 6f, Loop.Static => 2f, Loop.Servo => 1f, _ => 2f };
        float fade = 0.25f;
        float[] b = Buffer(seconds + fade);

        switch (loop)
        {
            case Loop.Wind:
            {
                // Thin, gusty Martian wind: brown noise through a gentle low-pass.
                float brown = 0f;
                for (int i = 0; i < b.Length; i++)
                {
                    float t = T(i);
                    brown = Mathf.Clamp(brown + Noise(rng) * 0.04f, -1f, 1f) * 0.998f;
                    float gust = 0.55f + 0.3f * Mathf.Sin(2f * Mathf.PI * t / 6f) + 0.15f * Mathf.Sin(2f * Mathf.PI * t / 2f + 1f);
                    b[i] = brown * gust;
                }
                LowPass(b, 500f);
                break;
            }
            case Loop.Motor:
                // Smooth electric drive motor whine with gear mesh and a touch of hiss.
                for (int i = 0; i < b.Length; i++)
                {
                    float t = T(i);
                    float s = Sine(120f, t) + Sine(240f, t) * 0.4f + Sine(360f, t) * 0.12f;
                    s += Mathf.Sin(2f * Mathf.PI * 960f * t + 0.6f * Sine(120f, t)) * 0.22f;
                    b[i] = s * (0.9f + 0.1f * Sine(7f, t)) + Noise(rng) * 0.04f;
                }
                LowPass(b, 2500f);
                break;

            case Loop.Gravel:
                // Crunch of wheels on regolith: dense little grain impacts over soft noise.
                for (int i = 0; i < b.Length; i++) b[i] = Noise(rng) * 0.12f;
                AddGrains(b, rng, 0f, 0.006f, 1f, 0f);
                LowPass(b, 2600f);
                break;

            case Loop.Static:
            {
                // Radio static: band-limited hiss with crackle and slow warble.
                var svf = new Svf();
                for (int i = 0; i < b.Length; i++)
                {
                    float t = T(i);
                    svf.Run(Noise(rng), 1800f + 600f * Sine(0.5f, t), 1.2f);
                    b[i] = svf.Band * (0.75f + 0.25f * Sine(3f, t));
                }
                AddGrains(b, rng, 0f, 0.0008f, 1.2f, 0f);
                break;
            }
            case Loop.BeamHum:
            {
                // Deep sci-fi drone: detuned saws under a slowly breathing filter, sub and shimmer.
                var svf = new Svf();
                double p1 = 0, p2 = 0, p3 = 0;
                for (int i = 0; i < b.Length; i++)
                {
                    float t = T(i);
                    p1 += 55.0 / Rate; p2 += 55.4 / Rate; p3 += 110.3 / Rate;
                    svf.Run((Saw(p1) + Saw(p2) + Saw(p3) * 0.6f) / 2.6f, 650f + 350f * Sine(0.5f, t), 0.5f);
                    float shimmer = Mathf.Sin(2f * Mathf.PI * 880f * t + 1.5f * Sine(2f, t)) * 0.08f * (0.5f + 0.5f * Sine(1f, t));
                    b[i] = svf.Low * 0.9f + Sine(55f, t) * 0.5f + shimmer;
                }
                break;
            }
            case Loop.Servo:
            {
                // Robotic joint motors: a buzzy servo whine that steps between speeds as the
                // joints hand off ("whirr-zzt-whirr"), over gear chatter.
                float[] steps = { 300f, 300f, 420f, 380f, 380f, 520f, 460f, 340f, 340f, 440f, 500f, 360f, 300f, 400f, 470f, 330f };
                float stepLength = seconds / steps.Length;
                var svf = new Svf();
                double phase = 0;
                float freq = steps[0];
                for (int i = 0; i < b.Length; i++)
                {
                    float t = T(i);
                    float target = steps[Mathf.FloorToInt(t / stepLength) % steps.Length];
                    freq += (target - freq) * 0.0015f; // quick portamento between steps
                    phase += freq / Rate;
                    float buzz = 0.75f + 0.25f * Mathf.Sign(Sine(50f, t)); // PWM drive buzz
                    svf.Run(Saw(phase) * buzz, freq * 4f, 0.6f);
                    b[i] = svf.Low * 0.8f + (float)Math.Sin(2.0 * Math.PI * phase * 0.5) * 0.25f;
                }
                AddGrains(b, rng, 0f, 0.0025f, 0.35f, 0f);
                break;
            }
            case Loop.Rotor:
            {
                // Helicopter rotors in thin air: a fast blade-passage buzz (two rotors, two
                // blades each, slightly out of step) over filtered rotor-wash noise and a motor whine.
                var svf = new Svf();
                for (int i = 0; i < b.Length; i++)
                {
                    float t = T(i);
                    float chopA = Mathf.Pow(0.5f + 0.5f * Sine(84f, t), 6f);
                    float chopB = Mathf.Pow(0.5f + 0.5f * Sine(86.5f, t), 6f);
                    svf.Run(Noise(rng), 900f, 0.8f);
                    float wash = svf.Band * (0.35f + 0.9f * (chopA + chopB));
                    float thump = (chopA + chopB) * 0.35f * Sine(168f, t);
                    float whine = Sine(1260f, t) * 0.05f + Sine(2520f, t) * 0.02f;
                    b[i] = wash + thump + whine;
                }
                LowPass(b, 3200f);
                break;
            }
        }
        return Seamless(b, Index(fade));
    }

    // ---- Shared building blocks ------------------------------------------------------------

    private static float[] Buffer(float seconds) => new float[Mathf.Max(1, Index(seconds))];
    private static int Index(float seconds) => Mathf.RoundToInt(seconds * Rate);
    private static float T(int i) => i / (float)Rate;
    private static float Midi(float note) => 440f * Mathf.Pow(2f, (note - 69f) / 12f);
    private static float Noise(System.Random rng) => (float)(rng.NextDouble() * 2.0 - 1.0);
    private static float Sine(float f, float t) => Mathf.Sin(2f * Mathf.PI * f * t);
    private static float Saw(double phase) => (float)(2.0 * (phase - Math.Floor(phase)) - 1.0);
    private static float Alpha(float cutoff) => 1f - Mathf.Exp(-2f * Mathf.PI * cutoff / Rate);

    /// <summary>Chamberlin state-variable filter, run at 2x for stability at high cutoffs.</summary>
    private struct Svf
    {
        public float Low, Band, High;

        public void Run(float x, float cutoff, float damping)
        {
            float f = 2f * Mathf.Sin(Mathf.PI * Mathf.Clamp(cutoff, 10f, Rate * 0.24f) / (2f * Rate));
            for (int k = 0; k < 2; k++)
            {
                Low += f * Band;
                High = x - Low - damping * Band;
                Band += f * High;
            }
        }
    }

    /// <summary>Plain sine tone with a short attack and exponential decay.</summary>
    private static void Tone(float[] b, float start, float length, float freq, float amp, float decay, float harmonic = 0f)
    {
        int s = Index(start), n = Index(length);
        for (int i = 0; i < n && s + i < b.Length; i++)
        {
            float t = i / (float)Rate;
            float env = Mathf.Clamp01(t / 0.004f) * Mathf.Exp(-t / decay) * Mathf.Clamp01((length - t) / 0.02f);
            b[s + i] += (Sine(freq, t) + Sine(freq * 2f, t) * harmonic) * amp * env;
        }
    }

    /// <summary>Sine glide (sub drops, booms).</summary>
    private static void Glide(float[] b, float start, float length, float from, float to, float amp, float decay, float attack = 0.004f)
    {
        int s = Index(start), n = Index(length);
        double phase = 0;
        for (int i = 0; i < n && s + i < b.Length; i++)
        {
            float t = i / (float)Rate, u = t / length;
            phase += Mathf.Lerp(from, to, Mathf.Sqrt(u)) / Rate;
            float env = Mathf.Clamp01(t / attack) * Mathf.Exp(-t / decay) * Mathf.Clamp01((length - t) / 0.05f);
            b[s + i] += (float)Math.Sin(2.0 * Math.PI * phase) * amp * env;
        }
    }

    /// <summary>Buzzy servo motor changing speed: filtered saw with PWM-style drive buzz.</summary>
    private static void ServoGlide(float[] b, float start, float length, float from, float to, float amp)
    {
        int s = Index(start), n = Index(length);
        var svf = new Svf();
        double phase = 0;
        for (int i = 0; i < n && s + i < b.Length; i++)
        {
            float t = i / (float)Rate, u = t / length;
            float f = Mathf.Lerp(from, to, Mathf.SmoothStep(0f, 1f, u));
            phase += f / Rate;
            float buzz = 0.75f + 0.25f * Mathf.Sign(Sine(50f, t));
            svf.Run(Saw(phase) * buzz, f * 4f, 0.6f);
            float env = Mathf.Clamp01(t / 0.02f) * Mathf.Clamp01((length - t) / 0.06f);
            b[s + i] += svf.Low * amp * env;
        }
    }

    /// <summary>FM bell: a clean modern chime whose brightness decays faster than its body.</summary>
    private static void FmBell(float[] b, float start, float freq, float amp, float decay, float ratio, float index)
    {
        int s = Index(start), n = Index(decay * 6f + 0.05f);
        for (int i = 0; i < n && s + i < b.Length; i++)
        {
            float t = i / (float)Rate;
            float mod = index * Mathf.Exp(-t / (decay * 0.35f)) * Sine(freq * ratio, t);
            b[s + i] += Mathf.Sin(2f * Mathf.PI * freq * t + mod) * amp * Mathf.Exp(-t / decay) * Mathf.Clamp01(t / 0.002f);
        }
    }

    /// <summary>Band of filtered noise whose centre and level follow curves over time.</summary>
    private static void NoiseSweep(float[] b, System.Random rng, float start, float length, Func<float, float> cutoff,
        float damping, float amp, Func<float, float> envelope)
    {
        int s = Index(start), n = Index(length);
        var svf = new Svf();
        for (int i = 0; i < n && s + i < b.Length; i++)
        {
            float t = i / (float)Rate;
            svf.Run(Noise(rng), cutoff(t), damping);
            b[s + i] += svf.Band * amp * envelope(t);
        }
    }

    private static void NoiseBurst(float[] b, System.Random rng, float start, float length, float centre, float damping,
        float amp, float decay = 0.02f)
    {
        int s = Index(start), n = Index(length);
        var svf = new Svf();
        for (int i = 0; i < n && s + i < b.Length; i++)
        {
            float t = i / (float)Rate;
            svf.Run(Noise(rng), centre, damping);
            b[s + i] += svf.Band * amp * Mathf.Exp(-t / decay) * Mathf.Clamp01((length - t) / 0.005f);
        }
    }

    /// <summary>
    /// Detuned-saw pad or stab: chord <paramref name="notes"/> with attack/release, through a
    /// low-pass following <paramref name="cutoff"/>(time). Optional downward pitch drop in semitones.
    /// </summary>
    private static void SawPad(float[] b, float start, float length, int[] notes, float amp, float attack, float release,
        Func<float, float> cutoff, float detuneDrop = 0f)
    {
        int s = Index(start), n = Index(length + release);
        var svf = new Svf();
        var phases = new double[notes.Length * 3];
        for (int i = 0; i < n && s + i < b.Length; i++)
        {
            float t = i / (float)Rate;
            float drop = detuneDrop * Mathf.Clamp01(t / length);
            float x = 0f;
            for (int k = 0; k < notes.Length; k++)
            {
                float f = Midi(notes[k] - drop);
                phases[k * 3] += f / Rate;
                phases[k * 3 + 1] += f * 1.0058 / Rate;
                phases[k * 3 + 2] += f * 0.9942 / Rate;
                x += Saw(phases[k * 3]) + Saw(phases[k * 3 + 1]) + Saw(phases[k * 3 + 2]);
            }
            svf.Run(x / (notes.Length * 3f), cutoff(t), 0.9f);
            float env = Mathf.Clamp01(t / Mathf.Max(attack, 0.002f)) * (t < length ? 1f : Mathf.Exp(-(t - length) / (release * 0.35f)));
            b[s + i] += svf.Low * amp * env * notes.Length * 0.6f;
        }
    }

    /// <summary>Crossfades the extra tail into the head so the clip loops without a click.</summary>
    private static float[] Seamless(float[] b, int fade)
    {
        int n = b.Length - fade;
        var result = new float[n];
        Array.Copy(b, result, n);
        for (int i = 0; i < fade; i++)
        {
            float w = i / (float)fade;
            result[i] = b[i] * w + b[n + i] * (1f - w);
        }
        return result;
    }

    /// <summary>Wraps everything after <paramref name="length"/> (ringing notes, reverb) back onto the start.</summary>
    private static float[] Wrap(float[] b, int length)
    {
        var result = new float[length];
        Array.Copy(b, result, length);
        for (int i = length; i < b.Length; i++) result[(i - length) % length] += b[i];
        return result;
    }

    private static void LowPass(float[] b, float cutoff)
    {
        float a = Alpha(cutoff), y = 0f;
        for (int i = 0; i < b.Length; i++) b[i] = y += a * (b[i] - y);
    }

    private static void Saturate(float[] b, float drive)
    {
        float k = (float)Math.Tanh(drive);
        float peak = 1e-5f;
        foreach (float v in b) peak = Mathf.Max(peak, Mathf.Abs(v));
        for (int i = 0; i < b.Length; i++) b[i] = (float)Math.Tanh(drive * b[i] / peak) / k * peak;
    }

    /// <summary>Scattered tiny impacts (gravel crunch, crackle, debris).</summary>
    private static void AddGrains(float[] b, System.Random rng, float start, float density, float amp, float decayOver)
    {
        int s = Index(start);
        for (int i = s; i < b.Length; i++)
        {
            float fall = decayOver > 0f ? Mathf.Exp(-(i - s) / (float)Rate / decayOver) : 1f;
            if (rng.NextDouble() >= density * fall) continue;
            float a = amp * (0.3f + 0.7f * (float)rng.NextDouble()) * (rng.NextDouble() < 0.5 ? -1f : 1f);
            int len = 20 + rng.Next(80);
            for (int k = 0; k < len && i + k < b.Length; k++)
                b[i + k] += a * Mathf.Exp(-k / (len * 0.25f)) * (k % 2 == 0 ? 1f : -0.6f);
        }
    }

    /// <summary>Small Freeverb-style room: parallel damped combs into series all-passes.</summary>
    private static void Reverb(float[] b, float wet, float room = 0.82f, float damp = 0.3f)
    {
        int[] combLengths = { 1116, 1188, 1277, 1356, 1422, 1491 };
        int[] allpassLengths = { 556, 441, 341 };
        var combs = new float[combLengths.Length][];
        var combIndex = new int[combLengths.Length];
        var combFilter = new float[combLengths.Length];
        for (int c = 0; c < combs.Length; c++) combs[c] = new float[combLengths[c]];
        var aps = new float[allpassLengths.Length][];
        var apIndex = new int[allpassLengths.Length];
        for (int a = 0; a < aps.Length; a++) aps[a] = new float[allpassLengths[a]];

        for (int i = 0; i < b.Length; i++)
        {
            float input = b[i] * 0.12f, output = 0f;
            for (int c = 0; c < combs.Length; c++)
            {
                float y = combs[c][combIndex[c]];
                combFilter[c] = y * (1f - damp) + combFilter[c] * damp;
                combs[c][combIndex[c]] = input + combFilter[c] * room;
                combIndex[c] = (combIndex[c] + 1) % combs[c].Length;
                output += y;
            }
            for (int a = 0; a < aps.Length; a++)
            {
                float stored = aps[a][apIndex[a]];
                float y = stored - output;
                aps[a][apIndex[a]] = output + stored * 0.5f;
                apIndex[a] = (apIndex[a] + 1) % aps[a].Length;
                output = y;
            }
            b[i] += output * wet * 3f;
        }
    }

    /// <summary>Normalise, then gentle saturation to glue and lift the quieter parts.</summary>
    private static float[] Master(float[] b, float peak, float drive)
    {
        float max = 1e-5f;
        foreach (float v in b) max = Mathf.Max(max, Mathf.Abs(v));
        float k = (float)Math.Tanh(drive);
        for (int i = 0; i < b.Length; i++) b[i] = (float)Math.Tanh(drive * b[i] / max) / k * peak;
        return b;
    }

    private static AudioClip ToClip(string name, float[] samples)
    {
        AudioClip clip = AudioClip.Create(name, samples.Length, 1, Rate, false);
        clip.SetData(samples, 0);
        return clip;
    }
}
