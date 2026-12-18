using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

/// <summary>
/// Makes the game's logo from the real rover: photographs it on the Mars terrain in the
/// expedition scene from a low three-quarter angle, then turns the picture into a rounded
/// badge with a Mars-orange rim. The result is the player icon (the .exe and taskbar), the
/// installer icon (Installer/Resilliance.ico) and the main-menu logo (Resources/Branding/logo).
/// </summary>
public static class GameLogoBuilder
{
    public const string LogoPath = "Assets/Resources/Branding/logo.png";
    public const string IcoPath = "Installer/Resilliance.ico";
    private const string ScenePath = "Assets/Scenes/MarsRover_Test.unity";
    private const int Size = 1024;

    [MenuItem("Resilliance/Generate Game Logo")]
    public static void Generate()
    {
        if (EditorSceneManager.GetActiveScene().path != ScenePath)
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            EditorSceneManager.OpenScene(ScenePath);
        }
        RoverController rover = Object.FindAnyObjectByType<RoverController>();
        if (rover == null)
        {
            Debug.LogError("[GameLogoBuilder] No rover in the scene to photograph.");
            return;
        }

        Texture2D photo = Photograph(rover.transform);
        Texture2D badge = Badge(photo);
        Object.DestroyImmediate(photo);

        Directory.CreateDirectory(Path.GetDirectoryName(LogoPath));
        File.WriteAllBytes(LogoPath, badge.EncodeToPNG());
        WriteIco(badge, IcoPath, new[] { 256, 128, 64, 48, 32, 16 });
        Object.DestroyImmediate(badge);

        AssetDatabase.ImportAsset(LogoPath, ImportAssetOptions.ForceUpdate);
        var importer = (TextureImporter)AssetImporter.GetAtPath(LogoPath);
        importer.textureType = TextureImporterType.Default;
        importer.alphaIsTransparency = true;
        importer.mipmapEnabled = true;
        importer.textureCompression = TextureImporterCompression.Uncompressed;
        importer.SaveAndReimport();

