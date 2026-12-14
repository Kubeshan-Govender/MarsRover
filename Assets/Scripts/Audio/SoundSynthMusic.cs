using System;
using UnityEngine;

/// <summary>Synthesised instruments and the three emote tracks.</summary>
public static partial class SoundSynth
{
    // ---- The tracks --------------------------------------------------------------------------

    private static float[] BuildTrack(Loop loop)
    {
        var rng = new System.Random((int)loop * 31337 + 1);
        float bpm = TrackBpm(loop);
        float beat = 60f / bpm, barLength = beat * 4f, length = barLength * 4f;
        float[] b = Buffer(length + 3f);

        switch (loop)
        {
            case Loop.MusicDance: Disco(b, rng, beat); Reverb(b, 0.18f, 0.8f); break;
            case Loop.MusicShimmy: RockAndRoll(b, rng, beat); Reverb(b, 0.24f, 0.82f); break;
            case Loop.MusicSpin: HiEnergy(b, rng, beat); Reverb(b, 0.22f, 0.84f); break;
            default: Moonwalk(b, rng, beat); Reverb(b, 0.13f, 0.78f); break;
        }
        return Wrap(b, Index(length));
    }

    /// <summary>Tempo of each emote track; every track is exactly four bars long.</summary>
    public static float TrackBpm(Loop loop) => loop switch
    {
        Loop.MusicShimmy => 150f,
        Loop.MusicMoonwalk => 117f,
        Loop.MusicSpin => 130f,
        _ => 120f
    };

    /// <summary>
    /// "Spin": 80s hi-NRG synth-pop at 130 bpm (Dm - Bb - C - A). A galloping octave
    /// sequencer bass, four-on-the-floor kick with a big reverb snare, a sparkling arpeggio,
    /// chord stabs, a brassy synth hook, and slide-whistle "wheee"s for every spin.
    /// </summary>
    private static void HiEnergy(float[] b, System.Random rng, float beat)
    {
        float s16 = beat / 4f, bar = beat * 4f;
        int[] roots = { 38, 34, 36, 33 };
        int[][] chords = { new[] { 62, 65, 69 }, new[] { 58, 62, 65 }, new[] { 60, 64, 67 }, new[] { 61, 64, 69 } };

        for (int m = 0; m < 4; m++)
        {
            float t0 = m * bar;
            for (int q = 0; q < 4; q++)
            {
                float t = t0 + q * beat;
                Drum(b, rng, t, DrumKind.Kick, 0.95f);
                if (q % 2 == 1) { Drum(b, rng, t, DrumKind.Snare, 0.55f); Drum(b, rng, t, DrumKind.Clap, 0.35f); }
                Drum(b, rng, t + beat * 0.5f, DrumKind.OpenHat, 0.18f);
            }
            for (int s = 0; s < 16; s++) Drum(b, rng, t0 + s * s16, DrumKind.ClosedHat, s % 2 == 0 ? 0.1f : 0.06f);

            // Galloping sequencer bass: low-high-high on every beat.
            for (int s = 0; s < 16; s++)
            {
                int step = s % 4;
                if (step == 3) continue;
                Bass(b, t0 + s * s16, s16 * 0.85f, roots[m] + (step == 0 ? 0 : 12), step == 0 ? 0.6f : 0.42f, pluck: 0.05f);
            }

            // Sparkling 16th arpeggio up and down the chord, an octave up.
            int[] arp = { 0, 1, 2, 1 };
            for (int s = 0; s < 16; s++)
            {
                int n = chords[m][arp[s % 4]] + 12 + (s >= 8 ? 12 : 0);
                SawPad(b, t0 + s * s16, s16 * 0.5f, new[] { n }, 0.05f, 0.003f, 0.05f, t => 4200f);
            }

            // Big chord stab on the downbeat.
            SawPad(b, t0, beat * 0.9f, chords[m], 0.1f, 0.005f, 0.25f, t => Mathf.Lerp(5000f, 1500f, Mathf.Clamp01(t / 0.4f)));
            SlideWhistle(b, t0 + 0.05f, beat * 1.2f, 74f, 93f, 0.16f, breath: 0.02f); // "wheee!"
        }

        // The hook: (bar, sixteenth, note, length in sixteenths).
        int[,] hook =
        {
            { 0, 0, 74, 3 }, { 0, 4, 77, 2 }, { 0, 6, 76, 2 }, { 0, 8, 74, 4 }, { 0, 12, 72, 2 }, { 0, 14, 74, 2 },
            { 1, 0, 70, 3 }, { 1, 4, 74, 2 }, { 1, 6, 77, 2 }, { 1, 8, 81, 6 },
            { 2, 0, 79, 3 }, { 2, 4, 76, 2 }, { 2, 6, 72, 2 }, { 2, 8, 76, 4 }, { 2, 12, 79, 4 },
            { 3, 0, 81, 4 }, { 3, 4, 79, 2 }, { 3, 6, 76, 2 }, { 3, 8, 73, 8 }
        };
        for (int k = 0; k < hook.GetLength(0); k++)
            Brass(b, hook[k, 0] * bar + hook[k, 1] * s16, hook[k, 3] * s16 * 0.9f, hook[k, 2], 0.16f, vibrato: 0.15f);

        Voice(b, 2 * bar + 14 * s16, 0.4f, 76f, 84f, Vowel.Oo, Vowel.Ah, 0.4f, scoop: 1f); // "Whoa!"
    }

