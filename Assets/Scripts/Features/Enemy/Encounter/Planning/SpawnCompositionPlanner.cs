// [분대 편성과 지점별 배치]
// EncounterPlanner가 요청 종류와 예산을 결정한 뒤 호출합니다.
// 1. 자동 편성에서는 카탈로그가 제공한 분대에 환경, 역할, 해금 조건과 요청 한도를 적용합니다.
// 2. 배치 가능한 목표 셀의 전략을 판정한 뒤 전략별로 예산을 배분하고, 돌파 분대 최대 두 세트를 우선 배치한 뒤 남은 예산과 셀 수용량에 맞춰 분산합니다.
// 3. 고정 편성과 이벤트는 해금 검사와 추첨을 건너뜁니다. 고정 편성만 환경 규칙과 예산을 적용하고 이벤트는 지정한 세트 수로 배치를 시도합니다.
// 4. 지점별 생성 명령을 EncounterPlanner에 반환합니다. 배치할 수 없으면 빈 목록을 반환합니다.

using System;
using System.Collections.Generic;
using System.Linq;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Contracts;

/// <summary>
/// 분대 구성과 전장 상황에 맞춰 지점별 생성 명령을 계획합니다.
/// 자동 편성은 현재 스테이지의 해금 목록에 포함된 분대만 지역 예산 계산과 추첨에 사용합니다.
/// </summary>
public sealed class SpawnCompositionPlanner
{
    private readonly EnemySquadPresetCatalog _squadCatalog;
    private readonly EnemyCatalog _enemyCatalog;
    private readonly SpawnPointSpatialPolicy _spatialPolicy = new SpawnPointSpatialPolicy();
    private readonly EncounterStrategyPolicy _strategy = new();
    internal SpawnDistributionHistory.State CaptureCheckpoint() => _spatialPolicy.CaptureCheckpoint();
    internal void RestoreCheckpoint(SpawnDistributionHistory.State state, MatchId match)
    {
        _spatialPolicy.RestoreCheckpoint(state, match);
        // 전략은 별도로 저장하지 않습니다. 복원한 전장을 기준으로 다음 자동 요청에서 다시 판단합니다.
        _strategy.Reset();
    }

    public IReadOnlyList<SpawnDecisionSnapshot.Candidate> LastCandidates { get; private set; } = Array.Empty<SpawnDecisionSnapshot.Candidate>();

    /// <summary>최근 자동 편성에 적용한 지역별 예산입니다. 요청을 시작할 때 비우므로 배분 전에 거절되면 빈 목록입니다.</summary>
    public IReadOnlyList<SpawnBudgetAllocation> LastBudgetAllocations { get; private set; } = Array.Empty<SpawnBudgetAllocation>();

    public MatchEnvironmentSnapshot LastEnvironment { get; private set; }
    public string LastEnvironmentPolicy { get; private set; } = "neutral";

    /// <summary>요청마다 초기화합니다. 구체적인 거절 사유가 없으면 EncounterPlanner가 공통 실패 사유를 사용합니다.</summary>
    internal string LastRejectionReason { get; private set; }

    /// <summary>
    /// 분대 프리셋과 몬스터 비용을 조회할 카탈로그가 모두 준비되었는지 나타냅니다.
    /// </summary>
    public bool HasCatalog => _squadCatalog != null && _enemyCatalog != null;

    /// <summary>Executor가 실제로 생성한 적만 Match별 공간 배분 이력에 반영합니다.</summary>
    /// <param name="snapshot">실제로 생성한 적의 위치를 셀에 대응시킬 전장 정보입니다.</param>
    /// <param name="actuals">실행기가 보고한 생성 결과입니다.</param>
    public void RecordExecuted(BattlefieldSpatialSnapshot snapshot, IReadOnlyList<SpawnDecisionSnapshot.Actual> actuals)
        => _spatialPolicy.RecordExecuted(snapshot, actuals);

    /// <summary>
    /// 분대 구성과 몬스터 생성 비용을 조회할 카탈로그를 전달받습니다.
    /// </summary>
    /// <param name="catalog">분대 명령으로 조회할 프리셋 카탈로그입니다.</param>
    /// <param name="enemyCatalog">몬스터 정의와 생성 비용을 조회할 카탈로그입니다.</param>
    public SpawnCompositionPlanner(EnemySquadPresetCatalog catalog, EnemyCatalog enemyCatalog)
    {
        _squadCatalog = catalog;
        _enemyCatalog = enemyCatalog;
    }

    /// <summary>비용과 마릿수만으로 한 세트를 만들 수 있는 분대를 조회합니다. 자동 추첨의 해금과 역할 조건은 적용하지 않습니다.</summary>
    /// <param name="spawnBudget">한 세트에 쓸 수 있는 최대 비용입니다.</param>
    /// <param name="maxCount">한 세트에 포함할 수 있는 최대 마릿수입니다.</param>
    /// <returns>두 한도를 모두 충족한 분대 목록입니다. 카탈로그가 없으면 빈 목록입니다.</returns>
    public IReadOnlyList<EnemySquadPreset> GetSpawnablePresets(int spawnBudget, int maxCount)
    {
        var candidates = new List<EnemySquadPreset>();

        if (!HasCatalog || spawnBudget <= 0 || maxCount <= 0)
            return candidates;

        foreach (EnemySquadPreset preset in _squadCatalog.Presets)
            if (TryGetPresetCostWithinLimits(preset, spawnBudget, maxCount, out _))
                candidates.Add(preset);

        return candidates;
    }