        Texture2D icon = AssetDatabase.LoadAssetAtPath<Texture2D>(LogoPath);
        PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
        AssetDatabase.SaveAssets();
        Debug.Log($"[GameLogoBuilder] Logo written to {LogoPath} and {IcoPath}; player icon set.");
    }

    /// <summary>Renders the rover from a low front three-quarter view, the butterscotch sky behind it.</summary>
    private static Texture2D Photograph(Transform rover)
    {
        // The scene spawns the rover a little above the ground for physics to settle; for the
        // photo, set its wheels on the ground (restored afterwards, nothing is saved).
        Vector3 savedPosition = rover.position;
        Bounds bounds = RoverBounds(rover);
        Terrain terrain = Terrain.activeTerrain;
        if (terrain != null)
        {
            float under = terrain.SampleHeight(bounds.center) + terrain.transform.position.y;
            rover.position += Vector3.up * (under - bounds.min.y + 0.02f);
            bounds = RoverBounds(rover);
        }
        try { return Photograph(rover, bounds, terrain); }
        finally { rover.position = savedPosition; }
    }

    private static Bounds RoverBounds(Transform rover)
    {
        Bounds bounds = new Bounds(rover.position + Vector3.up * 1f, Vector3.one);
        foreach (Renderer r in rover.GetComponentsInChildren<Renderer>())
            if (r.enabled && !(r is ParticleSystemRenderer)) bounds.Encapsulate(r.bounds);
        return bounds;
    }

    private static Texture2D Photograph(Transform rover, Bounds bounds, Terrain terrain)
    {

        var go = new GameObject("Logo Camera (temporary)") { hideFlags = HideFlags.HideAndDontSave };
        Camera cam = go.AddComponent<Camera>();
        cam.fieldOfView = 34f;
        cam.nearClipPlane = 0.05f;
        cam.farClipPlane = 800f;
        cam.clearFlags = CameraClearFlags.Skybox;
        UniversalAdditionalCameraData data = cam.GetUniversalAdditionalCameraData();
        data.renderPostProcessing = true;
        data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;

        // Low, from the front-left, looking slightly up so the rover stands against the sky.
        Vector3 flat = (rover.forward * 0.8f - rover.right * 0.6f).normalized;
        float radius = bounds.extents.magnitude;
        float distance = radius / Mathf.Sin(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 0.93f;
        Vector3 pos = bounds.center + flat * distance;
        float ground = terrain != null ? terrain.SampleHeight(pos) + terrain.transform.position.y : bounds.min.y;
        pos.y = ground + 0.75f;
        Vector3 focus = bounds.center + Vector3.up * 0.35f;
        cam.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(focus - pos, Vector3.up));

        // Keep other props (the landing beacon) out of the picture.
        var hidden = new System.Collections.Generic.List<Renderer>();
        foreach (InteractableBehaviour prop in Object.FindObjectsByType<InteractableBehaviour>(FindObjectsInactive.Exclude))
            foreach (Renderer r in prop.GetComponentsInChildren<Renderer>())
                if (r.enabled) { r.enabled = false; hidden.Add(r); }

        var rt = new RenderTexture(Size, Size, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
        var request = new RenderPipeline.StandardRequest { destination = rt };
        if (RenderPipeline.SupportsRenderRequest(cam, request)) RenderPipeline.SubmitRenderRequest(cam, request);
        else { cam.targetTexture = rt; cam.Render(); cam.targetTexture = null; }

        RenderTexture previous = RenderTexture.active;
        RenderTexture.active = rt;
        var photo = new Texture2D(Size, Size, TextureFormat.RGBA32, false, false);
        photo.ReadPixels(new Rect(0, 0, Size, Size), 0, 0);
        photo.Apply();
        RenderTexture.active = previous;
        rt.Release();
        Object.DestroyImmediate(rt);
        Object.DestroyImmediate(go);
        foreach (Renderer r in hidden) if (r != null) r.enabled = true;
        return photo;
    }

    /// <summary>Rounded square badge: warm vignette, an orange rim, soft anti-aliased corners.</summary>
    private static Texture2D Badge(Texture2D photo)
    {
        var badge = new Texture2D(Size, Size, TextureFormat.RGBA32, false, false);
        Color[] src = photo.GetPixels();
        var dst = new Color[src.Length];
        float half = Size * 0.5f, corner = Size * 0.2f, rim = Size * 0.022f;
        Color orange = new Color(1f, 0.53f, 0.22f), dark = new Color(0.16f, 0.07f, 0.03f);
        for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                // Signed distance to a rounded square (negative inside).
                float px = Mathf.Abs(x + 0.5f - half) - (half - corner), py = Mathf.Abs(y + 0.5f - half) - (half - corner);
                float outside = new Vector2(Mathf.Max(px, 0f), Mathf.Max(py, 0f)).magnitude + Mathf.Min(Mathf.Max(px, py), 0f) - corner;
                float alpha = Mathf.Clamp01(0.5f - outside);
                if (alpha <= 0f) { dst[y * Size + x] = Color.clear; continue; }

                Color c = src[y * Size + x];
                // Gentle warm grade and vignette so the rover pops.
                float d = new Vector2((x - half) / half, (y - half) / half).magnitude;
                c = Color.Lerp(c, c * new Color(1.06f, 0.98f, 0.9f), 0.6f);
                c = Color.Lerp(c, dark, Mathf.SmoothStep(0f, 1f, (d - 0.65f) / 0.75f) * 0.55f);
                // Orange rim with a thin dark line inside it.
                float inside = -outside;
                if (inside < rim) c = Color.Lerp(orange * 0.85f, orange, inside / rim);
                else if (inside < rim + Size * 0.006f) c = Color.Lerp(c, dark, 0.7f);
                c.a = alpha;
                dst[y * Size + x] = c;
            }
        badge.SetPixels(dst);
        badge.Apply();
        return badge;
    }

    /// <summary>Writes a Windows .ico holding PNG images at the given sizes (supported since Vista).</summary>
    private static void WriteIco(Texture2D source, string path, int[] sizes)
    {
        var images = new byte[sizes.Length][];
        for (int i = 0; i < sizes.Length; i++) images[i] = Resize(source, sizes[i]).EncodeToPNG();
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        using var w = new BinaryWriter(File.Create(path));
        w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)sizes.Length);
        int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        {
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
            w.Write((byte)0); w.Write((byte)0);
            w.Write((ushort)1); w.Write((ushort)32);
            w.Write(images[i].Length);
            w.Write(offset);
            offset += images[i].Length;
        }
        foreach (byte[] png in images) w.Write(png);
    }

    /// <summary>High-quality downscale through a mipmapped GPU blit.</summary>
    private static Texture2D Resize(Texture2D source, int size)
    {
        var mipped = new Texture2D(source.width, source.height, TextureFormat.RGBA32, true, false) { filterMode = FilterMode.Trilinear };
        mipped.SetPixels(source.GetPixels());
        mipped.Apply(true);
        var rt = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
        Graphics.Blit(mipped, rt);
        RenderTexture previous = RenderTexture.active;
        RenderTexture.active = rt;
        var result = new Texture2D(size, size, TextureFormat.RGBA32, false, false);
        result.ReadPixels(new Rect(0, 0, size, size), 0, 0);
        result.Apply();
        RenderTexture.active = previous;
        RenderTexture.ReleaseTemporary(rt);
        Object.DestroyImmediate(mipped);
        return result;
    }
}