    /// <summary>
    /// "Shimmy": a 60s dance-craze rock-and-roll stomp at 150 bpm (C - C - F - G). Backbeat
    /// drums with handclaps, a boogie walking bass, twangy guitar licks, honking sax,
    /// "ooh" backing vocals and a couple of "Hey!"s.
    /// </summary>
    private static void RockAndRoll(float[] b, System.Random rng, float beat)
    {
        float e8 = beat / 2f, bar = beat * 4f;
        int[] roots = { 36, 36, 41, 43 };
        int[] boogie = { 0, 4, 7, 9, 10, 9, 7, 4 }; // the classic walking-boogie shape over each chord
        int[][] oohs = { new[] { 64, 67, 72 }, new[] { 64, 67, 72 }, new[] { 65, 69, 72 }, new[] { 62, 67, 71 } };

        for (int m = 0; m < 4; m++)
        {
            float t0 = m * bar;
            for (int q = 0; q < 4; q++)
            {
                float t = t0 + q * beat;
                if (q % 2 == 0) Drum(b, rng, t, DrumKind.Kick, 0.8f);
                else { Drum(b, rng, t, DrumKind.Snare, 0.6f); Drum(b, rng, t, DrumKind.Clap, 0.4f); }
                Drum(b, rng, t, DrumKind.ClosedHat, 0.14f);
                Drum(b, rng, t + e8, DrumKind.ClosedHat, 0.09f);
                Drum(b, rng, t, DrumKind.Shaker, 0.08f);
            }

            for (int e = 0; e < 8; e++)
                Bass(b, t0 + e * e8, e8 * 0.85f, roots[m] + boogie[e], 0.5f, pluck: 0.1f);

            // Backing singers: a soft "oooh" under each bar.
            foreach (int n in oohs[m])
                Voice(b, t0, bar * 0.92f, n, n, Vowel.Oo, Vowel.Oo, 0.09f, vibrato: 0.2f);
        }

        // Twangy guitar licks: (bar, eighth, note).
        int[,] lick =
        {
            { 0, 0, 67 }, { 0, 1, 70 }, { 0, 2, 72 }, { 0, 4, 75 }, { 0, 5, 76 }, { 0, 6, 72 },
            { 1, 0, 67 }, { 1, 1, 70 }, { 1, 2, 72 }, { 1, 3, 72 }, { 1, 6, 79 }, { 1, 7, 76 },
            { 2, 0, 72 }, { 2, 1, 75 }, { 2, 2, 77 }, { 2, 4, 80 }, { 2, 5, 81 }, { 2, 6, 77 },
            { 3, 0, 79 }, { 3, 2, 77 }, { 3, 3, 74 }, { 3, 4, 71 }, { 3, 6, 67 }
        };
        for (int k = 0; k < lick.GetLength(0); k++)
            Pluck(b, rng, lick[k, 0] * bar + lick[k, 1] * e8, Midi(lick[k, 2]), 0.42f, 0.35f, 0.85f);

        // Honking tenor sax answers.
        Brass(b, bar + 4 * e8, e8 * 1.6f, 55, 0.22f, attack: 0.02f, fall: 3f);
        Brass(b, bar + 6 * e8, e8 * 1.6f, 55, 0.22f, attack: 0.02f, fall: 3f);
        Brass(b, 3 * bar + 4 * e8, e8 * 3.5f, 59, 0.24f, attack: 0.02f, fall: 7f);

        Voice(b, bar + 7 * e8, 0.2f, 78f, 72f, Vowel.Eh, Vowel.Eh, 0.45f);     // "Hey!"
        Voice(b, 3 * bar + 7 * e8, 0.2f, 79f, 73f, Vowel.Eh, Vowel.Eh, 0.45f); // "Hey!"
    }

