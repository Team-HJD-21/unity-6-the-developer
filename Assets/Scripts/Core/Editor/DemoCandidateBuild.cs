using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace TeamHJD.Game.Editor
{
    /// <summary>전장 직행 진단 빌드와 분리된 Stage 1 Windows 검수 후보. 기존 폴더와 Build Settings는 덮어쓰지 않는다.</summary>
    public static class DemoCandidateBuild
    {
        private static readonly string[] Required =
        {
            "Assets/Scenes/Bootstrap/Startup.unity",
            "Assets/Scenes/Gameplay/Stage_1.unity",
            "Assets/Scenes/Spaceship/Spaceship.unity",
            "Assets/Scenes/Spaceship/LeftRoom.unity",
            "Assets/Scenes/Spaceship/RightRoom.unity",
            "Assets/Scenes/Presentation/Credits.unity",
            "Assets/Scenes/Gameplay/BossRoom/Stage_1_BossRoom.unity"
        };

        /// <summary>출시 빌드와 에디터 검사가 동일한 씬 목록과 순서를 검증한다.</summary>
        public static string[] GetDemoScenes()
        {
            string[] enabled = EditorBuildSettings.scenes.Where(s => s.enabled).Select(s => s.path).ToArray();
            if (enabled.FirstOrDefault() != Required[0])
                throw new BuildFailedException("Startup must be the first enabled scene.");
            foreach (string path in Required)
                if (!File.Exists(path) || enabled.Count(item => item == path) != 1)
                    throw new BuildFailedException("Missing or duplicate demo scene " + path);

            return enabled.Where(Required.Contains).ToArray();
        }

        public static void BuildWindows()
        {
            string[] scenes = GetDemoScenes();
            string folder = "Builds/Demo-" + DateTime.UtcNow.ToString("yyyyMMdd-HHmmss");
            if (Directory.Exists(folder)) throw new BuildFailedException("Demo output exists.");
            Directory.CreateDirectory(folder);
            var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = folder + "/TheDeveloper.exe",
                target = BuildTarget.StandaloneWindows64,
                options = BuildOptions.None
            });
            if (report.summary.result != BuildResult.Succeeded || report.summary.totalErrors > 0 ||
                (report.summary.options & BuildOptions.Development) != 0)
                throw new BuildFailedException("Demo player build failed or is a development build.");
            // 검수 메타데이터는 depot 바깥에 둔다. 개발용 AppID 파일도 결과물에 작성하지 않는다.
            string evidence = folder + ".txt";
            File.WriteAllLines(evidence, new[] { report.summary.guid.ToString(), UnityEngine.Application.unityVersion }
                .Concat(scenes));
            Debug.Log($"DEMO_CANDIDATE folder={folder} guid={report.summary.guid} bytes={report.summary.totalSize}");
        }
    }
}
