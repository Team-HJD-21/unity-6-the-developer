// [Stage1 자동 스폰 시야 통합 검증]
// 1. 에디터의 재생 시작 씬 지정을 잠시 해제해 Stage1을 실행하고, 진입 직후 기존 설정을 복원합니다.
// 2. Core가 연결한 원본 파이프라인에서 실제 필드 화면과 생성 좌표를 비교하고, 여유 거리를 늘려 지점 제외를 확인합니다.
// 3. 별도 테스트에서는 지정한 화면 경계로 후보 제외와 생성 직전 좌표 검사를 재현합니다.
// 4. 고정 편성과 이벤트의 독립성을 확인하고, 실패하더라도 기존 파이프라인과 난수를 복구합니다.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Enemies.Encounter;
using TeamHJD.Game.Presentation.Scene;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

/// <summary>실제 호스트에서 요청 종류에 따른 시야 조회와 NavMesh 보정 후의 생성 결과를 대조합니다.</summary>
public sealed class SpawnVisibilityIntegrationTests
{
    // 재생 모드 진입 중 스크립트가 다시 로드돼도 이전 시작 씬을 복원할 수 있도록 에디터 세션에 경로를 보관합니다.
    private const string PreviousStartSceneKey = "TeamHJD.SpawnVisibilityIntegrationTests.PreviousStartScene";

