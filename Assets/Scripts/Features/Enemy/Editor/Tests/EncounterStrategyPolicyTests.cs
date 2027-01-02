// Unity EditMode에서 자동 편성 요청을 순서대로 전달해 전략의 경계값과 동시 적용 제한을 검사합니다.
// 같은 매치 안에서 게임 시각과 전장 상태만 바꿔 유지 시간, 재사용 제한, 복원 시 초기화를 구분합니다.
using System;
using System.Linq;
using NUnit.Framework;
using TeamHJD.Game.Domain;
using Area = SpawnBudgetPolicy.Area;
using static EncounterStrategy;

/// <summary>스폰 후보 지역의 전략 판단이 실제 추첨 순서나 시스템 시계에 의존하지 않는지 확인합니다.</summary>
public sealed class EncounterStrategyPolicyTests
{
    private readonly MatchId _match = new("strategy");
    private readonly Guid _epoch = Guid.NewGuid();
    private readonly SquadSelectionSettings _settings = new();
    private EncounterStrategyPolicy _policy;

    [SetUp]
    public void SetUp() => _policy = new EncounterStrategyPolicy();

    // 절대 마릿수 제한과 비율 제한을 따로 검증할 수 있도록 전체 병력을 지정합니다.
    private static Area Region(string id, double dps = 0, float hp = 1, int players = 0, int nearby = 0, int total = 100)
    {
        var defense = new SpawnTargetDefense(hp, dps, TargetAttackType.Unknown);
        var context = new SpawnAreaContext(0, nearby, total, players, TargetAttackType.None, defense);
        return new Area(id, new[] { id }, context, 1, previousSpawnCount: 0);
    }

    private void Evaluate(double seconds, params Area[] areas) =>
        _policy.Evaluate(areas, _settings, _match, new RegionCaptureTrend(_epoch, seconds, 0, 0, 0, 0));

    /// <summary>평균 DPS가 100일 때 70%와 130% 경계에서 각각 돌파와 유지가 선택되어야 합니다.</summary>
    [Test]
    public void FirepowerThresholdsIncludeBothBoundaries()
    {
        var weak = Region("weak", 70);
        var strong = Region("strong", 130, nearby: 21);
        var normal = Region("normal", 100, players: 1, nearby: 20);
        Evaluate(0, normal, strong, weak);
        Assert.That(weak.Situation.Strategy, Is.EqualTo(Breakthrough));
        Assert.That(strong.Situation.Strategy, Is.EqualTo(HoldLine));
        Assert.That(normal.Situation.Strategy, Is.EqualTo(Pressure));
    }

    /// <summary>화력이 모두 0인 경우 화력으로 돌파나 유지를 시작하지 않고, 체력과 플레이어 조건은 계속 적용합니다.</summary>
    [Test]
    public void ZeroAverageSkipsOnlyFirepowerChecks()
    {
        var ordinary = Region("normal", nearby: 25);
        var weak = Region("weak", hp: .35f);
        var defended = Region("defended", hp: .35f, players: 1);
        var missing = Region("missing", hp: 0);
        Evaluate(0, ordinary, defended, missing);
        Assert.That(ordinary.Situation.Strategy, Is.EqualTo(Pressure));
        Assert.That(defended.Situation.Strategy, Is.EqualTo(Pressure));
        Assert.That(missing.Situation.Strategy, Is.EqualTo(Pressure));
        Evaluate(5, ordinary, weak, defended);
        Assert.That(weak.Situation.Strategy, Is.EqualTo(Breakthrough));
    }

    /// <summary>체력 15%인 시설은 주변 플레이어와 과밀 상태에 관계없이 돌파를 우선하며 같은 지역을 동시에 유지하지 않습니다.</summary>
    [Test]
    public void CriticalHealthOverridesGroupedPlayersAndCrowding()
    {
        var dying = Region("dying", 200, .15f, players: 3, nearby: 40);
        var empty = Region("empty", 0);
        Evaluate(0, empty, dying);
        Assert.That(dying.Situation.Strategy, Is.EqualTo(Breakthrough));
        Assert.That(empty.Situation.Strategy, Is.EqualTo(Pressure));
    }

    /// <summary>체력 비율이 기준을 조금이라도 넘으면 해당 체력 조건으로 돌파하지 않는지 확인합니다.</summary>
    [Test]
    public void HealthJustAboveThresholdsDoesNotTriggerBreakthrough()
    {
        // 화력 차이가 없을 때 플레이어가 있고 체력이 15%를 넘는 시설과 플레이어가 없고 체력이 35%를 넘는 시설은 모두 기본 압박을 유지해야 합니다.
        var guarded = Region("guarded", hp: .150001f, players: 1);
        var empty = Region("empty", hp: .350001f);
        Evaluate(0, guarded, empty);
        Assert.That(guarded.Situation.Strategy, Is.EqualTo(Pressure));
        Assert.That(empty.Situation.Strategy, Is.EqualTo(Pressure));
    }

