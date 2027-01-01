// Unity EditMode에서 봄버 프리팹의 추적 대상과 주변 대상을 배치하고 발동 여부, 피해량, 제거 시점을 검사합니다.
// 시험용 대상은 타깃 선택을 차단하거나 치명 피해를 받아 타깃이 될 수 없게 된 순간에만 구독자에게 알립니다.
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Enemies.Targeting;
using TeamHJD.Game.FieldTurrets.Contracts;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.TestTools;

/// <summary>
/// 실제 봄버와 시험용 피격 대상을 사용해 자폭 사거리와 범위 피해가 일치하는지 검사합니다.
/// </summary>
public sealed class EnemyExplosionAbilityTests
{
    private readonly List<GameObject> _objects = new();
    private static readonly Vector3 Origin = new(10000f, 10000f, 0f);

    /// <summary>시험용 개체를 제거하고 이동 검사 중 단언이 실패한 경우에도 편집 모드로 복귀합니다.</summary>
    [UnityTearDown]
    public IEnumerator TearDown()
    {
        foreach (GameObject instance in _objects)
            if (instance != null)
                Object.DestroyImmediate(instance);

        _objects.Clear();
        if (Application.isPlaying)
            yield return new ExitPlayMode();
    }

    /// <summary>타깃 선택을 차단할 때 한 번만 알리고, 다시 선택을 허용한 뒤에는 치명 피해로도 한 번만 알리는지 검사합니다.</summary>
    [Test]
    public void TargetProbe_NotifiesOncePerLossOfTargetability()
    {
        var target = CreateTarget("Turret", Origin);
        int losses = 0;
        target.TargetabilityLost += lost =>
        {
            Assert.That(lost, Is.SameAs(target));
            Assert.That(lost.CanBeTargeted, Is.False);
            losses++;
        };

        target.Available = false;
        target.Available = false;
        Assert.That(losses, Is.EqualTo(1));

        target.Available = true;
        target.ApplyDamage(target.MaxHealth - 1);
        Assert.That(target.CanBeTargeted, Is.True);
        Assert.That(losses, Is.EqualTo(1));

        target.ApplyDamage(1);
        Assert.That(losses, Is.EqualTo(2));
        target.ApplyDamage(1);
        target.Available = false;
        target.Available = true;
        Assert.That(target.CanBeTargeted, Is.False);
        Assert.That(losses, Is.EqualTo(2));
    }

    [Test]
    public void BomberPrefab_UsesExplosionAbilityAndPreservesControllerReference()
    {
        GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Prefabs/Enemies/Runtime/Special/BomberSlime.prefab");

        Assert.That(prefab, Is.Not.Null);
        foreach (Component component in prefab.GetComponents<Component>())
            Assert.That(component, Is.Not.Null, "Bomber contains a missing script.");

        var ability = prefab.GetComponent<EnemyExplosionAbility>();
        Assert.That(ability, Is.Not.Null);
        Assert.That(prefab.GetComponent<EnemyCloseRangeAbility>(), Is.Null);
        Assert.That(prefab.GetComponents<EnemyAbility>().Length, Is.EqualTo(1));
        var settings = new SerializedObject(ability);
        var hitBox = prefab.transform.Find("HitBox").GetComponent<CapsuleCollider2D>();
        Assert.That(settings.FindProperty("_bodyCollider").objectReferenceValue, Is.EqualTo(hitBox));
        Assert.That(hitBox.isTrigger, Is.True);
        var controller = new SerializedObject(prefab.GetComponent<MovingEnemyController>());
        Assert.That(controller.FindProperty("enemyAbility").objectReferenceValue,
            Is.EqualTo(ability));
    }

