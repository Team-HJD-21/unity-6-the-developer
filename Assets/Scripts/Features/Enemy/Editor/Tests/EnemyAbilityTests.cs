// Unity Test Runner가 능력과 프리팹은 프리뷰 씬에서, 실제 이동과 회복 대상의 상태 전환은 재생 모드에서 검사합니다.
using NUnit.Framework;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.Presentation.Scene;
using TeamHJD.Game.FieldTurrets.Contracts;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

/// <summary>
/// 공통 능력의 발동 조건, 쿨타임, 근접 피해, 범위 효과 대상 판정과 기준 프리팹 설정을 검사합니다.
/// </summary>
public sealed class EnemyAbilityTests
{
    private static readonly System.Type StrikeLayout =
        typeof(BossSkillNetworkView).Assembly.GetType("GroundStrikeLayout", true);
    private Scene _scene;

    [SetUp]
    public void SetUp()
    {
        _scene = EditorSceneManager.NewPreviewScene();
    }

    [TearDown]
    public void TearDown()
    {
        EditorSceneManager.ClosePreviewScene(_scene);
    }

    [Test]
    public void AreaSlow_ClearBeforeFinishStep_ReleasesPreviousAndNewPlayersOnce()
    {
        var owner = Create("Owner").AddComponent<EnemyAbilityTestProbe>();
        var type = typeof(EnemyAbility).Assembly.GetType("AreaSlowTracker", true);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var tracker = System.Activator.CreateInstance(type, flags, null, new object[] { owner, 42, null }, null);
        void Call(string name, params object[] args) => type.GetMethod(name, flags).Invoke(tracker, args);

        SlimeAreaSlowProbe AddPlayer(float x)
        {
            var player = Create("Player");
            player.layer = LayerMask.NameToLayer("PlayerHurtbox");
            player.transform.position = Vector3.right * x;
            player.AddComponent<CircleCollider2D>().isTrigger = true;
            var target = player.AddComponent<TargetableComponent>();
            target.SetTargetType(TargetType.Player);
            target.SetHealth(100, 100);
            return player.AddComponent<SlimeAreaSlowProbe>();
        }

        var previous = AddPlayer(0f);
        var staying = AddPlayer(2f);
        var entering = AddPlayer(4f);
        Physics2D.SyncTransforms();
        Call("Collect", Vector2.right, 1.5f, 0.8f);
        Call("FinishStep");
        Call("Collect", Vector2.right * 3f, 1.5f, 0.8f);
        Call("Clear");
        Call("Clear");

        foreach (var player in new[] { previous, staying, entering })
        {
            Assert.That(player.AreaSets, Is.EqualTo(1));
            Assert.That(player.AreaClears, Is.EqualTo(1));
        }
    }

    [Test]
    public void TargetlessAbility_UsesWithoutTargetOrDamageInput()
    {
        var ability = Create("Ability").AddComponent<EnemyAbilityTestProbe>();

        Assert.That(ability.CheckCondition(), Is.True);
        Assert.That(ability.TryUse(), Is.True);
        Assert.That(ability.Activations, Is.EqualTo(1));
        Assert.That(ability.CheckCondition(), Is.True, "쿨타임 중에도 발동 조건 자체는 유지된다.");
        Assert.That(ability.TryUse(), Is.False);
        Assert.That(ability.Activations, Is.EqualTo(1));
    }

    [Test]
    public void FailedActivation_DoesNotConsumeCooldown()
    {
        var ability = Create("Ability").AddComponent<EnemyAbilityTestProbe>();
        ability.Succeeds = false;
        Assert.That(ability.TryUse(), Is.False);
        Assert.That(ability.CheckCondition(), Is.True);

        ability.Succeeds = true;
        Assert.That(ability.TryUse(), Is.True);
        Assert.That(ability.TryUse(), Is.False);
    }

    [Test]
    public void UseCondition_IsIndependentOfCooldown()
    {
        var ability = Create("Ability").AddComponent<EnemyAbilityTestProbe>();
        Assert.That(ability.TryUse(), Is.True);
        ability.Condition = false;

        Assert.That(ability.CheckCondition(), Is.False);
        Assert.That(ability.TryUse(), Is.False);
        Assert.That(ability.Activations, Is.EqualTo(1));
    }

    [Test]
    public void DisabledAbilityOrUnmetCondition_DoesNotActivate()
    {
        var ability = Create("Ability").AddComponent<EnemyAbilityTestProbe>();
        ability.Condition = false;
        Assert.That(ability.TryUse(), Is.False);

        ability.Condition = true;
        ability.enabled = false;
        Assert.That(ability.TryUse(), Is.False);
        Assert.That(ability.Activations, Is.Zero);
    }

    /// <summary>동일한 플레이어를 연속 공격할 때 무적으로 막힌 적도 발동에 성공하고 자신의 쿨타임을 사용합니다.</summary>
    [Test]
    public void CloseRangeAbility_InvulnerablePlayerConsumesAttackWithoutDamageOrProtectionExtension()
    {
        GameObject target = Create("Player");
        target.AddComponent<BoxCollider2D>();
        var player = target.AddComponent<PlayerInfo>();
        player.curHp = player.maxHp = 100;
        var targetable = target.AddComponent<TargetableComponent>();
        targetable.SetTargetType(TargetType.Player);
        targetable.SetHealth(100, 100);
        var first = CreateMeleeAttacker(target);
        var second = CreateMeleeAttacker(target);
        Physics2D.SyncTransforms();

        Assert.That(first.TryUse(), Is.True);
        Assert.That(player.CurrentHealth, Is.EqualTo(95));
        Assert.That(player.IsHitInvulnerable, Is.True);
        var protectionEnd = typeof(PlayerInfo).GetField("_hitProtectedUntil", BindingFlags.Instance | BindingFlags.NonPublic);
        var originalEnd = protectionEnd.GetValue(player);

        Assert.That(second.TryUse(), Is.True, "발동 성공을 반환해야 컨트롤러가 공격 모션을 재생합니다.");
        Assert.That(player.CurrentHealth, Is.EqualTo(95));
        Assert.That(protectionEnd.GetValue(player), Is.EqualTo(originalEnd));
        Assert.That(second.TryUse(), Is.False);

        // 무적이 먼저 끝나도 이미 사용한 공격의 쿨타임은 유지하고 다음 공격부터 피해를 적용합니다.
        protectionEnd.SetValue(player, -1d);
        Assert.That(player.IsHitInvulnerable, Is.False);
        Assert.That(second.TryUse(), Is.False);
        typeof(EnemyAbility).GetMethod("ResetCooldown", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(second, null);
        Assert.That(second.TryUse(), Is.True);
        Assert.That(player.CurrentHealth, Is.EqualTo(90));
    }

    /// <summary>피해 수신자가 없는 플레이어는 무적과 구분하며 수신자가 연결되면 바로 다시 공격합니다.</summary>
    [Test]
    public void CloseRangeAbility_MissingReceiverDoesNotConsumeCooldown()
    {
        GameObject target = Create("Player");
        target.AddComponent<BoxCollider2D>();
        var targetable = target.AddComponent<TargetableComponent>();
        targetable.SetTargetType(TargetType.Player);
        targetable.SetHealth(100, 100);
        var ability = CreateMeleeAttacker(target);
        Physics2D.SyncTransforms();

        Assert.That(ability.TryUse(), Is.False);
        var receiver = target.AddComponent<EnemyAbilityDamageReceiver>();
        Assert.That(ability.TryUse(), Is.True);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(95));
    }

    /// <summary>근접 공격의 발동 결과만 비교하도록 기본 사거리 안에 적을 배치하고 목표를 연결합니다.</summary>
    /// <param name="target">시험할 타깃과 몸체가 있는 오브젝트입니다.</param>
    /// <returns>프리뷰 씬에서 초기화한 일반 근접 능력입니다.</returns>
    private EnemyCloseRangeAbility CreateMeleeAttacker(GameObject target)
    {
        GameObject enemy = Create("Melee");
        enemy.transform.position = target.transform.position + Vector3.right * 1.2f;
        enemy.AddComponent<BoxCollider2D>();
        var targeting = enemy.AddComponent<EnemyTargeting>();
        var ability = enemy.AddComponent<EnemyCloseRangeAbility>();
        typeof(EnemyCloseRangeAbility).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(ability, null);
        targeting.SetTarget(target.transform);
        return ability;
    }

    /// <summary>직전 성공 후보를 우선하되 같은 프레임에서 위치와 충돌 상태가 바뀌면 다른 후보도 검사하는지 확인합니다.</summary>
    [Test]
    public void RangeCheck_RetriesEarlierAndLaterCollidersWithoutReordering()
    {
        var target = Create("Target");
        var left = target.AddComponent<BoxCollider2D>();
        var middle = target.AddComponent<BoxCollider2D>();
        var right = target.AddComponent<BoxCollider2D>();
        var ability = CreateMeleeAttacker(target);
        var candidates = new Collider2D[] { left, null, middle, right };
        var index = typeof(EnemyAbility).GetField("_lastInRangeIndex", BindingFlags.Instance | BindingFlags.NonPublic);
        left.enabled = false;
        right.isTrigger = true;
        Physics2D.SyncTransforms();
        Assert.That(ability.IsInRange(candidates), Is.True);
        Assert.That(index.GetValue(ability), Is.EqualTo(2));

        // 앞쪽 후보가 새로 유효해져도 직전 성공 위치를 먼저 방문하는지 확인합니다.
        left.enabled = true;
        Assert.That(ability.IsInRange(candidates), Is.True);
        Assert.That(index.GetValue(ability), Is.EqualTo(2));
        middle.offset = Vector2.left * 10f;
        Physics2D.SyncTransforms();
        Assert.That(ability.IsInRange(candidates), Is.True);
        Assert.That(index.GetValue(ability), Is.EqualTo(0));
        left.isTrigger = true;
        right.isTrigger = false;
        Assert.That(ability.IsInRange(candidates), Is.True);
        Assert.That(index.GetValue(ability), Is.EqualTo(3));
        CollectionAssert.AreEqual(new Collider2D[] { left, null, middle, right }, candidates);
        right.enabled = false;
        Assert.That(ability.IsInRange(candidates), Is.False);
    }

    /// <summary>회복 버섯처럼 배열 내용을 교체하거나 더 짧은 타깃 목록을 전달해도 이전 적의 참조로 성공하지 않는지 검사합니다.</summary>
    [Test]
    public void RangeCheck_UsesCurrentArrayAfterTargetReplacementAndDestruction()
    {
        var target = Create("Target");
        var near = target.AddComponent<BoxCollider2D>();
        var far = Create("Other").AddComponent<BoxCollider2D>();
        far.transform.position = Vector3.left * 10f;
        var ability = CreateMeleeAttacker(target);
        var candidates = new Collider2D[] { null, far, near };
        Physics2D.SyncTransforms();
        Assert.That(ability.IsInRange(candidates), Is.True);
        candidates[2] = far;
        Assert.That(ability.IsInRange(candidates), Is.False);
        Assert.That(ability.IsInRange(new Collider2D[] { far }), Is.False);
        Assert.That(ability.IsInRange(new Collider2D[] { near }), Is.True);
        candidates[0] = near;
        Object.DestroyImmediate(near);
        Assert.That(ability.IsInRange(candidates), Is.False);
        Assert.That(ability.IsInRange(null), Is.False);
        Assert.That(ability.IsInRange(System.Array.Empty<Collider2D>()), Is.False);
    }

