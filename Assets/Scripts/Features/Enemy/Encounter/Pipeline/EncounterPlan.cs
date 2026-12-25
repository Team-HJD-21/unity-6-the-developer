// Executor는 이번 요청의 생성 명령을 실행합니다. Pipeline은 예고할 편성을 예약하고 독립 이벤트를 각각 제출합니다.
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Enemies.Encounter
{
    /// <summary>이번 요청의 실행 명령과 선택 근거, 일반 편성에서 분리한 예고 및 추가로 발동한 이벤트를 함께 보관합니다.</summary>
    internal sealed class EncounterPlan
    {
        public BattlefieldSpatialSnapshot Battlefield { get; }
        /// <summary>이번 요청에서 즉시 실행할 명령입니다. 실제 생성 수량은 실행 후 따로 기록합니다.</summary>
        public IReadOnlyList<SpawnInstruction> Instructions { get; }
        public IReadOnlyList<SpawnDecisionSnapshot.Candidate> Candidates { get; }
        public string Policy { get; }
        public string EnvironmentPolicy { get; }
        public double PlanningMilliseconds { get; }
        /// <summary>일반 편성 실행 후 별도 요청으로 제출할 Wave 이벤트 목록입니다.</summary>
        public IReadOnlyList<EncounterEventSpawnPlan> EventSpawns { get; }
        /// <summary>일반 예산에서 이미 선택한 분대 중 예고 후 출현할 한 세트입니다. 일반 스폰에 성공해야 예약합니다.</summary>
        public EncounterDeferredSpawn Deferred { get; }
        public IReadOnlyDictionary<string, ITargetable> Targets { get; }

        public EncounterPlan(BattlefieldSpatialSnapshot battlefield, IReadOnlyList<SpawnInstruction> instructions,
            IReadOnlyList<SpawnDecisionSnapshot.Candidate> candidates, string policy, string environmentPolicy, double milliseconds, EncounterDeferredSpawn deferred = null,
            IReadOnlyDictionary<string, ITargetable> targets = null, IReadOnlyList<EncounterEventSpawnPlan> eventSpawns = null)
        {
            Battlefield = battlefield;
            Instructions = instructions;
            Candidates = candidates;
            Policy = policy;
            EnvironmentPolicy = environmentPolicy;
            PlanningMilliseconds = milliseconds;
            EventSpawns = eventSpawns ?? System.Array.Empty<EncounterEventSpawnPlan>();
            Deferred = deferred;
            Targets = targets;
        }
    }
}
