// Host는 밤에 미점유 셀의 생존 플레이어를 골라 출현 위치가 있으면 한 번 경고합니다.
// 기본 5필드초 동안 대상이 유효하면 위치를 다시 찾아 AssassinSquad 한 세트를 요청합니다.
// 마지막 늑대가 사라진 시점부터 재발동 대기 시간을 계산하므로 낮에도 생존 여부를 확인합니다.
using System;
using System.IO;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;

namespace TeamHJD.Game.Enemies.Encounter
{
    /// <summary>정규 Wave와 독립적으로 기습 대상을 추적하고 경고, 출현, 재발동 대기를 순서대로 처리합니다.</summary>
    internal sealed class NightAssassinSpawnPolicy : IEncounterEventPolicy, IEncounterEventLifecycle, IEncounterEventState
    {
        /// <summary>저장된 야간 기습 상태를 찾는 키입니다. 이전 버전의 대기 시간을 옮길 때도 사용합니다.</summary>
        internal const string Key = "night-assassin";
        /// <summary>현재 매치에서 생존 여부를 확인할 적의 Definition ID입니다.</summary>
        private const string EnemyId = "BlackWolf";
        /// <summary>기습 한 번에 요청할 늑대 편성의 카탈로그 ID입니다.</summary>
        private const string PresetId = "AssassinSquad";
        /// <summary>검사 시점의 유예 시간, 재발동 대기 시간과 출현 거리 설정을 읽습니다.</summary>
        private readonly Func<(double Delay, double Cooldown, double MinDistance, double MaxDistance)> _settings;
        /// <summary>유예를 시작할 때 연결된 플레이어에게 기습 경고음을 전달합니다.</summary>
        private readonly Action _warn;
        /// <summary>점유 격자가 교체되면 이전 격자에서 잡은 기습 예약을 취소하기 위한 ID입니다.</summary>
        private Guid _grid;
        /// <summary>기습을 일으킨 플레이어 ID입니다. 비어 있으면 예약된 대상이 없습니다.</summary>
        private PlayerId _target;
        /// <summary>예약 당시의 캐릭터 참조입니다. 같은 ID로 다시 생성된 캐릭터를 구분합니다.</summary>
        private PlayerMatchPresence _presence;
        /// <summary>경고음을 보낸 필드 시각입니다. 이 시각에 현재 유예 시간을 더해 출현 시점을 구합니다.</summary>
        private double? _warningStartedAt;
        /// <summary>마지막 늑대가 사라진 것을 확인한 필드 시각입니다.</summary>
        private double? _cooldownStartedAt;
        /// <summary>복원 후 기습을 다시 예고할 수 있는 필드 시각입니다. 복원 시각에 저장된 잔여 시간을 더해 구합니다.</summary>
        private double _restoredCooldownEnds;
        /// <summary>직전 검사 또는 기습 실행 직후에 살아 있는 늑대가 있었는지 나타냅니다.</summary>
        private bool _wereAlive;

        public EncounterEventTrigger Trigger => EncounterEventTrigger.Tick;
        /// <summary>필드 시간으로 0.2초마다 늑대 생존 여부와 기습 조건을 확인합니다. 필드가 멈추면 유예와 대기도 멈춥니다.</summary>
        public double IntervalSeconds => 0.2;

        public NightAssassinSpawnPolicy(
            Func<(double Delay, double Cooldown, double MinDistance, double MaxDistance)> settings, Action warn)
        {
            _settings = settings;
            _warn = warn;
        }

        /// <summary>늑대 생존 상태와 재발동 대기를 갱신하고 기존 기습 예약을 유지할 수 있는지 확인합니다.</summary>
        /// <param name="context">현재 필드 시각과 점유 격자, 낮밤 정보를 제공하는 검사 자료입니다.</param>
        /// <returns>유효한 격자에서 밤이고 생존 늑대와 남은 대기가 없으면 플레이어 위치를 요청합니다. 그 외에는 경고를 취소하고 이번 계획을 건너뜁니다.</returns>
        public EncounterEventData GetRequirements(EncounterEventContext context)
        {
            // 직전 검사에서 살아 있던 마지막 늑대가 사라졌을 때만 대기를 시작합니다.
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
            // 격자가 바뀌면 이전 경고를 취소합니다. 새 격자에서도 조건이 맞으면 같은 검사에서 다시 경고할 수 있습니다.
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

        /// <summary>
        /// 미점유 셀의 플레이어 한 명에게 기습을 예고하고 유예가 끝나면 현재 위치에서 출현 지점을 다시 찾습니다.
        /// 유예 중 점유 지역으로 돌아가거나 캐릭터가 바뀌면 이전 경고와 예약을 함께 취소합니다.
        /// </summary>
        /// <param name="context">이번 검사에서 수집한 필드 플레이어와 점유 상태입니다.</param>
        /// <returns>출현할 위치가 확정된 늑대 한 세트의 계획입니다. 대기 중이거나 조건이 맞지 않으면 <see langword="null"/>입니다.</returns>
        public EncounterEventSpawnPlan Plan(EncounterEventContext context)
        {
            if (_target.IsEmpty)
            {
                // 대상이 여러 명이면 씬 조회 순서에 관계없이 ID의 문자열 순서가 가장 앞선 한 명을 고정합니다.
                foreach (var (id, player) in context.Players)
                {
                    if (!player.IsInUncapturedCell) continue;
                    if (!_target.IsEmpty && string.CompareOrdinal(id.Value, _target.Value) >= 0) continue;
                    _target = id;
                    _presence = player.Presence;
                }
                if (_target.IsEmpty) return null;
            }

            // 사망하거나 필드를 떠난 플레이어는 이번 목록에서 빠집니다. 기존 경고를 다른 플레이어에게 넘기지 않습니다.
            if (!context.Players.TryGetValue(_target, out var target) ||
                !ReferenceEquals(target.Presence, _presence) || !target.IsInUncapturedCell)
            {
                CancelWarning();
                return null;
            }
            var settings = _settings();
            // 유예 중에는 매번 대상을 확인합니다. 경고 시각에 현재 유예 시간을 더한 시점부터 위치를 다시 찾습니다.
            if (_warningStartedAt.HasValue && context.Now < _warningStartedAt.Value + settings.Delay) return null;

            EncounterSpawnOrigin FindOrigin(EncounterSpawnOrigin excluded) =>
                context.Source.FindOrigin(context, EnemyId, PresetId, target.Position,
                    settings.MinDistance, settings.MaxDistance, excluded);

            // 예고할 때 위치를 예약하지 않습니다. 출현 직전에 후보가 모두 사라졌다면 다음 기회에 경고부터 다시 시작합니다.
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
                // 유예가 0초이면 경고를 보낸 검사에서 바로 출현을 요청합니다.
                if (settings.Delay > 0) return null;
            }

            CancelWarning();
            // 생성 직후 생존 사실을 기록해 다음 검사 전에 모두 사라져도 재발동 대기를 시작할 수 있게 합니다.
            return new EncounterEventSpawnPlan(new DefinitionId(PresetId), 1, origin,
                () => FindOrigin(origin), result => _wereAlive = result.HasSpawned || context.Source.HasLivingEnemy(EnemyId));
        }

