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
/// 상황별 편성 선택과 공유 예산·수량·셀 수용량 제약을 검사한다.
/// </summary>
public sealed class SquadAutomaticPlanningTests
{
    private readonly List<UnityEngine.Object> _objects = new();
    private EnemyCatalog _enemies;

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

    [Test]
    public void AutomaticPlan_UsesEnvironmentCompositionAndCountWithoutMultiplyingCostBudget()
    {
        var planner = Planner(Preset("two", 2), Preset("three", 3));
        var profile = NightProfile("two", .5f);
        var snapshot = Snapshot(); var environment = new MatchEnvironmentSnapshot(snapshot.MatchId, 1, 30,
            default, new DefinitionId("night"));
        var points = new[] { Point("a", -3, 0), Point("b", 3, 0) };
        var positions = points.ToDictionary(point => point.Id, point => point.Position);
        Assert.That(planner.TryPlan(new AreaSpawnPlanRequest(10, 10), points, snapshot,
            positions, new Dictionary<string, TargetAttackType>(), 0, Array.Empty<BattlefieldPoint>(),
            new SquadSelectionSettings(), new FixedRandom(), out var plans,
            environment: environment, environmentProfile: profile), Is.True);
        Assert.That(plans.All(plan => plan.SquadOrder == "two"), Is.True);
        Assert.That(plans.Sum(Count), Is.EqualTo(4)); // 상한5에서 편성을 쪼개지 않아4명, 비용 상한10 유지.
        Assert.That(planner.LastEnvironment, Is.SameAs(environment));
        Assert.That(planner.LastEnvironmentPolicy, Is.EqualTo("night-test"));
    }

