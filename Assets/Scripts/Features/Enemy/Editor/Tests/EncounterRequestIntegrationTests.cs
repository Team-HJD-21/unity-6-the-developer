// EnemyTest에서는 안전장치 복귀와 롤백을, Initial_Stage에서는 정식 요청·재전송·변조 요청과 생성 수를 대조합니다.
// 1인 Host 검증이며 원격 Client 전송을 대신하지 않습니다.
using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Infrastructure;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;
/// <summary>
/// 공통 Encounter 요청의 검증과 실행 결과 전달을 검사한다.
/// </summary>
public sealed class EncounterRequestIntegrationTests
{
    [UnityTearDown]
    public IEnumerator StopScene()
    {
        if (Application.isPlaying) yield return new ExitPlayMode();
    }
    /// <summary>
    /// EnemyTest 호스트에서 전용 편성과 실제 네트워크 탄환을 생성합니다. 재도전에는 주문과 탄환이 남지 않고
    /// 복원에 실패한 경우에만 시전 중인 마력 폭풍과 이미 발사한 탄환이 돌아오는지 확인합니다.
    /// </summary>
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
    /// 실제 Host에서 안전장치 저장 전후의 적 데이터를 비교합니다. 재도전에는 슬라임과 탄환이 남지 않아야 하며,
    /// 다른 참여자의 복원 실패로 롤백하면 이전 페어와 탄환이 한 번씩만 돌아와야 합니다.
    /// </summary>
    [UnityTest]
    public IEnumerator ActualHost_SlimePairIsTransientButSurvivesRollback()
    {
        // 자동 편성이 꺼진 씬에서 페어 생성 전후의 적 자료만 비교합니다.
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
        var pair = new SpawnInstruction("MidbossSlimePair", point.SpawnPointId,
            new[] { new EnemySpawnEntry("SlimeKing", 1), new EnemySpawnEntry("SlimeQueen", 1) });
        Assert.That(executor.Execute(pair), Is.EqualTo(2));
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
            config.DifficultyProfileId, config.Mode, config.RandomSeed, config.ContentVersion, 0, 1, new[] { before });
        var restore = new CheckpointRestoreContext(context, data, CheckpointRestorePolicy.Default);
        var enraged = typeof(SlimeMidbossEnrage).GetProperty("IsEnraged", BindingFlags.Instance | BindingFlags.NonPublic);
        using (var step = (ICheckpointReferenceRestoreStep)writer.PrepareRestore(restore, before, codec))
        {
            step.Apply();
            step.ResolveReferences();
            Assert.That(LivePair().Length, Is.Zero);
            Assert.That(LiveShots(), Is.Zero);

            step.Rollback();
            step.ResolveRollbackReferences();
            var restored = LivePair();
            Assert.That(restored.Length, Is.EqualTo(2));
            Assert.That(LiveShots(), Is.EqualTo(1));
            var partner = typeof(SlimeMidbossEnrage).GetProperty("Partner",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(partner.GetValue(restored[0]), Is.EqualTo(restored[1].transform));
            Assert.That(partner.GetValue(restored[1]), Is.EqualTo(restored[0].transform));

            var king = restored.Single(s => s.GetComponent<SlimeKingSpikeAbility>() != null);
            Assert.That(king.GetComponent<EnemyHealth>().CurrentHealth, Is.EqualTo(woundedHealth));

            // 퀸이 먼저 죽어 광폭화가 시작되어도 생존한 킹과 남은 퀸 탄환은 저장하지 않습니다.
            var health = restored.Single(s => s.GetComponent<SlimeQueenVolleyAbility>() != null).GetComponent<EnemyHealth>();
            health.TakeDamage(9999);
            Assert.That(health.IsDead, Is.True);
            Assert.That(enraged.GetValue(king), Is.True);
            Assert.That(LiveShots(), Is.EqualTo(1));
            Assert.That(writer.Capture(context, codec).CopyPayload(), Is.EqualTo(before.CopyPayload()));
        }
        // 복원 직전 필드 시각이 멈춰도 광폭화 종료를 기다리지 않고 이전 전투를 정리해야 합니다.
        using (var step = (ICheckpointReferenceRestoreStep)writer.PrepareRestore(restore, before, codec))
        {
            step.Apply();
            step.ResolveReferences();
            Assert.That(LivePair().Length, Is.Zero);
            Assert.That(LiveShots(), Is.Zero);
        }
        Assert.That(executor.Execute(pair), Is.EqualTo(2));
        var retry = LivePair();
        Assert.That(retry.Length, Is.EqualTo(2));
        foreach (var slime in retry)
        {
            var health = slime.GetComponent<EnemyHealth>();
            Assert.That(health.CurrentHealth, Is.EqualTo(health.MaxHealth));
            Assert.That(enraged.GetValue(slime), Is.False);
        }
        yield return new ExitPlayMode();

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
