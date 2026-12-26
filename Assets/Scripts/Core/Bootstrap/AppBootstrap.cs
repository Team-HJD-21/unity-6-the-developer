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
#if DEVELOPMENT_BUILD
            // 같은 PC에서 실행하는 두 개발용 프로세스가 서로의 저장이나 개인 저장을 덮어쓰지 않게 한다.
            string[] arguments = System.Environment.GetCommandLineArgs();
            if (SceneComposition.CoreNetworkBuild.ReadRole(arguments) != null ||
                SceneComposition.LocalFieldPair.TryRead(arguments, out _, out _))
            {
                string probe = Path.Combine(UnityEngine.Application.temporaryCachePath, "CoreNetworkValidation",
                    System.Guid.NewGuid().ToString("N"));
                return new BinaryCheckpointStore(probe, deleteOnDispose: true);
            }
#endif
            return new BinaryCheckpointStore(directory);
#endif
        }
    }
}
