// EnemyTest에서는 분대 생성 완료 조건과 중간보스 생성 결과 재사용, 재도전과 롤백 시 슬라임과 메이지의 상태 및 탄환 복구를 검증합니다.
// Initial_Stage에서는 정식 요청·재전송·변조 요청과 생성 수를 대조합니다.
// 1인 Host 검증이며 원격 Client 전송을 대신하지 않습니다.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using NUnit.Framework;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Enemies.Encounter;
using TeamHJD.Game.Infrastructure;
using TeamHJD.Game.Presentation.Scene;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
/// <summary>
/// 공통 Encounter 요청의 검증과 실행 결과 전달을 검사합니다.
/// </summary>
public sealed class EncounterRequestIntegrationTests
{
    /// <summary>일반 명령과 후보가 있는 명령 모두 명시적으로 전원 생성을 요청할 때만 회수하며 잘못된 정책은 거절합니다.</summary>
    [Test]
    public void SpawnInstruction_RequiresExplicitCompletionPolicy()
    {
        var entries = new[] { new EnemySpawnEntry("SlimeKing", 1) };
        Assert.That(new SpawnInstruction("test", "A", entries).CompletionPolicy, Is.EqualTo(SpawnCompletionPolicy.AllowPartial));
        var ordered = new SpawnInstruction("test", entries, new[] { "A", "B" }, EnemyTargetRule.PlayerOrTurret,
            SpawnCompletionPolicy.RequireAll);
        Assert.That(ordered.CompletionPolicy, Is.EqualTo(SpawnCompletionPolicy.RequireAll));
        Assert.That(ordered.SpawnPointCandidates, Is.EqualTo(new[] { "A", "B" }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SpawnInstruction("test", "A", entries, completionPolicy: (SpawnCompletionPolicy)99));
    }

    /// <summary>실제 호스트에서 위치 부족, 생성 도중 취소와 예외, 전원 성공을 차례로 재현해 네트워크 개체와 관측 결과를 대조합니다.</summary>
    /// <returns>적 자동 생산이 없는 EnemyTest의 호스트를 최대 20초 동안 기다린 뒤 한 프레임에서 결과를 비교합니다.</returns>
    [UnityTest]
    public IEnumerator ActualHost_RequiresAllSquadMembersBeforeReportingSpawns() => RunEnemyTestHost(VerifySquadCompletion);

    /// <summary>실제 호스트에서 후보 순회, 전원 회수 후 재시도와 부분 성공 시 중단을 검증합니다.</summary>
    /// <returns>EnemyTest에 진입해 같은 프레임의 생성 결과와 타깃, 분산 이력을 비교한 뒤 편집 모드로 돌아갑니다.</returns>
    [UnityTest]
    public IEnumerator ActualHost_TriesPlannedSpawnPointsInOrder() => RunEnemyTestHost(VerifyPlannedSpawnPoints);

    /// <summary>Core의 점유율 발동을 모의하고 실제 호스트에서 단계별 사건의 중복 방지와 재도전 시 결과 초기화를 검증합니다.</summary>
    /// <returns>EnemyTest 호스트에서 두 단계의 사건을 서로 다른 요청 ID로 반복한 뒤 편집 모드로 돌아갑니다.</returns>
    [UnityTest]
    public IEnumerator ActualHost_ReusesFieldBossResultUntilRetry() => RunEnemyTestHost(VerifyFieldBossResult);

    /// <summary>공간 부족은 재시도할 수 있지만 한 번 성공한 사건은 개체가 사라져도 다른 분대로 바뀌거나 다시 생성되지 않아야 합니다.</summary>
    /// <param name="executor">실제 생성 개체와 스폰 지점을 확인할 EnemyTest 호스트의 실행기입니다.</param>
    /// <param name="match">두 단계의 생성 이력을 함께 관리할 테스트 매치입니다.</param>
    private static void VerifyFieldBossResult(EnemySpawnExecutor executor, MatchId match)
    {
        var points = executor.SpawnPointList.GetAvailableSpawnPoints().ToArray();
        var first = points.Single(point => point.SpawnPointId == "EnemyTest-03_Movement");
        var grid = new BattlefieldGridConfiguration(new BattlefieldPoint(first.Position.x, first.Position.y), 0, 100, 100, 10, 10);
        var snapshot = BattlefieldSpatialSnapshot.CreateMatchSnapshot(new BattlefieldTopologyBuilder().Build(BattlefieldSpatialInput.Empty),
            match, 1, new BattlefieldGridBuilder().Build(grid, BattlefieldSpatialInput.Empty, BattlefieldDynamicSpatialInput.Empty));
        var region = RegionGridSnapshot.FromCapturedCells(match, Guid.NewGuid(), 1, RegionPolicyMode.Static,
            new RegionGridDefinition(grid), Array.Empty<int>());
        var catalog = EnemySquadPresetCatalog.Load();
        Assert.That(catalog.TryGetPreset("MidbossSlimePair", out var pair), Is.True);
        var pipeline = new EncounterPipeline(match, executor, catalog, new EncounterBudgetSettings(), () => region);
        // Stage1의 실제 설정과 독립적으로 사건 ID 충돌을 검증하기 위해 이 매치의 66% 슬롯에만 늑대 분대를 연결합니다.
        Assert.That(catalog.TryGetPreset("AssassinSquad", out var wolves), Is.True);
        pipeline.BindFieldBossSquads(pair, wolves);
        Assert.That(pipeline.TryGetFieldBossPlan(33, out var plan33, out var reason), Is.True, reason);
        Assert.That(pipeline.TryGetFieldBossPlan(66, out var plan66, out reason), Is.True, reason);

        var eventId = Guid.NewGuid();
        long sequence = 0;
        FieldBossSpawnResult Request(Guid cause, EncounterEventSpawnPlan plan, out EncounterExecutionSummary summary)
        {
            var context = new EncounterExecutionContext(match, ++sequence, snapshot.Revision, EncounterRequestSource.StageProgression,
                plan.PresetId.Value, requestGuid: Guid.NewGuid(), causeEventId: cause, origin: plan.Origin);
            bool success = pipeline.SpawnEventPreset(snapshot, region, plan.PresetId.Value, plan.SetCount, context,
                out _, out summary, out var result);
            Assert.That(success, Is.EqualTo(result.Succeeded));
            return result;
        }

        var actors = new List<EnemyNetworkController>();
        FieldBossSpawnResult nested = null;
        void OnSpawn(EnemyNetworkController actor)
        {
            actors.Add(actor);
            if (actors.Count == 1) nested = Request(eventId, plan33, out _);
        }

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var placement = typeof(EnemySpawnExecutor).GetField("_placement", flags).GetValue(executor);
        var source = placement.GetType().GetField("Source", flags);
        var originalRandom = source.GetValue(placement);
        EnemyNetworkController.SpawnedInMatch += OnSpawn;
        try
        {
            source.SetValue(placement, new SpawnVisibilityPolicyTests.AlternatingOffsetRandom());
            foreach (var point in executor.SpawnPointList.GetRegisteredSpawnPoints())
                if (point != first) point.enabled = false;

            // 반경이 0인 첫 지점에 한 마리만 남으면 전원 생성 조건이 적용되지 않은 것입니다.
            Assert.That(Request(Guid.Empty, plan33, out _).Succeeded, Is.False);
            var failed = Request(eventId, plan33, out var blocked);
            Assert.That(blocked.PlannedCount, Is.EqualTo(2));
            Assert.That(failed.FailureReason, Does.Contain(first.SpawnPointId));
            Assert.That(failed.ActorIds, Is.Empty);
            Assert.That(actors, Is.Empty);

            var next = new GameObject("FieldBossFallback").AddComponent<SpawnPoint>();
            next.transform.position = first.Position;
            var data = new SerializedObject(next);
            data.FindProperty("spawnPointId").stringValue = "FieldBossFallback";
            data.FindProperty("spawnRadius").floatValue = 2;
            data.ApplyModifiedPropertiesWithoutUndo();
            var success = Request(eventId, plan33, out var spawned);
            Assert.That(success.Succeeded, Is.True, success.FailureReason);
            Assert.That(success.EventId, Is.EqualTo(eventId));
            Assert.That(success.SpawnPointId, Is.EqualTo(next.SpawnPointId));
            Assert.That(spawned.SpawnedCount, Is.EqualTo(2));
            Assert.That(actors.Count, Is.EqualTo(2));
            Assert.That(success.ActorIds, Is.EqualTo(actors.Select(actor => actor.GetComponent<SceneEntityIdentity>().EntityId)));
            Assert.That(success.ActorIds.Distinct().Count(), Is.EqualTo(2));
            Assert.That(nested.FailureReason, Is.EqualTo("FieldBossSpawnInProgress"));
            Assert.That(pipeline.CapturedBudget, Is.Zero);

            // 재응답은 최초 두 ID를 유지하지만 이번 요청의 신규 생성 수는 0입니다.
            var defeated = actors[0].GetComponent<EnemyHealth>();
            defeated.TakeDamage(9999);
            Assert.That(defeated.IsDead, Is.True);
            Assert.That(Request(eventId, plan33, out var replay), Is.SameAs(success));
            Assert.That(replay.SpawnedCount, Is.Zero);
            Assert.That(actors.Count, Is.EqualTo(2));
            Assert.That(pipeline.CaptureCheckpoint().Points[next.SpawnPointId], Is.EqualTo(2));

            // 복원 준비 중에는 이전 결과를 유지합니다. 적용 후에는 새 개체를 만들고 롤백하면 이전 결과가 복구됩니다.
            var restore = pipeline.PrepareEventRestore(Array.Empty<CheckpointSection>(), null);
            var rollback = pipeline.PrepareEventRestore(Array.Empty<CheckpointSection>(), null, rollback: true);
            Assert.That(Request(eventId, plan33, out _), Is.SameAs(success));
            actors[1].NetworkObject.Despawn(true);
            restore(0);
            var retry = Request(eventId, plan33, out _);
            Assert.That(retry.Succeeded, Is.True, retry.FailureReason);
            Assert.That(retry.ActorIds.Intersect(success.ActorIds), Is.Empty);
            rollback(0);
            Assert.That(Request(eventId, plan33, out _), Is.SameAs(success));
            Assert.That(actors.Count, Is.EqualTo(4));

            // 롤백한 33% 사건 ID로 66% 분대를 요청하면 최초 결과와 생성 이력을 모두 보존해야 합니다.
            var conflict = Request(eventId, plan66, out var rejected);
            Assert.That(conflict.FailureReason, Is.EqualTo("FieldBossEventConflict"));
            Assert.That(conflict.ActorIds, Is.Empty);
            Assert.That(rejected.SpawnedCount, Is.Zero);
            Assert.That(actors.Count, Is.EqualTo(4));

            // 별개의 사건은 같은 매치에서 한 번씩 성공하고 이후 재요청은 각 단계의 개체 ID만 반환합니다.
            var nextEventId = Guid.NewGuid();
            var second = Request(nextEventId, plan66, out var secondSpawn);
            Assert.That(second.Succeeded, Is.True, second.FailureReason);
            Assert.That(second.PresetId, Is.EqualTo(wolves.SquadOrder));
            Assert.That(secondSpawn.SpawnedCount, Is.EqualTo(2));
            Assert.That(second.ActorIds, Is.EqualTo(actors.Skip(4).Select(actor => actor.GetComponent<SceneEntityIdentity>().EntityId)));
            Assert.That(Request(nextEventId, plan66, out _), Is.SameAs(second));
            Assert.That(Request(eventId, plan33, out _), Is.SameAs(success));
            Assert.That(actors.Count, Is.EqualTo(6));
        }
        finally
        {
            EnemyNetworkController.SpawnedInMatch -= OnSpawn;
            source.SetValue(placement, originalRandom);
        }
    }

    /// <summary>다른 워크트리와 포트가 겹치지 않도록 임시 포트로 EnemyTest 호스트를 시작합니다.</summary>
    /// <param name="verify">호스트 준비 후 실행기와 매치 ID를 받아 검증할 함수입니다.</param>
    /// <returns>최대 20초 동안 준비를 기다리고 검증을 마치면 재생을 종료합니다.</returns>
    private static IEnumerator RunEnemyTestHost(Action<EnemySpawnExecutor, MatchId> verify)
    {
        if (!EditorApplication.isPlaying)
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Tests/EnemyTest.unity", OpenSceneMode.Single);
            Object.FindAnyObjectByType<UnityTransport>()?.SetConnectionData("127.0.0.1", 0, "127.0.0.1");
        }
        yield return new EnterPlayMode();
        float deadline = Time.realtimeSinceStartup + 20f;
        var binding = Object.FindAnyObjectByType<EncounterSceneBinding>();
        while (Time.realtimeSinceStartup < deadline &&
            (binding == null || binding.BoundMatchId.IsEmpty || binding.ExecutionTarget?.CanSpawn != true))
        {
            yield return null;
            binding = Object.FindAnyObjectByType<EncounterSceneBinding>();
        }
        Assert.That(binding?.ExecutionTarget?.CanSpawn, Is.True, "EnemyTest 호스트가 준비되지 않았습니다.");
        verify(binding.ExecutionTarget, binding.BoundMatchId);
        yield return new ExitPlayMode();
    }

