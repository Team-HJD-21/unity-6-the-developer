// [스폰 계획 수립]
// EncounterPipeline이 전장과 스폰 후보를 수집한 뒤 요청마다 TryPlan을 호출합니다.
// 1. 전체 셀 기준 점유율로 예산을 정하고 일반 자동 편성에만 현재 스테이지의 중간보스 처치 상태를 반영합니다.
// 2. SpawnCompositionPlanner가 지점별 명령을 만듭니다. 이벤트 요청은 일반 예산과 해금 조건을 건너뛰고 지정한 분대와 세트 수로 배치를 검사합니다.
// 3. 즉시 실행할 명령, 일반 편성에서 분리한 예고 출현과 독립적인 Wave 이벤트를 EncounterPlan에 담아 Pipeline에 반환합니다.
// Wave와 Tick의 발동 조건 및 이벤트 계획 목록은 EncounterPlanner.Events.cs에서 처리합니다.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Text;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using Debug = UnityEngine.Debug;
namespace TeamHJD.Game.Enemies.Encounter
{
    /// <summary>매치별 예산과 생성 이력, 이벤트 정책을 관리하고 실행기에 전달할 스폰 계획을 만듭니다.</summary>
    public sealed partial class EncounterPlanner
    {
        private readonly MatchId _matchId;
        private readonly EncounterBudgetSettings _budgetSettings;
        private readonly SpawnCompositionPlanner _composition;
        private readonly EncounterAdditionalSpawnPolicy _additional = new EncounterAdditionalSpawnPolicy();
        private readonly EnemyCatalog _enemies;
        private readonly Func<IReadOnlyCollection<EnemySquadPreset>> _getUnlockedSquads;
        // 첫 예산 계산이나 양수 예산 복원 후에 참이 됩니다. 기준 예산이 없으면 증가 제한 없이 목표 예산을 적용합니다.
        private bool _budgetInitialized;
        // 마지막으로 결정한 요청당 비용 한도입니다. 체크포인트에 저장하며 편성에 실패해도 갱신된 한도를 유지합니다.
        private int _currentBudget;
        public bool HasCatalog => _composition.HasCatalog;
        internal int CapturedBudget => _budgetInitialized ? _currentBudget : 0;
        internal void RestoreBudget(int budget)
        {
            if (budget < 0) throw new ArgumentOutOfRangeException(nameof(budget));
            _budgetInitialized = budget > 0; _currentBudget = budget;
        }
        internal SpawnDistributionHistory.State CaptureCheckpoint() => _composition.CaptureCheckpoint();
        internal void RestoreCheckpoint(SpawnDistributionHistory.State state, MatchId match) => _composition.RestoreCheckpoint(state, match);
        internal void RecordExecuted(BattlefieldSpatialSnapshot snapshot, IReadOnlyList<SpawnDecisionSnapshot.Actual> actuals)
            => _composition.RecordExecuted(snapshot, actuals);

        /// <summary>매치의 스폰 계획에 사용할 카탈로그와 자동 편성 시점의 해금 목록 조회 함수를 연결합니다.</summary>
        /// <param name="matchId">이 계획을 실행할 매치의 식별자입니다.</param>
        /// <param name="squads">분대 구성과 가중치를 제공하는 카탈로그입니다.</param>
        /// <param name="enemies">분대별 비용 계산에 사용할 몬스터 정의입니다.</param>
        /// <param name="settings">스폰 예산과 추가 출현 설정입니다.</param>
        /// <param name="getUnlockedSquads">현재 허용된 일반 분대를 반환합니다. 미지정 또는 null 결과는 스테이지 제한이 없음을 뜻합니다.</param>
        public EncounterPlanner(MatchId matchId, EnemySquadPresetCatalog squads, EnemyCatalog enemies, EncounterBudgetSettings settings,
            Func<IReadOnlyCollection<EnemySquadPreset>> getUnlockedSquads = null)
        {
            if (matchId.IsEmpty) throw new ArgumentException("A Match ID is required.", nameof(matchId));
            _matchId = matchId;
            _budgetSettings = settings ?? throw new ArgumentNullException(nameof(settings));
            _composition = new SpawnCompositionPlanner(squads, enemies);
            _enemies = enemies;
            _getUnlockedSquads = getUnlockedSquads;
        }

