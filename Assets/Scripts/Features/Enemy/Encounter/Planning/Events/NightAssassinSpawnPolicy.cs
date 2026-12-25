using System;
using System.IO;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;

namespace TeamHJD.Game.Enemies.Encounter
{
    internal sealed class NightAssassinSpawnPolicy : IEncounterEventPolicy, IEncounterEventLifecycle, IEncounterEventState
    {
        internal const string Key = "night-assassin";
        private const string EnemyId = "BlackWolf";
        private const string PresetId = "AssassinSquad";
        private readonly Func<(double Delay, double Cooldown, double MinDistance, double MaxDistance)> _settings;
        private readonly Action _warn;
        private Guid _grid;
        private PlayerId _target;
        private PlayerMatchPresence _presence;
        private double? _warningStartedAt;
        private double? _cooldownStartedAt;
        private double _restoredCooldownEnds;
        private bool _wereAlive;

        public EncounterEventTrigger Trigger => EncounterEventTrigger.Tick;
        public double IntervalSeconds => 0.2;

        public NightAssassinSpawnPolicy(
            Func<(double Delay, double Cooldown, double MinDistance, double MaxDistance)> settings, Action warn)
        {
            _settings = settings;
            _warn = warn;
        }

        public EncounterEventData GetRequirements(EncounterEventContext context)
        {
            // 낮에도 마지막 늑대가 사라지는 순간을 추적한다.
            bool alive = context.Source.HasLivingEnemy(EnemyId);
            if (_wereAlive && !alive)
            {
                _cooldownStartedAt = context.Now;
                _restoredCooldownEnds = 0;
            }
            _wereAlive = alive;

            bool coolingDown = Remaining(context.Now) > 0;
            if (!coolingDown) _cooldownStartedAt = null;
            Guid grid = context.Region?.GridId ?? Guid.Empty;
            if (_grid != grid) CancelWarning();
            _grid = grid;
            if (grid == Guid.Empty || context.Environment?.TimeOfDayId.Value != "night" ||
                alive || coolingDown)
            {
                CancelWarning();
                return EncounterEventData.None;
            }
            return EncounterEventData.Players;
        }

        public EncounterEventSpawnPlan Plan(EncounterEventContext context)
        {
            if (_target.IsEmpty)
            {
                foreach (var (id, player) in context.Players)
                {
                    if (!player.IsInUncapturedCell) continue;
                    if (!_target.IsEmpty && string.CompareOrdinal(id.Value, _target.Value) >= 0) continue;
                    _target = id;
                    _presence = player.Presence;
                }
                if (_target.IsEmpty) return null;
            }

            // 같은 ID로 다시 생성된 캐릭터에게 이전 경고를 넘기지 않는다.
            if (!context.Players.TryGetValue(_target, out var target) ||
                !ReferenceEquals(target.Presence, _presence) || !target.IsInUncapturedCell)
            {
                CancelWarning();
                return null;
            }
            var settings = _settings();
            if (_warningStartedAt.HasValue && context.Now < _warningStartedAt.Value + settings.Delay) return null;

            EncounterSpawnOrigin FindOrigin(EncounterSpawnOrigin excluded) =>
                context.Source.FindOrigin(context, EnemyId, PresetId, target.Position,
                    settings.MinDistance, settings.MaxDistance, excluded);

            var origin = FindOrigin(null);
            if (origin == null)
            {
                CancelWarning();
                return null;
            }
            if (!_warningStartedAt.HasValue)
            {
                _warningStartedAt = context.Now;
                _warn();
                if (settings.Delay > 0) return null;
            }

            CancelWarning();
            return new EncounterEventSpawnPlan(new DefinitionId(PresetId), 1, origin,
                () => FindOrigin(origin), result => _wereAlive = result.HasSpawned || context.Source.HasLivingEnemy(EnemyId));
        }

        void IEncounterEventLifecycle.CancelPending() => CancelWarning();

        private void CancelWarning()
        {
            _target = default;
            _presence = null;
            _warningStartedAt = null;
        }

        string IEncounterEventState.StateId => Key;

        CheckpointSection IEncounterEventState.Capture(double now, IEncounterEventSource source, ICheckpointPayloadCodec codec)
            => codec.Write(Key, 1, CheckpointSectionKind.World, w => w.Write(CooldownRemaining(now, source)));

        Action<double, IEncounterEventSource> IEncounterEventState.PrepareRestore(
            CheckpointSection section, ICheckpointPayloadCodec codec)
        {
            double remaining = section == null ? 0 : codec.Read(section, 1, r => r.ReadDouble());
            if (!double.IsFinite(remaining) || remaining < 0)
                throw new InvalidDataException("Invalid night assassin spawn cooldown.");
            return (now, source) => Restore(now, remaining, source);
        }

        // 진행 중인 대기는 현재 설정, 복원한 대기는 저장된 잔여 시간을 따른다.
        private double Remaining(double now) => Math.Max(0, (_cooldownStartedAt.HasValue
            ? _cooldownStartedAt.Value + _settings().Cooldown : _restoredCooldownEnds) - now);

        internal double CooldownRemaining(double now, IEncounterEventSource source)
        {
            // 사망 직후 다음 검사 전에 저장해도 재발동 대기를 보존한다.
            if (_wereAlive && !source.HasLivingEnemy(EnemyId)) return _settings().Cooldown;
            return Remaining(now);
        }

        internal void Restore(double now, double remaining, IEncounterEventSource source)
        {
            CancelWarning();
            _cooldownStartedAt = null;
            _restoredCooldownEnds = now + remaining;
            _wereAlive = source.HasLivingEnemy(EnemyId);
        }
    }
}
