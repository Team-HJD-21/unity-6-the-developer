// 씬 오브젝트의 Awake 전에 앱 범위를 한 번 만들고 런타임 세션마다 중복 방지 상태를 초기화합니다.

using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Infrastructure.Fakes;
using TeamHJD.Game.Infrastructure;
using System.IO;
using UnityEngine;

namespace TeamHJD.Game.Bootstrap
{
    public static class AppBootstrap
    {
        private static bool _hasBootstrapped;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetForNewRuntimeSession()
        {
            _hasBootstrapped = false;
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
            var localUser = new PlatformUser(new PlayerId("local-player"), "Local Player");

            var steam = Resources.Load<SteamAppSettings>(SteamAppSettings.ResourceKey);
            bool useSteam = (steam != null && steam.UseSteam) || System.Array.IndexOf(System.Environment.GetCommandLineArgs(), "-teamhjd-steam") >= 0;
            IPlatformService platform = useSteam
                ? new SteamPlatformService(steam != null ? steam.AppId : throw new System.InvalidOperationException("Configure the Steam AppID first."))
                : new FakePlatformService(localUser);

            return new AppServices(
                platform,
                new UnitySceneFlow(),
                checkpointStore: CreateCheckpointStore(),
                checkpointPayloads: new BinaryCheckpointPayloadCodec());
        }

        // Editor는 프로젝트별 임시 저장을 사용합니다. 빌드의 기존 저장은 읽거나 지우지 않습니다.
        private static BinaryCheckpointStore CreateCheckpointStore()
        {
            string directory = Path.Combine(UnityEngine.Application.persistentDataPath, "Checkpoints");
#if UNITY_EDITOR
            string project = Hash128.Compute(Path.GetFullPath(UnityEngine.Application.dataPath)).ToString();
            directory = Path.Combine(UnityEngine.Application.persistentDataPath, "EditorPlayMode", project, "Checkpoints");
            return new BinaryCheckpointStore(directory, deleteOnDispose: true);
#else
            return new BinaryCheckpointStore(directory);
#endif
        }
    }
}
