using System;
using System.Collections.Generic;
using System.Linq;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.FieldTurrets.Contracts;
using TeamHJD.Game.Infrastructure;
using TeamHJD.Game.Presentation.Scene;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    /// <summary>협동 출격에서 Host 원격 actor와 해당 Client의 로컬 표시를 같은 Match 수명으로 연결합니다.</summary>
    internal sealed class NetworkFieldPlayerScope : IDisposable
    {
        private const double SendInterval = 1d / 30;
        private const double InputTimeout = .3;
        private readonly NetworkMatchCoordinator _matches;
        private readonly NetworkMatchDescriptor _descriptor;
        private Scene _fieldScene;
        private readonly NgoFieldPlayerTransport _transport;
        private readonly Dictionary<ulong, RemotePlayer> _remotePlayers = new();
        private MatchPlayerActorScope _authorityActors;
        private GameObject _localActor;
        private PlayerMatchPresence _localPresence;
        private IFieldPlayerNetworkBinding _localReplica;
        private double _nextSendAt;
        private uint _sequence;
        private uint _localDashSequence;
        private uint _receivedState;
        private uint _actionSequence;
        private IFieldCombatBinding _localCombat;
        private readonly MatchRecovery _recovery;
        private readonly GuestRescueInput _guestRescue;
        private IDamageableTarget _hostHealth;
        private readonly MatchParticipantBinding _host;
        private double _lastStateAt;
        private FieldPartnerState? _partner;
        private FieldActorPose _partnerPose;
        private ushort _rescueTenths;
        public double? SharedRescueSeconds => !IsCurrent || !HasLocalFieldActor ? null :
            _recovery?.Ledger.RescueSeconds ?? (_receivedState > 0 && Time.unscaledTimeAsDouble - _lastStateAt < 1
                ? _rescueTenths / 10d : (double?)null);
        public FieldPartnerState? Partner => IsCurrent && HasLocalFieldActor &&
            Time.unscaledTimeAsDouble - _lastStateAt < 1 ? _partner : null;
        private bool _disposed;

        // 팀원이 두 창의 로그를 대조할 때만 사용합니다. 계정 정보나 네트워크 주소는 기록하지 않습니다.
#if DEVELOPMENT_BUILD
        private readonly bool _traceCombat = Array.IndexOf(Environment.GetCommandLineArgs(), "--core-combat-trace") >= 0;
#endif
        [System.Diagnostics.Conditional("DEVELOPMENT_BUILD")]
        private void TraceCombat(string step, PlayerId actor, FieldCombatAction action = default)
        {
#if DEVELOPMENT_BUILD
            if (!_traceCombat) return;
            string prefix = $"CORE_COMBAT match={_descriptor.Config.MatchId.Value} actor={actor.Value} step={step}";
            Debug.Log(action.Kind == 0 ? prefix : prefix + FormattableString.Invariant(
                $" kind={action.Kind} slot={action.Slot} x={action.TargetX:R} y={action.TargetY:R}"));
#endif
        }

        private sealed class RemotePlayer
        {
            public GameObject Actor;
            public PlayerMatchPresence Presence;
            public IFieldPlayerNetworkBinding Input;
            public IDamageableTarget Health;
            public PlayerId Id;
            public IFieldCombatBinding Combat;
            public IDisposable Registration;
            public uint InputSequence;
            public uint ViewSequence;
            public double ViewExpiresAt;
            public Vector2 CameraOffset;
            public float Aspect;
            public uint DashSequence;
            private double? _movementExpiresAt;
            private double? _combatExpiresAt;
            public bool HasInput => _movementExpiresAt.HasValue || _combatExpiresAt.HasValue;

            public void ReceiveMovement(double now, Vector2 direction, bool dashPressed)
            {
                _movementExpiresAt = now + InputTimeout;
                // 정지 중에도 이동 패킷은 주기적으로 도착합니다. 버튼을 계속 누른 연사·차징도 유지합니다.
                if (_combatExpiresAt.HasValue) _combatExpiresAt = _movementExpiresAt;
                Input.ApplyRemoteMovement(direction, dashPressed);
            }

            public void ReceiveAction(double now, FieldCombatAction action)
            {
                // 전투 요청에는 이동 방향이 없으므로 마지막 방향의 유효 시간은 연장하지 않습니다.
                _combatExpiresAt = now + InputTimeout;
                Combat.QueueRemoteRequest(action);
            }

            public void ExpireInput(double now, bool canAccept)
            {
                if (_movementExpiresAt.HasValue && (!canAccept || now >= _movementExpiresAt.Value))
                {
                    _movementExpiresAt = null;
                    if (Actor != null) Input.ApplyRemoteMovement(Vector2.zero, false);
                }
                if (_combatExpiresAt.HasValue && (!canAccept || now >= _combatExpiresAt.Value))
                {
                    _combatExpiresAt = null;
                    if (Actor != null) Combat.CancelRemoteActions();
                }
            }

            public void StopInput() => ExpireInput(0, canAccept: false);
        }

        // Host가 이동을 요청한 뒤 양쪽 배치가 끝날 때까지는 어느 씬의 위치도 보내지 않는다.
        internal uint PauseCombatSceneTransfer()
        {
            _fieldScene = default;
            return _sequence;
        }

        internal void SetCombatScene(Scene scene, uint lastPreviousState)
        {
            // 위치 패킷은 이동 요청과 다른 채널을 쓴다. 늦게 도착한 이전 씬 좌표로 복귀 위치를 덮지 않는다.
            if (_localReplica != null)
                _receivedState = Math.Max(_receivedState, lastPreviousState);
            _fieldScene = scene;
            ClearPartner();
        }

        public NetworkFieldPlayerScope(NetworkManager manager, InitialStageCompositionRoot scene, InitialStageNetworkBinding binding)
        {
            _matches = binding.Matches;
            _descriptor = _matches.Descriptor;
            _fieldScene = scene.gameObject.scene;
            foreach (var participant in _descriptor.Participants)
                if (participant.IsHost) _host = participant;
            _transport = new NgoFieldPlayerTransport(manager, _descriptor.DescriptorId, _host.PlayerId);
            try
            {
                if (manager.IsServer)
                {
                    _recovery = scene.Recovery;
                    _localActor = scene.LocalPlayerActors[_host.PlayerId];
                    _hostHealth = _localActor.GetComponent<IDamageableTarget>();
                    _localCombat = _localActor.GetComponent<IFieldCombatBinding>();
                    TraceCombat(_localCombat == null ? "host-missing" : "host-bound", _host.PlayerId);
                    if (_localCombat != null) _localCombat.Performed += ConfirmHostAction;
                    _authorityActors = scene.SpawnRemoteAuthorityPlayers(_descriptor, manager.LocalClientId);
                    foreach (var peer in _descriptor.Participants)
                    {
                        if (peer.ConnectionId == manager.LocalClientId) continue;
                        var actor = _authorityActors.Actors[peer.PlayerId];
                        binding.ApplyGuestSkills(peer.ConnectionId, actor);
                        var input = actor.GetComponent<IFieldPlayerNetworkBinding>();
                        var health = actor.GetComponent<IDamageableTarget>();
                        if (input == null || health == null)
                            throw new InvalidOperationException("The field Player prefab must provide movement and health on the Host.");
                        input.BindRemoteAuthority();
                        var registration = binding.RegisterAuthorityPlayerActor(_descriptor.Config.MatchId, peer.PlayerId, actor);
                        var remote = new RemotePlayer
                        {
                            Id = peer.PlayerId, Combat = actor.GetComponent<IFieldCombatBinding>(),
                            Presence = actor.GetComponent<PlayerMatchPresence>(),
                            Actor = actor, Input = input, Health = health, Registration = registration
                        };
                        _remotePlayers.Add(peer.ConnectionId, remote);
                        TraceCombat(remote.Combat == null ? "remote-missing" : "remote-bound", peer.PlayerId);
                        remote.Presence.LeftField += OnGuestLeftField;
                        if (remote.Combat != null) remote.Combat.Performed += ConfirmGuestAction;
                    }
                    _transport.ViewReceived += ReceiveView;
                    _transport.InputReceived += ReceiveInput;
                    _transport.RequestReceived += ReceiveAction;
                    _transport.AimReceived += ReceiveAim;
                }
                else
                {
                    if (!_matches.TryResolveParticipant(manager.LocalClientId, out var player) ||
                        !scene.LocalPlayerActors.TryGetValue(player, out var actor))
                        throw new InvalidOperationException("The current Match has no local replica for this Client.");
                    _localActor = actor;
                    binding.ApplyGuestSkills(manager.LocalClientId, actor);
                    _localReplica = actor.GetComponent<IFieldPlayerNetworkBinding>() ??
                        throw new InvalidOperationException("The field Player prefab must accept Host position and health.");
                    _localReplica.BindLocalReplica();
                    _guestRescue = new GuestRescueInput(player, _host.PlayerId, actor);
                    _localCombat = actor.GetComponent<IFieldCombatBinding>();
                    TraceCombat(_localCombat == null ? "guest-missing" : "guest-bound", player);
                    if (_localCombat != null) _localCombat.Requested += RequestAction;
                    _transport.ConfirmationReceived += ReceiveConfirmation;
                    _transport.StateReceived += ReceiveState;
                    _transport.CombatStatusReceived += ReceiveCombatStatus;
                }
                // Client의 시계가 나중에 도착하면 MatchFieldReplicaScope가 같은 컴포넌트에 바인딩합니다.
                _localPresence = _localActor.GetComponent<PlayerMatchPresence>() ?? _localActor.AddComponent<PlayerMatchPresence>();
                _localPresence.LeftField += ClearPartner;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private bool IsCurrent => !_disposed && _matches.IsGameplayRunning &&
            ReferenceEquals(_matches.Descriptor, _descriptor) && _matches.ConnectedParticipantCount > 1;

        /// <summary>2인 전장의 마지막 원격 입력을 닫고, 같은 PlayerId의 등록을 새 Ally에게 넘깁니다.</summary>
        internal FieldAllyHandoff HandOffGuest(InitialStageCompositionRoot scene, InitialStageNetworkBinding binding)
        {
            var guest = _remotePlayers.Values.Single();
            var previous = guest.Actor;
            guest.StopInput();
            var playerId = previous.GetComponent<PlayerActorIdentity>().PlayerId;
            var handoff = new FieldAllyHandoff(previous, _descriptor, scene, _matches.AuthorityConnectionId);
            try
            {
                // 위치·구조·명령·저장에는 같은 PlayerId를 두 번 등록할 수 없습니다.
                guest.Registration.Dispose();
                var ally = handoff.Register(binding, playerId, scene, previous);
                scene.HandOffBossSlot(playerId, previous, ally, handoff.Activate);
                previous.SetActive(false);
                return handoff;
            }
            catch (Exception failure)
            {
                // 새 Ally 정리 중 오류가 나더라도 기존 Guest의 권위 등록을 복구합니다.
                var errors = new List<Exception> { failure };
                try { handoff.Dispose(); }
                catch (Exception cleanup) { errors.Add(cleanup); }
                try { guest.Registration = binding.RegisterAuthorityPlayerActor(_descriptor.Config.MatchId, playerId, previous); }
                catch (Exception rollback) { errors.Add(rollback); }
                if (errors.Count > 1) throw new AggregateException("Guest handoff rollback failed.", errors);
                throw;
            }
        }

        private void ReceiveInput(ulong connection, uint sequence, Vector2 direction, uint dashSequence, bool rescueHeld)
        {
            if (!IsCurrent || !_remotePlayers.TryGetValue(connection, out var player) ||
                player.Actor == null || player.Actor.scene != _fieldScene || sequence <= player.InputSequence) return;
            player.InputSequence = sequence;
            bool dashPressed = dashSequence > player.DashSequence;
            if (dashPressed) player.DashSequence = dashSequence;
            // 이탈 직전 입력이 늦게 도착할 수 있습니다. 순번만 소비해 복귀 후 대시가 재생되지 않게 합니다.
            bool accepts = CanAcceptInput(player);
            // 송신자에 귀속된 개체로만 요청한다. 해제는 이동 불가·사망 중에도 즉시 전달한다.
            _recovery?.SetRescueHeld(player.Id, _host.PlayerId, rescueHeld && accepts && HasLocalFieldActor);
            if (!accepts) return;
            player.ReceiveMovement(Time.unscaledTimeAsDouble, direction, dashPressed);
        }

        // 우주선 임시 방문은 Scene 소속을 그대로 두고 위치만 변경할 수 있습니다.
        private bool HasLocalFieldActor => InField(_localPresence);
        private bool InField(PlayerMatchPresence presence) => presence != null && presence.isActiveAndEnabled &&
            presence.Location == MatchPlayerLocation.Field && presence.gameObject.scene == _fieldScene;

        private void ClearPartner()
        {
            _partner = null;
            _partnerPose = default;
            if (_localReplica != null) _localCombat?.ShowPartner(null, default);
            _guestRescue?.Receive(0);
            if (_recovery != null)
                foreach (var remote in _remotePlayers.Values)
                    _recovery.SetRescueHeld(remote.Id, default, false);
        }

        private void ReceiveAim(ulong sender, Vector2 aim)
        {
            if (IsCurrent && _remotePlayers.TryGetValue(sender, out var player) &&
                player.Actor != null && CanAcceptInput(player)) player.Combat?.ApplyRemoteAim(aim.x, aim.y);
        }

        private void ReceiveCombatStatus(FieldCombatStatus status, FieldActorPose pose)
        {
            if (!IsCurrent || !HasLocalFieldActor) return;
            _partnerPose = pose;
            _localCombat?.ApplyCombatStatus(status);
        }

        private bool CanAcceptInput(RemotePlayer player) =>
            InField(player.Presence) && player.Presence.CanSimulateField && player.Health.CurrentHealth > 0;

        private void OnGuestLeftField()
        {
            ClearPartner();
            foreach (var player in _remotePlayers.Values)
                if (!InField(player.Presence)) player.StopInput();
        }

        private void RequestAction(FieldCombatAction action)
        {
            if (!IsCurrent || !HasLocalFieldActor) return;
            bool sent = _transport.SendRequest(++_actionSequence, action);
#if DEVELOPMENT_BUILD
            if (_traceCombat && _localActor.TryGetComponent<PlayerActorIdentity>(out var identity))
                TraceCombat(sent ? "request" : "send-rejected", identity.PlayerId, action);
#endif
        }

        private void ReceiveAction(ulong sender, FieldCombatAction action)
        {
            if (!IsCurrent || !_remotePlayers.TryGetValue(sender, out var player)) return;
            // 같은 키로 구조와 장치 조작이 겹치면 호스트가 확인한 구조 대상을 우선합니다.
            bool usesInteractionKey = action.Kind is FieldCombatKind.RecoverDevice or FieldCombatKind.TravelPortal;
            if (player.Combat == null || player.Actor == null || !player.Actor.activeInHierarchy ||
                player.Actor.scene != _fieldScene || !CanAcceptInput(player) ||
                (usesInteractionKey && _recovery?.TryFindTarget(player.Id, out _) == true))
            {
                TraceCombat("input-blocked", player.Id, action);
                return;
            }
            TraceCombat("queue", player.Id, action);
            // 발사 가능 여부와 탄약·쿨다운 검사는 해당 캐릭터가 담당합니다. 수신만으로 성공을 전파하지 않습니다.
            player.ReceiveAction(Time.unscaledTimeAsDouble, action);
        }

        private void ConfirmHostAction(FieldCombatAction action) => ConfirmAction(true, action);
        private void ConfirmGuestAction(FieldCombatAction action) => ConfirmAction(false, action);

        private void ConfirmAction(bool host, FieldCombatAction action)
        {
            if (!IsCurrent) return;
            foreach (var peer in _remotePlayers)
            {
                bool sent = _transport.SendConfirmation(peer.Key, host ? _host.ConnectionId : peer.Key, ++_actionSequence, action);
                TraceCombat(sent ? "performed" : "confirm-rejected", host ? _host.PlayerId : peer.Value.Id, action);
            }
        }

        private void ReceiveConfirmation(ulong actor, FieldCombatAction action)
        {
            if (!IsCurrent || !HasLocalFieldActor || _localCombat == null || !_matches.TryResolveParticipant(actor, out var id)) return;
            _localCombat.PresentConfirmed(id, action);
            TraceCombat("present", id, action);
        }

        private void ReceiveState(uint sequence, Vector2 position, int health, int maximumHealth,
            float speedMultiplier, bool rooted, FieldPartnerState? partner, byte rescue, ushort rescueTenths)
        {
            if (!IsCurrent || sequence <= _receivedState) return;
            _receivedState = sequence;
            if (!HasLocalFieldActor)
            {
                _partner = null;
                return;
            }
            _rescueTenths = rescueTenths;
            _guestRescue.Receive(partner.HasValue && health > 0 ? rescue : (byte)0);
            _partner = partner;
            _lastStateAt = Time.unscaledTimeAsDouble;
            _localReplica.ApplyAuthorityState(position, health, maximumHealth, speedMultiplier, rooted);
        }

        private FieldPartnerState? Observe(PlayerId id, GameObject actor, IDamageableTarget health)
        {
            if (actor == null || actor.scene != _fieldScene || !actor.activeInHierarchy || health == null ||
                health.MaxHealth <= 0) return null;
            var p = actor.transform.position;
            if (!float.IsFinite(p.x) || !float.IsFinite(p.y)) return null;
            return new FieldPartnerState(id, new BattlefieldPoint(p.x, p.y), health.CurrentHealth, health.MaxHealth);
        }

        public void Pump()
        {
            bool running = IsCurrent;
            bool localInField = running && HasLocalFieldActor;
            if (!localInField) ClearPartner();
            else if (_localReplica != null) _localCombat?.ShowPartner(Partner, _partnerPose);
            if (!running)
            {
                foreach (var remote in _remotePlayers.Values) remote.StopInput();
                return;
            }
            double now = Time.unscaledTimeAsDouble;
            bool send = now >= _nextSendAt;
            if (send) _nextSendAt = now + SendInterval;

            if (_localReplica != null)
            {
                if (!localInField) return;
                Vector2 movement = Vector2.ClampMagnitude(_localReplica.ReadLocalMovement(out bool dashPressed), 1f);
                if (dashPressed) _localDashSequence++;
                if (send)
                {
                    _transport.SendInput(++_sequence, movement, _localDashSequence, _guestRescue.Held);
                    if (_localCombat != null)
                    {
                        var aim = _localCombat.CapturePose();
                        _transport.SendAim(_sequence, new Vector2(aim.AimX, aim.AimY));
                    }
                    // 최대 초당 10회. 화면 갱신 주기가 이동 전송을 늘리지 않습니다.
                    if (_sequence % 3 == 1 && InitialStageCompositionRoot.TryReadFieldCamera(
                        CameraManager.Current, _localActor.transform, out var offset, out float aspect))
                        _transport.SendView(_sequence, offset, aspect);
                }
                return;
            }

            foreach (var peer in _remotePlayers)
            {
                var player = peer.Value;
                // Host가 우주선에 있어도 전장에 남은 Guest의 입력과 상태 전송은 계속합니다.
                _partner = localInField && InField(player.Presence) ? Observe(player.Id, player.Actor, player.Health) : null;
                _lastStateAt = now;
                if (player.Actor == null)
                {
                    ReleaseRemote(player);
                    continue;
                }
                if (player.HasInput) player.ExpireInput(now, CanAcceptInput(player));
                if (!InField(player.Presence)) continue;
                if (send)
                {
                    _transport.SendState(peer.Key, ++_sequence, player.Actor.transform.position,
                        player.Health.CurrentHealth, player.Health.MaxHealth,
                        player.Input.FieldSpeedMultiplier, player.Input.IsFieldMovementRooted,
                        localInField ? Observe(_host.PlayerId, _localActor, _hostHealth) : null,
                        localInField ? GuestRescueInput.Encode(_recovery, player.Id, _host.PlayerId) : (byte)0,
                        (ushort)Math.Ceiling((_recovery?.Ledger.RescueSeconds ?? 0) * 10));
                    if (player.Combat != null && _localCombat != null)
                        _transport.SendCombatStatus(peer.Key, _sequence, player.Combat.CaptureCombatStatus(),
                            localInField ? _localCombat.CapturePose() : new FieldActorPose(0, -1, 2, 1, false));
                }
            }
        }

        private bool CanReportView(RemotePlayer player) =>
            player.Actor != null && player.Actor.scene == _fieldScene && player.Actor.activeInHierarchy &&
            player.Health.CurrentHealth > 0 && player.Actor.TryGetComponent<PlayerMatchPresence>(out var presence) &&
            presence.isActiveAndEnabled && presence.MatchId == _descriptor.Config.MatchId &&
            presence.CanReport && presence.Location == TeamHJD.Game.Domain.MatchPlayerLocation.Field;

        private void ReceiveView(ulong connection, uint sequence, Vector2 offset, float aspect)
        {
            if (!IsCurrent || !_remotePlayers.TryGetValue(connection, out var player) || sequence <= player.ViewSequence) return;
            player.ViewSequence = sequence;
            if (!CanReportView(player))
            {
                player.ViewExpiresAt = 0;
                return;
            }
            player.CameraOffset = offset;
            player.Aspect = aspect;
            player.ViewExpiresAt = Time.unscaledTimeAsDouble + .5;
        }

        internal void AppendGuestViews(List<Rect> views, float halfHeight)
        {
            if (!IsCurrent) return;
            foreach (var player in _remotePlayers.Values)
            {
                if (player.ViewExpiresAt <= Time.unscaledTimeAsDouble) continue;
                if (!CanReportView(player))
                {
                    player.ViewExpiresAt = 0;
                    continue;
                }
                // 추적 지연은 플레이어가 화면 안에 머무는 범위에서만 허용합니다.
                var offset = player.CameraOffset;
                if (Mathf.Abs(offset.y) > halfHeight || Mathf.Abs(offset.x) > halfHeight * player.Aspect) continue;
                views.Add(InitialStageCompositionRoot.FieldRect((Vector2)player.Actor.transform.position + offset,
                    halfHeight, player.Aspect));
            }
        }

        internal bool TryGetAuthorityActor(ulong connection, out GameObject actor)
        {
            actor = null;
            if (!IsCurrent || !_remotePlayers.TryGetValue(connection, out var player) || player.Actor == null) return false;
            actor = player.Actor;
            return true;
        }

        private void ReleaseRemote(RemotePlayer player)
        {
            var registration = player.Registration;
            if (registration == null) return;
            player.Registration = null;
            // 네이티브 actor가 먼저 사라져도 관리 이벤트 구독은 한 번만 정리합니다.
            if (!ReferenceEquals(player.Presence, null)) player.Presence.LeftField -= OnGuestLeftField;
            if (player.Combat != null) player.Combat.Performed -= ConfirmGuestAction;
            if (player.Actor != null) player.Combat?.UnbindFieldCombat();
            ClearPartner();
            registration.Dispose();
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            if (_localPresence != null) _localPresence.LeftField -= ClearPartner;
            if (_localCombat != null)
            {
                if (_localReplica == null) _localCombat.Performed -= ConfirmHostAction;
                else _localCombat.Requested -= RequestAction;
                if (_localActor != null) _localCombat.UnbindFieldCombat();
            }
            _guestRescue?.Dispose();
            _transport.Dispose();
            try
            {
                foreach (var player in _remotePlayers.Values) ReleaseRemote(player);
            }
            finally
            {
                _remotePlayers.Clear();
                _authorityActors?.Dispose();
                _localActor = null;
                _localReplica = null;
            }
        }
    }
}
