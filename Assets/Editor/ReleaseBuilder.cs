using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Builds the Windows release of the game into Builds/Windows. The installer script
/// (Installer/Resilliance.iss) packages that folder.
/// Run it from the Resilliance menu, or headless:
///   Unity.exe -batchmode -quit -projectPath . -executeMethod ReleaseBuilder.BuildWindows
/// </summary>
public static class ReleaseBuilder
{
    public const string Version = "1.1.0";
    private const string ScenePath = "Assets/Scenes/MarsRover_Test.unity";
    private const string OutputFolder = "Builds/Windows";

    [MenuItem("Resilliance/Build Windows Release")]
    public static void BuildWindows()
    {
        // The rover logo is the exe and installer icon; make it once if it is missing.
        if (!File.Exists(GameLogoBuilder.LogoPath) || !File.Exists(GameLogoBuilder.IcoPath)) GameLogoBuilder.Generate();
        PlayerSettings.bundleVersion = Version;
        // The game starts full screen at the desktop resolution; Alt+Enter switches to a window.
        PlayerSettings.fullScreenMode = FullScreenMode.FullScreenWindow;
        PlayerSettings.resizableWindow = true;
        PlayerSettings.defaultScreenWidth = 1600;
        PlayerSettings.defaultScreenHeight = 900;
        AssetDatabase.SaveAssets();

        if (Directory.Exists(OutputFolder)) Directory.Delete(OutputFolder, true);
        var options = new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = Path.Combine(OutputFolder, PlayerSettings.productName + ".exe"),
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);
        BuildSummary summary = report.summary;
        if (summary.result == BuildResult.Succeeded)
        {
            // Debug symbols are for crash analysis, not for players.
            foreach (string folder in Directory.GetDirectories(OutputFolder, "*DoNotShip*").Concat(Directory.GetDirectories(OutputFolder, "*DontShip*")))
                Directory.Delete(folder, true);
            Debug.Log($"[ReleaseBuilder] Build succeeded: {summary.totalSize / (1024 * 1024)} MB at {Path.GetFullPath(OutputFolder)}");
        }
        else
        {
            Debug.LogError($"[ReleaseBuilder] Build {summary.result} with {summary.totalErrors} error(s).");
            if (Application.isBatchMode) EditorApplication.Exit(1);
        }
    }
}