    [Test]
    public void CloseRangeAbility_ChecksColliderSurfaceDistanceAndAppliesDamageOnce()
    {
        GameObject enemy = Create("Enemy");
        enemy.AddComponent<BoxCollider2D>();
        var targeting = enemy.AddComponent<EnemyTargeting>();
        var ability = enemy.AddComponent<EnemyCloseRangeAbility>();
        typeof(EnemyCloseRangeAbility).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(ability, null);

        GameObject target = Create("Target");
        target.AddComponent<BoxCollider2D>();
        var receiver = target.AddComponent<EnemyAbilityDamageReceiver>();
        var targetable = target.AddComponent<TargetableComponent>();
        targetable.SetTargetType(TargetType.Turret);
        targetable.SetHealth(100, 100);
        targeting.SetTarget(target.transform);

        target.transform.position = new Vector3(3f, 0f, 0f);
        Physics2D.SyncTransforms();
        Assert.That(ability.CheckCondition(), Is.False);
        Assert.That(ability.TryUse(), Is.False);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(100));

        target.transform.position = new Vector3(1.2f, 0f, 0f);
        Physics2D.SyncTransforms();
        Assert.That(ability.CheckCondition(), Is.True);
        Assert.That(ability.TryUse(), Is.True);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(95));
        Assert.That(ability.CheckCondition(), Is.True);
        Assert.That(ability.TryUse(), Is.False);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(95));

        targeting.SetTarget(null);
        Assert.That(ability.CheckCondition(), Is.False);
    }

    [TestCase(-1f, false)]
    [TestCase(1f, false)]
    [TestCase(-1f, true)]
    [TestCase(1f, true)]
    public void SlimeKingBodySpikes_CheckSurfaceDistanceAtImpact(float side, bool dodge)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Prefabs/Enemies/Runtime/Boss/SlimeKing.prefab");
        var king = (GameObject)PrefabUtility.InstantiatePrefab(prefab, _scene);
        var ability = king.GetComponent<SlimeKingSpikeAbility>();
        typeof(BossCloseRangeAbility).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(ability, null);
        var body = king.transform.Find("HitBox").GetComponent<Collider2D>();
        GameObject player = Create("Player");
        player.layer = LayerMask.NameToLayer("PlayerHurtbox");
        player.AddComponent<CircleCollider2D>().radius = 0.25f;
        var trigger = player.AddComponent<CircleCollider2D>();
        trigger.radius = 0.25f;
        trigger.isTrigger = true;
        var receiver = player.AddComponent<EnemyAbilityDamageReceiver>();
        var targetable = player.AddComponent<TargetableComponent>();
        targetable.SetTargetType(TargetType.Player);
        targetable.SetHealth(100, 100);
        king.GetComponent<EnemyTargeting>().SetTarget(player.transform);

        Physics2D.SyncTransforms();
        Vector3 direction = Vector3.right * side;
        player.transform.position = body.bounds.center + direction * (body.bounds.extents.x + 0.25f + 0.5f);
        Physics2D.SyncTransforms();
        Assert.That(ability.TryUse(), Is.True);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(100));

        if (dodge)
        {
            player.transform.position += direction * 0.1f;
            Physics2D.SyncTransforms();
        }
        ability.OnBossMeleeHit();
        ability.OnBossMeleeHit();
        Assert.That(receiver.CurrentHealth, Is.EqualTo(dodge ? 100 : 76));
    }

    /// <summary>
    /// 기본 근접 적과 슬라임 프리팹을 불러와 컨트롤러의 능력 참조와 슬라임이 별도로 지정한 공격 설정이 유지되는지 검사합니다.
    /// </summary>
    /// <param name="path">검사할 프리팹의 프로젝트 기준 경로입니다.</param>
    /// <param name="expectedActivationRange">근접 공격이 발동하는 거리입니다. 단위는 월드 유닛입니다.</param>
    /// <param name="expectedCooldownSeconds">공격을 다시 사용할 수 있을 때까지의 시간(초)입니다.</param>
    /// <param name="expectedAttackDamage">공격 한 번의 기본 피해량입니다.</param>
    [TestCase("Assets/Prefabs/Enemies/Base/MeleeEnemy.prefab", 0.4f, 1f, 5)]
    [TestCase("Assets/Prefabs/Enemies/Runtime/Melee/Slime.prefab", 0.35f, 1.1f, 10)]
    public void PrefabMigration_PreservesReferencesAndAttackSettings(
        string path, float expectedActivationRange, float expectedCooldownSeconds, int expectedAttackDamage)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        Assert.That(prefab, Is.Not.Null, $"{path} 프리팹을 불러올 수 없습니다.");
        foreach (Component component in prefab.GetComponents<Component>())
            Assert.That(component, Is.Not.Null, $"{path} 프리팹에 누락된 스크립트가 있습니다.");

        var ability = prefab.GetComponent<EnemyCloseRangeAbility>();
        var controller = prefab.GetComponent<MovingEnemyController>();
        Assert.That(ability, Is.Not.Null);
        Assert.That(controller, Is.Not.Null);
        Assert.That(new SerializedObject(controller).FindProperty("enemyAbility").objectReferenceValue,
            Is.EqualTo(ability));

        var settings = new SerializedObject(ability);
        Assert.That(settings.FindProperty("activationRange").floatValue, Is.EqualTo(expectedActivationRange).Within(0.0001f));
        Assert.That(settings.FindProperty("cooldown").floatValue, Is.EqualTo(expectedCooldownSeconds));
        Assert.That(settings.FindProperty("attackDamage").intValue, Is.EqualTo(expectedAttackDamage));
    }

    /// <summary>탐색은 상체와 발을 모두 수집하고, 지면 피해는 상체를 제외하면서 시설 레이어를 유지하는지 검사합니다.</summary>
    [Test]
    public void AreaFilters_SeparatePlayerDetectionFromGroundHits()
    {
        var rules = typeof(EnemyAbility).Assembly.GetType("EnemyAreaTargetRules", true);
        ContactFilter2D ReadFilter(string name) =>
            (ContactFilter2D)rules.GetField(name, BindingFlags.Static | BindingFlags.NonPublic).GetValue(null);

        var detection = ReadFilter("PlayerDetectionFilter");
        var feet = ReadFilter("PlayerFeetFilter");
        var explosion = ReadFilter("ExplosionFilter");
        int feetMask = LayerMask.GetMask("PlayerFeetBox");
        int hurtboxMask = LayerMask.GetMask("PlayerHurtbox");

        Assert.That(detection.useLayerMask && detection.useTriggers, Is.True);
        Assert.That(detection.layerMask.value, Is.EqualTo(feetMask | hurtboxMask));
        Assert.That(feet.useLayerMask, Is.True);
        Assert.That(feet.useTriggers, Is.False);
        Assert.That(feet.layerMask.value, Is.EqualTo(feetMask));
        Assert.That(explosion.useLayerMask && explosion.useTriggers, Is.True);
        Assert.That(explosion.layerMask.value, Is.EqualTo(Physics2D.AllLayers & ~hurtboxMask));
    }

    [TestCase(1f, "PlayerFeetBox", false, true)]
    [TestCase(1.01f, "PlayerFeetBox", false, false)]
    [TestCase(0f, "PlayerFeetBox", true, false)]
    [TestCase(0f, "PlayerHurtbox", false, false)]
    public void GroundArea_RequiresSolidFeetAndPivotInsideRadius(float distance, string layer, bool trigger, bool expected)
    {
        var player = Create("Player");
        player.layer = LayerMask.NameToLayer(layer);
        player.transform.position = Vector3.right * distance;
        var hit = player.AddComponent<BoxCollider2D>();
        hit.isTrigger = trigger;
        var target = player.AddComponent<TargetableComponent>();
        target.SetTargetType(TargetType.Player);

        var rules = typeof(EnemyAbility).Assembly.GetType("EnemyAreaTargetRules", true);
        var isHit = rules.GetMethod("IsHitByGroundCircle", BindingFlags.Static | BindingFlags.NonPublic);
        Assert.That(isHit.Invoke(null, new object[] { target, hit, Vector2.zero, 1f }), Is.EqualTo(expected));
    }

    [TestCase(4)]
    [TestCase(5)]
    [TestCase(6)]
    [TestCase(7)]
    public void RangedCheckpoint_ReadsOnlyFieldsPresentInSavedVersion(int version)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(true);  // 애니메이션 이벤트 사용
        writer.Write(true);  // 공격 실행 중
        writer.Write(true);  // 발사 대기 중
        writer.Write(1f);
        writer.Write(0f);
        writer.Write(false);
        writer.Write(false);
        if (version >= 6)
        {
            writer.Write(2);
            writer.Write(false);
        }
        if (version >= 7)
        {
            writer.Write(true);
            writer.Write((byte)2); // 후속탄 준비 단계
            writer.Write(3f);
            writer.Write(4f);
            writer.Write(0f);
            writer.Write(1f);
            writer.Write(0f);
            writer.Write(.25d);
        }
        // 바로 뒤의 저장 항목까지 읽거나 현재 항목을 덜 읽으면 표식이 달라진다.
        writer.Write(0x12345678);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var type = typeof(EnemyProjectileAbility).GetNestedType("AttackState", BindingFlags.NonPublic);
        var state = type.GetMethod("Read").Invoke(null, new object[] { reader, version });
        Assert.That(type.GetField("CompletedSingleShots").GetValue(state), Is.EqualTo(version >= 6 ? 2 : 0));
        Assert.That(type.GetField("Volley").GetValue(state) != null, Is.EqualTo(version >= 7));
        Assert.That(reader.ReadInt32(), Is.EqualTo(0x12345678));
    }

    [TestCase(4, false)]
    [TestCase(5, true)]
    [TestCase(7, false)]
    public void ProjectileCheckpoint_DefaultsToNormalEffectsBeforeVersionFive(int version, bool suppress)
    {
        var projectile = Create("Projectile");
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        CheckpointTransformState.Capture(projectile.transform).Write(writer);
        CheckpointRigidbody2DState.Capture(projectile.AddComponent<Rigidbody2D>()).Write(writer);
        writer.Write(10);
        writer.Write(1f);
        writer.Write(0f);
        writer.Write(.5d);
        if (version >= 5)
            writer.Write(suppress);
        writer.Write(0x12345678);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var type = typeof(EnemyDamageProjectile).GetNestedType("State", BindingFlags.NonPublic);
        var state = type.GetMethod("Read").Invoke(null, new object[] { reader, version >= 5 });
        Assert.That(type.GetField("SuppressesSecondaryEffects").GetValue(state), Is.EqualTo(suppress));
        Assert.That(reader.ReadInt32(), Is.EqualTo(0x12345678));
    }

    /// <summary>v7의 일반 적과 분대 한 개를 다시 쓸 때 슬라임 필드나 주문 플래그가 끼어들지 않는지 검사합니다.</summary>
    [Test]
    public void EnemyCheckpoint_RoundTripsVersionSevenWithoutBossFields()
    {
        const int version = 7;
        var actor = Create("SavedEnemy");
        var codec = new TeamHJD.Game.Infrastructure.BinaryCheckpointPayloadCodec();
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write(1); // 타깃이 없는 분대 하나를 구성합니다.
        codec.WriteText(writer, string.Empty);
        writer.Write(1); // 적 수
        codec.WriteText(writer, "saved-enemy");
        codec.WriteText(writer, "Slime");
        codec.WriteText(writer, "spawn");
        writer.Write(0);
        CheckpointTransformState.Capture(actor.transform).Write(writer);
        CheckpointRigidbody2DState.Capture(actor.AddComponent<Rigidbody2D>()).Write(writer);
        writer.Write(100);
        writer.Write(90);
        writer.Write(true);
        writer.Write(0d);
        writer.Write(false); // 자폭
        writer.Write(false); // 이동 상태
        CheckpointAnimatorState.Capture(null).Write(writer);
        writer.Write(false); // 원거리 공격 상태
        writer.Write(false); // 제거 대기
        writer.Write(0); // 투사체 수
        writer.Write((int)EnemyTargetRule.PlayerOrTurret);
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Static;
        var type = typeof(EnemySpawnExecutor);
        var world = type.GetMethod("ReadWorld", flags).Invoke(null, new object[] { reader, codec, version });
        Assert.That(stream.Position, Is.EqualTo(stream.Length));

        using var restored = new MemoryStream();
        using var output = new BinaryWriter(restored);
        type.GetMethod("WriteWorld", flags).Invoke(null, new object[] { output, world, codec });
        Assert.That(restored.ToArray(), Is.EqualTo(stream.ToArray()));
    }

    [TestCase("SlimeKing", .54f)]
    [TestCase("SlimeQueen", .48f)]
    public void SlimeWalk_SlowsOnlyTheMoveStateAndKeepsOriginalPoses(string name, float duration)
    {
        var slime = CreateSlime(name);
        var animator = slime.GetComponent<Animator>();
        animator.Rebind();
        animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
        animator.SetBool("IsMoving", true);
        animator.SetFloat("MoveAnimSpeed", 1f);
        animator.SetFloat("MoveX", 1f);
        animator.SetFloat("MoveY", 0f);
        animator.Play("Base Layer.Move", 0, 0f);
        animator.Update(0f);
        animator.Update(duration * .5f);
        Assert.That(animator.GetCurrentAnimatorStateInfo(0).normalizedTime, Is.EqualTo(.325f).Within(.005f));
        Assert.That(animator.speed, Is.EqualTo(1f));

        var visual = slime.GetComponent<SlimeMidbossVisual>();
        var pose = typeof(SlimeMidbossVisual).GetField("walkSquash", BindingFlags.Instance | BindingFlags.NonPublic);
        var shadow = slime.transform.Find("Shadow");
        foreach (string direction in new[] { "Left", "Right", "Up", "Down" })
        {
            var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(
                $"Assets/Art/Animations/Enemies/Runtime/Boss/{name}/{name}_{direction}Walk.anim");
            Assert.That(clip.length, Is.EqualTo(duration).Within(.001f), clip.name);
            Assert.That(clip.isLooping, Is.True);
            var shapes = new HashSet<Vector2>();
            var sprites = new HashSet<Sprite>();
            float widest = 0f;
            float landingTime = 0f;
            for (int frame = 0; frame < Mathf.RoundToInt(clip.length * clip.frameRate); frame++)
            {
                float time = frame / clip.frameRate;
                clip.SampleAnimation(slime, time);
                shapes.Add((Vector2)pose.GetValue(visual));
                sprites.Add(slime.GetComponent<SpriteRenderer>().sprite);
                Assert.That(slime.transform.position, Is.EqualTo(Vector3.zero));
                if (shadow.localScale.x <= widest) continue;
                widest = shadow.localScale.x;
                landingTime = time;
            }
            Assert.That(shapes.Count, Is.GreaterThanOrEqualTo(8), clip.name);
            bool horizontal = direction is "Left" or "Right";
            Assert.That(sprites.Count, Is.EqualTo(horizontal ? 3 : 6), clip.name);
            float expected = name == "SlimeKing" ? (horizontal ? .24f : .34f) : (horizontal ? .22f : .32f);
            Assert.That(landingTime, Is.EqualTo(expected).Within(.021f), clip.name);
        }
    }

    [TestCase("SlimeKing", 1f, 0f)]
    [TestCase("SlimeKing", -1f, 0f)]
    [TestCase("SlimeKing", 0f, 1f)]
    [TestCase("SlimeKing", 0f, -1f)]
    [TestCase("SlimeQueen", 1f, 0f)]
    [TestCase("SlimeQueen", -1f, 0f)]
    [TestCase("SlimeQueen", 0f, 1f)]
    [TestCase("SlimeQueen", 0f, -1f)]
    public void SlimeWalk_MovesAheadInAirAndKeepsShadowOnGround(string name, float x, float y)
    {
        var slime = CreateSlime(name);
        bool isKing = name == "SlimeKing";
        var visual = slime.GetComponent<SlimeMidbossVisual>();
        var renderer = slime.GetComponent<SpriteRenderer>();
        var shadow = slime.transform.Find("Shadow");
        Vector3 rest = shadow.position;
        var properties = new MaterialPropertyBlock();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var direction = typeof(SlimeMidbossVisual).GetField("_travelDirection", flags);
        var hop = typeof(SlimeMidbossVisual).GetMethod("ApplyWalkHop", flags);
        var forward = new Vector2(x, y);
        direction.SetValue(visual, forward);

        Vector2 Sample(float phase, bool hit = false)
        {
            hop.Invoke(visual, new object[] { phase, hit, .3f });
            renderer.GetPropertyBlock(properties);
            return (Vector3)properties.GetMatrix("_HitRendererLocalToWorld").GetColumn(3) - shadow.position + rest;
        }

        Assert.That(Sample(isKing ? .4f : .32f).sqrMagnitude, Is.LessThan(.0001f));
        Assert.That(Vector2.Dot(shadow.position - rest, forward), Is.LessThan(0f));
        Vector2 airborne = Sample(isKing ? .7f : .66f, hit: true);
        Assert.That(airborne.y, Is.EqualTo(isKing ? .76f : .86f).Within(.001f));
        Assert.That(airborne.x, Is.EqualTo(0f).Within(.001f));
        Assert.That(Sample(1f).sqrMagnitude, Is.LessThan(.0001f));
        Assert.That(Vector2.Dot(shadow.position - rest, forward), Is.GreaterThan(0f));
        Assert.That(slime.transform.position, Is.EqualTo(Vector3.zero));
        typeof(SlimeMidbossVisual).GetMethod("OnDisable", flags).Invoke(visual, null);
        Assert.That(shadow.position, Is.EqualTo(rest));
    }

    [TestCase("SlimeKing", "SlimeQueen", 5.2f, 7f)]
    [TestCase("SlimeQueen", "SlimeKing", 4.2f, 5.8f)]
    public void SlimePair_OnlyPartnerDeathBoostsMovementAndStillAllowsSlow(
        string survivorName, string partnerName, float baseSpeed, float speed)
    {
        var survivor = CreateSlime(survivorName);
        var partner = CreateSlime(partnerName);
        var stranger = CreateSlime(partnerName);
        var movement = survivor.GetComponent<EnemyMovement>();
        var enrage = survivor.GetComponent<SlimeMidbossEnrage>();
        typeof(SlimeMidbossEnrage).GetMethod("BindPartner", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(enrage, new object[] { partner.GetComponent<SlimeMidbossEnrage>() });

        var health = survivor.GetComponent<EnemyHealth>();
        health.TakeDamage(health.MaxHealth - 1);
        stranger.GetComponent<EnemyHealth>().TakeDamage(10000);
        Assert.That(health.CurrentHealth, Is.EqualTo(1));
        Assert.That(movement.BaseMoveSpeed, Is.EqualTo(baseSpeed).Within(.001f));
        Assert.That(movement.MoveSpeed, Is.EqualTo(movement.BaseMoveSpeed));

        partner.GetComponent<EnemyHealth>().TakeDamage(10000);
        Assert.That(movement.MoveSpeed, Is.EqualTo(speed).Within(.001f));
        movement.ApplySlow(.5f, 1f);
        Assert.That(movement.MoveSpeed, Is.EqualTo(speed * .5f).Within(.001f));
    }

    /// <summary>사망 처리 중 짝이 먼저 디스폰되어도 생존자의 첫 강화 공격은 한 번만 예약됩니다.</summary>
    /// <param name="survivorName">광폭화할 생존자 프리팹 이름입니다.</param>
    /// <param name="partnerName">사망 즉시 디스폰할 짝의 프리팹 이름입니다.</param>
    [TestCase("SlimeKing", "SlimeQueen")]
    [TestCase("SlimeQueen", "SlimeKing")]
    public void SlimePair_ImmediateDeathDespawnReservesOpeningOnce(string survivorName, string partnerName)
    {
        var survivor = CreateSlime(survivorName).GetComponent<SlimeMidbossEnrage>();
        var partner = CreateSlime(partnerName).GetComponent<SlimeMidbossEnrage>();
        var health = partner.GetComponent<EnemyHealth>();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(SlimeMidbossEnrage);
        var opening = type.GetProperty("OpeningPending", flags);
        bool reservedAtDespawn = false;

        // 페이드가 없는 경우처럼 네트워크 쪽 사망 처리가 짝의 사망 알림보다 먼저 실행되도록 구독합니다.
        health.Died += _ =>
        {
            partner.OnNetworkDespawn();
            reservedAtDespawn = (bool)opening.GetValue(survivor);
            // 이미 수집된 사망 콜백이 첫 공격을 다시 예약하는지 확인하기 위해 여기서 예약을 소모합니다.
            type.GetMethod("ConsumeOpening", flags).Invoke(survivor, null);
        };
        type.GetMethod("BindPartner", flags).Invoke(survivor, new object[] { partner });

        health.TakeDamage(health.MaxHealth);

        Assert.That(reservedAtDespawn, Is.True);
        Assert.That(type.GetProperty("IsEnraged", flags).GetValue(survivor), Is.True);
        Assert.That(opening.GetValue(survivor), Is.False);
        Assert.That(type.GetProperty("Partner", flags).GetValue(survivor), Is.Null);
        Assert.That(type.GetProperty("Partner", flags).GetValue(partner), Is.Null);
    }

    /// <summary>살아 있는 짝을 강제로 제거하면 연결만 해제되고 광폭화나 첫 공격은 예약되지 않습니다.</summary>
    [Test]
    public void SlimePair_DespawnWithoutDeathOnlyUnbindsPartners()
    {
        var king = CreateSlime("SlimeKing").GetComponent<SlimeMidbossEnrage>();
        var queen = CreateSlime("SlimeQueen").GetComponent<SlimeMidbossEnrage>();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(SlimeMidbossEnrage);
        type.GetMethod("BindPartner", flags).Invoke(king, new object[] { queen });
        Assert.That(type.GetProperty("Partner", flags).GetValue(king), Is.EqualTo(queen.transform));

        queen.OnNetworkDespawn();

        Assert.That(type.GetProperty("Partner", flags).GetValue(king), Is.Null);
        Assert.That(type.GetProperty("Partner", flags).GetValue(queen), Is.Null);
        Assert.That(type.GetProperty("IsEnraged", flags).GetValue(king), Is.False);
        Assert.That(type.GetProperty("OpeningPending", flags).GetValue(king), Is.False);
    }

    /// <summary>퀸의 디스폰 시점에 관계없이 킹은 예고한 공격을 마친 뒤 첫 강화 공격으로 가시 다섯 개를 사용합니다.</summary>
    /// <param name="immediateDespawn">true이면 킹이 사망 알림을 받기 전에 퀸을 디스폰합니다.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void KingEnrage_FinishesTelegraphedAttackThenOpensWithFiveSpikesEvenAtMeleeRange(bool immediateDespawn)
    {
        var king = CreateSlime("SlimeKing");
        var queen = CreateSlime("SlimeQueen");
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var enrage = king.GetComponent<SlimeMidbossEnrage>();
        if (immediateDespawn)
            queen.GetComponent<EnemyHealth>().Died += _ => queen.GetComponent<SlimeMidbossEnrage>().OnNetworkDespawn();
        typeof(SlimeMidbossEnrage).GetMethod("BindPartner", flags)
            .Invoke(enrage, new object[] { queen.GetComponent<SlimeMidbossEnrage>() });
        var player = Create("Player");
        player.layer = LayerMask.NameToLayer("PlayerFeetBox");
        player.transform.position = Vector3.right * 7f;
        player.AddComponent<CircleCollider2D>();
        var target = player.AddComponent<TargetableComponent>();
        target.SetTargetType(TargetType.Player);
        target.SetHealth(100, 100);
        var receiver = player.AddComponent<EnemyAbilityDamageReceiver>();
        king.GetComponent<EnemyTargeting>().SetTarget(player.transform);
        Physics2D.SyncTransforms();

        var attack = king.GetComponent<SlimeKingSpikeAbility>();
        Assert.That(attack.TryUse(), Is.True);
        queen.GetComponent<EnemyHealth>().TakeDamage(9999);
        Assert.That(typeof(SlimeMidbossEnrage).GetProperty("IsEnraged", flags).GetValue(enrage), Is.False);
        Assert.That(typeof(SlimeMidbossEnrage).GetProperty("OpeningPending", flags).GetValue(enrage), Is.False);
        attack.OnBossMeleeHit();
        Assert.That(receiver.CurrentHealth, Is.EqualTo(76));
        attack.OnBossMeleeAttackFinished();
        typeof(SlimeMidbossEnrage).GetMethod("Update", flags).Invoke(enrage, null);
        Assert.That(attack.IsExecuting, Is.True);
        Assert.That(attack.TryUse(), Is.False);

        player.transform.position = Vector3.right;
        Physics2D.SyncTransforms();
        typeof(SlimeMidbossEnrage).GetField("_endsAt", flags).SetValue(enrage, 0d);
        Assert.That(attack.TryUse(), Is.True);
        Assert.That(typeof(BossCloseRangeAbility).GetField("_groundAttackCount", flags).GetValue(attack),
            Is.EqualTo(5));
        Assert.That(typeof(BossCloseRangeAbility).GetField("_groundAttackCenter", flags).GetValue(attack),
            Is.EqualTo(Vector2.right));
        attack.OnBossMeleeHit();
        Assert.That(receiver.CurrentHealth, Is.EqualTo(44));
        Assert.That(typeof(SlimeMidbossEnrage).GetProperty("OpeningPending", flags).GetValue(enrage), Is.False);
    }

    [Test]
    public void QueenEnrage_ReservesChargedVolleyUntilTargetIsInRange()
    {
        var queen = CreateSlime("SlimeQueen");
        var king = CreateSlime("SlimeKing");
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var enrage = queen.GetComponent<SlimeMidbossEnrage>();
        typeof(SlimeMidbossEnrage).GetMethod("BindPartner", flags)
            .Invoke(enrage, new object[] { king.GetComponent<SlimeMidbossEnrage>() });
        var player = Create("Player");
        player.transform.position = Vector3.right * 30f;
        player.AddComponent<CircleCollider2D>();
        var target = player.AddComponent<TargetableComponent>();
        target.SetTargetType(TargetType.Player);
        target.SetHealth(100, 100);
        queen.GetComponent<EnemyTargeting>().SetTarget(player.transform);
        Physics2D.SyncTransforms();
        var attack = queen.GetComponent<SlimeQueenVolleyAbility>();
        king.GetComponent<EnemyHealth>().TakeDamage(9999);
        Assert.That(attack.IsExecuting, Is.True);
        typeof(SlimeMidbossEnrage).GetField("_endsAt", flags).SetValue(enrage, 0d);
        Assert.That(attack.TryUse(), Is.False);
        player.transform.position = Vector3.right * 7f;
        Physics2D.SyncTransforms();
        Assert.That(attack.TryUse(), Is.True);
        Assert.That(typeof(SlimeQueenVolleyAbility).GetField("_isVolley", flags).GetValue(attack), Is.True);
    }

    [Test]
    public void QueenShots_UseDistinctSpeedsForDirectPredictedAndFan()
    {
        var ability = CreateQueenWithTarget(out _, null);
        for (int i = 0; i < 3; i++) FireQueenAttack(ability);
        var shots = QueenShots();
        Assert.That(shots.Count, Is.EqualTo(9));
        Assert.That(shots.FindAll(s => Mathf.Abs(s.linearVelocity.magnitude - 18f) < .01f).Count, Is.EqualTo(1));
        Assert.That(shots.FindAll(s => Mathf.Abs(s.linearVelocity.magnitude - 15f) < .01f).Count, Is.EqualTo(3));
        Assert.That(shots.FindAll(s => Mathf.Abs(s.linearVelocity.magnitude - 12f) < .01f).Count, Is.EqualTo(5));
    }

    [Test]
    public void QueenEnrage_CrossfireKeepsFirstAimAcrossAnimationEndAndRestore()
    {
        var attack = CreateQueenWithTarget(out var player, true);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(SlimeQueenVolleyAbility);
        var update = type.GetMethod("Update", flags);
        var deadline = type.GetField("_followUpTime", flags);
        FireQueenAttack(attack);
        var shots = QueenShots();
        Assert.That(shots.Count, Is.EqualTo(9));
        Assert.That(attack.IsExecuting, Is.True);
        Assert.That((double)deadline.GetValue(attack) - Time.timeAsDouble, Is.EqualTo(.55d).Within(.01d));
        Vector2 origin = shots[0].position;
        Vector2 aim = (Vector2)player.position - origin;
        player.position = Vector3.up * 8f;
        var rollback = CaptureRollback(attack);
        type.GetMethod("OnDisable", flags).Invoke(attack, null);
        Assert.That(attack.IsExecuting, Is.False);
        rollback(attack);
        update.Invoke(attack, null);
        Assert.That(QueenShots().Count, Is.EqualTo(9));

        deadline.SetValue(attack, Time.timeAsDouble);
        update.Invoke(attack, null);
        update.Invoke(attack, null);
        shots = QueenShots();
        Assert.That(attack.IsExecuting, Is.False);
        Assert.That(shots.Count, Is.EqualTo(17));
        var angles = new List<float>();
        foreach (var shot in shots)
        {
            Assert.That(shot.position, Is.EqualTo(origin));
            Assert.That(shot.linearVelocity.magnitude, Is.EqualTo(15f).Within(.01f));
            angles.Add(Vector2.SignedAngle(aim, shot.linearVelocity));
        }
        angles.Sort();
        for (int i = 0; i < angles.Count; i++)
            Assert.That(angles[i], Is.EqualTo((i - 8) * 5.5f).Within(.01f));
    }

    [TestCase(0f, 0f)]
    [TestCase(2f, 1.6f)]
    [TestCase(12f, 4f)]
    public void QueenEnrage_OnlySecondTripleShotLeadsPlayer(float speed, float expectedLead)
    {
        var attack = CreateQueenWithTarget(out var player, false);
        var body = player.gameObject.AddComponent<Rigidbody2D>();
        body.linearVelocity = Vector2.up * speed;
        FireQueenAttack(attack);
        var first = QueenShots();
        Assert.That(first.Count, Is.EqualTo(3));
        AssertQueenFan(first, player.position);
        FireQueenAttack(attack);
        var second = QueenShots();
        second.RemoveAll(first.Contains);
        Assert.That(second.Count, Is.EqualTo(3));
        AssertQueenFan(second, player.position + Vector3.up * expectedLead);
        FireQueenAttack(attack);
        Assert.That(QueenShots().Count, Is.EqualTo(6));
        Assert.That(attack.IsExecuting, Is.True);
    }

    [TestCase(false, 4, 10f)]
    [TestCase(true, 12, 13f)]
    public void QueenSplitGel_LocksDestinationAndRestoresOnlyRemainingBursts(bool enraged, int count, float speed)
    {
        var attack = CreateQueenWithTarget(out var player, enraged ? false : null);
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(SlimeQueenVolleyAbility);
        var split = attack.GetComponent<SlimeQueenSplitGel>();
        var update = type.GetMethod("Update", flags);
        FireQueenAttack(attack);
        FireQueenAttack(attack);
        if (!enraged) FireQueenAttack(attack);
        var previous = QueenShots();
        Vector2 destination = player.position;
        FireQueenAttack(attack);
        player.position = Vector3.up * 9f;
        var rollback = CaptureRollback(attack);
        type.GetMethod("OnDisable", flags).Invoke(attack, null);
        Assert.That(attack.IsExecuting, Is.False);
        rollback(attack);
        update.Invoke(attack, null);
        Assert.That(attack.IsExecuting, Is.True);
        Assert.That(QueenShots().Count, Is.EqualTo(previous.Count));

        var local = split.GetType().GetField("_local", flags);
        var flight = local.GetValue(split);
        flight.GetType().GetField("BurstAt").SetValue(flight, Time.timeAsDouble);
        local.SetValue(split, flight);
        update.Invoke(attack, null);
        update.Invoke(attack, null);
        Assert.That(attack.IsExecuting, Is.EqualTo(enraged));
        var fragments = QueenShots();
        fragments.RemoveAll(previous.Contains);
        Assert.That(fragments.Count, Is.EqualTo(count));
        var angles = new List<float>();
        foreach (var fragment in fragments)
        {
            Assert.That(Vector2.Distance(fragment.position, destination), Is.LessThan(.001f));
            Assert.That(fragment.linearVelocity.magnitude, Is.EqualTo(speed).Within(.01f));
            angles.Add(Vector2.SignedAngle(Vector2.right, fragment.linearVelocity));
        }
        angles.Sort();
        for (int i = 0; i < angles.Count; i++)
            Assert.That(Mathf.Repeat(angles[(i + 1) % count] - angles[i], 360f), Is.EqualTo(360f / count).Within(.01f));
        if (enraged)
        {
            var deadline = type.GetField("_followUpTime", flags);
            Assert.That((double)deadline.GetValue(attack) - Time.timeAsDouble, Is.EqualTo(.42d).Within(.01d));
            var rollbackBurst = CaptureRollback(attack);
            type.GetMethod("OnDisable", flags).Invoke(attack, null);
            update.Invoke(attack, null);
            Assert.That(attack.IsExecuting, Is.False);
            rollbackBurst(attack);
            update.Invoke(attack, null);
            Assert.That(QueenShots().Count, Is.EqualTo(previous.Count + count));
            deadline.SetValue(attack, Time.timeAsDouble);
            update.Invoke(attack, null);
            update.Invoke(attack, null);
            var second = QueenShots();
            second.RemoveAll(previous.Contains);
            second.RemoveAll(fragments.Contains);
            Assert.That(second.Count, Is.EqualTo(12));
            foreach (var shot in second)
            {
                Assert.That(Vector2.Distance(shot.position, destination), Is.LessThan(.001f));
                Assert.That(shot.linearVelocity.magnitude, Is.EqualTo(speed).Within(.01f));
                angles.Add(Vector2.SignedAngle(Vector2.right, shot.linearVelocity));
            }
            angles.Sort();
            for (int i = 0; i < angles.Count; i++)
                Assert.That(Mathf.Repeat(angles[(i + 1) % angles.Count] - angles[i], 360f), Is.EqualTo(15f).Within(.01f));
        }
        Assert.That(attack.IsExecuting, Is.False);
        FireQueenAttack(attack);
        Assert.That(QueenShots().Count, Is.EqualTo(previous.Count + count + (enraged ? 12 + 9 : 1)));
    }

    [TestCase(false, 17f, 4.5f)]
    [TestCase(true, 17f, 6f)]
    [TestCase(true, 42.5f, 0f)]
    public void QueenSplitGel_PredictsWalkingAtReleaseAndIgnoresDashSpeed(bool enraged, float speed, float lead)
    {
        var attack = CreateQueenWithTarget(out var player, enraged ? false : null);
        FireQueenAttack(attack);
        FireQueenAttack(attack);
        if (!enraged) FireQueenAttack(attack);
        player.gameObject.AddComponent<Rigidbody2D>().linearVelocity = Vector2.up * speed;
        FireQueenAttack(attack);
        var flight = typeof(SlimeQueenSplitGel).GetField("_local", BindingFlags.NonPublic | BindingFlags.Instance)
            .GetValue(attack.GetComponent<SlimeQueenSplitGel>());
        Vector3 destination = (Vector3)flight.GetType().GetProperty("Destination").GetValue(flight);
        Assert.That(Vector2.Distance(destination, player.position + Vector3.up * lead), Is.LessThan(.001f));
    }

    [Test]
    public void QueenNormal_PredictsSecondShotThenFiresFiveAndLaunchesSplitGel()
    {
        var attack = CreateQueenWithTarget(out var player, null);
        player.gameObject.AddComponent<Rigidbody2D>().linearVelocity = Vector2.up * 12f;
        FireQueenAttack(attack);
        var first = QueenShots();
        Assert.That(first.Count, Is.EqualTo(1));
        FireQueenAttack(attack);
        var triple = QueenShots();
        triple.RemoveAll(first.Contains);
        Assert.That(triple.Count, Is.EqualTo(3));
        AssertQueenFan(triple, player.position + Vector3.up * 4f);
        FireQueenAttack(attack);
        Assert.That(QueenShots().Count, Is.EqualTo(9));
        FireQueenAttack(attack);
        Assert.That(QueenShots().Count, Is.EqualTo(9));
        Assert.That(attack.IsExecuting, Is.True);
    }

    /// <summary>복원 전 메모리 백업만 꺼내 파일 직렬화 없이 공격 재개를 검사합니다.</summary>
    private static System.Action<T> CaptureRollback<T>(T ability) =>
        (System.Action<T>)typeof(T).GetMethod("CaptureRollback", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(ability, null);

    /// <summary>전환 연출이 끝난 시점을 만들고 필요하면 첫 공격을 사용한 상태로 설정합니다.</summary>
    private static void FinishEnrage(GameObject actor, bool openingPending)
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var enrage = actor.GetComponent<SlimeMidbossEnrage>();
        typeof(SlimeMidbossEnrage).GetMethod("BeginTransition", flags).Invoke(enrage, null);
        typeof(SlimeMidbossEnrage).GetMethod("SetTransitionEnd", flags).Invoke(enrage, new object[] { 0d });
        if (!openingPending) typeof(SlimeMidbossEnrage).GetMethod("ConsumeOpening", flags).Invoke(enrage, null);
    }

    private SlimeQueenVolleyAbility CreateQueenWithTarget(out Transform player, bool? openingPending)
    {
        var queen = CreateSlime("SlimeQueen");
        var animator = queen.GetComponent<Animator>();
        animator.Rebind();
        animator.SetFloat("MoveX", 1f);
        animator.SetFloat("MoveY", 0f);
        if (openingPending.HasValue) FinishEnrage(queen, openingPending.Value);
        player = Create("Player").transform;
        player.position = Vector3.right * 10f;
        player.gameObject.AddComponent<CircleCollider2D>();
        var target = player.gameObject.AddComponent<TargetableComponent>();
        target.SetTargetType(TargetType.Player);
        target.SetHealth(100, 100);
        queen.GetComponent<EnemyTargeting>().SetTarget(player);
        Physics2D.SyncTransforms();
        return queen.GetComponent<SlimeQueenVolleyAbility>();
    }

    private static void FireQueenAttack(SlimeQueenVolleyAbility attack)
    {
        typeof(EnemyAbility).GetMethod("ResetCooldown", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(attack, null);
        Assert.That(attack.TryUse(), Is.True);
        attack.OnProjectileFireAnimationEvent();
        attack.OnProjectileAttackAnimationFinished();
    }

    private List<Rigidbody2D> QueenShots()
    {
        var shots = new List<Rigidbody2D>();
        foreach (var root in _scene.GetRootGameObjects())
            if (root.TryGetComponent<SlimeQueenGelProjectile>(out _))
                shots.Add(root.GetComponent<Rigidbody2D>());
        return shots;
    }

    private static void AssertQueenFan(List<Rigidbody2D> shots, Vector2 target)
    {
        var angles = shots.ConvertAll(shot => Vector2.SignedAngle(target - shot.position, shot.linearVelocity));
        angles.Sort();
        for (int i = 0; i < angles.Count; i++)
            Assert.That(angles[i], Is.EqualTo((i - 1) * 15f).Within(.01f));
    }

    [TestCase(17f, false)]
    [TestCase(17f, true)]
    [TestCase(42.5f, true)]
    public void KingSpikes_BlockThePredictedPathAndNeverChaseAfterWarning(float speed, bool dodge)
    {
        var king = CreateSlime("SlimeKing");
        var player = Create("Player");
        player.layer = LayerMask.NameToLayer("PlayerFeetBox");
        player.transform.position = Vector3.up * 6f;
        var body = player.AddComponent<Rigidbody2D>();
        body.gravityScale = 0f;
        body.linearVelocity = Vector2.right * speed;
        player.AddComponent<CircleCollider2D>().radius = .25f;
        var receiver = player.AddComponent<EnemyAbilityDamageReceiver>();
        var target = player.AddComponent<TargetableComponent>();
        target.SetTargetType(TargetType.Player);
        target.SetHealth(100, 100);
        king.GetComponent<EnemyTargeting>().SetTarget(player.transform);
        Physics2D.SyncTransforms();

        var ability = king.GetComponent<SlimeKingSpikeAbility>();
        Assert.That(ability.TryUse(), Is.True);
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var type = typeof(BossCloseRangeAbility);
        if (speed == 17f)
        {
            var warning = typeof(SlimeKingSpikeAbility).GetMethod("UpdateSpikeWarning", flags);
            warning.Invoke(ability, new object[] { Time.timeAsDouble + .32d });
            Assert.That(type.GetField("_groundAttackCount", flags).GetValue(ability), Is.Zero);
            player.transform.position += Vector3.right * (speed * .33f);
            body.linearVelocity = Vector2.up * speed;
            warning.Invoke(ability, new object[] { Time.timeAsDouble + .331d });
        }
        var center = (Vector2)type.GetField("_groundAttackCenter", flags).GetValue(ability);
        Assert.That(center, Is.EqualTo((Vector2)player.transform.position));
        int count = (int)type.GetField("_groundAttackCount", flags).GetValue(ability);
        Assert.That(count, Is.InRange(2, 5));
        int layout = (int)type.GetField("_groundAttackSeed", flags).GetValue(ability);
        var strike = StrikeLayout.GetMethod("GetGroundStrikeCenter",
            BindingFlags.Static | BindingFlags.NonPublic);
        var positions = new List<Vector2>();
        for (int i = 0; i < count; i++)
        {
            var point = (Vector2)strike.Invoke(null, new object[] { center, 1.9f, count, layout, i });
            if (i == 0) Assert.That(point, Is.EqualTo(center));
            if (speed == 17f)
            {
                Assert.That(Vector2.Distance(center, point), Is.LessThanOrEqualTo(5.201f));
                if (i == 1) Assert.That(point.y, Is.EqualTo(center.y + 5.2f).Within(.001f));
            }
            foreach (var other in positions)
                Assert.That(Vector2.Distance(point, other), Is.GreaterThanOrEqualTo(4.049f));
            positions.Add(point);
        }
        player.transform.position = center + (dodge ? Vector2.right * 9f : Vector2.up * (speed * .33f));
        Physics2D.SyncTransforms();
        ability.OnBossMeleeHit();
        Assert.That(receiver.CurrentHealth, Is.EqualTo(dodge ? 100 : 76));
    }

    [TestCase(0f, 0f)]
    [TestCase(10f, 3.3f)]
    [TestCase(17f, 5.5f)]
    public void KingSpikes_TrackingLeadStaysNearPlayer(float speed, float lead)
    {
        var tracking = typeof(SlimeKingSpikeAbility).GetMethod("TrackingCenter",
            BindingFlags.Static | BindingFlags.NonPublic);
        var origin = new Vector2(21f, -4f);
        var velocity = new Vector2(-.6f, .8f) * speed;
        var center = (Vector2)tracking.Invoke(null, new object[] { origin, velocity });
        Assert.That(Vector2.Distance(origin, center), Is.EqualTo(lead).Within(.001f));
    }

    [Test]
    public void KingSpikes_LockFirstStrikeToPlayerEvenWhenTargetingTurret()
    {
        var king = CreateSlime("SlimeKing");
        var turret = Create("Turret");
        turret.transform.position = Vector3.right * 8f;
        turret.AddComponent<BoxCollider2D>();
        var turretTarget = turret.AddComponent<TargetableComponent>();
        turretTarget.SetTargetType(TargetType.Turret);
        turretTarget.SetHealth(100, 100);
        king.GetComponent<EnemyTargeting>().SetTarget(turret.transform);

        var player = Create("Player");
        player.layer = LayerMask.NameToLayer("PlayerFeetBox");
        player.AddComponent<CircleCollider2D>();
        var target = player.AddComponent<TargetableComponent>();
        target.SetTargetType(TargetType.Player);
        target.SetHealth(100, 100);
        Vector2 initial = new(-6f, 2f);
        player.transform.position = initial;
        Physics2D.SyncTransforms();
        var ability = king.GetComponent<SlimeKingSpikeAbility>();
        Assert.That(ability.TryUse(), Is.True);
        player.transform.position = Vector3.left * 10f;
        Physics2D.SyncTransforms();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var center = (Vector2)typeof(BossCloseRangeAbility).GetField("_groundAttackCenter", flags).GetValue(ability);
        var strike = StrikeLayout.GetMethod("GetGroundStrikeCenter",
            BindingFlags.Static | BindingFlags.NonPublic);
        Assert.That(strike.Invoke(null, new object[] { center, 1.9f, 5, 137, 0 }), Is.EqualTo(initial));
        Assert.That(king.GetComponent<EnemyTargeting>().Target, Is.EqualTo(turret.transform));
    }

    [TestCase(false, 0f, 76)]
    [TestCase(false, 2.21f, 100)]
    [TestCase(false, 3f, 100)]
    [TestCase(true, 0f, 68)]
    [TestCase(true, 4f, 84)]
    [TestCase(true, 11f, 84)]
    [TestCase(true, 11.1f, 84)]
    [TestCase(true, 14f, 84)]
    [TestCase(true, 14.1f, 100)]
    [TestCase(true, 8.32f, 84, true)]
    public void KingLeap_LocksLandingAndHitsOnceUnlessDodged(bool enraged, float distance, int expectedHealth,
        bool crossBetweenSteps = false)
    {
        var king = CreateSlime("SlimeKing");
        var ability = king.GetComponent<SlimeKingSpikeAbility>();
        var leap = king.GetComponent<SlimeKingLeap>();
        var shockwave = king.transform.Find("Landing Shockwave").GetComponent<BossGroundRuptureVisual>();
        var ring = shockwave.GetComponent<SpriteRenderer>();
        var foot = king.transform.Find("Foot").GetComponent<Collider2D>();
        var contact = king.GetComponentInChildren<EnemyContactDamage>();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        foreach (var component in new MonoBehaviour[] { king.GetComponent<EnemyMovement>(),
                     king.GetComponent<BossSkillNetworkView>(), leap, shockwave })
            component.GetType().GetMethod("Awake", flags).Invoke(component, null);
        var player = Create("Player");
        player.layer = LayerMask.NameToLayer("PlayerFeetBox");
        player.AddComponent<CircleCollider2D>().radius = .25f;
        player.AddComponent<CircleCollider2D>().isTrigger = true;
        var receiver = player.AddComponent<EnemyAbilityDamageReceiver>();
        var target = player.AddComponent<TargetableComponent>();
        target.SetTargetType(TargetType.Player);
        target.SetHealth(100, 100);
        Vector2 landing = Vector2.right * (enraged ? 9f : 6f);
        player.transform.position = landing;
        Physics2D.SyncTransforms();

        // 경로 선택을 마친 상태에서 필드 시각만 진행한다. 설치된 NavMesh에 의존하지 않는다.
        if (enraged) FinishEnrage(king, false);
        typeof(SlimeKingSpikeAbility).GetField("_groundCenter", flags).SetValue(ability, landing);
        typeof(SlimeKingSpikeAbility).GetField("_useLeap", flags).SetValue(ability, true);
        typeof(SlimeKingSpikeAbility).GetMethod("Activate", flags).Invoke(ability, null);
        var state = typeof(SlimeKingLeap).GetField("_local", flags);
        void Advance(float elapsed)
        {
            object value = state.GetValue(leap);
            value.GetType().GetField("Start").SetValue(value, Time.timeAsDouble - elapsed / (enraged ? 1f : 1.5f));
            state.SetValue(leap, value);
            typeof(SlimeKingSpikeAbility).GetMethod("FixedUpdate", flags).Invoke(ability, null);
        }

        Advance(.65f);
        Assert.That(ring.enabled, Is.False);
        Assert.That(king.transform.position.x, Is.EqualTo(landing.x * .5f).Within(.01f));
        Assert.That(foot.enabled || contact.enabled, Is.False);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(100));
        // 착지점을 기준으로 충격파 끝에 선 경우와 그 바깥까지 피한 경우를 구분한다.
        player.transform.position += Vector3.right * distance;
        Physics2D.SyncTransforms();
        Advance(1.01f);
        Assert.That(ring.enabled, Is.EqualTo(enraged));
        if (enraged)
        {
            Assert.That((Vector2)ring.transform.position, Is.EqualTo(landing));
            Assert.That(ring.bounds.size.x, Is.EqualTo(9.92f).Within(.01f));
        }
        Advance(1.03f);
        Assert.That((Vector2)king.transform.position, Is.EqualTo(landing));
        Assert.That(foot.enabled && contact.enabled, Is.True);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(distance > 0f ? 100 : expectedHealth));
        Advance(1.21f);
        if (crossBetweenSteps)
        {
            // 반경 8.24 → 8.48 사이에 플레이어가 8.32 → 8.15로 이동해 고리를 통과한다.
            Assert.That(receiver.CurrentHealth, Is.EqualTo(100));
            player.transform.position += Vector3.left * .17f;
            Physics2D.SyncTransforms();
            Advance(1.22f);
            Assert.That(receiver.CurrentHealth, Is.EqualTo(84));
        }
        if (enraged)
        {
            Assert.That(ability.IsExecuting, Is.True);
            Advance(1.3f);
            typeof(SlimeKingLeap).GetMethod("DrawPose", flags)
                .Invoke(leap, new object[] { king.GetComponent<EnemyHitDeathVisual>() });
            var wave = king.transform.Find("Landing Wave").GetComponent<LineRenderer>();
            Assert.That(wave.enabled, Is.True);
            Assert.That(wave.GetPosition(0).x - landing.x, Is.EqualTo(10.4f).Within(.01f));
            Advance(1.46f);
        }
        Assert.That(receiver.CurrentHealth, Is.EqualTo(expectedHealth));
        Assert.That(ability.IsExecuting, Is.False);
    }

    [TestCase(4f, 4.8f, 1.5f)]
    [TestCase(5f, 1.5f, 3.5f)]
    public void QueenDodge_PrefersTheSideOppositeHerPartner(float distance, float retreat, float strafe)
    {
        var offset = typeof(SlimeQueenVolleyAbility).GetMethod("DodgeOffset", BindingFlags.Static | BindingFlags.NonPublic);
        Vector2 Choose(bool alternate) => (Vector2)offset.Invoke(null,
            new object[] { Vector2.right * distance, Vector2.up, alternate });
        Assert.That(Choose(false), Is.EqualTo(new Vector2(retreat, -strafe)));
        Assert.That(Choose(true), Is.EqualTo(new Vector2(retreat, strafe)));
    }

    [Test]
    public void QueenPools_OverlapOnceRestoreAndClearOnExit()
    {
        var queen = CreateQueenWithTarget(out var player, null);
        var gel = queen.GetComponent<SlimeQueenSplitGel>();
        player.gameObject.layer = LayerMask.NameToLayer("PlayerHurtbox");
        player.gameObject.AddComponent<CircleCollider2D>().isTrigger = true;
        var receiver = player.gameObject.AddComponent<SlimeAreaSlowProbe>();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        object Call(string name, params object[] args) =>
            typeof(SlimeQueenSplitGel).GetMethod(name, flags).Invoke(gel, args);
        Physics2D.SyncTransforms();
        Call("AddPool", (Vector2)player.position, false);
        Call("AddPool", (Vector2)player.position, true);
        Call("FixedUpdate");
        Call("FixedUpdate");
        Assert.That(receiver.AreaSets, Is.EqualTo(1));
        Assert.That(receiver.LastSpeedMultiplier, Is.EqualTo(.8f));
        var rollback = CaptureRollback(gel);
        Call("ClearPools");
        Assert.That(receiver.AreaClears, Is.EqualTo(1));
        rollback(gel);
        Call("FixedUpdate");
        Assert.That(receiver.AreaSets, Is.EqualTo(2));
        player.position += Vector3.up * 3f;
        Physics2D.SyncTransforms();
        Call("FixedUpdate");
        Assert.That(receiver.AreaClears, Is.EqualTo(2));
        for (int i = 0; i < 4; i++) Call("AddPool", Vector2.right * i, false);
        Call("DrawPools");
        int active = 0;
        foreach (Transform child in queen.transform)
            if (child.name == "Slime Gel Pool" && child.GetComponent<MeshRenderer>().enabled) active++;
        Assert.That(active, Is.EqualTo(3));
        Call("ClearPools");
    }

    [Test]
    public void SlimePair_QueenBurstPassesLockedPoolAndLivePlayerToKing()
    {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var queen = CreateQueenWithTarget(out var player, null);
        var king = CreateSlime("SlimeKing").GetComponent<SlimeKingSpikeAbility>();
        typeof(SlimeMidbossEnrage).GetMethod("BindPartner", flags).Invoke(king.GetComponent<SlimeMidbossEnrage>(),
            new object[] { queen.GetComponent<SlimeMidbossEnrage>() });
        var pending = typeof(SlimeKingSpikeAbility).GetField("_pairTarget", flags);
        player.gameObject.AddComponent<Rigidbody2D>().linearVelocity = Vector2.up * 17f;
        for (int i = 0; i < 4; i++) FireQueenAttack(queen);
        Assert.That(pending.GetValue(king), Is.Null);
        Vector2 expectedPool = player.position + Vector3.up * 4.5f;
        player.position += Vector3.up * 7f;
        var gel = queen.GetComponent<SlimeQueenSplitGel>();
        var local = typeof(SlimeQueenSplitGel).GetField("_local", flags);
        var flight = local.GetValue(gel);
        flight.GetType().GetField("BurstAt").SetValue(flight, Time.timeAsDouble);
        local.SetValue(gel, flight);
        typeof(SlimeQueenVolleyAbility).GetMethod("Update", flags).Invoke(queen, null);
        Assert.That(pending.GetValue(king), Is.SameAs(player.GetComponent<TargetableComponent>()));
        var center = (Vector2)typeof(SlimeKingSpikeAbility).GetField("_pairPoolCenter", flags).GetValue(king);
        Assert.That(Vector2.Distance(center, expectedPool), Is.LessThan(.001f));
    }

    [TestCase(false, false, 17f, 3f)]
    [TestCase(false, true, 17f, 5.5f)]
    [TestCase(true, false, 17f, 6f)]
    [TestCase(true, false, -12f, 0f)]
    [TestCase(true, false, 0f, 0f)]
    public void KingLeap_LeadsEscapeWithoutAimingBackIntoQueensPool(bool paired, bool enraged, float speed, float expected)
    {
        var method = typeof(SlimeKingSpikeAbility).GetMethod("LeapLead", BindingFlags.Static | BindingFlags.NonPublic);
        var lead = (Vector2)method.Invoke(null, new object[]
            { Vector2.right * 5f, Vector2.right * speed, paired, enraged, Vector2.zero });
        Assert.That(lead.x, Is.EqualTo(expected).Within(.001f));
        Assert.That(lead.y, Is.Zero);
    }

    [Test]
    public void KingPairLeap_RequiresLivingPartnerAndRespectsCooldown()
    {
        var queen = CreateQueenWithTarget(out var player, null);
        var king = CreateSlime("SlimeKing");
        var ability = king.GetComponent<SlimeKingSpikeAbility>();
        var flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var request = typeof(SlimeKingSpikeAbility).GetMethod("RequestPairLeap", flags);
        var pending = typeof(SlimeKingSpikeAbility).GetField("_pairTarget", flags);
        var target = player.GetComponent<TargetableComponent>();
        void Request() => request.Invoke(ability, new object[] { target, Vector2.zero, Time.timeAsDouble });
        Request();
        Assert.That(pending.GetValue(ability), Is.Null);
        typeof(SlimeMidbossEnrage).GetMethod("BindPartner", flags).Invoke(king.GetComponent<SlimeMidbossEnrage>(),
            new object[] { queen.GetComponent<SlimeMidbossEnrage>() });
        var readyAt = typeof(SlimeKingSpikeAbility).GetField("_pairReadyAt", flags);
        readyAt.SetValue(ability, Time.timeAsDouble + 5d);
        Request();
        Assert.That(pending.GetValue(ability), Is.Null);
        readyAt.SetValue(ability, 0d);
        Request();
        Assert.That(pending.GetValue(ability), Is.SameAs(target));
        queen.GetComponent<EnemyHealth>().TakeDamage(9999);
        Assert.That(typeof(SlimeKingSpikeAbility).GetMethod("TryPairLeap", flags).Invoke(ability, null), Is.False);
        Assert.That(pending.GetValue(ability), Is.Null);
    }

    /// <summary>퀸의 점액이 터진 뒤 대기 중인 협동 도약은 복원 실패 시에만 새 타깃과 기존 기한으로 재개합니다.</summary>
    [Test]
    public void KingPairLeap_RollbackResolvesNewTargetWithoutExtendingDeadline()
    {
        var queen = CreateQueenWithTarget(out var player, null);
        var king = CreateSlime("SlimeKing").GetComponent<SlimeKingSpikeAbility>();
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        typeof(SlimeMidbossEnrage).GetMethod("BindPartner", flags).Invoke(king.GetComponent<SlimeMidbossEnrage>(),
            new object[] { queen.GetComponent<SlimeMidbossEnrage>() });
        var id = new TeamHJD.Game.Domain.EntityId("pending-leap-player");
        player.gameObject.AddComponent<SceneEntityIdentity>().Initialize(id);
        var center = new Vector2(3f, -2f);
        var type = typeof(SlimeKingSpikeAbility);
        type.GetMethod("RequestPairLeap", flags).Invoke(king, new object[]
            { player.GetComponent<TargetableComponent>(), center, Time.timeAsDouble });
        var deadline = type.GetField("_pairDeadline", flags);
        double expires = (double)deadline.GetValue(king);
        Assert.That(expires, Is.GreaterThan(Time.timeAsDouble));
        var rollback = CaptureRollback(king);
        player.gameObject.SetActive(false);
        var replacement = Create("RestoredPlayer");
        replacement.AddComponent<SceneEntityIdentity>().Initialize(id);
        var target = replacement.AddComponent<TargetableComponent>();
        target.SetTargetType(TargetType.Player);
        target.SetHealth(100, 100);
        deadline.SetValue(king, 0d);
        type.GetField("_pairPoolCenter", flags).SetValue(king, Vector2.zero);
        rollback(king);
        Assert.That(type.GetField("_pairTarget", flags).GetValue(king), Is.SameAs(target));
        Assert.That(type.GetField("_pairPoolCenter", flags).GetValue(king), Is.EqualTo(center));
        Assert.That(deadline.GetValue(king), Is.EqualTo(expires));
    }

    [Test]
    public void KingSpikeWall_CrossesThePathWithGaps()
    {
        const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
        var seed = StrikeLayout.GetMethod("SpikeWallLayout", flags).Invoke(null, new object[] { Vector2.right });
        var strike = StrikeLayout.GetMethod("GetGroundStrikeCenter", flags);
        var points = new List<Vector2>();
        for (int i = 0; i < 5; i++)
        {
            var point = (Vector2)strike.Invoke(null, new object[] { Vector2.zero, 1.9f, 5, seed, i });
            Assert.That(point.x, Is.EqualTo(5.2f).Within(.001f));
            foreach (var previous in points) Assert.That(Vector2.Distance(previous, point), Is.GreaterThan(3.8f));
            points.Add(point);
        }
    }

    [TestCase("SlimeKing")]
    [TestCase("SlimeQueen")]
    [TestCase("GoblinMageMidboss")]
    public void MidbossPresentation_HasWorldBarAndSeparateSparkPresets(string name)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Enemies/Runtime/Boss/{name}.prefab");
        var settings = new SerializedObject(prefab.GetComponent<MidbossPresentation>());
        var bar = (Canvas)settings.FindProperty("healthBarPrefab").objectReferenceValue;
        Assert.That(bar.renderMode, Is.EqualTo(RenderMode.WorldSpace));
        Assert.That(bar.transform.Find("BossName").GetComponent<TMPro.TextMeshProUGUI>().font, Is.Not.Null);
        Assert.That(bar.transform.Find("Current").GetComponent<UnityEngine.UI.Image>().type,
            Is.EqualTo(UnityEngine.UI.Image.Type.Filled));

        var sparks = (ParticleSystem)settings.FindProperty("sparkSource").objectReferenceValue;
        var embers = (ParticleSystem)settings.FindProperty("emberSource").objectReferenceValue;
        Assert.That(sparks.main.simulationSpace, Is.EqualTo(ParticleSystemSimulationSpace.Local));
        Assert.That(sparks.textureSheetAnimation.GetSprite(0), Is.Not.Null);
        Assert.That(embers.main.simulationSpace, Is.EqualTo(ParticleSystemSimulationSpace.World));
        Assert.That(embers.textureSheetAnimation.enabled, Is.False);

        var hitVisual = new SerializedObject(prefab.GetComponent<EnemyHitDeathVisual>());
        var hit = (ParticleSystem)hitVisual.FindProperty("hitParticles").objectReferenceValue;
        Assert.That(hit.main.simulationSpace, Is.EqualTo(ParticleSystemSimulationSpace.World));
        Assert.That(hit.emission.enabled || hit.shape.enabled, Is.False);
    }

    [Test]
    public void QueenChargePrefab_HasCoreBeforeOrbitingDroplets()
    {
        var queen = CreateSlime("SlimeQueen").GetComponent<SlimeQueenVolleyAbility>();
        var charge = (Transform)new SerializedObject(queen).FindProperty("chargePrefab").objectReferenceValue;
        var sprites = charge.GetComponentsInChildren<SpriteRenderer>(true);
        Assert.That(sprites, Has.Length.EqualTo(6));
        Assert.That(sprites[0].name, Is.EqualTo("Gel Charge Core"));
        foreach (var sprite in sprites)
            Assert.That(sprite.sprite, Is.Not.Null);
    }

    [Test]
    public void QueenPool_UsesAuthoredMeshWithVertexColors()
    {
        var gel = CreateSlime("SlimeQueen").GetComponent<SlimeQueenSplitGel>();
        var pool = (MeshRenderer)new SerializedObject(gel).FindProperty("poolPrefab").objectReferenceValue;
        Assert.That(pool.sortingOrder, Is.EqualTo(-2));
        var mesh = pool.GetComponent<MeshFilter>().sharedMesh;
        Assert.That(AssetDatabase.Contains(mesh), Is.True);
        Assert.That(mesh.vertexCount, Is.Positive);
        Assert.That(mesh.colors32, Has.Length.EqualTo(mesh.vertexCount));
    }

    [Test]
    public void KingGroundWarnings_RenderBelowPlayer()
    {
        var player = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab");
        var playerGroup = player.GetComponent<UnityEngine.Rendering.SortingGroup>();
        int playerLayer = SortingLayer.GetLayerValueFromID(playerGroup.sortingLayerID);
        var view = CreateSlime("SlimeKing").GetComponent<BossSkillNetworkView>();
        var settings = new SerializedObject(view);
        foreach (string field in new[] { "warningCircle", "warningFill", "warningSprite" })
        {
            var warning = (Renderer)settings.FindProperty(field).objectReferenceValue;
            Assert.That(SortingLayer.GetLayerValueFromID(warning.sortingLayerID), Is.LessThan(playerLayer), field);
        }
    }

    private GameObject CreateSlime(string name)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/Enemies/Runtime/Boss/{name}.prefab");
        var slime = (GameObject)PrefabUtility.InstantiatePrefab(prefab, _scene);
        slime.transform.position = Vector3.zero;
        slime.GetComponent<EnemyHealth>().Initialize();
        // 미리보기 씬에서는 예고선 정점과 가시 렌더러 버퍼도 직접 초기화한다.
        foreach (var visual in new MonoBehaviour[] { slime.GetComponent<BossSkillNetworkView>(),
                     slime.GetComponent<BossGroundRuptureVisual>() })
            if (visual != null)
                visual.GetType().GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(visual, null);
        foreach (var component in new MonoBehaviour[] { slime.GetComponent<EnemyHitDeathVisual>(),
                     slime.GetComponent<SlimeMidbossVisual>(), slime.GetComponent<SlimeMidbossEnrage>(),
                     slime.GetComponent<EnemyAbility>() })
            component.GetType().GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(component, null);
        return slime;
    }

    private GameObject Create(string name)
    {
        var gameObject = new GameObject(name);
        SceneManager.MoveGameObjectToScene(gameObject, _scene);
        return gameObject;
    }
}

