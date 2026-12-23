using System.IO;
using Game.Wad.Editor;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

/// <summary>
/// Menu nhanh để build game:
/// - Chế độ mặc định mới: Kiểu Liên Minh Huyền Thoại (Thin Client GameDev.exe + gói tài nguyên .wad trong DATA/FINAL).
/// - Giữ lại nhánh Legacy Monolithic nếu cần so sánh hoặc debug.
/// </summary>
public class BuildGameScript
{
    [MenuItem("Tools/Build/LoL-Style WAD Build Tool...", priority = 10)]
    public static void OpenWadBuildToolWindow()
    {
        WadBuildWindow.ShowWindow();
    }

    [MenuItem("Tools/Build/Build All (Client + All .wad)", priority = 20)]
    public static void BuildAllModular()
    {
        WadBuildConfig config = WadBuildConfig.LoadOrCreate();
        WadBuildReport report = WadBuildPipeline.BuildAll(config);
        if (Application.isBatchMode)
            EditorApplication.Exit(report.Succeeded ? 0 : 1);
    }

    [MenuItem("Tools/Build/Build Client Only (GameDev.exe)", priority = 21)]
    public static void BuildClientOnly()
    {
        WadBuildConfig config = WadBuildConfig.LoadOrCreate();
        WadBuildReport report = WadBuildPipeline.BuildClientOnly(config);
        if (Application.isBatchMode)
            EditorApplication.Exit(report.Succeeded ? 0 : 1);
    }

    [MenuItem("Tools/Build/Build All .wad Packages Only", priority = 22)]
    public static void BuildAllWadsOnly()
    {
        WadBuildConfig config = WadBuildConfig.LoadOrCreate();
        WadBuildReport report = WadBuildPipeline.BuildWadPackages(config);
        if (Application.isBatchMode)
            EditorApplication.Exit(report.Succeeded ? 0 : 1);
    }

    [MenuItem("Tools/Build/Legacy/Build Monolithic Windows EXE to Documents", priority = 100)]
    public static void BuildGame()
    {
        string buildDir = @"C:\Users\ACER\Documents\GameDev_Build";
        if (!Directory.Exists(buildDir))
            Directory.CreateDirectory(buildDir);

        string exePath = Path.Combine(buildDir, "GameDev.exe");

        try
        {
            UnityEditor.SceneManagement.EditorSceneManager.OpenScene("Assets/Scenes/Lobby.unity");
        }
        catch (System.Exception ex)
        {
            Debug.LogWarning($"[BuildGameScript] OpenScene warning: {ex.Message}");
        }

        string[] scenes = new string[]
        {
            "Assets/Scenes/Lobby.unity",
            "Assets/Scenes/World.unity"
        };

        var buildPlayerOptions = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = exePath,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.CompressWithLz4HC
        };

        Debug.Log($"[BuildGameScript] Bắt đầu build Monolithic tới: {exePath}");
        BuildReport report = BuildPipeline.BuildPlayer(buildPlayerOptions);
        BuildSummary summary = report.summary;

        if (summary.result == BuildResult.Succeeded)
        {
            Debug.Log($"[BuildGameScript] BUILD THÀNH CÔNG! Dung lượng: {summary.totalSize / (1024 * 1024)} MB");
            if (Application.isBatchMode)
                EditorApplication.Exit(0);
        }
        else
        {
            Debug.LogError($"[BuildGameScript] BUILD THẤT BẠI! Lỗi: {summary.totalErrors}");
            foreach (var step in report.steps)
            {
                foreach (var msg in step.messages)
                {
                    if (msg.type == LogType.Error || msg.type == LogType.Exception)
                    {
                        Debug.LogError($"[BuildError] {msg.content}");
                    }
                }
            }
            if (Application.isBatchMode)
                EditorApplication.Exit(1);
        }
    }
}
