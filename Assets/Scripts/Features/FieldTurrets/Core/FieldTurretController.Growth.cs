// Host 전장의 터렛 승급과 공격력 보너스와 CU 전력 용량을 월드 상태와 별개로 보존합니다.
// 과거 위치·HP비율·파괴·냉각은 유지하고 연구 적용 비용으로 전력을 다시 검증합니다.
// 신규 강화/소비 명령을 재실행하지 않으며 실제 Defense 생성·예약 원본만 사용합니다.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TeamHJD.Game.Application;
using TeamHJD.Game.Content;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using EntityId = TeamHJD.Game.Domain.EntityId;
namespace TeamHJD.Game.FieldTurrets
{
    public sealed partial class FieldTurretController
    {
        private string[] _growthRestoreWarnings = Array.Empty<string>();
        public IReadOnlyList<string> GrowthRestoreWarnings => Array.AsReadOnly(_growthRestoreWarnings);

        /// <summary>Core가 Host/캠페인/Stage 슬롯의 성장 저장에 등록합니다. 이벤트 구독 수명은 저장 scope가 소유합니다.</summary>
        public IGrowthCheckpointParticipant CreateGrowthParticipant() => new GrowthParticipant(this);

        private Dictionary<EntityId, TurretGrowth> CaptureGrowth()
            => ReadCheckpointActors().ToDictionary(pair => pair.Key, pair => new TurretGrowth(pair.Value.CaptureActorState().Runtime));

        // 같은 논리 ID라도 다른 종류로 재사용됐다면 성장 자료를 임의로 옮기지 않습니다.
        private string GrowthFamily(string definitionId)
        {
            var definition = ResolvePrefab(definitionId).Definition;
            var visited = new HashSet<string>(StringComparer.Ordinal);
            while (_checkpointCatalog.TryGetPrevious(definition, out var previous))
            {
                if (!visited.Add(definition.Id)) throw new InvalidDataException("Cyclic turret level catalog.");
                definition = previous.Definition;
            }
            return definition.Id;
        }

        private string ResolveGrowthDefinition(string authoredId, string savedId)
        {
            string authoredFamily = GrowthFamily(authoredId);
            if (authoredFamily == GrowthFamily(savedId)) return savedId;

            var authoredRoot = ResolvePrefab(authoredFamily);
            var savedPrefab = ResolvePrefab(savedId);
            var target = authoredRoot.Definition;
            if (authoredRoot.Kind != savedPrefab.Kind || target.SharedStatus == null ||
                target.SharedStatus != savedPrefab.Definition.SharedStatus)
                throw new InvalidDataException("Turret identity was reused for a different definition family: " + savedId);

            // 같은 종류의 색상 프리팹으로 바뀌면 제작된 스테이지의 승급 경로에서 저장 레벨을 찾습니다.
            int savedLevel = savedPrefab.Definition.Level;
            while (target.Level < savedLevel)
            {
                if (!_checkpointCatalog.TryGetNext(target, out var next) || next.Kind != authoredRoot.Kind ||
                    next.Definition.Level != target.Level + 1 || next.Definition.SharedStatus != target.SharedStatus)
                    throw new InvalidDataException("Saved level is unavailable for the current turret variant: " + savedId);
                target = next.Definition;
            }

            if (target.Level != savedLevel)
                throw new InvalidDataException("Saved level is unavailable for the current turret variant: " + savedId);
            return target.Id;
        }