        /// <summary>
        /// 일반 요청은 예산을 정한 뒤 편성과 위치를 선택합니다. 자동 편성에만 중간보스 처치에 따른 해금 목록을 적용합니다.
        /// 이벤트 요청은 일반 예산을 갱신하지 않습니다. 위치를 지정하면 해당 위치만 검사하고, 자동 위치이면 일반 스폰 지점의 우선순위를 정합니다.
        /// 일반 편성에서 분리한 예고 출현과 이번 Wave에서 독립적으로 발동한 이벤트를 구분해 전달합니다.
        /// </summary>
        /// <param name="situation">전장과 스폰 후보, 현재 점유율을 담은 지역 정보와 이번 Wave에서 확정한 이벤트입니다.</param>
        /// <param name="fixedPreset">지정한 분대 ID입니다. 자동 편성 요청이면 <see langword="null"/>입니다.</param>
        /// <param name="maximumCount">일반 요청의 최대 생성 마릿수입니다.</param>
        /// <param name="settings">자동 편성 선택 규칙과 선택 과정의 기록 설정입니다.</param>
        /// <param name="random">자동 편성에서 분대를 고를 때 사용하는 매치 난수입니다.</param>
        /// <param name="context">요청의 출현 위치와 환경, 점유율 변화 정보입니다.</param>
        /// <param name="environmentProfile">일반 편성에 적용할 환경별 선택 규칙입니다.</param>
        /// <param name="plan">실행 명령과 선택 근거, 예고 출현과 Wave 이벤트입니다. 예산 결정에 실패하면 <see langword="null"/>입니다.</param>
        /// <param name="reason">계획을 만들지 못한 이유입니다. 성공하면 <see langword="null"/>입니다.</param>
        /// <param name="allowDeferred">일반 자동 편성 중 한 세트를 예고 후 출현시킬 수 있는지 나타냅니다.</param>
        /// <param name="eventPresetSetCount">이벤트가 지정한 프리셋 세트 수입니다. 0이면 일반 예산을 적용합니다.</param>
        /// <param name="completionPolicy">자동 위치 이벤트의 분대 전체를 한 지점에서 함께 확정할지 결정합니다.</param>
        /// <returns>현재 요청의 편성을 계획하면 true입니다. 일반 편성이 거절돼도 Pipeline은 독립적인 Wave 이벤트를 제출할 수 있습니다.</returns>
        internal bool TryPlan(EncounterSituation situation, string fixedPreset, int maximumCount,
            SquadSelectionSettings settings, IRandomSource random, EncounterExecutionContext context,
            EncounterEnvironmentProfile environmentProfile, out EncounterPlan plan, out string reason, bool allowDeferred = false,
            int eventPresetSetCount = 0, SpawnCompletionPolicy completionPolicy = SpawnCompletionPolicy.AllowPartial)
        {
            var collection = situation.Collection;
            var snapshot = collection.Battlefield;
            bool isAutomatic = fixedPreset == null;
            string policy = isAutomatic ? SpawnPointSpatialPolicy.AutomaticDescription : SpawnPointSpatialPolicy.Description;
            plan = null;
            int budget = 0;
            if (eventPresetSetCount == 0 && !TryDetermineBudget(snapshot, collection.Region, context,
                    settings?.logSelectionDecisions == true, out budget, out reason)) return false;
            var timer = Stopwatch.StartNew();
            IReadOnlyList<SpawnInstruction> instructions;
            bool planned;
            if (eventPresetSetCount > 0)
            {
                planned = _composition.TryPlanEventPreset(fixedPreset, eventPresetSetCount, collection.Points,
                    snapshot, context, situation.EventCandidates, out instructions, completionPolicy);
            }
            else if (isAutomatic)
            {
                // [자동 편성]
                // 한 요청 안에서는 모든 지역이 같은 해금 목록을 사용합니다. 복원 후에는 새 요청에서 다시 조회합니다.
                var automaticRequest = new AreaSpawnPlanRequest(budget, maximumCount, unlockedSquads: _getUnlockedSquads?.Invoke());
                planned = _composition.TryPlan(automaticRequest, situation.Candidates, snapshot,
                    situation.TargetPositions, situation.TargetAttackTypes, collection.EnemyCount,
                    situation.PlayerPositions, settings, random, out instructions,
                    settings.logSelectionDecisions
                        ? (point, area, presets, selected) => LogSquadSelection(snapshot, point,
                            situation.TargetNames[point], situation.TargetPositions[point], area, presets, selected, settings)
                        : null, context.Environment, environmentProfile, situation.TargetDefenses, context.CaptureTrend);
            }
            else
            {
                var fixedRequest = new FixedPresetSpawnRequest(fixedPreset.Trim(), maximumCount, budget);
                planned = context.Placement == null
                    ? _composition.TryPlan(fixedRequest, collection.Points, snapshot, context.Environment, environmentProfile, out instructions)
                    : _composition.TryPlanOrigin(fixedRequest, collection.Points, snapshot, context.Environment,
                        environmentProfile, context.Placement, out instructions);
            }
            EncounterDeferredSpawn deferred = null;
            if (planned && isAutomatic && allowDeferred)
            {
                // [예고형 추가 출현]
                // 이미 해금 검사를 통과한 한 세트를 예고용으로 옮깁니다. 이후 점유율이 내려가도 예약된 편성은 유지합니다.
                deferred = _additional.Select(instructions, collection.InternalAreas, collection.Region, context.CaptureTrend,
                    _budgetSettings.additionalSpawns, budget, Cost, out var immediateInstructions, out string additionalReason);
                instructions = immediateInstructions;
                policy += " / " + additionalReason;
            }
            timer.Stop();
            var observations = situation.ExcludedPoints.Concat(_composition.LastCandidates)
                .GroupBy(candidate => candidate.Id, StringComparer.Ordinal).Select(group => group.First()).ToArray();
            plan = new EncounterPlan(snapshot, instructions, observations, policy,
                _composition.LastEnvironmentPolicy, timer.Elapsed.TotalMilliseconds, deferred, situation.Targets, situation.EventSpawns);
            reason = planned ? null : _composition.LastRejectionReason ??
                "No spawn plan satisfies eligible regions, spatial limits, composition and budget.";
            return planned;
        }