    [TestCase("Down")]
    [TestCase("Left")]
    [TestCase("Right")]
    [TestCase("Up")]
    public void BomberAttackClip_ReportsCompletionAtEnd(string direction)
    {
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(
            $"Assets/Art/Animations/Enemies/Runtime/Special/BomberSlime/Attack/BomberSlime_{direction}Attack.anim");

        Assert.That(clip, Is.Not.Null);
        Assert.That(clip.isLooping, Is.False);
        AnimationEvent[] events = AnimationUtility.GetAnimationEvents(clip);
        Assert.That(events.Length, Is.EqualTo(1));
        Assert.That(events[0].functionName, Is.EqualTo("OnExplosionAnimationFinished"));
        Assert.That(events[0].time, Is.EqualTo(clip.length).Within(0.001f));
    }

    /// <summary>발 콜라이더가 겹쳐도 발 피벗이 반경 밖이면 주변 타깃만으로 자폭하지 않는지 확인합니다.</summary>
    /// <param name="distance">폭발 중심에서 발 피벗까지의 월드 거리입니다. 1.2에서는 기존 표면 간격 조건도 충족합니다.</param>
    /// <param name="shouldExplode">경계를 포함해 발동과 피해가 함께 발생해야 하는지 나타냅니다.</param>
    [TestCase(0.8f, true)]
    [TestCase(1f, true)]
    [TestCase(1.01f, false)]
    [TestCase(1.2f, false)]
    public void Bomber_UsesSameFootBoundaryForActivationAndDamage(float distance, bool shouldExplode)
    {
        var ability = CreateBomber(out Vector3 center);
        var targeting = ability.GetComponent<EnemyTargeting>();
        // 실제 발과 상체, 감지 트리거를 모두 포함하고 PlayerInfo까지 피해가 전달되는지 검사합니다.
        var playerPrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab");
        var player = Object.Instantiate(playerPrefab, center + Vector3.right * distance, Quaternion.identity);
        _objects.Add(player);
        var health = player.GetComponent<PlayerInfo>();
        InvokeAwake(health);
        InvokeAwake(player.GetComponent<PlayerTargetableAdapter>());
        var nearby = CreatePlayer(center + Vector3.up * 0.6f);
        var outside = CreatePlayer(center + Vector3.left * 1.01f);
        var detectorOnly = CreatePlayer(center + Vector3.up * 4f);
        targeting.SetTarget(player.transform);
        Physics2D.SyncTransforms();

        Assert.That(targeting.Target, Is.EqualTo(player.transform));
        Assert.That(ability.IsInRange(targeting.TargetColliders), Is.EqualTo(shouldExplode));
        Assert.That(ability.CheckCondition(), Is.EqualTo(shouldExplode));
        Assert.That(ability.TryUse(), Is.EqualTo(shouldExplode));
        Assert.That(ability.IsExecuting, Is.EqualTo(shouldExplode));
        Assert.That(health.CurrentHealth, Is.EqualTo(health.MaxHealth - (shouldExplode ? 20 : 0)));
        Assert.That(nearby.CurrentHealth, Is.EqualTo(shouldExplode ? 80 : 100));
        Assert.That(outside.CurrentHealth, Is.EqualTo(100));
        Assert.That(detectorOnly.CurrentHealth, Is.EqualTo(100));
    }

    /// <summary>폭발 반경만 늘리면 기존 사거리 밖의 타깃도 새 경계에서 자폭과 피해 판정을 함께 받습니다.</summary>
    [Test]
    public void Bomber_ExplosionRadiusControlsBothChaseAndDamage()
    {
        var ability = CreateBomber(out Vector3 center);
        var player = CreatePlayer(center + Vector3.up * 1.5f);
        ability.GetComponent<EnemyTargeting>().SetTarget(player.transform);
        Physics2D.SyncTransforms();
        Assert.That(ability.CheckCondition(), Is.False);

        var settings = new SerializedObject(ability);
        settings.FindProperty("explosionRadius").floatValue = 1.5f;
        settings.ApplyModifiedPropertiesWithoutUndo();
        Assert.That(ability.CheckCondition(), Is.True);
        Assert.That(ability.TryUse(), Is.True);
        Assert.That(player.CurrentHealth, Is.EqualTo(80));
    }