    /// <summary>
    /// 동일한 이동면의 세 지점을 사용해 첫 지점의 공간 부족과 두 번째 지점의 비활성화를 재현합니다.
    /// 다른 지점에서 성공한 경우 계획 수량은 한 번만 집계하고 실제 생성 지점에만 이력을 남겨야 합니다.
    /// </summary>
    private static void VerifyPlannedSpawnPoints(EnemySpawnExecutor executor, MatchId match)
    {
        var center = executor.SpawnPointList.GetAvailableSpawnPoints().Single(p => p.SpawnPointId == "EnemyTest-03_Movement").Position;
        var xy = new BattlefieldPoint(center.x, center.y);
        var grid = new BattlefieldGridConfiguration(xy, 0, 100, 100, 10, 10);
        var snapshot = BattlefieldSpatialSnapshot.CreateMatchSnapshot(new BattlefieldTopologyBuilder().Build(BattlefieldSpatialInput.Empty),
            match, 1, new BattlefieldGridBuilder().Build(grid, BattlefieldSpatialInput.Empty, BattlefieldDynamicSpatialInput.Empty));
        var region = RegionGridSnapshot.FromCapturedCells(match, Guid.NewGuid(), 1, RegionPolicyMode.Static,
            new RegionGridDefinition(grid), Array.Empty<int>());

        SpawnPoint CreatePoint(string id, float radius)
        {
            var point = new GameObject(id).AddComponent<SpawnPoint>();
            point.transform.position = center;
            var data = new SerializedObject(point);
            data.FindProperty("spawnPointId").stringValue = id;
            data.FindProperty("spawnRadius").floatValue = radius;
            data.ApplyModifiedPropertiesWithoutUndo();
            return point;
        }

        // A의 반경은 0이라 킹과 퀸이 함께 들어갈 수 없습니다. B와 C는 모두 가능해 우선순위를 구분할 수 있습니다.
        var a = CreatePoint("retry-A", 0);
        var b = CreatePoint("retry-B", 2);
        var c = CreatePoint("retry-C", 2);
        var collection = new EncounterCollection(snapshot, region, executor.SpawnPointList, Array.Empty<TargetableComponent>(), 0);
        var situation = new EncounterSituation(collection);
        foreach (var point in new[] { c, b, a })
        {
            situation.EventCandidates.Add(new SpatialSpawnCandidate(point.SpawnPointId, xy));
            var target = new GameObject("Target for " + point.SpawnPointId).AddComponent<TargetableComponent>();
            target.SetTargetType(TargetType.Turret);
            target.SetHealth(10, 10);
            situation.Targets.Add(point.SpawnPointId, target);
        }

        var context = new EncounterExecutionContext(match, 1, 1, EncounterRequestSource.SituationEvent,
            origin: EncounterSpawnOrigin.Automatic);
        var planner = new EncounterPlanner(match, EnemySquadPresetCatalog.Load(), executor.Catalog, new EncounterBudgetSettings());
        Assert.That(planner.TryPlan(situation, "MidbossSlimePair", 0, new SquadSelectionSettings(), null, context, null,
            out var planned, out string reason, eventPresetSetCount: 1), Is.True, reason);
        var original = planned.Instructions.Single();
        Assert.That(original.SpawnPointCandidates, Is.EqualTo(new[] { a.SpawnPointId, b.SpawnPointId, c.SpawnPointId }));
        SpawnInstruction RequireAll(params string[] ids) =>
            new(original.SquadOrder, original.Enemies, ids, original.TargetRule, SpawnCompletionPolicy.RequireAll);
        var ordered = RequireAll(original.SpawnPointCandidates.ToArray());
        var plan = new EncounterPlan(snapshot, new[] { ordered }, planned.Candidates, planned.Policy, planned.EnvironmentPolicy,
            planned.PlanningMilliseconds, targets: planned.Targets);
        var step = new EncounterExecutorStep(executor, () => region);
        var actors = new List<EnemyNetworkController>();
        var events = new List<EnemyLifecycleObservation>();
        var actuals = new List<SpawnDecisionSnapshot.Actual>();
        using var cancellation = new CancellationTokenSource();
        bool cancelOnSpawn = false;
        bool closeOnFirst = false;
        void OnSpawn(EnemyNetworkController actor)
        {
            actors.Add(actor);
            if (cancelOnSpawn) cancellation.Cancel();
            if (closeOnFirst && actors.Count == 1) b.SetEnemySpawnEnabled(false);
        }

        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var placement = typeof(EnemySpawnExecutor).GetField("_placement", flags).GetValue(executor);
        var source = placement.GetType().GetField("Source", flags);
        var originalRandom = source.GetValue(placement);
        var random = new SpawnVisibilityPolicyTests.AlternatingOffsetRandom();
        EnemyNetworkController.SpawnedInMatch += OnSpawn;
        executor.LifecycleObserved += events.Add;
        try
        {
            source.SetValue(placement, random);
            Assert.That(step.Execute(collection, plan, context, 0, out string result, out var summary, out var executed), Is.True, result);
            Assert.That(summary.PlannedCount, Is.EqualTo(2));
            Assert.That(summary.SpawnedCount, Is.EqualTo(2));
            Assert.That(summary.SpawnDecision.Plans.All(p => p.PointId == b.SpawnPointId && string.IsNullOrEmpty(p.ExecutionReason)), Is.True);
            Assert.That(executed.Select(item => item.PointId), Is.EqualTo(new[] { b.SpawnPointId, b.SpawnPointId }));
            Assert.That(actors.Count, Is.EqualTo(2));
            Assert.That(actors.All(actor => actor.GetComponent<EnemyTargeting>().Target == situation.Targets[b.SpawnPointId].TargetTransform), Is.True);
            planner.RecordExecuted(snapshot, executed);
            var history = planner.CaptureCheckpoint().Points;
            Assert.That(history[a.SpawnPointId], Is.Zero);
            Assert.That(history[b.SpawnPointId], Is.EqualTo(2));
            Assert.That(history[c.SpawnPointId], Is.Zero);

            // A의 중심만 시야에 넣으면 부분 허용 명령도 A에서 아무도 생성하지 못하고 화면 밖인 B로 넘어갑니다.
            var visibility = new SpawnVisibilityPolicy(new[] { new Rect(center.x - .25f, center.y - .25f, .5f, .5f) }, 0f);
            Assert.That(executor.Execute(original, context, actuals.Add, visibility: visibility), Is.EqualTo(2));
            Assert.That(actuals.Select(item => item.PointId), Is.EqualTo(new[] { b.SpawnPointId, b.SpawnPointId }));
            actuals.Clear();

            // 매치 요청이 취소된 경우에는 B를 회수하고 C가 남아 있어도 더 이상 위치를 추첨하지 않습니다.
            var pair = RequireAll(b.SpawnPointId, c.SpawnPointId);
            var cancelled = new EncounterExecutionContext(match, 2, 1, EncounterRequestSource.SituationEvent,
                spawnCancellation: cancellation.Token);
            actors.Clear();
            cancelOnSpawn = true;
            int samplesBeforeCancel = random.SampleCount;
            Assert.That(executor.Execute(pair, cancelled, actuals.Add), Is.Zero);
            Assert.That(random.SampleCount - samplesBeforeCancel, Is.EqualTo(2));
            Assert.That(actors.Single().IsSpawned, Is.False);
            Assert.That(actuals, Is.Empty);
            cancelOnSpawn = false;

            // B에서 첫 개체를 만든 직후 지점이 닫히면 해당 개체를 회수한 뒤 C에서만 두 건의 성공을 알립니다.
            actors.Clear();
            events.Clear();
            closeOnFirst = true;
            Assert.That(executor.Execute(pair, context, actuals.Add), Is.EqualTo(2));
            Assert.That(actors.Count, Is.EqualTo(3));
            Assert.That(actors[0].IsSpawned, Is.False);
            Assert.That(events.Select(item => item.SpawnPointId), Is.EqualTo(new[] { c.SpawnPointId, c.SpawnPointId }));
            Assert.That(actuals.Select(item => item.PointId), Is.EqualTo(new[] { c.SpawnPointId, c.SpawnPointId }));

            // 부분 생성에서는 B에 남긴 첫 개체를 유지하며 C로 넘어가지 않습니다.
            actors.Clear();
            b.SetEnemySpawnEnabled(true);
            var partial = new SpawnInstruction(original.SquadOrder, original.Enemies, pair.SpawnPointCandidates, original.TargetRule);
            Assert.That(executor.Execute(partial, context), Is.EqualTo(1));
            Assert.That(actors.Single().IsSpawned, Is.True);

            // B는 비활성이고 A는 첫 좌표 하나와 겹치는 두 번째 좌표 16개를 검사합니다. 중복 ID는 다시 검사하지 않습니다.
            int before = random.SampleCount;
            var blocked = RequireAll("missing", b.SpawnPointId, a.SpawnPointId, a.SpawnPointId);
            var failures = new List<string>();
            Assert.That(executor.Execute(blocked, context, null, failures.Add), Is.Zero);
            Assert.That(random.SampleCount - before, Is.EqualTo(17));
            Assert.That(failures.Single(), Does.Contain(a.SpawnPointId));

            // 지역 정보가 유효하지 않으면 지점만 바꿔서 복구할 수 없으므로 다음 후보를 조회하지 않습니다.
            int reads = 0;
            RegionGridSnapshot MissingRegion() { reads++; return null; }
            Assert.That(executor.Execute(ordered, context, null, currentRegion: MissingRegion), Is.Zero);
            Assert.That(reads, Is.EqualTo(1));

            // A에서 두 번째 자리를 찾기 직전에 구역을 닫습니다. B는 같은 스냅샷을 다시 적용해 구역을 열면 안 되고,
            // C부터는 새 스냅샷의 미점유 상태를 반영해 분대를 생성해야 합니다.
            closeOnFirst = false;
            b.SetEnemySpawnEnabled(true);
            actuals.Clear();
            var definition = new RegionGridDefinition(grid, Enumerable.Repeat(1, grid.TotalCellCount));
            var previous = RegionGridSnapshot.FromCapturedCells(match, region.GridId, 1, RegionPolicyMode.Static,
                definition, Array.Empty<int>());
            var updated = RegionGridSnapshot.FromCapturedCells(match, region.GridId, 2, RegionPolicyMode.Static,
                definition, Array.Empty<int>());
            int checks = 0;
            RegionGridSnapshot CurrentRegion()
            {
                if (++checks == 2) Assert.That(collection.Points.SetRegionSpawnEnabled(1, false), Is.True);
                return checks < 4 ? previous : updated;
            }
            Assert.That(executor.Execute(ordered, context, actuals.Add, currentRegion: CurrentRegion), Is.EqualTo(2));
            Assert.That(actuals.Select(item => item.PointId), Is.EqualTo(new[] { c.SpawnPointId, c.SpawnPointId }));
        }
        finally
        {
            executor.LifecycleObserved -= events.Add;
            EnemyNetworkController.SpawnedInMatch -= OnSpawn;
            source.SetValue(placement, originalRandom);
        }
    }