    /// <summary>한 세트가 두 한도에 모두 들어가는지 확인하고, 배분과 추첨에서 재사용할 비용을 구합니다.</summary>
    /// <param name="preset">검사할 분대입니다.</param>
    /// <param name="spawnBudget">전체 비용 한도입니다.</param>
    /// <param name="maxCount">전체 마릿수 한도입니다.</param>
    /// <param name="costPerSet">분대 한 세트를 생성하는 비용입니다. 검사에 성공한 경우에만 사용합니다.</param>
    /// <returns>구성이 유효하고 한 세트를 생산할 수 있으면 true입니다.</returns>
    private bool TryGetPresetCostWithinLimits(EnemySquadPreset preset, int spawnBudget, int maxCount, out int costPerSet)
    {
        costPerSet = 0;
        return preset != null && preset.TryReadComposition(_enemyCatalog, out int enemiesPerSet, out costPerSet) &&
               enemiesPerSet <= maxCount && costPerSet > 0 && costPerSet <= spawnBudget;
    }

    /// <summary>
    /// 자동 생산이 허용된 분대 중 해금 조건과 요청 한도를 충족한 후보로만 지역별 예산을 배분하고 추첨합니다.
    /// 환경 규칙이 지정한 분대도 잠겨 있으면 다른 분대로 대체하지 않고 거절 사유를 남깁니다.
    /// </summary>
    /// <param name="request">이번 자동 편성에 사용할 해금 목록과 예산, 마릿수 상한입니다.</param>
    /// <param name="spawnPoints">전장과 점유 상태를 검사한 스폰 지점 후보입니다.</param>
    /// <param name="snapshot">지역 구분과 셀 수용량을 판단할 전장 정보입니다.</param>
    /// <param name="targetPositions">같은 타깃 셀을 향하는 지점끼리 예산을 공유하기 위한 지점별 타깃 위치입니다.</param>
    /// <param name="targetAttackTypes">추첨 결과와 함께 기록할 지점별 타깃 공격 유형입니다.</param>
    /// <param name="totalEnemyCount">주변 병력 비중을 계산할 때 기준이 되는 전체 적 수입니다.</param>
    /// <param name="playerPositions">주변 플레이어 수를 집계할 현재 위치 목록입니다.</param>
    /// <param name="settings">배분, 수용량과 추첨 가중치 설정입니다.</param>
    /// <param name="random">역할과 분대 추첨에 사용하는 난수원입니다. 모든 분대가 잠겨 있으면 사용하지 않습니다.</param>
    /// <param name="instructions">선택한 분대의 지점별 생성 명령입니다. 실패하면 빈 목록입니다.</param>
    /// <param name="onSelected">추첨할 때마다 해당 지점에서 선택 가능했던 후보와 결과를 전달할 콜백입니다.</param>
    /// <param name="environment">요청에 연결된 날씨와 시간대입니다.</param>
    /// <param name="environmentProfile">현재 환경에 맞게 후보 분대와 마릿수를 제한할 규칙입니다.</param>
    /// <param name="targetDefenses">자동 편성에서 예산 배분과 분대 추첨이 공유하는 지점별 목표 방어 정보입니다.</param>
    /// <param name="captureTrend">전략 유지와 재사용 제한에 사용할 매치 시계입니다. 생략 시 요청 간 타이머를 유지하지 않습니다.</param>
    /// <returns>한 세트 이상 배치할 수 있으면 true입니다.</returns>
    public bool TryPlan(AreaSpawnPlanRequest request,
        IReadOnlyList<SpatialSpawnCandidate> spawnPoints, BattlefieldSpatialSnapshot snapshot,
        IReadOnlyDictionary<string, BattlefieldPoint> targetPositions,
        IReadOnlyDictionary<string, TargetAttackType> targetAttackTypes,
        int totalEnemyCount,
        IReadOnlyList<BattlefieldPoint> playerPositions,
        SquadSelectionSettings settings, IRandomSource random,
        out IReadOnlyList<SpawnInstruction> instructions,
        Action<string, SpawnAreaContext, IReadOnlyList<EnemySquadPreset>, EnemySquadPreset> onSelected = null,
        MatchEnvironmentSnapshot environment = null, EncounterEnvironmentProfile environmentProfile = null,
        IReadOnlyDictionary<string, SpawnTargetDefense> targetDefenses = null, RegionCaptureTrend captureTrend = default)
    {
        instructions = Array.Empty<SpawnInstruction>();
        ResetPlanningDiagnostics(environment);
        string requiredSquadOrder = null;
        if (environment != null && (snapshot == null || environment.MatchId != snapshot.MatchId)) return false;
        if (environmentProfile != null)
        {
            request = environmentProfile.Select(request, environment, out requiredSquadOrder, out string policy);
            LastEnvironmentPolicy = policy;
            if (!ValidateEnvironmentOverride(requiredSquadOrder)) return false;
        }
        if (!HasCatalog || request.SpawnBudget <= 0 || request.MaxCount <= 0 ||
            snapshot?.Grid == null || spawnPoints == null || targetPositions == null || targetAttackTypes == null ||
            totalEnemyCount < 0 ||
            playerPositions == null || settings == null || !settings.IsValid ||
            random == null || !random.IsAvailable)
            return false;

        // [자동 편성 후보 선정]
        // 잠긴 분대가 지역별 최소 비용이나 역할별 추첨 확률에 영향을 주지 않도록 배분 전에 제외합니다.
        var eligiblePresets = new List<EnemySquadPreset>();
        var costPerSetByPreset = new Dictionary<EnemySquadPreset, int>();
        bool hasLockedCandidate = false;
        bool hasUnlockedCandidate = false;
        foreach (EnemySquadPreset preset in _squadCatalog.Presets)
        {
            if (preset.ExcludeFromProduction) continue;
            if (!string.IsNullOrWhiteSpace(requiredSquadOrder) && preset.SquadOrder != requiredSquadOrder) continue;
            if (preset.SelectionWeight <= 0 ||
                !Enum.IsDefined(typeof(EnemySquadRole), preset.Role) || settings.GetRoleWeight(preset.Role) <= 0)
                continue;

            // 지역별 최소 비용을 계산하기 전에 잠긴 분대를 제외합니다. 환경이 지정한 분대도 같은 검사를 거칩니다.
            if (request.UnlockedSquads != null && !request.UnlockedSquads.Contains(preset))
            {
                hasLockedCandidate = true;
                continue;
            }
            hasUnlockedCandidate = true;
            if (!TryGetPresetCostWithinLimits(preset, request.SpawnBudget, request.MaxCount, out int costPerSet)) continue;
            eligiblePresets.Add(preset);
            costPerSetByPreset.Add(preset, costPerSet);
        }
        if (eligiblePresets.Count == 0)
        {
            // 해금된 후보가 예산이나 마릿수 때문에 탈락했다면 중간보스 처치가 원인이라고 안내하지 않습니다.
            if (hasLockedCandidate && !hasUnlockedCandidate)
                LastRejectionReason = "현재 중간보스 처치 단계에서 해금된 자동 편성 후보가 없습니다.";
            return false;
        }

        // 카탈로그 등록 순서가 달라도 같은 난수로 같은 분대를 추첨할 수 있도록 명령 ID 순으로 정렬합니다.
        eligiblePresets.Sort((left, right) => StringComparer.Ordinal.Compare(left.SquadOrder, right.SquadOrder));

        // [지역별 예산 배분]
        // 요청에 배분 결과가 없으면 가장 저렴한 세트 비용과 전략별 최소 예산을 고려해 지역 예산을 나눕니다.
        var session = _spatialPolicy.BeginPlanning(snapshot, spawnPoints, settings);
        int GetMinimumCostForCapacity(int capacity)
        {
            int minimumCost = int.MaxValue;
            foreach (EnemySquadPreset preset in eligiblePresets)
                if (preset.TotalWeight <= capacity)
                    minimumCost = Math.Min(minimumCost, costPerSetByPreset[preset]);
            return minimumCost == int.MaxValue ? 0 : minimumCost;
        }
        // 사전에 배분된 지점 묶음은 목표 셀과 범위가 다를 수 있어 자동 판단 이력을 갱신하지 않습니다.
        var allocations = request.BudgetAllocations;
        if (allocations == null)
        {
            var areas = session.GetBudgetAreas(targetPositions, totalEnemyCount, playerPositions,
                GetMinimumCostForCapacity, targetDefenses);
            _strategy.Evaluate(areas, settings, snapshot.MatchId, captureTrend);
            allocations = SpawnBudgetPolicy.Allocate(request.SpawnBudget, areas, settings);
        }
        LastBudgetAllocations = allocations;

        // 같은 지역의 지점들은 하나의 잔액을 공유합니다. 배분받지 못한 지점에서는 생성할 수 없습니다.
        var allocationByPointId = new Dictionary<string, SpawnBudgetAllocation>(StringComparer.Ordinal);
        var remainingBudgetByAllocation = new Dictionary<SpawnBudgetAllocation, int>();
        foreach (SpawnBudgetAllocation allocation in allocations)
        {
            remainingBudgetByAllocation.Add(allocation, allocation.Budget);
            foreach (string pointId in allocation.SpawnPointIds) allocationByPointId.Add(pointId, allocation);
        }

        int remainingBudget = request.SpawnBudget;
        int remainingEnemyCount = request.MaxCount;
        int GetAvailableBudget(SpatialSpawnCandidate point)
        {
            return allocationByPointId.TryGetValue(point.Id, out SpawnBudgetAllocation allocation)
                ? Math.Min(remainingBudget, remainingBudgetByAllocation[allocation]) : 0;
        }

        // 예산과 남은 마릿수로 편성할 수 있는 가장 작은 세트의 크기를 공간 정책에 전달합니다.
        // 유효한 타깃이나 가능한 세트가 없으면 0을 반환해 해당 지점을 건너뜁니다.
        int GetMinimumEnemyCount(SpatialSpawnCandidate point)
        {
            if (!targetPositions.TryGetValue(point.Id, out BattlefieldPoint targetPosition) ||
                !snapshot.Grid.TryGetCellAt(targetPosition, out _))
                return 0;
            int budget = GetAvailableBudget(point);
            int minimumEnemyCount = int.MaxValue;
            foreach (EnemySquadPreset preset in eligiblePresets)
                if (costPerSetByPreset[preset] <= budget && preset.TotalWeight <= remainingEnemyCount)
                    minimumEnemyCount = Math.Min(minimumEnemyCount, preset.TotalWeight);
            return minimumEnemyCount == int.MaxValue ? 0 : minimumEnemyCount;
        }

        // [집중 돌파 우선 배치]
        // 지역 예산만 예약하면 다른 지역이 먼저 요청 마릿수나 공유 출현 셀의 자리를 모두 소진할 수 있습니다.
        // 대표 시설의 위치가 같은 지점끼리는 기존 부하와 전선 거리 기준으로 분산합니다.
        var breakthrough = allocations.FirstOrDefault(a => a.Strategy == EncounterStrategy.Breakthrough);
        BattlefieldPoint? priorityTarget = null;
        if (breakthrough != null)
        {
            string id = EncounterStrategyPolicy.SelectRepresentativePoint(breakthrough.SpawnPointIds, targetDefenses, settings.strategy);
            if (id != null && targetPositions.TryGetValue(id, out var position)) priorityTarget = position;
        }

        int GetBreakthroughMinimum(SpatialSpawnCandidate candidate)
            => allocationByPointId.TryGetValue(candidate.Id, out var region) && region == breakthrough
                ? GetMinimumEnemyCount(candidate) : 0;

        int GetRepresentativeMinimum(SpatialSpawnCandidate candidate)
            => targetPositions.TryGetValue(candidate.Id, out var target) && target.Equals(priorityTarget.Value)
                ? GetBreakthroughMinimum(candidate) : 0;

        bool TrySelectPoint(int plannedSets, out SpatialSpawnCandidate next)
        {
            // 매번 셀의 잔여 용량을 다시 검사합니다. 대표 시설 방향이 막히면 돌파 지역의 다른 지점까지 시도합니다.
            if (plannedSets < 2 && breakthrough != null)
            {
                if (priorityTarget.HasValue && session.TryGetNextPoint(GetRepresentativeMinimum, out next)) return true;
                if (session.TryGetNextPoint(GetBreakthroughMinimum, out next)) return true;
            }
            // 두 세트를 채웠거나 더 이상 돌파할 수 없으면 남은 모든 지점을 같은 공간 규칙으로 비교합니다.
            return session.TryGetNextPoint(GetMinimumEnemyCount, out next);
        }

        // [지점별 분대 추첨]
        // 한 세트를 배치할 때마다 전체 예산과 지역 잔액을 함께 차감하고 다음 지점을 고르기 전에 셀 수용량을 예약합니다.
        var plannedInstructions = new List<SpawnInstruction>();
        var affordablePresets = new List<EnemySquadPreset>(eligiblePresets.Count);
        while (remainingBudget > 0 && remainingEnemyCount > 0 &&
               TrySelectPoint(plannedInstructions.Count, out SpatialSpawnCandidate point))
        {
            affordablePresets.Clear();
            int budget = GetAvailableBudget(point);
            foreach (EnemySquadPreset preset in eligiblePresets)
                if (costPerSetByPreset[preset] <= budget && preset.TotalWeight <= remainingEnemyCount)
                    affordablePresets.Add(preset);

            TargetAttackType attackType = targetAttackTypes.TryGetValue(point.Id, out TargetAttackType knownType)
                ? knownType : TargetAttackType.Unknown;
            var allocation = allocationByPointId[point.Id];
            SpawnAreaContext area = session.GetAreaContext(
                point, targetPositions[point.Id], totalEnemyCount, playerPositions, attackType, targetDefenses)
                .WithStrategy(allocation.Strategy);

            // 예산이 최소 기준을 넘더라도 비싼 한 세트가 요청 마릿수나 마지막 자리를 전부 쓰지 않도록 합니다.
            // 두 세트를 넣을 수 없는 경우에는 기존 후보를 그대로 사용합니다.
            if (allocation == breakthrough && plannedInstructions.Count == 0)
            {
                PreferTwoSquads(affordablePresets, costPerSetByPreset, budget, remainingEnemyCount,
                    settings.maxEnemiesPerCell - area.CellEnemyCount, session.GetOtherCellCapacity(point, allocation.SpawnPointIds));
            }

            // 더 뽑을 분대가 없으면 앞서 배치한 세트만 반환합니다.
            if (!SquadSelectionPolicy.TrySelect(affordablePresets, area, settings, random, out EnemySquadPreset selectedPreset))
                break;

            onSelected?.Invoke(point.Id, area, affordablePresets, selectedPreset);

            var enemies = new List<EnemySpawnEntry>(selectedPreset.Composition.Count);
            foreach (EnemySquadCompositionEntry entry in selectedPreset.Composition)
                enemies.Add(new EnemySpawnEntry(entry.EnemyId, entry.Weight));
            plannedInstructions.Add(new SpawnInstruction(selectedPreset.SquadOrder, point.Id, enemies,
                targetRule: selectedPreset.TargetRule));

            remainingBudget -= costPerSetByPreset[selectedPreset];
            remainingEnemyCount -= selectedPreset.TotalWeight;
            remainingBudgetByAllocation[allocation] -= costPerSetByPreset[selectedPreset];
            session.Reserve(point, selectedPreset.TotalWeight);
        }
        LastCandidates = session.GetObservations();
        instructions = plannedInstructions.AsReadOnly();
        return plannedInstructions.Count > 0;
    }