    /// <summary>발 피벗은 안에 있지만 발 콜라이더가 닿지 않으면 상체나 감지 트리거만으로 발동하거나 피해를 주지 않습니다.</summary>
    [Test]
    public void Bomber_RequiresOverlappingFeetEvenWhenPivotIsInside()
    {
        var ability = CreateBomber(out Vector3 center);
        var player = CreatePlayer(center);
        player.GetComponent<BoxCollider2D>().offset = Vector2.right * 2f;
        var upperBody = Create("UpperBody", center);
        upperBody.transform.SetParent(player.transform);
        upperBody.layer = LayerMask.NameToLayer("PlayerHurtbox");
        upperBody.AddComponent<BoxCollider2D>();
        var turret = CreateTarget("Turret", center + Vector3.left * 1.4f);
        turret.GetComponent<BoxCollider2D>().isTrigger = true;
        var targeting = ability.GetComponent<EnemyTargeting>();
        targeting.SetTarget(player.transform);
        Physics2D.SyncTransforms();
        Assert.That(ability.TryUse(), Is.False);

        // 터렛은 중심이 밖이어도 트리거가 겹치면 발동하며, 같은 원 안의 플레이어도 발 조건을 다시 검사합니다.
        targeting.SetTarget(turret.transform);
        Assert.That(ability.TryUse(), Is.True);
        Assert.That(turret.CurrentHealth, Is.EqualTo(80));
        Assert.That(player.CurrentHealth, Is.EqualTo(100));
    }

    /// <summary>컨트롤러의 거리 검사 후 타깃이 벗어나면 주변 대상이 남아도 자폭을 취소하고 재시도를 허용합니다.</summary>
    [Test]
    public void Bomber_RechecksAssignedTargetBeforeCommittingExplosion()
    {
        var ability = CreateBomber(out Vector3 center);
        var turret = CreateTarget("Turret", center);
        var nearby = CreatePlayer(center);
        ability.GetComponent<EnemyTargeting>().SetTarget(turret.transform);
        Physics2D.SyncTransforms();
        Assert.That(ability.CheckCondition(), Is.True);

        turret.transform.position = center + Vector3.right * 1.6f;
        Physics2D.SyncTransforms();
        Assert.That(ability.TryUse(conditionAlreadyChecked: true), Is.False);
        Assert.That(ability.IsExecuting, Is.False);
        Assert.That(ability.CheckCondition(), Is.False);
        Assert.That(nearby.CurrentHealth, Is.EqualTo(100));
        Assert.That(turret.CurrentHealth, Is.EqualTo(100));

        turret.transform.position = center;
        Physics2D.SyncTransforms();
        Assert.That(ability.TryUse(), Is.True);
        Assert.That(turret.CurrentHealth, Is.EqualTo(80));
        Assert.That(nearby.CurrentHealth, Is.EqualTo(80));
    }

    [Test]
    public void Explosion_DamagesInterfaceTargetsOnceAndRequestsRemovalOnlyAfterAnimation()
    {
        GameObject enemy = Create("Bomber", Origin);
        enemy.AddComponent<BoxCollider2D>();
        enemy.AddComponent<CapsuleCollider2D>().isTrigger = true;
        var health = enemy.AddComponent<EnemyHealth>();
        health.Initialize();
        var targeting = enemy.AddComponent<EnemyTargeting>();
        var ability = enemy.AddComponent<EnemyExplosionAbility>();
        InvokeAwake(ability);

        var primary = CreateTarget("Primary", Origin + Vector3.right * 1.1f);
        GameObject extraCollider = new("ExtraCollider");
        extraCollider.transform.SetParent(primary.transform, false);
        extraCollider.AddComponent<CircleCollider2D>();
        var nearby = CreateTarget("Nearby", Origin + Vector3.up * 0.8f);
        var distant = CreateTarget("Distant", Origin + Vector3.right * 3f);
        var invalid = CreateTarget("Invalid", Origin + Vector3.left * 0.5f);
        invalid.Available = false;
        targeting.SetTarget(primary.transform);
        Physics2D.SyncTransforms();

        int removals = 0;
        int deaths = 0;
        ability.RemovalRequested += () => removals++;
        health.Died += _ => deaths++;

        Assert.That(ability.CheckCondition(), Is.True);
        Assert.That(ability.TryUse(), Is.True);
        Assert.That(primary.CurrentHealth, Is.EqualTo(80));
        Assert.That(nearby.CurrentHealth, Is.EqualTo(80));
        Assert.That(distant.CurrentHealth, Is.EqualTo(100));
        Assert.That(invalid.CurrentHealth, Is.EqualTo(100));
        Assert.That(ability.IsExecuting, Is.True);
        Assert.That(ability.TryUse(), Is.False);
        Assert.That(primary.CurrentHealth, Is.EqualTo(80));
        Assert.That(removals, Is.Zero);

        health.TakeDamage(health.MaxHealth);
        Assert.That(deaths, Is.Zero);
        ability.OnExplosionAnimationFinished();
        ability.OnExplosionAnimationFinished();
        Assert.That(removals, Is.EqualTo(1));
        Assert.That(deaths, Is.Zero);
    }