    /// <summary>
    /// "Dance": disco-funk at 120 bpm over Dm9 - G13 - Cmaj9 - A7. Four-on-the-floor drums,
    /// octave-jumping slap bass, chicken-scratch guitar, electric piano, brass stabs, a
    /// cowbell break and a couple of vocal shouts.
    /// </summary>
    private static void Disco(float[] b, System.Random rng, float beat)
    {
        float s16 = beat / 4f, bar = beat * 4f;
        int[] roots = { 38, 43, 36, 33 };
        int[][] guitar = { new[] { 65, 69, 72, 76 }, new[] { 65, 71, 76 }, new[] { 64, 67, 71, 74 }, new[] { 67, 73, 76 } };
        int[][] keys = { new[] { 57, 60, 64, 65 }, new[] { 53, 59, 64 }, new[] { 52, 55, 59, 62 }, new[] { 55, 61, 64, 67 } };

        for (int m = 0; m < 4; m++)
        {
            float t0 = m * bar;
            for (int q = 0; q < 4; q++)
            {
                float t = t0 + q * beat;
                Drum(b, rng, t, DrumKind.Kick, 0.9f);
                if (q % 2 == 1) { Drum(b, rng, t, DrumKind.Clap, 0.45f); Drum(b, rng, t, DrumKind.Snare, 0.3f); }
                Drum(b, rng, t + beat * 0.5f, DrumKind.OpenHat, 0.22f);
                if (m >= 2) Drum(b, rng, t, DrumKind.Cowbell, 0.22f); // more cowbell
            }
            for (int s = 0; s < 16; s++)
                if (s % 4 != 2) Drum(b, rng, t0 + s * s16, DrumKind.ClosedHat, s % 2 == 0 ? 0.12f : 0.06f);

            // Octave disco bass, with a ghost note and a slide back home at the end.
            int r = roots[m];
            for (int e = 0; e < 8; e++)
            {
                float t = t0 + e * 2f * s16;
                if (m == 3 && e == 7) Bass(b, t, 0.24f, 37, 0.55f, slideTo: 38);
                else Bass(b, t, 0.2f, r + (e % 2 == 1 ? 12 : 0), e % 2 == 0 ? 0.55f : 0.45f);
                if (e == 4) Bass(b, t + s16, 0.08f, r + 12, 0.25f);
            }

            // Chicken-scratch guitar: open strums on the offbeats, muted scratches between.
            for (int s = 0; s < 16; s++)
            {
                float t = t0 + s * s16;
                if (s % 4 == 2) Strum(b, rng, t, guitar[m], 0.2f, 0.18f);
                else if (s % 2 == 1) Strum(b, rng, t, guitar[m], 0.1f, 0.025f);
            }

            foreach (int n in keys[m])
            {
                EPiano(b, t0 + 3 * s16, 0.3f, n, 0.15f);
                EPiano(b, t0 + 10 * s16, 0.7f, n, 0.15f);
            }
            int[] padNotes = Array.ConvertAll(keys[m], n => n + 12);
            SawPad(b, t0, bar, padNotes, 0.03f, 0.2f, 0.3f, t => 1800f);
        }

        // Brass: stabs, then a cheeky riff that falls off the last note.
        foreach (int n in new[] { 62, 65, 69, 74 }) Brass(b, 0f, 0.14f, n, 0.13f);
        foreach (int n in new[] { 65, 71, 74, 77 }) Brass(b, bar + 14 * s16, 0.16f, n, 0.13f);
        float r3 = 3 * bar;
        Brass(b, r3 + 8 * s16, 0.1f, 69, 0.2f);
        Brass(b, r3 + 10 * s16, 0.1f, 72, 0.2f);
        Brass(b, r3 + 12 * s16, 0.1f, 74, 0.2f);
        Brass(b, r3 + 14 * s16, 0.4f, 76, 0.22f, fall: 6f);

        // Shouts.
        Voice(b, beat, 0.28f, 79f, 73f, Vowel.Ah, Vowel.Oo, 0.5f);                 // "Ow!"
        Voice(b, 2 * bar, 0.5f, 72f, 84f, Vowel.Oo, Vowel.Oo, 0.45f, scoop: 1f);   // "Woooo!"
    }

