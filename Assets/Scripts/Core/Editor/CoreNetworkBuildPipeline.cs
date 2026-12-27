// 현재 Build Settings의 실제 게임 Scene으로 Windows 개발 빌드를 생성합니다.
// 별도 최소 테스트 Scene으로 통합 검증 범위를 축소하지 않습니다.
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace TeamHJD.Game.Editor
{
    public static class CoreNetworkBuildPipeline
    {
        public static void BuildWindowsDevelopment() => BuildWindows("CoreNetworkValidation");

        /// <summary>사람이 조작하는 두 창과 자동 검사 빌드의 출력 경로를 분리합니다.</summary>
        public static void BuildWindowsLocalPair() => BuildWindows("LocalFieldPair");

        private static void BuildWindows(string directory)
        {
            string[] scenes = EditorBuildSettings.scenes.Where(scene => scene.enabled).Select(scene => scene.path).ToArray();
            const string stage = "Assets/Scenes/Gameplay/Stage_1.unity";
            if (!scenes.Contains(stage))
                throw new InvalidOperationException("The actual Stage_1 must be enabled for network validation.");
            // 검증 빌드만 실제 Stage에서 시작합니다. 제품의 Startup 순서/Build Settings는 변경하지 않습니다.
            scenes = new[] { stage }.Concat(scenes.Where(scene => scene != stage)).ToArray();
            string output = $"Builds/{directory}/TheDeveloper.exe";
            Directory.CreateDirectory(Path.GetDirectoryName(output));
            BuildReport report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes, locationPathName = output, target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.Development
            });
            if (report.summary.result != BuildResult.Succeeded)
                throw new BuildFailedException($"Network validation build failed: {report.summary.result}, errors={report.summary.totalErrors}");
            Debug.Log($"CORE_NETWORK_BUILD_SUCCEEDED {output}; bytes={report.summary.totalSize}");
        }
    }
}
