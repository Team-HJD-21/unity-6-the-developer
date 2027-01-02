using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;

namespace TeamHJD.Game.Editor
{
    /// <summary>Steam QA용 macOS Universal 플레이어를 별도 경로에 빌드한다.</summary>
    public static class SteamQaMacBuild
    {
        public static void Build()
        {
            const string output = "Builds/SteamQaMac";
            if (Directory.Exists(output))
                throw new BuildFailedException("The macOS QA output already exists.");

            if (PlayerSettings.GetScriptingBackend(NamedBuildTarget.Standalone) != ScriptingImplementation.Mono2x)
                throw new BuildFailedException("The Linux Steam QA runner requires the macOS Mono backend.");

            string[] scenes = DemoCandidateBuild.GetDemoScenes();
            Directory.CreateDirectory(output);
            OSArchitecture previousArchitecture = UnityEditor.OSXStandalone.UserBuildSettings.architecture;
            try
            {
                UnityEditor.OSXStandalone.UserBuildSettings.architecture = OSArchitecture.x64ARM64;
                BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
                {
                    scenes = scenes,
                    locationPathName = output + "/TheDeveloper.app",
                    target = BuildTarget.StandaloneOSX,
                    subtarget = (int)StandaloneBuildSubtarget.Player,
                    options = BuildOptions.None
                });

                BuildSummary summary = report.summary;
                if (summary.result != BuildResult.Succeeded || summary.totalErrors > 0 ||
                    (summary.options & BuildOptions.Development) != 0)
                    throw new BuildFailedException("The macOS QA player build failed.");

                File.WriteAllText(output + "/build-guid.txt", summary.guid.ToString());
                UnityEngine.Debug.Log($"STEAM_QA_MAC guid={summary.guid} bytes={summary.totalSize}");
            }
            finally
            {
                UnityEditor.OSXStandalone.UserBuildSettings.architecture = previousArchitecture;
            }
        }
    }
}
