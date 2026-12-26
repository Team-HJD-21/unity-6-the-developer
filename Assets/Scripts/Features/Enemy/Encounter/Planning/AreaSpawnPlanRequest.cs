// [자동 편성 요청]
// EncounterPlanner가 일반 스폰을 계획할 때 현재 점유율과 생산 한도를 한 요청에 담아 SpawnCompositionPlanner에 전달합니다.
// 점유율은 이번 요청에서 해금할 분대를 결정하고, 예산과 마릿수 상한은 배치할 수 있는 세트 수를 제한합니다.
using System;
using System.Collections.Generic;

/// <summary>한 지역에서 예산을 공유하는 스폰 지점 묶음입니다. 어느 지점에서든 편성을 배정하면 지역 잔액이 줄어듭니다.</summary>
public sealed class SpawnBudgetAllocation
{
    public string Id { get; }
    public int Budget { get; }
    public IReadOnlyList<string> SpawnPointIds { get; }

    /// <summary>지역 예산과 이를 공유할 지점 목록을 확정합니다.</summary>
    /// <param name="id">요청 안에서 지역을 구분하는 ID입니다.</param>
    /// <param name="budget">이 지역에 배정한 생성 비용 한도입니다.</param>
    /// <param name="spawnPointIds">지역 예산을 사용할 수 있는 스폰 지점 ID 목록입니다.</param>
    /// <exception cref="ArgumentException">지역이나 지점 ID가 비어 있거나 같은 지점이 중복되었습니다.</exception>
    /// <exception cref="ArgumentNullException">지점 목록이 null입니다.</exception>
    /// <exception cref="ArgumentOutOfRangeException">지역 예산이 음수입니다.</exception>
    public SpawnBudgetAllocation(string id, int budget, IReadOnlyList<string> spawnPointIds)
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
        SpawnPointIds = orderedPointIds.AsReadOnly();
    }
}

/// <summary>자동 편성을 계획하는 시점의 점유율, 전체 생산 한도와 선택적 지역 예산을 보관합니다.</summary>
public readonly struct AreaSpawnPlanRequest
{
    public int SpawnBudget { get; }
    public int MaxCount { get; }
    /// <summary>점유 가능한 셀 중 현재 확보한 비율(0~1)입니다. 환경 규칙이 마릿수를 조정해도 이 비율은 유지합니다.</summary>
    public double CaptureRatio { get; }
    /// <summary>null이면 해금된 분대를 기준으로 지역 예산을 계산합니다. 지정하면 등록된 지점에만 해당 묶음 예산을 적용합니다.</summary>
    public IReadOnlyList<SpawnBudgetAllocation> BudgetAllocations { get; }

    /// <summary>이번 요청에만 적용할 편성 조건을 확정합니다. 점유율을 생략하면 처음부터 허용된 분대만 추첨합니다.</summary>
    /// <param name="spawnBudget">모든 지역에서 사용할 수 있는 총 생성 비용입니다.</param>
    /// <param name="maxCount">전체 생성 마릿수 상한입니다.</param>
    /// <param name="budgetAllocations">미리 지정한 지역별 예산입니다. 생략하면 Planner가 배분합니다.</param>
    /// <param name="captureRatio">요청 시점의 확정 점유율을 0~1 사이의 비율로 전달합니다.</param>
    /// <exception cref="ArgumentOutOfRangeException">점유율이 0~1 범위를 벗어나거나 유한한 수가 아닙니다.</exception>
    /// <exception cref="ArgumentException">지역 예산 목록에 null 항목이 있거나 지역 또는 지점 ID가 중복되었습니다.</exception>
    public AreaSpawnPlanRequest(int spawnBudget, int maxCount,
        IReadOnlyList<SpawnBudgetAllocation> budgetAllocations = null, double captureRatio = 0d)
    {
        if (!double.IsFinite(captureRatio) || captureRatio < 0d || captureRatio > 1d)
            throw new ArgumentOutOfRangeException(nameof(captureRatio));
        CaptureRatio = captureRatio;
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