        internal bool ShouldCollectAdditional(RegionGridSnapshot region, RegionCaptureTrend trend)
            => _additional.CanPlan(region, trend, _budgetSettings.additionalSpawns, out _);
        internal double AdditionalCooldownRemaining(double now) => _additional.Remaining(now);
        internal void RestoreAdditionalCooldown(double now, double remaining, Guid epoch, Guid grid)
            => _additional.Restore(now, remaining, epoch, grid);
        internal void RecordAdditionalQueued(EncounterExecutionContext context, RegionGridSnapshot region)
            => _additional.RecordQueued(context.CaptureTrend, region, _budgetSettings.additionalSpawns.cooldownSeconds);

        internal int Cost(SpawnInstruction instruction)
        {
            long total = 0;
            foreach (var entry in instruction.Enemies)
            {
                if (_enemies == null || !_enemies.TryGetDefinition(entry.EnemyId, out var definition) || definition.SpawnCost < 1) return 0;
                total += (long)definition.SpawnCost * entry.Count;
                if (total > int.MaxValue) return int.MaxValue;
            }
            return (int)total;
        }

        /// <summary>
        /// 일반 스폰을 편성하기 전에 전체 셀 중 점유한 비율로 목표 예산을 계산합니다.
        /// 정적 지역에서는 첫 계산 이후 요청당 증가량을 제한하고, 동적 지역에서는 목표 예산을 바로 적용합니다.
        /// </summary>
        /// <param name="battlefield">현재 매치의 전장 정보입니다.</param>
        /// <param name="region">전체 셀 수와 점유한 셀 수, 지역 모드를 제공하는 스냅샷입니다.</param>
        /// <param name="context">예산을 요청한 매치를 확인할 실행 정보입니다.</param>
        /// <param name="logDecisions">목표 예산과 실제 적용 예산을 로그로 남길지 결정합니다.</param>
        /// <param name="budget">이번 요청의 생성 비용 한도입니다. 실패하면 0입니다.</param>
        /// <param name="reason">입력이나 설정이 유효하지 않은 이유입니다. 성공하면 null입니다.</param>
        /// <returns>이번 요청의 비용 한도를 갱신하면 true입니다. 실패하면 이전 한도를 유지합니다.</returns>
        public bool TryDetermineBudget(BattlefieldSpatialSnapshot battlefield, RegionGridSnapshot region,
            EncounterExecutionContext context, bool logDecisions, out int budget, out string reason)
        {
            budget = 0;
            if (battlefield == null || battlefield.MatchId != _matchId ||
                region == null || region.MatchId != _matchId ||
                context == null || context.MatchId != _matchId)
            {
                reason = "동일한 Match의 전장·지역 정보와 요청이 필요합니다.";
                return false;
            }
            if (_budgetSettings.baseBudget < 1 ||
                _budgetSettings.maximumBudget < _budgetSettings.baseBudget ||
                (region.Mode == RegionPolicyMode.Static && _budgetSettings.staticIncreasePerRequest < 1))
            {
                reason = "Encounter 예산 설정을 확인하세요.";
                return false;
            }

            int targetBudget = SpawnBudgetPolicy.CalculateTotalBudget(
                region, _budgetSettings.baseBudget, _budgetSettings.maximumBudget);
            budget = UpdateSpawnBudget(targetBudget, region.Mode);
            if (logDecisions)
            {
                double ratio = (double)region.CapturedCellCount / region.Definition.Geometry.TotalCellCount;
                Debug.Log($"[EncounterBudget] Match {_matchId} region r{region.Revision}, mode={region.Mode}: " +
                    $"점유 셀 {region.CapturedCellCount}/{region.Definition.Geometry.TotalCellCount} ({ratio:P1}), " +
                    $"목표 예산 {targetBudget}, 적용 예산 {budget}");
            }
            reason = null;
            return true;
        }