    /// <summary>집중 돌파에서 두 분대를 배치할 여유가 있으면 두 번째 분대 몫을 남기는 첫 후보만 추첨에 전달합니다.</summary>
    /// <param name="candidates">해금과 예산 검사를 통과한 첫 분대 후보입니다. 두 세트가 불가능하면 원래 후보를 유지합니다.</param>
    /// <param name="costs">프리셋별 한 세트의 비용입니다.</param>
    /// <param name="budget">지역에서 사용할 수 있는 잔액입니다.</param>
    /// <param name="remainingCount">요청 전체에서 더 생성할 수 있는 마릿수입니다.</param>
    /// <param name="capacity">첫 출현 셀에 남은 자리 수입니다.</param>
    /// <param name="otherCapacity">같은 목표를 향하는 다른 출현 셀 하나에 남은 최대 자리 수입니다.</param>
    private static void PreferTwoSquads(List<EnemySquadPreset> candidates, Dictionary<EnemySquadPreset, int> costs,
        int budget, int remainingCount, int capacity, int otherCapacity)
    {
        // 동일 프리셋의 반복 배치도 허용합니다. 후보 순서를 유지하고 가능성 확인에는 난수를 소비하지 않습니다.
        var eligible = new List<EnemySquadPreset>();
        foreach (var first in candidates)
        {
            if (first.TotalWeight > capacity) continue;
            int nextCapacity = Math.Min(remainingCount - first.TotalWeight, Math.Max(capacity - first.TotalWeight, otherCapacity));
            foreach (var second in candidates)
            {
                if (costs[second] > budget - costs[first] || second.TotalWeight > nextCapacity) continue;
                eligible.Add(first);
                break;
            }
        }
        if (eligible.Count == 0) return;
        candidates.Clear();
        candidates.AddRange(eligible);
    }

