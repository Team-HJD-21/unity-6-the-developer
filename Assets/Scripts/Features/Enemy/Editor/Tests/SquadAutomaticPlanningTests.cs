// Unity EditMode에서 임시 분대와 전장을 사용해 몬스터를 생성하기 전까지의 편성 과정을 검증합니다.
// 1. 점유율과 요청 종류를 바꿔 일반 자동 편성에서만 잠긴 분대를 제외하는지 확인합니다.
// 2. 지역별 예산과 전장 상황에 따라 선택한 분대, 지점별 생성 명령, 편성 실패 사유를 확인합니다.
// 3. 자동 위치 이벤트가 지정 분대를 유지하고 실제 생성 이력에 따라 일반 지점의 시도 순서만 바꾸는지 확인합니다.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using RuntimeTargetSelector = TeamHJD.Game.Enemies.Targeting.EnemyTargetSelector;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Enemies.Encounter;
using UnityEditor;
using UnityEngine;
using EntityId = TeamHJD.Game.Domain.EntityId;

/// <summary>
/// 점유율과 전장 상황에 따른 편성 선택 및 공유 예산·수량·셀 수용량 제약을 검사합니다.
/// </summary>
public sealed class SquadAutomaticPlanningTests
{
    // 리플렉션으로 EncounterPlanner.TryPlan을 호출하면 계획과 거절 사유가 인수 배열의 out 위치에 기록됩니다.
    // 자동 편성과 이벤트 편성이 같은 메서드를 호출하므로 매개변수 순서가 바뀌면 두 위치도 함께 확인합니다.
    private const int PlanOutputIndex = 7;
    private const int RejectionReasonOutputIndex = 8;

    // 테스트마다 만든 오브젝트와 임시 에셋을 보관하고 검증이 끝나면 TearDown에서 모두 해제합니다.
    private readonly List<UnityEngine.Object> _objects = new();
    private EnemyCatalog _enemies;

    /// <summary>한 마리의 비용을 1로 고정해 각 테스트에서 마릿수와 소비한 예산을 바로 비교할 수 있도록 준비합니다.</summary>
    [SetUp]
    public void SetUp()
    {
        var definition = Create<EnemyDefinition>();
        var data = new SerializedObject(definition);
        data.FindProperty("_enemyId").stringValue = "unit";
        data.FindProperty("_spawnCost").intValue = 1;
        data.ApplyModifiedPropertiesWithoutUndo();
        _enemies = Create<EnemyCatalog>();
        SetReferences(_enemies, "enemyDefinitions", definition);
    }

    [TearDown]
    public void TearDown()
    {
        foreach (UnityEngine.Object item in _objects) UnityEngine.Object.DestroyImmediate(item);
        _objects.Clear();
    }

    /// <summary>
    /// 같은 분대의 해금 여부를 매 요청에서 다시 판정하는지 확인합니다.
    /// 기준에 도달하면 해당 분대를 선택하고, 기준 아래로 떨어지면 지역 예산을 배분하거나 난수를 소비하지 않습니다.
    /// </summary>
    [Test]
    public void AutomaticPlan_RechecksCurrentCaptureRatioBeforeAllocatingOrDrawing()
    {
        var planner = CreatePlanner(CreatePreset("heavy", 2, minimumCapturePercent: 29));
        var points = new[] { CreateSpawnCandidate("a", 0, 0) };
        var snapshot = CreateSnapshot();
        var settings = new SquadSelectionSettings();

        void AssertUnlockState(double captureRatio, bool shouldUnlock)
        {
            var request = new AreaSpawnPlanRequest(2, 2, captureRatio: captureRatio);
            var random = new FixedRandom();
            Assert.That(TryPlanAtPoints(planner, request, points, snapshot, settings, random, out var plans),
                Is.EqualTo(shouldUnlock), $"점유율 {captureRatio:P2}");
            if (shouldUnlock)
            {
                Assert.That(plans.Single().SquadOrder, Is.EqualTo("heavy"));
                Assert.That(ReadLastRejectionReason(planner), Is.Null);
                return;
            }

            Assert.That(plans, Is.Empty);
            Assert.That(planner.LastBudgetAllocations, Is.Empty);
            Assert.That(random.Calls, Is.Zero);
            // 표시값도 기준보다 낮으면 필요한 점유율과 현재 수치를 함께 안내해야 합니다.
            Assert.That(ReadLastRejectionReason(planner), Does.Contain("29%").And.Contain($"{captureRatio * 100d:F2}%"));
        }

        AssertUnlockState(.2899, shouldUnlock: false);
        // 29/100에 100을 다시 곱하면 부동소수점 오차로 29보다 작아질 수 있어 실제 셀 비율로 경계를 검사합니다.
        AssertUnlockState(29d / 100, shouldUnlock: true);
        AssertUnlockState(.60, shouldUnlock: true);
        AssertUnlockState(.28, shouldUnlock: false);
    }

    /// <summary>
    /// 두 번째 분대가 중복 ID나 앞뒤 공백으로 첫 분대의 최소 점유율 40%를 우회하지 못하는지 확인합니다.
    /// </summary>
    /// <param name="secondId">지정 요청에서 앞뒤 공백을 제거하면 첫 분대와 같은 ID가 되는 입력입니다.</param>
    [TestCase("normal")]
    [TestCase("normal ")]
    public void AutomaticPlan_InvalidSecondIdCannotBypassFirstCaptureThreshold(string secondId)
    {
        var planner = CreatePlanner(CreatePreset("normal", 2, minimumCapturePercent: 40), CreatePreset(secondId, 1));
        var points = new[] { CreateSpawnCandidate("a", 0, 0) };
        var snapshot = CreateSnapshot();
        var settings = new SquadSelectionSettings();

        // 중복 프리셋의 0%가 최저 해금 기준에 반영되면 잠금 사유가 사라지거나 두 번째 분대가 선택됩니다.
        Assert.That(TryPlanAtPoints(planner, new AreaSpawnPlanRequest(2, 2, captureRatio: 0), points, snapshot,
            settings, new FixedRandom(), out var lockedPlans), Is.False);
        Assert.That(lockedPlans, Is.Empty);
        Assert.That(ReadLastRejectionReason(planner), Does.Contain("40%"));

        // 첫 분대의 구성은 두 마리이므로 ID와 함께 실제 배정한 마릿수도 확인합니다.
        Assert.That(TryPlanAtPoints(planner, new AreaSpawnPlanRequest(2, 2, captureRatio: .4), points, snapshot,
            settings, new FixedRandom(), out var unlockedPlans), Is.True);
        Assert.That(unlockedPlans.Single().SquadOrder, Is.EqualTo("normal"));
        Assert.That(CountEnemies(unlockedPlans.Single()), Is.EqualTo(2));
        Assert.That(ReadLastRejectionReason(planner), Is.Null);
    }

    /// <summary>최초 분대가 자동 생산에서 제외되거나 예산을 초과해도 같은 ID의 저렴한 분대로 대체하지 않는지 확인합니다.</summary>
    /// <param name="excludeFromProduction">최초 분대를 자동 생산에서 제외할지 결정합니다.</param>
    /// <param name="spawnBudget">요청 예산입니다. 2이면 두 분대 모두 비용을 충족하고 1이면 중복 분대만 충족합니다.</param>
    [TestCase(true, 2)]
    [TestCase(false, 1)]
    public void AutomaticPlan_DoesNotSubstituteDuplicateForIneligibleFirstPreset(bool excludeFromProduction, int spawnBudget)
    {
        var first = CreatePreset("normal", 2, excludeFromProduction: excludeFromProduction);
        var planner = CreatePlanner(first, CreatePreset("normal", 1));
        Assert.That(TryPlanAtPoints(planner, new AreaSpawnPlanRequest(spawnBudget, 2),
            new[] { CreateSpawnCandidate("a", 0, 0) }, CreateSnapshot(), new SquadSelectionSettings(),
            new FixedRandom(), out var plans), Is.False);
        Assert.That(plans, Is.Empty);
        Assert.That(ReadLastRejectionReason(planner), Is.Null);
    }

    /// <summary>비용과 마릿수만 조회할 때도 각 ID의 최초 분대에만 한도를 적용하고 다른 ID는 그대로 반환하는지 확인합니다.</summary>
    [Test]
    public void GetSpawnablePresets_ResolvesDuplicateSquadOrdersBeforeApplyingLimits()
    {
        var first = CreatePreset("normal", 2, minimumCapturePercent: 40);
        var other = CreatePreset("patrol", 1);
        var planner = CreatePlanner(first, CreatePreset("normal", 1), other);

        Assert.That(planner.GetSpawnablePresets(2, 2), Is.EquivalentTo(new[] { first, other }));
        Assert.That(planner.GetSpawnablePresets(1, 2), Is.EqualTo(new[] { other }));
        Assert.That(planner.GetSpawnablePresets(2, 1), Is.EqualTo(new[] { other }));
    }

