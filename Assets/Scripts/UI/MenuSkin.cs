using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Shared look for the menus (main menu, pause, results): dark glass panels, Mars-orange
/// accents, and a virtual 900-pixel-high canvas so layouts scale with the window.
/// </summary>
public static class MenuSkin
{
    public static readonly Color Accent = new Color(1f, 0.56f, 0.26f);
    public static readonly Color AccentDim = new Color(1f, 0.56f, 0.26f, 0.35f);
    public static readonly Color Ink = new Color(0.94f, 0.93f, 0.9f);
    public static readonly Color InkDim = new Color(0.94f, 0.93f, 0.9f, 0.6f);
    public static readonly Color Glass = new Color(0.04f, 0.035f, 0.05f, 0.78f);

    private static readonly Dictionary<int, GUIStyle> textStyles = new Dictionary<int, GUIStyle>();
    private static GUIStyle button, primary;
    private static Texture2D white;

    public static float Scale => Mathf.Clamp(Screen.height / 900f, 0.7f, 2.6f);

    /// <summary>Starts drawing on the virtual canvas; returns its size.</summary>
    public static Vector2 Begin()
    {
        float s = Scale;
        GUI.matrix = Matrix4x4.Scale(new Vector3(s, s, 1f));
        return new Vector2(Screen.width / s, Screen.height / s);
    }

    public static void End() => GUI.matrix = Matrix4x4.identity;

    private static Texture2D Tex(Color c)
    {
        var t = new Texture2D(1, 1) { hideFlags = HideFlags.HideAndDontSave };
        t.SetPixel(0, 0, c);
        t.Apply();
        return t;
    }

    public static void Fill(Rect r, Color c)
    {
        if (white == null) white = Tex(Color.white);
        Color old = GUI.color;
        GUI.color = c;
        GUI.DrawTexture(r, white);
        GUI.color = old;
    }

    public static void Dim(float alpha) => Fill(new Rect(0f, 0f, 100000f, 100000f), new Color(0f, 0f, 0f, alpha));

    /// <summary>A glass panel with an accent rule along its top edge.</summary>
    public static void Panel(Rect r, bool accent = true)
    {
        Fill(r, Glass);
        if (accent) Fill(new Rect(r.x, r.y, r.width, 3f), Accent);
    }

    public static GUIStyle Text(int size, TextAnchor anchor = TextAnchor.MiddleLeft, bool bold = false, bool wrap = false)
    {
        int key = size * 1000 + (int)anchor * 4 + (bold ? 2 : 0) + (wrap ? 1 : 0);
        if (textStyles.TryGetValue(key, out GUIStyle style) && style != null) return style;
        style = new GUIStyle(GUI.skin.label)
        {
            fontSize = size, alignment = anchor, wordWrap = wrap, fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
            clipping = TextClipping.Overflow, padding = new RectOffset(0, 0, 0, 0)
        };
        style.normal.textColor = Color.white;
        textStyles[key] = style;
        return style;
    }

    public static void Label(Rect r, string text, int size, Color c, TextAnchor anchor = TextAnchor.MiddleLeft, bool bold = false, bool wrap = false)
    {
        Color old = GUI.color;
        GUI.color = c;
        GUI.Label(r, text, Text(size, anchor, bold, wrap));
        GUI.color = old;
    }

    private static void EnsureButtons()
    {
        if (button != null && button.normal.background != null) return;
        button = new GUIStyle(GUI.skin.button)
        {
            fontSize = 17, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter,
            border = new RectOffset(0, 0, 0, 0), padding = new RectOffset(12, 12, 6, 6)
        };
        button.normal.background = Tex(new Color(1f, 1f, 1f, 0.08f));
        button.hover.background = Tex(new Color(1f, 0.56f, 0.26f, 0.28f));
        button.active.background = Tex(new Color(1f, 0.56f, 0.26f, 0.5f));
        button.focused.background = button.normal.background;
        button.normal.textColor = button.focused.textColor = Ink;
        button.hover.textColor = button.active.textColor = Color.white;

        primary = new GUIStyle(button);
        primary.normal.background = primary.focused.background = Tex(new Color(1f, 0.5f, 0.2f, 0.9f));
        primary.hover.background = Tex(new Color(1f, 0.62f, 0.32f, 1f));
        primary.active.background = Tex(new Color(0.85f, 0.4f, 0.15f, 1f));
        primary.normal.textColor = primary.focused.textColor = primary.hover.textColor = primary.active.textColor = new Color(0.08f, 0.05f, 0.03f);
    }

    public static bool Button(Rect r, string text, bool isPrimary = false, bool enabled = true)
    {
        EnsureButtons();
        bool old = GUI.enabled;
        GUI.enabled = enabled;
        bool clicked = GUI.Button(r, text, isPrimary ? primary : button);
        GUI.enabled = old;
        if (clicked) RoverAudio.Play(Sfx.Click, 0.6f);
        return clicked;
    }
}