    /// <summary>
    /// "Moonwalk": a tight, dry mid-tempo groove at 117 bpm in A minor, in the spirit of
    /// 80s pop-funk: drum machine with claps and finger snaps, a staccato synth bass,
    /// string-synth stabs, a little electric piano riff and falsetto ad-libs
    /// ("hee-hee!", "hoo!", "ow!"), plus a smooth sliding swoosh for the glide.
    /// </summary>
    private static void Moonwalk(float[] b, System.Random rng, float beat)
    {
        float s16 = beat / 4f, bar = beat * 4f;
        int[][] bass =
        {
            new[] { 33, 33, 40, 33, 36, 33, 31, 33 },
            new[] { 33, 33, 40, 33, 36, 38, 40, 36 },
            new[] { 29, 29, 36, 29, 33, 29, 28, 29 },
            new[] { 31, 31, 38, 31, 35, 38, 40, 43 }
        };
        int[][] chords = { new[] { 57, 60, 64, 67 }, new[] { 57, 60, 64, 67 }, new[] { 53, 57, 60, 64 }, new[] { 55, 59, 62, 67 } };

        for (int m = 0; m < 4; m++)
        {
            float t0 = m * bar;
            Drum(b, rng, t0, DrumKind.Kick, 0.95f);
            Drum(b, rng, t0 + 8 * s16, DrumKind.Kick, 0.9f);
            if (m % 2 == 1) Drum(b, rng, t0 + 10 * s16, DrumKind.Kick, 0.6f);
            foreach (int s in new[] { 4, 12 })
            {
                Drum(b, rng, t0 + s * s16, DrumKind.Snare, 0.45f);
                Drum(b, rng, t0 + s * s16, DrumKind.Clap, 0.25f);
                Drum(b, rng, t0 + s * s16, DrumKind.Snap, 0.35f);
            }
            for (int s = 0; s < 16; s++)
            {
                Drum(b, rng, t0 + s * s16, DrumKind.ClosedHat, s % 2 == 0 ? 0.14f : 0.05f);
                Drum(b, rng, t0 + s * s16, DrumKind.Shaker, s % 2 == 1 ? 0.08f : 0.04f);
            }

            for (int e = 0; e < 8; e++)
                Bass(b, t0 + e * 2f * s16, 0.15f, bass[m][e], e % 2 == 0 ? 0.6f : 0.5f, pluck: 0.06f);

            SawPad(b, t0 + 2 * s16, 0.1f, chords[m], 0.09f, 0.004f, 0.08f, t => 2800f);
            SawPad(b, t0 + 10 * s16, 0.1f, chords[m], 0.09f, 0.004f, 0.08f, t => 2800f);
            if (m == 3) SawPad(b, t0 + 13 * s16, 0.25f, chords[m], 0.1f, 0.004f, 0.12f, t => 3000f);
        }

        // Ad-libs.
        Voice(b, 13 * s16, 0.11f, 86f, 90f, Vowel.Ee, Vowel.Ee, 0.38f, vibrato: 0f);    // "hee-
        Voice(b, 15 * s16, 0.14f, 88f, 92f, Vowel.Ee, Vowel.Ee, 0.4f, vibrato: 0f);     //  -hee!"
        Voice(b, bar + 8 * s16, 0.34f, 75f, 81f, Vowel.Oo, Vowel.Oo, 0.45f, scoop: 1f);  // "Hoo!"
        Voice(b, 3 * bar, 0.32f, 81f, 74f, Vowel.Ah, Vowel.Oo, 0.5f);                    // "Ow!"

        // The glide: a smooth filtered swoosh across bar 3, with a little piano riff.
        float g = 2 * bar;
        NoiseSweep(b, rng, g, beat * 2f, t => 400f * Mathf.Pow(6f, t / (beat * 2f)), 1.5f, 0.25f,
            t => Mathf.Sin(t / (beat * 2f) * Mathf.PI));
        EPiano(b, g, 0.3f, 76, 0.16f);
        EPiano(b, g + 3 * s16, 0.3f, 74, 0.16f);
        EPiano(b, g + 6 * s16, 0.4f, 72, 0.16f);
        float h = 3 * bar;
        EPiano(b, h + 4 * s16, 0.25f, 71, 0.15f);
        EPiano(b, h + 7 * s16, 0.25f, 72, 0.15f);
        EPiano(b, h + 10 * s16, 0.25f, 74, 0.15f);
        EPiano(b, h + 13 * s16, 0.35f, 76, 0.15f);
    }