    [TestCase("automatic")]
    [TestCase("fixed")]
    [TestCase("fixed-origin")]
    public void SpawnPlan_RejectsEnvironmentOverrideOfPresetExcludedFromProduction(string requestKind)
    {
        var planner = Planner(Preset("two", 2), Preset("EventPreset", 2, excludeFromProduction: true));
        var profile = NightProfile(" EventPreset ");

        var snapshot = Snapshot();
        var environment = new MatchEnvironmentSnapshot(snapshot.MatchId, 1, 30, default, new DefinitionId("night"));
        var random = new FixedRandom();
        var points = new[] { Point("a", 0, 0) };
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
        var reason = typeof(SpawnCompositionPlanner).GetProperty("LastRejectionReason",
            System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(planner);
        Assert.That(reason, Does.Contain("night-test").And.Contain("presetOverride").And.Contain("EventPreset"));
        Assert.That(random.Calls, Is.Zero);
    }

    [TestCase(false, 1f)]
    [TestCase(false, 0f)]
    [TestCase(true, 1f)]
    [TestCase(true, 0f)]
    public void FixedOriginPlan_OnlyEventRequestKeepsPresetAndSkipsSharedBudget(bool useAuthoredPoint, float budgetScale)
    {
        var catalog = Create<EnemySquadPresetCatalog>();
        SetReferences(catalog, "squadPresets", Preset("EventPreset", 2, excludeFromProduction: true), Preset("Normal", 1));
        var profile = NightProfile("Normal", budgetScale);
        var snapshot = Snapshot();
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
        IReadOnlyList<SpawnInstruction> Plan(EncounterRequest request, bool expected, string expectedPolicy)
        {
            var context = new EncounterExecutionContext(snapshot.MatchId, 1, snapshot.Revision, request.Source, presetId.Value,
                night, causeEventId: cause, placement: placement);
            object[] args = { situation, presetId.Value, request.MaximumEnemyCount, new SquadSelectionSettings(), null,
                context, profile, null, null, false, request.EventPresetSetCount };
            Assert.That(tryPlan.Invoke(planner, args), Is.EqualTo(expected), args[8] as string);
            Assert.That(args[7].GetType().GetProperty("EnvironmentPolicy").GetValue(args[7]), Is.EqualTo(expectedPolicy));
            return (IReadOnlyList<SpawnInstruction>)args[7].GetType().GetProperty("Instructions").GetValue(args[7]);
        }

        var eventPlans = Plan(eventRequest, true, "neutral");
        Assert.That(eventPlans.Single().SquadOrder, Is.EqualTo("EventPreset"));
        Assert.That(eventPlans.Sum(Count), Is.EqualTo(2));
        Assert.That(budget.GetValue(planner), Is.EqualTo(0));
        var twoSets = EncounterRequest.ForEvent(requestContext, presetId, 2, placement.Origin, cause);
        Assert.That(twoSets.GetPayloadKey(), Is.Not.EqualTo(eventRequest.GetPayloadKey()));
        Assert.That(Plan(twoSets, true, "neutral").Sum(Count), Is.EqualTo(4));
        Assert.That(budget.GetValue(planner), Is.EqualTo(0));

        foreach (var source in new[] { EncounterRequestSource.DebugWindow, EncounterRequestSource.SituationEvent })
        {
            var regular = new EncounterRequest(requestContext, presetId, 2, source, placement.Origin, cause);
            Assert.That(regular.GetPayloadKey(), Is.Not.EqualTo(eventRequest.GetPayloadKey()));
            var regularPlans = Plan(regular, budgetScale > 0f, "night-test");
            if (budgetScale > 0f)
            {
                Assert.That(regularPlans.Single().SquadOrder, Is.EqualTo("Normal"));
                Assert.That(regularPlans.Sum(Count), Is.EqualTo(1));
            }
            else
                Assert.That(regularPlans, Is.Empty);
        }
        Assert.That(budget.GetValue(planner), Is.EqualTo(1));
    }

    [Test]
    public void AutomaticPlan_SharesRequestBudgetAndRegionalBudgetAcrossPoints()
    {
        var planner = Planner(Preset("three", 3));
        var points = new[] { Point("a", -7, 0), Point("b", -6.5, 0), Point("c", 7, 0) };
        var request = new AreaSpawnPlanRequest(10, 500, new[]
        {
            new SpawnBudgetAllocation("west", 4, new[] { "a", "b" }),
            new SpawnBudgetAllocation("east", 9, new[] { "c" })
        });
        Assert.That(PlanAtPoints(planner, request, points, Snapshot(), new SquadSelectionSettings(),
            new FixedRandom(), out var plans), Is.True);
        Assert.That(plans.Sum(Count), Is.EqualTo(9));
        Assert.That(plans.Where(p => p.SpawnPointId != "c").Sum(Count), Is.EqualTo(3));
        Assert.That(plans.Where(p => p.SpawnPointId == "c").Sum(Count), Is.EqualTo(6));
        Assert.That(plans.All(p => Count(p) == 3), Is.True);
    }

    [Test]
    public void AutomaticPlan_CountLimitDoesNotProducePartialSquads()
    {
        var planner = Planner(Preset("three", 3));
        Assert.That(PlanAtPoints(planner, new AreaSpawnPlanRequest(100, 5),
            new[] { Point("a", -3, 0), Point("b", 3, 0) }, Snapshot(), new SquadSelectionSettings(),
            new FixedRandom(), out var plans), Is.True);
        Assert.That(plans.Sum(Count), Is.EqualTo(3));
    }

    [Test]
    public void AutomaticPlan_ClonedPointsShareCellCapacityWithDifferentSquadSizes()
    {
        var planner = Planner(Preset("two", 2), Preset("three", 3));
        var settings = new SquadSelectionSettings { maxEnemiesPerCell = 5 };
        Assert.That(PlanAtPoints(planner, new AreaSpawnPlanRequest(100, 500),
            new[] { Point("a", -7, 0), Point("b", -6.5, 0) }, Snapshot(), settings,
            new FixedRandom(), out var plans), Is.True);
        int count = plans.Sum(Count);
        Assert.That(count, Is.InRange(3, 5));
        Assert.That(planner.LastCandidates.All(c => c.CellPendingEnemies == count), Is.True);
        Assert.That(plans.All(p => Count(p) == 2 || Count(p) == 3), Is.True);
    }

    [Test]
    public void AutomaticPlan_ExhaustedRegionDoesNotBlockAnotherRegion()
    {
        var planner = Planner(Preset("three", 3));
        var request = new AreaSpawnPlanRequest(100, 500, new[]
        {
            new SpawnBudgetAllocation("empty", 1, new[] { "a" }),
            new SpawnBudgetAllocation("funded", 6, new[] { "b" })
        });
        Assert.That(PlanAtPoints(planner, request, new[] { Point("a", -3, 0), Point("b", 3, 0) },
            Snapshot(), new SquadSelectionSettings(), new FixedRandom(), out var plans), Is.True);
        Assert.That(plans.Sum(Count), Is.EqualTo(6));
        Assert.That(plans.All(p => p.SpawnPointId == "b"), Is.True);
    }

    [Test]
    public void AutomaticPlan_DifferentLocalSituationsSelectDifferentPresets()
    {
        var planner = Planner(Preset("backline", 2, EnemySquadRole.Backline), Preset("patrol", 2));
        var points = new[] { Point("left", -3, 0), Point("right", 7, 0) };
        var positions = points.ToDictionary(point => point.Id, point => point.Position);
        var attacks = new Dictionary<string, TargetAttackType>
        {
            ["left"] = TargetAttackType.Area,
            ["right"] = TargetAttackType.None
        };
        Assert.That(planner.TryPlan(new AreaSpawnPlanRequest(4, 4), points, Snapshot(), positions,
            attacks, 0, Array.Empty<BattlefieldPoint>(), new SquadSelectionSettings(),
            new FixedRandom(), out var plans), Is.True);
        Assert.That(plans.Single(p => p.SpawnPointId == "left").SquadOrder, Is.EqualTo("backline"));
        Assert.That(plans.Single(p => p.SpawnPointId == "right").SquadOrder, Is.EqualTo("patrol"));
    }

    [Test]
    public void AutomaticPlan_SameTargetCellSharesBudgetRegardlessOfSpawnPointCount()
    {
        var preset = Preset("three", 3);
        var settings = new SquadSelectionSettings { nearbyCellRadius = 0, maxEnemiesPerCell = 50 };
        int[] Run(bool addPoint)
        {
            var planner = Planner(preset);
            var points = addPoint
                ? new[] { Point("a", -7, 0), Point("a-copy", -6.5, 0), Point("b", 7, 0) }
                : new[] { Point("a", -7, 0), Point("b", 7, 0) };
            var targets = points.ToDictionary(p => p.Id, p => new BattlefieldPoint(p.Id == "b" ? 3 : -3, 0));
            var attacks = points.ToDictionary(p => p.Id, p => TargetAttackType.None);
            Assert.That(planner.TryPlan(new AreaSpawnPlanRequest(30, 500), points, Snapshot(), targets,
                attacks, 0, new[] { new BattlefieldPoint(-3, 0) }, settings, new FixedRandom(), out var plans), Is.True);
            foreach (SpawnBudgetAllocation allocation in planner.LastBudgetAllocations)
                Assert.That(plans.Where(p => allocation.SpawnPointIds.Contains(p.SpawnPointId)).Sum(Count),
                    Is.LessThanOrEqualTo(allocation.Budget));
            Assert.That(plans.Sum(Count), Is.LessThanOrEqualTo(30));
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
        var points = new[] { Point("blocked", -7, 0), Point("full", 3, 0), Point("free", 7, 0) };
        var session = new SpawnPointSpatialPolicy().BeginPlanning(Snapshot(null, source), points,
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
        var a = Point("a", -3, 0);
        var b = Point("b", -1, 0);
        var session = new SpawnPointSpatialPolicy().BeginPlanning(Snapshot(null, dynamicInput),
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
        Assert.That(PlanAtPoints(Planner(Preset("two", 2)), new AreaSpawnPlanRequest(10, 10),
            new[] { Point("a", 0, 0) }, Snapshot(), new SquadSelectionSettings(), random, out var plans), Is.False);
        Assert.That(plans, Is.Empty);
        Assert.That(random.Calls, Is.Zero);
    }

    [Test]
    public void AutomaticPlan_UnfundedPointsAndZeroWeightPresetsAreExcluded()
    {
        var request = new AreaSpawnPlanRequest(20, 20,
            new[] { new SpawnBudgetAllocation("other", 20, new[] { "not-in-map" }) });
        var random = new FixedRandom();
        var planner = Planner(Preset("two", 2));
        Assert.That(PlanAtPoints(planner, request, new[] { Point("a", 0, 0) }, Snapshot(),
            new SquadSelectionSettings(), random, out _), Is.False);
        planner = Planner(Preset("disabled", 2, EnemySquadRole.Patrol, 0));
        Assert.That(PlanAtPoints(planner, new AreaSpawnPlanRequest(20, 20), new[] { Point("a", 0, 0) },
            Snapshot(), new SquadSelectionSettings(), random, out _), Is.False);
        Assert.That(random.Calls, Is.Zero);
    }

    [Test]
    public void AutomaticPlan_ExcludesEventPresetBeforeDrawing()
    {
        var planner = Planner(Preset("EventPreset", 2, excludeFromProduction: true));
        var random = new FixedRandom();
        Assert.That(PlanAtPoints(planner, new AreaSpawnPlanRequest(20, 20), new[] { Point("a", 0, 0) },
            Snapshot(), new SquadSelectionSettings(), random, out var plans), Is.False);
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
        var point = Point("a", -7, 0);
        var target = new BattlefieldPoint(7, 0);
        var enemies = Enumerable.Range(0, 30)
            .Select(i => new EnemySpatialInput(new EntityId("crowded-" + i), target)).ToArray();
        var snapshot = Snapshot(null,
            new BattlefieldDynamicSpatialInput(Array.Empty<PlayerSpatialInput>(), enemies));
        var positions = new Dictionary<string, BattlefieldPoint> { [point.Id] = target };
        var planner = Planner(Preset("two", 2));

        Assert.That(planner.TryPlan(new AreaSpawnPlanRequest(4, 4), new[] { point }, snapshot,
            positions, new Dictionary<string, TargetAttackType>(), 30, Array.Empty<BattlefieldPoint>(), new SquadSelectionSettings(), new FixedRandom(), out var plans), Is.True);
        Assert.That(plans.Sum(Count), Is.EqualTo(4));
        var session = new SpawnPointSpatialPolicy().BeginPlanning(snapshot, new[] { point }, new SquadSelectionSettings());
        Assert.That(session.GetAreaContext(point, target, 30, Array.Empty<BattlefieldPoint>()).NearbyEnemyCount, Is.EqualTo(30));
        Assert.That(session.GetAreaContext(point, target, 30, Array.Empty<BattlefieldPoint>()).CellEnemyCount, Is.Zero);
    }

    [Test]
    public void TargetSelector_SkipsInsufficientCapacityButPlanningCanIgnoreTheLimit()
    {
        // 실제 분대 검색은 수용 인원을 검사하고 Encounter의 기준 타깃 조회는 검사하지 않는다.
        var nearest = Target("near turret", Vector3.right, TargetType.Turret);
        var farther = Target("far turret", Vector3.right * 2f, TargetType.Turret);
        var candidates = new[] { nearest, farther };
        Assert.That(nearest.TryAssignAttackers(nearest.MaxAttackers - 1), Is.True);

        Assert.That(RuntimeTargetSelector.TryFindNearest(
            Vector3.zero, candidates, TargetType.Turret, out var selected, 2), Is.True);
        Assert.That(selected, Is.SameAs(farther));

        // 편성 판단용 조회는 인원을 전달하지 않아 가장 가까운 터렛을 유지한다.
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
        // CU도 Turret으로 조회하며 정렬용 Z 높이는 최근접 판정에 영향을 주지 않는다.
        var player = Target("player", new Vector3(0.1f, 0, 0), TargetType.Player);
        var unavailable = Target("inactive turret", new Vector3(0.2f, 0, 0), TargetType.Turret);
        unavailable.enabled = false;
        var cu = Target("CU", new Vector3(1, 0, 100), TargetType.Turret);
        var fartherTurret = Target("turret", new Vector3(2, 0, 0), TargetType.Turret);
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
        var planner = Planner(Preset("two", 2));
        Assert.That(planner.TryPlan(new AreaSpawnPlanRequest(10, 10), new[] { Point("a", 0, 0) },
            Snapshot(), new Dictionary<string, BattlefieldPoint>(), new Dictionary<string, TargetAttackType>(), 0, Array.Empty<BattlefieldPoint>(), new SquadSelectionSettings(), random, out var plans), Is.False);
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
        var point = Point("spawn", -7, 0);
        var session = new SpawnPointSpatialPolicy().BeginPlanning(Snapshot(), new[] { point }, new SquadSelectionSettings());
        var area = session.GetAreaContext(point, new BattlefieldPoint(0, 0), 0,
            new[] { new BattlefieldPoint(x, y) });
        Assert.That(area.HasNearbyPlayer, Is.EqualTo(expected));
    }

    [Test]
    public void Session_OneNearbyPlayerIsEnoughAndTheTargetAreaIsCached()
    {
        var a = Point("a", -7, 0);
        var b = Point("b", -6.5, 0);
        var settings = new SquadSelectionSettings();
        var snapshot = Snapshot();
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
        var point = Point("spawn", -7, 0);
        var snapshot = Snapshot(null, raw);
        var session = new SpawnPointSpatialPolicy().BeginPlanning(snapshot, new[] { point }, new SquadSelectionSettings());
        var area = session.GetAreaContext(point, new BattlefieldPoint(0, 0), 0, Array.Empty<BattlefieldPoint>());
        Assert.That(area.HasNearbyPlayer, Is.False);
    }

    [TestCase(0, 1d)]
    [TestCase(1, 3d)]
    [TestCase(3, 3d)]
    public void Plan_PlayerPresenceBoostsAmbushOnce(int playerCount, double expectedWeight)
    {
        var point = Point("spawn", -7, 0);
        var snapshot = Snapshot();
        var settings = new SquadSelectionSettings();
        var players = Enumerable.Repeat(new BattlefieldPoint(0, 0), playerCount).ToArray();
        var session = new SpawnPointSpatialPolicy().BeginPlanning(snapshot, new[] { point }, settings);
        var area = session.GetAreaContext(point, new BattlefieldPoint(0, 0), 0, players);
        var ambush = Preset("ambush", 2, EnemySquadRole.Ambush);
        Assert.That(SquadSelectionPolicy.CalculateRoleWeight(EnemySquadRole.Ambush, area, settings), Is.EqualTo(expectedWeight));
        Assert.That(Planner(ambush).TryPlan(new AreaSpawnPlanRequest(2, 2), new[] { point }, snapshot,
            new Dictionary<string, BattlefieldPoint> { [point.Id] = new BattlefieldPoint(0, 0) },
            new Dictionary<string, TargetAttackType>(), 0, players, settings, new FixedRandom(), out var plans), Is.True);
        Assert.That(plans.Sum(Count), Is.EqualTo(2));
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
        var point = Point("spawn", -7, 0);
        var session = new SpawnPointSpatialPolicy().BeginPlanning(Snapshot(), new[] { point }, new SquadSelectionSettings());
        var players = Array.Empty<BattlefieldPoint>();
        var first = session.GetAreaContext(point, new BattlefieldPoint(0, 0), 0, players, TargetAttackType.SingleTarget);
        var second = session.GetAreaContext(point, new BattlefieldPoint(1, 0), 0, players, TargetAttackType.Area);
        Assert.That(first.AttackType, Is.EqualTo(TargetAttackType.SingleTarget));
        Assert.That(second.AttackType, Is.EqualTo(TargetAttackType.Area));
    }

    private TargetableComponent Target(string name, Vector3 position, TargetType type)
    {
        var go = new GameObject(name);
        _objects.Add(go);
        go.transform.position = position;
        var target = go.AddComponent<TargetableComponent>();
        target.SetTargetType(type);
        target.SetHealth(10, 10);
        return target;
    }

    private static bool PlanAtPoints(SpawnCompositionPlanner planner, AreaSpawnPlanRequest request,
        IReadOnlyList<SpatialSpawnCandidate> points, BattlefieldSpatialSnapshot snapshot,
        SquadSelectionSettings settings, IRandomSource random, out IReadOnlyList<SpawnInstruction> plans)
    {
        var positions = points.ToDictionary(point => point.Id, point => point.Position);
        int totalEnemyCount = snapshot.Grid.Cells.Sum(cell => cell.EnemyCount) + snapshot.Grid.OutOfBoundsEnemyIds.Count;
        var attacks = points.ToDictionary(point => point.Id, point => TargetAttackType.None);
        return planner.TryPlan(request, points, snapshot, positions, attacks, totalEnemyCount, Array.Empty<BattlefieldPoint>(), settings, random, out plans);
    }

    private EnemySquadPreset Preset(string id, int count, EnemySquadRole role = EnemySquadRole.Patrol, int weight = 1,
        bool excludeFromProduction = false)
    {
        var preset = Create<EnemySquadPreset>();
        var data = new SerializedObject(preset);
        data.FindProperty("_squadOrder").stringValue = id;
        data.FindProperty("role").intValue = (int)role;
        data.FindProperty("selectionWeight").intValue = weight;
        data.FindProperty("excludeFromProduction").boolValue = excludeFromProduction;
        var entries = data.FindProperty("_composition");
        entries.arraySize = 1;
        entries.GetArrayElementAtIndex(0).FindPropertyRelative("_enemyId").stringValue = "unit";
        entries.GetArrayElementAtIndex(0).FindPropertyRelative("_weight").intValue = count;
        data.ApplyModifiedPropertiesWithoutUndo();
        return preset;
    }

    private EncounterEnvironmentProfile NightProfile(string presetOverride, float budgetScale = 1f)
    {
        var profile = Create<EncounterEnvironmentProfile>();
        var serialized = new SerializedObject(profile);
        var rules = serialized.FindProperty("rules");
        rules.arraySize = 1;
        var rule = rules.GetArrayElementAtIndex(0);
        rule.FindPropertyRelative("ruleId").stringValue = "night-test";
        rule.FindPropertyRelative("timeOfDayId").stringValue = "night";
        rule.FindPropertyRelative("presetOverride").stringValue = presetOverride;
        rule.FindPropertyRelative("budgetScale").floatValue = budgetScale;
        serialized.ApplyModifiedPropertiesWithoutUndo();
        return profile;
    }

    private SpawnCompositionPlanner Planner(params EnemySquadPreset[] presets)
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

    private static int Count(SpawnInstruction plan) => plan.Enemies.Sum(e => e.Count);
    private static SpatialSpawnCandidate Point(string id, double x, double y) => new(id, new BattlefieldPoint(x, y));
    private static TurretSpatialInput Turret(string id, double x, double y) => new(new EntityId(id), new BattlefieldPoint(x, y));
    private static BattlefieldSpatialSnapshot Snapshot(BattlefieldSpatialInput turrets = null,
        BattlefieldDynamicSpatialInput participants = null)
    {
        turrets ??= BattlefieldSpatialInput.Empty;
        participants ??= BattlefieldDynamicSpatialInput.Empty;
        var grid = new BattlefieldGridBuilder().Build(
            new BattlefieldGridConfiguration(new BattlefieldPoint(0, 0), 0, 20, 20, 10, 10), turrets, participants);
        return BattlefieldSpatialSnapshot.CreateMatchSnapshot(new BattlefieldTopologyBuilder().Build(turrets),
            new MatchId("automatic-planning-test"), 1, grid);
    }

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
