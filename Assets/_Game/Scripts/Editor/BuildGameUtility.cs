using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Pucaci.EditorTools
{
    public static class BuildGameUtility
    {
        [MenuItem("Pucaci/Build Windows Standalone Async")]
        public static void BuildWindowsPlayerAsync()
        {
            EditorApplication.delayCall += () =>
            {
                BuildWindowsPlayer();
            };
        }

        [MenuItem("Pucaci/Build Windows Standalone")]
        public static string BuildWindowsPlayer()
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string outputFolder = Path.Combine(projectRoot, "Builds");
            if (!Directory.Exists(outputFolder))
            {
                Directory.CreateDirectory(outputFolder);
            }

            string exePath = Path.Combine(outputFolder, "Pucaci.exe");

            string[] scenes = new string[]
            {
                "Assets/_Game/Scenes/MainMenu.unity",
                "Assets/_Game/Scenes/Gameplay.unity"
            };

            BuildPlayerOptions buildPlayerOptions = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = exePath,
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            };

            Debug.Log($"[BuildGameUtility] Memulai kompilasi build Pucaci.exe ke: {exePath}...");
            BuildReport report = BuildPipeline.BuildPlayer(buildPlayerOptions);
            BuildSummary summary = report.summary;

            if (summary.result == BuildResult.Succeeded)
            {
                string msg = $"SUCCESS: Pucaci.exe berhasil dibuat! Total size: {summary.totalSize / (1024 * 1024)} MB dalam {summary.totalTime.TotalSeconds:F1}s";
                Debug.Log($"<color=#00FF00>[BuildGameUtility] {msg}</color>");
                return msg;
            }
            else
            {
                string msg = $"FAILED: Build gagal dengan status {summary.result}. Total Errors: {summary.totalErrors}";
                Debug.LogError($"[BuildGameUtility] {msg}");

                foreach (var step in report.steps)
                {
                    foreach (var m in step.messages)
                    {
                        if (m.type == LogType.Error || m.type == LogType.Exception)
                        {
                            Debug.LogError($"[BuildErrorDetails] {m.content}");
                        }
                    }
                }
                return msg;
            }
        }

        [MenuItem("Pucaci/Build Linux Dedicated Server")]
        public static string BuildLinuxServer()
        {
            return BuildDedicatedServer(BuildTarget.StandaloneLinux64, "ServerLinux", "PucaciServer.x86_64");
        }

        [MenuItem("Pucaci/Build Windows Dedicated Server")]
        public static string BuildWindowsServer()
        {
            return BuildDedicatedServer(BuildTarget.StandaloneWindows64, "ServerWindows", "PucaciServer.exe");
        }

        private static string BuildDedicatedServer(BuildTarget target, string folderName, string binaryName)
        {
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            string outputFolder = Path.Combine(projectRoot, "Builds", folderName);
            if (!Directory.Exists(outputFolder))
            {
                Directory.CreateDirectory(outputFolder);
            }

            string binaryPath = Path.Combine(outputFolder, binaryName);
            string[] scenes = new string[]
            {
                "Assets/_Game/Scenes/MainMenu.unity",
                "Assets/_Game/Scenes/Gameplay.unity"
            };

            BuildPlayerOptions opts = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = binaryPath,
                target = target,
                subtarget = (int)StandaloneBuildSubtarget.Server,
                options = BuildOptions.None
            };

            Debug.Log($"[BuildGameUtility] Memulai build Dedicated Server ({target}) ke: {binaryPath}...");
            BuildReport report = BuildPipeline.BuildPlayer(opts);
            BuildSummary summary = report.summary;

            if (summary.result == BuildResult.Succeeded)
            {
                string msg = $"SUCCESS: Server {binaryName} berhasil dibuat! Total size: {summary.totalSize / (1024 * 1024)} MB dalam {summary.totalTime.TotalSeconds:F1}s";
                Debug.Log($"<color=#00FF00>[BuildGameUtility] {msg}</color>");
                return msg;
            }
            else
            {
                string err = $"FAILED: Build server gagal dengan status {summary.result} ({summary.totalErrors} errors)";
                Debug.LogError($"[BuildGameUtility] {err}");
                return err;
            }
        }
    }
}
