using System;
using System.Linq;
using NUnit.Framework;
using TeamHJD.Game.Domain;

/// <summary>
/// 점유율 기반 총예산과 전략별 분배의 합계, 최소 비용과 배분 우선순위를 검사합니다.
/// </summary>
public sealed class SpawnBudgetPolicyTests
{
    [TestCase(RegionPolicyMode.Static, 0, 20)]
    [TestCase(RegionPolicyMode.Static, 1, 40)]
    [TestCase(RegionPolicyMode.Static, 2, 60)]
    [TestCase(RegionPolicyMode.Static, 3, 80)]
    [TestCase(RegionPolicyMode.Static, 4, 100)]
    [TestCase(RegionPolicyMode.Dynamic, 0, 20)]
    [TestCase(RegionPolicyMode.Dynamic, 1, 40)]
    [TestCase(RegionPolicyMode.Dynamic, 2, 60)]
    [TestCase(RegionPolicyMode.Dynamic, 3, 80)]
    [TestCase(RegionPolicyMode.Dynamic, 4, 100)]
    public void TotalBudget_InterpolatesFromCapturedCells(RegionPolicyMode mode, int captured, int expected)
    {
        var region = Region(captured, mode);
        int budget = SpawnBudgetPolicy.CalculateTotalBudget(region, 20, 100);
        Assert.That(budget, Is.EqualTo(expected));
    }

    [Test]
    public void TotalBudget_FloorsFractionAndPreservesIntegerLimits()
    {
        var geometry = new BattlefieldGridConfiguration(new BattlefieldPoint(0, 0), 0, 3, 1, 3, 1);
        var region = RegionGridSnapshot.FromCapturedCells(new MatchId("budget-test"), Guid.NewGuid(), 1,
            RegionPolicyMode.Dynamic, new RegionGridDefinition(geometry), new[] { 0 });
        Assert.That(SpawnBudgetPolicy.CalculateTotalBudget(region, 20, 100), Is.EqualTo(46));
        Assert.That(SpawnBudgetPolicy.CalculateTotalBudget(Region(4), 1, int.MaxValue), Is.EqualTo(int.MaxValue));
        Assert.That(SpawnBudgetPolicy.CalculateTotalBudget(Region(2, RegionPolicyMode.Static), 20, 20), Is.EqualTo(20));
    }

    [TestCase(0, 100)]
    [TestCase(20, 19)]
    public void TotalBudget_RejectsInvalidLimits(int minimum, int maximum)
    {
        Assert.Throws<ArgumentException>(() => SpawnBudgetPolicy.CalculateTotalBudget(Region(0), minimum, maximum));
        Assert.Throws<ArgumentException>(() => SpawnBudgetPolicy.CalculateTotalBudget(Region(0, RegionPolicyMode.Static), minimum, maximum));
    }

    [Test]
    public void TotalBudget_MissingSnapshotIsNotTreatedAsZeroCapture()
    {
        Assert.Throws<ArgumentNullException>(() => SpawnBudgetPolicy.CalculateTotalBudget(null, 20, 100));
    }

    /// <summary>전략에 이미 반영한 병력과 플레이어 수가 잔여 예산 비중을 다시 바꾸지 않는지 확인합니다.</summary>
    [TestCase(EncounterStrategy.Pressure, 1)]
    [TestCase(EncounterStrategy.Breakthrough, 3)]
    [TestCase(EncounterStrategy.HoldLine, 2)]
    public void Weight_UsesOnlyRegionalStrategy(EncounterStrategy strategy, long expected)
    {
        var settings = new SquadSelectionSettings();
        foreach (var area in new[] { new SpawnAreaContext(0, 0, 100, false), new SpawnAreaContext(0, 90, 100, true) })
            Assert.That(SpawnBudgetPolicy.CalculateWeight(area.WithStrategy(strategy), settings), Is.EqualTo(expected));
    }