    // ---- Instruments ---------------------------------------------------------------------------

    private enum Vowel { Ah, Ee, Oo, Uh, Eh, Mm }

    // Formant frequencies (F1, F2, F3) for each vowel.
    private static readonly Vector3[] Formants =
    {
        new Vector3(730f, 1090f, 2440f), new Vector3(270f, 2290f, 3010f), new Vector3(300f, 870f, 2240f),
        new Vector3(600f, 1170f, 2390f), new Vector3(530f, 1840f, 2480f), new Vector3(250f, 900f, 2200f)
    };

    /// <summary>
    /// Formant "voice": a buzzy source through three vowel resonances, gliding from one pitch
    /// and vowel to another. <paramref name="buzz"/> roughens the source (kazoo);
    /// <paramref name="scoop"/> starts each note that many semitones flat and slides up.
    /// </summary>
    private static void Voice(float[] b, float start, float length, float fromMidi, float toMidi, Vowel a, Vowel z,
        float amp, float vibrato = 0.35f, float buzz = 0f, float scoop = 0f)
    {
        var rng = new System.Random(Index(start) + (int)fromMidi);
        int s = Index(start), n = Index(length + 0.12f);
        Svf f1 = new Svf(), f2 = new Svf(), f3 = new Svf();
        double phase = 0;
        for (int i = 0; i < n && s + i < b.Length; i++)
        {
            float t = i / (float)Rate, u = Mathf.Clamp01(t / length);
            float pitch = Mathf.Lerp(fromMidi, toMidi, Mathf.SmoothStep(0f, 1f, u))
                - scoop * Mathf.Exp(-t / 0.04f)
                + vibrato * Mathf.Sin(2f * Mathf.PI * 5.5f * t) * Mathf.Clamp01((t - 0.08f) / 0.1f);
            phase += Midi(pitch) / Rate;
            float src = Saw(phase) * (1f + buzz * Noise(rng)) + Noise(rng) * 0.04f;
            Vector3 f = Vector3.Lerp(Formants[(int)a], Formants[(int)z], u);
            f1.Run(src, f.x, 0.14f);
            f2.Run(src, f.y, 0.12f);
            f3.Run(src, f.z, 0.1f);
            float voice = f1.Band * 0.14f + f2.Band * 0.07f + f3.Band * 0.035f;
            float env = Mathf.Clamp01(t / 0.02f) * (t < length ? 1f : Mathf.Exp(-(t - length) / 0.03f));
            b[s + i] += voice * amp * env * 2.5f;
        }
    }

