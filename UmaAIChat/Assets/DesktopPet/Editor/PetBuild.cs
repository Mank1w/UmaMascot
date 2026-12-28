#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace DesktopPet.Editor
{
    /// <summary>
    /// Win64 一键构建。命令行调用：
    /// Unity.exe -quit -batchmode -projectPath "<Unity 项目目录>"
    ///          -executeMethod DesktopPet.Editor.PetBuild.BuildWin64 -logFile <path>
    /// </summary>
    public static class PetBuild
    {
        private const string OutputRelative = "Builds/Win64/DesktopPet/UmaDesktopPet.exe";

        [MenuItem("DesktopPet/Build Win64")]
        public static void BuildWin64()
        {
            Build(OutputRelative, false);
        }

        [MenuItem("DesktopPet/Build Dual Pet P0")]
        public static void BuildDualPet()
        {
            Build("Builds/Win64/DualPet/UmaDualPet.exe", true);
        }

        [MenuItem("DesktopPet/Build Agents P3")]
        public static void BuildAgents()
        {
            bool timing = PlayerSettings.enableFrameTimingStats;
            try
            {
                PlayerSettings.enableFrameTimingStats = true;
                Build("Builds/Win64/AgentPet/UmaAgentPet.exe", true, true);
            }
            finally { PlayerSettings.enableFrameTimingStats = timing; }
        }

        private static void Build(string relative, bool dual, bool agents = false)
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));
            var output = Path.Combine(root, relative);
            Directory.CreateDirectory(Path.GetDirectoryName(output));

            var options = new BuildPlayerOptions
            {
                scenes = EditorBuildSettingsScene.GetActiveSceneList(EditorBuildSettings.scenes),
                locationPathName = output,
                target = BuildTarget.StandaloneWindows64,
                extraScriptingDefines = agents ? new[] { "PET_DUAL_P0", "PET_AGENTS" } :
                    dual ? new[] { "PET_DUAL_P0" } : Array.Empty<string>(),
                options = BuildOptions.None
            };

            var report = BuildPipeline.BuildPlayer(options);
            if (report.summary.result != BuildResult.Succeeded)
            {
                throw new Exception("[DesktopPet] 构建失败: " + report.summary.result +
                                   "，错误数 " + report.summary.totalErrors);
            }

            // 运行时从 exe 同目录读取这两份配置，构建后需随产物分发。
            var exeDir = Path.GetDirectoryName(output);
            CopyIfExists(Path.Combine(root, "Config.json"), Path.Combine(exeDir, "Config.json"));
            if (!agents || !File.Exists(Path.Combine(exeDir, "pet_config.json")))
                CopyIfExists(Path.Combine(root, "pet_config.json"), Path.Combine(exeDir, "pet_config.json"));

            Debug.Log("[DesktopPet] 构建完成: " + output);
        }

        private static void CopyIfExists(string src, string dst)
        {
            if (!File.Exists(src)) return;
            File.Copy(src, dst, true);
            Debug.Log("[DesktopPet] 已复制配置: " + dst);
        }
    }
}
#endif