    /// <summary>실제 점유율이 기준보다 낮지만 소수 둘째 자리까지 반올림하면 같아지는 경우에도 미달로 안내하는지 확인합니다.</summary>
    [Test]
    public void AutomaticPlan_ReportsBelowThresholdWhenDisplayedRatioRoundsUpToMinimum()
    {
        var planner = CreatePlanner(CreatePreset("first", 1, minimumCapturePercent: 1));
        // 201칸 중 2칸은 약 0.995%입니다. 화면에 1.00%로 표시하면 잠금 사유와 모순됩니다.
        var request = new AreaSpawnPlanRequest(1, 1, captureRatio: 2d / 201);
        Assert.That(TryPlanAtPoints(planner, request, new[] { CreateSpawnCandidate("a", 0, 0) }, CreateSnapshot(),
            new SquadSelectionSettings(), new FixedRandom(), out var plans), Is.False);
        Assert.That(plans, Is.Empty);
        Assert.That(ReadLastRejectionReason(planner), Does.Contain("1% 미만"));
    }

    /// <summary>
    /// 전장 5칸 중 첫 칸만 확보한 상태에서 점유 가능한 셀 수에 따라 분대의 해금 여부만 달라지는지 확인합니다.
    /// 점유 가능 셀이 4칸이면 25%로 해금되고, 5칸이면 20%로 잠깁니다. 두 경우에 전체 예산은 같습니다.
    /// </summary>
    /// <param name="capturableCellCount">전체 셀 중 실제로 점유할 수 있는 셀 수입니다.</param>
    /// <param name="shouldUnlock">이번 요청에서 최소 점유율이 25%인 분대를 선택할 수 있는지 나타냅니다.</param>
    [TestCase(4, true)]
    [TestCase(5, false)]
    public void EncounterPlanner_UsesCapturableCellsForUnlocksAndAllCellsForBudget(int capturableCellCount, bool shouldUnlock)
    {
        var gridConfiguration = new BattlefieldGridConfiguration(new BattlefieldPoint(0, 0), 0, 20, 20, 5, 1);
        var battlefield = CreateSnapshot(gridConfiguration: gridConfiguration);
        var regionDefinition = new RegionGridDefinition(gridConfiguration,
            capturableCells: Enumerable.Range(0, gridConfiguration.TotalCellCount).Select(index => index < capturableCellCount));
        var region = RegionGridSnapshot.FromCapturedCells(battlefield.MatchId, Guid.NewGuid(), 1,
            RegionPolicyMode.Static, regionDefinition, new[] { 0 });
        var catalog = Create<EnemySquadPresetCatalog>();
        SetReferences(catalog, "squadPresets", CreatePreset("patrol", 1, minimumCapturePercent: 25));
        var planner = new EncounterPlanner(battlefield.MatchId, catalog, _enemies,
            new EncounterBudgetSettings { baseBudget = 20, maximumBudget = 100 });

        // [자동 편성 후보 구성]
        // 첫 칸의 시설과 미점유 상태인 네 번째 칸의 스폰 지점을 EncounterProcessor에 전달합니다.
        // 두 경우 모두 같은 지점을 사용할 수 있어 점유율에 따른 차이만 확인할 수 있습니다.
        var turret = CreateTarget("turret", new Vector3(-8, 0, 0), TargetType.Turret);
        var spawnPointObject = new GameObject("Spawn point");
        _objects.Add(spawnPointObject);
        spawnPointObject.transform.position = new Vector3(4, 0, 0);
        var spawnPoints = new SpawnPointRegistry();
        spawnPoints.Initialize(new[] { spawnPointObject.AddComponent<SpawnPoint>() });
        var encounterAssembly = typeof(EncounterPlanner).Assembly;
        var collection = Activator.CreateInstance(encounterAssembly.GetType("TeamHJD.Game.Enemies.Encounter.EncounterCollection", true),
            battlefield, region, spawnPoints, new[] { turret }, 0, null);
        var processor = Activator.CreateInstance(encounterAssembly.GetType("TeamHJD.Game.Enemies.Encounter.EncounterProcessor", true));
        var situation = processor.GetType().GetMethod("Process").Invoke(processor, new[] { collection });

        // [정규 생산 요청]
        // 고정 분대를 지정하지 않으면 EncounterPlanner가 수집된 지역 정보에서 점유율을 읽어 자동 편성 요청에 전달합니다.
        var context = new EncounterExecutionContext(battlefield.MatchId, 1, battlefield.Revision, EncounterRequestSource.MatchProduction);
        object[] planningArguments = { situation, null, 1, new SquadSelectionSettings(), new FixedRandom(),
            context, null, null, null, false, 0 };
        const BindingFlags internalInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        var tryPlan = typeof(EncounterPlanner).GetMethod("TryPlan", internalInstance);
        var isPlanned = (bool)tryPlan.Invoke(planner, planningArguments);
        var rejectionReason = planningArguments[RejectionReasonOutputIndex] as string;
        Assert.That(isPlanned, Is.EqualTo(shouldUnlock), rejectionReason);

        // [생성 명령과 예산 검증]
        // 해금 여부와 관계없이 예산은 전체 5칸을 기준으로 20 + 80 × 1/5 = 36입니다.
        Assert.That(typeof(EncounterPlanner).GetProperty("CapturedBudget", internalInstance).GetValue(planner), Is.EqualTo(36));
        var plan = planningArguments[PlanOutputIndex];
        var instructions = (IReadOnlyList<SpawnInstruction>)plan.GetType().GetProperty("Instructions").GetValue(plan);
        if (shouldUnlock)
            Assert.That(instructions.Single().SquadOrder, Is.EqualTo("patrol"));
        else
        {
            Assert.That(instructions, Is.Empty);
            Assert.That(rejectionReason, Does.Contain("25%"));
        }
    }