/// <summary>
/// 프리뷰 씬에서는 에이전트가 이동면에 연결되지 않으므로 이동을 수반하는 능력 검사는 별도 재생 환경에서 실행합니다.
/// </summary>
public sealed class EnemyAbilityPlayModeTests
{
    /// <summary>부상, 부분 회복, 비활성화, 복원과 사망을 반복해도 마지막 부상자가 있을 때만 검색이 필요한지 검사합니다.</summary>
    /// <returns>빈 씬을 재생하고 두 적의 회복 가능 상태를 같은 프레임에 바꿔 등록 누락과 중복을 확인합니다.</returns>
    [UnityTest]
    public IEnumerator HealSearch_TracksInjuriesAcrossLifecycleAndRestore()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();

        var candidates = typeof(EnemyHealth).GetProperty("HasHealableEnemies", BindingFlags.Static | BindingFlags.NonPublic);
        var restore = typeof(EnemyHealth).GetMethod("RestoreCheckpoint", BindingFlags.Instance | BindingFlags.NonPublic);
        bool HasInjuries() => (bool)candidates.GetValue(null);
        var a = new GameObject("First").AddComponent<EnemyHealth>();
        var b = new GameObject("Second").AddComponent<EnemyHealth>();
        a.Initialize();
        b.Initialize();
        Assert.That(HasInjuries(), Is.False);
        a.TakeDamage(3);
        a.TakeDamage(2);
        a.Heal(4);
        Assert.That(HasInjuries(), Is.True);
        b.TakeDamage(1);
        a.Heal(1);
        Assert.That(HasInjuries(), Is.True);
        b.enabled = false;
        Assert.That(HasInjuries(), Is.False);
        b.enabled = true;
        Assert.That(HasInjuries(), Is.True);
        b.Deactivate();
        Assert.That(HasInjuries(), Is.False);