    /// <summary>재생 진입에 실패한 경우에도 시작 씬을 복원하고 실행 중인 테스트를 종료합니다.</summary>
    /// <returns>재생 중이면 편집 모드로 돌아올 때까지 기다립니다.</returns>
    [UnityTearDown]
    public IEnumerator StopScene()
    {
        RestoreStartScene();
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    /// <summary>테스트가 해제한 시작 씬만 다시 지정하고 경로를 지워 종료 시 중복 복원을 방지합니다.</summary>
    private static void RestoreStartScene()
    {
        string path = SessionState.GetString(PreviousStartSceneKey, string.Empty);
        if (string.IsNullOrEmpty(path)) return;
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(path);
        SessionState.EraseString(PreviousStartSceneKey);
    }

    /// <summary>Stage1에서 같은 매치의 자동 편성, 고정 편성, 이벤트를 실제 요청 경로로 실행합니다.</summary>
    /// <returns>호스트가 준비되는 동안 프레임을 진행하고 준비 기한을 넘기면 테스트를 실패시킵니다.</returns>
    [UnityTest]
    public IEnumerator Stage1Host_AppliesPlayerViewsOnlyToAutomaticSpawns() => RunStage1Host(VerifySpawnRequests);

    /// <summary>Core가 연결한 실제 호스트 화면으로 일반 자동 편성의 생성 위치와 시야 제외 사유를 검증합니다.</summary>
    /// <returns>매치의 첫 생산과 필드 카메라가 준비될 때까지 기다리는 실행 순서입니다.</returns>
    [UnityTest]
    public IEnumerator Stage1Host_UsesCorePlayerViewsForAutomaticSpawns() => RunStage1Host(VerifyCorePlayerViews);

    /// <summary>Stage1 호스트를 시작하고 첫 생산을 확인한 뒤 현재 매치에서 요청별 검증을 실행합니다.</summary>
    /// <param name="verify">매치 연결과 점유 정보가 준비되면 실행할 검증입니다.</param>
    /// <returns>플레이 모드에 진입한 뒤 최대 30초 동안 필드 준비를 기다립니다.</returns>
    private static IEnumerator RunStage1Host(Action<EncounterSceneBinding, RegionSceneBinding> verify)
    {
        if (!EditorApplication.isPlaying)
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity", OpenSceneMode.Single);
            // 다른 워크트리의 호스트와 충돌하지 않도록 테스트에만 빈 로컬 포트를 할당합니다.
            var transport = Object.FindAnyObjectByType<UnityTransport>();
            Assert.That(transport, Is.Not.Null);
            transport.SetConnectionData("127.0.0.1", 0, "127.0.0.1");
            // 별도 시작 씬이 지정되어 있으면 열린 Stage1 대신 메인 메뉴 등에서 호스트를 기다리게 됩니다.
            var startScene = EditorSceneManager.playModeStartScene;
            if (startScene != null)
            {
                SessionState.SetString(PreviousStartSceneKey, AssetDatabase.GetAssetPath(startScene));
                EditorSceneManager.playModeStartScene = null;
            }
        }
        yield return new EnterPlayMode();
        RestoreStartScene();
        float deadline = Time.realtimeSinceStartup + 30f;
        while (Time.realtimeSinceStartup < deadline)
        {
            var binding = Object.FindAnyObjectByType<EncounterSceneBinding>();
            var region = Object.FindAnyObjectByType<RegionSceneBinding>();
            if (binding != null && binding.CanRequestEncounter(out _) && binding.ExecutionTarget?.CanSpawn == true &&
                region?.Source?.Snapshot?.MatchId == binding.BoundMatchId &&
                binding.RecentDiagnostics.Any(item => item.SpawnDecision?.Actuals.Count > 0))
            {
                verify(binding, region);
                yield break;
            }

            // Stage1 직접 실행 시 시작 지점의 문으로 먼저 입장했다면 필드 시간을 재개해야 정규 생산이 시작됩니다.
            var player = Object.FindAnyObjectByType<StagePlayerVitalsView>()?.Player;
            if (player != null && player.GetComponent<PlayerMatchPresence>()?.Location == MatchPlayerLocation.Spaceship &&
                Object.FindAnyObjectByType<SpaceshipExit>() is SpaceshipExit exit)
            {
                var body = player.GetComponentsInChildren<Collider2D>().First(c => c.enabled);
                var travel = exit.ExitAsync(body);
                while (!travel.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
                Assert.That(travel.IsCompleted, Is.True, "테스트 기한 안에 우주선에서 필드로 복귀하지 못했습니다.");
                travel.GetAwaiter().GetResult();
            }
            yield return null;
        }
        Assert.Fail("30초 안에 Stage1 호스트의 첫 실제 생성과 필드 준비를 확인하지 못했습니다.");
    }

    /// <summary>호스트에 요청을 보내고 같은 프레임의 다른 생산과 구분해 해당 요청의 생성 수와 진단을 대조합니다.</summary>
    /// <param name="binding">현재 매치의 요청과 진단을 관리하는 연결부입니다.</param>
    /// <param name="request">검증할 편성 요청입니다.</param>
    /// <param name="issuer">생성 권한을 가진 호스트의 플레이어 ID입니다.</param>
    /// <returns>요청 ID가 일치하고 생성 수를 검증한 스폰 결정 기록입니다.</returns>
    private static SpawnDecisionSnapshot SubmitAndReadDecision(EncounterSceneBinding binding, EncounterRequest request, PlayerId issuer)
    {
        var result = binding.Submit(request, issuer);
        Assert.That(result.HasKnownExecutionCounts, Is.True, result.Reason);
        var decision = binding.RecentDiagnostics.SingleOrDefault(item =>
            item.ExecutionContext?.RequestGuid == result.RequestId && item.SpawnDecision != null)?.SpawnDecision;
        Assert.That(decision, Is.Not.Null, result.Reason);
        Assert.That(decision.Actuals.Count, Is.EqualTo(result.SpawnedCount));
        return decision;
    }

    /// <summary>파이프라인을 교체하지 않고 같은 프레임에 일반 요청 두 건을 제출해 실제 Core 시야가 적용되는지 확인합니다.</summary>
    /// <param name="binding">Core가 시야 조회 함수를 연결한 Stage1 호스트입니다.</param>
    /// <param name="region">현재 매치의 전장 정보를 소유한 씬의 점유 연결부입니다.</param>
    private static void VerifyCorePlayerViews(EncounterSceneBinding binding, RegionSceneBinding region)
    {
        var root = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
        Assert.That(root, Is.Not.Null);
        var match = region.Source.Snapshot.MatchId;
        var views = root.GetPlayerViewBounds(match);
        Assert.That(views, Is.Not.Empty, "필드 플레이어의 실제 화면이 없으면 시야 제한을 검증할 수 없습니다.");
        var issuer = (PlayerId)typeof(EncounterSceneBinding)
            .GetField("_authorityIssuer", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(binding);
        SpawnDecisionSnapshot SubmitAutomatic()
        {
            var context = new MatchRequestContext(match, Guid.NewGuid(), issuer);
            var request = EncounterRequest.Automatic(context, 10, EncounterRequestSource.MatchProduction);
            return SubmitAndReadDecision(binding, request, issuer);
        }

        var settings = binding.SelectionSettings;
        float margin = settings.visibilityMargin;
        var normal = SubmitAutomatic();
        Assert.That(normal.Actuals, Is.Not.Empty, "기본 여유 거리에서 실제 생성한 좌표가 필요합니다.");
        foreach (var actual in normal.Actuals)
            Assert.That(views.Any(view => actual.Position.X >= view.xMin - margin && actual.Position.X <= view.xMax + margin &&
                actual.Position.Y >= view.yMin - margin && actual.Position.Y <= view.yMax + margin), Is.False, actual.PointId);

        // 화면이 우연히 모든 지점에서 멀어도 연동 누락을 검출하도록 화면 중심부터 각 스폰 원 끝까지의 거리로 여유 거리를 정합니다.
        var points = binding.ExecutionTarget.SpawnPointList.GetRegisteredSpawnPoints().Where(point => point.CanSpawnEnemies).ToArray();
        Assert.That(points, Is.Not.Empty);
        try
        {
            settings.visibilityMargin = points.Max(point => Vector2.Distance(views[0].center, point.Position) + point.SpawnRadius);
            var blocked = SubmitAutomatic();
            Assert.That(blocked.Actuals, Is.Empty);
            Assert.That(blocked.Candidates.Where(candidate => candidate.Reason == "InsidePlayerView" && candidate.AssignedSets == 0)
                .Select(candidate => candidate.Id), Is.EquivalentTo(points.Select(point => point.SpawnPointId)));
        }
        finally
        {
            settings.visibilityMargin = margin;
        }
    }

    /// <summary>같은 프레임에 시야만 바꿔 요청하고 각 요청 GUID에 해당하는 진단과 실제 생성 수를 비교합니다.</summary>
    /// <param name="binding">현재 호스트에서 요청 검증과 생성 결과 기록을 담당하는 연결부입니다.</param>
    /// <param name="region">매치의 최신 점유 상태를 제공하는 Stage1 연결부입니다.</param>
    private static void VerifySpawnRequests(EncounterSceneBinding binding, RegionSceneBinding region)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var pipelineField = typeof(EncounterSceneBinding).GetField("_pipeline", flags);
        var issuer = (PlayerId)typeof(EncounterSceneBinding).GetField("_authorityIssuer", flags).GetValue(binding);
        var original = (EncounterPipeline)pipelineField.GetValue(binding);
        var executor = original.Executor;
        // 킹의 공격 난수는 유지하고, 생성 좌표를 검증할 때만 배치 스트림의 난수 공급자를 교체합니다.
        var placement = typeof(EnemySpawnExecutor).GetField("_placement", flags)?.GetValue(executor);
        Assert.That(placement, Is.Not.Null, "실행기의 생성 위치 난수 스트림을 찾을 수 없습니다.");
        var sourceField = placement.GetType().GetField("Source", flags);
        Assert.That(sourceField, Is.Not.Null, "배치 스트림에서 난수 공급자 필드를 찾을 수 없습니다.");
        var originalRandom = sourceField.GetValue(placement);
        var originalMargin = binding.SelectionSettings.visibilityMargin;
        var views = new List<Rect>();
        int reads = 0;
        var match = binding.BoundMatchId;
        var pipeline = new EncounterPipeline(match, executor, EnemySquadPresetCatalog.Load(),
            new EncounterBudgetSettings(), () => region.Source.Snapshot, requestedMatch =>
            {
                Assert.That(requestedMatch, Is.EqualTo(match));
                reads++;
                return views;
            }) { CapturedSpawnMargin = original.CapturedSpawnMargin };

        MatchRequestContext NewContext() => new MatchRequestContext(match, Guid.NewGuid(), issuer);
        EncounterRequest Automatic() => EncounterRequest.Automatic(NewContext(), 10, EncounterRequestSource.MatchProduction);
        SpawnDecisionSnapshot Submit(EncounterRequest request)
        {
            int before = reads;
            var decision = SubmitAndReadDecision(binding, request, issuer);
            Assert.That(reads - before, Is.EqualTo(request.UsesAutomaticComposition ? 1 : 0));
            return decision;
        }

        try
        {
            // 테스트가 한 프레임 안에서만 파이프라인을 교체하므로 정규 생산 예약과 다른 요청에는 영향을 주지 않습니다.
            pipelineField.SetValue(binding, pipeline);
            const float margin = .25f;
            binding.SelectionSettings.visibilityMargin = margin;
            var baseline = Submit(Automatic());
            Assert.That(baseline.Actuals, Is.Not.Empty, "화면 목록이 비어 있으면 일반 스폰이 유지돼야 합니다.");
            var points = executor.SpawnPointList.GetRegisteredSpawnPoints().Where(p => p.CanSpawnEnemies).ToArray();
            var selected = points.Single(p => p.SpawnPointId == baseline.Actuals[0].PointId);

            // 실제 생성 지점 안에 폭 0.5인 틈을 둡니다. 기준선을 정수에 맞춰 Rect의 폭을 계산해도 틈이 정확히 유지됩니다.
            float split = Mathf.Round(selected.Position.x);
            const float extent = 500f;
            const float halfGap = .25f;
            Assert.That(Mathf.Abs(split - selected.Position.x), Is.LessThan(selected.SpawnRadius));
            views.Add(Rect.MinMaxRect(-extent, -extent, split - halfGap, extent));
            views.Add(Rect.MinMaxRect(split + halfGap, -extent, extent, extent));

            // 여유 거리 0과 0.24에서는 각각 폭 0.5와 0.02가 남습니다. 실제 추첨 성공 여부와 별개로
            // 해당 지점이 Planner의 분배 후보까지 도달했는지 확인합니다.
            foreach (float openMargin in new[] { 0f, .24f })
            {
                binding.SelectionSettings.visibilityMargin = openMargin;
                var open = Submit(Automatic());
                var candidate = open.Candidates.Single(c => c.Id == selected.SpawnPointId);
                Assert.That(candidate.HasDistributionMetrics, Is.True,
                    $"여유 거리 {openMargin}에서 후보가 제외됐습니다. 지점 {candidate.Id}, 사유 {candidate.Reason}");
            }

            // 같은 두 화면을 양쪽에서 0.25씩 확장하면 경계가 맞닿아 예산 배분 전에 모든 지점이 제외됩니다.
            binding.SelectionSettings.visibilityMargin = margin;
            var covered = Submit(Automatic());
            Assert.That(covered.Plans, Is.Empty);
            Assert.That(covered.Actuals, Is.Empty);
            Assert.That(covered.Candidates.Count(c => c.Reason == "InsidePlayerView" && c.AssignedSets == 0),
                Is.EqualTo(points.Length));

            var preset = new DefinitionId("Normal");
            var fixedRequest = new EncounterRequest(NewContext(), preset, 10, EncounterRequestSource.DebugWindow);
            Assert.That(Submit(fixedRequest).Actuals, Is.Not.Empty);
            var origin = EncounterSpawnOrigin.AtPoint(new DefinitionId(selected.SpawnPointId));
            Assert.That(Submit(EncounterRequest.ForEvent(NewContext(), preset, 1, origin, Guid.NewGuid())).Actuals, Is.Not.Empty);

            // 각 원의 위아래에는 빈 공간을 남기고, 좌우로만 뽑히는 좌표와 NavMesh 보정 폭 0.5를 가립니다.
            // 지점은 계획되지만 실행기까지 시야가 전달되어야 실제 생성이 0이 됩니다.
            sourceField.SetValue(placement, new SpawnVisibilityPolicyTests.AlternatingOffsetRandom());
            views.Clear();
            foreach (var point in points)
                views.Add(new Rect(point.Position.x - point.SpawnRadius, point.Position.y - .5f, 2f * point.SpawnRadius, 1f));
            var blocked = Submit(Automatic());
            Assert.That(blocked.Plans.Any(plan => plan.ExecutionReason?.Contains("InsidePlayerView") == true), Is.True);
            Assert.That(blocked.Actuals, Is.Empty);

            // 오른쪽만 가리면 왼쪽에 생성할 수 있어야 합니다. 검사 코드와 독립적으로 실제 XY를 대조합니다.
            views.Clear();
            foreach (var point in points)
                views.Add(new Rect(point.Position.x, point.Position.y - point.SpawnRadius,
                    point.SpawnRadius, 2f * point.SpawnRadius));
            var partial = Submit(Automatic());
            Assert.That(partial.Actuals, Is.Not.Empty);
            foreach (var actual in partial.Actuals)
                Assert.That(views.Any(view => actual.Position.X >= view.xMin - margin && actual.Position.X <= view.xMax + margin &&
                    actual.Position.Y >= view.yMin - margin && actual.Position.Y <= view.yMax + margin), Is.False, actual.PointId);
        }
        finally
        {
            sourceField.SetValue(placement, originalRandom);
            binding.SelectionSettings.visibilityMargin = originalMargin;
            pipelineField.SetValue(binding, original);
        }
    }
}
