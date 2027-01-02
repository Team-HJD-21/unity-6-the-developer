// [자동 편성 요청]
// EncounterPlanner가 자동 편성 시점의 해금 목록과 생산 한도를 한 요청에 담아 SpawnCompositionPlanner에 전달합니다.
using System;
using System.Collections.Generic;

/// <summary>한 지역에서 예산을 공유하는 스폰 지점 묶음입니다. 어느 지점에서든 편성을 배정하면 지역 잔액이 줄어듭니다.</summary>
public sealed class SpawnBudgetAllocation
{
    public string Id { get; }
    public int Budget { get; }
    /// <summary>배정 금액을 정할 때 사용한 전략을 해당 지역의 모든 지점에서 역할 추첨에 사용합니다.</summary>
    public EncounterStrategy Strategy { get; }
    public IReadOnlyList<string> SpawnPointIds { get; }

    /// <summary>지역 예산과 이를 공유할 지점 목록을 확정합니다.</summary>
    /// <param name="id">요청 안에서 지역을 구분하는 ID입니다.</param>
    /// <param name="budget">이 지역에 배정한 생성 비용 한도입니다.</param>
    /// <param name="spawnPointIds">지역 예산을 사용할 수 있는 스폰 지점 ID 목록입니다.</param>
    /// <param name="strategy">이 지역에 적용할 전략입니다. 수동 배분은 기본 압박을 사용합니다.</param>
    /// <exception cref="ArgumentException">지역이나 지점 ID가 비어 있거나 같은 지점이 중복되었습니다.</exception>
    /// <exception cref="ArgumentNullException">지점 목록이 null입니다.</exception>
    /// <exception cref="ArgumentOutOfRangeException">지역 예산이 음수입니다.</exception>
    public SpawnBudgetAllocation(string id, int budget, IReadOnlyList<string> spawnPointIds,
        EncounterStrategy strategy = EncounterStrategy.Pressure)
    {
        if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("A budget allocation ID is required.", nameof(id));
        if (budget < 0) throw new ArgumentOutOfRangeException(nameof(budget));
        if (spawnPointIds == null) throw new ArgumentNullException(nameof(spawnPointIds));
        var orderedPointIds = new List<string>(spawnPointIds.Count);
        var seenPointIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (string pointId in spawnPointIds)
        {
            if (string.IsNullOrWhiteSpace(pointId) || !seenPointIds.Add(pointId))
                throw new ArgumentException("Budget allocation point IDs must be valid and unique.", nameof(spawnPointIds));
            orderedPointIds.Add(pointId);
        }
        Id = id;
        Budget = budget;
        Strategy = strategy;
        SpawnPointIds = orderedPointIds.AsReadOnly();
    }
}

/// <summary>자동 편성의 허용 분대, 전체 생산 한도와 선택적 지역 예산을 보관합니다.</summary>
public readonly struct AreaSpawnPlanRequest
{
    public int SpawnBudget { get; }
    public int MaxCount { get; }
    /// <summary>현재 단계에서 허용된 분대입니다. null은 제한 없음, 빈 목록은 모두 잠긴 상태입니다.</summary>
    public IReadOnlyCollection<EnemySquadPreset> UnlockedSquads { get; }
    /// <summary>null이면 해금된 분대를 기준으로 지역 예산을 계산합니다. 지정하면 등록된 지점에만 해당 묶음 예산을 적용합니다.</summary>
    public IReadOnlyList<SpawnBudgetAllocation> BudgetAllocations { get; }

    /// <summary>이번 요청에서 모든 지역에 공통으로 적용할 편성 조건을 확정합니다.</summary>
    /// <param name="spawnBudget">모든 지역에서 사용할 수 있는 총 생성 비용입니다.</param>
    /// <param name="maxCount">전체 생성 마릿수 상한입니다.</param>
    /// <param name="budgetAllocations">미리 지정한 지역별 예산입니다. 생략하면 Planner가 배분합니다.</param>
    /// <param name="unlockedSquads">요청 시점의 누적 해금 목록입니다. 생략하면 스테이지별 제한을 적용하지 않습니다.</param>
    /// <exception cref="ArgumentException">지역 예산 목록에 null 항목이 있거나 지역 또는 지점 ID가 중복되었습니다.</exception>
    public AreaSpawnPlanRequest(int spawnBudget, int maxCount,
        IReadOnlyList<SpawnBudgetAllocation> budgetAllocations = null, IReadOnlyCollection<EnemySquadPreset> unlockedSquads = null)
    {
        UnlockedSquads = unlockedSquads;
        SpawnBudget = spawnBudget;
        MaxCount = maxCount;
        if (budgetAllocations == null)
        {
            BudgetAllocations = null;
            return;
        }
        var allocations = new List<SpawnBudgetAllocation>(budgetAllocations.Count);
        // 한 지점이 여러 지역 예산을 동시에 사용하지 않도록 요청 전체에서 중복을 검사합니다.
        var seenAllocationIds = new HashSet<string>(StringComparer.Ordinal);
        var assignedPointIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (SpawnBudgetAllocation allocation in budgetAllocations)
        {
            if (allocation == null || !seenAllocationIds.Add(allocation.Id))
                throw new ArgumentException("Budget allocation IDs must be valid and unique.", nameof(budgetAllocations));
            foreach (string pointId in allocation.SpawnPointIds)
                if (!assignedPointIds.Add(pointId))
                    throw new ArgumentException("A spawn point cannot share multiple budget allocations.", nameof(budgetAllocations));
            allocations.Add(allocation);
        }
        BudgetAllocations = allocations.AsReadOnly();
    }
}
