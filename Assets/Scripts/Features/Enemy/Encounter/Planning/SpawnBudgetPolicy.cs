// EncounterPlanner가 요청당 전체 예산을 계산하고 SpawnCompositionPlanner가 목표 셀별 전략을 정한 뒤 배분을 요청합니다.
// 우선순위대로 최소 편성 비용을 확보하고 잔여 예산을 전략별 비중으로 나눠 지점들이 공유할 지역 한도를 반환합니다.
using System;
using System.Collections.Generic;
using System.Linq;
using TeamHJD.Game.Domain;

/// <summary>최소 편성 비용을 확보하고 목표 셀의 전략에 따라 지역 예산을 배분합니다.</summary>
public static class SpawnBudgetPolicy
{
    public sealed class Area
    {
        public string Id { get; }
        public IReadOnlyList<string> SpawnPointIds { get; }
        /// <summary>지역별 예산과 역할 비중을 정하기 직전에 전략 판정 결과를 반영합니다.</summary>
        public SpawnAreaContext Situation { get; internal set; }
        public int MinimumCost { get; }
        public long PreviousSpawnCount { get; }

        public Area(string id, IReadOnlyList<string> spawnPointIds, SpawnAreaContext situation,
            int minimumCost, long previousSpawnCount)
        {
            if (string.IsNullOrWhiteSpace(id)) throw new ArgumentException("A budget area ID is required.", nameof(id));
            if (spawnPointIds == null || spawnPointIds.Count == 0)
                throw new ArgumentException("A budget area requires spawn points.", nameof(spawnPointIds));
            if (minimumCost <= 0) throw new ArgumentOutOfRangeException(nameof(minimumCost));
            if (previousSpawnCount < 0) throw new ArgumentOutOfRangeException(nameof(previousSpawnCount));
            Id = id;
            SpawnPointIds = new List<string>(spawnPointIds).AsReadOnly();
            Situation = situation;
            MinimumCost = minimumCost;
            PreviousSpawnCount = previousSpawnCount;
        }
    }

    private sealed class AreaBudgetAllocation
    {
        public Area Area;
        public long Weight;
        public int Budget;
        public decimal Fraction;
    }

    /// <summary>Core가 확정한 셀 점유율로 요청당 전체 예산을 계산합니다.</summary>
    public static int CalculateTotalBudget(RegionGridSnapshot region, int baseBudget, int maximumBudget)
    {
        if (region == null) throw new ArgumentNullException(nameof(region));
        if (baseBudget < 1 || maximumBudget < baseBudget)
            throw new ArgumentException("전체 스폰 예산 설정을 확인하세요.");

        int totalCells = region.Definition.Geometry.TotalCellCount;
        long additionalBudget = (long)(maximumBudget - baseBudget) * region.CapturedCellCount;
        return baseBudget + (int)(additionalBudget / totalCells);
    }

    /// <summary>지역의 전략으로 잔여 예산 비중을 결정합니다. 전략 선정에 반영한 전장 상황을 중복 가산하지 않습니다.</summary>
    /// <param name="area">이번 요청에서 선택한 지역 전략과 전장 상태입니다.</param>
    /// <param name="settings">전략별 예산과 역할 설정입니다.</param>
    /// <returns>최소 비용 배정 후 사용할 상대 비중입니다.</returns>
    public static long CalculateWeight(SpawnAreaContext area, SquadSelectionSettings settings)
        => settings.GetWeights(area.Strategy).budgetWeight;

    /// <summary>배치 가능한 목표 셀에 예산을 예약한 뒤 잔액을 가중치에 비례해 정수로 나눕니다.</summary>
    /// <param name="totalBudget">이번 요청에서 모든 지역이 나눠 쓸 총비용입니다.</param>
    /// <param name="areas">전략과 실제 최소 편성 비용이 정해진 지역 목록입니다.</param>
    /// <param name="settings">지역별로 확보할 최소 예산과 잔액 배분 비중입니다.</param>
    /// <returns>한 세트 이상 살 수 있는 지역의 예산입니다. 그런 지역이 없으면 빈 목록입니다.</returns>
    /// <exception cref="ArgumentNullException">지역 목록이 null입니다.</exception>
    /// <exception cref="ArgumentException">자동 편성 설정이 없거나 유효하지 않습니다.</exception>
    public static IReadOnlyList<SpawnBudgetAllocation> Allocate(int totalBudget,
        IReadOnlyList<Area> areas, SquadSelectionSettings settings)
    {
        if (areas == null) throw new ArgumentNullException(nameof(areas));
        if (settings == null || !settings.IsValid)
            throw new ArgumentException("Invalid spawn budget settings.", nameof(settings));
        if (totalBudget <= 0) return Array.Empty<SpawnBudgetAllocation>();

        var candidates = areas.Select(area => new AreaBudgetAllocation
            {
                Area = area,
                Weight = CalculateWeight(area.Situation, settings)
            })
            // 잔액 비중을 변경해도 예산이 부족할 때는 집중 돌파를 먼저 확보합니다.
            .OrderByDescending(allocation => allocation.Area.Situation.Strategy == EncounterStrategy.Breakthrough)
            .ThenByDescending(allocation => allocation.Weight)
            .ThenBy(allocation => allocation.Area.PreviousSpawnCount)
            .ThenBy(allocation => allocation.Area.Id, StringComparer.Ordinal);

        int remaining = totalBudget;
        var active = new List<AreaBudgetAllocation>();
        // 예산이 여러 지역에 흩어져 한 분대도 배치하지 못하는 상황을 막기 위해 최소 비용부터 확보합니다.
        foreach (AreaBudgetAllocation allocation in candidates)
        {
            if (allocation.Area.MinimumCost > remaining) continue;
            // 스테이지별로 가장 싼 세트가 다를 수 있습니다. 전략 기준에 못 미쳐도 온전한 한 세트를 살 수 있으면 배정합니다.
            int reserve = settings.GetWeights(allocation.Area.Situation.Strategy).minimumBudget;
            allocation.Budget = remaining >= reserve ? Math.Max(reserve, allocation.Area.MinimumCost) : allocation.Area.MinimumCost;
            remaining -= allocation.Budget;
            active.Add(allocation);
        }
        if (active.Count == 0) return Array.Empty<SpawnBudgetAllocation>();

        long totalWeight = active.Sum(allocation => allocation.Weight);
        int distributed = 0;
        // 최소 비용을 확보한 지역끼리 남은 예산을 상황별 비중에 따라 나눈다.
        foreach (AreaBudgetAllocation allocation in active)
        {
            decimal amount = (decimal)remaining * allocation.Weight / totalWeight;
            int whole = (int)decimal.Floor(amount);
            allocation.Budget += whole;
            allocation.Fraction = amount - whole;
            distributed += whole;
        }

        int remainder = remaining - distributed;
        // 정수 나눗셈에서 남은 비용은 소수 부분이 큰 지역부터 한 단위씩 배분합니다.
        foreach (AreaBudgetAllocation allocation in active
                     .OrderByDescending(item => item.Fraction)
                     .ThenByDescending(item => item.Weight)
                     .ThenBy(item => item.Area.PreviousSpawnCount)
                     .ThenBy(item => item.Area.Id, StringComparer.Ordinal))
        {
            if (remainder == 0) break;
            allocation.Budget++;
            remainder--;
        }

        return active.Select(allocation => new SpawnBudgetAllocation(
            allocation.Area.Id, allocation.Budget, allocation.Area.SpawnPointIds, allocation.Area.Situation.Strategy)).ToArray();
    }
}