    private static void SlideWhistle(float[] b, float start, float length, float fromMidi, float toMidi, float amp, float breath = 0.05f)
    {
        var rng = new System.Random(Index(start));
        int s = Index(start), n = Index(length + 0.05f);
        double phase = 0;
        float air = 0f;
        for (int i = 0; i < n && s + i < b.Length; i++)
        {
            float t = i / (float)Rate, u = Mathf.Clamp01(t / length);
            phase += Midi(Mathf.Lerp(fromMidi, toMidi, Mathf.SmoothStep(0f, 1f, u)) + 0.15f * Mathf.Sin(t * 35f)) / Rate;
            air += 0.2f * (Noise(rng) - air);
            float tone = (float)(Math.Sin(2.0 * Math.PI * phase) + 0.08 * Math.Sin(4.0 * Math.PI * phase));
            float env = Mathf.Clamp01(t / 0.03f) * Mathf.Clamp01((length + 0.05f - t) / 0.06f);
            b[s + i] += (tone + air * breath * 10f) * amp * env;
        }
    }

    /// <summary>Synth brass section: detuned saws through a filter that blooms on the attack.</summary>
    private static void Brass(float[] b, float start, float length, int midi, float amp, float attack = 0.03f,
        float fall = 0f, float vibrato = 0f)
    {
        int s = Index(start), n = Index(length + 0.1f);
        var svf = new Svf();
        double p1 = 0, p2 = 0, p3 = 0;
        for (int i = 0; i < n && s + i < b.Length; i++)
        {
            float t = i / (float)Rate, u = Mathf.Clamp01(t / length);
            float pitch = midi - fall * Mathf.SmoothStep(0f, 1f, (u - 0.45f) / 0.55f)
                + vibrato * Mathf.Sin(2f * Mathf.PI * 5f * t) * Mathf.Clamp01((t - 0.2f) / 0.2f);
            float f = Midi(pitch);
            p1 += f / Rate; p2 += f * 1.004 / Rate; p3 += f * 0.996 / Rate;
            float a = Mathf.Clamp01(t / attack);
            svf.Run((Saw(p1) + Saw(p2) + Saw(p3)) / 3f, 350f + 3400f * a * (0.7f + 0.3f * Mathf.Exp(-t / 0.15f)), 0.8f);
            float env = a * (t < length ? 1f : Mathf.Exp(-(t - length) / 0.03f));
            b[s + i] += svf.Low * amp * env * 2f;
        }
    }

    /// <summary>FM electric piano with a bell-like tine and gentle tremolo.</summary>
    private static void EPiano(float[] b, float start, float length, int midi, float amp)
    {
        float freq = Midi(midi);
        int s = Index(start), n = Index(length + 0.15f);
        for (int i = 0; i < n && s + i < b.Length; i++)
        {
            float t = i / (float)Rate;
            float index = 1.6f * Mathf.Exp(-t / 0.4f) + 0.2f;
            float body = Mathf.Sin(2f * Mathf.PI * freq * t + index * Sine(freq, t));
            float tine = Sine(freq * 14f, t) * 0.12f * Mathf.Exp(-t / 0.025f);
            float env = Mathf.Exp(-t / 1.2f) * Mathf.Clamp01(t / 0.002f) * (t < length ? 1f : Mathf.Exp(-(t - length) / 0.04f));
            b[s + i] += (body + tine) * env * amp * (1f + 0.12f * Sine(5f, t));
        }
    }