    /// <summary>기존 적 한 마리를 남긴 상태에서 다음 명령의 실패가 이전 적이나 킬 집계에 영향을 주지 않는지 확인합니다.</summary>
    private static void VerifySquadCompletion(EnemySpawnExecutor executor, MatchId match)
    {
        var point = executor.SpawnPointList.GetAvailableSpawnPoints().Single(p => p.SpawnPointId == "EnemyTest-03_Movement");
        var entries = new[] { new EnemySpawnEntry("SlimeKing", 1), new EnemySpawnEntry("SlimeQueen", 1) };
        var partial = new SpawnInstruction("MidbossSlimePair", point.SpawnPointId, entries);
        var complete = new SpawnInstruction("MidbossSlimePair", point.SpawnPointId, entries,
            completionPolicy: SpawnCompletionPolicy.RequireAll);
        var grid = new BattlefieldGridConfiguration(new BattlefieldPoint(point.Position.x, point.Position.y), 0, 100, 100, 10, 10);
        var region = RegionGridSnapshot.FromCapturedCells(match, Guid.NewGuid(), 1, RegionPolicyMode.Static,
            new RegionGridDefinition(grid), Array.Empty<int>());
        var actuals = new List<SpawnDecisionSnapshot.Actual>();
        var events = new List<EnemyLifecycleObservation>();
        var spawned = new List<EnemyNetworkController>();
        int deaths = 0;
        using var cancellation = new CancellationTokenSource();
        var context = new EncounterExecutionContext(match, 1, 1, EncounterRequestSource.SituationEvent);
        var cancelled = new EncounterExecutionContext(match, 2, 1, EncounterRequestSource.SituationEvent,
            spawnCancellation: cancellation.Token);
        bool cancelOnSpawn = false;
        void OnSpawn(EnemyNetworkController actor)
        {
            spawned.Add(actor);
            if (cancelOnSpawn) cancellation.Cancel();
        }
        void OnDeath(MatchId _, TeamHJD.Game.Domain.EntityId id) => deaths++;

        // 고정된 두 방향을 반복 추첨해 실제 NavMesh에서 반경 0과 반경 2의 결과만 비교합니다.
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var placement = typeof(EnemySpawnExecutor).GetField("_placement", flags).GetValue(executor);
        var source = placement.GetType().GetField("Source", flags);
        var originalRandom = source.GetValue(placement);
        EnemyNetworkController.SpawnedInMatch += OnSpawn;
        executor.LifecycleObserved += events.Add;
        executor.DeathObserved += OnDeath;
        try
        {
            source.SetValue(placement, new SpawnVisibilityPolicyTests.AlternatingOffsetRandom());
            // 반경이 0이면 서로 다른 두 자리를 마련할 수 없어 네트워크 생성도 시작하지 않습니다.
            Assert.That(point.SpawnRadius, Is.Zero);
            Assert.That(executor.Execute(complete, context, actuals.Add), Is.Zero);
            Assert.That(spawned, Is.Empty);

            // 기존 기본 정책은 첫 개체가 나온 뒤 지점이 닫혀도 이미 생성한 개체를 유지합니다.
            void DisableAfterFirst(SpawnDecisionSnapshot.Actual _) => point.SetEnemySpawnEnabled(false);
            Assert.That(executor.Execute(partial, context, DisableAfterFirst), Is.EqualTo(1));
            var previous = spawned.Single();
            int initialCount = executor.SpawnedEnemyCount;
            point.SetEnemySpawnEnabled(true);
            var data = new SerializedObject(point);
            data.FindProperty("spawnRadius").floatValue = 2f;
            data.ApplyModifiedPropertiesWithoutUndo();
            spawned.Clear();
            events.Clear();

            // 첫 개체가 NGO에 등록되는 순간 취소합니다. 생성 성공과 사망은 외부로 전달되지 않아야 합니다.
            cancelOnSpawn = true;
            Assert.That(executor.Execute(complete, cancelled, actuals.Add), Is.Zero);
            cancelOnSpawn = false;
            Assert.That(spawned.Single().IsSpawned, Is.False);
            Assert.That(executor.SpawnedEnemyCount, Is.EqualTo(initialCount));
            spawned.Clear();

            // 마지막 개체가 생성된 뒤 최신 지역을 읽는 중 예외가 나도 두 개체와 파트너 연결을 모두 회수합니다.
            RegionGridSnapshot ReadRegion() => spawned.Count == 2 ? throw new InvalidOperationException("test region failure") : region;
            Assert.Throws<InvalidOperationException>(() => executor.Execute(complete, context, actuals.Add, currentRegion: ReadRegion));
            Assert.That(spawned.Count, Is.EqualTo(2));
            Assert.That(spawned.All(actor => !actor.IsSpawned), Is.True);
            Assert.That(previous.IsSpawned, Is.True);
            Assert.That(executor.SpawnedEnemyCount, Is.EqualTo(initialCount));
            Assert.That(actuals, Is.Empty);
            Assert.That(events, Is.Empty);
            Assert.That(deaths, Is.Zero);
            spawned.Clear();

            // 성공 통지를 받는 시점에는 전원이 등록돼 있어야 하며 같은 세트의 두 개체가 서로 연결되어야 합니다.
            var counts = new List<int>();
            Assert.That(executor.Execute(complete, context, actual =>
            {
                counts.Add(executor.SpawnedEnemyCount);
                actuals.Add(actual);
            }), Is.EqualTo(2));
            Assert.That(counts, Is.EqualTo(new[] { initialCount + 2, initialCount + 2 }));
            Assert.That(actuals.Select(a => a.EntityId).Distinct().Count(), Is.EqualTo(2));
            Assert.That(events.Select(e => e.Kind), Is.EqualTo(new[] { GameDiagnosticKind.EnemySpawned, GameDiagnosticKind.EnemySpawned }));
            Assert.That(spawned[0].GetComponent<SlimeMidbossEnrage>().Partner, Is.EqualTo(spawned[1].transform));
            Assert.That(spawned[1].GetComponent<SlimeMidbossEnrage>().Partner, Is.EqualTo(spawned[0].transform));
            Assert.That(Vector2.Distance(spawned[0].transform.position, spawned[1].transform.position), Is.GreaterThanOrEqualTo(1f));
        }
        finally
        {
            executor.DeathObserved -= OnDeath;
            executor.LifecycleObserved -= events.Add;
            EnemyNetworkController.SpawnedInMatch -= OnSpawn;
            source.SetValue(placement, originalRandom);
        }
    }