        // World는 과거 전투 상태, growth는 최신 영구 상태입니다. 읽기/검증 후 새 불변 계획을 만듭니다.
        private SavedWorld MergeGrowth(SavedWorld world, IReadOnlyDictionary<EntityId, TurretGrowth> growth,
            int capacity, out string[] warnings)
        {
            var messages = new List<string>();
            var activeNow = new HashSet<EntityId>(ReadCheckpointActors().Where(x => x.Value.IsActivated).Select(x => x.Key));
            long protectedPower = 0;
            foreach (var actor in world.Actors)
                if (actor.Common.Runtime.IsActivated && activeNow.Contains(actor.Common.EntityId) && growth.TryGetValue(actor.Common.EntityId, out var current))
                {
                    var definition = ResolvePrefab(current.Definition).Definition;
                    protectedPower += ResearchActivationCost(definition.Power);
                }
            int pending = Math.Min(Math.Max(0, capacity - (int)Math.Min(capacity, protectedPower)), world.Controller.Budget.PendingRecovery);
            int available = capacity - pending, reserved = 0;
            var result = new List<SavedActor>();
            var priorities = world.Controller.Candidates.Select((x, i) => (x.EntityId, i)).ToDictionary(x => x.EntityId, x => x.i);
            // 현재 정상 ON 개체를 먼저 보존합니다. 추가 복원 대상은 기존 CU 후보 순서/논리 ID 순서입니다.
            foreach (var saved in world.Actors.OrderByDescending(x => activeNow.Contains(x.Common.EntityId))
                .ThenBy(x => priorities.TryGetValue(x.Common.EntityId, out int i) ? i : int.MaxValue)
                .ThenBy(x => x.Common.EntityId.Value, StringComparer.Ordinal))
            {
                var old = saved.Common; var r = old.Runtime;
                if (!growth.TryGetValue(old.EntityId, out var latest)) throw new InvalidDataException("Latest turret growth is missing: " + old.EntityId);
                var definition = ResolvePrefab(latest.Definition).Definition;
                int maxHealth = ResearchTurretHealth(definition.MaxHealth);
                int health = RestoreHealthRatio(r.CurrentHealth, r.MaximumHealth, maxHealth, r.IsDestroyed);
                int cost = ResearchActivationCost(definition.Power);
                bool active = r.IsActivated && cost <= available;
                if (r.IsActivated && !active) messages.Add(old.EntityId.Value + ": 연구 적용 전력 " + cost + " / 가용 " + available + " / OFF 복원");
                if (active) { available -= cost; reserved += cost; }
                var runtime = new FieldTurretRuntimeState.State(latest.Definition, maxHealth, health, r.IsDestroyed,
                    active, r.IsLocked, r.IsTemporarilySuspended && active, latest.DamageBonus,
                    health > 0 && health < maxHealth ? r.PendingRepairHealth : 0,
                    r.HasEverActivated);
                runtime.ValidateFor(definition, maxHealth);
                var common = new FieldTurretActorState(old.EntityId, runtime, old.Pose, old.HasHead, old.HeadLocalRotation,
                    old.FireElapsed, old.CoolingRemaining, old.CoolingDuration, old.CoolingInitialHeatRatio,
                    old.PendingInitialActivation && !r.IsActivated, active ? cost : 0);
                result.Add(new SavedActor(common, saved.Combat));
            }
            var previous = world.Controller;
            var budget = new FieldTurretPowerBudget.State(capacity, capacity - pending - reserved, pending,
                pending > 0 ? previous.Budget.RecoveryElapsed : 0);
            warnings = messages.ToArray();
            return new SavedWorld(new FieldTurretControllerState(budget, previous.AutoActivationRemaining,
                previous.AutoActivationRunning, previous.Candidates), result.ToArray());
        }

        /// <summary>강화로 최대 HP가 달라져도 과거 전투 HP 비율을 유지합니다. 파괴 상태를 되살리지 않습니다.</summary>
        public static int RestoreHealthRatio(int health, int previousMaximum, int currentMaximum, bool destroyed)
        {
            if (previousMaximum <= 0 || currentMaximum <= 0 || health < 0 || health > previousMaximum)
                throw new ArgumentOutOfRangeException(nameof(health));
            return destroyed ? 0 : Math.Max(1, Math.Min(currentMaximum, (int)Math.Ceiling(health * (double)currentMaximum / previousMaximum)));
        }

        private sealed class TurretGrowth
        {
            public readonly string Definition;
            public readonly int DamageBonus;
            public TurretGrowth(FieldTurretRuntimeState.State state)
            { Definition = state.DefinitionId; DamageBonus = state.DamageBonus; }
            public TurretGrowth(string definition, string upgrade, int rank, int bonus)
            {
                if (string.IsNullOrWhiteSpace(definition) || !FieldTurretRuntimeState.State.ValidSavedBranch(upgrade, rank)) throw new InvalidDataException("Invalid saved turret growth.");
                Definition = definition;
                DamageBonus = bonus;
            }
        }