    /// <summary>
    /// 전장 정보가 없는 고정 편성 요청에서는 생성 가능한 지점에 세트를 균등하게 배분합니다.
    /// </summary>
    /// <param name="request">직접 지정한 분대와 마릿수 및 비용 한도입니다.</param>
    /// <param name="spawnPoints">현재 생성 가능한 지점을 조회할 레지스트리입니다.</param>
    /// <param name="instructions">지점별로 나눈 생성 명령입니다. 실패하면 빈 목록입니다.</param>
    /// <returns>한 세트 이상을 배정하면 true입니다.</returns>
    public bool TryPlan(
        FixedPresetSpawnRequest request,
        SpawnPointRegistry spawnPoints,
        out IReadOnlyList<SpawnInstruction> instructions)
    {
        return TryPlan(request, spawnPoints, null, null, null, out instructions);
    }

    /// <summary>환경 규칙 없이 고정 분대를 배치합니다. 전장 정보가 있으면 셀별 적 수와 생성 이력을 반영합니다.</summary>
    /// <param name="request">직접 지정한 분대와 마릿수 및 비용 한도입니다.</param>
    /// <param name="spawnPoints">현재 생성 가능한 지점을 조회할 레지스트리입니다.</param>
    /// <param name="snapshot">요청 시점의 전장 정보입니다. 없으면 균등 배분합니다.</param>
    /// <param name="instructions">지점별 생성 명령입니다. 실패하면 빈 목록입니다.</param>
    /// <returns>한 세트 이상을 배정하면 true입니다.</returns>
    public bool TryPlan(
        FixedPresetSpawnRequest request,
        SpawnPointRegistry spawnPoints,
        BattlefieldSpatialSnapshot snapshot,
        out IReadOnlyList<SpawnInstruction> instructions)
    {
        return TryPlan(request, spawnPoints, snapshot, null, null, out instructions);
    }