        // 복원은 피해 이벤트를 발생시키지 않으며 비활성 상태에서는 다시 활성화될 때까지 대상이 아닙니다.
        b.gameObject.SetActive(false);
        restore.Invoke(b, new object[] { b.MaxHealth, 1, true });
        Assert.That(HasInjuries(), Is.False);
        b.gameObject.SetActive(true);
        Assert.That(HasInjuries(), Is.True);
        b.Initialize();
        Assert.That(HasInjuries(), Is.False);
        restore.Invoke(a, new object[] { a.MaxHealth, 1, false });
        Assert.That(HasInjuries(), Is.False);
        restore.Invoke(a, new object[] { a.MaxHealth, 1, true });
        Assert.That(HasInjuries(), Is.True);
        a.TakeDamage(1);
        Assert.That(HasInjuries(), Is.False);
        b.TakeDamage(1);
        Object.Destroy(b.gameObject);
        yield return null;
        Assert.That(HasInjuries(), Is.False);
    }

    /// <summary>회복 버섯이 빈 검색 뒤에도 검색 간격을 유지하고 사거리 안의 기존 대상을 잃을 때만 즉시 재선택하는지 검사합니다.</summary>
    /// <returns>실제 프리팹을 빈 씬에 배치하고 검색 시각만 조절해 프레임 속도의 영향을 배제합니다.</returns>
    [UnityTest]
    public IEnumerator HealSearch_PreservesTimingAndRetargetsOnLoss()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();

        var healer = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Prefabs/Enemies/Runtime/Support/PartyMushroom.prefab"), Vector3.zero, Quaternion.identity);
        var ability = healer.GetComponent<EnemyHealAbility>();
        var self = healer.GetComponent<EnemyHealth>();
        self.Initialize();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Enemies/Runtime/Melee/Slime.prefab");
        var near = Object.Instantiate(prefab, Vector3.right, Quaternion.identity).GetComponent<EnemyHealth>();
        var far = Object.Instantiate(prefab, Vector3.left * 2f, Quaternion.identity).GetComponent<EnemyHealth>();
        near.Initialize();
        far.Initialize();
        Physics2D.SyncTransforms();
        var deadline = typeof(EnemyHealAbility).GetField("_nextSearchTime", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.That(ability.CheckCondition(), Is.False);
        Assert.That((double)deadline.GetValue(ability), Is.EqualTo(Time.timeAsDouble + 0.2d).Within(0.0001d));
        far.TakeDamage(1);
        near.TakeDamage(1);
        Assert.That(ability.CheckCondition(), Is.False);
        deadline.SetValue(ability, 0d);
        Assert.That(ability.CheckCondition(), Is.True);
        Assert.That(ability.FacingTarget, Is.EqualTo(near.transform));

        // 더 가까운 적이 생겨도 기존 대상을 유지하고, 사거리 이탈과 완전 회복에는 즉시 반응해야 합니다.
        far.transform.position = Vector3.left * 0.5f;
        Physics2D.SyncTransforms();
        Assert.That(ability.CheckCondition(), Is.True);
        Assert.That(ability.FacingTarget, Is.EqualTo(near.transform));
        near.transform.position = Vector3.right * 30f;
        Physics2D.SyncTransforms();
        Assert.That(ability.CheckCondition(), Is.True);
        Assert.That(ability.FacingTarget, Is.EqualTo(far.transform));
        far.Heal(1);
        near.Heal(1);
        Assert.That(ability.CheckCondition(), Is.False);
        Assert.That(ability.FacingTarget, Is.Null);
        self.TakeDamage(1);
        deadline.SetValue(ability, 0d);
        Assert.That(ability.CheckCondition(), Is.False);
    }

    /// <summary>같은 적의 피격체가 여럿이어도 다른 부상자를 누락하지 않고 피격체를 옮기면 새 소속을 찾는지 검사합니다.</summary>
    /// <returns>실제 회복 버섯과 두 부상자를 빈 씬에 배치하고 한 프레임 안에서 피격체를 이동합니다.</returns>
    [UnityTest]
    public IEnumerator HealSearch_ResolvesDuplicateAndReparentedColliders()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();

        var healer = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Prefabs/Enemies/Runtime/Support/PartyMushroom.prefab"), Vector3.zero, Quaternion.identity);
        healer.GetComponent<EnemyHealth>().Initialize();
        var ability = healer.GetComponent<EnemyHealAbility>();
        var first = new GameObject("First").AddComponent<EnemyHealth>();
        var second = new GameObject("Second").AddComponent<EnemyHealth>();
        first.transform.position = Vector3.right * 2f;
        second.transform.position = Vector3.right;
        first.Initialize();
        second.Initialize();
        first.TakeDamage(1);
        second.TakeDamage(1);

        // 두 적 모두 부상 상태지만 처음에는 첫 번째 적만 피격체가 있습니다.
        var hit = new GameObject("HitBox");
        hit.layer = healer.transform.Find("HitBox").gameObject.layer;
        hit.transform.SetParent(first.transform, false);
        hit.AddComponent<BoxCollider2D>();
        hit.AddComponent<CircleCollider2D>();
        Physics2D.SyncTransforms();
        Assert.That(ability.CheckCondition(), Is.True);
        Assert.That(ability.FacingTarget, Is.EqualTo(first.transform));

        // 기존 피격체를 새 소유자에게 넘기고 이전 소유자를 완전히 회복시켜 즉시 재검색을 유도합니다.
        hit.transform.SetParent(second.transform, false);
        first.Heal(1);
        Physics2D.SyncTransforms();
        Assert.That(ability.CheckCondition(), Is.True);
        Assert.That(ability.FacingTarget, Is.EqualTo(second.transform));

        // 비활성화 후 다시 등록된 적도 동일한 피격체로 선택돼야 합니다.
        second.enabled = false;
        Assert.That(ability.CheckCondition(), Is.False);
        second.enabled = true;
        typeof(EnemyHealAbility).GetField("_nextSearchTime", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(ability, 0d);
        Assert.That(ability.CheckCondition(), Is.True);
        Assert.That(ability.FacingTarget, Is.EqualTo(second.transform));
    }

    /// <summary>검사 중 단언이 실패해도 재생을 종료해 다음 편집 모드 검사에 슬라임과 타깃이 남지 않도록 합니다.</summary>
    /// <returns>재생 중일 때만 편집 모드로 돌아갈 때까지 기다립니다.</returns>
    [UnityTearDown]
    public IEnumerator ExitPlayModeAfterTest()
    {
        if (Application.isPlaying)
            yield return new ExitPlayMode();
    }

    /// <summary>타깃 없이 능력을 한 번 사용하고, 쿨타임에도 조건이 유지되면 정지하며 조건이 풀릴 때만 추적을 재개하는지 검사합니다.</summary>
    /// <returns>빈 씬에서 재생 모드로 전환한 뒤 같은 프레임에 행동을 반복해 쿨타임 경과를 차단합니다.</returns>
    [UnityTest]
    public IEnumerator MovingController_UsesTargetlessAbilityAndMovesOnlyWhenConditionIsUnmet()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Prefabs/Enemies/Runtime/Melee/Slime.prefab");
        var enemy = Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
        var controller = enemy.GetComponent<MovingEnemyController>();
        var targeting = enemy.GetComponent<EnemyTargeting>();
        var body = enemy.GetComponent<Rigidbody2D>();
        var agent = enemy.GetComponent<NavMeshAgent>();
        var ability = enemy.AddComponent<EnemyAbilityTestProbe>();
        var references = new SerializedObject(controller);
        references.FindProperty("enemyAbility").objectReferenceValue = ability;
        references.ApplyModifiedPropertiesWithoutUndo();

        // 실제 경로를 먼저 열어 두어 처음부터 정지한 에이전트가 제동 검사에 통과하지 않도록 합니다.
        var target = new GameObject("Target");
        target.transform.position = enemy.transform.position + Vector3.right * 5f;
        using var navigation = new EnemyTestNavMesh(agent, target.transform.position);
        Assert.That(targeting.Target, Is.Null);

        // 프레임을 넘기지 않고 각 행동 직후의 물리 상태를 확인합니다. 단언이 실패해도 전역 시뮬레이션 설정은 복원합니다.
        var previousMode = Physics2D.simulationMode;
        try
        {
            Physics2D.simulationMode = SimulationMode2D.Script;
            AssertStopsWithOneActivation();
            AssertStopsWithOneActivation();

            // 타깃이 생겨도 발동 조건이 유지되면 쿨타임 중에 추적을 재개하지 않아야 합니다.
            targeting.SetTarget(target.transform);
            AssertStopsWithOneActivation();
        }
        finally
        {
            Physics2D.simulationMode = previousMode;
        }

        ability.Condition = false;
        controller.ExecuteBehavior();
        Assert.That(agent.isStopped, Is.False);
        Assert.That(ability.Activations, Is.EqualTo(1));

        void AssertStopsWithOneActivation()
        {
            agent.isStopped = false;
            controller.ExecuteBehavior();
            Assert.That(Physics2D.Simulate(Time.fixedDeltaTime), Is.True);
            Assert.That(ability.Activations, Is.EqualTo(1));
            Assert.That(agent.isStopped, Is.True);
            Assert.That(body.linearVelocity, Is.EqualTo(Vector2.zero));
        }
    }
}

