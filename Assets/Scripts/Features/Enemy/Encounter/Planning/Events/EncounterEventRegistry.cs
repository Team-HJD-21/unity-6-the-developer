// 매치마다 이벤트 정책을 등록하고 정책별 검사 시각과 체크포인트 상태를 관리합니다.
// 새 정책은 RegisterDefaults에서 연결합니다. 검사와 제출은 등록 순서를 따르고 저장 상태는 고유 ID로 찾습니다.
using System;
using System.Collections.Generic;
using System.IO;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Enemies.Encounter
{
    /// <summary>플레이 중 변경되는 Inspector 설정을 정책이 검사 시점에 읽을 수 있도록 연결합니다.</summary>
    internal sealed class EncounterEventSettings
    {
        /// <summary>야간 기습의 유예·재발동 시간은 필드 게임초, 최소·최대 출현 거리는 월드 단위입니다.</summary>
        public Func<(double Delay, double Cooldown, double MinDistance, double MaxDistance)> Ambush;
    }

    /// <summary>Planner가 소유한 정책 인스턴스를 조건 검사, 예약 취소와 저장·복원에 함께 사용합니다.</summary>
    internal sealed class EncounterEventRegistry
    {
        /// <summary>한 매치의 체크포인트에 저장할 수 있는 이벤트 상태의 최대 개수입니다.</summary>
        private const int MaxStates = 128;
        private readonly Dictionary<string, IEncounterEventState> _states = new(StringComparer.Ordinal);

        /// <summary>매치 시작 시 기본 정책에 씬 설정과 적 생성기의 경고 기능을 연결합니다.</summary>
        /// <param name="settings">정책이 현재 Inspector 값을 조회하는 데 사용할 설정입니다.</param>
        /// <param name="executor">이 매치의 플레이어에게 경고를 전달할 적 생성기입니다.</param>
        internal void RegisterDefaults(EncounterEventSettings settings, EnemySpawnExecutor executor)
        {
            Register(new NightAssassinSpawnPolicy(settings.Ambush, executor.BroadcastAssassinSpawnWarning));
        }

        /// <summary>한 정책의 다음 검사 시각을 따로 보관해 검사 간격이 다른 정책이 서로를 지연시키지 않도록 합니다.</summary>
        private sealed class ScheduledPolicy
        {
            public readonly IEncounterEventPolicy Policy;
            /// <summary>이 Tick 정책을 다시 검사할 수 있는 가장 이른 필드 시각입니다.</summary>
            public double NextCheck;

            public ScheduledPolicy(IEncounterEventPolicy policy) => Policy = policy;
        }

        private readonly List<ScheduledPolicy> _policies = new();
        /// <summary>등록된 Tick 정책 중 가장 빠른 다음 검사 시각입니다. Tick 정책이 없으면 양의 무한대입니다.</summary>
        private double _nextEventCheck = double.PositiveInfinity;
        /// <summary>씬 비활성화 직후 매치가 해제될 때 같은 예약을 두 번 취소하지 않도록 취소 여부를 기록합니다.</summary>
        private bool _pendingCancelled;

        /// <summary>검사 주기와 저장 ID를 확인한 뒤 이벤트 정책을 실행 순서대로 등록합니다.</summary>
        /// <param name="policy">현재 매치에서 조건과 실행 결과를 추적할 정책입니다.</param>
        /// <exception cref="ArgumentException">정책이 없거나 저장 키가 유효하지 않거나 Tick 간격이 유한한 양수가 아니면 등록을 거절합니다.</exception>
        /// <exception cref="InvalidOperationException">저장 ID가 중복되거나 저장 정책이 128개를 초과하면 등록을 거절합니다.</exception>
        internal void Register(IEncounterEventPolicy policy)
        {
            if (policy == null) throw new ArgumentNullException(nameof(policy));
            var state = policy as IEncounterEventState;
            string id = state?.StateId;
            if (state != null)
            {
                // Core에서 읽을 수 없는 키가 저장 단계까지 넘어가지 않도록 등록할 때 확인합니다.
                _ = new CheckpointSection(id, 1, CheckpointSectionKind.World, Array.Empty<byte>());
                if (_states.ContainsKey(id)) throw new InvalidOperationException($"Duplicate event state ID: {id}");
                if (_states.Count >= MaxStates) throw new InvalidOperationException("Too many event states.");
            }
            if (policy.Trigger == EncounterEventTrigger.Tick)
            {
                if (!double.IsFinite(policy.IntervalSeconds) || policy.IntervalSeconds <= 0)
                    throw new ArgumentOutOfRangeException(nameof(policy));
                _nextEventCheck = 0;
            }
            if (state != null) _states.Add(id, state);
            _policies.Add(new ScheduledPolicy(policy));
            _pendingCancelled = false;
        }

        /// <summary>정책별 목록을 순회하기 전에 가장 빠른 검사 시각을 확인합니다.</summary>
        /// <param name="now">현재 필드 시계의 경과 초입니다.</param>
        /// <returns>이번 프레임에 검사할 Tick 정책이 하나 이상이면 <see langword="true"/>입니다.</returns>
        internal bool IsCheckDue(double now) => now >= _nextEventCheck;

        /// <summary>복원 전의 검사 시각을 비워 다음 프레임부터 복원된 필드 시계로 다시 검사합니다.</summary>
        internal void ResetSchedule()
        {
            _nextEventCheck = double.PositiveInfinity;
            foreach (var entry in _policies)
            {
                if (entry.Policy.Trigger != EncounterEventTrigger.Tick) continue;
                entry.NextCheck = 0;
                _nextEventCheck = 0;
            }
        }

        /// <summary>이번에 검사할 정책을 고르고 여러 정책이 요청한 수집 항목을 합칩니다.</summary>
        /// <param name="trigger">정규 Wave 또는 필드 시계에 따른 Tick입니다.</param>
        /// <param name="context">검사 시점의 필드 시각과 지역, 환경 정보입니다.</param>
        /// <param name="eligible">기존 내용을 비운 뒤 계획을 만들 정책을 등록 순서대로 채울 목록입니다.</param>
        /// <returns>Collector가 이번 검사에서 수집할 항목입니다.</returns>
        internal EncounterEventData CollectRequirements(EncounterEventTrigger trigger, EncounterEventContext context,
            List<IEncounterEventPolicy> eligible)
        {
            _pendingCancelled = false;
            eligible.Clear();
            var required = EncounterEventData.None;
            if (trigger == EncounterEventTrigger.Tick) _nextEventCheck = double.PositiveInfinity;
            foreach (var entry in _policies)
            {
                var policy = entry.Policy;
                if (policy.Trigger != trigger) continue;
                if (trigger == EncounterEventTrigger.Tick)
                {
                    bool due = context.Now >= entry.NextCheck;
                    // 긴 프레임으로 놓친 검사는 한 번만 실행하고 현재 시각부터 다음 간격을 계산합니다.
                    if (due) entry.NextCheck = context.Now + policy.IntervalSeconds;
                    _nextEventCheck = Math.Min(_nextEventCheck, entry.NextCheck);
                    if (!due) continue;
                }

                EncounterEventData data;
                // 조건 확인에 실패한 정책만 건너뜁니다. 앞서 모은 수집 항목과 다음 정책의 검사 기회는 유지합니다.
                try { data = policy.GetRequirements(context); }
                catch (Exception error)
                {
                    UnityEngine.Debug.LogException(error);
                    continue;
                }
                if (data == EncounterEventData.None) continue;
                required |= data;
                eligible.Add(policy);
            }
            return required;
        }

        /// <summary>정책별 경고와 대기를 취소합니다. 한 정책이 취소 중 예외를 던져도 나머지 정책은 계속 정리합니다.</summary>
        internal void CancelPending()
        {
            if (_pendingCancelled) return;
            _pendingCancelled = true;
            foreach (var entry in _policies)
            {
                if (entry.Policy is not IEncounterEventLifecycle lifecycle) continue;
                try { lifecycle.CancelPending(); }
                catch (Exception error) { UnityEngine.Debug.LogException(error); }
            }
        }

        /// <summary>저장에 참여하는 정책의 상태만 고유 ID와 버전별로 기록합니다.</summary>
        /// <param name="now">저장 시점의 필드 시계 경과 초입니다.</param>
        /// <param name="source">마지막 검사 이후 변경된 적의 생존 상태를 확인할 때 사용합니다.</param>
        /// <param name="codec">정책별 저장 데이터를 작성할 코덱입니다.</param>
        /// <returns>Encounter 체크포인트에 포함할 이벤트별 상태입니다.</returns>
        internal CheckpointSection[] Capture(double now, IEncounterEventSource source, ICheckpointPayloadCodec codec)
        {
            var result = new CheckpointSection[_states.Count];
            int index = 0;
            foreach (var (id, state) in _states)
            {
                var section = state.Capture(now, source, codec);
                if (section.Key != id || section.Kind != CheckpointSectionKind.World)
                    throw new InvalidDataException($"Unexpected event state: {id}");
                result[index++] = section;
            }
            return result;
        }

        /// <summary>저장 순서와 관계없이 ID로 정책을 찾고 모든 상태를 적용 전에 검증합니다.</summary>
        /// <param name="sections">저장된 이벤트 상태입니다. 이 목록에 없는 정책은 초기 상태로 준비합니다.</param>
        /// <param name="source">복원된 매치의 적을 조회할 때 사용합니다.</param>
        /// <param name="codec">정책별 저장 데이터를 읽을 코덱입니다.</param>
        /// <returns>적 개체가 복원된 뒤 필드 시각을 전달받아 정책 상태를 적용할 함수입니다.</returns>
        /// <exception cref="InvalidDataException">현재 매치에 등록되지 않은 ID가 있거나 같은 ID가 두 번 저장됐습니다.</exception>
        internal Action<double> PrepareRestore(CheckpointSection[] sections, IEncounterEventSource source,
            ICheckpointPayloadCodec codec)
        {
            var byId = new Dictionary<string, CheckpointSection>(StringComparer.Ordinal);
            foreach (var section in sections)
                if (!_states.ContainsKey(section.Key) || !byId.TryAdd(section.Key, section))
                    throw new InvalidDataException($"Unknown or duplicate event state: {section.Key}");

            var restores = new List<Action<double, IEncounterEventSource>>();
            foreach (var (id, state) in _states)
            {
                // 저장 후 새로 추가된 정책은 저장값이 없으므로 빈 입력을 전달해 초기 상태로 되돌립니다.
                byId.TryGetValue(id, out var section);
                restores.Add(state.PrepareRestore(section, codec));
            }
            return now =>
            {
                // 복원 전 시각을 그대로 사용하면 필드 시간이 과거로 돌아갔을 때 다음 검사가 늦어집니다.
                CancelPending();
                ResetSchedule();
                _pendingCancelled = false;
                foreach (var restore in restores) restore(now, source);
            };
        }

        /// <summary>이벤트 개수에 이어 각 정책의 ID, 버전, 데이터 길이와 내용을 순서대로 기록합니다.</summary>
        internal static void WriteStates(BinaryWriter writer, CheckpointSection[] sections, ICheckpointPayloadCodec codec)
        {
            writer.Write(sections.Length);
            foreach (var section in sections)
            {
                codec.WriteText(writer, section.Key, 512);
                writer.Write(section.Version);
                writer.Write(section.PayloadLength);
                writer.Write(section.CopyPayload());
            }
        }

        /// <summary>Encounter 저장 버전에 맞춰 예약 요청 목록 앞에 기록된 이벤트 상태를 읽습니다.</summary>
        /// <param name="reader">이벤트 상태를 읽을 입력입니다. v4 이하는 바로 뒤의 예약 개수를 읽도록 위치를 유지합니다.</param>
        /// <param name="version">world/encounter 섹션의 저장 버전입니다.</param>
        /// <param name="codec">상태 ID와 이전 형식의 기습 대기 시간을 처리할 코덱입니다.</param>
        /// <returns>정책별 복원에 사용할 상태 목록입니다. v1부터 v4까지는 빈 목록입니다.</returns>
        internal static CheckpointSection[] ReadStates(BinaryReader reader, int version, ICheckpointPayloadCodec codec)
        {
            if (version < 5) return Array.Empty<CheckpointSection>();
            if (version == 5)
            {
                // v5에서 별도로 기록한 늑대 기습의 남은 대기 시간을 야간 암살자 정책의 v1 형식으로 옮깁니다.
                double remaining = reader.ReadDouble();
                return new[] { codec.Write(NightAssassinSpawnPolicy.Key, 1, CheckpointSectionKind.World,
                    writer => writer.Write(remaining)) };
            }

            var sections = new CheckpointSection[codec.ReadCount(reader, MaxStates)];
            for (int i = 0; i < sections.Length; i++)
            {
                string id = codec.ReadText(reader, 512);
                int schema = reader.ReadInt32();
                int length = codec.ReadCount(reader, CheckpointSection.MaximumPayloadBytes);
                if (length > reader.BaseStream.Length - reader.BaseStream.Position)
                    throw new InvalidDataException("Truncated event state.");
                byte[] payload = reader.ReadBytes(length);
                try { sections[i] = new CheckpointSection(id, schema, CheckpointSectionKind.World, payload); }
                catch (ArgumentException error)
                {
                    throw new InvalidDataException($"Invalid event state ID or version at index {i}.", error);
                }
            }
            return sections;
        }
    }
}
