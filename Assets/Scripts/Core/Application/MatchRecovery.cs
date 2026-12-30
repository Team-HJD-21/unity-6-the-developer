// MatchCoordinator가 소유하는 Host 구조/전멸 관찰자입니다. HP 원본과 Scene 전환은 소유하지 않습니다.
// 실제 위치·생존·입력 자격을 재검증하고 공용 게임 시간으로 구조 유지와 팀 대기를 잽니다.
// 실패는 한 번만 알리며 실제 복귀와 기술 실패 재시도는 Scene/App 조율부가 수행합니다.
using System;
using System.Collections.Generic;
using System.Linq;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
namespace TeamHJD.Game.Application
{
    public sealed class MatchRecovery : IPlayerRescueService, IDisposable
    {
        private readonly MissionRecoveryLedger _ledger;
        private readonly IMatchClock _clock;
        private readonly Func<bool> _available;
        private readonly HashSet<PlayerId> _roster;
        private readonly Dictionary<PlayerId, IPlayerRescueActor> _actors = new();
        private readonly Dictionary<PlayerId, Hold> _holds = new();
        private readonly double _holdSeconds, _healthRatio, _distanceSquared, _inputExpirySeconds;
        private double _lastTime;
        private bool _waiting, _disposed, _failed;
        public event Action<Guid, bool, string> Failure;
        public event Action<PlayerId, PlayerId> Rescued;
        public string LastRescueFailure { get; private set; }
        public bool IsRecoveryPending => _failed;
        public bool IsAwaitingSafetyChoice => _failed && _ledger.PendingFailure == Guid.Empty && !_ledger.IsEnded;
        public string FailureReason { get; private set; }
        public Guid FailureId { get; private set; }
        public int RemainingSafetyUses => Math.Max(0, MissionRecoveryLedger.MaximumSafetyUses - _ledger.SafetyUses);
        public bool IsReady => !_disposed && !_failed && _available() && !_ledger.IsEnded && _actors.Count == _roster.Count;
        /// <summary>안전장치 후보 저장은 모든 실제 참가자의 생존이 확인된 시점만 허용합니다.</summary>
        public bool CanCaptureWorld => IsReady && _roster.All(id => Read(id, out var actor) && actor.IsAlive);
        public int RegisteredPlayers => _actors.Count;
        public int RequiredPlayers => _roster.Count;
        public MissionRecoveryLedger Ledger => _ledger;

        public MatchRecovery(MissionRecoveryLedger ledger, IMatchClock clock, Func<bool> available,
            IEnumerable<PlayerId> roster, MissionRecoverySettings settings)
        {
            _ledger = ledger ?? throw new ArgumentNullException(nameof(ledger));
            _clock = clock ?? throw new ArgumentNullException(nameof(clock));
            _available = available ?? throw new ArgumentNullException(nameof(available));
            _roster = new HashSet<PlayerId>(roster ?? throw new ArgumentNullException(nameof(roster)));
            if (_roster.Count == 0 || _roster.Any(id => id.IsEmpty)) throw new ArgumentException("A valid participant roster is required.", nameof(roster));
            if (settings == null || !settings.IsValid) throw new ArgumentException("Invalid rescue settings.", nameof(settings));
            _holdSeconds = settings.holdSeconds; _healthRatio = settings.healthRatio;
            _distanceSquared = settings.distance * settings.distance; _inputExpirySeconds = settings.inputExpirySeconds;
            _lastTime = clock.ElapsedSeconds;
        }

        /// <summary>Host의 실제 actor 수명 등록입니다. 접속자가 제출한 좌표/HP 자료를 등록하지 않습니다.</summary>
        public void Register(PlayerId player, IPlayerRescueActor actor)
        {
            if (_disposed || !_roster.Contains(player) || actor == null || !_actors.TryAdd(player, actor))
                throw new InvalidOperationException("Register one actual authority actor per roster Player.");
        }
        public void Unregister(PlayerId player)
        {
            _actors.Remove(player);
            _holds.Remove(player);
            // 같은 ID의 대체 개체가 이전 대상에게 쌓인 구조 시간을 이어받지 않게 한다.
            foreach (var pair in _holds.ToArray())
                if (pair.Value.Target == player) _holds.Remove(pair.Key);
        }

        public bool TryFindTarget(PlayerId rescuer, out PlayerId target)
        {
            target = default;
            if (!IsReady || !Read(rescuer, out var source) || !source.IsAlive || !source.CanInteract) return false;
            double nearest = _distanceSquared;
            foreach (var pair in _actors)
            {
                if (pair.Key == rescuer || !Read(pair.Key, out var other) || other.IsAlive) continue;
                double distance = BattlefieldPoint.DistanceSquared(source.Position, other.Position);
                if (distance > nearest) continue;
                nearest = distance;
                target = pair.Key;
            }
            return !target.IsEmpty;
        }

        /// <summary>Host gateway가 검증한 참가자의 유지/해제를 전달합니다. 유지 패킷이 끊기면 자동 취소합니다.</summary>
        public bool SetRescueHeld(PlayerId rescuer, PlayerId target, bool held)
        {
            if (!held) { _holds.Remove(rescuer); return true; }
            if (!IsReady || !Eligible(rescuer, target)) { _holds.Remove(rescuer); return false; }
            double now = _clock.ElapsedSeconds;
            if (!_holds.TryGetValue(rescuer, out var hold) || hold.Target != target ||
                now < hold.LastInput || now - hold.LastInput > _inputExpirySeconds)
                _holds[rescuer] = hold = new Hold(target, now);
            hold.LastInput = now;
            return true;
        }
        public double HoldProgress(PlayerId rescuer) => _holds.TryGetValue(rescuer, out var hold)
            ? Math.Max(0, Math.Min(1, (_clock.ElapsedSeconds - hold.Started) / _holdSeconds)) : 0;