    /// <summary>20% 이하 지역을 우선하고 40% 이상 지역은 다른 곳의 돌파 중에 유지합니다. 낮은 DPS만으로 과밀 지역을 우선하지 않습니다.</summary>
    [Test]
    public void SparseFrontWinsOverCrowdedAndIntermediateFronts()
    {
        var crowded = Region("a", 1, .2f, nearby: 40);
        var middle = Region("b", 2, .25f, nearby: 21);
        var sparse = Region("c", 3, .35f, nearby: 20);
        Evaluate(0, middle, sparse, crowded);
        Assert.That(sparse.Situation.Strategy, Is.EqualTo(Breakthrough));
        Assert.That(crowded.Situation.Strategy, Is.EqualTo(HoldLine));
        Evaluate(5, middle, crowded);
        Assert.That(middle.Situation.Strategy, Is.EqualTo(Breakthrough));
    }

    /// <summary>두 명이 모인 전선을 먼저 유지하고, 주변에 5마리 미만이거나 정확히 20%면 유지하지 않습니다.</summary>
    [Test]
    public void HoldLineRequiresBothPopulationThresholdsAndPrefersGroupedPlayers()
    {
        var group = Region("group", players: 2, nearby: 5, total: 20);
        var single = Region("single", players: 1, nearby: 35);
        var other = Region("other", players: 1, nearby: 22);
        var few = Region("few", players: 4, nearby: 4, total: 10);
        var sparse = Region("sparse", players: 4, nearby: 20);
        var areas = new[] { few, single, other, group, sparse };
        Evaluate(0, areas);
        Assert.That(areas.Where(a => a.Situation.Strategy == HoldLine), Is.EquivalentTo(new[] { group, single }));
    }

    /// <summary>직전 요청의 플레이어 이탈을 우대합니다. 조건이 같으면 입력 순서 대신 지역 ID로 결정합니다.</summary>
    [Test]
    public void RecentlyVacatedFrontWinsAnOtherwiseStableTie()
    {
        Evaluate(0, Region("b", players: 1), Region("a"));
        var a = Region("a", hp: .3f);
        var b = Region("b", hp: .3f);
        Evaluate(5, a, b);
        Assert.That(b.Situation.Strategy, Is.EqualTo(Breakthrough));
        _policy.Reset();
        Evaluate(10, b, a);
        Assert.That(a.Situation.Strategy, Is.EqualTo(Breakthrough));
    }

    /// <summary>직전 요청의 판정을 유지하되 10초와 15초 경계에서 재판정하고, 돌파 종료 30초 뒤에 같은 셀을 다시 허용합니다.</summary>
    [Test]
    public void TimersUseFieldSecondsAndDoNotExtendOnRepeatedRequests()
    {
        Evaluate(0, Region("a", hp: .3f), Region("b", players: 1, nearby: 30));
        var a = Region("a", hp: .3f);
        var b = Region("b");
        var c = Region("c", hp: .1f);
        Evaluate(9, a, b, c);
        Assert.That(a.Situation.Strategy, Is.EqualTo(Breakthrough));
        Assert.That(b.Situation.Strategy, Is.EqualTo(HoldLine));
        Evaluate(10, a, b, c);
        Assert.That(b.Situation.Strategy, Is.EqualTo(Pressure));
        Evaluate(15, a, b, c);
        Assert.That(c.Situation.Strategy, Is.EqualTo(Breakthrough));
        Evaluate(44.99, a);
        Assert.That(a.Situation.Strategy, Is.EqualTo(Pressure));
        Evaluate(45, a);
        Assert.That(a.Situation.Strategy, Is.EqualTo(Breakthrough));
    }

    /// <summary>같은 셀 ID라도 시간 역행이나 매치 및 시간축 변경 시 지난 유지 시간이 남지 않아야 합니다.</summary>
    [Test]
    public void NewClockOrMatchClearsHistory()
    {
        var normal = Region("a");
        Evaluate(20, Region("a", hp: .3f));
        Evaluate(19, normal);
        Assert.That(normal.Situation.Strategy, Is.EqualTo(Pressure));
        Evaluate(20, Region("a", hp: .3f));
        _policy.Evaluate(new[] { normal }, _settings, _match, new RegionCaptureTrend(Guid.NewGuid(), 21, 0, 0, 0, 0));
        Assert.That(normal.Situation.Strategy, Is.EqualTo(Pressure));
        Evaluate(25, Region("a", hp: .3f));
        _policy.Evaluate(new[] { normal }, _settings, new MatchId("next"), new RegionCaptureTrend(_epoch, 26, 0, 0, 0, 0));
        Assert.That(normal.Situation.Strategy, Is.EqualTo(Pressure));
    }
}