    /// <summary>Funky synth/slap bass: saw plus sub through a resonant plucked filter, optional slide.</summary>
    private static void Bass(float[] b, float start, float length, int midi, float amp, int slideTo = -1, float pluck = 0.09f)
    {
        int s = Index(start), n = Index(length + 0.04f);
        var svf = new Svf();
        double phase = 0;
        for (int i = 0; i < n && s + i < b.Length; i++)
        {
            float t = i / (float)Rate, u = Mathf.Clamp01(t / length);
            float pitch = slideTo > 0 ? Mathf.Lerp(midi, slideTo, Mathf.SmoothStep(0f, 1f, (u - 0.5f) / 0.5f)) : midi;
            phase += Midi(pitch) / Rate;
            float x = 0.55f * Saw(phase) + 0.6f * (float)Math.Sin(2.0 * Math.PI * phase);
            svf.Run(x, 160f + 2400f * Mathf.Exp(-t / pluck), 0.35f);
            float env = Mathf.Clamp01(t / 0.003f) * (0.65f + 0.35f * Mathf.Exp(-t / 0.25f))
                * (t < length ? 1f : Mathf.Exp(-(t - length) / 0.012f));
            b[s + i] += svf.Low * amp * env;
        }
    }

    /// <summary>Guitar strum: Karplus-Strong plucks, a few milliseconds apart.</summary>
    private static void Strum(float[] b, System.Random rng, float start, int[] notes, float amp, float decay)
    {
        for (int k = 0; k < notes.Length; k++)
            Pluck(b, rng, start + k * 0.006f, Midi(notes[k]), amp, decay, decay < 0.05f ? 0.25f : 0.6f);
    }

    private static void Pluck(float[] b, System.Random rng, float start, float freq, float amp, float decay, float brightness)
    {
        int period = Mathf.Max(2, Mathf.RoundToInt(Rate / freq));
        var line = new float[period];
        float lp = 0f;
        for (int k = 0; k < period; k++) line[k] = lp += brightness * (Noise(rng) - lp);
        float loss = Mathf.Exp(-1f / (Rate * decay));
        int s = Index(start), n = Index(Mathf.Min(decay * 5f, 1.5f));
        int idx = 0;
        for (int i = 0; i < n && s + i < b.Length; i++)
        {
            int next = (idx + 1) % period;
            float y = line[idx];
            line[idx] = 0.5f * (y + line[next]) * loss;
            idx = next;
            b[s + i] += y * amp;
        }
    }

    private enum DrumKind { Kick, Snare, Clap, ClosedHat, OpenHat, Shaker, Snap, Cowbell, Clave, Crash }

