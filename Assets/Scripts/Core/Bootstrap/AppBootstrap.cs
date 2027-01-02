// 씬 오브젝트의 Awake 전에 앱 범위를 한 번 만들고 런타임 세션마다 중복 방지 상태를 초기화합니다.

using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Infrastructure;
using System.IO;
using UnityEngine;

namespace TeamHJD.Game.Bootstrap
{
    public static class AppBootstrap
    {
        private static bool _hasBootstrapped;
#if UNITY_EDITOR
        // 다음 Play 진입의 플랫폼만 교체한다. 실제 SDK 설정과 저장 경로는 변경하지 않는다.
        public static IPlatformRuntime NextPlayModeTestPlatform { private get; set; }
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForNewRuntimeSession()
        {
            _hasBootstrapped = false;
#if UNITY_EDITOR
            NextPlayModeTestPlatform = null;
#endif
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void CreateAppRoot()
        {
            if (_hasBootstrapped) return;
            _hasBootstrapped = true;

            var rootObject = new GameObject(nameof(AppRoot));
            try
            {
                // 여러 몬스터가 동시에 경로를 요청할 때 대기 시간을 줄이기 위해 프레임당 탐색 노드 수를 늘립니다.
                UnityEngine.AI.NavMesh.pathfindingIterationsPerFrame = 500;
                var root = rootObject.AddComponent<AppRoot>();
#if UNITY_STANDALONE_WIN && !UNITY_EDITOR
                // Steam 로그인 실패도 첫 기록에 포함한다. 진단을 요청하지 않은 실행은 파일을 열지 않는다.
                Diagnostics.DemoSessionRecorder.AttachIfRequested(root, System.Environment.GetCommandLineArgs());
#endif
                root.Initialize(CreateServices());
                Object.DontDestroyOnLoad(rootObject);
            }
            catch
            {
                _hasBootstrapped = false;
                Object.Destroy(rootObject);
                throw;
            }
        }

        private static AppServices CreateServices()
        {
            var steam = Resources.Load<SteamAppSettings>(SteamAppSettings.ResourceKey);
            string[] arguments = System.Environment.GetCommandLineArgs();
            return new AppServices(
                new UnitySceneFlow(),
                checkpointStore: CreateCheckpointStore(arguments),
                checkpointPayloads: new BinaryCheckpointPayloadCodec(),
                platform: CreatePlatform(steam, arguments));
        }

        // 로컬 실행은 계정을 만들지 않는다. Steam을 요청한 경우에는 설정 오류도 그대로 전달한다.
        private static IPlatformRuntime CreatePlatform(SteamAppSettings settings, string[] arguments)
        {
#if UNITY_EDITOR
            if (NextPlayModeTestPlatform is IPlatformRuntime testPlatform)
            {
                NextPlayModeTestPlatform = null;
                return testPlatform;
            }
#endif
            bool requested = SteamAppSettings.RequestsSteam(arguments);
            if (!requested && (settings == null || !settings.UseSteam)) return null;
            if (settings == null) throw new System.InvalidOperationException("Configure the Steam AppID first.");
            return new SteamPlatformService(settings.AppId);
        }

        // 같은 PC의 Host와 Client 검사가 일반 플레이 저장이나 서로의 저장 파일을 열지 않도록 분리한다.
        private static BinaryCheckpointStore CreateCheckpointStore(string[] arguments)
        {
#if UNITY_EDITOR
            string project = Hash128.Compute(Path.GetFullPath(UnityEngine.Application.dataPath)).ToString();
            string directory = Path.Combine(UnityEngine.Application.persistentDataPath, "EditorPlayMode", project, "Checkpoints");
            return new BinaryCheckpointStore(directory, deleteOnDispose: true);
#else
#if DEVELOPMENT_BUILD
            if (SceneComposition.CoreNetworkBuild.ReadRole(arguments) != null ||
                SceneComposition.LocalFieldPair.TryRead(arguments, out _, out _))
            {
                string probe = Path.Combine(UnityEngine.Application.temporaryCachePath, "CoreNetworkValidation",
                    System.Guid.NewGuid().ToString("N"));
                return new BinaryCheckpointStore(probe, deleteOnDispose: true);
            }
#endif
            return new BinaryCheckpointStore(Path.Combine(UnityEngine.Application.persistentDataPath, "Checkpoints"));
#endif
        }
    }
}
