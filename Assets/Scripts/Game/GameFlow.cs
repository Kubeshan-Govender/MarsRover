using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>
/// The game's front end: plays the landing intro once per launch, then shows the main menu
/// (level select) over a slow orbit of the rover at the landing site, and starts the chosen
/// level. Returning to the menu from a mission comes back here.
/// </summary>
[RequireComponent(typeof(MissionProgressTracker))]
public sealed class GameFlow : MonoBehaviour
{
    private static bool introPlayedThisRun;

    private MissionProgressTracker mission;
    private RoverController rover;
    private RoverCameraController cameraRig;
    private IntroCinematic intro;
    private Camera cam;

    private Texture2D edgeFade, logo;
    private bool ownsCamera;
    private float savedFov;
    private float orbitYaw;
    private int selected;
    private float menuShownAt = -100f;
    private float lastClickTime;
    private int lastClickIndex = -1;

    private bool MenuVisible => mission != null && !mission.IsMissionStarted && mission.State != MissionState.Completed
                                && (intro == null || !intro.Playing);

    private void Start()
    {
        mission = GetComponent<MissionProgressTracker>();
        rover = GetComponent<RoverController>();
        cameraRig = GetComponent<RoverCameraController>();
        intro = GetComponent<IntroCinematic>();
        cam = cameraRig != null && cameraRig.ViewCamera != null ? cameraRig.ViewCamera : Camera.main;
        selected = LevelCatalog.SuggestedLevel();
        orbitYaw = transform.eulerAngles.y + 140f;
        if (!introPlayedThisRun && intro != null)
        {
            introPlayedThisRun = true;
            intro.Play(OnIntroFinished);
        }
        else menuShownAt = Time.unscaledTime;
    }

    private void OnIntroFinished()
    {
        menuShownAt = Time.unscaledTime;
        orbitYaw = transform.eulerAngles.y + 140f;
        selected = LevelCatalog.SuggestedLevel();
    }

    private void Update()
    {
        if (!MenuVisible)
        {
            if (ownsCamera && (mission.IsMissionStarted || (intro != null && intro.Playing))) ReleaseCamera();
            return;
        }
        if (!ownsCamera) TakeCamera();
        if (menuShownAt < 0f) menuShownAt = Time.unscaledTime;

        Keyboard k = Keyboard.current;
        if (k == null) return;
        int count = LevelCatalog.Levels.Count;
        if (k.downArrowKey.wasPressedThisFrame || k.sKey.wasPressedThisFrame) { selected = (selected + 1) % count; RoverAudio.Play(Sfx.Click, 0.4f); }
        if (k.upArrowKey.wasPressedThisFrame || k.wKey.wasPressedThisFrame) { selected = (selected + count - 1) % count; RoverAudio.Play(Sfx.Click, 0.4f); }
        if ((k.enterKey.wasPressedThisFrame || k.numpadEnterKey.wasPressedThisFrame) && LevelCatalog.IsUnlocked(selected)) StartLevel(selected);
    }

    private void TakeCamera()
    {
        ownsCamera = true;
        if (cameraRig != null) cameraRig.CinematicOverride = true;
        if (rover != null) rover.CinematicHold = true;
        if (cam != null) savedFov = cam.fieldOfView;
        Time.timeScale = 0f;
    }

    private void ReleaseCamera()
    {
        ownsCamera = false;
        if (cameraRig != null) cameraRig.CinematicOverride = false;
        if (rover != null) rover.CinematicHold = false;
        if (cam != null) cam.fieldOfView = savedFov;
    }

    private void StartLevel(int index)
    {
        ReleaseCamera();
        RoverAudio.Play(Sfx.MissionStart, 0.5f);
        mission.BeginLevel(LevelCatalog.Levels[index]);
    }

    private void WatchIntro()
    {
        if (intro == null) return;
        ReleaseCamera();
        intro.Play(OnIntroFinished);
    }

