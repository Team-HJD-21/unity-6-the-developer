// 앱 범위 서비스를 소유하고 Scene composition root에 Match host를 전달하는 persistent Unity 객체입니다.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation;
using TeamHJD.Game.Infrastructure;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TeamHJD.Game.Bootstrap
{
    public sealed partial class AppRoot : MonoBehaviour, IAppMatchHost, IDisposable
    {
        public const string DefaultStage1Scene = GameFlowRoutes.DefaultStage1Scene;
        public const string DefaultHubScene = GameFlowRoutes.DefaultHubScene;

        /// <summary>UI 조립부가 로컬 연출 소비자에게 주입하는 App 수명 난수입니다. 게임 판정에 사용하지 않습니다.</summary>
        public IRandomStreams PresentationRandom => Services?.PresentationRandom;
        /// <summary>온라인 접속 흐름에서 사용하는 플랫폼입니다. 로컬 실행과 앱 종료 후에는 null입니다.</summary>
        public IPlatformService Platform => Services?.Platform;
        private Task _platformSignIn = Task.CompletedTask;
        internal bool IsPlatformSigningIn => !_platformSignIn.IsCompleted;
        internal string PlatformSignInError { get; private set; } = string.Empty;
        internal event Action PlatformReady;
        private readonly HashSet<int> _composedSceneHandles = new HashSet<int>();
        private MatchSession _currentMatch;
        private MatchTimeService _currentMatchTime;
        private bool _isDisposed;
        private GameObject _pendingRoomReturnHub;
        private string _pendingRoomReturnSceneName;
        private string _pendingRoomReturnDoorName;
        private Transform _pendingRoomReturnDoor;
        public bool IsInitialized => !_isDisposed && Services != null;
        public bool IsSceneCoverVisible => _screenPresenter?.IsSceneCoverVisible == true;
        private AppScreenPresenter _screenPresenter;
        private SpaceshipTravelService _spaceshipTravel;
        private IDisposable _completionSubscription;
        private readonly Dictionary<string, Exception> _compositionFailures = new(StringComparer.Ordinal);
        public GameFlowController GameFlow
        {
            get; private set;
        }
        internal bool IsCurrentMatchRunning => _currentMatch != null && !_currentMatch.IsDisposed && _currentMatch.IsGameplayRunning;
        public MatchConfig CurrentMatchConfig => _currentMatch?.Config;
        internal string GameFlowTravelRestriction => GetSceneTravelRestriction();
        internal bool TryGetCompositionFailure(string sceneKey, out Exception error) => _compositionFailures.TryGetValue(sceneKey, out error);
        // Scene 준비/시작의 비동기 실패도 입장 대기자에게 즉시 전달합니다.
        internal void RecordCompositionFailure(string sceneKey, Exception error) => _compositionFailures[sceneKey] = error;


        /// <summary>Core 시작 Scene이 기존 시각 요소와 제작된 경로를 연결합니다. App 수명에 한 흐름만 구성합니다.</summary>
        public GameFlowController ConfigureGameFlow(GameFlowRoutes routes)
        {
            ThrowIfUnavailable();
            if (routes == null)
                throw new ArgumentNullException(nameof(routes));
            if (GameFlow != null)
            {
                if (GameFlow.Routes.MainMenuScene != routes.MainMenuScene || GameFlow.Routes.SpaceshipScene != routes.SpaceshipScene)
                    throw new InvalidOperationException("The App game-flow routes are already configured.");
                return GameFlow;
            }
            return GameFlow = new GameFlowController(new AppGameFlowHost(this), routes);
        }

        /// <summary>권위 Scene 조립부가 현재 Match의 저장 scope를 만듭니다. 반환 scope의 종료 책임은 호출자에게 있습니다.</summary>
        public MatchCheckpointScope CreateCheckpointScope(ICheckpointRuntime runtime, IEnumerable<ICheckpointParticipant> participants,
            IEnumerable<string> requiredParticipantKeys)
        {
            ThrowIfUnavailable();
            if (runtime == null || runtime.Config.MatchId != CurrentMatchId || !runtime.IsCurrent)
                throw new InvalidOperationException("Create checkpoint bindings for the current Match only.");
            return Services.CreateCheckpointScope(runtime, participants, requiredParticipantKeys);
        }

        /// <summary>게임 진입 호출자가 저장 메타데이터를 먼저 읽습니다. 새 Match 구성·Feature 복원이나 자동 로드를 수행하지 않습니다.</summary>
        public Task<CheckpointData> ReadCheckpointAsync(CheckpointSlot slot, CancellationToken cancellation = default)
        {
            ThrowIfUnavailable();
            if (Services.CheckpointStore == null)
                throw new InvalidOperationException("Checkpoint storage is not configured.");
            return Services.CheckpointStore.LoadAsync(slot, cancellation);
        }

        internal AppServices Services
        {
            get; private set;
        }
        public MatchId CurrentMatchId => _currentMatch == null ? default : _currentMatch.Config.MatchId;
        public SceneFlowController SceneTransitions
        {
            get
            {
                ThrowIfUnavailable();
                return Services.SceneTransitions;
            }
        }
        public IInputBlocker LocalInput
        {
            get
            {
                ThrowIfUnavailable();
                return Services.InputLocks;
            }
        }
        public ScreenManager Screens
        {
            get
            {
                ThrowIfUnavailable();
                return Services.Screens;
            }
        }
        public INetworkSession NetworkSession => Services?.NetworkSession;
        public NetworkMatchCoordinator NetworkMatches => Services?.NetworkMatches;
        public RegionReplicationSession NetworkRegions => Services?.NetworkRegions;
        public EnvironmentReplicationSession NetworkEnvironments => Services?.NetworkEnvironments;
        public MatchEnvironmentSnapshot CurrentEnvironment => Services?.NetworkEnvironments?.Source?.Snapshot ?? _currentMatch?.Environment?.Snapshot;
        public IEncounterSpawnSourceRegistry CurrentSpawnSources => _currentMatch?.SpawnSources;

        public EnvironmentReplicationSession AttachEnvironmentTransport(IMatchEnvironmentTransport transport)
        {
            ThrowIfUnavailable();
            return Services.AttachEnvironmentTransport(transport);
        }
        public ITurretCommandTransport NetworkTurretCommands => Services?.NetworkTurretCommands;
        public ITurretPresentationTransport NetworkTurretPresentation => Services?.NetworkTurretPresentation;

        public void AttachTurretPresentationTransport(ITurretPresentationTransport transport)
        {
            ThrowIfUnavailable();
            Services.AttachTurretPresentationTransport(transport);
        }

        public void AttachTurretCommandTransport(ITurretCommandTransport transport)
        {
            ThrowIfUnavailable();
            Services.AttachTurretCommandTransport(transport);
        }

        public void AttachNetworkSession(INetworkSession session)
        {
            ThrowIfUnavailable();
            Services.AttachNetworkSession(session);
        }

        public NetworkMatchCoordinator AttachNetworkMatchTransport(IMatchLifecycleTransport transport)
        {
            ThrowIfUnavailable();
            var matches = Services.AttachNetworkMatchTransport(transport);
            matches.Started += OnNetworkMatchStarted;
            matches.Completed += OnNetworkMatchCompleted;
            return matches;
        }

        public RegionReplicationSession AttachRegionSnapshotTransport(IRegionSnapshotTransport transport)
        {
            ThrowIfUnavailable();
            return Services.AttachRegionSnapshotTransport(transport);
        }

        private void Update()
        {
            if (!_isDisposed && Services != null)
            {
                Services.Platform?.Pump();
                Services.PumpNetwork();
                RenderGameplaySoundtrack();
                Audio?.SetPauseMusicMix(Services.Screens.IsMenuOpen);
                TickSos();
                _screenPresenter?.Render();
            }
        }

        private void OnEnable()
        {
            SceneManager.sceneLoaded += OnSceneLoaded;
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            if (Services != null)
                ComposeScene(SceneManager.GetActiveScene());
        }

        private void OnDisable()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
        }

#if UNITY_EDITOR
        public event Action<BattlefieldSpatialSnapshot> BattlefieldSnapshotChanged;
        public BattlefieldSpatialSnapshot CurrentBattlefieldSnapshot => _currentMatch?.Battlefield;
#endif

        public UiDisplaySettings DisplaySettings { get; private set; }
        public GameAudioSettings AudioSettings { get; private set; }
        public GameAudioManager Audio { get; private set; }

        public void Initialize(AppServices services)
        {
            if (_isDisposed)
                throw new ObjectDisposedException(nameof(AppRoot));
            if (Services != null)
                throw new InvalidOperationException("AppRoot has already been initialized.");

            Services = services ?? throw new ArgumentNullException(nameof(services));
            if (Services.Platform is ISosLobbyService sos) _sos = new SosSession(sos);
            if (Services.Platform is SteamPlatformService steam) steam.SignedIn += OnSteamSignedIn;
            DisplaySettings = new UiDisplaySettings();
            AudioSettings = new GameAudioSettings();
            if (UnityEngine.Application.isPlaying)
            {
                var audioConfig = Resources.Load<GameAudioConfiguration>("Core/GameAudioConfiguration");
                if (audioConfig != null)
                {
                    var audioObject = new GameObject("Game Audio"); audioObject.transform.SetParent(transform, false);
                    Audio = audioObject.AddComponent<GameAudioManager>(); Audio.Initialize(audioConfig, AudioSettings);
                }
            }
            _spaceshipTravel = new SpaceshipTravelService(this);
            if (Services.Platform != null) _platformSignIn = InitializePlatformAsync();
            if (UnityEngine.Application.isPlaying)
                _screenPresenter = new AppScreenPresenter(transform, Services.Screens, Services.SceneTransitions,
                    RestartMissionFromScreenAsync, ReturnToHubFromScreenAsync, ReturnToMainMenuFromScreenAsync, GetSceneTravelRestriction,
                    () => GameFlow?.IsTransitioning == true, DisplaySettings,
                    () => GameFlow == null ? !CurrentMatchId.IsEmpty || LastMissionRecoveryError != null :
                        GameFlow.Phase == GameFlowPhase.Mission || GameFlow.Phase == GameFlowPhase.Faulted,
                    Services.Alerts, AudioSettings,
                    () => LastMissionRecoveryError, RetryPendingMissionRecoveryAsync,
                    () => _activeMission?.Recovery, UseMissionSafetyAsync,
                    TryPauseSoloMatchFromMenu, IsSharedMatchRunning, RetryPlatformFromScreenAsync,
                    ReadHubParty, ChangeHubPartyAsync);
            if (_sos != null) _screenPresenter?.BindSos(_sos, StartFromMainMenuAsync);
        }

        // Scene 조립부의 권위 시계를 현재 Match와 함께 보관합니다. 저장·복귀가 없어도 사용합니다.
        internal void BindMatchTime(MatchSession session, MatchTimeService time)
        {
            if (!ReferenceEquals(_currentMatch, session) || time == null || _currentMatchTime != null)
                throw new InvalidOperationException("Bind one clock to the current authority Match.");
            _currentMatchTime = time;
        }

        private IDisposable TryPauseSoloMatchFromMenu() =>
            IsCurrentMatchRunning && _currentMatchTime?.IsGameplayRunning == true &&
            (_currentMatch.Config.Players.Count == 1 || NetworkMatches?.IsGameplayRunning == true &&
                NetworkMatches.ConnectedParticipantCount == 1)
                ? _currentMatchTime.AcquirePause("LocalPauseMenu") : null;

        private bool IsSharedMatchRunning() => NetworkMatches?.IsGameplayRunning == true &&
            NetworkMatches.ConnectedParticipantCount > 1;

        private const string TacticalMapPause = "TacticalMap";
        /// <summary>전술지도가 열린 동안 사람 동료가 없는 권위 매치의 시계를 멈춥니다.</summary>
        public IDisposable TryPauseMatchFromTacticalMap() => TryPauseMatchFromSoloOverlay(TacticalMapPause);

        /// <summary>상태창이 열린 동안 사람 동료가 없는 권위 매치의 필드를 멈춥니다.</summary>
        public IDisposable TryPauseMatchFromPlayerStatus() => TryPauseMatchFromSoloOverlay("PlayerStatus");

        private IDisposable TryPauseMatchFromSoloOverlay(string owner)
        {
            var time = _currentMatchTime;
            if (time == null || !time.IsGameplayRunning) return null;
            return time.AcquirePause(owner, () => ReferenceEquals(_currentMatchTime, time) && !IsSharedMatchRunning());
        }

        public bool CanPlanDuringTacticalPause() => _currentMatchTime?.IsPausedOnlyBy(TacticalMapPause) == true;

        // 우주선 출입은 공용 로딩 화면이 전환 전체를 덮는 동안 실행합니다.
        internal Task FadeSpaceshipTravelAsync(Func<Task> move)
            => FadeSceneTravelAsync(move, destroyCancellationToken, showLoading: true);

        public void PrepareRoomHubReturn(GameObject hubRoot, string destinationSceneName, string destinationDoorName)
        {
            ThrowIfUnavailable();
            if (hubRoot == null) throw new ArgumentNullException(nameof(hubRoot));
            if (hubRoot.transform.parent != null) throw new ArgumentException("The Hub root must be a Scene root.", nameof(hubRoot));
            if (_pendingRoomReturnHub != null)
                throw new InvalidOperationException("A room Hub return is already pending.");
            _pendingRoomReturnHub = hubRoot;
            _pendingRoomReturnSceneName = destinationSceneName;
            _pendingRoomReturnDoorName = destinationDoorName;
            _pendingRoomReturnDoor = null;
        }

        public Transform TakeRoomReturnDoor(GameObject hubRoot)
        {
            if (_pendingRoomReturnHub != hubRoot || _pendingRoomReturnDoor == null)
                throw new InvalidOperationException("The requested room return door is not ready.");
            Transform door = _pendingRoomReturnDoor;
            CancelRoomHubReturn(hubRoot);
            return door;
        }

        public void CancelRoomHubReturn(GameObject hubRoot)
        {
            if (_pendingRoomReturnHub != hubRoot) return;
            _pendingRoomReturnHub = null;
            _pendingRoomReturnSceneName = null;
            _pendingRoomReturnDoorName = null;
            _pendingRoomReturnDoor = null;
        }

        public async Task FadeRoomScreenAsync(Func<Task> move, float totalDuration, CancellationToken cancellation = default)
        {
            ThrowIfUnavailable();
            if (_screenPresenter == null) throw new InvalidOperationException("Scene fade requires the App screen presenter.");
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation, destroyCancellationToken);
            double phaseSeconds = Math.Max(0.005, totalDuration * 0.5);
            await _screenPresenter.FadeSceneAsync(move, lifetime.Token, phaseSeconds);
        }

        private bool _sceneTravelMusicActive;

        /// <summary>Scene 이동 소유자가 BGM과 화면을 암전한 동안 이동합니다. 실패·취소 뒤에도 자기 음량을 복구합니다.</summary>
        public Task FadeSceneTravelAsync(Func<Task> move, CancellationToken cancellation = default) =>
            FadeSceneTravelAsync(move, cancellation, showLoading: false);

        private async Task FadeSceneTravelAsync(Func<Task> move, CancellationToken cancellation, bool showLoading)
        {
            ThrowIfUnavailable();
            if (_screenPresenter == null) throw new InvalidOperationException("Scene fade requires the App screen presenter.");
            if (_sceneTravelMusicActive) throw new InvalidOperationException("Scene travel is already in progress.");
            using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation, destroyCancellationToken);
            _sceneTravelMusicActive = true;
            Task fadeIn = null;
            try
            {
                // 화면0.3/0.3/0.3초에 음악을 겹칩니다. 음악 때문에 기존 이동 시간이 더 길어지지 않습니다.
                Task fadeOut = Audio != null ? Audio.FadeSceneMusicAsync(0, .3f, lifetime.Token) : Task.CompletedTask;
                await _screenPresenter.FadeSceneAsync(async () =>
                {
                    await fadeOut;
                    try { await move(); }
                    finally
                    {
                        if (Audio != null && !destroyCancellationToken.IsCancellationRequested)
                            fadeIn = Audio.FadeSceneMusicAsync(1, .3f, destroyCancellationToken);
                    }
                }, lifetime.Token, showLoading);
            }
            finally
            {
                try
                {
                    if (fadeIn != null) await fadeIn;
                    else if (Audio != null && !destroyCancellationToken.IsCancellationRequested)
                        await Audio.FadeSceneMusicAsync(1, .3f, destroyCancellationToken);
                }
                finally { _sceneTravelMusicActive = false; }
            }
        }

        public MatchSession StartMatch(MatchConfig config, MatchState initialState, IModeRules modeRules)
        {
            return StartMatch(config, initialState, modeRules, BattlefieldSpatialInput.Empty);
        }

        public MatchSession StartMatch(
            MatchConfig config,
            MatchState initialState,
            IModeRules modeRules,
            BattlefieldSpatialInput battlefieldInput)
        {
            return StartMatch(config, initialState, modeRules, battlefieldInput,
                BattlefieldDynamicSpatialInput.Empty, BattlefieldGridConfiguration.Default);
        }

        public MatchSession StartMatch(
            MatchConfig config,
            MatchState initialState,
            IModeRules modeRules,
            BattlefieldSpatialInput battlefieldInput,
            BattlefieldDynamicSpatialInput dynamicBattlefieldInput,
            BattlefieldGridConfiguration battlefieldGridConfiguration)
        {
            ThrowIfUnavailable();
            var nextMatch = Services.MatchSessions.Create(config, initialState, modeRules, battlefieldInput,
                dynamicBattlefieldInput, battlefieldGridConfiguration);
            try
            {
                nextMatch.Start();
            }
            catch
            {
                nextMatch.Dispose();
                throw;
            }

            try
            {
                EndCurrentMatch();
            }
            catch (Exception endingError)
            {
                // 이전 세션 정리에 실패해도 아직 소유권을 넘기지 않은 새 세션을 누수시키지 않습니다.
                try
                {
                    nextMatch.Dispose();
                }
                catch (Exception nextError)
                {
                    throw new AggregateException("Match replacement and rollback both failed.", endingError, nextError);
                }
                throw;
            }
            _currentMatch = nextMatch;
            Services.Screens.BindMatch(config.MatchId);
            _completionSubscription = nextMatch.Events.Subscribe(fact =>
            {
                if (fact is MatchCompleted completed && _currentMatch == nextMatch)
                    OnNetworkMatchCompleted(completed.Completion);
            });
#if UNITY_EDITOR
            PublishBattlefieldSnapshot(_currentMatch.Battlefield);
#endif
            return nextMatch;
        }

        public void UpdateBattlefieldParticipants(BattlefieldDynamicSpatialInput dynamicInput)
        {
            ThrowIfUnavailable();
            if (_currentMatch == null)
                throw new InvalidOperationException("There is no active match.");
            _currentMatch.UpdateBattlefieldParticipants(dynamicInput);
#if UNITY_EDITOR
            PublishBattlefieldSnapshot(_currentMatch.Battlefield);
#endif
        }

        public void ReconfigureBattlefieldGrid(BattlefieldGridConfiguration configuration)
        {
            ThrowIfUnavailable();
            if (_currentMatch == null)
                throw new InvalidOperationException("There is no active match.");
            _currentMatch.ReconfigureBattlefieldGrid(configuration);
#if UNITY_EDITOR
            PublishBattlefieldSnapshot(_currentMatch.Battlefield);
#endif
        }

        public void UpdateBattlefieldTurretLayout(BattlefieldSpatialInput staticInput)
        {
            ThrowIfUnavailable();
            if (_currentMatch == null)
                throw new InvalidOperationException("There is no active match.");
            _currentMatch.UpdateBattlefieldTurretLayout(staticInput);
#if UNITY_EDITOR
            PublishBattlefieldSnapshot(_currentMatch.Battlefield);
#endif
        }

        public MatchCompletion CompleteCurrentMatch(MatchOutcome outcome, long eventSequence)
        {
            ThrowIfUnavailable();
            if (_currentMatch == null)
                throw new InvalidOperationException("There is no active match.");
            return _currentMatch.Complete(outcome, eventSequence);
        }

        public bool TryEndMatch(MatchId expectedMatchId)
        {
            if (expectedMatchId.IsEmpty || expectedMatchId != CurrentMatchId)
                return false;
            EndCurrentMatch();
            return true;
        }

        /// <summary>일반/저장 입장 실패 시 그 작업이 만든 Match만 정리합니다. 다른 Match나 결과 전송 gate는 건너뛰지 않습니다.</summary>
        internal void EndFailedMissionArrival(MatchId expectedMatchId)
        {
            if (expectedMatchId.IsEmpty)
                return;
            if (NetworkMatches?.Descriptor?.Config.MatchId == expectedMatchId && !NetworkMatches.TryEnd())
                throw new InvalidOperationException("The failed arrival cannot end while its final result is pending.");
            TryEndMatch(expectedMatchId);
        }

        public void EndCurrentMatch()
        {
            if (_currentMatch == null)
                return;
            _completionSubscription?.Dispose();
            _completionSubscription = null;
            var endingMatch = _currentMatch;
            Exception growthSaveError = FlushMissionGrowthBeforeEnd();
            _currentMatch = null;
            _currentMatchTime = null;
            try
            {
                endingMatch.Dispose();
            }
            finally
            {
#if UNITY_EDITOR
                PublishBattlefieldSnapshot(null);
#endif
            }
            if (growthSaveError != null) throw new InvalidOperationException("Mission growth could not be flushed before shutdown.", growthSaveError);
        }

        private void OnApplicationQuit() => DisposeSafely();
        private void OnDestroy() => DisposeSafely();

        private void DisposeSafely()
        {
            try
            {
                Dispose();
            }
            catch (Exception exception) { Debug.LogException(exception, this); }
        }

        /// <summary>Match와 App 서비스를 모두 정리합니다. 실패는 정리가 끝난 뒤 함께 보고합니다.</summary>
        public void Dispose()
        {
            if (_isDisposed)
                return;
            _isDisposed = true;
            _sos?.Dispose();
            FinishAllyTravel();
            ForgetAlly();
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            _composedSceneHandles.Clear();
            _compositionFailures.Clear();
            var errors = new List<Exception>();
            try
            {
                if (Audio != null) Audio.Shutdown();
            }
            catch (Exception exception) { errors.Add(exception); }
            finally { Audio = null; }

            AppServices services = Services;
            if (services?.Platform is SteamPlatformService steam)
            {
                steam.SignedIn -= OnSteamSignedIn;
                steam.JoinRequested -= AcceptSteamInvite;
            }
            if (services?.NetworkMatches != null)
            {
                services.NetworkMatches.Started -= OnNetworkMatchStarted;
                services.NetworkMatches.Completed -= OnNetworkMatchCompleted;
            }
            Services = null;
            try
            {
                GameFlow?.Dispose();
            }
            catch (Exception exception) { errors.Add(exception); }
            finally { GameFlow = null; }
            try
            {
                EndCurrentMatch();
            }
            catch (Exception exception) { errors.Add(exception); }
            try
            {
                services?.Dispose();
            }
            catch (Exception exception) { errors.Add(exception); }
            try
            {
                _screenPresenter?.Dispose();
            }
            catch (Exception exception) { errors.Add(exception); }
            finally { _screenPresenter = null; }
            if (errors.Count > 0)
                throw new AggregateException("App shutdown failed after cleanup.", errors);
        }

        private void ThrowIfUnavailable()
        {
            if (_isDisposed)
                throw new ObjectDisposedException(nameof(AppRoot));
            if (Services == null)
                throw new InvalidOperationException("AppRoot has not been initialized.");
        }

        private void OnSceneLoaded(Scene scene, LoadSceneMode mode)
        {
            _compositionFailures.Remove(scene.path);
            if (!ComposeScene(scene, resetScreenContext: mode == LoadSceneMode.Single))
                return;
            if (NetworkSession?.State == NetworkConnectionState.ConnectedClient && GameFlow != null &&
                (scene.path == GameFlow.Routes.MainMenuScene || scene.path == GameFlow.Routes.SpaceshipScene))
                GameFlow.AdoptSynchronizedScene(scene.path, false);
        }

        // Match가 직접 시작된 경우에도 실제 조립 완료 Scene과 App 표시 위치를 일치시킵니다.
        internal void ObserveComposedNetworkMission(string sceneKey)
        {
            if (GameFlow != null && !GameFlow.IsTransitioning)
                GameFlow.AdoptSynchronizedScene(sceneKey, true);
        }

        private void OnNetworkMatchStarted(NetworkMatchDescriptor descriptor) => Services?.Screens.BindMatch(descriptor.Config.MatchId);
        private void OnNetworkMatchCompleted(MatchCompletion completion)
        {
            if (_activeMission != null && _activeMission.PresentsBossVictory(completion)) return;
            if (!_isDisposed && _screenPresenter != null)
                Services.Screens.ShowResult(completion);
        }

        /// <summary>화면의 재시작/복귀 의도를 Match 종료와 실제 Scene 교체에 연결하는 조립 경계입니다.</summary>
        public async Task ReplaceGameplaySceneAsync(string scenePath, CancellationToken token = default)
        {
            ThrowIfUnavailable();
            token.ThrowIfCancellationRequested();
            if (!Services.SceneFlow.CanLoad(scenePath))
                throw new ArgumentException("The Scene is unavailable in Build Settings.", nameof(scenePath));
            string restriction = GetSceneTravelRestriction(scenePath == DefaultMainMenuScene);
            if (!string.IsNullOrEmpty(restriction))
                throw new InvalidOperationException(restriction);
            bool fadeMusic = !_sceneTravelMusicActive;
            try
            {
                if (fadeMusic && Audio != null) await Audio.FadeSceneMusicAsync(0, .3f, token);
                if (NetworkMatches?.Descriptor != null && !NetworkMatches.TryEnd())
                    throw new InvalidOperationException("Final result transmission is pending; wait before leaving.");
                EndCurrentMatch();
                PrepareAllyTravel(scenePath);
                await Services.SceneTransitions.ReplaceAsync(scenePath, token);
                // GameFlow 출격은 네트워크 준비 장벽이 끝나야 동료의 귀속이 확정된다.
                if (GameFlow?.IsTransitioning != true || scenePath != DefaultStage1Scene) FinishAllyTravel();
            }
            catch
            {
                FinishAllyTravel();
                throw;
            }
            finally
            {
                if (fadeMusic && Audio != null && !destroyCancellationToken.IsCancellationRequested)
                    await Audio.FadeSceneMusicAsync(1, .3f, destroyCancellationToken);
            }
        }

        // 버튼의 의도를 같은 GameFlow로 전달합니다. Startup 없이 직접 실행한 경우에는 기본 Scene을 사용합니다.
        private Task RestartMissionFromScreenAsync()
        {
            if (GameFlow == null)
            {
                PrepareMissionEntry(MissionEntryKind.NewMission);
                return ReplaceGameplaySceneAsync(DefaultStage1Scene);
            }
            return GameFlow.Phase == GameFlowPhase.Spaceship
                ? LaunchFromHubAsync(DefaultStage1Scene, destroyCancellationToken)
                : GameFlow.RestartMissionAsync();
        }

        private async Task ReturnToHubFromScreenAsync()
        {
            if (GameFlow != null) await GameFlow.ReturnToSpaceshipAsync();
            else await ReplaceGameplaySceneAsync(DefaultHubScene);
            // 허브 도착에 성공한 명시 귀환만 이전 복귀 오류를 닫습니다. 실패한 이동은 재시도 의도를 보존합니다.
            CompleteMissionRecovery();
        }

        private const string DefaultMainMenuScene = "Assets/Scenes/Bootstrap/Startup.unity";

        private async Task ReturnToMainMenuFromScreenAsync()
        {
            if (GameFlow?.Phase == GameFlowPhase.MainMenu && !Services.IsPlatformReadyForPlay)
            {
                Screens.ClosePlatformFailure();
                return;
            }
            // 메인에서 대기 중인 대원을 출격 준비가 끝난 것으로 알리지 않습니다.
            if (_sos?.Ready == true) _sos.SetReady(_sos.Directory.CurrentLobby, false);
            if (GameFlow != null) await GameFlow.OpenMainMenuAsync();
            else await ReplaceGameplaySceneAsync(DefaultMainMenuScene);
            CompleteMissionRecovery();
        }

        /// <summary>앱 시작, 실패 화면과 Game Debugger가 진행 중인 로그인 한 건을 공유합니다.</summary>
        public Task RetryPlatformAsync()
        {
            ThrowIfUnavailable();
            if (IsPlatformSigningIn || Services.IsPlatformReadyForPlay) return _platformSignIn;
            return _platformSignIn = InitializePlatformAsync();
        }

        private async Task InitializePlatformAsync()
        {
            PlatformSignInError = string.Empty;
            try
            {
                await Services.Platform.SignInAsync(destroyCancellationToken);
                if (_isDisposed) return;
                if (!Services.IsPlatformReadyForPlay)
                    throw new InvalidOperationException("Steam 사용자를 확인하지 못했습니다.");
            }
            catch (Exception error)
            {
                if (_isDisposed) return;
                PlatformSignInError = "플랫폼 초기화 실패: " + error.Message;
                Debug.LogWarning(PlatformSignInError, this);
                return;
            }
            Screens.ClosePlatformFailure();
            PlatformReady?.Invoke();
        }

        internal async Task StartFromMainMenuAsync()
        {
            long screenId = Screens.LastOpenedId;
            await _platformSignIn;
            if (_isDisposed || GameFlow?.Phase != GameFlowPhase.MainMenu || GameFlow.IsTransitioning) return;
            // 설정을 열었다가 닫은 경우도 이전 시작 요청은 취소한다. 로그인 결과는 다음 시작에 재사용한다.
            if (Screens.LastOpenedId != screenId) return;
            if (Services.IsPlatformReadyForPlay) await GameFlow.EnterSpaceshipAsync();
            else Screens.ShowPlatformFailure();
        }

        private async Task RetryPlatformFromScreenAsync()
        {
            await RetryPlatformAsync();
            if (!_isDisposed && GameFlow?.Phase == GameFlowPhase.MainMenu)
                await StartFromMainMenuAsync();
        }

        private string GetSceneTravelRestriction() => GetSceneTravelRestriction(false);

        private string GetSceneTravelRestriction(bool returningToMainMenu)
        {
            if (_isDisposed || Services == null)
                return "App is stopping.";
            if (_sos?.Busy == true || _openingLobby) return "SOS 연결 중입니다.";
            if (_spaceshipTravel?.IsTransitioning == true && !_spaceshipTravel.IsLaunchingMission)
                return "우주선 출입 중입니다. 이동이 끝난 뒤 요청하세요.";
            // 직접 실행한 Stage에서 연결을 시작하기 전에는 로그인 없이도 시작 화면으로 나갈 수 있다.
            bool leavingBeforeConnection = returningToMainMenu && CurrentMatchId.IsEmpty &&
                (NetworkSession == null || NetworkSession.State == NetworkConnectionState.Disconnected);
            if (!Services.IsPlatformReadyForPlay && !leavingBeforeConnection)
                return string.IsNullOrEmpty(PlatformSignInError) ? "Steam 연결 중입니다." : PlatformSignInError;
            if (Services.SceneTransitions.IsTransitioning)
                return "Scene transition in progress.";
            if (NetworkSession != null && NetworkSession.State == NetworkConnectionState.ConnectedClient)
                return "Waiting for the Host's Scene decision.";
            if (NetworkSession is NgoNetworkSession ngo && ngo.IsServer &&
                (ngo.ConnectedPeerIds.Count < 1 || ngo.ConnectedPeerIds.Count > 2 ||
                 ngo.ConnectedPeerIds.Count != ngo.Manager.ConnectedClientsIds.Count))
                return "Wait for the fixed one/two-player connection cohort to synchronize.";
            if (NetworkMatches?.HasPendingCompletion == true)
                return "Waiting for final result transmission.";
            return string.Empty;
        }

        private void OnSceneUnloaded(Scene scene)
        {
            _composedSceneHandles.Remove(scene.handle);
            _compositionFailures.Remove(scene.path);
        }

        private bool ComposeScene(Scene scene, bool resetScreenContext = false)
        {
            if (Services == null || !scene.IsValid() || !scene.isLoaded)
                return false;

            UnityEngine.Object context = this;
            try
            {
                // 화면 정리와 Feature 연결도 입장 준비에 포함합니다. 실패하면 호출자가 즉시 원인을 읽습니다.
                if (resetScreenContext)
                    Services.Screens.ResetContext();
                if (_composedSceneHandles.Contains(scene.handle))
                    return true;

                // 직접 Scene 실행의 메뉴 귀환도 기존 Hub 조립을 사용합니다. 진행 Match의 Additive 방문은 제외합니다.
                string hubScene = GameFlow?.Routes.SpaceshipScene ?? DefaultHubScene;
                SceneComposition.SpaceshipHubCompositionRoot relocatedHub = null;
                SceneComposition.SpaceshipHubCompositionRoot returnedHub = null;
                if (scene.path == hubScene && _currentMatch == null && NetworkMatches?.Descriptor == null)
                {
                    relocatedHub = scene.GetRootGameObjects()
                        .Select(root => root.GetComponentInChildren<SceneComposition.SpaceshipHubCompositionRoot>(true))
                        .FirstOrDefault(hub => hub != null);
                    bool requestedRoomReturn = _pendingRoomReturnHub != null &&
                        scene.name == _pendingRoomReturnSceneName;

                    if (requestedRoomReturn)
                    {
                        SceneComposition.SpaceshipHubCompositionRoot requestedHub =
                            _pendingRoomReturnHub.GetComponent<SceneComposition.SpaceshipHubCompositionRoot>();
                        if (requestedHub == null || requestedHub.transform.parent != null ||
                            (relocatedHub != null && relocatedHub != requestedHub))
                        {
                            throw new InvalidOperationException(
                                "The requested room Hub could not be matched to the loaded spaceship Scene.");
                        }
                        Transform destinationDoor = scene.GetRootGameObjects()
                            .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                            .FirstOrDefault(child => child.name == _pendingRoomReturnDoorName);
                        if (destinationDoor == null)
                            throw new InvalidOperationException(
                                "우주선 목적지 문을 찾을 수 없습니다: " + _pendingRoomReturnDoorName);
                        relocatedHub = requestedHub;
                        returnedHub = requestedHub;
                        if (relocatedHub.gameObject.scene != scene)
                            SceneManager.MoveGameObjectToScene(relocatedHub.gameObject, scene);
                        _pendingRoomReturnDoor = destinationDoor;
                    }
                    else if (relocatedHub == null)
                    {
                        var hub = new GameObject("Core Starting Hub");
                        SceneManager.MoveGameObjectToScene(hub, scene);
                        relocatedHub = hub.AddComponent<SceneComposition.SpaceshipHubCompositionRoot>();
                    }
                }

                var compositionRoots = new List<ISceneCompositionRoot>();
                foreach (GameObject rootObject in scene.GetRootGameObjects())
                {
                    foreach (MonoBehaviour behaviour in rootObject.GetComponentsInChildren<MonoBehaviour>(true))
                    {
                        context = behaviour;
                        if (behaviour is TeamHJD.Game.Presentation.Scene.ISpaceshipTravelConsumer travelConsumer)
                            travelConsumer.BindSpaceshipTravel(_spaceshipTravel);
                        if (behaviour is TeamHJD.Game.Presentation.Scene.IUiDisplaySettingsConsumer displayConsumer)
                            displayConsumer.BindUiDisplaySettings(DisplaySettings);
                        if (behaviour is ISceneCompositionRoot compositionRoot && behaviour.isActiveAndEnabled &&
                            !ReferenceEquals(behaviour, returnedHub))
                            compositionRoots.Add(compositionRoot);
                    }
                }
                context = this;

                if (returnedHub != null && returnedHub.gameObject.scene == scene)
                    _composedSceneHandles.Add(scene.handle);
                if (compositionRoots.Count == 0)
                    return true;
                if (compositionRoots.Count > 1)
                    throw new InvalidOperationException(
                        $"Scene '{scene.name}' has {compositionRoots.Count} active composition roots. Keep one composition root per scene.");

                context = compositionRoots[0] as MonoBehaviour;
                compositionRoots[0].Compose(this);
                _composedSceneHandles.Add(scene.handle);
                return true;
            }
            catch (Exception exception)
            {
                RecordCompositionFailure(scene.path, exception);
                Debug.LogException(exception, context);
                return false;
            }
        }

#if UNITY_EDITOR
        private void PublishBattlefieldSnapshot(BattlefieldSpatialSnapshot snapshot)
        {
            try
            {
                BattlefieldSnapshotChanged?.Invoke(snapshot);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception);
            }
        }
#endif
    }
}