    [Test]
    public void Explosion_UsesTriggerCapsuleForActivationAndBlastCenter()
    {
        GameObject enemy = Create("Bomber", Origin);
        enemy.AddComponent<BoxCollider2D>();
        var hitBox = Create("HitBox", Origin);
        hitBox.transform.SetParent(enemy.transform);
        var body = hitBox.AddComponent<CapsuleCollider2D>();
        body.isTrigger = true;
        body.direction = CapsuleDirection2D.Horizontal;
        body.offset = new Vector2(0f, -0.8f);
        body.size = new Vector2(0.4f, 0.2f);
        var targeting = enemy.AddComponent<EnemyTargeting>();
        var ability = enemy.AddComponent<EnemyExplosionAbility>();
        InvokeAwake(ability);

        var target = CreateTarget("Target", Origin + Vector3.down * 1.6f);
        targeting.SetTarget(target.transform);
        Physics2D.SyncTransforms();

        Vector2 closestPoint = target.GetComponent<Collider2D>()
            .ClosestPoint(enemy.transform.position);
        Assert.That(Vector2.Distance(enemy.transform.position, closestPoint),
            Is.GreaterThan(1f), "루트 피벗을 중심으로 검사하면 타깃이 제외되는 배치입니다.");
        Assert.That(ability.CheckCondition(), Is.True);
        Assert.That(ability.TryUse(), Is.True);
        Assert.That(target.CurrentHealth, Is.EqualTo(80));
    }

    /// <summary>폭발 상태를 복원하면 타깃이 여전히 범위에 있어도 피해를 다시 적용하지 않습니다.</summary>
    [Test]
    public void Bomber_RestoredExplosionCannotDamageAgain()
    {
        var ability = CreateBomber(out Vector3 center);
        var player = CreatePlayer(center);
        ability.GetComponent<EnemyTargeting>().SetTarget(player.transform);
        Physics2D.SyncTransforms();
        ability.RestoreCheckpointExplosion(true, false);
        Assert.That(ability.IsExecuting, Is.True);
        Assert.That(ability.TryUse(), Is.False);
        Assert.That(player.CurrentHealth, Is.EqualTo(100));
    }

    /// <summary>실제 에이전트가 반경 밖에서는 추적하고 진입 시 자폭한 뒤에는 계속 정지하는지 검사합니다.</summary>
    /// <returns>편집 모드에서는 에이전트가 이동면에 연결되지 않으므로 빈 씬에서 플레이 모드로 전환합니다.</returns>
    [UnityTest]
    public IEnumerator MovingController_ChasesUntilInRangeAndRemainsStoppedDuringExplosion()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();

        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Prefabs/Enemies/Runtime/Special/BomberSlime.prefab");
        var enemy = Object.Instantiate(prefab, Vector3.zero, Quaternion.identity);
        _objects.Add(enemy);
        var controller = enemy.GetComponent<MovingEnemyController>();
        var ability = enemy.GetComponent<EnemyExplosionAbility>();
        var agent = enemy.GetComponent<NavMeshAgent>();
        Physics2D.SyncTransforms();
        Vector3 center = enemy.transform.Find("HitBox").GetComponent<CapsuleCollider2D>().bounds.center;
        var target = CreatePlayer(center + Vector3.right * 1.2f);
        enemy.GetComponent<EnemyTargeting>().SetTarget(target.transform);
        Physics2D.SyncTransforms();
        using var navigation = new EnemyTestNavMesh(agent, target.transform.position);
        agent.isStopped = true;
        controller.ExecuteBehavior();
        Assert.That(agent.isStopped, Is.False);
        Assert.That(ability.IsExecuting, Is.False);

