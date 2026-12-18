using System.Collections.Generic;
using UnityEngine;

/// <summary>A marker on the heading tape, e.g. the bearing to a marked target or back to the rover.</summary>
public struct HudCaret
{
    public float Bearing;
    public Color Colour;
    public string Tag;
    public HudCaret(float bearing, Color colour, string tag) { Bearing = bearing; Colour = colour; Tag = tag; }
}

/// <summary>
/// Immediate-mode drawing kit for the flight-style camera HUDs: a conformal horizon and pitch
/// ladder, heading tape, vertical value tapes, boresight, flight-path marker and readouts.
/// Everything is drawn with IMGUI so it sits on top of whichever camera is live.
/// </summary>
public static class FlightHud
{
    public static readonly Color Green = new Color(0.42f, 1f, 0.58f, 0.95f);
    public static readonly Color GreenDim = new Color(0.42f, 1f, 0.58f, 0.45f);
    public static readonly Color Amber = new Color(1f, 0.78f, 0.25f, 0.95f);
    public static readonly Color Red = new Color(1f, 0.35f, 0.28f, 0.95f);
    public static readonly Color Cyan = new Color(0.55f, 0.92f, 1f, 0.95f);
    public static readonly Color Backing = new Color(0f, 0.04f, 0.02f, 0.42f);

    private static Texture2D white;
    private static Font mono;
    private static readonly Dictionary<int, GUIStyle> styles = new Dictionary<int, GUIStyle>();

    /// <summary>UI scale, so the HUD reads the same at 720p and 4K.</summary>
    public static float Scale => Mathf.Clamp(Screen.height / 900f, 0.7f, 2.6f);

    private static Texture2D White
    {
        get
        {
            if (white != null) return white;
            white = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
            white.SetPixel(0, 0, Color.white);
            white.Apply();
            return white;
        }
    }

    // ---- Primitives ----------------------------------------------------------------------

