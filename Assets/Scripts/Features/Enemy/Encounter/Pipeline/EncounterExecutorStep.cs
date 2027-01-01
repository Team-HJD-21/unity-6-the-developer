// Planner가 만든 명령을 실제 생성기에 전달하고 계획/실제 결과를 구분합니다.
// 명령마다 최신 점유를 재검사합니다. 대체 지점에서 성공하면 해당 지점에 계획 수량을 한 번만 집계합니다.
using System;
using System.Collections.Generic;
using System.Text;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Enemies.Encounter
{
    internal sealed class EncounterExecutorStep
    {
        private readonly EnemySpawnExecutor _spawnExecutor;
        private readonly Func<RegionGridSnapshot> _region;

        public EncounterExecutorStep(EnemySpawnExecutor executor, Func<RegionGridSnapshot> region)
        {
            _spawnExecutor = executor;
            _region = region;
        }

        // 외부 호출과 상태 변경

        /// <summary>생성 직전 점유 상태를 다시 확인하고 명령별 계획과 실제 생성 결과를 모아 Pipeline에 전달합니다.</summary>
        /// <param name="collection">이번 요청에서 수집한 지점, 타깃과 시야 제한입니다.</param>
        /// <param name="plan">Planner가 확정한 분대 구성, 지점 우선순위와 지점별 타깃입니다.</param>
        /// <param name="context">실행할 매치의 요청과 취소 상태입니다.</param>
        /// <param name="margin">점유 경계에서 추가로 확보할 월드 거리입니다.</param>
        /// <param name="result">실행 지점과 계획 및 생성 수량을 표시할 문구입니다.</param>
        /// <param name="summary">요청 전체의 계획 수량, 실제 생성 수량과 진단 자료입니다.</param>
        /// <param name="executed">공간 배분 이력에 반영할 실제 생성 지점과 개체 목록입니다.</param>
        /// <returns>한 마리 이상 생성을 확정하면 true입니다.</returns>
        /// <exception cref="InvalidOperationException">현재 매치의 점유 상태를 읽을 수 없으면 발생합니다.</exception>
        public bool Execute(EncounterCollection collection, EncounterPlan plan, EncounterExecutionContext context,
            double margin, out string result, out EncounterExecutionSummary summary,
            out IReadOnlyList<SpawnDecisionSnapshot.Actual> executed)
        {
            var snapshot = plan.Battlefield;
            var instructions = plan.Instructions;
            var executionSummary = new StringBuilder();
            int spawnedCount = 0;
            int plannedCount = 0;
            var plans = new List<SpawnDecisionSnapshot.Plan>();
            var actuals = new List<SpawnDecisionSnapshot.Actual>();
            executed = actuals.AsReadOnly();
            var spawnClock = System.Diagnostics.Stopwatch.StartNew();
            foreach (SpawnInstruction instruction in instructions)
            {
                foreach (EnemySpawnEntry entry in instruction.Enemies)
                {
                    plannedCount += entry.Count;
                }
                // 계획 뒤 점유가 바뀔 수 있어 명령마다 생성 직전의 확정 지역을 다시 읽습니다.
                var latestRegion = _region == null ? collection.Region : _region();
                if (latestRegion == null || latestRegion.MatchId != snapshot.MatchId)
                    throw new InvalidOperationException("The active region belongs to another Match.");
                collection.Points.ApplyRegionSnapshot(latestRegion, margin);
                string failure = "";
                int firstActual = actuals.Count;
                // 지점마다 다른 첫 공격 대상을 사용할 수 있도록 후보를 거른 시점의 타깃과 화면 경계를 함께 전달합니다.
                int instructionSpawned = _spawnExecutor.Execute(instruction, context, actuals.Add,
                    reason => failure = reason, snapshot, _region, margin, targetCandidates: collection.Targets,
                    visibility: collection.Visibility, targetsByPoint: plan.Targets);

                // 디버거는 지점과 적 종류로 계획과 결과를 비교합니다. 성공한 지점을 한 번만 기록하고,
                // 전부 실패하면 최초 계획 지점과 최종 실패 사유를 남깁니다. 원래 순위는 후보 진단에 유지됩니다.
                string pointId = actuals.Count > firstActual ? actuals[firstActual].PointId : instruction.SpawnPointId;
                foreach (EnemySpawnEntry entry in instruction.Enemies)
                    plans.Add(new SpawnDecisionSnapshot.Plan(pointId, entry.EnemyId, entry.Count, failure));
                spawnedCount += instructionSpawned;
                if (executionSummary.Length > 0) executionSummary.Append(" | ");
                executionSummary.Append(instruction.SquadOrder).Append(" @ ").Append(pointId).Append(": ");
                for (int index = 0; index < instruction.Enemies.Count; index++)
                {
                    if (index > 0) executionSummary.Append(", ");
                    EnemySpawnEntry entry = instruction.Enemies[index];
                    executionSummary.Append(entry.EnemyId).Append(" planned ").Append(entry.Count);
                }
                executionSummary.Append(" / spawned ").Append(instructionSpawned);
            }

            spawnClock.Stop();
            result = $"Match {snapshot.MatchId} r{snapshot.Revision} → Encounter: " +
                     $"{snapshot.Triangles.Count} triangles, {snapshot.FrontlineEdges.Count} frontline edges, " +
                     $"{snapshot.Grid.OccupiedCells.Count} occupied cells; " +
                     $"{instructions.Count} plan(s), {spawnedCount} spawned. {executionSummary} " +
                     $"Environment r{context?.Environment?.Revision ?? 0}, policy={plan.EnvironmentPolicy}";
            summary = new EncounterExecutionSummary(plannedCount, spawnedCount,
                spawnedCount == plannedCount ? "Spawned" : spawnedCount > 0 ? "PartialSpawn" : "NoSpawn",
                new SpawnDecisionSnapshot(snapshot, plan.Candidates, plans, actuals,
                    spawnedCount == plannedCount ? "Spawned" : spawnedCount > 0 ? "PartialSpawn" : "NoSpawn",
                    plan.Policy, context?.Environment, plan.EnvironmentPolicy, context?.Placement,
                    plan.PlanningMilliseconds, spawnClock.Elapsed.TotalMilliseconds));
            return spawnedCount > 0;
        }
    }
}
