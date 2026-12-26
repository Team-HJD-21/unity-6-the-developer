using System;
using System.Collections.Generic;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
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
        private const double MovementTimeout = .3;
        private readonly NetworkMatchCoordinator _matches;
        private readonly NetworkMatchDescriptor _descriptor;
        private readonly Scene _fieldScene;
        private readonly NgoFieldPlayerTransport _transport;
        private readonly Dictionary<ulong, RemotePlayer> _remotePlayers = new();
        private MatchPlayerActorScope _authorityActors;
        private GameObject _localActor;
        private IFieldPlayerNetworkBinding _localReplica;
        private double _nextSendAt;
        private uint _sequence;
        private uint _localDashSequence;
        private uint _receivedState;
        private bool _disposed;

        private sealed class RemotePlayer
        {
            public GameObject Actor;
            public IFieldPlayerNetworkBinding Input;
            public IDamageableTarget Health;
            public IDisposable Registration;
            public uint InputSequence;
            public uint ViewSequence;
            public double ViewExpiresAt;
            public Vector2 CameraOffset;
            public float Aspect;
            public uint DashSequence;
            public double LastInputAt;
            public bool IsReceivingInput;
        }

        public NetworkFieldPlayerScope(NetworkManager manager, InitialStageCompositionRoot scene, InitialStageNetworkBinding binding)
        {
            _matches = binding.Matches;
            _descriptor = _matches.Descriptor;
            _fieldScene = scene.gameObject.scene;
            _transport = new NgoFieldPlayerTransport(manager, _descriptor.DescriptorId);
            try
            {
                if (manager.IsServer)
                {
                    _authorityActors = scene.SpawnRemoteAuthorityPlayers(_descriptor, manager.LocalClientId);
                    foreach (var peer in _descriptor.Participants)
                    {
                        if (peer.ConnectionId == manager.LocalClientId) continue;
                        var actor = _authorityActors.Actors[peer.PlayerId];
                        var input = actor.GetComponent<IFieldPlayerNetworkBinding>();
                        var health = actor.GetComponent<IDamageableTarget>();
                        if (input == null || health == null)
                            throw new InvalidOperationException("The field Player prefab must provide movement and health on the Host.");
                        input.BindRemoteAuthority();
                        var registration = binding.RegisterAuthorityPlayerActor(_descriptor.Config.MatchId, peer.PlayerId, actor);
                        _remotePlayers.Add(peer.ConnectionId, new RemotePlayer
                        {
                            Actor = actor, Input = input, Health = health, Registration = registration
                        });
                    }
                    _transport.ViewReceived += ReceiveView;
                    _transport.InputReceived += ReceiveInput;
                }
                else
                {
                    if (!_matches.TryResolveParticipant(manager.LocalClientId, out var player) ||
                        !scene.LocalPlayerActors.TryGetValue(player, out var actor))
                        throw new InvalidOperationException("The current Match has no local replica for this Client.");
                    _localActor = actor;
                    _localReplica = actor.GetComponent<IFieldPlayerNetworkBinding>() ??
                        throw new InvalidOperationException("The field Player prefab must accept Host position and health.");
                    _localReplica.BindLocalReplica();
                    _transport.StateReceived += ReceiveState;
                }
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        private bool IsCurrent => !_disposed && _matches.IsGameplayRunning &&
            ReferenceEquals(_matches.Descriptor, _descriptor);

        private void ReceiveInput(ulong connection, uint sequence, Vector2 direction, uint dashSequence)
        {
            if (!IsCurrent || !_remotePlayers.TryGetValue(connection, out var player) ||
                player.Actor == null || player.Actor.scene != _fieldScene || sequence <= player.InputSequence) return;
            player.InputSequence = sequence;
            player.LastInputAt = Time.unscaledTimeAsDouble;
            player.IsReceivingInput = true;
            bool dashPressed = dashSequence > player.DashSequence;
            if (dashPressed) player.DashSequence = dashSequence;
            player.Input.ApplyRemoteMovement(direction, dashPressed);
        }

        private bool HasLocalFieldActor => _localActor != null && _localActor.activeInHierarchy && _localActor.scene == _fieldScene;

        private void ReceiveState(uint sequence, Vector2 position, int health, int maximumHealth)
        {
            if (!IsCurrent || sequence <= _receivedState || !HasLocalFieldActor) return;
            _receivedState = sequence;
            _localReplica.ApplyAuthorityState(position, health, maximumHealth);
        }

        public void Pump()
        {
            if (!IsCurrent) return;
            double now = Time.unscaledTimeAsDouble;
            bool send = now >= _nextSendAt;
            if (send) _nextSendAt = now + SendInterval;

            if (_localReplica != null)
            {
                if (!HasLocalFieldActor) return;
                Vector2 movement = Vector2.ClampMagnitude(_localReplica.ReadLocalMovement(out bool dashPressed), 1f);
                if (dashPressed) _localDashSequence++;
                if (send)
                {
                    _transport.SendInput(++_sequence, movement, _localDashSequence);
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
                if (player.Actor == null)
                {
                    var registration = player.Registration;
                    player.Registration = null;
                    registration?.Dispose();
                    continue;
                }
                if (player.Actor.scene != _fieldScene) continue;
                if (player.IsReceivingInput && now - player.LastInputAt >= MovementTimeout)
                {
                    player.IsReceivingInput = false;
                    player.Input.ApplyRemoteMovement(Vector2.zero, false);
                }
                if (send)
                    _transport.SendState(peer.Key, ++_sequence, player.Actor.transform.position,
                        player.Health.CurrentHealth, player.Health.MaxHealth);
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
            if (!_remotePlayers.TryGetValue(connection, out var player) || player.Actor == null) return false;
            actor = player.Actor;
            return true;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _transport.Dispose();
            try
            {
                foreach (var player in _remotePlayers.Values)
                    player.Registration?.Dispose();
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