    [UnityTearDown]
    public IEnumerator StopScene()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    /// <summary>
    /// EnemyTest 호스트에서 전용 편성과 실제 네트워크 탄환을 생성합니다. 재도전에는 주문과 탄환이 남지 않고
    /// 복원에 실패한 경우에만 시전 중인 마력 폭풍과 이미 발사한 탄환이 돌아오는지 확인합니다.
    /// </summary>
    /// <returns>호스트를 시작해 마력 폭풍과 탄환의 복구를 검증한 뒤 재생 모드를 종료합니다.</returns>
    [UnityTest]
    public IEnumerator ActualHost_MageStormSurvivesRollbackButNotRetry()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Tests/EnemyTest.unity", OpenSceneMode.Single);
        yield return new EnterPlayMode();
        var launcher = Object.FindAnyObjectByType<EncounterSceneBinding>();
        float deadline = Time.realtimeSinceStartup + 20f;
        while ((!launcher.IsServer || launcher.BoundMatchId.IsEmpty || launcher.ExecutionTarget == null ||
                !launcher.ExecutionTarget.CanSpawn) && Time.realtimeSinceStartup < deadline) yield return null;

        var executor = launcher.ExecutionTarget;
        Assert.That(executor.CanSpawn, Is.True);
        var writer = ((ICheckpointParticipantProvider)launcher).GetCheckpointParticipants().Single(p => p.Key == "world/enemies");
        var codec = new BinaryCheckpointPayloadCodec();
        var config = new MatchConfig(launcher.BoundMatchId, MatchMode.Story, new StageId("stage"), new DefinitionId("normal"),
            "test", 1, new[] { new PlayerLoadoutSnapshot(new PlayerId("local-player"), null) });
        var context = new CheckpointCaptureContext(config, 0, Guid.NewGuid());
        // EnemyTest의 연습 표적도 실제 플레이어처럼 롤백 후 분대 타깃으로 다시 찾을 수 있어야 합니다.
        foreach (var target in Object.FindObjectsByType<EnemyDamageTestTarget>(FindObjectsSortMode.None))
            CheckpointActorFactory.EnsureIdentity(target.gameObject);
        var before = writer.Capture(context, codec);
        Assert.That(before.Version, Is.EqualTo(7));

