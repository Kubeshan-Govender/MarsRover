using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Flight-style HUD over the rover's cameras. In the mast camera it is a full head-up display:
/// conformal horizon and pitch ladder, boresight and flight-path marker, heading tape with
/// bearings to marked targets, speed and elevation tapes. Other views keep the tapes and
/// readouts without the ladder. Mission state, attitude, scout battery and cautions sit in
/// the corners. The scout helicopter draws its own HUD while you fly it.
/// </summary>
[RequireComponent(typeof(RoverController))]
public sealed class RoverHud : MonoBehaviour
{
    private const float TiltCaution = 25f, TiltWarning = 33f;

    private RoverController rover;
    private RoverCameraController cameraRig;
    private MissionProgressTracker mission;
    private MarsHelicopter helicopter;
    private CommsRangeMonitor comms;
    private Camera cam;
    private readonly List<(Vector3 position, bool sample)> marked = new List<(Vector3, bool)>();
    private readonly List<HudCaret> carets = new List<HudCaret>();
    private BaseTransmitterInteractable beacon;

    private void Start()
    {
        rover = GetComponent<RoverController>();
        cameraRig = GetComponent<RoverCameraController>();
        mission = GetComponent<MissionProgressTracker>();
        helicopter = GetComponent<MarsHelicopter>();
        comms = GetComponent<CommsRangeMonitor>();
        cam = cameraRig != null && cameraRig.ViewCamera != null ? cameraRig.ViewCamera : Camera.main;
        beacon = FindAnyObjectByType<BaseTransmitterInteractable>();
    }

    private bool Visible =>
        Time.timeScale > 0f && cam != null && mission != null && mission.IsMissionStarted
        && mission.State != MissionState.Completed && !mission.Transmitting && !mission.TimedOut
        && (cameraRig == null || !cameraRig.CinematicOverride) && !rover.CinematicHold
        && (comms == null || !comms.CutscenePlaying);