    /// <summary>호스트가 전달한 환경에 맞춰 고정 분대와 마릿수 상한을 조정한 뒤 생성 가능한 지점에 배분합니다.</summary>
    /// <param name="request">해금 조건을 적용하지 않을 고정 분대와 생산 한도입니다.</param>
    /// <param name="points">현재 생성 가능한 지점을 조회할 레지스트리입니다.</param>
    /// <param name="battlefield">지점별 배치에 사용할 전장 정보입니다. 환경을 지정하면 같은 매치의 전장이 필요합니다.</param>
    /// <param name="environment">요청 시점의 날씨와 시간대입니다.</param>
    /// <param name="profile">분대와 마릿수를 조정할 환경 규칙입니다. 없으면 원래 요청을 사용합니다.</param>
    /// <param name="instructions">지점별 생성 명령입니다. 실패하면 빈 목록입니다.</param>
    /// <returns>환경 검사를 통과하고 한 세트 이상을 배정하면 true입니다.</returns>
    public bool TryPlan(FixedPresetSpawnRequest request, SpawnPointRegistry points, BattlefieldSpatialSnapshot battlefield,
        MatchEnvironmentSnapshot environment, EncounterEnvironmentProfile profile, out IReadOnlyList<SpawnInstruction> instructions)
    {
        instructions = Array.Empty<SpawnInstruction>();
        ResetPlanningDiagnostics(environment);
        if (environment != null && (battlefield == null || environment.MatchId != battlefield.MatchId))
            return false;
        if (!TryApplyFixedEnvironment(ref request, environment, profile)) return false;
        return TryBuildInstructions(request, points, battlefield, out instructions);
    }

    /// <summary>지정한 위치에 고정 분대를 배치합니다. 일반 스폰 예산과 환경 규칙을 적용하고 해금 검사는 건너뜁니다.</summary>
    /// <param name="request">지정한 분대와 마릿수 및 비용 한도입니다.</param>
    /// <param name="points">등록된 지점을 지정했을 때 해당 지점의 생성 가능 여부를 조회합니다.</param>
    /// <param name="battlefield">지정한 좌표가 속한 셀과 기존 적 수를 확인할 전장 정보입니다.</param>
    /// <param name="environment">전장과 같은 매치의 날씨와 시간대입니다.</param>
    /// <param name="profile">분대와 마릿수 상한을 조정할 환경 규칙입니다.</param>
    /// <param name="placement">배치를 허용할 등록 지점 또는 월드 영역입니다.</param>
    /// <param name="instructions">지정한 위치에 배정한 생성 명령입니다. 실패하면 빈 목록입니다.</param>
    /// <returns>한 세트 이상을 지정한 위치에 배정하면 true입니다.</returns>
    public bool TryPlanOrigin(FixedPresetSpawnRequest request, SpawnPointRegistry points, BattlefieldSpatialSnapshot battlefield,
        MatchEnvironmentSnapshot environment, EncounterEnvironmentProfile profile, EncounterSpawnPlacement placement,
        out IReadOnlyList<SpawnInstruction> instructions)
    {
        instructions = Array.Empty<SpawnInstruction>();
        ResetPlanningDiagnostics(environment);
        if (battlefield == null || placement == null || (environment != null && environment.MatchId != battlefield.MatchId)) return false;
        if (!TryApplyFixedEnvironment(ref request, environment, profile)) return false;
        if (!TryReadPreset(request, out var preset, out int countPerSet, out int sets)) return false;
        return TryPlacePreset(preset, sets, countPerSet, points, battlefield, placement, out instructions);
    }