internal sealed class EnemyTestNavMesh : System.IDisposable
{
    private readonly NavMeshAgent _agent;
    private readonly NavMeshData _data;
    private readonly NavMeshDataInstance _instance;

    public EnemyTestNavMesh(NavMeshAgent agent, Vector3 destination)
    {
        _agent = agent;
        Vector3 origin = agent.transform.position;
        Quaternion rotation = Quaternion.Euler(-90f, 0f, 0f);
        var sources = new List<NavMeshBuildSource>
        {
            new()
            {
                shape = NavMeshBuildSourceShape.Box,
                transform = Matrix4x4.TRS(origin + Vector3.forward * 0.5f, rotation, Vector3.one),
                size = new Vector3(30f, 1f, 30f)
            }
        };
        _data = NavMeshBuilder.BuildNavMeshData(NavMesh.GetSettingsByID(agent.agentTypeID), sources,
            new Bounds(Vector3.zero, new Vector3(32f, 4f, 32f)), origin, rotation);
        Assert.That(_data, Is.Not.Null);
        _instance = NavMesh.AddNavMeshData(_data);
        try
        {
            agent.enabled = true;
            Assert.That(agent.isOnNavMesh, Is.True);
            var path = new NavMeshPath();
            Assert.That(agent.CalculatePath(destination, path), Is.True);
            Assert.That(path.status, Is.EqualTo(NavMeshPathStatus.PathComplete));
            Assert.That(agent.SetPath(path), Is.True);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        _agent.enabled = false;
        _instance.Remove();
        Object.DestroyImmediate(_data);
    }
}

public sealed class EnemyAbilityTestProbe : EnemyAbility
{
    public bool Condition = true;
    public bool Succeeds = true;
    public int Activations;

