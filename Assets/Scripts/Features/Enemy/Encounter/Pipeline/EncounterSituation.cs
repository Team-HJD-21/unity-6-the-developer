// Processor가 수집 자료에서 계산한 스폰 후보·주변 플레이어·공격 기준점입니다.
// 출현 지점의 Region ID와 공격 기준점의 셀은 별개이며 예산은 Planner가 정합니다.
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Enemies.Encounter
{
    /// <summary>Processor가 계산한 후보와 목표에 Pipeline이 Wave 이벤트를 추가한 뒤 Planner에 전달하는 자료입니다.</summary>
    internal sealed class EncounterSituation
    {
        /// <summary>일반 편성의 예산 판정 전에 확정한 Wave 이벤트입니다. 일반 계획이 없어도 제출할 수 있습니다.</summary>
        public IReadOnlyList<EncounterEventSpawnPlan> EventSpawns { get; set; } = System.Array.Empty<EncounterEventSpawnPlan>();
        public EncounterCollection Collection { get; }
        /// <summary>점유와 시야 검사를 통과한 지점입니다. 자동 위치 이벤트는 기준 시설이 없는 지점도 사용할 수 있습니다.</summary>
        public List<SpatialSpawnCandidate> EventCandidates { get; } = new List<SpatialSpawnCandidate>();
        /// <summary>일반 자동 편성에서 타깃 셀별로 예산을 배분할 수 있는 지점입니다.</summary>
        public List<SpatialSpawnCandidate> Candidates { get; } = new List<SpatialSpawnCandidate>();
        public List<BattlefieldPoint> PlayerPositions { get; } = new List<BattlefieldPoint>();
        public Dictionary<string, BattlefieldPoint> TargetPositions { get; } = new Dictionary<string, BattlefieldPoint>();
        public Dictionary<string, ITargetable> Targets { get; } = new Dictionary<string, ITargetable>();
        public Dictionary<string, TargetAttackType> TargetAttackTypes { get; } = new Dictionary<string, TargetAttackType>();
        /// <summary>같은 시설을 목표로 하는 스폰 지점은 동일한 체력과 지원 화력 계산 결과를 공유합니다.</summary>
        public Dictionary<string, SpawnTargetDefense> TargetDefenses { get; } = new();
        public Dictionary<string, string> TargetNames { get; } = new Dictionary<string, string>();
        public List<SpawnDecisionSnapshot.Candidate> ExcludedPoints { get; } = new List<SpawnDecisionSnapshot.Candidate>();

        public EncounterSituation(EncounterCollection collection) => Collection = collection;
    }
}