        private int UpdateSpawnBudget(int targetBudget, RegionPolicyMode mode)
        {
            if (!_budgetInitialized || mode == RegionPolicyMode.Dynamic)
            {
                _budgetInitialized = true;
                _currentBudget = targetBudget;
                return _currentBudget;
            }

            _currentBudget = (int)Math.Min(
                (long)_currentBudget + _budgetSettings.staticIncreasePerRequest,
                targetBudget);
            return _currentBudget;
        }

        private static void LogSquadSelection(BattlefieldSpatialSnapshot snapshot, string pointId,
            string targetName, BattlefieldPoint targetPosition, SpawnAreaContext area,
            IReadOnlyList<EnemySquadPreset> presets, EnemySquadPreset selected, SquadSelectionSettings settings)
        {
            int capacity = settings.maxEnemiesPerCell - area.CellEnemyCount;
            var presetWeightByRole = new Dictionary<EnemySquadRole, double>();
            var roleWeightByRole = new Dictionary<EnemySquadRole, double>();
            double totalRoleWeight = 0d;
            foreach (EnemySquadPreset preset in presets)
            {
                if (preset.TotalWeight <= 0 || preset.TotalWeight > capacity || preset.SelectionWeight <= 0)
                    continue;
                presetWeightByRole.TryGetValue(preset.Role, out double presetWeight);
                presetWeightByRole[preset.Role] = presetWeight + preset.SelectionWeight;
            }
            foreach (var pair in presetWeightByRole)
            {
                double roleWeight = SquadSelectionPolicy.CalculateRoleWeight(pair.Key, area, settings);
                if (roleWeight <= 0d) continue;
                roleWeightByRole.Add(pair.Key, roleWeight);
                totalRoleWeight += roleWeight;
            }

            var weights = new StringBuilder();
            foreach (EnemySquadPreset preset in presets)
            {
                if (weights.Length > 0) weights.Append(" | ");
                weights.Append(preset.SquadOrder);
                if (preset.TotalWeight <= 0 || preset.TotalWeight > capacity)
                {
                    weights.Append(": 제외(셀 수용량)");
                    continue;
                }

                if (!roleWeightByRole.TryGetValue(preset.Role, out double roleWeight) ||
                    !presetWeightByRole.TryGetValue(preset.Role, out double rolePresetWeight))
                {
                    weights.Append(": 제외(Role 가중치 0)");
                    continue;
                }

                double roleChance = totalRoleWeight > 0d ? roleWeight / totalRoleWeight : 0d;
                double presetChance = rolePresetWeight > 0 ? (double)preset.SelectionWeight / rolePresetWeight : 0d;
                weights.Append($": Role {roleWeight:0.##} ({roleChance:P1}) × 프리셋 {preset.SelectionWeight}/{rolePresetWeight} " +
                    $"({presetChance:P1}) = {roleChance * presetChance:P1}");
            }

            Debug.Log($"[SquadSelection] Match {snapshot.MatchId} r{snapshot.Revision} @ {pointId}\n" +
                $"기준 타깃: {targetName} ({targetPosition.X:0.##}, {targetPosition.Y:0.##}), 공격 유형: {area.AttackType}\n" +
                $"주변 병력: {area.NearbyEnemyCount}/{area.TotalEnemyCount} ({area.NearbyEnemyPercentage:0.##}%), " +
                $"판정: {(area.NearbyEnemyPercentage <= settings.sparseEnemyPercentage ? "적음" : "많음")} " +
                $"(기준 ≤ {settings.sparseEnemyPercentage:0.##}%), 주변 플레이어: {area.NearbyPlayerCount}명, " +
                $"시설 체력: {area.Defense.HealthRatio:P1}, 지원 DPS: {area.Defense.CoveringTurretDps:0.##}, " +
                $"주력 공격 유형: {area.Defense.DominantAttackType}, 전략: {area.Strategy}, " +
                $"출현 셀 잔여 수용량: {capacity}\n" +
                $"Role 추첨 후 해당 Role 내 프리셋 추첨(각 단계 비중 / 최종 비중): {weights}\n" +
                $"예산·마릿수 제한을 통과한 후보만 표시. 선택: {selected.SquadOrder}");
        }
    }
}
