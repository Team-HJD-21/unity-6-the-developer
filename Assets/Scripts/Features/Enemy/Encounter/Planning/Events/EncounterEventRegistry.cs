using System;
using System.Collections.Generic;
using System.IO;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Enemies.Encounter
{
    internal sealed class EncounterEventSettings
    {
        public Func<(double Delay, double Cooldown, double MinDistance, double MaxDistance)> Ambush;
    }

    // Planner가 Match마다 소유하는 정책 목록이다. 런타임 등록과 저장 연결은 동일 인스턴스를 사용한다.
    internal sealed class EncounterEventRegistry
    {
        private const int MaxStates = 128;
        private readonly Dictionary<string, IEncounterEventState> _states = new(StringComparer.Ordinal);

        internal void RegisterDefaults(EncounterEventSettings settings, EnemySpawnExecutor executor)
        {
            Register(new NightAssassinSpawnPolicy(settings.Ambush, executor.BroadcastAssassinSpawnWarning));
        }

        private sealed class ScheduledPolicy
        {
            public readonly IEncounterEventPolicy Policy;
            public double NextCheck;

            public ScheduledPolicy(IEncounterEventPolicy policy) => Policy = policy;
        }

        private readonly List<ScheduledPolicy> _policies = new();
        private double _nextEventCheck = double.PositiveInfinity;
        private bool _pendingCancelled;

        internal void Register(IEncounterEventPolicy policy)
        {
            if (policy == null) throw new ArgumentNullException(nameof(policy));
            var state = policy as IEncounterEventState;
            string id = state?.StateId;
            if (state != null)
            {
                // Core의 체크포인트 등록과 같은 키 규칙을 스케줄 변경 전에 확인한다.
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

        internal bool IsCheckDue(double now) => now >= _nextEventCheck;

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

        // 시간을 놓친 검사도 한 번만 실행하고, 같은 시각에 필요한 자료를 한 번만 요청한다.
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
                    if (due) entry.NextCheck = context.Now + policy.IntervalSeconds;
                    _nextEventCheck = Math.Min(_nextEventCheck, entry.NextCheck);
                    if (!due) continue;
                }

                EncounterEventData data;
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

        internal void CancelPending()
        {
            // 비활성화 직후 Match가 해제돼도 같은 대기는 한 번만 취소한다.
            if (_pendingCancelled) return;
            _pendingCancelled = true;
            foreach (var entry in _policies)
            {
                if (entry.Policy is not IEncounterEventLifecycle lifecycle) continue;
                try { lifecycle.CancelPending(); }
                catch (Exception error) { UnityEngine.Debug.LogException(error); }
            }
        }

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

        // 모든 정책의 payload를 먼저 검증한다. 실제 적용은 Field 시각과 적 개체가 복원된 뒤에 한다.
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
                byId.TryGetValue(id, out var section);
                restores.Add(state.PrepareRestore(section, codec));
            }
            return now =>
            {
                CancelPending();
                ResetSchedule();
                _pendingCancelled = false;
                foreach (var restore in restores) restore(now, source);
            };
        }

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

        internal static CheckpointSection[] ReadStates(BinaryReader reader, int version, ICheckpointPayloadCodec codec)
        {
            if (version < 5) return Array.Empty<CheckpointSection>();
            if (version == 5)
            {
                // v5의 고정 double 슬롯을 첫 정책의 독립 상태로 이관한다.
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