        var point = executor.SpawnPointList.GetAvailableSpawnPoints().First(p => p.SpawnPointId == "EnemyTest-03_Movement");
        Assert.That(EnemySquadPresetCatalog.Load().TryGetPreset("MidbossGoblinMage", out var preset), Is.True);
        Assert.That(preset.ExcludeFromProduction, Is.True);
        var entry = preset.Composition.Single();
        Assert.That(entry.EnemyId, Is.EqualTo("GoblinMageMidboss"));
        Assert.That(entry.Weight, Is.EqualTo(1));
        var instruction = new SpawnInstruction(preset.SquadOrder, point.SpawnPointId,
            new[] { new EnemySpawnEntry(entry.EnemyId, entry.Weight) });
        Assert.That(executor.Execute(instruction), Is.EqualTo(1));
        var mage = LiveMages().Single();
        var health = mage.GetComponent<EnemyHealth>();
        health.TakeDamage(health.MaxHealth / 2);
        int wounded = health.CurrentHealth;
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(GoblinMageBossAbility);
        double now = FieldSimulationTime.Seconds(mage);
        // 같은 프레임에서 광폭화와 폭풍 시작을 재현해 재도전과 롤백의 차이만 검증합니다.
        var phase = type.GetNestedType("EnragePhase", BindingFlags.NonPublic);
        type.GetMethod("SetEnrage", flags).Invoke(mage, new[] { Enum.Parse(phase, "Enraged"), (object)0d });
        type.GetMethod("StartStorm", flags).Invoke(mage, new object[] { now });
        var active = type.GetProperty("StormActive", flags);
        Assert.That(active.GetValue(mage), Is.True);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Prefabs/Enemies/Runtime/Projectile/GoblinMageMidbossProjectile.prefab");
        var shot = Object.Instantiate(prefab).GetComponent<ArcaneOrbProjectile>();
        shot.BindOwner(mage);
        shot.Initialize(12, Vector2.right);
        shot.NetworkObject.Spawn();
        Assert.That(writer.Capture(context, codec).CopyPayload(), Is.EqualTo(before.CopyPayload()));
        var data = new CheckpointData(Guid.NewGuid(), DateTimeOffset.UtcNow, config.MatchId, config.StageId,
            config.DifficultyProfileId, config.Mode, config.RandomSeed, config.ContentVersion, 0, 1, new[] { before });
        var restore = new CheckpointRestoreContext(context, data, CheckpointRestorePolicy.Default);
        using (var step = (ICheckpointReferenceRestoreStep)writer.PrepareRestore(restore, before, codec))
        {
            step.Apply();
            step.ResolveReferences();
            Assert.That(LiveMages(), Is.Empty);
            Assert.That(LiveShots(), Is.Zero);
            step.Rollback();
            step.ResolveRollbackReferences();
            var resumed = LiveMages().Single();
            Assert.That(resumed.GetComponent<EnemyHealth>().CurrentHealth, Is.EqualTo(wounded));
            Assert.That(active.GetValue(resumed), Is.True);
            Assert.That(LiveShots(), Is.EqualTo(1));
        }