        /// <summary>소유자가 CU 패배를 먼저 평가한 뒤 호출합니다. 실제 Player source가 모두 준비되기 전에는 판정하지 않습니다.</summary>
        public void Pump()
        {
            if (_disposed) return;
            double now = _clock.ElapsedSeconds;
            double delta = Math.Max(0, now - _lastTime);
            if (now < _lastTime) _holds.Clear();
            _lastTime = now;
            if (!IsReady) { _holds.Clear(); _waiting = false; return; }
            var observed = new List<PlayerInteractionSnapshot>();
            foreach (var id in _roster)
            {
                if (!Read(id, out var state)) { _holds.Clear(); _waiting = false; return; }
                observed.Add(state);
            }
            int down = observed.Count(state => !state.IsAlive);
            if (down == observed.Count) { Fail("AllPlayersDown"); return; }
            if (down > 0 && _waiting) _ledger.SpendRescueTime(delta);
            else if (down == 0 && _waiting) _ledger.FlushChanges();
            _waiting = down > 0;
            if (_waiting && _ledger.RescueSeconds <= 0) { Fail("RescueBudgetExhausted"); return; }
            AdvanceHolds(now);
        }

        private void AdvanceHolds(double now)
        {
            foreach (var pair in _holds.ToArray())
            {
                var hold = pair.Value;
                if (now - hold.LastInput > _inputExpirySeconds || !Eligible(pair.Key, hold.Target))
                {
                    _holds.Remove(pair.Key);
                    continue;
                }
                if (now - hold.Started < _holdSeconds) continue;
                if (!_actors[hold.Target].TryRevive(_healthRatio))
                {
                    LastRescueFailure = "ActorRejectedRevive";
                    _holds.Remove(pair.Key);
                    continue;
                }
                LastRescueFailure = null;
                _holds.Remove(pair.Key);
                _ledger.FlushChanges();
                Rescued?.Invoke(pair.Key, hold.Target);
            }
        }
        private bool Read(PlayerId id, out PlayerInteractionSnapshot snapshot)
        {
            snapshot = default;
            return _actors.TryGetValue(id, out var actor) && actor.TryCaptureRescue(out snapshot);
        }
        private bool Eligible(PlayerId rescuer, PlayerId target) => rescuer != target &&
            Read(rescuer, out var source) && source.IsAlive && source.CanInteract &&
            Read(target, out var destination) && !destination.IsAlive &&
            BattlefieldPoint.DistanceSquared(source.Position, destination.Position) <= _distanceSquared;
        private void Fail(string reason)
        {
            if (_failed) return;
            _failed = true;
            _holds.Clear();
            FailureId = _ledger.PendingFailure != Guid.Empty ? _ledger.PendingFailure : Guid.NewGuid();
            FailureReason = reason;
            bool allowed = !_ledger.IsEnded && (_ledger.PendingFailure != Guid.Empty || RemainingSafetyUses > 0);
            Failure?.Invoke(FailureId, allowed, reason);
        }

        /// <summary>현재 Host의 명시 선택만 차감합니다. 같은 실패의 기술 재시도는 기존 기록을 유지합니다.</summary>
        public bool AcceptSafety()
        {
            if (_disposed || !_failed || !_available() || FailureId == Guid.Empty) return false;
            return _ledger.TryBeginFailure(FailureId);
        }

        /// <summary>새 Scene이 같은 실행의 미완료 복귀를 인수할 때만 호출합니다. 추가 차감/실패 이벤트는 없습니다.</summary>
        public void AdoptPendingRecovery(Guid failure)
        {
            if (_disposed || failure == Guid.Empty || _ledger.PendingFailure != failure)
                throw new InvalidOperationException("No matching pending recovery exists.");
            _failed = true;
            FailureId = failure;
            OnWorldRestored();
        }
        /// <summary>시간/actor 복원 뒤 옛 입력 채널만 버립니다. 구조 잔여와 안전장치는 변경하지 않습니다.</summary>
        public void OnWorldRestored()
        {
            _holds.Clear(); _waiting = false; _lastTime = _clock.ElapsedSeconds;
        }
        /// <summary>실제 월드 복귀 성공 뒤에만 호출합니다. 기술 실패에는 같은 차감을 유지합니다.</summary>
        public void CompleteRecovery(Guid failure)
        {
            if (_disposed || !_failed || !_available()) throw new InvalidOperationException("No current recovery is pending.");
            foreach (var player in _roster)
                if (!Read(player, out var actor) || !actor.IsAlive)
                    throw new InvalidOperationException("Every actual participant must be alive after recovery.");
            _ledger.CompleteRecovery(failure);
            _failed = false; _waiting = false; _lastTime = _clock.ElapsedSeconds;
            FailureId = Guid.Empty; FailureReason = null;
            _holds.Clear();
            // 월드 복원이나 개별 구조와 달리, 안전장치 사용이 확정된 참가자에게 한 번만 알립니다.
            foreach (var player in _roster)
                if (_actors[player] is ISafetyRecoveryParticipant participant)
                    participant.OnSafetyRecoveryCompleted();
        }
        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _holds.Clear(); _actors.Clear(); Failure = null; Rescued = null;
        }
        private sealed class Hold
        {
            public readonly PlayerId Target;
            public readonly double Started;
            public double LastInput;
            public Hold(PlayerId target, double now) { Target = target; Started = LastInput = now; }
        }
    }
}