    /// <summary>호스트가 확정한 이벤트 분대를 즉시 배치할 수 있는지 검사합니다. 일반 예산, 환경에 따른 분대 교체와 해금 조건은 적용하지 않습니다.</summary>
    /// <param name="squadOrder">이벤트에서 지정한 분대 명령 ID입니다.</param>
    /// <param name="sets">이벤트가 요청한 세트 수입니다. 1 이상이어야 하며 자동 편성의 셀별 마릿수 상한은 적용하지 않습니다.</param>
    /// <param name="points">등록된 지점을 지정했을 때 해당 지점의 생성 가능 여부를 조회합니다.</param>
    /// <param name="battlefield">요청 위치가 속한 셀과 기존 적 수를 확인할 전장 정보입니다.</param>
    /// <param name="context">호스트가 전달한 원래 위치 요청과 해석된 배치, 매치 및 환경 정보입니다.</param>
    /// <param name="eventCandidates">Processor가 이번 요청에서 추린 일반 스폰 지점입니다. 자동 위치일 때만 사용합니다.</param>
    /// <param name="instructions">자동 위치이면 후보 순서를 담은 명령 하나를, 지정 위치이면 기존 배치별 명령을 반환합니다.</param>
    /// <param name="completionPolicy">전원 생성은 모든 구성원을 한 명령으로 처리하는 자동 위치에서만 허용합니다.</param>
    /// <returns>즉시 배치할 명령을 만들면 true입니다. 위치가 유효하지 않거나 후보가 없으면 빈 목록과 false를 반환합니다.</returns>
    internal bool TryPlanEventPreset(string squadOrder, int sets, SpawnPointRegistry points, BattlefieldSpatialSnapshot battlefield,
        EncounterExecutionContext context, IReadOnlyList<SpatialSpawnCandidate> eventCandidates,
        out IReadOnlyList<SpawnInstruction> instructions, SpawnCompletionPolicy completionPolicy = SpawnCompletionPolicy.AllowPartial)
    {
        instructions = Array.Empty<SpawnInstruction>();
        ResetPlanningDiagnostics(context?.Environment);
        if (battlefield?.Grid == null || context == null || context.MatchId != battlefield.MatchId ||
            context.Origin.Delivery != SpawnDeliveryMode.Immediate) return false;

        // 호스트가 지정 위치를 해석하지 못한 경우에 임의의 일반 지점으로 바뀌지 않도록 원래 요청과 대조합니다.
        var placement = context.Placement;
        bool automatic = context.Origin.Kind == SpawnOriginKind.Automatic;
        if (automatic && (placement != null || eventCandidates == null)) return false;
        if (!automatic && (completionPolicy != SpawnCompletionPolicy.AllowPartial || placement == null ||
            placement.Origin.GetPayloadKey() != context.Origin.GetPayloadKey())) return false;

        if (sets <= 0) return false;
        if (!TryGetPreset(squadOrder, out var preset) ||
            !preset.TryReadComposition(_enemyCatalog, out int countPerSet, out _) ||
            sets > int.MaxValue / countPerSet) return false;

        if (!automatic)
            return TryPlacePreset(preset, sets, countPerSet, points, battlefield, placement, out instructions);

        // [이벤트 자동 위치 선정]
        // 요청한 세트 전체를 같은 지점에 생성합니다. 대체 지점마다 별도 명령을 만들면 같은 분대가 여러 번 생성됩니다.
        var session = _spatialPolicy.BeginPlanning(battlefield, eventCandidates, null);
        var orderedIds = session.PlanEventSpawnPoints(sets, countPerSet);
        LastCandidates = session.GetObservations();
        if (orderedIds.Count == 0)
        {
            LastRejectionReason = "이벤트 분대를 배치할 수 있는 일반 스폰 지점이 없습니다.";
            return false;
        }

        var entries = new List<EnemySpawnEntry>();
        foreach (var entry in preset.Composition)
            entries.Add(new EnemySpawnEntry(entry.EnemyId, entry.Weight * sets));
        instructions = new[] { new SpawnInstruction(preset.SquadOrder, entries, orderedIds, preset.TargetRule, completionPolicy) };
        return true;
    }

