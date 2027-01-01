// 중간보스 단계별 분대 설정과 필드 시각 및 늑대 생존에 따른 기습 예고, 취소와 재발동을 검사합니다.
// 요청 결과를 바꿔 가며 대체 위치 재시도와 같은 검사에서 발동한 다른 이벤트의 실행을 확인합니다.
// 파일 아래의 Stage_1 통합 테스트는 실제 자동 생산을 확인한 뒤 중간보스 생성과 복수 이벤트 실행을 각각 검증합니다.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Enemies.Encounter;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEditor.SceneManagement;

/// <summary>필드 시간과 요청 응답을 직접 지정해 씬을 실행하지 않고 이벤트 발동 조건과 제출 결과를 검증합니다.</summary>
public sealed class EncounterEventSpawnTests
{
    private readonly MatchId _match = new("event-test");
    private readonly PlayerId _player = new("player");
    private RegionGridSnapshot _region;
    private NightAssassinSpawnPolicy _ambush;
    private Observations _source;
    private int _warnings;

    /// <summary>실제 씬의 NavMesh를 조회하지 않고 최초 위치와 재시도 위치를 구분하는 관측 자료입니다.</summary>
    private sealed class Observations : IEncounterEventSource
    {
        public bool Alive;
        public int Searches;
        public (double Min, double Max) Distances;
        public bool HasLivingEnemy(string enemyId) => enemyId == "BlackWolf" && Alive;

        public EncounterSpawnOrigin FindOrigin(EncounterEventContext context, string enemyId, string presetId,
            BattlefieldPoint target, double minDistance, double maxDistance, EncounterSpawnOrigin excluded)
        {
            Searches++;
            Distances = (minDistance, maxDistance);
            return EncounterSpawnOrigin.AtPoint(new DefinitionId(excluded == null ? "first" : "second"));
        }
    }

    [SetUp]
    public void SetUp()
    {
        _source = new Observations();
        _warnings = 0;
        _ambush = new NightAssassinSpawnPolicy(() => (5, 60, 42, 60), () => _warnings++);
        _region = Region();
    }

    /// <summary>씬마다 해당 이름의 설정을 조회하고, 잘못된 키나 미등록 씬에는 다른 스테이지의 설정을 반환하지 않아야 합니다.</summary>
    [Test]
    public void StageSettings_LoadsOnlyTheSelectedStagesSquads()
    {
        var first = StageEncounterSettings.Load("Stage_1");
        var second = StageEncounterSettings.Load("Stage_2");
        Assert.That(first, Is.Not.Null);
        Assert.That(second, Is.Not.Null);
        Assert.That(second, Is.Not.SameAs(first));
        Assert.That(first.name, Is.EqualTo("Stage_1"));
        Assert.That(second.name, Is.EqualTo("Stage_2"));
        Assert.That(StageEncounterSettings.Load("UnconfiguredStage"), Is.Null);
        Assert.That(StageEncounterSettings.Load(" "), Is.Null);
        Assert.That(StageEncounterSettings.Load("../StageSettings/Stage_1"), Is.Null);
    }

    /// <summary>Stage1의 두 단계가 각각 카탈로그에 등록된 전용 분대를 참조하고 일반 자동 편성에서는 제외되는지 확인합니다.</summary>
    /// <param name="thresholdPercent">Stage1에서 조회할 점유율 단계입니다. 단위는 퍼센트입니다.</param>
    /// <param name="squadId">해당 단계에서 사용할 분대의 카탈로그 ID입니다.</param>
    [TestCase(33, "MidbossSlimePair")]
    [TestCase(66, "MidbossGoblinMage")]
    public void Stage1_UsesRegisteredFieldBossSquad(int thresholdPercent, string squadId)
    {
        var settings = StageEncounterSettings.Load("Stage_1");
        Assert.That(settings, Is.Not.Null);
        Assert.That(EnemySquadPresetCatalog.Load().TryGetPreset(squadId, out var preset), Is.True);
        Assert.That(thresholdPercent == 33 ? settings.FieldBossSquad33 : settings.FieldBossSquad66, Is.SameAs(preset));
        Assert.That(preset.ExcludeFromProduction, Is.True);
    }

    /// <summary>한 단계만 비운 테스트 설정에서 다른 단계의 분대나 이전에 연결한 분대로 대체하지 않는지 확인합니다.</summary>
    /// <param name="missingThreshold">분대를 지정하지 않을 점유율 단계입니다. 단위는 퍼센트입니다.</param>
    [TestCase(33)]
    [TestCase(66)]
    public void FieldBossPlan_RejectsUnassignedThreshold(int missingThreshold)
    {
        var catalog = EnemySquadPresetCatalog.Load();
        Assert.That(catalog.TryGetPreset("MidbossSlimePair", out var pair), Is.True);
        var root = new GameObject("UnassignedFieldBoss");
        try
        {
            var pipeline = new EncounterPipeline(_match, root.AddComponent<EnemySpawnExecutor>(), catalog, new EncounterBudgetSettings());
            pipeline.BindFieldBossSquads(pair, pair);
            pipeline.BindFieldBossSquads(missingThreshold == 33 ? null : pair, missingThreshold == 66 ? null : pair);

            Assert.That(pipeline.TryGetFieldBossPlan(missingThreshold, out var plan, out var reason), Is.False);
            Assert.That(plan, Is.Null);
            Assert.That(reason, Is.EqualTo($"FieldBossSquadNotAssigned/{missingThreshold}"));
            int assignedThreshold = missingThreshold == 33 ? 66 : 33;
            Assert.That(pipeline.TryGetFieldBossPlan(assignedThreshold, out plan, out reason), Is.True, reason);
            Assert.That(plan.PresetId.Value, Is.EqualTo(pair.SquadOrder));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
        }
    }