    private void OnGUI()
    {
        if (!Visible) return;
        GUI.depth = 10; // under menus and prompts
        float w = Screen.width, h = Screen.height, s = FlightHud.Scale;
        Color hud = FlightHud.Green;
        bool mast = cameraRig == null || cameraRig.IsMastView;
        Vector2 centre = new Vector2(w * 0.5f, h * 0.5f);
        Rect frame = new Rect(w * 0.035f, h * 0.055f, w * 0.93f, h * 0.89f);

        // ---- Centre: viewfinder, horizon and ladder (mast camera only) ----
        if (mast)
        {
            FlightHud.CornerFrame(frame, 36f * s, 2f, FlightHud.GreenDim);
            FlightHud.PitchLadder(cam, hud, s, 0.3f);
            FlightHud.Boresight(centre, s, hud);
            FlightHud.FlightPathMarker(cam, rover.Velocity, s, hud);
        }

        // ---- Heading tape with marked targets and the landing beacon ----
        carets.Clear();
        if (helicopter != null)
        {
            helicopter.GetMarkedTargets(marked);
            foreach (var (position, sample) in marked)
            {
                Vector3 d = position - cam.transform.position;
                carets.Add(new HudCaret(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, FlightHud.Amber, sample ? "SMP" : "SITE"));
            }
        }
        if (beacon != null && Vector3.Distance(beacon.transform.position, transform.position) > 6f)
        {
            Vector3 d = beacon.transform.position - cam.transform.position;
            carets.Add(new HudCaret(Mathf.Atan2(d.x, d.z) * Mathf.Rad2Deg, FlightHud.Cyan, "BCN"));
        }
        float heading = mast ? cam.transform.eulerAngles.y : transform.eulerAngles.y;
        FlightHud.HeadingTape(new Rect(centre.x - 230f * s, 48f * s, 460f * s, 34f * s), heading, hud, s, carets);

        // ---- Speed (left) and elevation (right) tapes ----
        float tapeH = h * (mast ? 0.4f : 0.3f);
        float tapeOffset = mast ? h * 0.48f : h * 0.62f;
        FlightHud.VerticalTape(new Rect(centre.x - tapeOffset - 10f * s, centre.y - tapeH * 0.5f, 10f * s, tapeH),
            rover.SpeedKph, 46f * s, 0.5f, 2, "0.0", false, "km/h", hud, s, 0f);
        FlightHud.VerticalTape(new Rect(centre.x + tapeOffset, centre.y - tapeH * 0.5f, 10f * s, tapeH),
            transform.position.y, 9f * s, 1f, 5, "0", true, "ELEV m", hud, s);

        // ---- Top left: camera mode and uplink ----
        float x0 = frame.x + 18f * s, y0 = frame.y + 14f * s;
        string view = cameraRig == null ? "MAST" : cameraRig.CurrentViewName.ToUpperInvariant();
        FlightHud.Text(new Rect(x0, y0, 320f * s, 22f * s), mast ? "MASTCAM" : view, Mathf.RoundToInt(18f * s), hud, TextAnchor.MiddleLeft, true);
        string zoom = mast && cameraRig != null ? $"×{cameraRig.ZoomFactor:0.0}" : "";
        FlightHud.Text(new Rect(x0, y0 + 22f * s, 320f * s, 18f * s), $"{mission.MissionTitle.ToUpperInvariant()}  {zoom}", Mathf.RoundToInt(12f * s), FlightHud.GreenDim);
        float signal = comms == null ? 1f : comms.Signal;
        Color signalColour = signal < 0.5f ? FlightHud.Amber : hud;
        FlightHud.Text(new Rect(x0, y0 + 42f * s, 60f * s, 18f * s), "LINK", Mathf.RoundToInt(12f * s), signalColour, TextAnchor.MiddleLeft, true);
        FlightHud.SignalBars(new Vector2(x0 + 42f * s, y0 + 57f * s), signal, s, signalColour);
        if (mast && Mathf.Repeat(Time.unscaledTime, 1f) < 0.6f)
            FlightHud.Text(new Rect(frame.xMax - 120f * s, y0, 100f * s, 22f * s), "● REC", Mathf.RoundToInt(14f * s), FlightHud.Red, TextAnchor.MiddleRight, true);

        // ---- Bottom left: attitude, terrain, scout ----
        float yb = frame.yMax - 78f * s;
        float pitch = Mathf.Asin(Mathf.Clamp(transform.forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        float roll = -Mathf.Asin(Mathf.Clamp(transform.right.y, -1f, 1f)) * Mathf.Rad2Deg;
        float tilt = Mathf.Max(Mathf.Abs(pitch), Mathf.Abs(roll));
        Color attitude = tilt > TiltWarning ? FlightHud.Red : tilt > TiltCaution ? FlightHud.Amber : hud;
        FlightHud.Text(new Rect(x0, yb, 300f * s, 18f * s), $"PIT {Signed(pitch)}°   ROL {Signed(roll)}°", Mathf.RoundToInt(14f * s), attitude, TextAnchor.MiddleLeft, true);
        DrawRollGauge(new Vector2(x0 + 250f * s, yb + 9f * s), roll, s, attitude);
        FlightHud.Text(new Rect(x0, yb + 22f * s, 300f * s, 18f * s), $"TERR {rover.CurrentSurfaceName.ToUpperInvariant()}", Mathf.RoundToInt(12f * s), FlightHud.GreenDim);
        if (helicopter != null)
        {
            float charge = helicopter.Charge / 100f;
            bool ready = helicopter.Charge >= helicopter.MinLaunchCharge;
            Color scout = ready ? hud : FlightHud.Amber;
            FlightHud.Text(new Rect(x0, yb + 44f * s, 60f * s, 18f * s), "SCOUT", Mathf.RoundToInt(12f * s), scout, TextAnchor.MiddleLeft, true);
            FlightHud.Bar(new Rect(x0 + 52f * s, yb + 47f * s, 110f * s, 12f * s), charge, scout, hud, helicopter.MinLaunchCharge / 100f);
            FlightHud.Text(new Rect(x0 + 170f * s, yb + 44f * s, 200f * s, 18f * s),
                $"{helicopter.Charge:0}%  {helicopter.StatusText()}", Mathf.RoundToInt(12f * s), scout);
        }

        // ---- Bottom right: mission ----
        float xr = frame.xMax - 18f * s;
        Color done = FlightHud.Cyan;
        bool scansDone = mission.ScansCompleted >= mission.RequiredScans;
        bool samplesDone = mission.SamplesCollected >= mission.RequiredSamples;
        FlightHud.Text(new Rect(xr - 300f * s, yb, 300f * s, 20f * s),
            $"SCAN {mission.ScansCompleted}/{mission.RequiredScans}", Mathf.RoundToInt(15f * s), scansDone ? done : hud, TextAnchor.MiddleRight, true);
        FlightHud.Text(new Rect(xr - 300f * s, yb + 22f * s, 300f * s, 20f * s),
            $"SMPL {mission.SamplesCollected}/{mission.RequiredSamples}", Mathf.RoundToInt(15f * s), samplesDone ? done : hud, TextAnchor.MiddleRight, true);
        if (!mission.IsTutorial)
            FlightHud.Text(new Rect(xr - 400f * s, yb + 44f * s, 400f * s, 18f * s), "▸ " + mission.ObjectiveText(), Mathf.RoundToInt(13f * s),
                mission.ScienceObjectivesComplete ? done : hud, TextAnchor.MiddleRight, true);

        // ---- Mission clock (timed levels), under the heading tape ----
        if (mission.HasTimeLimit)
        {
            float left = mission.TimeRemaining;
            Color clock = left < 60f ? FlightHud.Red : left < 180f ? FlightHud.Amber : hud;
            bool blink = left < 60f && Mathf.Repeat(Time.unscaledTime, 1f) > 0.6f;
            if (!blink)
                FlightHud.Text(new Rect(frame.xMax - 260f * s, y0 + 24f * s, 240f * s, 22f * s), $"STORM T-{FlightHud.Clock(left)}",
                    Mathf.RoundToInt(17f * s), clock, TextAnchor.MiddleRight, true);
        }

        // ---- Cautions, below the heading tape ----
        string caution = null;
        Color cautionColour = FlightHud.Amber;
        if (rover.StallFault) caution = "DRIVE FAULT · OBSTACLE";
        else if (tilt > TiltWarning) { caution = "TILT"; cautionColour = FlightHud.Red; }
        else if (rover.RecentlyRecovered) { caution = "RECOVERED"; cautionColour = FlightHud.Cyan; }
        else if (signal < 0.5f) caution = "UPLINK WEAK";
        if (caution != null && (cautionColour == FlightHud.Cyan || Mathf.Repeat(Time.unscaledTime, 0.8f) < 0.55f))
        {
            Rect box = new Rect(centre.x - 150f * s, 112f * s, 300f * s, 26f * s);
            FlightHud.Fill(box, new Color(0f, 0f, 0f, 0.45f));
            FlightHud.Outline(box, 1.5f, cautionColour);
            FlightHud.Text(box, caution, Mathf.RoundToInt(15f * s), cautionColour, TextAnchor.MiddleCenter, true);
        }
    }

    /// <summary>A small rear-view roll indicator: a level bar that tips with the chassis.</summary>
    private static void DrawRollGauge(Vector2 c, float roll, float s, Color colour)
    {
        float a = -roll * Mathf.Deg2Rad;
        Vector2 d = new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * 16f * s;
        FlightHud.Line(c - d, c + d, 2f, colour);
        Vector2 up = new Vector2(d.y, -d.x).normalized * 6f * s;
        FlightHud.Line(c, c + up, 2f, colour);
        FlightHud.Circle(c, 20f * s, 1f, FlightHud.GreenDim, 18);
    }

    private static string Signed(float v) => (v >= 0f ? "+" : "-") + Mathf.Abs(v).ToString("00");
}