    /// <summary>세 전략이 한 지역씩 있을 때 부족한 예산부터 잔여 정수 반올림까지 지역별 금액과 총합을 검증합니다.</summary>
    [TestCase(5, 5, 0, 0)]
    [TestCase(10, 10, 0, 0)]
    [TestCase(17, 11, 6, 0)]
    [TestCase(20, 10, 5, 5)]
    [TestCase(60, 30, 18, 12)]
    [TestCase(80, 40, 25, 15)]
    public void Allocate_ReservesMinimumsThenDistributesRemainders(int total, int breakthrough, int hold, int pressure)
    {
        var areas = new[] { Area("p"), Area("h", EncounterStrategy.HoldLine), Area("b", EncounterStrategy.Breakthrough) };
        var allocations = SpawnBudgetPolicy.Allocate(total, areas, new SquadSelectionSettings());
        int Budget(string id) => allocations.SingleOrDefault(a => a.Id == id)?.Budget ?? 0;
        Assert.That(Budget("b"), Is.EqualTo(breakthrough));
        Assert.That(Budget("h"), Is.EqualTo(hold));
        Assert.That(Budget("p"), Is.EqualTo(pressure));
        Assert.That(allocations.Sum(a => a.Budget), Is.EqualTo(total));
    }

    [Test]
    public void Allocate_ScarceBudgetFundsCompleteSquadsByPriorityAndHistory()
    {
        var areas = new[]
        {
            Area("old", EncounterStrategy.Breakthrough, previous: 10),
            Area("unused", EncounterStrategy.Breakthrough),
            Area("low")
        };
        var allocations = SpawnBudgetPolicy.Allocate(5, areas, new SquadSelectionSettings());
        Assert.That(allocations.Count, Is.EqualTo(1));
        Assert.That(allocations[0].Id, Is.EqualTo("unused"));
        Assert.That(allocations[0].Budget, Is.EqualTo(5));
    }

    [Test]
    public void Allocate_SpawnPointCountDoesNotIncreaseAreaBudget()
    {
        var settings = new SquadSelectionSettings();
        var first = SpawnBudgetPolicy.Allocate(20,
            new[] { Area("a"), Area("b") }, settings);
        var expanded = SpawnBudgetPolicy.Allocate(20,
            new[] { Area("a", ids: new[] { "a1", "a2", "a3" }), Area("b") }, settings);
        Assert.That(expanded.Select(a => a.Budget), Is.EqualTo(first.Select(a => a.Budget)));
        Assert.That(expanded[0].SpawnPointIds.Count, Is.EqualTo(3));
    }

    [TestCase(0)]
    [TestCase(3)]
    public void Allocate_InsufficientBudgetDoesNotCreateUnusableAllocations(int budget)
    {
        Assert.That(SpawnBudgetPolicy.Allocate(budget,
            new[] { Area("a") }, new SquadSelectionSettings()), Is.Empty);
    }

    [Test]
    public void Allocate_SkipsUnaffordableAreaAndKeepsIntegerBudgetAtLargeValues()
    {
        var settings = new SquadSelectionSettings();
        var areas = new[] { Area("expensive", EncounterStrategy.Breakthrough, minimum: 30), Area("cheap") };
        var allocations = SpawnBudgetPolicy.Allocate(20, areas, settings);
        Assert.That(allocations.Single().Id, Is.EqualTo("cheap"));
        Assert.That(allocations.Single().Budget, Is.EqualTo(20));

        settings.breakthrough.budgetWeight = int.MaxValue;
        settings.pressure.budgetWeight = int.MaxValue;
        allocations = SpawnBudgetPolicy.Allocate(int.MaxValue, areas, settings);
        Assert.That(allocations.Sum(a => (long)a.Budget), Is.EqualTo(int.MaxValue));
    }

    [Test]
    public void Allocate_InputOrderDoesNotChangeTieBreaks()
    {
        var areas = new[] { Area("b"), Area("a") };
        var settings = new SquadSelectionSettings();
        var first = SpawnBudgetPolicy.Allocate(5, areas, settings);
        Array.Reverse(areas);
        var second = SpawnBudgetPolicy.Allocate(5, areas, settings);
        Assert.That(first.Single().Id, Is.EqualTo("a"));
        Assert.That(second.Single().Id, Is.EqualTo("a"));
    }

    private static SpawnBudgetPolicy.Area Area(string id, EncounterStrategy strategy = EncounterStrategy.Pressure,
        int minimum = 5, long previous = 0, string[] ids = null)
        => new(id, ids ?? new[] { id }, new SpawnAreaContext(0, 0, 100, false).WithStrategy(strategy), minimum, previous);

    private static RegionGridSnapshot Region(int captured, RegionPolicyMode mode = RegionPolicyMode.Dynamic)
    {
        var geometry = new BattlefieldGridConfiguration(new BattlefieldPoint(0, 0), 0, 2, 2, 2, 2);
        return RegionGridSnapshot.FromCapturedCells(new MatchId("budget-test"), Guid.NewGuid(), 1,
            mode, new RegionGridDefinition(geometry), Enumerable.Range(0, captured));
    }
}