    /// <summary>고정 편성의 완전한 세트를 현재 전장과 요청한 위치에 배치합니다.</summary>
    private bool TryPlacePreset(EnemySquadPreset preset, int sets, int countPerSet, SpawnPointRegistry points,
        BattlefieldSpatialSnapshot battlefield, EncounterSpawnPlacement placement, out IReadOnlyList<SpawnInstruction> instructions)
    {
        instructions = Array.Empty<SpawnInstruction>();
        var candidates = new List<SpatialSpawnCandidate>();
        var areas = new Dictionary<string, SpawnArea>(StringComparer.Ordinal);
        bool authored = placement.Origin.Kind == SpawnOriginKind.AuthoredPoint;
        if (authored)
        {
            if (points == null || !points.TryGetSpawnPoint(placement.Origin.PointId.Value, out var point) || !point.CanSpawnEnemies) return false;
            candidates.Add(new SpatialSpawnCandidate(point.SpawnPointId, new BattlefieldPoint(point.Position.x, point.Position.y)));
        }
        else
        {
            var area = placement.Area; var grid = battlefield.Grid.Configuration;
            double left = Math.Max(grid.MinimumX, area.Center.X - area.Width / 2), right = Math.Min(grid.MaximumX, area.Center.X + area.Width / 2);
            double bottom = Math.Max(grid.MinimumY, area.Center.Y - area.Height / 2), top = Math.Min(grid.MaximumY, area.Center.Y + area.Height / 2);
            // Grid의 최댓값은 마지막 셀에 속합니다. 별도 나눗셈은 점/선 요청에서 서로 다른 경계를 만들 수 있습니다.
            if (right < left || top < bottom ||
                !grid.TryMapPoint(new BattlefieldPoint(left, bottom), out int x0, out int y0) ||
                !grid.TryMapPoint(new BattlefieldPoint(right, top), out int x1, out int y1)) return false;
            if ((long)(x1 - x0 + 1) * (y1 - y0 + 1) > 4096) return false;
            for (int y = y0; y <= y1; y++) for (int x = x0; x <= x1; x++)
            {
                double minX = Math.Max(left, grid.MinimumX + x * grid.CellWidth), maxX = Math.Min(right, grid.MinimumX + (x + 1) * grid.CellWidth);
                double minY = Math.Max(bottom, grid.MinimumY + y * grid.CellHeight), maxY = Math.Min(top, grid.MinimumY + (y + 1) * grid.CellHeight);
                if ((area.Width > 0 && maxX <= minX) || (area.Height > 0 && maxY <= minY)) continue;
                string key = $"world-cell/{x}/{y}";
                var clipped = new SpawnArea(new BattlefieldPoint((minX + maxX) / 2, (minY + maxY) / 2), maxX - minX, maxY - minY, area.VisualZ);
                areas.Add(key, clipped); candidates.Add(new SpatialSpawnCandidate(key, clipped.Center));
            }
        }
        var allocations = _spatialPolicy.Allocate(battlefield, candidates, sets, countPerSet, out var decisions);
        LastCandidates = decisions;
        var plans = new List<SpawnInstruction>();
        foreach (var allocation in allocations)
        {
            if (allocation.Sets == 0) continue;
            var entries = new List<EnemySpawnEntry>();
            foreach (var entry in preset.Composition) entries.Add(new EnemySpawnEntry(entry.EnemyId, entry.Weight * allocation.Sets));
            plans.Add(new SpawnInstruction(preset.SquadOrder, authored ? allocation.SpawnPointId : "",
                entries, authored ? placement : new EncounterSpawnPlacement(placement.Origin, areas[allocation.SpawnPointId]),
                preset.TargetRule));
        }
        instructions = plans.AsReadOnly(); return plans.Count > 0;
    }

    /// <summary>이전 요청의 후보, 배분 결과와 실패 사유가 이번 요청의 진단에 섞이지 않도록 편성 전에 초기화합니다.</summary>
    /// <param name="environment">이번 요청의 환경 정보입니다. 환경이 없으면 null입니다.</param>
    private void ResetPlanningDiagnostics(MatchEnvironmentSnapshot environment)
    {
        LastCandidates = Array.Empty<SpawnDecisionSnapshot.Candidate>();
        LastBudgetAllocations = Array.Empty<SpawnBudgetAllocation>();
        LastEnvironment = environment;
        LastEnvironmentPolicy = "neutral";
        LastRejectionReason = null;
    }

    private bool TryApplyFixedEnvironment(ref FixedPresetSpawnRequest request, MatchEnvironmentSnapshot environment,
        EncounterEnvironmentProfile profile)
    {
        if (profile == null) return true;
        request = profile.Select(request, environment, out string presetOverride, out string policy);
        LastEnvironmentPolicy = policy;
        return ValidateEnvironmentOverride(presetOverride);
    }

    /// <summary>자동 생산에서 제외한 분대를 환경 규칙으로 강제 지정하면 거절 사유를 기록하고 편성을 중단합니다.</summary>
    /// <param name="presetOverride">환경 규칙에서 지정한 분대 명령 ID입니다.</param>
    /// <returns>생산 제외 설정에 위배되지 않으면 true입니다. 이후 편성 단계에서 분대의 존재 여부를 확인하고 자동 편성에만 해금 조건을 적용합니다.</returns>
    private bool ValidateEnvironmentOverride(string presetOverride)
    {
        if (string.IsNullOrEmpty(presetOverride) || !TryGetPreset(presetOverride, out var preset) || !preset.ExcludeFromProduction)
            return true;
        LastRejectionReason = $"Encounter environment rule '{LastEnvironmentPolicy}' cannot set presetOverride to '{presetOverride}': this preset is excluded from production.";
        return false;
    }