    /// <summary>단계마다 카탈로그에 등록된 에셋만 허용하고, 지원하지 않는 점유율과 ID만 같은 복제본은 거절합니다.</summary>
    [Test]
    public void FieldBossPlan_RequiresTheRegisteredSquadForEachThreshold()
    {
        var catalog = EnemySquadPresetCatalog.Load();
        Assert.That(catalog.TryGetPreset("MidbossSlimePair", out var pair), Is.True);
        var clone = UnityEngine.Object.Instantiate(pair);
        var root = new GameObject("FieldBossPlan");
        try
        {
            var pipeline = new EncounterPipeline(_match, root.AddComponent<EnemySpawnExecutor>(), catalog, new EncounterBudgetSettings());
            pipeline.BindFieldBossSquads(pair, null);
            Assert.That(pipeline.TryGetFieldBossPlan(33, out var plan, out string reason), Is.True, reason);
            Assert.That(plan.PresetId.Value, Is.EqualTo(pair.SquadOrder));
            Assert.That(plan.SetCount, Is.EqualTo(1));
            Assert.That(plan.Origin, Is.SameAs(EncounterSpawnOrigin.Automatic));
            Assert.That(plan.CompletionPolicy, Is.EqualTo(SpawnCompletionPolicy.RequireAll));
            Assert.That(pipeline.TryGetFieldBossPlan(34, out _, out reason), Is.False);
            Assert.That(reason, Is.EqualTo("FieldBossUnsupportedThreshold/34"));

            pipeline.BindFieldBossSquads(clone, pair);
            Assert.That(pipeline.TryGetFieldBossPlan(33, out _, out reason), Is.False);
            Assert.That(reason, Is.EqualTo("FieldBossSquadNotInCatalog/33"));
            Assert.That(pipeline.TryGetFieldBossPlan(66, out plan, out reason), Is.True, reason);
            Assert.That(plan.PresetId.Value, Is.EqualTo(pair.SquadOrder));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(root);
            UnityEngine.Object.DestroyImmediate(clone);
        }
    }