    /// <summary>잘못된 점유율이 해금 검사를 통과하지 않도록 요청을 만들 때 거절하는지 확인합니다.</summary>
    /// <param name="captureRatio">0~1 범위를 벗어나거나 유한하지 않은 점유율입니다.</param>
    [TestCase(-.01)]
    [TestCase(1.01)]
    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    public void AutomaticRequest_RejectsInvalidCaptureRatio(double captureRatio)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new AreaSpawnPlanRequest(4, 4, captureRatio: captureRatio));
    }

    /// <summary>두 지역에 예산을 나눌 때 잠긴 분대를 제외하고 해금된 분대 한 세트의 비용을 먼저 확보하는지 확인합니다.</summary>
    [Test]
    public void AutomaticPlan_UsesOnlyUnlockedPresetsForRegionalMinimumCost()
    {
        // 잠긴 분대의 비용 1을 최소 비용에 포함하면 두 지역에 예산이 나뉘어 비용 4인 해금된 분대를 배치할 수 없습니다.
        var planner = CreatePlanner(CreatePreset("locked", 1, minimumCapturePercent: 1), CreatePreset("available", 4));
        var points = new[] { CreateSpawnCandidate("west", -7, 0), CreateSpawnCandidate("east", 7, 0) };
        Assert.That(TryPlanAtPoints(planner, new AreaSpawnPlanRequest(4, 4), points, CreateSnapshot(),
            new SquadSelectionSettings(), new FixedRandom(), out var plans), Is.True);
        Assert.That(planner.LastBudgetAllocations.Single().Budget, Is.EqualTo(4));
        Assert.That(plans.Single().SquadOrder, Is.EqualTo("available"));
    }

    /// <summary>
    /// 야간 규칙이 분대를 지정하고 마릿수 상한을 절반으로 줄여도 원래 점유율로 해금 여부를 판단하는지 확인합니다.
    /// 40% 미만이면 다른 분대로 대체하지 않고, 40%에 도달하면 지정한 분대만 완전한 세트로 배정합니다.
    /// </summary>
    /// <param name="captureRatio">환경 규칙 적용 전의 점유율입니다. 0~1 사이의 비율로 전달합니다.</param>
    /// <param name="shouldUnlock">야간 규칙이 지정한 분대의 해금 여부입니다.</param>
    [TestCase(.3999, false)]
    [TestCase(.4, true)]
    public void AutomaticPlan_RespectsCaptureThresholdWhenEnvironmentOverridesPresetAndCount(
        double captureRatio, bool shouldUnlock)
    {
        var planner = CreatePlanner(CreatePreset("two", 2, minimumCapturePercent: 40), CreatePreset("three", 3));
        var nightProfile = CreateNightProfile("two", .5f);
        var snapshot = CreateSnapshot();
        var environment = new MatchEnvironmentSnapshot(snapshot.MatchId, 1, 30,
            default, new DefinitionId("night"));
        var points = new[] { CreateSpawnCandidate("a", -3, 0), CreateSpawnCandidate("b", 3, 0) };
        var positions = points.ToDictionary(point => point.Id, point => point.Position);
        Assert.That(planner.TryPlan(new AreaSpawnPlanRequest(10, 10, captureRatio: captureRatio), points, snapshot,
            positions, new Dictionary<string, TargetAttackType>(), 0, Array.Empty<BattlefieldPoint>(),
            new SquadSelectionSettings(), new FixedRandom(), out var plans,
            environment: environment, environmentProfile: nightProfile), Is.EqualTo(shouldUnlock));
        Assert.That(planner.LastEnvironment, Is.SameAs(environment));
        Assert.That(planner.LastEnvironmentPolicy, Is.EqualTo("night-test"));
        if (!shouldUnlock)
        {
            Assert.That(plans, Is.Empty);
            return;
        }
        Assert.That(plans.All(plan => plan.SquadOrder == "two"), Is.True);
        // 마릿수 상한이 10에서 5로 줄어들면 두 마리씩 구성된 분대를 두 세트만 배정합니다.
        Assert.That(plans.Sum(CountEnemies), Is.EqualTo(4));
    }

    /// <summary>일반 생산에서 제외한 이벤트 분대를 환경 규칙으로 지정하면 추첨 전에 중단하고 원인을 기록하는지 확인합니다.</summary>
    /// <param name="requestKind">환경 규칙을 적용할 자동 편성, 고정 편성 또는 위치를 지정한 고정 편성 경로입니다.</param>
    [TestCase("automatic")]
    [TestCase("fixed")]
    [TestCase("fixed-origin")]
    public void SpawnPlan_RejectsEnvironmentOverrideOfPresetExcludedFromProduction(string requestKind)
    {
        var planner = CreatePlanner(CreatePreset("two", 2), CreatePreset("EventPreset", 2, excludeFromProduction: true));
        var profile = CreateNightProfile(" EventPreset ");

        var snapshot = CreateSnapshot();
        var environment = new MatchEnvironmentSnapshot(snapshot.MatchId, 1, 30, default, new DefinitionId("night"));
        var random = new FixedRandom();
        var points = new[] { CreateSpawnCandidate("a", 0, 0) };
        var positions = points.ToDictionary(point => point.Id, point => point.Position);
        var fixedRequest = new FixedPresetSpawnRequest("two", 20, 20);
        var registry = new SpawnPointRegistry();
        var area = new SpawnArea(new BattlefieldPoint(1, 1), 1, 1, 0);
        var placement = new EncounterSpawnPlacement(EncounterSpawnOrigin.AtWorld(area), area);
        IReadOnlyList<SpawnInstruction> plans;
        bool planned = requestKind switch
        {
            "automatic" => planner.TryPlan(new AreaSpawnPlanRequest(20, 20), points, snapshot, positions,
                new Dictionary<string, TargetAttackType>(), 0, Array.Empty<BattlefieldPoint>(),
                new SquadSelectionSettings(), random, out plans, environment: environment, environmentProfile: profile),
            "fixed" => planner.TryPlan(fixedRequest, registry, snapshot, environment, profile, out plans),
            _ => planner.TryPlanOrigin(fixedRequest, registry, snapshot, environment, profile, placement, out plans)
        };
        Assert.That(planned, Is.False);
        Assert.That(plans, Is.Empty);
        Assert.That(planner.LastEnvironmentPolicy, Is.EqualTo("night-test"));
        Assert.That(ReadLastRejectionReason(planner), Does.Contain("night-test").And.Contain("presetOverride").And.Contain("EventPreset"));
        Assert.That(random.Calls, Is.Zero);
    }

    /// <summary>자동 편성의 최소 점유율이 100%인 분대도 직접 지정하면 예산과 마릿수 범위에서 계획되는지 확인합니다.</summary>
    [Test]
    public void FixedPlan_IgnoresAutomaticCaptureThreshold()
    {
        var planner = CreatePlanner(CreatePreset("manual", 2, minimumCapturePercent: 100));
        var spawnPointObject = new GameObject("Manual spawn point");
        _objects.Add(spawnPointObject);
        var spawnPoints = new SpawnPointRegistry();
        spawnPoints.Initialize(new[] { spawnPointObject.AddComponent<SpawnPoint>() });

        Assert.That(planner.TryPlan(new FixedPresetSpawnRequest("manual", 2, 2), spawnPoints, out var plans), Is.True);
        Assert.That(plans.Single().SquadOrder, Is.EqualTo("manual"));
    }

    /// <summary>
    /// 위치를 지정한 요청 중 이벤트만 점유율, 환경 규칙, 일반 생산 예산과 관계없이 지정한 분대와 세트 수를 유지하는지 확인합니다.
    /// 같은 위치의 일반 고정 편성은 야간 규칙에 따라 분대가 바뀌며 마릿수 상한이 0이면 거절됩니다.
    /// </summary>
    /// <param name="useAuthoredPoint">참이면 등록한 스폰 지점을, 거짓이면 월드 영역을 지정합니다.</param>
    /// <param name="maxCountScale">야간 규칙이 일반 편성의 최대 마릿수에 적용할 배율입니다.</param>
    [TestCase(false, 1f)]
    [TestCase(false, 0f)]
    [TestCase(true, 1f)]
    [TestCase(true, 0f)]
    public void FixedOriginPlan_OnlyEventRequestKeepsPresetAndSkipsSharedBudget(bool useAuthoredPoint, float maxCountScale)
    {
        var catalog = Create<EnemySquadPresetCatalog>();
        // 점유 셀이 없어도 이벤트로 요청한 분대는 일반 자동 편성의 최소 점유율 제한을 받지 않습니다.
        SetReferences(catalog, "squadPresets",
            CreatePreset("EventPreset", 2, excludeFromProduction: true, minimumCapturePercent: 100),
            CreatePreset("Normal", 1));
        var profile = CreateNightProfile("Normal", maxCountScale);
        var snapshot = CreateSnapshot();
        var night = new MatchEnvironmentSnapshot(snapshot.MatchId, 1, 30, default, new DefinitionId("night"));
        var registry = new SpawnPointRegistry();
        EncounterSpawnPlacement placement;
        if (useAuthoredPoint)
        {
            var pointObject = new GameObject("Night ambush point");
            _objects.Add(pointObject);
            pointObject.transform.position = new Vector3(1, 1, 0);
            var point = pointObject.AddComponent<SpawnPoint>();
            registry.Initialize(new[] { point });
            placement = new EncounterSpawnPlacement(EncounterSpawnOrigin.AtPoint(new DefinitionId(point.SpawnPointId)));
        }
        else
        {
            var area = new SpawnArea(new BattlefieldPoint(1, 1), 1, 1, 0);
            placement = new EncounterSpawnPlacement(EncounterSpawnOrigin.AtWorld(area), area);
        }

        var region = RegionGridSnapshot.FromCapturedCells(snapshot.MatchId, Guid.NewGuid(), 1,
            RegionPolicyMode.Static, new RegionGridDefinition(snapshot.Grid.Configuration), Array.Empty<int>());
        var planner = new EncounterPlanner(snapshot.MatchId, catalog, _enemies,
            new EncounterBudgetSettings { baseBudget = 1, maximumBudget = 1 });
        var assembly = typeof(EncounterPlanner).Assembly;
        var collection = Activator.CreateInstance(assembly.GetType("TeamHJD.Game.Enemies.Encounter.EncounterCollection", true),
            snapshot, region, registry, Array.Empty<TargetableComponent>(), 0, null);
        var situation = Activator.CreateInstance(assembly.GetType("TeamHJD.Game.Enemies.Encounter.EncounterSituation", true), collection);
        const BindingFlags internalInstance = BindingFlags.Instance | BindingFlags.NonPublic;
        var tryPlan = typeof(EncounterPlanner).GetMethod("TryPlan", internalInstance);
        var budget = typeof(EncounterPlanner).GetProperty("CapturedBudget", internalInstance);

        var cause = Guid.NewGuid();
        var requestContext = new MatchRequestContext(snapshot.MatchId, Guid.NewGuid(), new PlayerId("host"));
        var presetId = new DefinitionId("EventPreset");
        var eventRequest = EncounterRequest.ForEvent(requestContext, presetId, 1, placement.Origin, cause);
        IReadOnlyList<SpawnInstruction> Plan(EncounterRequest request, bool shouldPlan, string expectedPolicy)
        {
            var context = new EncounterExecutionContext(snapshot.MatchId, 1, snapshot.Revision, request.Source, presetId.Value,
                night, causeEventId: cause, placement: placement);
            object[] planningArguments = { situation, presetId.Value, request.MaximumEnemyCount, new SquadSelectionSettings(), null,
                context, profile, null, null, false, request.EventPresetSetCount };
            var isPlanned = (bool)tryPlan.Invoke(planner, planningArguments);
            Assert.That(isPlanned, Is.EqualTo(shouldPlan), planningArguments[RejectionReasonOutputIndex] as string);
            var plan = planningArguments[PlanOutputIndex];
            Assert.That(plan.GetType().GetProperty("EnvironmentPolicy").GetValue(plan), Is.EqualTo(expectedPolicy));
            return (IReadOnlyList<SpawnInstruction>)plan.GetType().GetProperty("Instructions").GetValue(plan);
        }

        var eventPlans = Plan(eventRequest, true, "neutral");
        Assert.That(eventPlans.Single().SquadOrder, Is.EqualTo("EventPreset"));
        Assert.That(eventPlans.Single().SpawnPointCandidates, Is.Empty);
        Assert.That(eventPlans.Sum(CountEnemies), Is.EqualTo(2));
        Assert.That(budget.GetValue(planner), Is.EqualTo(0));
        var twoSets = EncounterRequest.ForEvent(requestContext, presetId, 2, placement.Origin, cause);
        Assert.That(twoSets.GetPayloadKey(), Is.Not.EqualTo(eventRequest.GetPayloadKey()));
        Assert.That(Plan(twoSets, true, "neutral").Sum(CountEnemies), Is.EqualTo(4));
        Assert.That(budget.GetValue(planner), Is.EqualTo(0));

        foreach (var source in new[] { EncounterRequestSource.DebugWindow, EncounterRequestSource.SituationEvent })
        {
            var regular = new EncounterRequest(requestContext, presetId, 2, source, placement.Origin, cause);
            Assert.That(regular.GetPayloadKey(), Is.Not.EqualTo(eventRequest.GetPayloadKey()));
            var regularPlans = Plan(regular, maxCountScale > 0f, "night-test");
            if (maxCountScale > 0f)
            {
                Assert.That(regularPlans.Single().SquadOrder, Is.EqualTo("Normal"));
                Assert.That(regularPlans.Sum(CountEnemies), Is.EqualTo(1));
            }
            else
                Assert.That(regularPlans, Is.Empty);
        }
        Assert.That(budget.GetValue(planner), Is.EqualTo(1));
    }

    /// <summary>
    /// 포탑이 없어 일반 편성이 불가능해도 이벤트는 활성 지점 중 병력이 적은 셀을 우선합니다.
    /// 후보가 여러 개여도 두 세트의 수량을 첫 지점 한 곳에만 배정하고 일반 예산은 사용하지 않습니다.
    /// </summary>
    [Test]
    public void AutomaticEventOrigin_PrioritizesEligiblePointsWithoutTurretOrProductionBudget()
    {
        var snapshot = CreateSnapshot(participants: new BattlefieldDynamicSpatialInput(
            new[] { new PlayerSpatialInput(new EntityId("player"), new BattlefieldPoint(-7, 1)) },
            new[] { new EnemySpatialInput(new EntityId("enemy"), new BattlefieldPoint(3, 1)) }));
        var region = RegionGridSnapshot.FromCapturedCells(snapshot.MatchId, Guid.NewGuid(), 1,
            RegionPolicyMode.Static, new RegionGridDefinition(snapshot.Grid.Configuration), Array.Empty<int>());
        var catalog = Create<EnemySquadPresetCatalog>();
        SetReferences(catalog, "squadPresets", CreatePreset("event", 2, excludeFromProduction: true, minimumCapturePercent: 100));
        var planner = new EncounterPlanner(snapshot.MatchId, catalog, _enemies,
            new EncounterBudgetSettings { baseBudget = 1, maximumBudget = 1 });

        SpawnPoint Point(string id, float x)
        {
            var owner = new GameObject(id);
            _objects.Add(owner);
            owner.transform.position = new Vector3(x, 1, 0);
            var point = owner.AddComponent<SpawnPoint>();
            var data = new SerializedObject(point);
            data.FindProperty("spawnPointId").stringValue = id;
            data.ApplyModifiedPropertiesWithoutUndo();
            return point;
        }

        var disabled = Point("disabled", -5);
        disabled.SetEnemySpawnEnabled(false);
        var registry = new SpawnPointRegistry();
        registry.Initialize(new[] { Point("A", 3), Point("C", 5), Point("B", 1), Point("player", -7), disabled });
        var collection = new EncounterCollection(snapshot, region, registry, Array.Empty<TargetableComponent>(), 1);
        var situation = new EncounterProcessor().Process(collection);
        Assert.That(situation.Candidates, Is.Empty);

        // B와 C의 부하가 같아 ID 순으로 B가 앞서며, 기존 적이 있는 A는 마지막입니다.
        var context = new EncounterExecutionContext(snapshot.MatchId, 1, snapshot.Revision,
            EncounterRequestSource.SituationEvent, "event", origin: EncounterSpawnOrigin.Automatic);
        Assert.That(planner.TryPlan(situation, "event", 0, new SquadSelectionSettings(), null, context, null,
            out var plan, out var reason, eventPresetSetCount: 2), Is.True, reason);
        var instruction = plan.Instructions.Single();
        Assert.That(instruction.SpawnPointCandidates, Is.EqualTo(new[] { "B", "C", "A" }));
        Assert.That(instruction.SpawnPointId, Is.EqualTo("B"));
        Assert.That(instruction.SquadOrder, Is.EqualTo("event"));
        Assert.That(CountEnemies(instruction), Is.EqualTo(4));
        Assert.That(plan.Candidates.Single(c => c.Id == "B").AssignedSets, Is.EqualTo(2));
        Assert.That(plan.Candidates.Where(c => c.Id != "B").All(c => c.CellPendingEnemies == 0), Is.True);
        Assert.That(planner.CapturedBudget, Is.Zero);
    }

    /// <summary>같은 셀의 중복 ID는 한 번만 사용하고, 계획을 반복해도 실제 생성 결과를 기록한 뒤에만 순서가 바뀝니다.</summary>
    [Test]
    public void AutomaticEventOrigin_ChangesPriorityOnlyAfterActualSpawn()
    {
        var snapshot = CreateSnapshot();
        var planner = CreatePlanner(CreatePreset("event", 1));
        var context = new EncounterExecutionContext(snapshot.MatchId, 1, snapshot.Revision,
            EncounterRequestSource.SituationEvent, origin: EncounterSpawnOrigin.Automatic);
        var candidates = new[] { CreateSpawnCandidate("B", 1, 1), CreateSpawnCandidate("A", 1, 1), CreateSpawnCandidate("A", 1, 1) };
        IReadOnlyList<string> Plan()
        {
            Assert.That(planner.TryPlanEventPreset("event", 1, null, snapshot, context, candidates, out var plans), Is.True);
            return plans.Single().SpawnPointCandidates;
        }

        var original = Plan();
        Assert.That(original, Is.EqualTo(new[] { "A", "B" }));
        Assert.That(Plan(), Is.EqualTo(original));
        planner.RecordExecuted(snapshot, new[] { new SpawnDecisionSnapshot.Actual("A", "unit", "1", new BattlefieldPoint(1, 1)) });
        Assert.That(Plan(), Is.EqualTo(new[] { "B", "A" }));
        Assert.That(original, Is.EqualTo(new[] { "A", "B" }));
    }

    /// <summary>후보가 전장 밖에 있거나 지정 위치 해석이 누락되면 임의 지점으로 대체하지 않고 계획을 거절합니다.</summary>
    [Test]
    public void EventOrigin_RejectsUnavailableOrInconsistentPlacement()
    {
        var snapshot = CreateSnapshot();
        var planner = CreatePlanner(CreatePreset("event", 1));
        var area = new SpawnArea(new BattlefieldPoint(1, 1), 1, 1, 0);
        var world = EncounterSpawnOrigin.AtWorld(area);
        var delayed = EncounterSpawnOrigin.AtWorld(area, SpawnDeliveryMode.AirDrop);
        void AssertRejected(EncounterSpawnOrigin origin, EncounterSpawnPlacement placement, double x = 1)
        {
            var context = new EncounterExecutionContext(snapshot.MatchId, 1, snapshot.Revision,
                EncounterRequestSource.SituationEvent, origin: origin, placement: placement);
            Assert.That(planner.TryPlanEventPreset("event", 1, null, snapshot, context,
                new[] { CreateSpawnCandidate("A", x, 1) }, out var plans), Is.False);
            Assert.That(plans, Is.Empty);
        }

        AssertRejected(EncounterSpawnOrigin.Automatic, null, 100);
        AssertRejected(world, null);
        AssertRejected(EncounterSpawnOrigin.Automatic, new EncounterSpawnPlacement(world, area));
        AssertRejected(delayed, new EncounterSpawnPlacement(delayed, area));
    }

    /// <summary>호출자가 원본 배열을 변경해도 실행기에 전달할 첫 지점과 대체 순서가 일치해야 합니다.</summary>
    [Test]
    public void AutomaticEventInstruction_CopiesPointOrder()
    {
        var ids = new[] { "A", "B" };
        var instruction = new SpawnInstruction("event", new[] { new EnemySpawnEntry("unit", 1) }, ids,
            EnemyTargetRule.PlayerOrTurret);
        Array.Reverse(ids);
        Assert.That(instruction.SpawnPointId, Is.EqualTo("A"));
        Assert.That(instruction.SpawnPointCandidates, Is.EqualTo(new[] { "A", "B" }));
        Assert.Throws<NotSupportedException>(() => ((IList<string>)instruction.SpawnPointCandidates)[0] = "C");
    }

    [Test]
    public void AutomaticPlan_SharesRequestBudgetAndRegionalBudgetAcrossPoints()
    {
        var planner = CreatePlanner(CreatePreset("three", 3));
        var points = new[] { CreateSpawnCandidate("a", -7, 0), CreateSpawnCandidate("b", -6.5, 0), CreateSpawnCandidate("c", 7, 0) };
        var request = new AreaSpawnPlanRequest(10, 500, new[]
        {
            new SpawnBudgetAllocation("west", 4, new[] { "a", "b" }),
            new SpawnBudgetAllocation("east", 9, new[] { "c" })
        });
        Assert.That(TryPlanAtPoints(planner, request, points, CreateSnapshot(), new SquadSelectionSettings(),
            new FixedRandom(), out var plans), Is.True);
        Assert.That(plans.Sum(CountEnemies), Is.EqualTo(9));
        Assert.That(plans.Where(p => p.SpawnPointId != "c").Sum(CountEnemies), Is.EqualTo(3));
        Assert.That(plans.Where(p => p.SpawnPointId == "c").Sum(CountEnemies), Is.EqualTo(6));
        Assert.That(plans.All(p => CountEnemies(p) == 3), Is.True);
    }

    [Test]
    public void AutomaticPlan_CountLimitDoesNotProducePartialSquads()
    {
        var planner = CreatePlanner(CreatePreset("three", 3));
        Assert.That(TryPlanAtPoints(planner, new AreaSpawnPlanRequest(100, 5),
            new[] { CreateSpawnCandidate("a", -3, 0), CreateSpawnCandidate("b", 3, 0) }, CreateSnapshot(), new SquadSelectionSettings(),
            new FixedRandom(), out var plans), Is.True);
        Assert.That(plans.Sum(CountEnemies), Is.EqualTo(3));
    }

    [Test]
    public void AutomaticPlan_ClonedPointsShareCellCapacityWithDifferentSquadSizes()
    {
        var planner = CreatePlanner(CreatePreset("two", 2), CreatePreset("three", 3));
        var settings = new SquadSelectionSettings { maxEnemiesPerCell = 5 };
        Assert.That(TryPlanAtPoints(planner, new AreaSpawnPlanRequest(100, 500),
            new[] { CreateSpawnCandidate("a", -7, 0), CreateSpawnCandidate("b", -6.5, 0) }, CreateSnapshot(), settings,
            new FixedRandom(), out var plans), Is.True);
        int count = plans.Sum(CountEnemies);
        Assert.That(count, Is.InRange(3, 5));
        Assert.That(planner.LastCandidates.All(c => c.CellPendingEnemies == count), Is.True);
        Assert.That(plans.All(p => CountEnemies(p) == 2 || CountEnemies(p) == 3), Is.True);
    }

    [Test]
    public void AutomaticPlan_ExhaustedRegionDoesNotBlockAnotherRegion()
    {
        var planner = CreatePlanner(CreatePreset("three", 3));
        var request = new AreaSpawnPlanRequest(100, 500, new[]
        {
            new SpawnBudgetAllocation("empty", 1, new[] { "a" }),
            new SpawnBudgetAllocation("funded", 6, new[] { "b" })
        });
        Assert.That(TryPlanAtPoints(planner, request, new[] { CreateSpawnCandidate("a", -3, 0), CreateSpawnCandidate("b", 3, 0) },
            CreateSnapshot(), new SquadSelectionSettings(), new FixedRandom(), out var plans), Is.True);
        Assert.That(plans.Sum(CountEnemies), Is.EqualTo(6));
        Assert.That(plans.All(p => p.SpawnPointId == "b"), Is.True);
    }

    [Test]
    public void AutomaticPlan_DifferentLocalSituationsSelectDifferentPresets()
    {
        var planner = CreatePlanner(CreatePreset("backline", 2, EnemySquadRole.Backline), CreatePreset("patrol", 2));
        var points = new[] { CreateSpawnCandidate("left", -3, 0), CreateSpawnCandidate("right", 7, 0) };
        var positions = points.ToDictionary(point => point.Id, point => point.Position);
        var attacks = new Dictionary<string, TargetAttackType>
        {
            ["left"] = TargetAttackType.Area,
            ["right"] = TargetAttackType.None
        };
        Assert.That(planner.TryPlan(new AreaSpawnPlanRequest(4, 4), points, CreateSnapshot(), positions,
            attacks, 0, Array.Empty<BattlefieldPoint>(), new SquadSelectionSettings(),
            new FixedRandom(), out var plans), Is.True);
        Assert.That(plans.Single(p => p.SpawnPointId == "left").SquadOrder, Is.EqualTo("backline"));
        Assert.That(plans.Single(p => p.SpawnPointId == "right").SquadOrder, Is.EqualTo("patrol"));
    }

    [Test]
    public void AutomaticPlan_SameTargetCellSharesBudgetRegardlessOfSpawnPointCount()
    {
        var preset = CreatePreset("three", 3);
        var settings = new SquadSelectionSettings { nearbyCellRadius = 0, maxEnemiesPerCell = 50 };
        int[] Run(bool addPoint)
        {
            var planner = CreatePlanner(preset);
            var points = addPoint
                ? new[] { CreateSpawnCandidate("a", -7, 0), CreateSpawnCandidate("a-copy", -6.5, 0), CreateSpawnCandidate("b", 7, 0) }
                : new[] { CreateSpawnCandidate("a", -7, 0), CreateSpawnCandidate("b", 7, 0) };
            var targets = points.ToDictionary(p => p.Id, p => new BattlefieldPoint(p.Id == "b" ? 3 : -3, 0));
            var attacks = points.ToDictionary(p => p.Id, p => TargetAttackType.None);
            Assert.That(planner.TryPlan(new AreaSpawnPlanRequest(30, 500), points, CreateSnapshot(), targets,
                attacks, 0, new[] { new BattlefieldPoint(-3, 0) }, settings, new FixedRandom(), out var plans), Is.True);
            foreach (SpawnBudgetAllocation allocation in planner.LastBudgetAllocations)
                Assert.That(plans.Where(p => allocation.SpawnPointIds.Contains(p.SpawnPointId)).Sum(CountEnemies),
                    Is.LessThanOrEqualTo(allocation.Budget));
            Assert.That(plans.Sum(CountEnemies), Is.LessThanOrEqualTo(30));
            Assert.That(planner.LastBudgetAllocations.Count, Is.EqualTo(2));
            return planner.LastBudgetAllocations.OrderBy(a => a.Id).Select(a => a.Budget).ToArray();
        }
        Assert.That(Run(true), Is.EqualTo(Run(false)));
    }

    [Test]
    public void Session_BudgetAreasExcludeOccupiedAndFullCellsAndRespectCheapestFittingPreset()
    {
        var source = new BattlefieldDynamicSpatialInput(
            new[] { new PlayerSpatialInput(new EntityId("blocking-player"), new BattlefieldPoint(-7, 0)) },
            new[] { new EnemySpatialInput(new EntityId("existing"), new BattlefieldPoint(3, 0)) });
        var points = new[] { CreateSpawnCandidate("blocked", -7, 0), CreateSpawnCandidate("full", 3, 0), CreateSpawnCandidate("free", 7, 0) };
        var session = new SpawnPointSpatialPolicy().BeginPlanning(CreateSnapshot(null, source), points,
            new SquadSelectionSettings { maxEnemiesPerCell = 1 });
        var targets = points.ToDictionary(p => p.Id, p => new BattlefieldPoint(0, 0));
        var areas = session.GetBudgetAreas(targets, 1, Array.Empty<BattlefieldPoint>(), capacity => capacity >= 1 ? 6 : 0);
        Assert.That(areas.Count, Is.EqualTo(1));
        Assert.That(areas[0].SpawnPointIds, Is.EqualTo(new[] { "free" }));
        Assert.That(areas[0].MinimumCost, Is.EqualTo(6));
    }

    [Test]
    public void Session_TargetCountsExcludeSourceReservations()
    {
        var dynamicInput = new BattlefieldDynamicSpatialInput(Array.Empty<PlayerSpatialInput>(),
            new[] { new EnemySpatialInput(new EntityId("existing"), new BattlefieldPoint(-1, 0)) });
        var a = CreateSpawnCandidate("a", -3, 0);
        var b = CreateSpawnCandidate("b", -1, 0);
        var session = new SpawnPointSpatialPolicy().BeginPlanning(CreateSnapshot(null, dynamicInput),
            new[] { a, b }, new SquadSelectionSettings());
        session.Reserve(a, 3);
        Assert.That(session.GetAreaContext(b, b.Position, 1, Array.Empty<BattlefieldPoint>()).CellEnemyCount, Is.EqualTo(1));
        Assert.That(session.GetAreaContext(b, b.Position, 1, Array.Empty<BattlefieldPoint>()).NearbyEnemyCount, Is.EqualTo(1));
        session.Reserve(b, 2);
        Assert.That(session.GetAreaContext(a, b.Position, 1, Array.Empty<BattlefieldPoint>()).CellEnemyCount, Is.EqualTo(3));
        Assert.That(session.GetAreaContext(a, b.Position, 1, Array.Empty<BattlefieldPoint>()).NearbyEnemyCount, Is.EqualTo(1));
    }

    [Test]
    public void AutomaticPlan_UnavailableAuthorityRandomDoesNotPlanOrConsumeRandom()
    {
        var random = new FixedRandom { IsAvailable = false };
        Assert.That(TryPlanAtPoints(CreatePlanner(CreatePreset("two", 2)), new AreaSpawnPlanRequest(10, 10),
            new[] { CreateSpawnCandidate("a", 0, 0) }, CreateSnapshot(), new SquadSelectionSettings(), random, out var plans), Is.False);
        Assert.That(plans, Is.Empty);
        Assert.That(random.Calls, Is.Zero);
    }

    [Test]
    public void AutomaticPlan_UnfundedPointsAndZeroWeightPresetsAreExcluded()
    {
        var request = new AreaSpawnPlanRequest(20, 20,
            new[] { new SpawnBudgetAllocation("other", 20, new[] { "not-in-map" }) });
        var random = new FixedRandom();
        var planner = CreatePlanner(CreatePreset("two", 2));
        Assert.That(TryPlanAtPoints(planner, request, new[] { CreateSpawnCandidate("a", 0, 0) }, CreateSnapshot(),
            new SquadSelectionSettings(), random, out _), Is.False);
        planner = CreatePlanner(CreatePreset("disabled", 2, EnemySquadRole.Patrol, 0));
        Assert.That(TryPlanAtPoints(planner, new AreaSpawnPlanRequest(20, 20), new[] { CreateSpawnCandidate("a", 0, 0) },
            CreateSnapshot(), new SquadSelectionSettings(), random, out _), Is.False);
        Assert.That(random.Calls, Is.Zero);
    }

    [Test]
    public void AutomaticPlan_ExcludesEventPresetBeforeDrawing()
    {
        var planner = CreatePlanner(CreatePreset("EventPreset", 2, excludeFromProduction: true));
        var random = new FixedRandom();
        Assert.That(TryPlanAtPoints(planner, new AreaSpawnPlanRequest(20, 20), new[] { CreateSpawnCandidate("a", 0, 0) },
            CreateSnapshot(), new SquadSelectionSettings(), random, out var plans), Is.False);
        Assert.That(plans, Is.Empty);
        Assert.That(random.Calls, Is.Zero);
    }

    [Test]
    public void BudgetAllocations_RejectDoubleFundingTheSamePoint()
    {
        Assert.Throws<ArgumentException>(() => new AreaSpawnPlanRequest(20, 20, new[]
        {
            new SpawnBudgetAllocation("one", 10, new[] { "a" }),
            new SpawnBudgetAllocation("two", 10, new[] { "a" })
        }));
    }

    [Test]
    public void Plan_TargetCrowdingDoesNotBlockTheSelectedSpawnPoint()
    {
        var point = CreateSpawnCandidate("a", -7, 0);
        var target = new BattlefieldPoint(7, 0);
        var enemies = Enumerable.Range(0, 30)
            .Select(i => new EnemySpatialInput(new EntityId("crowded-" + i), target)).ToArray();
        var snapshot = CreateSnapshot(null,
            new BattlefieldDynamicSpatialInput(Array.Empty<PlayerSpatialInput>(), enemies));
        var positions = new Dictionary<string, BattlefieldPoint> { [point.Id] = target };
        var planner = CreatePlanner(CreatePreset("two", 2));

        Assert.That(planner.TryPlan(new AreaSpawnPlanRequest(4, 4), new[] { point }, snapshot,
            positions, new Dictionary<string, TargetAttackType>(), 30, Array.Empty<BattlefieldPoint>(), new SquadSelectionSettings(), new FixedRandom(), out var plans), Is.True);
        Assert.That(plans.Sum(CountEnemies), Is.EqualTo(4));
        var session = new SpawnPointSpatialPolicy().BeginPlanning(snapshot, new[] { point }, new SquadSelectionSettings());
        Assert.That(session.GetAreaContext(point, target, 30, Array.Empty<BattlefieldPoint>()).NearbyEnemyCount, Is.EqualTo(30));
        Assert.That(session.GetAreaContext(point, target, 30, Array.Empty<BattlefieldPoint>()).CellEnemyCount, Is.Zero);
    }

    [Test]
    public void TargetSelector_SkipsInsufficientCapacityButPlanningCanIgnoreTheLimit()
    {
        // 실제 분대가 타깃을 고를 때만 수용 인원을 검사합니다. Encounter는 기준 타깃을 조회할 때 이 제한을 적용하지 않습니다.
        var nearest = CreateTarget("near turret", Vector3.right, TargetType.Turret);
        var farther = CreateTarget("far turret", Vector3.right * 2f, TargetType.Turret);
        var candidates = new[] { nearest, farther };
        Assert.That(nearest.TryAssignAttackers(nearest.MaxAttackers - 1), Is.True);

        Assert.That(RuntimeTargetSelector.TryFindNearest(
            Vector3.zero, candidates, TargetType.Turret, out var selected, 2), Is.True);
        Assert.That(selected, Is.SameAs(farther));

        // 편성 판단용 조회는 인원을 전달하지 않아 가장 가까운 터렛을 유지합니다.
        Assert.That(RuntimeTargetSelector.TryFindNearest(
            Vector3.zero, candidates, TargetType.Turret, out selected), Is.True);
        Assert.That(selected, Is.SameAs(nearest));

        Assert.That(farther.TryAssignAttackers(farther.MaxAttackers), Is.True);
        Assert.That(RuntimeTargetSelector.TryFindNearest(
            Vector3.zero, candidates, TargetType.Turret, out selected, 2), Is.False);
        Assert.That(selected, Is.Null);
    }

    [Test]
    public void TargetSelector_TreatsCuAsTurretAndExcludesPlayersAndUnavailableTurrets()
    {
        // CU도 Turret으로 조회하며 정렬용 Z 높이는 최근접 판정에 영향을 주지 않습니다.
        var player = CreateTarget("player", new Vector3(0.1f, 0, 0), TargetType.Player);
        var unavailable = CreateTarget("inactive turret", new Vector3(0.2f, 0, 0), TargetType.Turret);
        unavailable.enabled = false;
        var cu = CreateTarget("CU", new Vector3(1, 0, 100), TargetType.Turret);
        var fartherTurret = CreateTarget("turret", new Vector3(2, 0, 0), TargetType.Turret);
        var candidates = new[] { player, unavailable, fartherTurret, cu };

        Assert.That(RuntimeTargetSelector.TryFindNearest(Vector3.zero, candidates, TargetType.Turret, out var selected), Is.True);
        Assert.That(selected, Is.SameAs(cu));
        cu.SetHealth(0, 10);
        Assert.That(RuntimeTargetSelector.TryFindNearest(Vector3.zero, candidates, TargetType.Turret, out selected), Is.True);
        Assert.That(selected, Is.SameAs(fartherTurret));
        fartherTurret.SetHealth(0, 10);
        Assert.That(RuntimeTargetSelector.TryFindNearest(Vector3.zero, candidates, TargetType.Turret, out selected), Is.False);
        Assert.That(selected, Is.Null);
    }

    [Test]
    public void Plan_MissingTargetPositionDoesNotConsumeRandom()
    {
        var random = new FixedRandom();
        var planner = CreatePlanner(CreatePreset("two", 2));
        Assert.That(planner.TryPlan(new AreaSpawnPlanRequest(10, 10), new[] { CreateSpawnCandidate("a", 0, 0) },
            CreateSnapshot(), new Dictionary<string, BattlefieldPoint>(), new Dictionary<string, TargetAttackType>(),
            0, Array.Empty<BattlefieldPoint>(), new SquadSelectionSettings(), random, out var plans), Is.False);
        Assert.That(plans, Is.Empty);
        Assert.That(random.Calls, Is.Zero);
    }

    [TestCase(200, 1000, 20f, true)]
    [TestCase(201, 1000, 20f, false)]
    [TestCase(300, 1000, 30f, true)]
    [TestCase(301, 1000, 30f, false)]
    [TestCase(0, 0, 20f, true)]
    [TestCase(0, 1000, 0f, true)]
    [TestCase(1, 1000, 0f, false)]
    [TestCase(1000, 1000, 100f, true)]
    public void PercentageThreshold_SelectsSparseOrCrowdedWeight(
        int nearby, int total, float threshold, bool expectedSparse)
    {
        var settings = new SquadSelectionSettings { sparseEnemyPercentage = threshold };
        var area = new SpawnAreaContext(0, nearby, total, false, TargetAttackType.None);
        Assert.That(SquadSelectionPolicy.CalculateRoleWeight(EnemySquadRole.Patrol, area, settings),
            Is.EqualTo(expectedSparse ? 12d : 4d));
        Assert.That(SquadSelectionPolicy.CalculateRoleWeight(EnemySquadRole.Sustain, area, settings),
            Is.EqualTo(expectedSparse ? 2d : 6d));
        Assert.That(area.NearbyEnemyPercentage,
            Is.EqualTo(total == 0 ? 0d : (double)nearby / total * 100d));
    }

    [TestCase(-1f)]
    [TestCase(101f)]
    [TestCase(float.NaN)]
    [TestCase(float.PositiveInfinity)]
    public void PercentageThreshold_RejectsInvalidSettings(float threshold)
    {
        Assert.That(new SquadSelectionSettings { sparseEnemyPercentage = threshold }.IsValid, Is.False);
    }

    [TestCase(0, 0, true)]
    [TestCase(-2, 0, true)]
    [TestCase(3.9, 3.9, true)]
    [TestCase(4, 0, false)]
    [TestCase(-2.1, 0, false)]
    [TestCase(100, 0, false)]
    public void Session_PlayerPresenceUsesTheTargetNeighbourhood(double x, double y, bool expected)
    {
        var point = CreateSpawnCandidate("spawn", -7, 0);
        var session = new SpawnPointSpatialPolicy().BeginPlanning(CreateSnapshot(), new[] { point }, new SquadSelectionSettings());
        var area = session.GetAreaContext(point, new BattlefieldPoint(0, 0), 0,
            new[] { new BattlefieldPoint(x, y) });
        Assert.That(area.HasNearbyPlayer, Is.EqualTo(expected));
    }

    [Test]
    public void Session_OneNearbyPlayerIsEnoughAndTheTargetAreaIsCached()
    {
        var a = CreateSpawnCandidate("a", -7, 0);
        var b = CreateSpawnCandidate("b", -6.5, 0);
        var settings = new SquadSelectionSettings();
        var snapshot = CreateSnapshot();
        var session = new SpawnPointSpatialPolicy().BeginPlanning(snapshot, new[] { a, b }, settings);
        var players = new CountingPlayerPositions(new BattlefieldPoint(8, 0), new BattlefieldPoint(1, 0), new BattlefieldPoint(9, 0));
        var target = new BattlefieldPoint(0, 0);
        Assert.That(session.GetAreaContext(a, target, 0, players).HasNearbyPlayer, Is.True);
        Assert.That(players.Visits, Is.EqualTo(2));
        Assert.That(session.GetAreaContext(b, target, 0, players).HasNearbyPlayer, Is.True);
        Assert.That(players.Visits, Is.EqualTo(2));
    }

    [Test]
    public void Session_RawGridPlayerPresenceDoesNotReplaceValidPlayerPositions()
    {
        var raw = new BattlefieldDynamicSpatialInput(
            new[] { new PlayerSpatialInput(new EntityId("unavailable-player"), new BattlefieldPoint(0, 0)) },
            Array.Empty<EnemySpatialInput>());
        var point = CreateSpawnCandidate("spawn", -7, 0);
        var snapshot = CreateSnapshot(null, raw);
        var session = new SpawnPointSpatialPolicy().BeginPlanning(snapshot, new[] { point }, new SquadSelectionSettings());
        var area = session.GetAreaContext(point, new BattlefieldPoint(0, 0), 0, Array.Empty<BattlefieldPoint>());
        Assert.That(area.HasNearbyPlayer, Is.False);
    }

    [TestCase(0, 1d)]
    [TestCase(1, 3d)]
    [TestCase(3, 3d)]
    public void Plan_PlayerPresenceBoostsAmbushOnce(int playerCount, double expectedWeight)
    {
        var point = CreateSpawnCandidate("spawn", -7, 0);
        var snapshot = CreateSnapshot();
        var settings = new SquadSelectionSettings();
        var players = Enumerable.Repeat(new BattlefieldPoint(0, 0), playerCount).ToArray();
        var session = new SpawnPointSpatialPolicy().BeginPlanning(snapshot, new[] { point }, settings);
        var area = session.GetAreaContext(point, new BattlefieldPoint(0, 0), 0, players);
        var ambush = CreatePreset("ambush", 2, EnemySquadRole.Ambush);
        Assert.That(SquadSelectionPolicy.CalculateRoleWeight(EnemySquadRole.Ambush, area, settings), Is.EqualTo(expectedWeight));
        Assert.That(CreatePlanner(ambush).TryPlan(new AreaSpawnPlanRequest(2, 2), new[] { point }, snapshot,
            new Dictionary<string, BattlefieldPoint> { [point.Id] = new BattlefieldPoint(0, 0) },
            new Dictionary<string, TargetAttackType>(), 0, players, settings, new FixedRandom(), out var plans), Is.True);
        Assert.That(plans.Sum(CountEnemies), Is.EqualTo(2));
    }

    private sealed class CountingPlayerPositions : IReadOnlyList<BattlefieldPoint>
    {
        private readonly BattlefieldPoint[] _positions;
        public int Visits { get; private set; }
        public int Count => _positions.Length;
        public BattlefieldPoint this[int index] => _positions[index];
        public CountingPlayerPositions(params BattlefieldPoint[] positions) => _positions = positions;
        public IEnumerator<BattlefieldPoint> GetEnumerator()
        {
            foreach (var position in _positions)
            {
                Visits++;
                yield return position;
            }
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [TestCase(typeof(FieldCanonTurretLv1), TargetAttackType.SingleTarget)]
    [TestCase(typeof(FieldMissileTurretLV1), TargetAttackType.Area)]
    [TestCase(typeof(ControlUnitHealth), TargetAttackType.None)]
    [TestCase(typeof(FieldLaserTurret), TargetAttackType.Unknown)]
    public void Adapter_ClassifiesTheConnectedSource(Type sourceType, TargetAttackType expected)
    {
        var go = new GameObject("classification source");
        go.SetActive(false);
        _objects.Add(go);
        var source = go.AddComponent(sourceType);
        var adapter = go.AddComponent<DamageableTargetAdapter>();
        var data = new SerializedObject(adapter);
        data.FindProperty("_damageableSource").objectReferenceValue = source;
        data.ApplyModifiedPropertiesWithoutUndo();
        typeof(DamageableTargetAdapter).GetMethod("ResolveDamageable",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(adapter, null);

        Assert.That(adapter.AttackType, Is.EqualTo(expected));
        UnityEngine.Object.DestroyImmediate(source);
        Assert.That(adapter.AttackType, Is.EqualTo(TargetAttackType.Unknown));
    }

    [Test]
    public void Adapter_MissingSourceIsUnknownRatherThanAnUnarmedTarget()
    {
        var go = new GameObject("missing source");
        go.SetActive(false);
        _objects.Add(go);
        Assert.That(go.AddComponent<DamageableTargetAdapter>().AttackType, Is.EqualTo(TargetAttackType.Unknown));
    }

    [TestCase(EnemySquadRole.Patrol, TargetAttackType.None, 200, false, 12d)]
    [TestCase(EnemySquadRole.Patrol, TargetAttackType.None, 200, true, 4d)]
    [TestCase(EnemySquadRole.Patrol, TargetAttackType.Unknown, 200, false, 4d)]
    [TestCase(EnemySquadRole.Assault, TargetAttackType.SingleTarget, 200, false, 6d)]
    [TestCase(EnemySquadRole.Assault, TargetAttackType.SingleTarget, 201, false, 2d)]
    [TestCase(EnemySquadRole.Assault, TargetAttackType.Area, 200, false, 2d)]
    [TestCase(EnemySquadRole.Backline, TargetAttackType.Area, 200, false, 6d)]
    [TestCase(EnemySquadRole.Backline, TargetAttackType.SingleTarget, 200, false, 2d)]
    [TestCase(EnemySquadRole.Summon, TargetAttackType.SingleTarget, 200, false, 6d)]
    [TestCase(EnemySquadRole.Summon, TargetAttackType.Area, 200, false, 2d)]
    [TestCase(EnemySquadRole.Sustain, TargetAttackType.Unknown, 201, false, 6d)]
    [TestCase(EnemySquadRole.Sustain, TargetAttackType.Unknown, 200, false, 2d)]
    [TestCase(EnemySquadRole.Ambush, TargetAttackType.Unknown, 200, true, 3d)]
    public void Policy_UsesRoleWeightAndAttackPatternPopulationAndPlayer(
        EnemySquadRole role, TargetAttackType attackType, int nearby, bool player, double expectedWeight)
    {
        var settings = new SquadSelectionSettings();
        var area = new SpawnAreaContext(0, nearby, 1000, player, attackType);
        Assert.That(SquadSelectionPolicy.CalculateRoleWeight(role, area, settings), Is.EqualTo(expectedWeight));
    }

    [Test]
    public void Session_SharedTargetCellKeepsEachTargetsAttackType()
    {
        var point = CreateSpawnCandidate("spawn", -7, 0);
        var session = new SpawnPointSpatialPolicy().BeginPlanning(CreateSnapshot(), new[] { point }, new SquadSelectionSettings());
        var players = Array.Empty<BattlefieldPoint>();
        var first = session.GetAreaContext(point, new BattlefieldPoint(0, 0), 0, players, TargetAttackType.SingleTarget);
        var second = session.GetAreaContext(point, new BattlefieldPoint(1, 0), 0, players, TargetAttackType.Area);
        Assert.That(first.AttackType, Is.EqualTo(TargetAttackType.SingleTarget));
        Assert.That(second.AttackType, Is.EqualTo(TargetAttackType.Area));
    }

    private TargetableComponent CreateTarget(string name, Vector3 position, TargetType type)
    {
        var targetObject = new GameObject(name);
        _objects.Add(targetObject);
        targetObject.transform.position = position;
        var target = targetObject.AddComponent<TargetableComponent>();
        target.SetTargetType(type);
        target.SetHealth(10, 10);
        return target;
    }

    /// <summary>각 스폰 지점의 위치를 타깃으로 사용해 플레이어와 타깃 공격 유형의 영향 없이 자동 편성을 요청합니다.</summary>
    /// <param name="planner">편성 결과와 실패 사유를 기록할 계획기입니다.</param>
    /// <param name="request">점유율과 생성 한도, 선택적으로 지정한 지역별 예산입니다.</param>
    /// <param name="points">생성 가능한 지점 후보입니다.</param>
    /// <param name="snapshot">기존 적의 수와 셀별 배치 상태를 조회할 전장 정보입니다.</param>
    /// <param name="settings">역할별 가중치와 공간 제약 설정입니다.</param>
    /// <param name="random">추첨 결과와 호출 횟수를 확인할 난수원입니다.</param>
    /// <param name="plans">계획한 지점별 생성 명령입니다. 실패하면 빈 목록입니다.</param>
    /// <returns>한 세트 이상을 배치하면 true입니다.</returns>
    private static bool TryPlanAtPoints(SpawnCompositionPlanner planner, AreaSpawnPlanRequest request,
        IReadOnlyList<SpatialSpawnCandidate> points, BattlefieldSpatialSnapshot snapshot,
        SquadSelectionSettings settings, IRandomSource random, out IReadOnlyList<SpawnInstruction> plans)
    {
        var targetPositions = points.ToDictionary(point => point.Id, point => point.Position);
        int totalEnemyCount = snapshot.Grid.Cells.Sum(cell => cell.EnemyCount) + snapshot.Grid.OutOfBoundsEnemyIds.Count;
        var targetAttackTypes = points.ToDictionary(point => point.Id, point => TargetAttackType.None);
        return planner.TryPlan(request, points, snapshot, targetPositions, targetAttackTypes,
            totalEnemyCount, Array.Empty<BattlefieldPoint>(), settings, random, out plans);
    }

    /// <summary>직전 편성에서 EncounterPlanner로 전달되는 거절 사유를 읽습니다.</summary>
    /// <param name="planner">직전 요청을 처리한 편성 계획기입니다.</param>
    /// <returns>직전 요청의 거절 사유입니다. 성공했거나 별도로 기록한 사유가 없으면 null입니다.</returns>
    private static string ReadLastRejectionReason(SpawnCompositionPlanner planner) =>
        (string)typeof(SpawnCompositionPlanner).GetProperty("LastRejectionReason",
            BindingFlags.Instance | BindingFlags.NonPublic).GetValue(planner);

    /// <summary>실제 에셋을 변경하지 않고 비용이 한 마리당 1인 단일 종류의 임시 분대를 구성합니다.</summary>
    /// <param name="squadOrder">계획 결과에서 분대를 구분할 명령 ID입니다.</param>
    /// <param name="enemiesPerSet">한 세트의 마릿수입니다.</param>
    /// <param name="role">자동 추첨할 때 사용하는 분대 역할입니다.</param>
    /// <param name="selectionWeight">같은 역할 안에서의 추첨 가중치입니다.</param>
    /// <param name="excludeFromProduction">일반 자동 추첨과 환경 지정에서 항상 제외할지 결정합니다.</param>
    /// <param name="minimumCapturePercent">자동 추첨을 허용하는 최소 점유율이며 0부터 100까지의 정수입니다.</param>
    /// <returns>테스트가 끝날 때 해제하는 임시 프리셋입니다.</returns>
    private EnemySquadPreset CreatePreset(string squadOrder, int enemiesPerSet, EnemySquadRole role = EnemySquadRole.Patrol,
        int selectionWeight = 1, bool excludeFromProduction = false, int minimumCapturePercent = 0)
    {
        var preset = Create<EnemySquadPreset>();
        var serializedPreset = new SerializedObject(preset);
        serializedPreset.FindProperty("_squadOrder").stringValue = squadOrder;
        serializedPreset.FindProperty("role").intValue = (int)role;
        serializedPreset.FindProperty("selectionWeight").intValue = selectionWeight;
        serializedPreset.FindProperty("excludeFromProduction").boolValue = excludeFromProduction;
        serializedPreset.FindProperty("minimumCapturePercent").intValue = minimumCapturePercent;
        var composition = serializedPreset.FindProperty("_composition");
        composition.arraySize = 1;
        composition.GetArrayElementAtIndex(0).FindPropertyRelative("_enemyId").stringValue = "unit";
        composition.GetArrayElementAtIndex(0).FindPropertyRelative("_weight").intValue = enemiesPerSet;
        serializedPreset.ApplyModifiedPropertiesWithoutUndo();
        return preset;
    }

    /// <summary>야간에 분대를 지정하고 최대 마릿수를 조정하는 환경 규칙을 만듭니다.</summary>
    /// <param name="presetOverride">야간에 사용할 분대의 명령 ID입니다.</param>
    /// <param name="maxCountScale">마릿수 상한에 적용할 배율입니다. 직렬화된 필드명은 budgetScale이며 비용 예산은 유지됩니다.</param>
    /// <returns>야간 규칙 하나를 담은 임시 프로필입니다.</returns>
    private EncounterEnvironmentProfile CreateNightProfile(string presetOverride, float maxCountScale = 1f)
    {
        var profile = Create<EncounterEnvironmentProfile>();
        var serialized = new SerializedObject(profile);
        var rules = serialized.FindProperty("rules");
        rules.arraySize = 1;
        var rule = rules.GetArrayElementAtIndex(0);
        rule.FindPropertyRelative("ruleId").stringValue = "night-test";
        rule.FindPropertyRelative("timeOfDayId").stringValue = "night";
        rule.FindPropertyRelative("presetOverride").stringValue = presetOverride;
        rule.FindPropertyRelative("budgetScale").floatValue = maxCountScale;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        return profile;
    }

    private SpawnCompositionPlanner CreatePlanner(params EnemySquadPreset[] presets)
    {
        var catalog = Create<EnemySquadPresetCatalog>();
        SetReferences(catalog, "squadPresets", presets);
        return new SpawnCompositionPlanner(catalog, _enemies);
    }

    private T Create<T>() where T : ScriptableObject
    {
        T value = ScriptableObject.CreateInstance<T>();
        _objects.Add(value);
        return value;
    }

    private static void SetReferences(UnityEngine.Object target, string field, params UnityEngine.Object[] values)
    {
        var data = new SerializedObject(target);
        var list = data.FindProperty(field);
        list.arraySize = values.Length;
        for (int i = 0; i < values.Length; i++) list.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        data.ApplyModifiedPropertiesWithoutUndo();
    }

    private static int CountEnemies(SpawnInstruction plan) => plan.Enemies.Sum(entry => entry.Count);
    private static SpatialSpawnCandidate CreateSpawnCandidate(string id, double x, double y) => new(id, new BattlefieldPoint(x, y));
    private static TurretSpatialInput CreateTurret(string id, double x, double y) => new(new EntityId(id), new BattlefieldPoint(x, y));

    /// <summary>자동 편성에 사용할 전장을 만듭니다. 지역 정보를 함께 검사할 때는 같은 격자 설정을 전달합니다.</summary>
    /// <param name="turrets">전장에 배치할 시설입니다. 생략하면 비어 있습니다.</param>
    /// <param name="participants">셀별 병력과 플레이어 정보입니다. 생략하면 비어 있습니다.</param>
    /// <param name="gridConfiguration">전장 격자의 크기와 위치입니다. 생략하면 기존 10×10 격자를 사용합니다.</param>
    /// <returns>테스트용 Match에 속한 전장 스냅샷입니다.</returns>
    private static BattlefieldSpatialSnapshot CreateSnapshot(BattlefieldSpatialInput turrets = null,
        BattlefieldDynamicSpatialInput participants = null, BattlefieldGridConfiguration gridConfiguration = null)
    {
        turrets ??= BattlefieldSpatialInput.Empty;
        participants ??= BattlefieldDynamicSpatialInput.Empty;
        gridConfiguration ??= new BattlefieldGridConfiguration(new BattlefieldPoint(0, 0), 0, 20, 20, 10, 10);
        var grid = new BattlefieldGridBuilder().Build(gridConfiguration, turrets, participants);
        return BattlefieldSpatialSnapshot.CreateMatchSnapshot(new BattlefieldTopologyBuilder().Build(turrets),
            new MatchId("automatic-planning-test"), 1, grid);
    }

    /// <summary>테스트마다 같은 추첨 결과를 얻도록 구간의 중간값을 반환하고, 추첨을 건너뛰었는지 확인할 수 있도록 호출 횟수를 기록합니다.</summary>
    private sealed class FixedRandom : IRandomSource
    {
        public bool IsAvailable { get; set; } = true;
        public int Calls { get; private set; }
        public double NextDouble(double minInclusive, double maxExclusive)
        {
            Calls++;
            return minInclusive + (maxExclusive - minInclusive) * 0.5d;
        }
        public double NextDouble() => NextDouble(0d, 1d);
        public uint NextUInt32() => throw new NotSupportedException();
        public int NextInt(int minInclusive, int maxExclusive) => throw new NotSupportedException();
        public float NextFloat() => throw new NotSupportedException();
        public float NextFloat(float minInclusive, float maxExclusive) => throw new NotSupportedException();
    }
}