    /// <summary>
    /// 고정 편성의 구성과 비용을 검사하고 예산·마릿수 안에 들어가는 완전한 세트 수를 구합니다.
    /// </summary>
    /// <param name="request">고정 분대의 명령 ID와 마릿수·비용 한도입니다.</param>
    /// <param name="preset">카탈로그에서 찾은 분대입니다.</param>
    /// <param name="countPerSet">한 세트에 포함되는 적의 수입니다.</param>
    /// <param name="sets">두 한도에서 허용되는 최대 세트 수입니다.</param>
    /// <returns>지정한 분대를 한 세트 이상 구성할 수 있으면 true입니다.</returns>
    private bool TryReadPreset(FixedPresetSpawnRequest request, out EnemySquadPreset preset, out int countPerSet, out int sets)
    {
        preset = null;
        countPerSet = 0;
        sets = 0;
        if (string.IsNullOrWhiteSpace(request.SquadOrder) || request.MaxCount <= 0 || request.SpawnBudget <= 0 ||
            !TryGetPreset(request.SquadOrder, out preset) ||
            !preset.TryReadComposition(_enemyCatalog, out countPerSet, out int costPerSet) || costPerSet <= 0)
            return false;

        sets = Math.Min(request.MaxCount / countPerSet, request.SpawnBudget / costPerSet);
        return sets > 0;
    }

    /// <summary>
    /// 고정 편성은 점령되거나 비활성화된 지점을 제외하고, 예산과 마릿수 한도를 충족하는 완전한 세트만 배치합니다.
    /// </summary>
    /// <param name="spawnRequest">분대 명령과 전체 마릿수 및 비용 한도입니다.</param>
    /// <param name="spawnPoints">현재 생성 가능한 지점을 조회할 레지스트리입니다.</param>
    /// <param name="snapshot">셀별 적 수와 생성 이력을 확인할 전장 정보입니다. 없으면 균등 배분합니다.</param>
    /// <param name="instructions">지점별로 배정한 생성 명령입니다. 실패하면 빈 목록입니다.</param>
    /// <returns>한 지점에라도 한 세트 이상을 배정하면 true입니다.</returns>
    private bool TryBuildInstructions(
        FixedPresetSpawnRequest spawnRequest,
        SpawnPointRegistry spawnPoints,
        BattlefieldSpatialSnapshot snapshot,
        out IReadOnlyList<SpawnInstruction> instructions)
    {
        instructions = Array.Empty<SpawnInstruction>();
        var observations = new List<SpawnDecisionSnapshot.Candidate>();
        LastBudgetAllocations = Array.Empty<SpawnBudgetAllocation>();
        LastCandidates = observations.AsReadOnly();
        if (spawnPoints != null)
            foreach (SpawnPoint point in spawnPoints.GetRegisteredSpawnPoints())
                if (point != null && (!point.CanSpawnEnemies || string.IsNullOrWhiteSpace(point.SpawnPointId)))
                    observations.Add(new SpawnDecisionSnapshot.Candidate(point.SpawnPointId,
                        new BattlefieldPoint(point.Position.x,point.Position.y),-1,-1,0,0,0,false,
                        !point.isActiveAndEnabled ? "Inactive point" : !point.CanSpawnEnemies ? "Spawn disabled / captured" : "Missing ID"));

        if (spawnPoints == null || !TryReadPreset(spawnRequest, out var squadPreset, out int countPerSet, out int totalSets))
            return false;

        IReadOnlyList<SpawnPoint> availablePoints = spawnPoints.GetAvailableSpawnPoints();
        if (availablePoints.Count == 0)
            return false;

        IReadOnlyList<SpatialSpawnAllocation> allocations;
        if (snapshot != null)
        {
            var candidates = new List<SpatialSpawnCandidate>(availablePoints.Count);
            foreach (SpawnPoint point in availablePoints)
                candidates.Add(new SpatialSpawnCandidate(
                    point.SpawnPointId,
                    new BattlefieldPoint(point.Position.x, point.Position.y)));
            allocations = _spatialPolicy.Allocate(snapshot, candidates, totalSets, countPerSet, out var evaluated);
            observations.AddRange(evaluated);
        }
        else
        {
            // 전장 정보가 없는 독립 테스트에서는 세트를 균등하게 나누고 남은 세트는 앞 지점부터 하나씩 배정합니다.
            int setsPerPoint = totalSets / availablePoints.Count;
            int extraSets = totalSets % availablePoints.Count;
            var evenlyDistributed = new List<SpatialSpawnAllocation>();
            for (int index = 0; index < availablePoints.Count; index++)
                evenlyDistributed.Add(new SpatialSpawnAllocation(
                    availablePoints[index].SpawnPointId,
                    setsPerPoint + (index < extraSets ? 1 : 0)));
            allocations = evenlyDistributed;
        }

        List<SpawnInstruction> planned = new();
        foreach (SpatialSpawnAllocation allocation in allocations)
        {
            if (allocation.Sets == 0)
                continue;

            List<EnemySpawnEntry> enemies = new(squadPreset.Composition.Count);
            foreach (EnemySquadCompositionEntry entry in squadPreset.Composition)
                enemies.Add(new EnemySpawnEntry(entry.EnemyId, entry.Weight * allocation.Sets));

            planned.Add(new SpawnInstruction(
                spawnRequest.SquadOrder,
                allocation.SpawnPointId,
                enemies,
                targetRule: squadPreset.TargetRule));
        }

        instructions = planned.AsReadOnly();
        return planned.Count > 0;
    }

    private bool TryGetPreset(string squadOrder, out EnemySquadPreset squadPreset)
    {
        squadPreset = null;
        return _squadCatalog != null &&
               _squadCatalog.TryGetPreset(squadOrder, out squadPreset);
    }
}