    private static void Drum(float[] b, System.Random rng, float start, DrumKind kind, float amp)
    {
        float length = kind switch
        {
            DrumKind.Kick => 0.5f, DrumKind.Snare => 0.3f, DrumKind.Clap => 0.3f, DrumKind.OpenHat => 0.45f,
            DrumKind.Cowbell => 0.4f, DrumKind.Crash => 2f, _ => 0.12f
        };
        int s = Index(start), n = Index(length);
        var svf = new Svf();
        double phase = 0;
        for (int i = 0; i < n && s + i < b.Length; i++)
        {
            float t = i / (float)Rate, v = 0f;
            switch (kind)
            {
                case DrumKind.Kick:
                    phase += (46f + 120f * Mathf.Exp(-t / 0.03f)) / Rate;
                    v = (float)Math.Tanh(2.0 * Math.Sin(2.0 * Math.PI * phase) * Math.Exp(-t / 0.3)) * 0.8f
                        + Noise(rng) * 0.2f * Mathf.Exp(-t / 0.002f);
                    break;
                case DrumKind.Snare:
                    svf.Run(Noise(rng), 1800f, 1f);
                    v = (Sine(190f, t) * 0.5f * Mathf.Exp(-t / 0.05f) + Sine(330f, t) * 0.3f * Mathf.Exp(-t / 0.03f))
                        + svf.High * 0.6f * Mathf.Exp(-t / 0.12f);
                    break;
                case DrumKind.Clap:
                {
                    float e = 0f;
                    for (int k = 0; k < 3; k++) if (t >= k * 0.011f) e += Mathf.Exp(-(t - k * 0.011f) / 0.005f);
                    if (t >= 0.033f) e += 0.8f * Mathf.Exp(-(t - 0.033f) / 0.09f);
                    svf.Run(Noise(rng), 1300f, 0.7f);
                    v = svf.Band * e;
                    break;
                }
                case DrumKind.ClosedHat:
                case DrumKind.OpenHat:
                    svf.Run(Noise(rng), 8000f, 0.8f);
                    v = svf.High * Mathf.Exp(-t / (kind == DrumKind.OpenHat ? 0.16f : 0.025f)) * 0.7f;
                    break;
                case DrumKind.Shaker:
                    svf.Run(Noise(rng), 6000f, 1f);
                    v = svf.Band * Mathf.Clamp01(t / 0.012f) * Mathf.Exp(-t / 0.04f);
                    break;
                case DrumKind.Snap:
                    svf.Run(Noise(rng), 2400f, 0.5f);
                    v = svf.Band * Mathf.Exp(-t / 0.012f) * 1.5f;
                    break;
                case DrumKind.Cowbell:
                {
                    float sq = Mathf.Sign(Sine(545f, t)) + Mathf.Sign(Sine(815f, t));
                    svf.Run(sq, 1100f, 0.9f);
                    v = svf.Band * (0.6f * Mathf.Exp(-t / 0.03f) + 0.4f * Mathf.Exp(-t / 0.12f)) * 0.5f;
                    break;
                }
                case DrumKind.Clave:
                    v = Sine(2500f, t) * Mathf.Exp(-t / 0.03f) + Sine(3700f, t) * 0.3f * Mathf.Exp(-t / 0.01f);
                    break;
                case DrumKind.Crash:
                    svf.Run(Noise(rng), 5500f, 1.2f);
                    v = (svf.High * 0.6f + svf.Band * 0.4f) * Mathf.Exp(-t / 0.6f);
                    break;
            }
            b[s + i] += v * amp;
        }
    }

    private static void Conga(float[] b, System.Random rng, float start, float freq, float amp, bool open)
    {
        int s = Index(start), n = Index(open ? 0.35f : 0.12f);
        double phase = 0;
        for (int i = 0; i < n && s + i < b.Length; i++)
        {
            float t = i / (float)Rate;
            phase += freq * (1f + 0.4f * Mathf.Exp(-t / 0.008f)) / Rate;
            float tone = (float)Math.Sin(2.0 * Math.PI * phase) * Mathf.Exp(-t / (open ? 0.16f : 0.04f));
            b[s + i] += (tone + Noise(rng) * 0.3f * Mathf.Exp(-t / 0.004f)) * amp;
        }
    }

    /// <summary>Guiro scrape: a quick run of tiny ratchet clicks.</summary>
    private static void Guiro(float[] b, System.Random rng, float start, float length, float amp)
    {
        for (float t = 0f; t < length; t += 1f / 75f)
        {
            float level = Mathf.Sin(t / length * Mathf.PI);
            NoiseBurst(b, rng, start + t, 0.01f, 3200f, 1f, amp * (0.6f + 0.4f * level), decay: 0.003f);
        }
    }

    /// <summary>A small crowd clapping: many short, slightly different claps that swell and fade.</summary>
    private static void Applause(float[] b, System.Random rng, float start, float length, float amp)
    {
        int claps = Mathf.RoundToInt(length * 28f);
        for (int k = 0; k < claps; k++)
        {
            float t = (float)rng.NextDouble() * length;
            float level = Mathf.Clamp01(t / 0.3f) * Mathf.Clamp01((length - t) / 1.2f);
            NoiseBurst(b, rng, start + t, 0.05f, 900f + (float)rng.NextDouble() * 1400f, 0.8f,
                amp * level * (0.5f + 0.5f * (float)rng.NextDouble()), decay: 0.012f);
        }
    }
}