        target.transform.position = center + Vector3.right * 0.9f;
        Physics2D.SyncTransforms();
        controller.ExecuteBehavior();
        Assert.That(agent.isStopped, Is.True);
        Assert.That(ability.IsExecuting, Is.True);
        Assert.That(target.CurrentHealth, Is.EqualTo(80));

        // 타깃이 멀어지고 이동이 외부에서 재개되더라도 폭발 중에는 다시 제동해야 합니다.
        target.transform.position = center + Vector3.right * 10f;
        Physics2D.SyncTransforms();
        agent.isStopped = false;
        controller.ExecuteBehavior();
        Assert.That(agent.isStopped, Is.True);
    }

    [Test]
    public void QueenGel_UsesFootPivotForSplashAndKeepsDirectAndFacilityHits()
    {
        const float radius = .75f;
        const int damage = 12;
        var asset = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Prefabs/Enemies/Runtime/Projectile/SlimeQueenGel.prefab");
        var source = (GameObject)PrefabUtility.InstantiatePrefab(asset);
        _objects.Add(source);
        source.transform.position = Origin;
        Physics2D.SyncTransforms();
        Vector3 center = Origin;
        EnemyExplosionTargetProbe PlayerAt(float distance) => CreatePlayer(center + Vector3.right * distance);
        var edge = PlayerAt(radius);
        var outside = PlayerAt(radius + .01f);
        var detectorOnly = PlayerAt(radius + 4f);
        var direct = PlayerAt(radius + .2f);
        var turret = CreateTarget("Turret", center + Vector3.left * (radius + .2f));
        turret.GetComponent<BoxCollider2D>().isTrigger = true;
        Physics2D.SyncTransforms();
        const BindingFlags hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        var projectile = source.GetComponent<EnemyExplosionProjectile>();
        typeof(EnemyDamageProjectile).GetField("_projectileDamage", hidden).SetValue(projectile, damage);
        typeof(EnemyExplosionProjectile).GetMethod("OnHit", hidden).Invoke(projectile, new object[] { direct });
        Assert.That(edge.CurrentHealth, Is.EqualTo(100 - damage));
        Assert.That(outside.CurrentHealth, Is.EqualTo(100));
        Assert.That(detectorOnly.CurrentHealth, Is.EqualTo(100));
        Assert.That(direct.CurrentHealth, Is.EqualTo(100 - damage));
        Assert.That(turret.CurrentHealth, Is.EqualTo(100 - damage));
    }

    /// <summary>실제 프리팹의 방향별 몸통 위치를 기준으로 시험 대상을 배치할 수 있게 초기화합니다.</summary>
    /// <param name="center">물리 동기화 후 읽은 HitBox의 월드 중심입니다.</param>
    /// <returns>에디터에서 Awake를 호출한 봄버의 자폭 능력입니다.</returns>
    private EnemyExplosionAbility CreateBomber(out Vector3 center)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Prefabs/Enemies/Runtime/Special/BomberSlime.prefab");
        var enemy = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
        _objects.Add(enemy);
        enemy.transform.position = Origin;
        var ability = enemy.GetComponent<EnemyExplosionAbility>();
        InvokeAwake(ability);
        Physics2D.SyncTransforms();
        center = enemy.transform.Find("HitBox").GetComponent<CapsuleCollider2D>().bounds.center;
        return ability;
    }

    /// <summary>실제 플레이어처럼 발 레이어에 일반 콜라이더와 넓은 감지 트리거를 함께 둡니다.</summary>
    /// <param name="position">발 피벗을 배치할 월드 좌표입니다.</param>
    /// <returns>폭발 전후의 체력을 읽을 수 있는 시험용 플레이어입니다.</returns>
    private EnemyExplosionTargetProbe CreatePlayer(Vector3 position)
    {
        var player = CreateTarget("Player", position);
        player.TargetType = TargetType.Player;
        player.gameObject.layer = LayerMask.NameToLayer("PlayerFeetBox");
        var sensor = player.gameObject.AddComponent<CircleCollider2D>();
        sensor.radius = 4.5f;
        sensor.isTrigger = true;
        return player;
    }

    private GameObject Create(string name, Vector3 position)
    {
        var instance = new GameObject(name);
        instance.transform.position = position;
        _objects.Add(instance);
        return instance;
    }

    private EnemyExplosionTargetProbe CreateTarget(string name, Vector3 position)
    {
        GameObject instance = Create(name, position);
        instance.AddComponent<BoxCollider2D>();
        return instance.AddComponent<EnemyExplosionTargetProbe>();
    }

    private static void InvokeAwake(MonoBehaviour component)
    {
        component.GetType().GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(component, null);
    }
}