    /// <summary>Slow orbit around the parked rover, framed to the right of the menu column.</summary>
    private void LateUpdate()
    {
        if (!ownsCamera || !MenuVisible || cam == null) return;
        orbitYaw += 3.5f * Time.unscaledDeltaTime;
        Vector3 focus = transform.position + Vector3.up * 1.1f;
        Quaternion orbit = Quaternion.Euler(0f, orbitYaw, 0f);
        Vector3 pos = focus + orbit * new Vector3(0f, 1.3f, -8f);
        Terrain terrain = Terrain.activeTerrain;
        if (terrain != null) pos.y = Mathf.Max(pos.y, terrain.SampleHeight(pos) + terrain.transform.position.y + 1.2f);
        // Aim left of the rover so it sits in the right half of the frame.
        Vector3 right = orbit * Vector3.right;
        Vector3 look = focus - right * 2.4f;
        cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(look - pos, Vector3.up));
        cam.fieldOfView = 48f;
    }

    // ---- Main menu -----------------------------------------------------------------------

    private void OnGUI()
    {
        if (!MenuVisible) return;
        GUI.depth = -40;
        MissionProgressTracker.FreeCursor();
        Vector2 v = MenuSkin.Begin();

        // Left column: soft dark gradient so the rover stays clear on the right.
        const float column = 560f;
        MenuSkin.Fill(new Rect(0f, 0f, column, v.y), new Color(0.02f, 0.015f, 0.02f, 0.72f));
        if (edgeFade == null)
        {
            // One smooth horizontal ramp (stacked strips showed seams at fractional UI scales).
            edgeFade = new Texture2D(64, 1, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.HideAndDontSave };
            for (int i = 0; i < 64; i++)
                edgeFade.SetPixel(i, 0, new Color(0.02f, 0.015f, 0.02f, 0.72f * Mathf.SmoothStep(1f, 0f, i / 63f)));
            edgeFade.Apply();
        }
        GUI.DrawTexture(new Rect(column, 0f, 200f, v.y), edgeFade);

        float x = 60f;
        // The rover logo badge beside the title (made by Resilliance > Generate Game Logo).
        if (logo == null) logo = Resources.Load<Texture2D>("Branding/logo");
        float tx = x;
        if (logo != null)
        {
            GUI.DrawTexture(new Rect(x, 56f, 100f, 100f), logo, ScaleMode.ScaleToFit, true);
            tx = x + 116f;
        }
        MenuSkin.Label(new Rect(tx, 62f, 480f, 56f), "RESILLIANCE", logo != null ? 46 : 54, MenuSkin.Ink, TextAnchor.MiddleLeft, true);
        MenuSkin.Label(new Rect(tx + 3f, 114f, 480f, 24f), "T H E    R O V E R", 17, MenuSkin.Accent, TextAnchor.MiddleLeft, true);
        MenuSkin.Fill(new Rect(tx + 3f, 146f, 64f, 3f), MenuSkin.Accent);

        MenuSkin.Label(new Rect(x, 196f, 300f, 20f), "MISSIONS", 13, MenuSkin.InkDim, TextAnchor.MiddleLeft, true);
        float y = 222f;
        for (int i = 0; i < LevelCatalog.Levels.Count; i++)
        {
            DrawLevelCard(new Rect(x, y, 440f, 92f), i);
            y += 104f;
        }

        y += 8f;
        bool unlocked = LevelCatalog.IsUnlocked(selected);
        string launch = unlocked ? (LevelCatalog.Levels[selected].tutorial ? "Start Training" : "Launch Mission") : "Locked";
        if (MenuSkin.Button(new Rect(x, y, 440f, 52f), launch, true, unlocked)) StartLevel(selected);
        y += 64f;
        if (MenuSkin.Button(new Rect(x, y, 214f, 40f), "Watch Landing")) WatchIntro();
        if (MenuSkin.Button(new Rect(x + 226f, y, 214f, 40f), "Quit")) MissionProgressTracker.QuitGame();

        MenuSkin.Label(new Rect(v.x - 220f, v.y - 34f, 200f, 20f), "v" + Application.version, 12, MenuSkin.InkDim, TextAnchor.MiddleRight);

        // Fade in from black after the intro (or on first load).
        float fade = 1f - Mathf.Clamp01((Time.unscaledTime - menuShownAt) / 1.4f);
        if (fade > 0f) MenuSkin.Fill(new Rect(0f, 0f, v.x, v.y), new Color(0f, 0f, 0f, fade));
        MenuSkin.End();
    }

    private void DrawLevelCard(Rect r, int i)
    {
        MissionDefinition level = LevelCatalog.Levels[i];
        bool unlocked = LevelCatalog.IsUnlocked(i);
        bool completed = LevelCatalog.IsCompleted(i);
        bool isSelected = i == selected;
        bool hover = r.Contains(Event.current.mousePosition);

        MenuSkin.Fill(r, isSelected ? new Color(1f, 0.56f, 0.26f, 0.16f) : hover ? new Color(1f, 1f, 1f, 0.07f) : new Color(1f, 1f, 1f, 0.035f));
        if (isSelected) MenuSkin.Fill(new Rect(r.x, r.y, 4f, r.height), MenuSkin.Accent);
        float alpha = unlocked ? 1f : 0.45f;
        Color ink = new Color(MenuSkin.Ink.r, MenuSkin.Ink.g, MenuSkin.Ink.b, alpha);
        Color dim = new Color(MenuSkin.Ink.r, MenuSkin.Ink.g, MenuSkin.Ink.b, 0.6f * alpha);

        MenuSkin.Label(new Rect(r.x + 18f, r.y + 10f, 60f, 40f), (i + 1).ToString("00"), 30,
            isSelected ? MenuSkin.Accent : new Color(1f, 0.56f, 0.26f, 0.5f * alpha), TextAnchor.MiddleLeft, true);
        MenuSkin.Label(new Rect(r.x + 82f, r.y + 10f, 240f, 26f), level.missionTitle, 20, ink, TextAnchor.MiddleLeft, true);

        string status = completed ? $"✓  BEST {FlightHud.Clock(LevelCatalog.BestTime(i))}" : unlocked ? (level.tutorial ? "TRAINING" : "NEW") : "LOCKED";
        Color statusColour = completed ? new Color(0.5f, 1f, 0.65f) : unlocked ? MenuSkin.Accent : dim;
        MenuSkin.Label(new Rect(r.xMax - 180f, r.y + 12f, 164f, 20f), status, 12, statusColour, TextAnchor.MiddleRight, true);

        string tagline = unlocked ? level.briefing : $"Complete {LevelCatalog.Levels[i - 1].missionTitle} to unlock.";
        MenuSkin.Label(new Rect(r.x + 82f, r.y + 36f, r.width - 100f, 34f), tagline, 13, dim, TextAnchor.UpperLeft, false, true);

        string goals = $"{level.requiredScans} SCAN{(level.requiredScans == 1 ? "" : "S")}  ·  {level.requiredSamples} SAMPLE{(level.requiredSamples == 1 ? "" : "S")}";
        if (level.timeLimitSeconds > 0f) goals += $"  ·  {FlightHud.Clock(level.timeLimitSeconds)} LIMIT";
        MenuSkin.Label(new Rect(r.x + 82f, r.y + 68f, r.width - 100f, 18f), goals, 11, new Color(1f, 0.56f, 0.26f, 0.8f * alpha), TextAnchor.MiddleLeft, true);

        // Click selects; double-click launches.
        if (GUI.Button(r, GUIContent.none, GUIStyle.none))
        {
            bool doubleClick = lastClickIndex == i && Time.unscaledTime - lastClickTime < 0.4f;
            lastClickIndex = i;
            lastClickTime = Time.unscaledTime;
            if (doubleClick && unlocked) StartLevel(i);
            else if (selected != i) { selected = i; RoverAudio.Play(Sfx.Click, 0.45f); }
        }
    }
}
