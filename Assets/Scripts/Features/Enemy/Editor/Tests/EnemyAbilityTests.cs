using NUnit.Framework;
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

/// <summary>
/// 공통 능력의 발동 조건, 쿨타임, 근접 피해, 범위 효과 대상 판정과 기준 프리팹 설정을 검사합니다.
/// </summary>
public sealed class EnemyAbilityTests
{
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

    [Test]
    public void MovingController_UsesTargetlessAbilityAndMovesOnlyWhenConditionIsUnmet()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Prefabs/Enemies/Runtime/Melee/Slime.prefab");
        var enemy = (GameObject)PrefabUtility.InstantiatePrefab(prefab, _scene);
        var controller = enemy.GetComponent<MovingEnemyController>();
        var movement = enemy.GetComponent<EnemyMovement>();
        var animation = enemy.GetComponent<EnemyAnimation>();
        var body = enemy.GetComponent<Rigidbody2D>();
        var agent = enemy.GetComponent<NavMeshAgent>();
        var ability = enemy.AddComponent<EnemyAbilityTestProbe>();

        typeof(MovingEnemyController).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(controller, null);
        typeof(EnemyMovement).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(movement, null);
        typeof(EnemyAnimation).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(animation, null);
        enemy.GetComponent<Animator>().Rebind();
        var references = new SerializedObject(controller);
        references.FindProperty("enemyAbility").objectReferenceValue = ability;
        references.ApplyModifiedPropertiesWithoutUndo();

        Assert.That(enemy.GetComponent<EnemyTargeting>().Target, Is.Null);
        controller.ExecuteBehavior();
        _scene.GetPhysicsScene2D().Simulate(Time.fixedDeltaTime);
        Assert.That(ability.Activations, Is.EqualTo(1));
        Assert.That(body.linearVelocity, Is.EqualTo(Vector2.zero));

        controller.ExecuteBehavior();
        _scene.GetPhysicsScene2D().Simulate(Time.fixedDeltaTime);
        Assert.That(ability.Activations, Is.EqualTo(1));
        Assert.That(body.linearVelocity, Is.EqualTo(Vector2.zero));

        ability.Condition = false;
        GameObject target = Create("Target");
        target.transform.position = enemy.transform.position + Vector3.right * 5f;
        enemy.GetComponent<EnemyTargeting>().SetTarget(target.transform);
        using var navigation = new EnemyTestNavMesh(agent, target.transform.position);
        agent.isStopped = true;
        controller.ExecuteBehavior();
        Assert.That(agent.isStopped, Is.False);
        Assert.That(ability.Activations, Is.EqualTo(1));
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

    [TestCase("Assets/Prefabs/Enemies/Base/MeleeEnemy.prefab", 0.4f)]
    [TestCase("Assets/Prefabs/Enemies/Runtime/Melee/Slime.prefab", 1f)]
    [TestCase("Assets/Prefabs/Enemies/Runtime/Slime.prefab", 1f)]
    [TestCase("Assets/Prefabs/Enemies/Testing/SlimeTest.prefab", 0.4f)]
    public void PrefabMigration_PreservesReferencesAndAttackSettings(string path, float expectedRange)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
        Assert.That(prefab, Is.Not.Null);
        foreach (Component component in prefab.GetComponents<Component>())
            Assert.That(component, Is.Not.Null, path + " contains a missing script.");

        var ability = prefab.GetComponent<EnemyCloseRangeAbility>();
        var controller = prefab.GetComponent<MovingEnemyController>();
        Assert.That(ability, Is.Not.Null);
        Assert.That(controller, Is.Not.Null);
        Assert.That(new SerializedObject(controller).FindProperty("enemyAbility").objectReferenceValue,
            Is.EqualTo(ability));

        var settings = new SerializedObject(ability);
        Assert.That(settings.FindProperty("activationRange").floatValue, Is.EqualTo(expectedRange).Within(0.0001f));
        Assert.That(settings.FindProperty("cooldown").floatValue, Is.EqualTo(1f));
        Assert.That(settings.FindProperty("attackDamage").intValue, Is.EqualTo(5));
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

    private GameObject Create(string name)
    {
        var gameObject = new GameObject(name);
        SceneManager.MoveGameObjectToScene(gameObject, _scene);
        return gameObject;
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

    public void ClearAreaSlow(int sourceId) => AreaClears++;
    public bool TryApplyRoot(float durationSeconds, float immunityAfterRootSeconds) => false;
}