        void IEncounterEventLifecycle.CancelPending() => CancelWarning();

        /// <summary>대상과 경고 시각만 비우고 늑대 생존 기록과 재발동 대기는 유지합니다.</summary>
        private void CancelWarning()
        {
            _target = default;
            _presence = null;
            _warningStartedAt = null;
        }

        string IEncounterEventState.StateId => Key;

        /// <summary>재발동까지 남은 초만 저장합니다. 예고 중인 대상과 경고 시각은 복원 후 새로 판단합니다.</summary>
        CheckpointSection IEncounterEventState.Capture(double now, IEncounterEventSource source, ICheckpointPayloadCodec codec)
            => codec.Write(Key, 1, CheckpointSectionKind.World, w => w.Write(CooldownRemaining(now, source)));

        /// <summary>이전 저장에 기습 상태가 없으면 대기를 0초로 준비하고 음수나 유한하지 않은 시간은 거절합니다.</summary>
        /// <returns>복원된 필드 시각을 기준으로 대기 종료 시각과 생존 기록을 다시 설정하는 함수입니다.</returns>
        Action<double, IEncounterEventSource> IEncounterEventState.PrepareRestore(
            CheckpointSection section, ICheckpointPayloadCodec codec)
        {
            double remaining = section == null ? 0 : codec.Read(section, 1, r => r.ReadDouble());
            if (!double.IsFinite(remaining) || remaining < 0)
                throw new InvalidDataException("Invalid night assassin spawn cooldown.");
            return (now, source) => Restore(now, remaining, source);
        }

        /// <summary>필드에서 시작한 대기는 현재 설정으로, 복원한 대기는 저장된 잔여 시간으로 계산합니다.</summary>
        /// <param name="now">현재 필드 시계의 경과 초입니다.</param>
        /// <returns>다음 기습을 예고할 수 있을 때까지 남은 필드 게임초입니다.</returns>
        private double Remaining(double now) => Math.Max(0, (_cooldownStartedAt.HasValue
            ? _cooldownStartedAt.Value + _settings().Cooldown : _restoredCooldownEnds) - now);

        /// <summary>체크포인트에 저장할 재발동 대기 시간을 구합니다.</summary>
        /// <param name="now">저장 시점의 필드 시계 경과 초입니다.</param>
        /// <param name="source">마지막 검사 이후 늑대가 사라졌는지 확인할 현재 매치의 관측 정보입니다.</param>
        /// <returns>마지막 늑대가 사라진 직후라면 전체 대기 시간, 그 외에는 남은 필드 게임초입니다.</returns>
        internal double CooldownRemaining(double now, IEncounterEventSource source)
        {
            if (_wereAlive && !source.HasLivingEnemy(EnemyId)) return _settings().Cooldown;
            return Remaining(now);
        }

        /// <summary>복원된 적을 기준으로 생존 추적을 시작합니다. 기습 대상은 다음 검사에서 다시 고릅니다.</summary>
        /// <param name="now">복원된 필드 시계의 경과 초입니다.</param>
        /// <param name="remaining">저장된 재발동 대기 시간입니다. 단위는 필드 게임초입니다.</param>
        /// <param name="source">복원된 매치에서 늑대 생존 여부를 확인할 때 사용합니다.</param>
        internal void Restore(double now, double remaining, IEncounterEventSource source)
        {
            CancelWarning();
            _cooldownStartedAt = null;
            _restoredCooldownEnds = now + remaining;
            _wereAlive = source.HasLivingEnemy(EnemyId);
        }
    }
}