        private sealed class GrowthParticipant : IGrowthCheckpointParticipant
        {
            private readonly FieldTurretController _owner;
            private event Action<GrowthSaveUrgency> _changed;
            private int _capacity;
            // 제작본에서 빠진 ID도 다음 저장에 보존합니다. 다른 터렛에 재분배하거나 생성하지 않습니다.
            private Dictionary<EntityId, TurretGrowth> _unmapped = new();
            public GrowthParticipant(FieldTurretController owner) { _owner = owner; _capacity = owner.BaseMaximumPower; }
            public string Key => "growth/field-turrets";
            public string PersistenceKey => "field-turrets";
            public int Version => 1;
            public int RestoreOrder => 150;
            public CheckpointSectionKind Kind => CheckpointSectionKind.Progression;
            public event Action<GrowthSaveUrgency> GrowthChanged
            {
                add { if (_changed == null) Subscribe(); _changed += value; }
                remove { _changed -= value; if (_changed == null) Unsubscribe(); }
            }
            private void Subscribe()
            {
                FieldTurretInstanceRegistry.LevelUpgraded += Level;
                FieldTurretInstanceRegistry.LevelDowngraded += Level;
                _owner.BaseMaximumPowerChanged += Power;
            }
            private void Unsubscribe()
            {
                FieldTurretInstanceRegistry.LevelUpgraded -= Level;
                FieldTurretInstanceRegistry.LevelDowngraded -= Level;
                _owner.BaseMaximumPowerChanged -= Power;
            }
            private void Level(FieldTurretBase previous, FieldTurretBase current)
            { if (_owner.OwnsTurret(current)) _changed?.Invoke(GrowthSaveUrgency.Immediate); }
            private void Power(int maximum)
            {
                if (_capacity == maximum) return;
                _capacity = maximum; _changed?.Invoke(GrowthSaveUrgency.Immediate);
            }
            public CheckpointSection Capture(CheckpointCaptureContext context, ICheckpointPayloadCodec codec)
            {
                _owner.RequireCheckpointMatch(context);
                var growth = new Dictionary<EntityId, TurretGrowth>(_unmapped);
                foreach (var pair in _owner.CaptureGrowth()) growth[pair.Key] = pair.Value;
                if (growth.Count > 4096) throw new InvalidDataException("Retained turret growth exceeds the supported limit; explicit migration is required.");
                return codec.Write(Key, 1, Kind, w =>
                {
                    w.Write(_owner.BaseMaximumPower); w.Write(growth.Count);
                    foreach (var pair in growth.OrderBy(x => x.Key.Value, StringComparer.Ordinal))
                    {
                        codec.WriteText(w, pair.Key.Value); codec.WriteText(w, pair.Value.Definition);
                        codec.WriteText(w, ""); w.Write(0); w.Write(pair.Value.DamageBonus);
                    }
                });
            }
            public ICheckpointRestoreStep PrepareRestore(CheckpointRestoreContext context, CheckpointSection section, ICheckpointPayloadCodec codec)
            {
                _owner.RequireCheckpointMatch(context.Current);
                var saved = codec.Read(section, 1, r =>
                {
                    int capacity = r.ReadInt32(); if (capacity < 0) throw new InvalidDataException("Invalid CU capacity.");
                    int count = codec.ReadCount(r, 4096); var states = new Dictionary<EntityId, TurretGrowth>();
                    for (int i = 0; i < count; i++)
                    {
                        var id = new EntityId(codec.ReadText(r));
                        if (id.IsEmpty || !states.TryAdd(id, new TurretGrowth(codec.ReadText(r), codec.ReadText(r), r.ReadInt32(), r.ReadInt32())))
                            throw new InvalidDataException("Duplicate/empty logical turret growth identity.");
                    }
                    return (capacity, states);
                });
                var backup = _owner.CaptureWorld(codec);
                var current = _owner.CaptureGrowth();
                var retained = new Dictionary<EntityId, TurretGrowth>();
                int added = current.Keys.Count(id => !saved.states.ContainsKey(id));
                foreach (var pair in saved.states)
                {
                    if (!current.TryGetValue(pair.Key, out var authored))
                    {
                        retained.Add(pair.Key, pair.Value);
                        continue;
                    }
                    string definition = _owner.ResolveGrowthDefinition(authored.Definition, pair.Value.Definition);
                    current[pair.Key] = new TurretGrowth(definition, "", 0, pair.Value.DamageBonus);
                }
                // The Stage 1 campaign slot predates the scene-authored power baseline.
                int baseCapacity = context.Current.Config.StageId.Value == "initial-stage"
                    ? Math.Max(0, _owner.maximumPower)
                    : saved.capacity;
                int capacity = _owner.ResearchPowerCapacity(baseCapacity);
                var target = _owner.MergeGrowth(backup, current, capacity, out var powerWarnings);
                _owner.ValidateWorld(target, codec);
                var warnings = new List<string>(powerWarnings);
                if (added > 0) warnings.Add("새로 배치된 터렛 " + added + "개는 제작 기본값으로 시작합니다.");
                if (retained.Count > 0) warnings.Add("현재 배치에 없는 터렛 " + retained.Count + "개의 성장 기록은 저장에 보존했습니다.");
                var previousWarnings = _owner._growthRestoreWarnings;
                var previousUnmapped = _unmapped;
                int? previousBase = _owner._baseMaximumPower;
                int previousCapacity = _capacity;
                return new CheckpointRestoreStep(() =>
                {
                    _owner._baseMaximumPower = baseCapacity;
                    _owner.ApplyWorld(target, codec); _owner.ResolveWorldReferences();
                    _unmapped = retained;
                    _owner._growthRestoreWarnings = warnings.ToArray(); _capacity = baseCapacity;
                }, () =>
                {
                    _owner._baseMaximumPower = previousBase;
                    _owner.ApplyWorld(backup, codec); _owner.ResolveWorldReferences();
                    _unmapped = previousUnmapped;
                    _owner._growthRestoreWarnings = previousWarnings; _capacity = previousCapacity;
                });
            }
        }
    }
}