    /// <summary>서비스가 성공 수량만 반환해도 실제 ID가 없으면 Core에 성공을 알리지 않습니다.</summary>
    /// <param name="status">권한 거절, 일부 생성, 성공 응답을 각각 재현합니다.</param>
    [TestCase(EncounterRequestStatus.Unauthorized)]
    [TestCase(EncounterRequestStatus.PartialSpawn)]
    [TestCase(EncounterRequestStatus.Spawned)]
    public void FieldBossRequest_RequiresConfirmedActors(EncounterRequestStatus status)
    {
        var root = new GameObject("Field boss request");
        try
        {
            var catalog = EnemySquadPresetCatalog.Load();
            Assert.That(catalog.TryGetPreset("MidbossSlimePair", out var pair), Is.True);
            var pipeline = new EncounterPipeline(_match, root.AddComponent<EnemySpawnExecutor>(), catalog, new EncounterBudgetSettings());
            var requests = new Requests { Status = status };
            pipeline.BindEvents(requests, _player, () => true);
            pipeline.BindFieldBossSquads(pair, null);
            var cause = Guid.NewGuid();

            Assert.That(pipeline.TrySubmitFieldBoss(cause, 66, out _, out var reason), Is.False);
            Assert.That(reason, Is.EqualTo("FieldBossSquadNotAssigned/66"));
            Assert.That(requests.Received, Is.Empty);
            Assert.That(pipeline.TrySubmitFieldBoss(cause, 33, out var actor, out reason), Is.False);
            Assert.That(actor.IsEmpty, Is.True);
            Assert.That(reason, Is.EqualTo(status == EncounterRequestStatus.Spawned
                ? "FieldBossSpawnUnconfirmed/33" : status.ToString()));

            var request = requests.Received.Single();
            Assert.That(request.Source, Is.EqualTo(EncounterRequestSource.StageProgression));
            Assert.That(request.Origin, Is.SameAs(EncounterSpawnOrigin.Automatic));
            Assert.That(request.CauseEventId, Is.EqualTo(cause));
            Assert.That(request.PresetId.Value, Is.EqualTo(pair.SquadOrder));
            Assert.That(request.EventPresetSetCount, Is.EqualTo(1));
            Assert.That(request.UsesAutomaticComposition, Is.False);
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    private RegionGridSnapshot Region() => RegionGridSnapshot.FromCapturedCells(_match, Guid.NewGuid(), 1,
        RegionPolicyMode.Static, new RegionGridDefinition(BattlefieldGridConfiguration.Default), Array.Empty<int>());

    private EncounterEventContext Context(double now, bool night = true)
    {
        var environment = new MatchEnvironmentSnapshot(_match, 1, now, default, new DefinitionId(night ? "night" : "day"));
        return new EncounterEventContext(now, _region, environment, _source);
    }

    /// <summary>지정한 필드 시각에 야간 기습 조건을 검사하고 미점유 여부에 따른 스폰 계획을 반환합니다.</summary>
    /// <param name="now">테스트에서 지정한 필드 시계의 경과 초입니다.</param>
    /// <param name="uncaptured">대상 플레이어가 점유 가능한 미점유 셀 안에 있는지 나타냅니다.</param>
    /// <param name="night">현재 검사 시점이 밤인지 나타냅니다.</param>
    /// <returns>기습 유예가 끝나 출현할 수 있으면 스폰 계획, 그 외에는 <see langword="null"/>입니다.</returns>
    private EncounterEventSpawnPlan Check(double now, bool uncaptured = true, bool night = true)
    {
        var context = Context(now, night);
        if (_ambush.GetRequirements(context) == EncounterEventData.None) return null;
        context.Players = new Dictionary<PlayerId, EventPlayer> { [_player] = new(null, default, uncaptured) };
        return _ambush.Plan(context);
    }

    /// <summary>첫 검사에서 한 번만 경고하고 5초 유예가 끝날 때까지 위치를 다시 찾지 않는지 확인합니다.</summary>
    [Test]
    public void Ambush_WarnsOnceAndChecksPlacementOnlyAtWarningAndDeadline()
    {
        Assert.That(Check(0), Is.Null);
        Assert.That(Check(4.99), Is.Null);
        Assert.That(_source.Searches, Is.EqualTo(1));
        var plan = Check(5);
        Assert.That(_warnings, Is.EqualTo(1));
        Assert.That(_source.Searches, Is.EqualTo(2));
        Assert.That(plan.PresetId.Value, Is.EqualTo("AssassinSquad"));
        Assert.That(plan.SetCount, Is.EqualTo(1));
    }

    /// <summary>첫 경고 2초 뒤 예약을 취소하면 기존 출현 시각인 5초에는 생성하지 않고 새 경고의 유예가 끝난 뒤에만 출현을 계획해야 합니다.</summary>
    /// <param name="cause">낮 전환, 점유 셀 복귀, 격자 교체 중 예약을 취소할 조건입니다.</param>
    [TestCase("day")]
    [TestCase("return")]
    [TestCase("grid")]
    public void Ambush_CancellationRequiresNewWarning(string cause)
    {
        Check(0);
        if (cause == "grid") _region = Region();
        Assert.That(Check(2, cause != "return", cause != "day"), Is.Null);
        Assert.That(Check(5), Is.Null);
        Assert.That(_warnings, Is.EqualTo(2));
        Assert.That(Check(10), Is.Not.Null);
    }

    /// <summary>낮에 마지막 늑대가 사라져도 대기가 시작되고 복원 후 남은 40초와 새 경고 유예 5초를 차례로 적용하는지 확인합니다.</summary>
    [Test]
    public void Ambush_TracksLastDeathDuringDayAndRestoresRemainingFieldTime()
    {
        _source.Alive = true;
        Assert.That(Check(0), Is.Null);
        _source.Alive = false;
        Assert.That(_ambush.CooldownRemaining(1, _source), Is.EqualTo(60));
        Check(1, night: false);
        Assert.That(_ambush.CooldownRemaining(21, _source), Is.EqualTo(40));
        _ambush.Restore(0, 40, _source);
        Assert.That(_ambush.GetRequirements(Context(39.9)), Is.EqualTo(EncounterEventData.None));
        Assert.That(Check(40), Is.Null);
        Assert.That(Check(45), Is.Not.Null);
        Assert.That(_warnings, Is.EqualTo(1));
    }

    /// <summary>유예와 대기를 줄이면 기존 시작 시각에 새 값을 적용하고 다음 위치 탐색에는 변경된 거리를 사용하는지 확인합니다.</summary>
    [Test]
    public void Ambush_ReadsLiveSettingsDuringWarningAndCooldown()
    {
        var values = (5d, 60d, 42d, 60d);
        _ambush = new NightAssassinSpawnPolicy(() => values, () => _warnings++);
        Assert.That(Check(0), Is.Null);
        values = (2d, 60d, 10d, 20d);
        Assert.That(Check(2), Is.Not.Null);
        Assert.That(_source.Distances, Is.EqualTo((10d, 20d)));
        _source.Alive = true;
        Check(3);
        _source.Alive = false;
        Check(4);
        values = (0d, 3d, 15d, 25d);
        Assert.That(_ambush.CooldownRemaining(5, _source), Is.EqualTo(2));
        Assert.That(Check(6), Is.Null);
        Assert.That(Check(7), Is.Not.Null);
        Assert.That(_warnings, Is.EqualTo(2));
        Assert.That(_source.Distances, Is.EqualTo((15d, 25d)));
    }

    /// <summary>한 검사에서 읽은 플레이어 위치와 점유 경계 여유 거리가 다음 검사의 자료와 섞이지 않는지 확인합니다.</summary>
    [Test]
    public void Collector_KeepsPlayerLocationsLocalToEachObservation()
    {
        var collector = new EncounterCollector(null, _match, null, null);
        var first = new EncounterEventContext(0, null, null, collector);
        collector.CollectEvents(first, EncounterEventData.Players, 1);
        ((IDictionary<PlayerId, EventPlayer>)first.Players).Add(_player, new EventPlayer(null, default, true));
        var next = new EncounterEventContext(1, null, null, collector);
        collector.CollectEvents(next, EncounterEventData.Battlefield, 2);
        Assert.That(next.Players, Is.Null);
        collector.CollectEvents(next, EncounterEventData.Players, 2);
        Assert.That(next.Players, Is.Empty);
        Assert.That(first.Players.ContainsKey(_player), Is.True);
        Assert.That(first.CapturedSpawnMargin, Is.EqualTo(1));
    }

    private sealed class Policy : IEncounterEventPolicy
    {
        public EncounterEventTrigger Trigger { get; set; }
        public double IntervalSeconds { get; set; }
        public int Checks;
        public string Preset = "event";
        public Func<EncounterSpawnOrigin> FindAlternative;
        public Action<EncounterRequestResult> OnExecuted;
        public EncounterEventData GetRequirements(EncounterEventContext context)
        {
            Checks++;
            return EncounterEventData.Battlefield;
        }

        public EncounterEventSpawnPlan Plan(EncounterEventContext context) =>
            new(new DefinitionId(Preset), 1, EncounterSpawnOrigin.AtPoint(new DefinitionId("point")),
                FindAlternative, OnExecuted);
    }

    /// <summary>0.2초와 1초 주기의 정책을 따로 검사하고, 시간이 크게 뛰어도 검사 횟수를 몰아서 채우거나 Wave를 실행하지 않는지 확인합니다.</summary>
    [Test]
    public void Planner_SeparatesWaveAndTickIntervalsAndDoesNotCatchUpMissedTicks()
    {
        var planner = new EncounterPlanner(_match, null, null, new EncounterBudgetSettings());
        var slow = new Policy { Trigger = EncounterEventTrigger.Tick, IntervalSeconds = 1 };
        var wave = new Policy { Trigger = EncounterEventTrigger.Wave };
        planner.Events.Register(_ambush);
        planner.Events.Register(slow);
        planner.Events.Register(wave);
        Assert.That(planner.GetRequirements(EncounterEventTrigger.Tick, Context(0)),
            Is.EqualTo(EncounterEventData.Players | EncounterEventData.Battlefield));
        Assert.That(planner.Events.IsCheckDue(0.19), Is.False);
        Assert.That(planner.Events.IsCheckDue(0.2), Is.True);
        Assert.That(planner.GetRequirements(EncounterEventTrigger.Tick, Context(0.2)), Is.EqualTo(EncounterEventData.Players));
        planner.GetRequirements(EncounterEventTrigger.Tick, Context(12));
        Assert.That(slow.Checks, Is.EqualTo(2));
        Assert.That(wave.Checks, Is.Zero);
        var context = Context(12);
        planner.GetRequirements(EncounterEventTrigger.Wave, context);
        Assert.That(planner.PlanEvents(context)[0].PresetId.Value, Is.EqualTo("event"));
        Assert.That(wave.Checks, Is.EqualTo(1));
        Assert.That(planner.Events.IsCheckDue(12), Is.False);
        planner.Events.ResetSchedule();
        Assert.That(planner.Events.IsCheckDue(0), Is.True);
    }

    /// <summary>제출 순서와 요청 ID를 기록하고 첫 요청과 두 번째 요청에 지정된 결과를 반환합니다.</summary>
    private sealed class Requests : IEncounterRequestService
    {
        public EncounterRequestStatus Status;
        public EncounterRequestStatus? RetryStatus;
        public bool Replay;
        public EncounterRequestResult LastResult;
        public readonly List<EncounterRequest> Received = new();

        public EncounterRequestResult Submit(EncounterRequest request, PlayerId verifiedIssuer)
        {
            Received.Add(request);
            var status = Received.Count == 2 ? RetryStatus ?? Status : Status;
            int spawned = status == EncounterRequestStatus.Spawned ? 2 :
                status == EncounterRequestStatus.PartialSpawn ? 1 : 0;
            LastResult = new EncounterRequestResult(request.Context.RequestId, Received.Count, 1, status,
                2, spawned, isReplay: Replay);
            return LastResult;
        }
    }

    /// <summary>재시도 여부와 관계없이 정책이 마지막 응답의 요청 ID와 상태를 정확히 한 번 받는지 확인합니다.</summary>
    /// <param name="first">첫 요청에 반환할 생성 또는 거절 상태입니다.</param>
    /// <param name="replay">이미 처리한 요청의 결과를 다시 전달하는 경우입니다.</param>
    /// <param name="retry">대체 요청에 반환할 상태입니다. 비어 있으면 재시도를 허용하지 않는 경우입니다.</param>
    [TestCase(EncounterRequestStatus.Spawned, false, null)]
    [TestCase(EncounterRequestStatus.PartialSpawn, false, null)]
    [TestCase(EncounterRequestStatus.ExecutionFailed, false, null)]
    [TestCase(EncounterRequestStatus.Unauthorized, false, null)]
    [TestCase(EncounterRequestStatus.SpawnFailed, true, null)]
    [TestCase(EncounterRequestStatus.OriginUnavailable, false, EncounterRequestStatus.Spawned)]
    [TestCase(EncounterRequestStatus.SpawnFailed, false, EncounterRequestStatus.PartialSpawn)]
    [TestCase(EncounterRequestStatus.SpawnFailed, false, EncounterRequestStatus.ExecutionFailed)]
    public void Completion_ReportsOnlyTheFinalRequest(EncounterRequestStatus first, bool replay,
        EncounterRequestStatus? retry)
    {
        var root = new GameObject("Event completion");
        root.SetActive(false);
        try
        {
            root.AddComponent<NetworkObject>();
            var pipeline = new EncounterPipeline(_match, root.AddComponent<EnemySpawnExecutor>(), null, new EncounterBudgetSettings());
            var requests = new Requests { Status = first, RetryStatus = retry, Replay = replay };
            pipeline.BindEvents(requests, _player, () => true);
            var results = new List<EncounterRequestResult>();
            var plan = new EncounterEventSpawnPlan(new DefinitionId("event"), 1,
                EncounterSpawnOrigin.AtPoint(new DefinitionId("first")),
                () => EncounterSpawnOrigin.AtPoint(new DefinitionId("second")), results.Add);
            pipeline.SubmitEvent(plan, Guid.NewGuid());
            Assert.That(requests.Received.Count, Is.EqualTo(retry.HasValue ? 2 : 1));
            Assert.That(results.Count, Is.EqualTo(1));
            Assert.That(results[0], Is.SameAs(requests.LastResult));
            Assert.That(results[0].RequestId, Is.EqualTo(requests.Received.Last().Context.RequestId));
            Assert.That(results[0].Status, Is.EqualTo(retry ?? first));
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    /// <summary>대체 위치 처리 중 오류가 나면 첫 응답을 한 번 전달하고 같은 Tick의 다음 이벤트를 제출해야 합니다.</summary>
    /// <param name="lookupThrows">참이면 탐색 중 예외를 던지고, 거짓이면 즉시 생성만 가능한 이벤트에 지연 생성을 지정해 재요청 생성을 실패시킵니다.</param>
    /// <param name="expectedError">Pipeline이 기록해야 하는 예외의 형식 이름입니다.</param>
    [TestCase(true, nameof(InvalidOperationException))]
    [TestCase(false, nameof(ArgumentException))]
    public void Tick_AlternativeErrorReportsFirstResultOnceAndContinues(bool lookupThrows, string expectedError)
    {
        var root = new GameObject("Event alternative error");
        root.SetActive(false);
        try
        {
            root.AddComponent<NetworkObject>();
            var pipeline = new EncounterPipeline(_match, root.AddComponent<EnemySpawnExecutor>(), null, new EncounterBudgetSettings());
            var requests = new Requests { Status = EncounterRequestStatus.OriginUnavailable, RetryStatus = EncounterRequestStatus.Spawned };
            pipeline.BindEvents(requests, _player, () => true);
            var results = new List<EncounterRequestResult>();
            pipeline.Events.Register(new Policy
            {
                Trigger = EncounterEventTrigger.Tick, IntervalSeconds = 1, Preset = "first",
                FindAlternative = () => lookupThrows
                    ? throw new InvalidOperationException("Alternative lookup failed")
                    : EncounterSpawnOrigin.AtWorld(new SpawnArea(new BattlefieldPoint(0, 0), 1, 1), SpawnDeliveryMode.AirDrop),
                OnExecuted = results.Add
            });
            pipeline.Events.Register(new Policy { Trigger = EncounterEventTrigger.Tick, IntervalSeconds = 1, Preset = "next" });

            LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex(expectedError));
            pipeline.TickEvents(0, null);

            Assert.That(requests.Received.Select(r => r.PresetId.Value), Is.EqualTo(new[] { "first", "next" }));
            Assert.That(results.Count, Is.EqualTo(1));
            Assert.That(results[0].RequestId, Is.EqualTo(requests.Received[0].Context.RequestId));
            Assert.That(results[0].Status, Is.EqualTo(EncounterRequestStatus.OriginUnavailable));
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    /// <summary>먼저 제출한 이벤트가 생성에 실패해도 다른 정책이 자기 주기에 맞춰 독립된 원인 ID와 요청 ID로 실행되는지 확인합니다.</summary>
    [Test]
    public void Tick_SubmitsEveryDuePolicyEvenWhenEarlierRequestFails()
    {
        var root = new GameObject("Concurrent events");
        root.SetActive(false);
        try
        {
            root.AddComponent<NetworkObject>();
            var pipeline = new EncounterPipeline(_match, root.AddComponent<EnemySpawnExecutor>(), null, new EncounterBudgetSettings());
            var requests = new Requests { Status = EncounterRequestStatus.SpawnFailed };
            var slow = new Policy { Trigger = EncounterEventTrigger.Tick, IntervalSeconds = 1, Preset = "slow" };
            var fast = new Policy { Trigger = EncounterEventTrigger.Tick, IntervalSeconds = 0.2, Preset = "fast" };
            pipeline.BindEvents(requests, _player, () => true);
            pipeline.Events.Register(slow);
            pipeline.Events.Register(fast);
            pipeline.TickEvents(0, null);
            pipeline.TickEvents(0.1, null);
            pipeline.TickEvents(0.2, null);
            pipeline.TickEvents(1, null);
            Assert.That(requests.Received.Select(r => r.PresetId.Value),
                Is.EqualTo(new[] { "slow", "fast", "fast", "slow", "fast" }));
            Assert.That(requests.Received.Select(r => r.CauseEventId).Distinct().Count(), Is.EqualTo(5));
            Assert.That(requests.Received.Select(r => r.Context.RequestId).Distinct().Count(), Is.EqualTo(5));
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }

    /// <summary>새 위치로 재시도할 때 같은 기습의 원인 ID는 유지하고 요청 ID만 새로 발급하는지 확인합니다.</summary>
    /// <param name="status">요청 서비스가 반환할 실행 상태입니다.</param>
    /// <param name="expected">위치 불가와 생성 실패는 총 두 번, 부분 생성이나 실행 수량 불명, 권한 거절은 한 번입니다.</param>
    [TestCase(EncounterRequestStatus.SpawnFailed, 2)]
    [TestCase(EncounterRequestStatus.OriginUnavailable, 2)]
    [TestCase(EncounterRequestStatus.PartialSpawn, 1)]
    [TestCase(EncounterRequestStatus.ExecutionFailed, 1)]
    [TestCase(EncounterRequestStatus.Unauthorized, 1)]
    public void Pipeline_OnlyRetriesKnownZeroAtDifferentOrigin(EncounterRequestStatus status, int expected)
    {
        var root = new GameObject("Event spawn test");
        root.SetActive(false);
        try
        {
            root.AddComponent<NetworkObject>();
            var pipeline = new EncounterPipeline(_match, root.AddComponent<EnemySpawnExecutor>(), null, new EncounterBudgetSettings());
            var requests = new Requests { Status = status };
            pipeline.BindEvents(requests, _player, () => true);
            pipeline.Events.Register(_ambush);
            var cause = Guid.NewGuid();
            Check(0);
            pipeline.SubmitEvent(Check(5), cause);
            Assert.That(requests.Received.Count, Is.EqualTo(expected));
            foreach (var request in requests.Received)
            {
                Assert.That(request.CauseEventId, Is.EqualTo(cause));
                Assert.That(request.Source, Is.EqualTo(EncounterRequestSource.SituationEvent));
                Assert.That(request.EventPresetSetCount, Is.EqualTo(1));
            }
            if (expected == 2)
            {
                Assert.That(requests.Received[1].Context.RequestId, Is.Not.EqualTo(requests.Received[0].Context.RequestId));
                Assert.That(requests.Received[1].Origin.PointId.Value, Is.EqualTo("second"));
            }
        }
        finally { UnityEngine.Object.DestroyImmediate(root); }
    }
}

/// <summary>Stage_1 호스트에서 일반 편성과 독립 이벤트의 관계, 중간보스 분대의 실제 생성을 검사합니다.</summary>
public sealed class Stage1WaveEventIntegrationTests
{
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    /// <summary>실제 플레이어 주변에서 늑대 한 세트를 요청하고 해당 Wave에 연결된 출현 위치와 응답을 보관합니다.</summary>
    private sealed class WolfWave : IEncounterEventPolicy
    {
        public EncounterEventTrigger Trigger => EncounterEventTrigger.Wave;
        public double IntervalSeconds => 0;
        public int Checks;
        public EncounterSpawnOrigin Origin;
        public WolfWave Previous;
        public readonly List<EncounterRequestResult> Results = new();
        public EncounterEventData GetRequirements(EncounterEventContext context)
        {
            Checks++;
            return EncounterEventData.Battlefield;
        }

        public EncounterEventSpawnPlan Plan(EncounterEventContext context)
        {
            // 전장만 요청한 정책도 출현 거리를 검사할 때는 플레이어 위치를 확보해야 합니다.
            var player = UnityEngine.Object.FindAnyObjectByType<TeamHJD.Game.Presentation.Scene.PlayerMatchPresence>();
            var position = player.transform.position;
            Origin = context.Source.FindOrigin(context, "BlackWolf", "AssassinSquad",
                new BattlefieldPoint(position.x, position.y), 42, 60, Previous?.Origin);
            return Origin == null ? null : new EncounterEventSpawnPlan(new DefinitionId("AssassinSquad"), 1, Origin,
                onExecuted: Results.Add);
        }
    }

    /// <summary>
    /// 각 테스트가 재생 모드에 진입하기 전에 Stage1 호스트를 준비합니다. 직전 테스트에서 돌아온 씬을 다시 열면
    /// 같은 에디터 갱신 중에 이미 해제된 물 표면의 미리보기 콜백이 실행될 수 있어 같은 씬은 유지합니다.
    /// </summary>
    internal static void PrepareStage1Host()
    {
        const string stagePath = "Assets/Scenes/Gameplay/Stage_1.unity";
        if (SceneManager.sceneCount != 1 || SceneManager.GetActiveScene().path != stagePath)
            EditorSceneManager.OpenScene(stagePath);

        // 테스트마다 호스트는 새로 시작하며 다른 에디터와 포트가 겹치지 않도록 빈 로컬 포트를 할당받습니다.
        var transport = UnityEngine.Object.FindAnyObjectByType<UnityTransport>();
        Assert.That(transport, Is.Not.Null, "Stage_1에서 UnityTransport를 찾지 못했습니다.");
        transport.SetConnectionData("127.0.0.1", 0, "127.0.0.1");

        // 로컬 빌드 프로필에 Stage1이 없으면 Netcode가 재생 직전에 씬 추가를 묻습니다.
        // 배치 모드에서만 이 안내창의 단일 로그를 확인합니다. 빌드 목록을 바꾸거나 다른 오류를 무시하지 않습니다.
        var manager = UnityEngine.Object.FindAnyObjectByType<NetworkManager>();
        if (Application.isBatchMode && manager != null && manager.NetworkConfig.EnableSceneManagement &&
            UnityEditor.EditorBuildSettings.scenes.Count(scene => scene.path == stagePath) != 1)
            LogAssert.Expect(LogType.Assert, new System.Text.RegularExpressions.Regex(
                "^DisplayDialog: Add Scene to Scenes in Build The current scene was not found in the scenes in build"));
    }

    /// <summary>성공과 실패에 관계없이 통합 테스트에서 시작한 플레이 모드를 종료합니다.</summary>
    [UnityTearDown]
    public System.Collections.IEnumerator StopHost()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    /// <summary>
    /// Stage1 호스트가 씬 이름으로 불러온 설정을 그대로 사용해 Core의 이벤트 승인 이후 Enemy 실행 경로를 검사합니다.
    /// 서로 다른 두 사건에서 첫 처치 대상을 바꿔 킹과 퀸 양쪽의 광폭화와 분대 간 독립성을 확인합니다.
    /// </summary>
    /// <returns>호스트의 첫 정규 생산으로 필드 준비를 확인한 뒤 같은 프레임에서 두 분대를 비교합니다.</returns>
    [UnityTest, Explicit("Stage_1 호스트의 중간보스 분대 설정과 광폭화 검증")]
    public System.Collections.IEnumerator Stage1_MidbossSlimesSpawnTogetherAndEnrageOnlyTheirPartner()
    {
        PrepareStage1Host();
        yield return new EnterPlayMode();
        var binding = UnityEngine.Object.FindAnyObjectByType<EncounterSceneBinding>();
        Assert.That(binding, Is.Not.Null);
        yield return WaitForRegularWave(binding);
        VerifyMidbossSlimes(binding);
    }

    /// <summary>같은 Stage1 매치에서 두 분대를 차례로 요청합니다. 재요청으로 개체가 늘거나 중복 사망으로 전투가 끝나지 않아야 합니다.</summary>
    /// <returns>정규 생산을 기다린 뒤 실제 점유율 판정은 생략하고 Core 승인 이후의 분대 요청을 순서대로 실행합니다.</returns>
    [UnityTest, Explicit("Stage_1 호스트의 33% 슬라임과 66% 고블린 메이지 순차 생성 검증")]
    public System.Collections.IEnumerator Stage1_SpawnsSlimePairAt33AndGoblinMageAt66()
    {
        PrepareStage1Host();
        yield return new EnterPlayMode();
        var binding = UnityEngine.Object.FindAnyObjectByType<EncounterSceneBinding>();
        Assert.That(binding, Is.Not.Null);
        yield return WaitForRegularWave(binding);

        var slimes = RequestFieldBoss(binding, 33, Guid.NewGuid());
        var pair = ResolveSlimePair(slimes);
        IFieldBossGroupStatus groups = binding;
        var king = pair.King.GetComponent<TeamHJD.Game.Presentation.Scene.SceneEntityIdentity>().EntityId;
        var queen = pair.Queen.GetComponent<TeamHJD.Game.Presentation.Scene.SceneEntityIdentity>().EntityId;
        pair.King.GetComponent<EnemyHealth>().TakeDamage(9999);
        Assert.That(pair.King.GetComponent<EnemyHealth>().IsDead, Is.True);
        Assert.That(groups.IsLastMemberDeath(slimes.EventId, king), Is.False);
        Assert.That(groups.IsLastMemberDeath(slimes.EventId, king), Is.False);
        Assert.That(RequestFieldBoss(binding, 33, slimes.EventId), Is.SameAs(slimes));

        // 첫 처치 후 재요청이 생존 목록을 초기화하지 않아야 하며 다른 사건의 사망은 무시해야 합니다.
        pair.Queen.GetComponent<EnemyHealth>().TakeDamage(9999);
        Assert.That(pair.Queen.GetComponent<EnemyHealth>().IsDead, Is.True);
        Assert.That(groups.IsLastMemberDeath(Guid.NewGuid(), queen), Is.False);
        Assert.That(groups.IsLastMemberDeath(slimes.EventId, queen), Is.True);
        Assert.That(groups.IsLastMemberDeath(slimes.EventId, queen), Is.False);

        int beforeMage = binding.ActiveEnemyCount;
        var mage = RequestFieldBoss(binding, 66, Guid.NewGuid());
        Assert.That(mage.PresetId, Is.EqualTo("MidbossGoblinMage"));
        Assert.That(mage.ActorIds, Has.Count.EqualTo(1));
        Assert.That(slimes.ActorIds.Intersect(mage.ActorIds), Is.Empty);
        Assert.That(binding.ActiveEnemyCount, Is.EqualTo(beforeMage + 1));

        // 일반 메이지나 다른 개체가 생성된 경우를 구분하기 위해 반환된 ID를 실제 네트워크 중간보스와 대조합니다.
        var bosses = UnityEngine.Object.FindObjectsByType<GoblinMageBossAbility>(FindObjectsSortMode.None)
            .Where(actor => actor.GetComponent<EnemyNetworkController>().IsSpawned).ToArray();
        Assert.That(bosses, Has.Length.EqualTo(1));
        Assert.That(bosses[0].GetComponent<TeamHJD.Game.Presentation.Scene.SceneEntityIdentity>().EntityId,
            Is.EqualTo(mage.ActorIds[0]));

        Assert.That(RequestFieldBoss(binding, 33, slimes.EventId), Is.SameAs(slimes));
        Assert.That(RequestFieldBoss(binding, 66, mage.EventId), Is.SameAs(mage));
        Assert.That(binding.ActiveEnemyCount, Is.EqualTo(beforeMage + 1));

        Assert.That(groups.IsLastMemberDeath(mage.EventId, king), Is.False);
        var mageHealth = bosses[0].GetComponent<EnemyHealth>();
        mageHealth.TakeDamage(9999);
        Assert.That(mageHealth.IsDead, Is.True);
        Assert.That(groups.IsLastMemberDeath(mage.EventId, mage.ActorIds[0]), Is.True);
        Assert.That(groups.IsLastMemberDeath(mage.EventId, mage.ActorIds[0]), Is.False);
    }

    /// <summary>호스트에 실제로 연결된 단계별 분대를 조회해 일반 스폰 지점에서 생성을 요청합니다. 테스트용 분대를 주입하지 않습니다.</summary>
    /// <param name="binding">Stage1의 매치와 전장 상태를 제공하는 호스트 연결부입니다.</param>
    /// <param name="thresholdPercent">Core가 승인했다고 가정하는 점유율 단계입니다. 단위는 퍼센트입니다.</param>
    /// <param name="eventId">같은 사건을 재요청할 때 유지하는 식별자입니다.</param>
    /// <returns>해당 사건의 실제 생성 지점과 개체 ID를 담은 최초 성공 결과입니다.</returns>
    private static FieldBossSpawnResult RequestFieldBoss(EncounterSceneBinding binding, int thresholdPercent, Guid eventId)
    {
        Assert.That(binding.IsServer, Is.True);
        var region = UnityEngine.Object.FindAnyObjectByType<TeamHJD.Game.Bootstrap.SceneComposition.RegionSceneBinding>().Source.Snapshot;
        IFieldBossSpawnService service = binding;
        Assert.That(service.TrySpawnFieldBoss(eventId, thresholdPercent, region, out var representative, out var reason), Is.True, reason);

        // 공통 계약은 대표 ID만 반환합니다. 분대 전체와 재응답을 검증할 때만 실제 실행 기록을 읽습니다.
        var pipeline = (EncounterPipeline)typeof(EncounterSceneBinding).GetField("_pipeline", Private).GetValue(binding);
        Assert.That(pipeline.TryGetFieldBossResult(eventId, out var result), Is.True);
        Assert.That(result.EventId, Is.EqualTo(eventId));
        Assert.That(pipeline.Executor.SpawnPointList.TryGetSpawnPoint(result.SpawnPointId, out _), Is.True);
        Assert.That(representative.IsEmpty, Is.False);
        Assert.That(representative, Is.EqualTo(result.ActorIds[0]));
        return result;
    }

    /// <summary>생성 결과의 두 ID가 서로 짝을 맺은 킹과 퀸인지 확인합니다.</summary>
    /// <param name="result">Stage1의 33% 사건에서 받은 생성 결과입니다.</param>
    /// <returns>광폭화 전의 킹과 퀸입니다.</returns>
    private static (SlimeMidbossEnrage King, SlimeMidbossEnrage Queen) ResolveSlimePair(FieldBossSpawnResult result)
    {
        Assert.That(result.PresetId, Is.EqualTo("MidbossSlimePair"));
        Assert.That(result.ActorIds, Has.Count.EqualTo(2));
        var members = UnityEngine.Object.FindObjectsByType<SlimeMidbossEnrage>(FindObjectsSortMode.None)
            .Where(actor => actor.IsSpawned && result.ActorIds.Contains(
                actor.GetComponent<TeamHJD.Game.Presentation.Scene.SceneEntityIdentity>().EntityId)).ToArray();
        Assert.That(members, Has.Length.EqualTo(2));
        var king = members.Single(actor => actor.TryGetComponent<SlimeKingSpikeAbility>(out _));
        var queen = members.Single(actor => actor.TryGetComponent<SlimeQueenVolleyAbility>(out _));
        Assert.That(king.Partner, Is.SameAs(queen.transform));
        Assert.That(queen.Partner, Is.SameAs(king.transform));
        Assert.That(king.IsEnraged || queen.IsEnraged, Is.False);
        return (king, queen);
    }

    /// <summary>같은 사건을 다시 요청해도 죽은 파트너가 돌아오지 않고, 광폭화가 다른 분대로 전파되지 않아야 합니다.</summary>
    /// <param name="binding">두 슬라임 분대를 생성할 Stage1의 호스트 연결부입니다.</param>
    private static void VerifyMidbossSlimes(EncounterSceneBinding binding)
    {
        var first = RequestFieldBoss(binding, 33, Guid.NewGuid());
        var second = RequestFieldBoss(binding, 33, Guid.NewGuid());
        Assert.That(first.ActorIds.Intersect(second.ActorIds), Is.Empty);
        var firstPair = ResolveSlimePair(first);
        var secondPair = ResolveSlimePair(second);
        firstPair.King.GetComponent<EnemyHealth>().TakeDamage(9999);
        Assert.That(firstPair.Queen.IsEnraged, Is.True);
        Assert.That(secondPair.Queen.IsEnraged || secondPair.King.IsEnraged, Is.False);
        secondPair.Queen.GetComponent<EnemyHealth>().TakeDamage(9999);
        Assert.That(secondPair.King.IsEnraged, Is.True);
        int survivors = binding.ActiveEnemyCount;
        Assert.That(RequestFieldBoss(binding, 33, first.EventId), Is.SameAs(first));
        Assert.That(binding.ActiveEnemyCount, Is.EqualTo(survivors));
    }

    /// <summary>첫 자동 생산을 확인한 뒤 일반 편성 성공과 거절을 한 번씩 유도합니다. 각 Wave에서 이벤트 두 건으로 늑대 네 마리씩, 총 여덟 마리가 생성돼야 합니다.</summary>
    /// <returns>Stage_1의 플레이 모드 진입과 첫 정규 생산을 기다리는 실행 순서입니다.</returns>
    [UnityTest, Explicit("Stage_1 NGO Host에서 정규 생산과 복수 이벤트를 함께 검증")]
    public System.Collections.IEnumerator Stage1_RegularWaveAndRejectedWaveBothSubmitIndependentEvents()
    {
        PrepareStage1Host();
        yield return new EnterPlayMode();
        var binding = UnityEngine.Object.FindAnyObjectByType<EncounterSceneBinding>();
        Assert.That(binding, Is.Not.Null, "Stage_1에서 EncounterSceneBinding을 찾지 못했습니다.");
        yield return WaitForRegularWave(binding);
        VerifyWaves(binding);
    }

    /// <summary>테스트가 직접 보낸 요청을 자동 생산 성공으로 오인하지 않도록 첫 정규 생산을 먼저 확인합니다.</summary>
    /// <param name="binding">현재 Stage_1 매치의 요청 완료 기록을 제공하는 연결부입니다.</param>
    /// <returns>정규 생산에 성공할 때까지 프레임마다 대기합니다. 실제 시간으로 30초가 지나면 검사를 실패로 처리합니다.</returns>
    private static System.Collections.IEnumerator WaitForRegularWave(EncounterSceneBinding binding)
    {
        const int timeoutSeconds = 30;
        double deadline = Time.realtimeSinceStartupAsDouble + timeoutSeconds;
        while (Time.realtimeSinceStartupAsDouble < deadline)
        {
            if (binding.RecentDiagnostics.Any(e => e.Source == EncounterRequestSource.MatchProduction &&
                e.Kind == GameDiagnosticKind.RequestCompleted))
                yield break;
            yield return null;
        }
        Assert.Fail($"Stage_1에서 {timeoutSeconds}초 안에 정규 자동 생산 성공을 확인하지 못했습니다.");
    }

    /// <summary>일반 편성 성공과 예산 부족 거절 시 각각 두 이벤트를 실행하고 같은 요청을 다시 보내 중복 생성을 검사합니다.</summary>
    /// <param name="binding">실제 스폰 요청과 생성 기록을 확인할 Stage_1의 Host 연결부입니다.</param>
    internal static void VerifyWaves(EncounterSceneBinding binding)
    {
        Assert.That(binding.IsServer, Is.True);
        var pipeline = (EncounterPipeline)typeof(EncounterSceneBinding).GetField("_pipeline", Private).GetValue(binding);
        var issuer = (PlayerId)typeof(EncounterSceneBinding).GetField("_authorityIssuer", Private).GetValue(binding);
        var budget = typeof(EncounterSceneBinding).GetField("spawnBudget", Private);
        var saved = budget.GetValue(binding);
        var first = new WolfWave();
        var second = new WolfWave { Previous = first };
        pipeline.Events.Register(first);
        pipeline.Events.Register(second);
        try
        {
            Verify(false, 1);
            budget.SetValue(binding, 0);
            Verify(true, 2);
        }
        finally { budget.SetValue(binding, saved); }

        void Verify(bool rejectRegular, int wave)
        {
            var id = Guid.NewGuid();
            var request = EncounterRequest.Automatic(new MatchRequestContext(binding.BoundMatchId, id, issuer),
                20, EncounterRequestSource.MatchProduction);
            var result = binding.Submit(request, issuer);
            if (rejectRegular) Assert.That(result.Status, Is.EqualTo(EncounterRequestStatus.PlanRejected), result.Reason);
            else Assert.That(result.HasSpawned, Is.True, result.Reason);
            Assert.That(binding.Submit(request, issuer).IsReplay, Is.True);
            Assert.That(first.Checks, Is.EqualTo(wave));
            Assert.That(second.Checks, Is.EqualTo(wave));
            Assert.That(first.Results.Count, Is.EqualTo(wave));
            Assert.That(second.Results.Count, Is.EqualTo(wave));
            var results = new[] { first.Results.Last(), second.Results.Last() };
            Assert.That(results.All(r => r.Status == EncounterRequestStatus.Spawned && r.SpawnedCount == 2), Is.True);
            var children = binding.RecentDiagnostics.Where(e => e.Source == EncounterRequestSource.SituationEvent &&
                e.ExecutionContext.CauseEventId == id).ToArray();
            Assert.That(children.Count(e => e.Kind == GameDiagnosticKind.RequestStarted), Is.EqualTo(2));
            Assert.That(children.Count(e => e.Kind == GameDiagnosticKind.RequestCompleted && e.ActualCount == 2), Is.EqualTo(2));
            Assert.That(children.Select(e => e.ExecutionContext.RequestGuid).Distinct(),
                Is.EquivalentTo(results.Select(r => r.RequestId)));
            Assert.That(children.Count(e => e.Kind == GameDiagnosticKind.EnemySpawned && e.EnemyType == "BlackWolf"), Is.EqualTo(4));
        }
    }
}