        using (var step = (ICheckpointReferenceRestoreStep)writer.PrepareRestore(restore, before, codec))
        {
            step.Apply();
            step.ResolveReferences();
        }
        Assert.That(executor.Execute(instruction), Is.EqualTo(1));
        var fresh = LiveMages().Single();
        Assert.That(fresh.GetComponent<EnemyHealth>().CurrentHealth, Is.EqualTo(fresh.GetComponent<EnemyHealth>().MaxHealth));
        Assert.That(active.GetValue(fresh), Is.False);
        Assert.That(LiveShots(), Is.Zero);
        yield return new ExitPlayMode();

        static GoblinMageBossAbility[] LiveMages() =>
            Object.FindObjectsByType<GoblinMageBossAbility>(FindObjectsSortMode.None)
                .Where(m => m.GetComponent<EnemyNetworkController>().IsSpawned).ToArray();
        static int LiveShots() =>
            Object.FindObjectsByType<ArcaneOrbProjectile>(FindObjectsSortMode.None).Count(p => p.IsSpawned);
    }

    /// <summary>
    /// 일반 메이지와 중간보스가 같은 탄환 클래스를 사용해도 발사자별로 복귀 여부가 달라야 합니다.
    /// 중간보스가 먼저 사라진 뒤 복귀해도 일반 메이지의 탄환 한 발만 복구되는지 검사합니다.
    /// </summary>
    /// <returns>호스트를 시작해 발사자별 탄환 복구를 검증한 뒤 재생 모드를 종료합니다.</returns>
    [UnityTest]
    public IEnumerator ActualHost_MageProjectilesFollowTheirSourceAfterDespawn()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Tests/EnemyTest.unity", OpenSceneMode.Single);
        yield return new EnterPlayMode();
        var launcher = Object.FindAnyObjectByType<EncounterSceneBinding>();
        float deadline = Time.realtimeSinceStartup + 20f;
        while ((!launcher.IsServer || launcher.BoundMatchId.IsEmpty || launcher.ExecutionTarget == null ||
                !launcher.ExecutionTarget.CanSpawn) && Time.realtimeSinceStartup < deadline) yield return null;

        var executor = launcher.ExecutionTarget;
        Assert.That(executor.CanSpawn, Is.True);
        var writer = ((ICheckpointParticipantProvider)launcher).GetCheckpointParticipants().Single(p => p.Key == "world/enemies");
        var codec = new BinaryCheckpointPayloadCodec();
        var config = new MatchConfig(launcher.BoundMatchId, MatchMode.Story, new StageId("stage"), new DefinitionId("normal"),
            "test", 1, new[] { new PlayerLoadoutSnapshot(new PlayerId("local-player"), null) });
        var context = new CheckpointCaptureContext(config, 0, Guid.NewGuid());
        // EnemyTest의 연습 표적도 실제 플레이어처럼 롤백 후 분대 타깃으로 다시 찾을 수 있어야 합니다.
        foreach (var target in Object.FindObjectsByType<EnemyDamageTestTarget>(FindObjectsSortMode.None))
            CheckpointActorFactory.EnsureIdentity(target.gameObject);
        var point = executor.SpawnPointList.GetAvailableSpawnPoints().First(p => p.SpawnPointId == "EnemyTest-03_Movement");
        var normal = new SpawnInstruction("Normal", point.SpawnPointId, new[] { new EnemySpawnEntry("GoblinMage", 1) });
        Assert.That(executor.Execute(normal), Is.EqualTo(1));
        var mage = Object.FindObjectsByType<EnemyProjectileAbility>(FindObjectsSortMode.None)
            .Single(actor => actor.GetComponent<EnemyNetworkController>().IsSpawned && actor is not GoblinMageBossAbility);
        SpawnOrb(mage, "GoblinMageProjectile");
        var expected = writer.Capture(context, codec);

        var boss = new SpawnInstruction("MidbossGoblinMage", point.SpawnPointId, new[] { new EnemySpawnEntry("GoblinMageMidboss", 1) });
        Assert.That(executor.Execute(boss), Is.EqualTo(1));
        var midboss = Object.FindAnyObjectByType<GoblinMageBossAbility>();
        SpawnOrb(midboss, "GoblinMageMidbossProjectile");
        midboss.GetComponent<EnemyNetworkController>().NetworkObject.Despawn(true);
        Assert.That(LiveOrbs(), Is.EqualTo(2));
        var saved = writer.Capture(context, codec);
        Assert.That(saved.CopyPayload(), Is.EqualTo(expected.CopyPayload()));

        var data = new CheckpointData(Guid.NewGuid(), DateTimeOffset.UtcNow, config.MatchId, config.StageId,
            config.DifficultyProfileId, config.Mode, config.RandomSeed, config.ContentVersion, 0, 1, new[] { saved });
        var restore = new CheckpointRestoreContext(context, data, CheckpointRestorePolicy.Default);
        using (var step = (ICheckpointReferenceRestoreStep)writer.PrepareRestore(restore, saved, codec))
        {
            step.Apply();
            step.ResolveReferences();
            Assert.That(LiveOrbs(), Is.EqualTo(1));
        }
        yield return new ExitPlayMode();

        static int LiveOrbs() => Object.FindObjectsByType<ArcaneOrbProjectile>(FindObjectsSortMode.None).Count(p => p.IsSpawned);

        static void SpawnOrb(EnemyProjectileAbility owner, string prefabName)
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Enemies/Runtime/Projectile/{prefabName}.prefab");
            var shot = Object.Instantiate(prefab).GetComponent<ArcaneOrbProjectile>();
            shot.BindOwner(owner);
            shot.Initialize(12, Vector2.right);
            shot.NetworkObject.Spawn();
        }
    }

    /// <summary>
    /// 실제 호스트에서 적과 인카운터 체크포인트를 함께 적용합니다. 롤백하면 이전 페어의 ID와 생성 결과가 일치하고,
    /// 재도전하면 이전 페어와 탄환이 사라져 같은 사건으로 새 개체를 생성할 수 있어야 합니다.
    /// </summary>
    /// <returns>자동 편성이 없는 EnemyTest 호스트가 준비될 때까지 기다리고 검증 후 재생 모드를 종료합니다.</returns>
    [UnityTest]
    public IEnumerator ActualHost_SlimePairIsTransientButSurvivesRollback() => RunEnemyTestHost(VerifySlimePairRollback);

    /// <summary>첫 생성 전의 저장 데이터와 복원 직전의 백업을 구분하고 두 참여자의 실제 복원 단계를 실행합니다.</summary>
    /// <param name="executor">슬라임과 전용 탄환을 관리하는 호스트 생성기입니다.</param>
    /// <param name="match">생성 요청과 저장 데이터에 공통으로 사용할 매치입니다.</param>
    private static void VerifySlimePairRollback(EnemySpawnExecutor executor, MatchId match)
    {
        var launcher = Object.FindAnyObjectByType<EncounterSceneBinding>();
        var participants = ((ICheckpointParticipantProvider)launcher).GetCheckpointParticipants().ToArray();
        var writer = participants.Single(p => p.Key == "world/enemies");
        var encounter = participants.Single(p => p.Key == "world/encounter");
        Assert.That(writer.RestoreOrder, Is.LessThan(encounter.RestoreOrder));
        var codec = new BinaryCheckpointPayloadCodec();
        var config = new MatchConfig(match, MatchMode.Story, new StageId("stage"), new DefinitionId("normal"),
            "test", 1, new[] { new PlayerLoadoutSnapshot(new PlayerId("local-player"), null) });
        var context = new CheckpointCaptureContext(config, 0, Guid.NewGuid());
        // EnemyTest의 연습 표적도 실제 플레이어처럼 롤백 후 분대 타깃으로 다시 찾을 수 있어야 합니다.
        foreach (var target in Object.FindObjectsByType<EnemyDamageTestTarget>(FindObjectsSortMode.None))
            CheckpointActorFactory.EnsureIdentity(target.gameObject);
        var before = writer.Capture(context, codec);
        var beforeEncounter = encounter.Capture(context, codec);
        Assert.That(before.Version, Is.EqualTo(7));

        // 실제 저장 참여자와 같은 파이프라인을 사용합니다. 테스트 씬에만 33% 분대와 두 자리를 확보할 반경을 설정합니다.
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var pipeline = (EncounterPipeline)typeof(EncounterSceneBinding).GetField("_pipeline", flags).GetValue(launcher);
        pipeline.BindFieldBossSquads(StageEncounterSettings.Load("Stage_1").FieldBossSquad33, null);
        Assert.That(pipeline.TryGetFieldBossPlan(33, out var plan, out var reason), Is.True, reason);
        var points = executor.SpawnPointList.GetRegisteredSpawnPoints();
        var point = points.Single(p => p.SpawnPointId == "EnemyTest-03_Movement");
        foreach (var other in points)
            if (other != point) other.enabled = false;
        var settings = new SerializedObject(point);
        settings.FindProperty("spawnRadius").floatValue = 2f;
        settings.ApplyModifiedPropertiesWithoutUndo();
        var region = Object.FindAnyObjectByType<TeamHJD.Game.Bootstrap.SceneComposition.RegionSceneBinding>().Source.Snapshot;
        var snapshot = BattlefieldSpatialSnapshot.CreateMatchSnapshot(new BattlefieldTopologyBuilder().Build(BattlefieldSpatialInput.Empty),
            match, 1, new BattlefieldGridBuilder().Build(region.Definition.Geometry, BattlefieldSpatialInput.Empty, BattlefieldDynamicSpatialInput.Empty));
        var eventId = Guid.NewGuid();
        long sequence = 0;
        FieldBossSpawnResult RequestPair(int expectedSpawnCount)
        {
            var request = new EncounterExecutionContext(match, ++sequence, snapshot.Revision, EncounterRequestSource.StageProgression,
                plan.PresetId.Value, requestGuid: Guid.NewGuid(), causeEventId: eventId, origin: plan.Origin);
            Assert.That(pipeline.SpawnEventPreset(snapshot, region, plan.PresetId.Value, plan.SetCount, request,
                out string message, out var summary, out var result), Is.True, message);
            Assert.That(summary.SpawnedCount, Is.EqualTo(expectedSpawnCount));
            Assert.That(result.ActorIds, Is.EquivalentTo(LivePair().Select(slime => slime.GetComponent<SceneEntityIdentity>().EntityId)));
            return result;
        }

        var original = RequestPair(2);
        var kingHealth = Object.FindAnyObjectByType<SlimeKingSpikeAbility>().GetComponent<EnemyHealth>();
        kingHealth.TakeDamage(10);
        int woundedHealth = kingHealth.CurrentHealth;
        Assert.That(woundedHealth, Is.LessThan(kingHealth.MaxHealth));
        var queen = Object.FindAnyObjectByType<SlimeQueenVolleyAbility>();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Enemies/Runtime/Projectile/SlimeQueenGel.prefab");
        var shot = Object.Instantiate(prefab).GetComponent<SlimeQueenGelProjectile>();
        shot.BindOwner(queen);
        shot.Initialize(1, Vector2.right);
        shot.NetworkObject.Spawn();
        // 같은 프레임에서 비교해 기존 일반 적의 이동이나 시간 변화가 섞이지 않게 합니다.
        Assert.That(writer.Capture(context, codec).CopyPayload(), Is.EqualTo(before.CopyPayload()));
        var data = new CheckpointData(Guid.NewGuid(), DateTimeOffset.UtcNow, config.MatchId, config.StageId,
            config.DifficultyProfileId, config.Mode, config.RandomSeed, config.ContentVersion, 0, 1, new[] { before, beforeEncounter });
        var restore = new CheckpointRestoreContext(context, data, CheckpointRestorePolicy.Default);
        using (var step = (ICheckpointReferenceRestoreStep)writer.PrepareRestore(restore, before, codec))
        using (var events = (ICheckpointReferenceRestoreStep)encounter.PrepareRestore(restore, beforeEncounter, codec))
        {
            // Core와 같은 순서로 모두 적용한 뒤 참조를 연결합니다. 각 참여자의 준비 단계는 현재 사건을 지우지 않습니다.
            Assert.That(RequestPair(0), Is.SameAs(original));
            step.Apply();
            events.Apply();
            step.ResolveReferences();
            events.ResolveReferences();
            Assert.That(LivePair().Length, Is.Zero);
            Assert.That(LiveShots(), Is.Zero);

            // 뒤쪽 참여자가 실패한 상황을 재현합니다. 역순으로 백업을 적용한 뒤 복구된 적과 사건 ID를 함께 검사합니다.
            events.Rollback();
            step.Rollback();
            step.ResolveRollbackReferences();
            events.ResolveRollbackReferences();
            Assert.That(RequestPair(0), Is.SameAs(original));
            var restored = LivePair();
            Assert.That(restored.Length, Is.EqualTo(2));
            Assert.That(LiveShots(), Is.EqualTo(1));
            Assert.That(restored[0].Partner, Is.EqualTo(restored[1].transform));
            Assert.That(restored[1].Partner, Is.EqualTo(restored[0].transform));

            var king = restored.Single(s => s.GetComponent<SlimeKingSpikeAbility>() != null);
            Assert.That(king.GetComponent<EnemyHealth>().CurrentHealth, Is.EqualTo(woundedHealth));

            // 퀸이 먼저 죽어 광폭화가 시작되어도 생존한 킹과 남은 퀸 탄환은 저장하지 않습니다.
            var health = restored.Single(s => s.GetComponent<SlimeQueenVolleyAbility>() != null).GetComponent<EnemyHealth>();
            health.TakeDamage(9999);
            Assert.That(health.IsDead, Is.True);
            Assert.That(king.IsEnraged, Is.True);
            Assert.That(LiveShots(), Is.EqualTo(1));
            Assert.That(writer.Capture(context, codec).CopyPayload(), Is.EqualTo(before.CopyPayload()));
        }
        // 복원 직전 필드 시각이 멈춰도 광폭화 종료를 기다리지 않고 이전 전투를 정리해야 합니다.
        using (var step = (ICheckpointReferenceRestoreStep)writer.PrepareRestore(restore, before, codec))
        using (var events = (ICheckpointReferenceRestoreStep)encounter.PrepareRestore(restore, beforeEncounter, codec))
        {
            step.Apply();
            events.Apply();
            step.ResolveReferences();
            events.ResolveReferences();
            Assert.That(LivePair().Length, Is.Zero);
            Assert.That(LiveShots(), Is.Zero);
        }
        var retryResult = RequestPair(2);
        Assert.That(retryResult.ActorIds.Intersect(original.ActorIds), Is.Empty);
        var retry = LivePair();
        Assert.That(retry.Length, Is.EqualTo(2));
        foreach (var slime in retry)
        {
            var health = slime.GetComponent<EnemyHealth>();
            Assert.That(health.CurrentHealth, Is.EqualTo(health.MaxHealth));
            Assert.That(slime.IsEnraged, Is.False);
        }

        static SlimeMidbossEnrage[] LivePair() =>
            Object.FindObjectsByType<SlimeMidbossEnrage>(FindObjectsSortMode.None).Where(s => s.IsSpawned).ToArray();
        static int LiveShots() =>
            Object.FindObjectsByType<SlimeQueenGelProjectile>(FindObjectsSortMode.None).Count(s => s.IsSpawned);
    }

    [UnityTest]
    public IEnumerator ActualHost_ExecutesOnceAndRejectsChangedPayloadAndIssuer()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Initial_Stage.unity", OpenSceneMode.Single);
        yield return new EnterPlayMode();
        var launcher = Object.FindAnyObjectByType<EncounterSceneBinding>();
        float deadline = Time.realtimeSinceStartup + 20;
        while (!launcher.RecentDiagnostics.Any(item => item.Kind == GameDiagnosticKind.RequestCompleted) &&
            Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(launcher.RecentDiagnostics.Any(item => item.Kind == GameDiagnosticKind.RequestCompleted), Is.True);
        var executor = Object.FindAnyObjectByType<EnemySpawnExecutor>();
        var issuer = new PlayerId("local-player");
        var context = new MatchRequestContext(launcher.BoundMatchId, Guid.NewGuid(), issuer);
        var request = new EncounterRequest(context, new DefinitionId("Normal"), 10, EncounterRequestSource.RuntimeUI);
        int before = executor.SpawnedEnemyCount;
        EncounterRequestResult result = launcher.Submit(request, issuer);
        Assert.That(result.Status, Is.EqualTo(EncounterRequestStatus.Spawned), result.Reason);
        Assert.That(result.SpawnedCount, Is.EqualTo(10));
        int after = executor.SpawnedEnemyCount;
        Assert.That(after - before, Is.EqualTo(10),
            $"before={before}, after={after}, bound={launcher.ActiveEnemyCount}, " +
            $"executors={Object.FindObjectsByType<EnemySpawnExecutor>(FindObjectsSortMode.None).Length}, " +
            $"spawnedIds={string.Join(",", Object.FindObjectsByType<EnemyNetworkController>(FindObjectsSortMode.None).Select(item => item.NetworkObjectId))}");
        var replay = launcher.Submit(request, issuer);
        Assert.That(replay.IsReplay, Is.True);
        Assert.That(executor.SpawnedEnemyCount, Is.EqualTo(after));
        Assert.That(launcher.Submit(new EncounterRequest(context, new DefinitionId("Normal"), 20,
            EncounterRequestSource.RuntimeUI), issuer).Status, Is.EqualTo(EncounterRequestStatus.RequestConflict));
        Assert.That(launcher.Submit(request, new PlayerId("forged")).Status, Is.EqualTo(EncounterRequestStatus.Unauthorized));
        Assert.That(executor.SpawnedEnemyCount, Is.EqualTo(after));
        launcher.UnbindMatch(context.MatchId);
        Assert.That(launcher.Submit(request, issuer).Status, Is.EqualTo(EncounterRequestStatus.MatchUnavailable));
        yield return new ExitPlayMode();
    }
}