/// <summary>폭발 피해 검사에서 타깃 선택 가능 여부와 체력을 관리하고 타깃 상실을 구독자에게 알립니다.</summary>
public sealed class EnemyExplosionTargetProbe : MonoBehaviour, ITargetable, IDamageableTarget
{
    public event System.Action<ITargetable> TargetabilityLost;

    private bool _available = true;

    /// <summary>테스트에서 체력과 별개로 타깃 선택을 허용할지 지정합니다.</summary>
    public bool Available
    {
        get => _available;
        set
        {
            bool wasTargetable = CanBeTargeted;
            _available = value;
            NotifyIfTargetabilityLost(wasTargetable);
        }
    }

    public Transform TargetTransform => transform;
    public TargetType TargetType { get; set; } = global::TargetType.Turret;
    public int MaxAttackers => 10;
    public int AssignedAttackerCount { get; private set; }
    public float HealthRatio => CurrentHealth / (float)MaxHealth;
    public float FirepowerRatio => 0f;
    public bool CanBeTargeted => Available && !IsDestroyed;
    public int CurrentHealth { get; private set; } = 100;
    public int MaxHealth => 100;
    public bool IsDestroyed => CurrentHealth <= 0;

    /// <summary>테스트용 타깃의 한도 안에서 요청 인원 전체를 배정한다.</summary>
    public bool TryAssignAttackers(int count)
    {
        if (!CanBeTargeted || count <= 0 ||
            count > MaxAttackers - AssignedAttackerCount)
        {
            return false;
        }

        AssignedAttackerCount += count;
        return true;
    }

    /// <summary>테스트 호출자가 배정했던 인원을 반환한다.</summary>
    public void UnassignAttackers(int count)
    {
        if (count <= 0)
            return;

        AssignedAttackerCount = Mathf.Max(0, AssignedAttackerCount - count);
    }

    /// <summary>피해를 반영한 뒤 타깃이 될 수 없게 되면 구독자에게 알립니다.</summary>
    /// <param name="damage">현재 체력에서 차감할 피해량입니다.</param>
    /// <returns>시험용 대상에 피해를 반영하면 참을 반환합니다.</returns>
    public bool ApplyDamage(int damage)
    {
        bool wasTargetable = CanBeTargeted;
        CurrentHealth -= damage;
        NotifyIfTargetabilityLost(wasTargetable);
        return true;
    }

    /// <summary>이미 선택할 수 없는 대상에 추가로 상태 변화가 생겨도 같은 상실을 중복 통지하지 않습니다.</summary>
    /// <param name="wasTargetable">선택 허용 여부나 체력이 변경되기 직전에 타깃으로 선택할 수 있었는지 나타냅니다.</param>
    private void NotifyIfTargetabilityLost(bool wasTargetable)
    {
        if (wasTargetable && !CanBeTargeted)
            TargetabilityLost?.Invoke(this);
    }
}
