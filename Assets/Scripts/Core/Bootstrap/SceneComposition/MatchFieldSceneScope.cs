// 한 권위 Match의 참가자 위치 등록과 필드 Feature 시간 바인딩을 소유합니다.
// Scene 조립부의 생성·해제 순서만 담당하며 출입 규칙과 Feature 동작은 위임합니다.
using System;
using System.Threading;
using System.Collections.Generic;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    internal sealed class MatchFieldSceneScope : IDisposable
    {
        private readonly FieldSimulationSceneScope _features;
        private readonly List<ActorLease> _actors = new();
        private bool _disposed;
        private readonly IMatchTime _time;
        private readonly CancellationToken _gameplay;
        public MatchPresenceService Presence { get; }
        public MatchFieldSceneScope(MatchConfig config, MatchTimeService time, CancellationToken gameplay, Func<bool> authority,
            IEnumerable<IFieldSimulationConsumer> features, GameObject controlUnit,
            IReadOnlyDictionary<PlayerId, GameObject> actors)
        {
            _time = time.Clock; _gameplay = gameplay;
            Presence = new MatchPresenceService(config, authority, time.SetPaused);
            try
            {
                _features = new FieldSimulationSceneScope(features, controlUnit, time.FieldClock, gameplay);
                foreach (var actor in actors) RegisterActor(actor.Key, actor.Value);
            }
            catch (Exception error)
            {
                try { Dispose(); } catch (Exception cleanup) { throw new AggregateException(error, cleanup); }
                throw;
            }
        }
        public IDisposable RegisterActor(PlayerId playerId, GameObject actor)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(MatchFieldSceneScope));
            if (actor == null) throw new ArgumentNullException(nameof(actor));
            var component = actor.GetComponent<PlayerMatchPresence>() ?? actor.AddComponent<PlayerMatchPresence>();
            var registration = Presence.RegisterActor(playerId);
            try { component.Bind(registration, _time, _gameplay); }
            catch { registration.Dispose(); throw; }
            var lease = new ActorLease(this, component, registration, actor.GetComponent<IPlayerInteractionActor>() as MonoBehaviour);
            _actors.Add(lease);
            return lease;
        }

        // 연결 수명과 별개로 현재 등록된 실제 개체를 반환합니다. 같은 슬롯의 대체 개체도 여기에 등록됩니다.
        public IReadOnlyDictionary<PlayerId, GameObject> CaptureActors()
        {
            var actors = new Dictionary<PlayerId, GameObject>(_actors.Count);
            foreach (var lease in _actors) actors.Add(lease.Player, lease.Actor);
            return actors;
        }

        // 같은 PlayerId가 재등록될 수 있다. 씬 이동을 시작한 실제 개체와 현재 등록을 함께 확인한다.
        public bool MatchesArrival(IReadOnlyDictionary<PlayerId, GameObject> party, Scene destination)
        {
            if (_disposed || party == null || party.Count == 0 || party.Count != _actors.Count ||
                !destination.IsValid() || !destination.isLoaded) return false;
            foreach (var lease in _actors)
            {
                var actor = lease.Actor;
                if (actor == null || !party.TryGetValue(lease.Player, out var expected) ||
                    actor != expected || actor.scene != destination) return false;
            }
            return true;
        }

        /// <summary>같은 씬에 등록된 살아 있는 필드 참가자의 권위 위치를 읽습니다.</summary>
        public List<PlayerSpatialInput> CaptureLivingFieldPlayers(Scene scene)
        {
            var players = new List<PlayerSpatialInput>(_actors.Count);
            foreach (var actor in _actors)
                if (actor.TryCaptureFieldPlayer(scene, out var player)) players.Add(player);
            return players;
        }

        public void Dispose()
        {
            if (_disposed) return; _disposed = true;
            Presence.Dispose();
            var errors = new List<Exception>();
            foreach (var actor in new List<ActorLease>(_actors)) try { actor.Dispose(); } catch (Exception e) { errors.Add(e); }
            try { _features?.Dispose(); } catch (Exception e) { errors.Add(e); }
            _actors.Clear();
            if (errors.Count > 0) throw new AggregateException("Field bindings were released with errors.", errors);
        }
        private sealed class ActorLease : IDisposable
        {
            private PlayerMatchPresence _actor;
            private MatchFieldSceneScope _owner;
            private readonly MatchPresenceService.Registration _registration;
            private readonly MonoBehaviour _interaction;

            public PlayerId Player => _registration.PlayerId;
            public GameObject Actor => _actor != null ? _actor.gameObject : null;

            public ActorLease(MatchFieldSceneScope owner, PlayerMatchPresence actor,
                MatchPresenceService.Registration registration, MonoBehaviour interaction)
            {
                _owner = owner;
                _actor = actor;
                _registration = registration;
                _interaction = interaction;
            }

            public bool TryCaptureFieldPlayer(Scene scene, out PlayerSpatialInput player)
            {
                player = null;
                if (_actor == null || !_actor.isActiveAndEnabled || _actor.gameObject.scene != scene ||
                    !_actor.CanReport || _actor.Location != MatchPlayerLocation.Field ||
                    _interaction == null || !_interaction.isActiveAndEnabled ||
                    !((IPlayerInteractionActor)_interaction).TryCaptureInteraction(out var state) || !state.IsAlive) return false;
                player = new PlayerSpatialInput(new TeamHJD.Game.Domain.EntityId(_registration.PlayerId.Value), state.Position);
                return true;
            }

            public void Dispose()
            {
                var actor = _actor; _actor = null; var owner = _owner; _owner = null;
                owner?._actors.Remove(this); if (actor != null) actor.Unbind(_registration);
            }
        }
    }
}
