// Stage의 실제 연결과 Host/Client Scene 조립을 App 서비스에 연결합니다.
// 연결 시작·참가자 준비·Match 시작은 별도 API이며 접속 수로 자동 시작하지 않습니다.
// 싱글 진입만 같은 명시 API를 순서대로 호출합니다. Feature 객체 복제는 각 담당의 책임입니다.
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Infrastructure;
using TeamHJD.Game.Presentation.Scene;
using Unity.Netcode;
using UnityEngine;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    [DisallowMultipleComponent]
    public sealed class InitialStageNetworkBinding : MonoBehaviour
    {
        [SerializeField] private NetworkManager _manager;
        [SerializeField] private GameObject _matchAnchorPrefab;
        [SerializeField] private InitialStageNetworkEntry _entry = InitialStageNetworkEntry.Manual;
        [SerializeField, Min(0.1f)] private float _turretInteractionDistance = 10f;
        private TurretCommandSceneScope _turretCommands;
        private NetworkFieldPlayerScope _fieldPlayers;
        private FieldAllyHandoff _ally;
        private bool _handoffAttempted;

        // 연결이 끊겨도 슬롯 복원과 동료 등록이 끝나기 전에는 핑을 전달하지 않습니다.
        internal bool CanGuideAlly => _session?.IsServer == true && _matches?.IsGameplayRunning == true &&
            _matches.ConnectedParticipantCount == 1 && (_matches.Descriptor.Participants.Count == 1 || _ally != null);

        public ITurretCommandRequester TurretCommands => _turretCommands?.Requester;
        public ITurretPresentationSource TurretPresentation => _turretCommands?.Presentation;
        internal NetworkBossParty BossParty { get; private set; }
        public MatchTeamPings TeamPings { get; private set; }
        /// <summary>같은 전장에 있는 동료의 최근 위치와 체력입니다. 미수신·이탈·종료 시 null입니다.</summary>
        public FieldPartnerState? FieldPartner => _fieldPlayers?.Partner;
        /// <summary>Host가 차감한 공용 구조 시간. Client는 마지막 표본이 없거나 오래됐으면 표시하지 않는다.</summary>
        public double? SharedRescueSeconds => _fieldPlayers?.SharedRescueSeconds;

        /// <summary>Player/UI의 서버 spawn·교체 경로가 현재 Match의 실제 Host 측 actor를 등록합니다.</summary>
        /// <returns>호출자가 교체·despawn·Match 해제 시 Dispose할 등록 lease입니다. GameObject의 수명을 소유하지 않습니다.</returns>
        /// <remarks>현재 Match의 명령 scope 조립 후 호출합니다. Client가 제출한 좌표를 actor의 권위 위치로 사용하지 않습니다.</remarks>
        public IDisposable RegisterAuthorityPlayerActor(MatchId matchId, PlayerId playerId, GameObject actor)
        {
            if (_turretCommands == null || _turretCommands.MatchId != matchId)
                throw new InvalidOperationException("Register the actor against the current Match command scope.");
            var config = _matches?.Descriptor?.Config;
            if (actor == null || config == null || config.MatchId != matchId ||
                (actor.scene != gameObject.scene && !_scene.IsCurrentBossActor(playerId, actor)))
                throw new InvalidOperationException("Register the actual actor in its prepared Match.");
            int slot = -1;
            for (int index = 0; index < config.Players.Count; index++)
                if (config.Players[index].PlayerId == playerId)
                {
                    slot = index;
                    break;
                }
            if (slot < 0)
                throw new InvalidOperationException("The actor is not a Match participant.");
            var identity = actor.GetComponent<PlayerActorIdentity>();
            if (identity != null && !identity.PlayerId.IsEmpty && identity.PlayerId != playerId)
                throw new InvalidOperationException("The actor belongs to another logical Player.");
            if (identity == null)
                identity = actor.AddComponent<PlayerActorIdentity>();
            if (identity.PlayerId.IsEmpty)
                identity.Bind(playerId, slot);
            else
                identity.BindCheckpointSlot(slot);

            var commands = _turretCommands.RegisterAuthorityActor(playerId, actor, _scene);
            try { return new AuthorityActorLease(commands, _scene.RegisterAuthorityPresence(playerId, actor)); }
            catch { commands.Dispose(); throw; }
        }
        private sealed class AuthorityActorLease : IDisposable
        {
            private IDisposable _commands, _presence;
            public AuthorityActorLease(IDisposable commands, IDisposable presence)
            {
                _commands = commands;
                _presence = presence;
            }
            public void Dispose()
            {
                var commands = _commands;
                var presence = _presence;
                _commands = null;
                _presence = null;
                try
                {
                    presence?.Dispose();
                }
                finally { commands?.Dispose(); }
            }
        }
        private AppRoot _app;
        private InitialStageCompositionRoot _scene;
        private NgoNetworkSession _session;
        private NetworkMatchCoordinator _matches;
        private RegionReplicationSession _regions;
        private EnvironmentReplicationSession _environments;
        private NetworkMatchAnchor _anchor;
        private MatchTimeSceneReplication _timeReplication;
        private IRegionGridSource _anchorSource;
        private NetworkMatchDescriptor _anchorDescriptor;
        private bool _entryPending;
        private bool _disposed;
        public NetworkMatchCoordinator Matches => _matches;
        public INetworkSession Connection => _session;
        /// <summary>Feature에는 연결을 열거나 닫을 수 없는 실제 상태만 전달합니다.</summary>
        public INetworkConnectionStatus ConnectionStatus => _session;
        public string LastFailure { get; private set; } = string.Empty;

        public void Initialize(AppRoot app, InitialStageCompositionRoot scene)
        {
            if (_app != null)
                throw new InvalidOperationException("Network Scene is already initialized.");
            if (app == null || scene == null)
                throw new ArgumentNullException(app == null ? nameof(app) : nameof(scene));
            if (_manager == null)
                throw new InvalidOperationException("Assign the Scene NetworkManager.");
            _app = app;
            _scene = scene;
            GameObject discardedNetworkRoot = null;
            bool createdConnection = app.NetworkSession == null;
            if (app.NetworkSession == null)
            {
                _session = new NgoNetworkSession(_manager);
                app.AttachNetworkSession(_session);
            }
            else
            {
                _session = app.NetworkSession as NgoNetworkSession ??
                    throw new InvalidOperationException("This Scene requires an NGO App session.");
                if (_session.Manager != _manager)
                {
                    // NGO Scene 동기화로 다시 제작된 이 Scene의 후보만 제거합니다.
                    // 임의의 전역 NetworkManager를 찾아 소유권을 빼앗지 않습니다.
                    NetworkManager duplicate = _manager;
                    if (duplicate.IsListening)
                        throw new InvalidOperationException("A second live Scene connection exists.");
                    discardedNetworkRoot = duplicate.gameObject;
                    duplicate.gameObject.SetActive(false);
                    Destroy(duplicate.gameObject);
                    _manager = _session.Manager;
                }
            }
            if (_manager == null)
                throw new InvalidOperationException("The App NetworkManager was destroyed.");
            if (_matchAnchorPrefab == null || _matchAnchorPrefab.GetComponent<NetworkMatchAnchor>() == null ||
                _matchAnchorPrefab.GetComponent<NetworkObject>() == null)
                throw new InvalidOperationException("Assign the registered Match anchor prefab.");
            if (!_manager.NetworkConfig.Prefabs.Contains(_matchAnchorPrefab))
                _manager.AddNetworkPrefab(_matchAnchorPrefab);
            MonoBehaviour consumer = SelectEncounterConsumer(_scene.AuthoredEncounterConsumer,
                _manager, discardedNetworkRoot);
            ((IAppOwnedEncounterMatchConsumer)consumer).UseAppNetworkOwnership(_session);
            _scene.SetNetworkEncounterConsumer(consumer);
            _session.StateChanged += OnConnectionState;
            _session.PeerConnected += OnPeerConnected;
            EnsureTransports();
            if (createdConnection)
                app.SceneTransitions.SetSceneFlow(new NgoSceneFlow(_manager, app.Services.SceneFlow,
                    () => app.NetworkMatches == null || app.NetworkMatches.Descriptor == null));
            // Steam 2인 출격은 AppGameFlowHost에서 연결합니다. 한 프레임 먼저 싱글로 시작하지 않습니다.
            if (app.Platform is SteamPlatformService steam && steam.Departure != null) return;
            _entryPending = _session.State == NetworkConnectionState.Disconnected ||
                (_entry == InitialStageNetworkEntry.SinglePlayerHost && _session.IsServer &&
                 _session.ConnectedPeerIds.Count == 1 && _matches.Descriptor == null);
        }

        /// <summary>Scene의 명시 소비자를 우선합니다. 이전 Scene 형식만 기존 App 루트 소비자를 사용합니다.</summary>
        private static MonoBehaviour SelectEncounterConsumer(MonoBehaviour authored, NetworkManager manager,
            GameObject discardedNetworkRoot)
        {
            // NGO 재로드로 폐기하는 옛 형식의 복제 객체는 현재 App 소유자를 대신할 수 없습니다.
            if (authored != null && authored.gameObject != discardedNetworkRoot)
            {
                if (!authored.isActiveAndEnabled || authored is not IAppOwnedEncounterMatchConsumer)
                    throw new InvalidOperationException("The authored Encounter consumer must be active and App-owned.");
                return authored;
            }

            var legacy = manager.GetComponents<MonoBehaviour>()
                .Where(item => item.isActiveAndEnabled && item is IAppOwnedEncounterMatchConsumer).ToArray();
            if (legacy.Length != 1)
                throw new InvalidOperationException("Assign one explicit Scene Encounter consumer.");
            return legacy[0];
        }

        public bool TryStartHost()
        {
            ThrowIfUnavailable();
            if (!_app.Services.IsPlatformReadyForPlay) return false;
            bool started = _session.TryStartHost();
            EnsureTransports();
            return started;
        }

        /// <summary>연결 전 진입 흐름을 선택합니다. 연결 중인 세션의 역할을 바꾸지 않습니다.</summary>
        public void ConfigureEntry(InitialStageNetworkEntry entry)
        {
            if (!Enum.IsDefined(typeof(InitialStageNetworkEntry), entry))
                throw new ArgumentOutOfRangeException(nameof(entry));
            if (_session != null && _session.State != NetworkConnectionState.Disconnected)
                throw new InvalidOperationException("Choose the entry flow before opening the connection.");
            _entry = entry;
        }

        public bool TryStartClient()
        {
            ThrowIfUnavailable();
            if (!_app.Services.IsPlatformReadyForPlay) return false;
            bool started = _session.TryStartClient();
            EnsureTransports();
            return started;
        }

        /// <summary>현재 실제 접속자 1~2명을 고정합니다. 이후 참가자는 이 Match에 합류하지 않습니다.</summary>
        public bool TryPrepareMatch()
        {
            ThrowIfUnavailable();
            if (!_app.Services.IsPlatformReadyForPlay) return false;
            EnsureTransports();
            if (!_session.IsServer || _matches == null || _matches.Phase == NetworkMatchPhase.Running)
                return false;
            ulong[] connections = _session.ConnectedPeerIds.OrderBy(id => id).ToArray();
            if (_manager.NetworkConfig.NetworkTransport is SteamLobbyTransport && connections.Length != 2)
                return false;
            if (connections.Length < 1 || connections.Length > 2 || !connections.Contains(_session.LocalConnectionId))
                return false;
            if (!connections.SequenceEqual(_manager.ConnectedClientsIds.OrderBy(id => id)))
                return false;
            var participants = connections.Select(id => new MatchParticipantBinding(id,
                id == _session.LocalConnectionId ? InitialStageCompositionRoot.LocalPlayerId : new PlayerId("peer-" + id),
                id == _session.LocalConnectionId)).ToArray();
            var mode = participants.Length == 1 ? MatchMode.Story : MatchMode.Cooperative;
            var config = InitialStageCompositionRoot.CreateStageMatchConfig(new MatchId(Guid.NewGuid().ToString("N")), mode,
                participants.Select(binding => new PlayerLoadoutSnapshot(binding.PlayerId, null)));
            config = _app.ConfigureCheckpointArrival(gameObject.scene.path, config);
            RegionSceneBinding region = _scene.RegionBinding;
            if (region == null)
                throw new InvalidOperationException("The network Scene requires region authoring.");
            _scene.ValidateStageSetup(config);
            RegionGridDefinition definition = region.CaptureInitialDefinition();
            var skills = _scene.AuthoredSkillLoadout;
            return _matches.TryPrepare(config, definition, region.InitialMode, participants,
                skills == null ? null : skills.IsValidForDeparture);
        }

        private async Task ConnectLobbyAsync(SteamPlatformService steam, CancellationToken cancellation)
        {
            var pair = steam.Departure;
            var sockets = _manager.GetComponent<SteamLobbyTransport>();
            if (sockets == null) sockets = _manager.gameObject.AddComponent<SteamLobbyTransport>();
            sockets.Configure(steam, _manager);
            try
            {
                if (!(pair.IsHost ? TryStartHost() : TryStartClient()))
                    throw new InvalidOperationException("Steam 연결을 시작하지 못했습니다.");
                if (pair.IsHost) steam.PublishListening();
                while (pair.IsHost ? _session.ConnectedPeerIds.Count != 2 : _session.State != NetworkConnectionState.ConnectedClient)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (_disposed || !_session.IsListening || !pair.Matches(steam.CurrentLobby) ||
                        _session.State == NetworkConnectionState.Faulted)
                        throw new InvalidOperationException("Steam 연결 준비 중 로비 또는 세션이 종료됐습니다.");
                    await Task.Yield();
                }
            }
            catch
            {
                if (!_disposed) _session.Shutdown();
                if (!_session.IsListening && _manager != null && !_manager.ShutdownInProgress) sockets.Shutdown();
                throw;
            }
        }

        /// <summary>Host의 명시 출격 흐름이 NGO 전체 Scene 로드 완료 후 호출합니다. 전원 준비가 끝나야 시작합니다.</summary>
        internal async Task StartAfterSceneTravelAsync(CancellationToken cancellation)
        {
            ThrowIfUnavailable();
            if (_app.Platform is SteamPlatformService steam && steam.Departure != null && !_session.IsListening)
                await ConnectLobbyAsync(steam, cancellation);
            if (!_session.IsServer)
                return;
            _entryPending = false;
            if (_matches?.IsGameplayRunning == true)
                return;
            if (_matches?.Phase != NetworkMatchPhase.Preparing && !TryPrepareMatch())
                throw new InvalidOperationException("The current shared Scene could not prepare its fixed participants.");
            var descriptor = _matches.Descriptor;
            try
            {
                while (!_matches.CanStart)
                {
                    cancellation.ThrowIfCancellationRequested();
                    if (_disposed || !_session.IsServer || _matches.Descriptor != descriptor ||
                        _matches.Phase != NetworkMatchPhase.Preparing)
                        throw new InvalidOperationException("The prepared Match changed before shared readiness.");
                    await Task.Yield();
                }
                cancellation.ThrowIfCancellationRequested();
                if (!TryStartMatch())
                    throw new InvalidOperationException("The prepared Host Match could not start.");
            }
            catch
            {
                if (!_disposed && _session.IsServer && _matches.Descriptor == descriptor)
                    _matches.TryEnd();
                throw;
            }
        }

        public bool TryStartMatch()
        {
            ThrowIfUnavailable();
            return _matches != null && _matches.TryStart();
        }
        public bool TryEndMatch()
        {
            ThrowIfUnavailable();
            return _matches != null && _matches.TryEnd();
        }
        public void ShutdownConnection()
        {
            ThrowIfUnavailable();
            _session.Shutdown();
        }

        private void OnConnectionState(NetworkConnectionState state)
        {
            // App 종료 알림은 Port 재조립 신호가 아닙니다.
            if (state == NetworkConnectionState.Hosting || state == NetworkConnectionState.ConnectedClient ||
                state == NetworkConnectionState.StartingClient)
                EnsureTransports();
        }

        private void EnsureTransports()
        {
            if (_disposed || _app == null || _manager == null || !_manager.IsListening || _manager.CustomMessagingManager == null)
                return;
            if (_app.NetworkMatches == null)
            {
                var transport = new NgoMatchLifecycleTransport(_manager);
                try
                {
                    _app.AttachNetworkMatchTransport(transport);
                }
                catch { transport.Dispose(); throw; }
            }
            if (_app.NetworkRegions == null)
            {
                var transport = new NgoRegionSnapshotTransport(_manager);
                try
                {
                    _app.AttachRegionSnapshotTransport(transport);
                }
                catch { transport.Dispose(); throw; }
            }
            if (_app.NetworkTurretCommands == null)
            {
                var transport = new NgoTurretCommandTransport(_manager);
                try
                {
                    _app.AttachTurretCommandTransport(transport);
                }
                catch { transport.Dispose(); throw; }
            }
            if (_app.NetworkEnvironments == null)
            {
                var transport = new NgoEnvironmentTransport(_manager);
                try
                {
                    _app.AttachEnvironmentTransport(transport);
                }
                catch { transport.Dispose(); throw; }
            }
            if (_app.NetworkTurretPresentation == null)
            {
                var transport = new NgoTurretPresentationTransport(_manager);
                try
                {
                    _app.AttachTurretPresentationTransport(transport);
                }
                catch { transport.Dispose(); throw; }
            }
            if (ReferenceEquals(_matches, _app.NetworkMatches))
                return;
            _matches = _app.NetworkMatches;
            _regions = _app.NetworkRegions;
            _environments = _app.NetworkEnvironments;
            _matches.Preparing += OnPreparing;
            _matches.Started += OnStarted;
            _matches.Ended += OnEnded;
            _regions.SourceChanged += OnRegionSource;
            _environments.SourceChanged += OnEnvironmentSource;
            if (_matches.Phase == NetworkMatchPhase.Preparing)
                OnPreparing(_matches.Descriptor);
            else if (_matches.Phase == NetworkMatchPhase.Running)
            {
                OnStarted(_matches.Descriptor);
                if (!_session.IsServer && _regions.Source != null)
                    OnRegionSource(_regions.Source);
                if (!_session.IsServer && _environments.Source != null)
                    OnEnvironmentSource(_environments.Source);
            }
        }

        private void OnPreparing(NetworkMatchDescriptor descriptor)
        {
            try
            {
                _scene.ValidateNetworkPreparation(descriptor);
                MatchSkillLoadout skills = null;
                if (!_session.IsServer && _scene.AuthoredSkillLoadout is { } source)
                {
                    var owner = InitialStageCompositionRoot.LocalPlayerId;
                    var slot = GrowthSaveService.SlotForOwner("player/" + owner.Value);
                    // 우주선 성장 저장과 같은 로컬 계정만 읽고, 전송 데이터에는 출격 스킬만 포함합니다.
                    var growth = _app.Services.CheckpointStore?.LoadAsync(slot).GetAwaiter().GetResult();
                    skills = source.ReadForDeparture(growth, _app.Services.CheckpointPayloads, owner, _app.Services.InputLocks);
                }
                _matches.MarkLocalReady(skills);
            }
            catch (Exception error) { FailMatch(error); throw; }
        }

        private void OnStarted(NetworkMatchDescriptor descriptor)
        {
            try
            {
                _scene.ComposeNetworkMatch(_matches, _session.IsServer, _session.LocalConnectionId);
                if (_turretCommands != null)
                    throw new InvalidOperationException("Release the previous command scope first.");
                _turretCommands = new TurretCommandSceneScope(_matches, _session, _app.NetworkTurretCommands, _app.NetworkTurretPresentation,
                    _scene.GetComponent<TurretMatchBinding>(), _scene.RegionBinding.ControlUnit,
                    _scene.LocalPlayerActors, _turretInteractionDistance);
                if (descriptor.Participants.Count > 1)
                {
                    _fieldPlayers = new NetworkFieldPlayerScope(_manager, _scene, this);
                    if (_scene.TryGetComponent<FinalBattleSceneDriver>(out var driver))
                        BossParty = new NetworkBossParty(_manager, _matches, _scene, driver,
                            () => _fieldPlayers?.PauseCombatSceneTransfer() ?? 0,
                            (destination, lastState) => _fieldPlayers?.SetCombatScene(destination, lastState));
                }
                if (_session.IsServer)
                {
                    _regions.BindHostSource(_scene.RegionBinding.Source);
                    _environments.BindHostSource(_scene.EnvironmentSource);
                    SpawnAnchor(descriptor, _scene.RegionBinding.Source);
                }
                else if (_environments.Source != null)
                    OnEnvironmentSource(_environments.Source);
                _timeReplication = new MatchTimeSceneReplication(_manager, descriptor, _scene, _anchor);
                TeamPings = new MatchTeamPings(_manager, descriptor);
                if (_session.IsServer) TeamPings.LocalIntentAccepted += _scene.OnLocalPingIntent;
                _timeReplication.Pump();
                _app.ObserveComposedNetworkMission(gameObject.scene.path);
            }
            catch (Exception error) { FailMatch(error); throw; }
        }

        internal void ApplyGuestSkills(ulong connection, GameObject actor)
        {
            if (_matches.GetGuestSkills(connection) is not { } skills) return;
            var target = actor.GetComponent<IMatchSkillLoadout>() ??
                throw new InvalidOperationException("게스트 캐릭터의 출격 스킬을 적용할 컴포넌트가 없습니다.");
            target.ApplyForMatch(skills);
        }

        private void FailMatch(Exception error)
        {
            LastFailure = error.Message;
            _app?.RecordCompositionFailure(gameObject.scene.path, error);
            if (_session?.IsServer == true)
                _matches?.TryEnd();
            else
                _session?.Shutdown();
        }

        private void SpawnAnchor(NetworkMatchDescriptor descriptor, IRegionGridSource source)
        {
            if (_anchor != null)
                throw new InvalidOperationException("The previous Match anchor is still alive.");
            NetworkObject spawned = NetworkObject.InstantiateAndSpawn(_matchAnchorPrefab, _manager,
                destroyWithScene: true, rotation: Quaternion.identity);
            if (spawned == null)
                throw new InvalidOperationException("Match anchor spawn was rejected by NGO.");
            _anchor = spawned.GetComponent<NetworkMatchAnchor>();
            _anchorDescriptor = descriptor;
            _anchorSource = source;
            _anchor.ApplyAuthorityState(descriptor, source.Snapshot);
            _anchorSource.Changed += OnRegionChanged;
        }

        private void OnRegionChanged(RegionGridSnapshot snapshot)
        {
            if (_anchor != null && _anchor.IsSpawned)
                _anchor.ApplyAuthorityState(_anchorDescriptor, snapshot);
        }

        private void ReleaseAnchor()
        {
            var time = _timeReplication;
            var pings = TeamPings;
            var party = BossParty;
            BossParty = null;
            _timeReplication = null;
            TeamPings = null;
            try
            {
                try { party?.Dispose(); }
                finally
                {
                    try { pings?.Dispose(); }
                    finally { time?.Dispose(); }
                }
            }
            finally
            {
                if (_anchorSource != null)
                    _anchorSource.Changed -= OnRegionChanged;
                _anchorSource = null;
                _anchorDescriptor = null;
                NetworkMatchAnchor anchor = _anchor;
                _anchor = null;
                if (anchor != null && anchor.IsSpawned && anchor.IsServer)
                    anchor.NetworkObject.Despawn(true);
            }
        }

        private void OnEnded(MatchId matchId)
        {
            try
            {
                ReleaseCommandScope();
            }
            finally { try { ReleaseAnchor(); } finally { _scene.ReleaseNetworkMatch(matchId); } }
        }
        private void ReleaseCommandScope()
        {
            var players = _fieldPlayers;
            var commands = _turretCommands;
            _fieldPlayers = null;
            _turretCommands = null;
            var ally = _ally;
            _ally = null;
            _handoffAttempted = false;
            try { players?.Dispose(); }
            finally
            {
                try { ally?.Dispose(); }
                finally { commands?.Dispose(); }
            }
        }

        internal void AppendGuestViews(System.Collections.Generic.List<Rect> views, float halfHeight) =>
            _fieldPlayers?.AppendGuestViews(views, halfHeight);

        internal bool TryGetRemoteAuthorityActor(ulong connection, out GameObject actor)
        {
            actor = null;
            return _fieldPlayers != null && _fieldPlayers.TryGetAuthorityActor(connection, out actor);
        }

        private void OnRegionSource(IRegionGridSource source)
        {
            if (!_session.IsServer && _scene != null)
                _scene.BindRegionReplica(source);
        }

        private void OnEnvironmentSource(IMatchEnvironmentSource source)
        {
            if (_session.IsServer || _scene == null)
                return;
            if (source != null && _matches.Phase != NetworkMatchPhase.Running)
                return;
            _scene.BindEnvironmentReplica(source);
        }

        public void OnAuthorityMatchReleased(MatchId matchId)
        {
            if (!_disposed && _session != null && _session.IsServer && _matches?.Descriptor?.Config.MatchId == matchId)
                _matches.TryEnd();
        }

        private void OnPeerConnected(ulong id)
        {
            if (!_session.IsServer || id == _session.LocalConnectionId)
                return;
            // SOS/도중 참가 정책이 없는 기반 단계에서는 고정 cohort 외 접속을 허용하지 않습니다.
            if (_manager.ConnectedClientsIds.Count > 2 ||
                (_matches?.Descriptor != null && !_matches.TryResolveParticipant(id, out _)))
                _manager.DisconnectClient(id);
        }

        private void PumpFieldPlayers()
        {
            if (_fieldPlayers == null) return;
            if (!_session.IsServer || !_matches.IsGameplayRunning || _matches.ConnectedParticipantCount != 1)
            {
                _fieldPlayers.Pump();
                return;
            }

            // 최대 2인 출격에서 Host만 남았습니다. NGO의 연결 종료 콜백 밖에서 한 번만 교체합니다.
            if (_handoffAttempted || _scene.DeferGuestHandoff) return;
            _handoffAttempted = true;
            try { _ally = _fieldPlayers.HandOffGuest(_scene, this); }
            catch (Exception error)
            {
                // 프리팹·복원 실패를 숨기지 않고, 기존 캐릭터를 정지한 채 Host의 전장은 유지합니다.
                Debug.LogException(error, this);
                return;
            }
            var players = _fieldPlayers;
            _fieldPlayers = null;
            players.Dispose();
        }

        private void Update()
        {
            try
            {
                _timeReplication?.Pump();
                PumpFieldPlayers();
                _turretCommands?.Pump();
                TeamPings?.Pump();
                BossParty?.Pump();
            }
            catch (Exception error) { FailMatch(error); Debug.LogException(error, this); return; }
            if (!_entryPending || _disposed || _app == null || !_app.IsInitialized) return;
            // 로그인 중에는 기다리되 실패한 요청은 매 프레임 다시 검사하지 않는다.
            if (_app.IsPlatformSigningIn) return;
            if (!_app.Services.IsPlatformReadyForPlay)
            {
                _entryPending = false;
                if (_entry == InitialStageNetworkEntry.Manual) return;
                LastFailure = string.IsNullOrEmpty(_app.PlatformSignInError)
                    ? "Steam 사용자를 확인하지 못했습니다." : _app.PlatformSignInError;
                _app.PlatformReady += ResumeEntry;
                _app.Screens.ShowPlatformFailure();
                return;
            }
            _entryPending = false;
            try
            {
                if (_entry == InitialStageNetworkEntry.Client)
                    TryStartClient();
                else if (_entry == InitialStageNetworkEntry.SinglePlayerHost && (_session.IsServer || TryStartHost()))
                {
                    if (!TryPrepareMatch() || !TryStartMatch())
                        throw new InvalidOperationException("Single-player Host could not prepare/start its Match.");
                }
            }
            catch (Exception error) { FailMatch(error); Debug.LogException(error, this); }
        }

        private void ResumeEntry()
        {
            _app.PlatformReady -= ResumeEntry;
            if (_disposed || _app.SceneTransitions.IsTransitioning) return;
            LastFailure = string.Empty;
            _entryPending = true;
        }

        private void OnDestroy()
        {
            if (_disposed)
                return;
            _disposed = true;
            if (_app != null) _app.PlatformReady -= ResumeEntry;
            if (_session != null)
            {
                _session.StateChanged -= OnConnectionState;
                _session.PeerConnected -= OnPeerConnected;
            }
            if (_matches != null)
            {
                _matches.Preparing -= OnPreparing;
                _matches.Started -= OnStarted;
                _matches.Ended -= OnEnded;
            }
            if (_regions != null)
                _regions.SourceChanged -= OnRegionSource;
            if (_environments != null)
                _environments.SourceChanged -= OnEnvironmentSource;
            try
            {
                ReleaseCommandScope();
            }
            finally
            {
                try
                {
                    ReleaseAnchor();
                }
                finally { if (_matches != null && _session.IsServer && _matches.Phase != NetworkMatchPhase.Disposed) _matches.TryEnd(); }
            }
        }

        private void ThrowIfUnavailable()
        {
            if (_disposed || _app == null || _session == null)
                throw new InvalidOperationException("Initialize the network Scene first.");
        }
    }
}