    public static void Fill(Rect r, Color c)
    {
        Color old = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, White);
        GUI.color = old;
    }

    public static void Line(Vector2 a, Vector2 b, float width, Color c)
    {
        Vector2 d = b - a;
        float length = d.magnitude;
        if (length < 0.5f) return;
        float angle = Mathf.Atan2(d.y, d.x) * Mathf.Rad2Deg;
        Matrix4x4 saved = GUI.matrix;
        GUIUtility.RotateAroundPivot(angle, a);
        Fill(new Rect(a.x, a.y - width * 0.5f, length, width), c);
        GUI.matrix = saved;
    }

    public static void Outline(Rect r, float width, Color c)
    {
        Fill(new Rect(r.x, r.y, r.width, width), c);
        Fill(new Rect(r.x, r.yMax - width, r.width, width), c);
        Fill(new Rect(r.x, r.y, width, r.height), c);
        Fill(new Rect(r.xMax - width, r.y, width, r.height), c);
    }

    public static void Circle(Vector2 centre, float radius, float width, Color c, int segments = 16)
    {
        Vector2 prev = centre + new Vector2(radius, 0f);
        for (int i = 1; i <= segments; i++)
        {
            float a = i / (float)segments * Mathf.PI * 2f;
            Vector2 next = centre + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * radius;
            Line(prev, next, width, c);
            prev = next;
        }
    }

    /// <summary>Corner brackets around a rectangle, like a camera viewfinder.</summary>
    public static void CornerFrame(Rect r, float length, float width, Color c)
    {
        Fill(new Rect(r.x, r.y, length, width), c);
        Fill(new Rect(r.x, r.y, width, length), c);
        Fill(new Rect(r.xMax - length, r.y, length, width), c);
        Fill(new Rect(r.xMax - width, r.y, width, length), c);
        Fill(new Rect(r.x, r.yMax - width, length, width), c);
        Fill(new Rect(r.x, r.yMax - length, width, length), c);
        Fill(new Rect(r.xMax - length, r.yMax - width, length, width), c);
        Fill(new Rect(r.xMax - width, r.yMax - length, width, length), c);
    }

    /// <summary>A horizontal gauge: frame, fill and an optional threshold tick.</summary>
    public static void Bar(Rect r, float fraction, Color fill, Color frame, float threshold = -1f)
    {
        Fill(r, new Color(0f, 0f, 0f, 0.45f));
        Fill(new Rect(r.x + 2f, r.y + 2f, Mathf.Max(0f, (r.width - 4f) * Mathf.Clamp01(fraction)), r.height - 4f), fill);
        Outline(r, 1f, frame);
        if (threshold > 0f) Fill(new Rect(r.x + r.width * threshold, r.y - 2f, 1f, r.height + 4f), frame);
    }

    // ---- Text ----------------------------------------------------------------------------

    public static GUIStyle Style(int size, TextAnchor anchor = TextAnchor.MiddleLeft, bool bold = false)
    {
        int key = size * 100 + (int)anchor * 2 + (bold ? 1 : 0);
        if (styles.TryGetValue(key, out GUIStyle style) && style != null) return style;
        if (mono == null)
        {
            mono = Font.CreateDynamicFontFromOSFont(new[] { "Consolas", "Lucida Console", "Courier New" }, 16);
            mono.hideFlags = HideFlags.HideAndDontSave; // outlives Play mode, like the cached styles that use it
        }
        style = new GUIStyle(GUI.skin.label)
        {
            font = mono, fontSize = Mathf.Max(8, size), alignment = anchor, wordWrap = false, clipping = TextClipping.Overflow,
            fontStyle = bold ? FontStyle.Bold : FontStyle.Normal, padding = new RectOffset(0, 0, 0, 0), margin = new RectOffset(0, 0, 0, 0)
        };
        style.normal.textColor = Color.white;
        styles[key] = style;
        return style;
    }

    /// <summary>HUD text with a faint dark halo so it reads over bright sky and sand.</summary>
    public static void Text(Rect r, string text, int size, Color c, TextAnchor anchor = TextAnchor.MiddleLeft, bool bold = false)
    {
        GUIStyle style = Style(size, anchor, bold);
        Color old = GUI.color;
        GUI.color = new Color(0f, 0f, 0f, c.a * 0.55f);
        GUI.Label(new Rect(r.x + 1f, r.y + 1f, r.width, r.height), text, style);
        GUI.color = c;
        GUI.Label(r, text, style);
        GUI.color = old;
    }

    // ---- Instruments ---------------------------------------------------------------------

    /// <summary>
    /// Conformal horizon and pitch ladder: every line is projected from the real horizon through
    /// the live camera, so it banks and slides exactly with the view.
    /// </summary>
    public static void PitchLadder(Camera cam, Color c, float s, float window = 0.36f)
    {
        if (cam == null) return;
        Transform t = cam.transform;
        Vector3 forward = t.forward;
        Vector3 flat = new Vector3(forward.x, 0f, forward.z);
        if (flat.sqrMagnitude < 1e-4f) flat = Vector3.ProjectOnPlane(t.up, Vector3.up);
        flat.Normalize();
        Vector3 right = Vector3.Cross(Vector3.up, flat);
        Vector3 origin = t.position;
        float w = Screen.width, h = Screen.height;
        Rect clip = new Rect(w * 0.5f - h * 0.42f, h * (0.5f - window), h * 0.84f, h * window * 2f);
        float camPitch = Mathf.Asin(Mathf.Clamp(forward.y, -1f, 1f)) * Mathf.Rad2Deg;
        int lo = Mathf.FloorToInt((camPitch - 40f) / 5f) * 5, hi = Mathf.CeilToInt((camPitch + 40f) / 5f) * 5;

        for (int deg = Mathf.Max(-85, lo); deg <= Mathf.Min(85, hi); deg += 5)
        {
            float a = deg * Mathf.Deg2Rad;
            Vector3 dir = flat * Mathf.Cos(a) + Vector3.up * Mathf.Sin(a);
            if (!ToGui(cam, origin + dir * 1000f, out Vector2 g)) continue;
            if (!clip.Contains(g)) continue;
            if (!ToGui(cam, origin + dir * 1000f + right * 40f, out Vector2 g2)) continue;
            Vector2 d = (g2 - g).normalized;
            Vector2 up = new Vector2(d.y, -d.x);
            bool horizon = deg == 0;
            bool major = deg % 10 == 0;
            float half = (horizon ? 260f : major ? 92f : 52f) * s;
            float gap = (horizon ? 70f : 38f) * s;
            float width = horizon ? 2f : 1.5f;
            Color lc = horizon ? c : new Color(c.r, c.g, c.b, c.a * (major ? 0.85f : 0.55f));

            if (deg < 0)
            {
                // Below the horizon: dashed, like a real HUD.
                for (int side = -1; side <= 1; side += 2)
                    for (float u = gap; u < half; u += 14f * s)
                        Line(g + d * side * u, g + d * side * Mathf.Min(half, u + 8f * s), width, lc);
            }
            else
            {
                Line(g - d * half, g - d * gap, width, lc);
                Line(g + d * gap, g + d * half, width, lc);
            }
            if (horizon) continue;
            // End ticks point towards the horizon.
            Vector2 tick = (deg > 0 ? -up : up) * 8f * s;
            Line(g - d * half, g - d * half + tick, width, lc);
            Line(g + d * half, g + d * half + tick, width, lc);
            if (!major) continue;
            string label = Mathf.Abs(deg).ToString();
            int fs = Mathf.RoundToInt(12f * s);
            Vector2 l = g - d * (half + 18f * s), r = g + d * (half + 18f * s);
            Text(new Rect(l.x - 20f * s, l.y - 9f * s, 40f * s, 18f * s), label, fs, lc, TextAnchor.MiddleCenter);
            Text(new Rect(r.x - 20f * s, r.y - 9f * s, 40f * s, 18f * s), label, fs, lc, TextAnchor.MiddleCenter);
        }
    }

    /// <summary>The fixed "waterline" mark at the centre of the view.</summary>
    public static void Boresight(Vector2 centre, float s, Color c)
    {
        float u = 10f * s;
        Line(centre + new Vector2(-4f * u, 0f), centre + new Vector2(-2f * u, 0f), 2f, c);
        Line(centre + new Vector2(-2f * u, 0f), centre + new Vector2(-u, u), 2f, c);
        Line(centre + new Vector2(-u, u), centre, 2f, c);
        Line(centre, centre + new Vector2(u, u), 2f, c);
        Line(centre + new Vector2(u, u), centre + new Vector2(2f * u, 0f), 2f, c);
        Line(centre + new Vector2(2f * u, 0f), centre + new Vector2(4f * u, 0f), 2f, c);
    }

    /// <summary>Flight-path marker: where the vehicle is actually heading, drawn as a winged circle.</summary>
    public static void FlightPathMarker(Camera cam, Vector3 velocity, float s, Color c)
    {
        if (cam == null || velocity.sqrMagnitude < 0.04f) return;
        if (!ToGui(cam, cam.transform.position + velocity.normalized * 500f, out Vector2 g)) return;
        Rect safe = new Rect(Screen.width * 0.15f, Screen.height * 0.15f, Screen.width * 0.7f, Screen.height * 0.7f);
        if (!safe.Contains(g)) return;
        float r = 7f * s;
        Circle(g, r, 1.5f, c, 14);
        Line(g + new Vector2(r, 0f), g + new Vector2(r + 12f * s, 0f), 1.5f, c);
        Line(g - new Vector2(r, 0f), g - new Vector2(r + 12f * s, 0f), 1.5f, c);
        Line(g - new Vector2(0f, r), g - new Vector2(0f, r + 8f * s), 1.5f, c);
    }

    /// <summary>Compass tape across the top of the view, with optional bearing carets.</summary>
    public static void HeadingTape(Rect r, float heading, Color c, float s, IList<HudCaret> carets = null)
    {
        const float span = 70f;
        float pxPerDeg = r.width / span;
        heading = Mathf.Repeat(heading, 360f);
        Fill(r, new Color(0f, 0f, 0f, 0.18f));
        Fill(new Rect(r.x, r.yMax - 1f, r.width, 1f), c);
        int start = Mathf.FloorToInt((heading - span * 0.5f) / 5f) * 5;
        for (int deg = start; deg <= heading + span * 0.5f; deg += 5)
        {
            float x = r.center.x + (deg - heading) * pxPerDeg;
            if (x < r.x || x > r.xMax) continue;
            int wrapped = (int)Mathf.Repeat(deg, 360f);
            bool major = wrapped % 10 == 0;
            float tick = (major ? 10f : 5f) * s;
            Fill(new Rect(x, r.yMax - tick, 1.5f, tick), c);
            if (wrapped % 30 != 0) continue;
            string label = wrapped switch { 0 => "N", 90 => "E", 180 => "S", 270 => "W", _ => (wrapped / 10).ToString("00") };
            bool cardinal = wrapped % 90 == 0;
            Text(new Rect(x - 20f * s, r.y, 40f * s, r.height - tick), label, Mathf.RoundToInt((cardinal ? 15f : 13f) * s), c, TextAnchor.MiddleCenter, cardinal);
        }

        if (carets != null)
            foreach (HudCaret caret in carets)
            {
                float delta = Mathf.DeltaAngle(heading, caret.Bearing);
                bool clamped = Mathf.Abs(delta) > span * 0.5f;
                float x = r.center.x + Mathf.Clamp(delta, -span * 0.5f, span * 0.5f) * pxPerDeg;
                float y = r.yMax + 7f * s;
                float k = 5f * s;
                Vector2 p = new Vector2(x, y);
                if (clamped)
                {
                    float sign = Mathf.Sign(delta);
                    Line(p + new Vector2(-sign * k, -k), p, 2f, caret.Colour);
                    Line(p + new Vector2(-sign * k, k), p, 2f, caret.Colour);
                }
                else
                {
                    Line(p + new Vector2(0f, -k), p + new Vector2(k, 0f), 1.5f, caret.Colour);
                    Line(p + new Vector2(k, 0f), p + new Vector2(0f, k), 1.5f, caret.Colour);
                    Line(p + new Vector2(0f, k), p + new Vector2(-k, 0f), 1.5f, caret.Colour);
                    Line(p + new Vector2(-k, 0f), p + new Vector2(0f, -k), 1.5f, caret.Colour);
                }
                if (!string.IsNullOrEmpty(caret.Tag))
                    Text(new Rect(x - 30f * s, y + k, 60f * s, 14f * s), caret.Tag, Mathf.RoundToInt(10f * s), caret.Colour, TextAnchor.UpperCenter);
            }

        // Lubber line and the boxed heading readout.
        Vector2 top = new Vector2(r.center.x, r.yMax);
        Line(top, top + new Vector2(-6f * s, 8f * s), 2f, c);
        Line(top, top + new Vector2(6f * s, 8f * s), 2f, c);
        Rect box = new Rect(r.center.x - 26f * s, r.y - 24f * s, 52f * s, 20f * s);
        Fill(box, new Color(0f, 0f, 0f, 0.55f));
        Outline(box, 1f, c);
        Text(box, Mathf.RoundToInt(heading % 360f).ToString("000"), Mathf.RoundToInt(14f * s), c, TextAnchor.MiddleCenter, true);
    }

    /// <summary>
    /// A vertical value tape (speed on the left, altitude on the right) that scrolls under a
    /// fixed boxed readout.
    /// </summary>
    public static void VerticalTape(Rect r, float value, float pxPerUnit, float minorStep, int majorEvery, string format,
        bool rightSide, string caption, Color c, float s, float minValue = float.NegativeInfinity)
    {
        float edge = rightSide ? r.x : r.xMax;
        Fill(new Rect(edge - 0.5f, r.y, 1.5f, r.height), new Color(c.r, c.g, c.b, c.a * 0.7f));
        float halfRange = r.height * 0.5f / pxPerUnit;
        long first = (long)Mathf.Floor((value - halfRange) / minorStep);
        long last = (long)Mathf.Ceil((value + halfRange) / minorStep);
        int fs = Mathf.RoundToInt(12f * s);
        for (long i = first; i <= last; i++)
        {
            float v = i * minorStep;
            if (v < minValue - 0.001f) continue;
            float y = r.center.y - (v - value) * pxPerUnit;
            if (y < r.y || y > r.yMax) continue;
            bool major = majorEvery > 0 && i % majorEvery == 0;
            float len = (major ? 12f : 6f) * s;
            float fade = 1f - Mathf.Abs(y - r.center.y) / (r.height * 0.5f);
            Color tc = new Color(c.r, c.g, c.b, c.a * Mathf.Lerp(0.25f, 1f, fade));
            Fill(new Rect(rightSide ? edge : edge - len, y, len, 1.5f), tc);
            if (!major) continue;
            Rect lr = rightSide ? new Rect(edge + len + 4f * s, y - 8f * s, 60f * s, 16f * s) : new Rect(edge - len - 64f * s, y - 8f * s, 60f * s, 16f * s);
            Text(lr, v.ToString(format), fs, tc, rightSide ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight);
        }

        // Boxed current value with a pointer into the tape.
        float bw = 64f * s, bh = 24f * s;
        Rect box = rightSide ? new Rect(edge + 10f * s, r.center.y - bh * 0.5f, bw, bh) : new Rect(edge - 10f * s - bw, r.center.y - bh * 0.5f, bw, bh);
        Fill(box, new Color(0f, 0f, 0f, 0.6f));
        Outline(box, 1.5f, c);
        Vector2 tip = new Vector2(edge, r.center.y);
        Vector2 b = new Vector2(rightSide ? box.x : box.xMax, r.center.y);
        Line(tip, b + new Vector2(0f, -5f * s), 1.5f, c);
        Line(tip, b + new Vector2(0f, 5f * s), 1.5f, c);
        Text(box, value.ToString(format), Mathf.RoundToInt(15f * s), c, TextAnchor.MiddleCenter, true);
        if (!string.IsNullOrEmpty(caption))
            Text(new Rect(rightSide ? edge : edge - 80f * s, r.y - 20f * s, 80f * s, 16f * s), caption, Mathf.RoundToInt(11f * s), c,
                rightSide ? TextAnchor.MiddleLeft : TextAnchor.MiddleRight, true);
    }

    /// <summary>A small segmented signal-strength indicator.</summary>
    public static void SignalBars(Vector2 at, float strength, float s, Color c)
    {
        for (int i = 0; i < 5; i++)
        {
            float bh = (4f + i * 3f) * s;
            Rect bar = new Rect(at.x + i * 6f * s, at.y - bh, 4f * s, bh);
            bool lit = strength > (i + 0.5f) / 5f;
            Fill(bar, lit ? c : new Color(c.r, c.g, c.b, 0.2f));
        }
    }

    public static bool ToGui(Camera cam, Vector3 world, out Vector2 gui)
    {
        Vector3 sp = cam.WorldToScreenPoint(world);
        gui = new Vector2(sp.x, Screen.height - sp.y);
        return sp.z > 0f;
    }

    public static string Clock(float seconds)
    {
        seconds = Mathf.Max(0f, seconds);
        int m = (int)(seconds / 60f), sec = (int)(seconds % 60f);
        return $"{m:00}:{sec:00}";
    }
}