    public override bool CheckCondition() => Condition;

    protected override bool Activate()
    {
        Activations++;
        return Succeeds;
    }
}

public sealed class EnemyAbilityDamageReceiver : MonoBehaviour, IDamageableTarget
{
    public int CurrentHealth { get; private set; } = 100;
    public int MaxHealth => 100;
    public bool IsDestroyed => CurrentHealth <= 0;

    public bool ApplyDamage(int damage)
    {
        CurrentHealth -= damage;
        return true;
    }
}

/// <summary>겹친 점액 지대의 감속 요청과 해제 횟수를 확인한다.</summary>
public sealed class SlimeAreaSlowProbe : MonoBehaviour, IMovementEffectReceiver
{
    public int AreaSets { get; private set; }
    public int AreaClears { get; private set; }
    public float LastSpeedMultiplier { get; private set; }

    public void SetAreaSlow(int sourceId, float speedMultiplier)
    {
        AreaSets++;
        LastSpeedMultiplier = speedMultiplier;
    }

    // 점액 지대가 이탈 즉시 해제할 수 없는 시간제 감속을 요청하면 테스트를 실패시킵니다.
    public void ApplySlow(float speedMultiplier, float duration) =>
        Assert.Fail("점액 지대는 시간제 감속을 요청하면 안 됩니다.");

    public void ClearAreaSlow(int sourceId) => AreaClears++;
    public bool TryApplyRoot(float durationSeconds, float immunityAfterRootSeconds) => false;
}
