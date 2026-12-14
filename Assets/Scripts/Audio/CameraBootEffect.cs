using UnityEngine;

/// <summary>
/// The rover camera "powering up" when a mission starts. It uses the same flickering
/// scan-line static and radio hiss as losing the relay signal, then clears to the live feed
/// as the link locks, with a confirm chime.
/// </summary>
[RequireComponent(typeof(RoverController))]
public sealed class CameraBootEffect : MonoBehaviour
{
    private const float StaticTime = 1.6f;
    private const float ClearTime = 0.6f;
    private const float PeakStrength = 0.9f; // signal-lost static runs at 0.35
    private const float Hiss = 0.4f;          // same level as the signal-lost hiss

    private static CameraBootEffect instance;

    private float startTime = -100f;
    private bool chimed = true;
    private GUIStyle readoutStyle;

    /// <summary>Volume of the shared radio-static loop the boot screen wants right now.</summary>
    public static float StaticVolume
    {
        get
        {
            if (instance == null) return 0f;
            float t = Time.unscaledTime - instance.startTime;
            if (t < 0f || t > StaticTime + ClearTime) return 0f;
            return Hiss * Strength(t);
        }
    }

    /// <summary>Plays the boot-up static on the rover camera.</summary>
    public static void Play()
    {
        if (instance == null) return;
        instance.startTime = Time.unscaledTime;
        instance.chimed = false;
        RoverAudio.SetLoop(Loop.Static, Hiss, 1f);
    }

    private static float Strength(float t) => t < StaticTime ? 1f : 1f - (t - StaticTime) / ClearTime;

    private void Awake() => instance = this;

    private void OnDestroy()
    {
        if (instance == this) instance = null;
    }

    private void Update()
    {
        // A soft "systems online" chime once the picture has locked.
        if (!chimed && Time.unscaledTime - startTime > StaticTime + ClearTime * 0.6f)
        {
            chimed = true;
            RoverAudio.Play(Sfx.MissionStart, 0.6f);
        }
    }

    private void OnGUI()
    {
        float t = Time.unscaledTime - startTime;
        if (t < 0f || t > StaticTime + ClearTime) return;
        if (readoutStyle == null)
        {
            readoutStyle = new GUIStyle(GUI.skin.label) { fontSize = 20, fontStyle = FontStyle.Bold };
            readoutStyle.normal.textColor = Color.white;
        }
        GUI.depth = -200; // over every other HUD

        float strength = Strength(t);
        CommsRangeMonitor.DrawStatic(PeakStrength * strength);

        // Camera readout.
        GUI.color = new Color(0.75f, 1f, 0.8f, strength);
        bool locked = t > StaticTime;
        string dots = new string('.', 1 + (int)(t * 4f) % 3);
        GUI.Label(new Rect(28f, 24f, 600f, 30f), "ROVER CAM 01  |  MAST", readoutStyle);
        GUI.Label(new Rect(28f, 54f, 600f, 30f), locked ? "SIGNAL LOCKED" : "ACQUIRING SIGNAL" + dots, readoutStyle);
        if (!locked && Mathf.Repeat(t, 0.8f) < 0.5f) GUI.Label(new Rect(Screen.width - 120f, 24f, 100f, 30f), "● REC", readoutStyle);
        GUI.color = Color.white;
    }
}
