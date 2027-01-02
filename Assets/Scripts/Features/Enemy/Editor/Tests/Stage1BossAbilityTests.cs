using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.Infrastructure;
using TeamHJD.Game.Presentation.Scene;
using Unity.Collections;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

public sealed class Stage1BossAbilityTests
{
    private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
    private Scene _scene;
    private GameObject _boss;
    private BossChargeAbility _charge;
    private BossStompAbility _stomp;
    private BossSkillNetworkView _view;

    [SetUp]
    public void SetUp()
    {
        _scene = EditorSceneManager.NewPreviewScene();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Enemies/Runtime/Boss/Stage1Boss.prefab");
        _boss = (GameObject)PrefabUtility.InstantiatePrefab(prefab, _scene);
        _boss.transform.position = Vector3.zero;
        _boss.GetComponent<EnemyHealth>().Initialize();
        _view = _boss.GetComponent<BossSkillNetworkView>();
        _charge = _boss.GetComponent<BossChargeAbility>();
        _stomp = _boss.GetComponent<BossStompAbility>();
        foreach (var component in new MonoBehaviour[] { _view, _boss.GetComponent<BossGroundRuptureVisual>(),
                     _boss.GetComponent<BossDamageRule>(), _charge, _stomp, _boss.GetComponent<BossApproachAbility>(),
                     _boss.GetComponent<BossCloseRangeAbility>(), _boss.GetComponent<Stage1BossController>() })
            Call(component, "Awake");
    }

    /// <summary>되치기를 제거해도 호스트와 클라이언트가 해석하는 기존 모션 번호가 유지되는지 확인합니다.</summary>
    [Test]
    public void BossSkill_PreservesNetworkIdsAfterMeleeCleanup()
    {
        var skills = new[] { BossSkill.Roar, BossSkill.Stomp, BossSkill.Cleave, BossSkill.Slam,
            BossSkill.FissureSlam, BossSkill.RangedSlam, BossSkill.RetreatSlam, BossSkill.FanSlam };
        Assert.That(skills.Select(skill => (byte)skill), Is.EqualTo(new byte[] { 0, 1, 2, 4, 5, 6, 7, 8 }));
        Assert.That(System.Enum.IsDefined(typeof(BossSkill), (byte)3), Is.False);
    }

    [TearDown]
    public void TearDown() => EditorSceneManager.ClosePreviewScene(_scene);

    /// <summary>
    /// 포효 시 한 자리만 남으면 좌우 간격 없이 보스 정면에 생성됩니다. 이때도 보행면 보정으로
    /// 0.5유닛 가까워진 트렌트가 보스와 겹치지 않고, 회피 우선순위는 보스가 높아야 합니다.
    /// </summary>
    [Test]
    public void Roar_LastTreantLeavesRoomForBothAgentsAfterProjection()
    {
        var treant = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Enemies/Runtime/Melee/Treant.prefab");
        var generator = _boss.GetComponent<EnemySummonGenerator>();
        var bossAgent = _boss.GetComponent<UnityEngine.AI.NavMeshAgent>();
        var treantAgent = treant.GetComponent<UnityEngine.AI.NavMeshAgent>();
        float minimum = (float)typeof(EnemySummonGenerator).GetMethod("GetMinimumSummonDistance", Hidden)
            .Invoke(generator, new object[] { treant });
        float distance = new SerializedObject(generator).FindProperty("spawnDistance").floatValue;
        var point = (Vector3)typeof(EnemySummonGenerator).GetMethod("GetSpawnPosition", Hidden)
            .Invoke(generator, new object[] { null, 0, 1, 6.5f, distance });
        Assert.That(bossAgent.avoidancePriority, Is.LessThan(treantAgent.avoidancePriority));
        Assert.That(minimum, Is.GreaterThanOrEqualTo(bossAgent.radius * _boss.transform.lossyScale.x
            + treantAgent.radius * treant.transform.lossyScale.x));
        Assert.That(point.x, Is.EqualTo(0f).Within(.001f));
        Assert.That(-point.y - .5f, Is.GreaterThanOrEqualTo(minimum));
    }

    /// <summary>반복 포효의 네 방향 모두 몸을 꺼낼 시간을 확보한 뒤 종료 이벤트보다 먼저 소환하는지 확인합니다.</summary>
    [Test]
    public void Roar_ReleasesAfterTreantsFinishEmergingInEveryDirection()
    {
        var controller = (UnityEditor.Animations.AnimatorController)_boss.GetComponent<Animator>().runtimeAnimatorController;
        var roar = controller.layers[0].stateMachine.states.Single(child => child.state.name == "Roar").state;
        var directions = (UnityEditor.Animations.BlendTree)roar.motion;
        Assert.That(directions.children.Length, Is.EqualTo(4));
        foreach (var direction in directions.children)
        {
            var clip = (AnimationClip)direction.motion;
            var events = AnimationUtility.GetAnimationEvents(clip);
            var release = events.Single(e => e.functionName == nameof(EnemySummonAbility.OnSummonAnimationEvent));
            var finish = events.Single(e => e.functionName == nameof(EnemySummonAbility.OnSummonAnimationFinished));
            // 소환 직전에 한 번 포자를 방출하고, 네 방향 모두 회복 기호가 없는 본체 시트에서 자세를 선택해야 합니다.
            var spores = events.Single(e => e.functionName == nameof(Stage1BossController.PlaySummonRoarSpores));
            Assert.That(spores.time, Is.LessThan(release.time), clip.name);
            var binding = AnimationUtility.GetObjectReferenceCurveBindings(clip).Single(b => b.propertyName == "m_Sprite");
            Assert.That(AnimationUtility.GetObjectReferenceCurve(clip, binding)
                .All(key => key.value is Sprite pose && pose.texture.name == "Mushroom_Treant_Move"), Is.True, clip.name);
            float releaseSeconds = release.time / (roar.speed * direction.timeScale);
            Assert.That(releaseSeconds, Is.EqualTo(1f).Within(.001f), clip.name);
            Assert.That(release.time, Is.LessThan(finish.time), clip.name);
        }
    }

    /// <summary>방출 전후에 예고한 발 위치를 유지하고, 남은 한 자리와 포효 취소에 맞춰 임시 표시를 정리하는지 확인합니다.</summary>
    [Test]
    public void PhaseTwoTreants_KeepFootPositionsAndClearUnusedRenderers()
    {
        var first = new Vector3(-3.25f, -5.5f, 0f);
        var second = new Vector3(3.25f, -5.5f, 0f);
        var view = new SerializedObject(_view);
        var renderers = view.FindProperty("treantEmergenceRenderers");
        Assert.That(renderers.arraySize, Is.EqualTo(4));
        var positions = new FixedList64Bytes<Vector3> { first, second };
        var left = (SpriteRenderer)renderers.GetArrayElementAtIndex(0).objectReferenceValue;
        var right = (SpriteRenderer)renderers.GetArrayElementAtIndex(1).objectReferenceValue;

        // 첫 트렌트가 0.35초에 팔을 짚을 때 두 번째는 두 장 뒤에 있어야 합니다.
        Call(_view, "DrawTreantEmergence", .35f, false, positions);
        Assert.That(left.sprite.name, Is.EqualTo("Treant_DigOut_10"));
        Assert.That(right.sprite.name, Is.EqualTo("Treant_DigOut_08"));

        // 방출 직전의 마지막 자세와 방출 직후의 첫 흙 프레임이 같은 위치에서 이어져야 합니다.
        Call(_view, "DrawTreantEmergence", .99f, false, positions);
        Assert.That(left.enabled && right.enabled, Is.True);
        Assert.That(left.sprite.name, Is.EqualTo("Treant_DigOut_19"));
        Assert.That(right.sprite, Is.SameAs(left.sprite));
        Assert.That(left.sortingLayerName, Is.EqualTo("Entities"));
        Assert.That(Vector3.Distance(right.transform.position, second), Is.LessThan(0.001f));
        _boss.transform.position = Vector3.right;
        Call(_view, "DrawTreantEmergence", 0f, true, positions);
        Assert.That(left.sprite.name, Is.EqualTo("Treant_DigOut_20"));
        Assert.That(left.sortingLayerName, Is.EqualTo("Default"));
        Assert.That(Vector3.Distance(left.transform.position, first), Is.LessThan(0.001f));
        Assert.That(Vector3.Distance(right.transform.position, second), Is.LessThan(0.001f));

        // 한 자리만 남은 다음 포효에서는 지난 소환의 두 번째 몸이 다시 나타나지 않아야 합니다.
        Call(_view, "DrawTreantEmergence", 0f, false, new FixedList64Bytes<Vector3> { first });
        Assert.That(left.enabled, Is.True);
        Assert.That(right.enabled, Is.False);
        Call(_view, "ClearAttackVisuals");
        Assert.That(left.enabled || right.enabled, Is.False);
    }

    /// <summary>시트의 투명 여백은 무시하고 플레이어 앞에서 몸통이 겹칠 때에만 흐려져야 합니다.</summary>
    [Test]
    public void TreantOpacity_IgnoresTransparentPaddingAndBackground()
    {
        var treant = _boss.transform;
        treant.localScale = Vector3.one * 12f;
        var player = Player(Vector2.right * 6.5f + Vector2.up * 2f);
        if (!player.TryGetComponent<SpriteRenderer>(out var body)) body = player.gameObject.AddComponent<SpriteRenderer>();
        body.sprite = ((Sprite[])typeof(Stage1BossController).GetField("breathFrames", Hidden).GetValue(_boss.GetComponent<Stage1BossController>()))[0];
        Assert.That(body.sprite, Is.Not.Null);
        var method = typeof(Stage1BossController).GetMethod("GetTreantOpacity", BindingFlags.Static | BindingFlags.NonPublic);
        float Opacity(float height = 44f) => (float)method.Invoke(null, new object[] { treant, body, height });
        Assert.That(Opacity(), Is.EqualTo(1f));
        player.transform.position = Vector2.down;
        Assert.That(Opacity(), Is.EqualTo(1f));
        player.transform.position = Vector2.up * 3f;
        Assert.That(Opacity(12f), Is.EqualTo(1f));
        Assert.That(Opacity(), Is.EqualTo(.28f).Within(.001f));
    }

    /// <summary>포위 소환 네 곳에서 몸을 꺼낸 뒤 같은 자리에 흙만 남고, 다음 포효에 배정되지 않은 표시는 사라집니다.</summary>
    [Test]
    public void PhaseThreeTreants_KeepAllFourPositionsAndClearUnusedSlots()
    {
        var positions = new FixedList64Bytes<Vector3>
        {
            new(13.25f, 6.5f), new(13.25f, -6.5f), new(6.75f, 6.5f), new(6.75f, -6.5f)
        };
        var layers = (SpriteRenderer[])typeof(BossSkillNetworkView)
            .GetField("treantEmergenceRenderers", Hidden).GetValue(_view);
        Assert.That(layers.Distinct().Count(), Is.EqualTo(4));
        Call(_view, "DrawTreantEmergence", .35f, false, positions);
        Assert.That(layers.All(layer => layer.enabled), Is.True);
        Assert.That(layers.Select(layer => layer.sprite).Distinct().Count(), Is.EqualTo(4));

        // 이전 방출 시각인 0.5초에는 네 마리 모두 팔을 짚고 몸을 끌어올리는 중이어야 합니다.
        Call(_view, "DrawTreantEmergence", .5f, false, positions);
        var frames = (Sprite[])typeof(BossSkillNetworkView).GetField("treantEmergenceFrames", Hidden).GetValue(_view);
        foreach (var layer in layers)
            Assert.That(System.Array.IndexOf(frames, layer.sprite), Is.InRange(10, 18));

        // 네 마리 모두 방출 직전에 같은 자세까지 도달하고, 보스가 밀려도 발 위치는 예고한 곳에 고정됩니다.
        _boss.transform.position = Vector3.right;
        foreach (int frame in new[] { 19, 20 })
        {
            bool released = frame == 20;
            Call(_view, "DrawTreantEmergence", released ? 0f : .99f, released, positions);
            for (int i = 0; i < layers.Length; i++)
            {
                Assert.That(layers[i].sprite.name, Is.EqualTo($"Treant_DigOut_{frame}"));
                Assert.That(Vector3.Distance(layers[i].transform.position, positions[i]), Is.LessThan(.001f));
            }
        }

        // 배치 검사에서 세 자리만 통과한 경우와 소환 중단을 차례로 확인합니다.
        positions.Length = 3;
        Call(_view, "DrawTreantEmergence", 0f, false, positions);
        Assert.That(layers.Count(layer => layer.enabled), Is.EqualTo(3));
        Assert.That(layers[3].enabled, Is.False);
        Call(_view, "ClearAttackVisuals");
        Assert.That(layers.Any(layer => layer.enabled), Is.False);
    }

    [Test]
    public void BossVisuals_UseStatusSpritesAndWarningScales()
    {
        var controller = new SerializedObject(_boss.GetComponent<Stage1BossController>());
        var view = new SerializedObject(_view);
        SpriteRenderer Read(SerializedObject source, string field) =>
            (SpriteRenderer)source.FindProperty(field).objectReferenceValue;
        var shield = Read(controller, "summonShield");
        Assert.That(shield.sprite.name, Is.EqualTo("Shield"));
        Assert.That(shield.enabled, Is.False);
        Assert.That(shield.transform.localPosition, Is.EqualTo(new Vector3(0f, .214f, 0f)));
        var link = (LineRenderer)controller.FindProperty("summonLinkPrefab").objectReferenceValue;
        Assert.That(link.GetComponentInChildren<SpriteRenderer>().sprite.name, Is.EqualTo("Mote"));
        Assert.That(link.positionCount, Is.EqualTo(13));
        var debris = (ParticleSystem)controller.FindProperty("movementDebrisPrefab").objectReferenceValue;
        Assert.That(debris.main.simulationSpace, Is.EqualTo(ParticleSystemSimulationSpace.World));
        Assert.That(debris.emission.enabled || debris.shape.enabled, Is.False);
        Assert.That(Read(controller, "infectionSporePrefab").sprite.name, Is.EqualTo("Spore"));
        Assert.That(Read(controller, "hitCrack").sprite.name, Is.EqualTo("HitCrack"));
        var sap = controller.FindProperty("sapSprites");
        Assert.That(sap.arraySize, Is.EqualTo(3));
        for (int i = 0; i < sap.arraySize; i++)
            Assert.That(sap.GetArrayElementAtIndex(i).objectReferenceValue.name, Is.EqualTo($"Sap_{i + 1:00}"));
        var charge = (LineRenderer)view.FindProperty("chargeWarning").objectReferenceValue;
        var arrows = charge.GetComponentsInChildren<SpriteRenderer>(true);
        Assert.That(arrows, Has.Length.EqualTo(6));
        Assert.That(arrows.All(arrow => arrow.sprite.pixelsPerUnit == 17f), Is.True);
        Assert.That(charge.transform.Find("Edges").childCount, Is.EqualTo(2));
        // 실제 공격에서 사용할 시트의 모든 프레임을 확인합니다. 기존 화살표는 참조 누락 시에만 사용합니다.
        var path = view.FindProperty("chargeWarningFrames");
        Assert.That(path.arraySize, Is.EqualTo(12));
        for (int i = 0; i < path.arraySize; i++)
            Assert.That(path.GetArrayElementAtIndex(i).objectReferenceValue.name, Is.EqualTo($"Treant_ChargePath_{i}"));
        var fissure = Read(view, "groundFissurePrefab");
        var stone = Read(view, "looseEarthPrefab");
        Assert.That(fissure.sprite, Is.EqualTo(view.FindProperty("warningSpriteFrames")
            .GetArrayElementAtIndex(0).objectReferenceValue));
        Assert.That(fissure.sortingOrder, Is.EqualTo(charge.sortingOrder - 1));
        Assert.That(stone.sortingOrder, Is.EqualTo(charge.sortingOrder + 1));
        Assert.That(stone.sprite.pixelsPerUnit, Is.EqualTo(5f));
    }

    [TestCase(0, -1, "Down")]
    [TestCase(-1, 0, "Left")]
    [TestCase(1, 0, "Right")]
    [TestCase(0, 1, "Up")]
    public void Death_UsesElapsedTimeLocksFacingAndFadesOnlyAfterCollapse(int x, int y, string direction)
    {
        var controller = PrepareController(0);
        var visual = _boss.GetComponent<EnemyHitDeathVisual>();
        Call(visual, "Awake");
        var animator = _boss.GetComponent<Animator>();
        animator.SetFloat("MoveX", x);
        animator.SetFloat("MoveY", y);
        var body = _boss.GetComponent<SpriteRenderer>();
        var original = body.sprite;
        float opacity = body.color.a;
        _view.PlayGroundRupture(Vector2.zero, 3f);
        var spike = _boss.transform.Find("GroundRupture0").GetComponent<SpriteRenderer>();
        Assert.That(spike.enabled, Is.True);

        // 0.75초 늦게 사망을 수신해도 처음부터 다시 재생하지 않는다.
        visual.BeginDeathFade(10d, 10.75d);
        Call(controller, "LateUpdate");
        Assert.That(visual.DeathFadeDuration, Is.EqualTo(2.55f).Within(.001f));
        Assert.That(body.sprite.name, Is.EqualTo($"Stage1Boss_{direction}Death_9"));
        Assert.That(body.color.a, Is.EqualTo(opacity));
        Assert.That(spike.enabled, Is.False);
        Assert.That(_boss.GetComponent<Rigidbody2D>().simulated, Is.False);
        Assert.That(_boss.GetComponentsInChildren<Collider2D>().Any(c => c.enabled), Is.False);

        animator.SetFloat("MoveX", -x);
        animator.SetFloat("MoveY", -y);
        Set(visual, "_deathElapsed", 2.275f);
        Call(visual, "ApplyDeathFade");
        Call(controller, "LateUpdate");
        Assert.That(body.sprite.name, Is.EqualTo($"Stage1Boss_{direction}Death_23"));
        Assert.That(body.color.a, Is.EqualTo(opacity * .5f).Within(.001f));
        visual.ResetPresentation();
        Call(controller, "LateUpdate");
        Assert.That(body.sprite, Is.SameAs(original));
        Assert.That(body.color.a, Is.EqualTo(opacity));
    }

    /// <summary>탈진 중 사망 통지를 늦게 받아도 동기화된 방향의 붕괴 프레임부터 이어지는지 확인합니다.</summary>
    /// <param name="elapsed">사망 확정부터 화면에 표시하기까지 흐른 초입니다.</param>
    /// <param name="expectedFrame">무릎을 꿇은 시작 자세와 마지막 잔해 사이에서 표시할 프레임입니다.</param>
    [TestCase(0f, 10)]
    [TestCase(.5f, 16)]
    [TestCase(2.4f, 23)]
    public void ExhaustedDeath_UsesKneelingFramesAndReplicatedFacing(float elapsed, int expectedFrame)
    {
        var controller = PrepareController(4000);
        var motion = Read(_view, "CurrentExhaustion");
        motion.GetType().GetField("DeathFacing").SetValue(motion, Vector2.left);
        var state = typeof(BossSkillNetworkView).GetField("_exhaustion", Hidden).GetValue(_view);
        state.GetType().GetMethod("Reset").Invoke(state, new[] { motion });
        Call(controller, "UpdateDeathVisual", elapsed);
        Assert.That(_boss.GetComponent<SpriteRenderer>().sprite.name, Is.EqualTo($"Stage1Boss_LeftDeath_{expectedFrame}"));
    }

    [TestCase(6000, 4001, 1)]
    [TestCase(6000, 4000, 2)]
    [TestCase(6000, 2001, 2)]
    [TestCase(6000, 2000, 3)]
    [TestCase(1001, 668, 1)]
    [TestCase(1001, 667, 2)]
    [TestCase(1001, 334, 2)]
    [TestCase(1001, 333, 3)]
    public void PhaseChangesAtThirdsOfMaxHealth(int maxHealth, int remainingHealth, int expectedPhase)
    {
        var health = _boss.GetComponent<EnemyHealth>();
        Set(health, "maxHealth", maxHealth);
        health.Initialize();
        var controller = PrepareController(maxHealth - remainingHealth);
        Assert.That(controller.Phase, Is.EqualTo(expectedPhase));
    }

    // 경계 바로 위의 한 발과 치명타 모두 초과분을 버립니다. 피해 알림 중 재진입하거나
    // 같은 틱에 포탑이 명중해도 실제로 차감한 1만 전달하고 첫 포효가 끝날 때까지 보호합니다.
    [TestCase(6000, 4001, 2, 2)]
    [TestCase(6000, 2001, int.MaxValue, 3)]
    [TestCase(1001, 668, int.MaxValue, 2)]
    [TestCase(1001, 334, 2, 3)]
    public void PhaseEntry_CapsDamageUntilFirstRoarEnds(int maximum, int initial, int incoming, int nextPhase)
    {
        var health = _boss.GetComponent<EnemyHealth>();
        Set(health, "maxHealth", maximum);
        health.Initialize();
        var controller = PrepareController(maximum - initial);
        var roar = _boss.GetComponent<EnemySummonAbility>();
        Call(roar, "Awake");
        int hits = 0;
        int applied = 0;
        bool reentered = false;
        health.DamageApplied += (_, amount, _) =>
        {
            applied += amount;
            if (++hits == 1) reentered = health.TryTakeDamage(1, AttackSourceType.Turret);
        };

        Assert.That(health.TryTakeDamage(incoming, AttackSourceType.Player), Is.True);
        Assert.That(reentered, Is.False);
        Assert.That(health.TryTakeDamage(int.MaxValue, AttackSourceType.Turret), Is.False);
        controller.ExecuteBehavior();
        Assert.That(controller.Phase, Is.EqualTo(nextPhase));
        Assert.That(roar.IsExecuting, Is.True);
        Assert.That(health.TryTakeDamage(int.MaxValue, AttackSourceType.Player), Is.False);
        Assert.That(health.CurrentHealth, Is.EqualTo(initial - 1));
        Assert.That(hits, Is.EqualTo(1));
        Assert.That(applied, Is.EqualTo(1));

        // 포효 종료 직후 후딜에는 다음 경계까지 피해를 허용하고 마지막 페이즈에서는 처치할 수 있습니다.
        Call(controller, "AdvanceAwakening", nextPhase == 3 ? 4.9d : 4d);
        controller.ExecuteBehavior();
        Assert.That(health.TryTakeDamage(int.MaxValue, AttackSourceType.Turret), Is.True);
        Assert.That(health.CurrentHealth, Is.EqualTo(nextPhase == 3 ? 0 : maximum / 3));
        Assert.That(health.IsDead, Is.EqualTo(nextPhase == 3));
    }

    /// <summary>일반 후딜이나 주기 끝 휴식 중에 체력 경계가 바뀌면 바로 첫 포효를 시작합니다.</summary>
    /// <param name="damage">시작 페이즈를 결정할 누적 피해량입니다.</param>
    /// <param name="pause">체력 경계에 도달하는 순간의 일반 대기 단계입니다.</param>
    [TestCase(0, "Recovery")]
    [TestCase(0, "Rest")]
    [TestCase(2000, "Recovery")]
    [TestCase(2000, "Rest")]
    public void PhaseEntry_SkipsOrdinaryPauseAndPriorSummonCooldown(int damage, string pause)
    {
        var controller = PrepareController(damage);
        var roar = _boss.GetComponent<EnemySummonAbility>();
        Call(roar, "Awake");
        for (int i = 0; i < 16 && Read(controller, "CurrentStep").ToString() != pause; i++)
            Call(controller, "AdvanceStep");
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo(pause));
        typeof(EnemyAbility).GetField("_nextUseTime", Hidden).SetValue(roar, double.PositiveInfinity);
        controller.ExecuteBehavior();
        Assert.That(controller.IsResting, Is.True);
        Assert.That(Read(roar, "IsOnCooldown"), Is.True);

        _boss.GetComponent<EnemyHealth>().TakeDamage(int.MaxValue);
        controller.ExecuteBehavior();
        Assert.That(controller.IsResting, Is.False);
        Assert.That(controller.Phase, Is.EqualTo(damage == 0 ? 2 : 3));
        Assert.That(roar.IsExecuting, Is.True);
        Assert.That(Read(roar, "IsOnCooldown"), Is.True);
    }

    /// <summary>이전 페이즈 트렌트는 처치 없이 해제하며 늦은 사망 통지가 새 각성을 끊지 않아야 합니다.</summary>
    [Test]
    public void PhaseEntry_RemovesPreviousSummonsWithoutExhaustion()
    {
        var controller = PrepareController(2000);
        Call(controller, "OnEnable");
        var roar = _boss.GetComponent<EnemySummonAbility>();
        Call(roar, "Awake");
        var first = RegisterTreant(1);
        var last = RegisterTreant(2);
        var health = _boss.GetComponent<EnemyHealth>();
        health.TakeDamage(int.MaxValue);
        Assert.That(controller.Phase, Is.EqualTo(3));
        Assert.That(_boss.GetComponent<EnemySummonGenerator>().AliveSummonCount, Is.Zero);
        NotifyTreant(first);
        NotifyTreant(last);
        Assert.That(controller.IsResting, Is.False);
        Assert.That(health.TryTakeDamage(1, AttackSourceType.Turret), Is.False);
        Assert.That(health.CurrentHealth, Is.EqualTo(2000));

        controller.ExecuteBehavior();
        Assert.That(roar.IsExecuting, Is.True);
        Assert.That(new SerializedObject(roar).FindProperty("summonCount").intValue, Is.EqualTo(4));
        Assert.That(_boss.GetComponent<BossDamageRule>().IsExposed, Is.False);
    }

    /// <summary>각성 중 새로 나온 트렌트를 처치하면 무적을 끝까지 유지한 뒤 반격 시간을 한 번 보장합니다.</summary>
    /// <param name="damage">각성 전까지 잃은 체력입니다.</param>
    /// <param name="duration">해당 각성을 끝내는 서버 경과 시간입니다. 단위는 초입니다.</param>
    [TestCase(0, 4d)]
    [TestCase(2000, 4.9d)]
    public void PhaseEntry_DefersNewWaveExhaustionUntilFinalPose(int damage, double duration)
    {
        var controller = PrepareController(damage);
        Call(controller, "OnEnable");
        var roar = _boss.GetComponent<EnemySummonAbility>();
        Call(roar, "Awake");
        var health = _boss.GetComponent<EnemyHealth>();
        health.TakeDamage(int.MaxValue);
        int floor = health.CurrentHealth;
        controller.ExecuteBehavior();
        Set(roar, "summonSpawner", null);
        Call(controller, "AdvanceAwakening", duration - .1d);
        NotifyTreant(RegisterTreant(1));
        Assert.That(roar.IsExecuting, Is.True);
        Assert.That(controller.IsResting, Is.False);
        Assert.That(health.TryTakeDamage(100, AttackSourceType.Player), Is.False);
        Call(controller, "AdvanceAwakening", duration);
        controller.ExecuteBehavior();
        Assert.That(_boss.GetComponent<BossDamageRule>().IsExposed, Is.True);
        Assert.That(health.TryTakeDamage(100, AttackSourceType.Player), Is.True);
        Assert.That(health.CurrentHealth, Is.EqualTo(floor - 188));
    }

    /// <summary>한 마리만 남아도 반복 포효를 건너뛰고 전멸한 다음 주기에는 다시 소환할 수 있어야 합니다.</summary>
    /// <param name="damage">검증하는 페이즈의 시작까지 차감할 체력입니다.</param>
    /// <param name="afterRoar">포효 자리를 건너뛴 직후 시작할 행동입니다.</param>
    [TestCase(2000, "Charge")]
    [TestCase(4000, "DoubleCharge")]
    public void RepeatedRoar_SkipsLivingWaveAndResumesAfterDeath(int damage, string afterRoar)
    {
        var controller = PrepareController(damage);
        Call(controller, "OnEnable");
        var last = RegisterTreant(1);
        int index = damage == 2000 ? 6 : 3;
        Set(controller, "_patternIndex", index - 1);
        Call(controller, "AdvanceStep");
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo(afterRoar));
        NotifyTreant(last);
        Set(controller, "_waitEndsAt", -1d);
        controller.ExecuteBehavior();
        Call(controller, "BeginCycle");
        Set(controller, "_patternIndex", index - 1);
        Call(controller, "AdvanceStep");
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("Roar"));
    }

    /// <summary>반복 포효가 전환과 겹쳐도 이전 클립의 방출·종료 통지가 새 각성 예약을 소비하지 않아야 합니다.</summary>
    [Test]
    public void PhaseEntry_IgnoresPreviousRoarEvents()
    {
        var controller = PrepareController(2000);
        Call(controller, "OnEnable");
        var roar = _boss.GetComponent<EnemySummonAbility>();
        Call(roar, "Awake");
        Set(controller, "_patternIndex", 5);
        Call(controller, "AdvanceStep");
        controller.ExecuteBehavior();
        Assert.That(roar.IsExecuting, Is.True);
        Set(roar, "_plannedPositions", new[] { Vector3.down });
        _boss.GetComponent<EnemyHealth>().TakeDamage(int.MaxValue);
        Assert.That(roar.IsExecuting, Is.False);
        Assert.That(Read(roar, "HasPlannedSummons"), Is.False);
        controller.ExecuteBehavior();
        roar.OnSummonAnimationEvent();
        roar.OnSummonAnimationFinished();
        Assert.That(roar.IsExecuting, Is.True);
        Assert.That(typeof(EnemySummonAbility).GetField("_summonPending", Hidden).GetValue(roar), Is.True);
        Assert.That(controller.Phase, Is.EqualTo(3));
    }

    [TestCase(0, 1, 4.5f, 23f, 18f, 40)]
    [TestCase(2000, 2, 5.5f, 27f, 22f, 45)]
    [TestCase(4000, 3, 6.5f, 32f, 26f, 50)]
    public void PhaseScalesMovementChargeAndMeleeOnce(int damage, int phase, float speed,
        float chargeSpeed, float distance, int meleeDamage)
    {
        var controller = _boss.GetComponent<Stage1BossController>();
        SetInitialHealth(damage);
        Call(controller, "BeginCycle");
        Assert.That(controller.Phase, Is.EqualTo(phase));
        if (phase > 1) Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("Roar"));
        Call(controller, "BeginCycle");
        Assert.That(_boss.GetComponent<EnemyMovement>().MoveSpeed, Is.EqualTo(speed));
        Assert.That(Read(controller, "WalkAnimationReferenceSpeed"), Is.EqualTo(6.5f));
        Assert.That(Read(_charge, "ChargeSpeed"), Is.EqualTo(chargeSpeed));
        Assert.That(Read(_charge, "ChargeDistance"), Is.EqualTo(distance));
        Assert.That(Read(_boss.GetComponent<BossCloseRangeAbility>(), "AttackDamage"), Is.EqualTo(meleeDamage));
    }

    /// <summary>
    /// 냉각 중 Animator의 임시 자세를 거쳐 보스 전용 시트로 교체해도 서리 좌표는 실제 몸체에 맞아야 합니다.
    /// 같은 자세를 다시 표시하는 프레임에는 두 LateUpdate의 순서를 반대로 재현합니다.
    /// </summary>
    /// <param name="field">도약 및 공격 자세처럼 여백의 크기와 발 위치가 서로 다른 본체 시트입니다.</param>
    /// <param name="index">시트의 첫 칸으로만 계산하는 오류도 검출할 수 있도록 고른 프레임 번호입니다.</param>
    [TestCase("breathFrames", 7)]
    [TestCase("stompFrames", 8)]
    [TestCase("chargeFrames", 54)]
    [TestCase("leapFrames", 9)]
    [TestCase("exhaustionFrames", 72)]
    [TestCase("rootInvasionFrames", 126)]
    public void CryoFrost_TracksVisibleBodyAfterAnimatorRestoresItsSprite(string field, int index)
    {
        var controller = _boss.GetComponent<Stage1BossController>();
        var visual = _boss.GetComponent<EnemyHitDeathVisual>();
        var body = _boss.GetComponent<SpriteRenderer>();
        var animatorPose = body.sprite;
        var frame = ((Sprite[])typeof(Stage1BossController).GetField(field, Hidden).GetValue(controller))[index];
        var properties = new MaterialPropertyBlock();
        Call(visual, "Awake");
        Call(visual, "PlayCryoHit", FieldSimulationTime.Seconds(visual) + 1.5d, false);
        Call(visual, "LateUpdate");
        Call(controller, "SetCombatSprite", frame);
        body.GetPropertyBlock(properties);
        Vector4 uv = properties.GetVector("_CryoFrostUvTransform");
        Assert.That(properties.GetFloat("_CryoHit"), Is.EqualTo(1f));
        Assert.That(properties.GetFloat("_HitFlash"), Is.Zero);

        // 원본의 불투명 픽셀을 직접 검사해 가로·세로 여백을 포함한 전체 칸 기준으로 돌아가지 않도록 합니다.
        var image = new Texture2D(2, 2);
        try
        {
            Assert.That(image.LoadImage(System.IO.File.ReadAllBytes(AssetDatabase.GetAssetPath(frame))), Is.True);
            Rect rect = frame.rect;
            var pixels = image.GetPixels((int)rect.x, (int)rect.y, (int)rect.width, (int)rect.height);
            var visible = Enumerable.Range(0, pixels.Length).Where(i => pixels[i].a > 0f).ToArray();
            var xs = visible.Select(i => i % (int)rect.width);
            var ys = visible.Select(i => i / (int)rect.width);
            Assert.That(uv.x * image.width, Is.EqualTo(rect.x + xs.Min()).Within(.001f));
            Assert.That(uv.y * image.height, Is.EqualTo(rect.y + ys.Min()).Within(.001f));
            Assert.That(image.width / uv.z, Is.EqualTo(xs.Max() - xs.Min() + 1).Within(.001f));
            Assert.That(image.height / uv.w, Is.EqualTo(ys.Max() - ys.Min() + 1).Within(.001f));
        }
        finally { Object.DestroyImmediate(image); }

        body.sprite = animatorPose;
        Call(visual, "LateUpdate");
        Call(controller, "SetCombatSprite", frame);
        Call(visual, "LateUpdate");
        body.GetPropertyBlock(properties);
        Assert.That(body.sprite, Is.SameAs(frame));
        Assert.That(properties.GetVector("_CryoFrostUvTransform"), Is.EqualTo(uv));
        Call(controller, "ResetMovementVisual");
        body.GetPropertyBlock(properties);
        Assert.That(body.sprite, Is.SameAs(animatorPose));
        Assert.That(properties.GetVector("_CryoFrostUvTransform"), Is.Not.EqualTo(uv));
    }

    /// <summary>냉각 중 호흡 자세에서 포효 클립으로 넘어가면 매 프레임 실제 발을 따라가고, 같은 호흡 자세로 돌아와도 좌표가 복구되는지 확인합니다.</summary>
    /// <param name="direction">소환 포효 클립의 방향입니다.</param>
    /// <param name="hitVisualFirst">피격 연출이 보스보다 먼저 갱신되는 경우와 나중에 갱신되는 경우를 각각 재현합니다.</param>
    [TestCase("Down", true)]
    [TestCase("Left", false)]
    [TestCase("Right", true)]
    [TestCase("Up", false)]
    public void CryoFrost_FollowsRoarClipBetweenCombatPoses(string direction, bool hitVisualFirst)
    {
        var controller = _boss.GetComponent<Stage1BossController>();
        var visual = _boss.GetComponent<EnemyHitDeathVisual>();
        var body = _boss.GetComponent<SpriteRenderer>();
        var breath = ((Sprite[])typeof(Stage1BossController).GetField("breathFrames", Hidden).GetValue(controller))[7];
        var clip = AssetDatabase.LoadAssetAtPath<AnimationClip>(
            $"Assets/Art/Animations/Enemies/Runtime/Boss/Stage1Boss/Roar/Stage1Boss_{direction}Roar.anim");
        var properties = new MaterialPropertyBlock();
        Call(visual, "Awake");
        Call(visual, "PlayCryoHit", FieldSimulationTime.Seconds(visual) + 1.5d, false);
        Call(controller, "SetCombatSprite", breath);
        body.GetPropertyBlock(properties);
        Vector4 breathUv = properties.GetVector("_CryoFrostUvTransform");

        // 실제 클립의 스프라이트 키를 하나씩 적용합니다. 새 적중 없이도 냉각 강도와 두 발의 좌표가 유지되어야 합니다.
        var binding = AnimationUtility.GetObjectReferenceCurveBindings(clip).Single(b => b.propertyName == "m_Sprite");
        foreach (var key in AnimationUtility.GetObjectReferenceCurve(clip, binding))
        {
            clip.SampleAnimation(_boss, key.time);
            var roar = (Sprite)key.value;
            Assert.That(body.sprite, Is.SameAs(roar));
            if (hitVisualFirst) Call(visual, "LateUpdate");
            Call(controller, "LateUpdate");
            if (!hitVisualFirst) Call(visual, "LateUpdate");

            Vector4 bounds = UnityEngine.Sprites.DataUtility.GetOuterUV(roar);
            var expected = new Vector4(bounds.x, bounds.y, 1f / (bounds.z - bounds.x), 1f / (bounds.w - bounds.y));
            body.GetPropertyBlock(properties);
            Assert.That(body.sprite, Is.SameAs(roar));
            Assert.That(properties.GetFloat("_CryoHit"), Is.EqualTo(1f));
            Assert.That(properties.GetFloat("_UseCryoArmMask"), Is.EqualTo(1f));
            Assert.That((properties.GetVector("_CryoFrostUvTransform") - expected).sqrMagnitude,
                Is.LessThan(0.00001f), roar.name);
        }

        Call(controller, "SetCombatSprite", breath);
        body.GetPropertyBlock(properties);
        Assert.That(properties.GetVector("_CryoFrostUvTransform"), Is.EqualTo(breathUv));
    }

    [Test]
    public void BodyImpact_CryoSkipsTheFlashAndChargeKeepsTheBodyStill()
    {
        var controller = PrepareController(0);
        var network = _boss.GetComponent<EnemyNetworkController>();
        var visual = _boss.GetComponent<EnemyHitDeathVisual>();
        Call(visual, "Awake");
        Call(network, "Awake");
        var reaction = typeof(EnemyHitDeathVisual).GetField("_hitBodyReaction", Hidden);
        var none = System.Enum.Parse(reaction.FieldType, "None");
        var body = _boss.GetComponent<SpriteRenderer>();
        var properties = new MaterialPropertyBlock();
        Call(network, "PlayHitFeedback", 10, false, true, none);
        body.GetPropertyBlock(properties);
        Assert.That(properties.GetFloat("_HitFlash"), Is.Zero);
        Assert.That(_boss.transform.Find("Movement Debris"), Is.Null);

        Call(controller, "PlayHitVisual", none);
        body.GetPropertyBlock(properties);
        Assert.That(properties.GetFloat("_HitFlash"), Is.GreaterThan(0f));
        Assert.That(reaction.GetValue(visual), Is.EqualTo(none));
        Assert.That(properties.GetFloat("_HitLean"), Is.Zero);
        Assert.That(_boss.transform.position, Is.EqualTo(Vector3.zero));
    }

    [TestCase(1, 0)]
    [TestCase(2, 2)]
    [TestCase(3, 3)]
    public void BodyImpact_ScattersBarkAndPhaseSporesOnlyOncePerFlash(int phase, int spores)
    {
        var controller = PrepareController((phase - 1) * 2000);
        var visual = _boss.GetComponent<EnemyHitDeathVisual>();
        Call(visual, "Awake");
        var reaction = System.Enum.Parse(typeof(EnemyHitDeathVisual).GetField("_hitBodyReaction", Hidden).FieldType, "Default");
        Call(controller, "PlayBodyImpact", reaction, false, false, phase);
        var debris = _boss.transform.Find("Movement Debris").GetComponent<ParticleSystem>();
        int count = debris.particleCount;
        Assert.That(count, Is.InRange(3, 5));
        Call(controller, "PlayBodyImpact", reaction, false, false, phase);
        Assert.That(debris.particleCount, Is.EqualTo(count));
        var fragments = _boss.GetComponentsInChildren<SpriteRenderer>()
            .Where(r => r.enabled && r.name == "Treant Hit Fragment").ToArray();
        Assert.That(fragments.Length, Is.EqualTo(spores));
        Assert.That(fragments.All(r => Mathf.Abs(r.transform.localPosition.x) > .12f), Is.True);
        Call(controller, "UpdateHitFragments", Time.time + .35f);
        Assert.That(fragments.All(r => !r.enabled), Is.True);
    }

    [TestCase(false, false, .65f)]
    [TestCase(true, false, .273f)]
    [TestCase(false, true, .9425f)]
    [TestCase(true, true, .273f)]
    public void BodyImpact_ShieldTakesPriorityAndExhaustionKeepsItsPose(bool shielded, bool exposed, float flash)
    {
        var controller = PrepareController(2000);
        var visual = _boss.GetComponent<EnemyHitDeathVisual>();
        Call(visual, "Awake");
        var body = _boss.GetComponent<SpriteRenderer>();
        var motion = Read(_view, "CurrentExhaustion");
        motion.GetType().GetField("EndsAt").SetValue(motion, 13d);
        motion.GetType().GetField("Duration").SetValue(motion, 3f);
        if (exposed) Call(controller, "UpdateExhaustion", motion, 11d, Vector2.left);
        var pose = body.sprite;
        var reaction = System.Enum.Parse(typeof(EnemyHitDeathVisual).GetField("_hitBodyReaction", Hidden).FieldType, "Default");
        Call(controller, "PlayBodyImpact", reaction, shielded, exposed, 2);
        var properties = new MaterialPropertyBlock();
        body.GetPropertyBlock(properties);
        Assert.That(properties.GetFloat("_HitFlash"), Is.EqualTo(flash).Within(.001f));
        Assert.That(body.sprite, Is.SameAs(pose));
        Assert.That(_boss.transform.Find("Movement Debris") == null, Is.EqualTo(shielded || exposed));
        if (exposed) Call(controller, "UpdateExhaustion", motion, 11d, Vector2.right);
        var fragments = _boss.GetComponentsInChildren<SpriteRenderer>()
            .Where(r => r.enabled && r.name == "Treant Hit Fragment").ToArray();
        Assert.That(fragments.Length, Is.EqualTo(shielded ? 3 : exposed ? 1 : 2));
        if (exposed)
        {
            var crack = _boss.transform.Find("Amber Crack").GetComponent<SpriteRenderer>();
            Assert.That(crack.enabled, Is.True);
            Assert.That(crack.transform.localPosition.x, Is.GreaterThan(0f));
            Assert.That(crack.color.a, Is.EqualTo(shielded ? .42f : 1f).Within(.01f));
            Call(controller, "UpdateExhaustion", motion, 13d, Vector2.right);
            Assert.That(crack.enabled, Is.False);
        }
        Call(controller, "HideStatusVisuals");
        Assert.That(fragments.All(r => !r.enabled), Is.True);
    }

    [TestCase(0, -1)]
    [TestCase(-1, 0)]
    [TestCase(1, 0)]
    [TestCase(0, 1)]
    public void ExhaustedSap_DropsOnceAndDoesNotStreamUnderRepeatedHits(int x, int y)
    {
        var controller = PrepareController(2000);
        Call(_boss.GetComponent<EnemyHitDeathVisual>(), "Awake");
        var motion = Read(_view, "CurrentExhaustion");
        motion.GetType().GetField("EndsAt").SetValue(motion, 13d);
        motion.GetType().GetField("Duration").SetValue(motion, 3f);
        var facing = new Vector2(x, y);
        Call(controller, "UpdateExhaustion", motion, 11d, facing);
        var reaction = System.Enum.Parse(typeof(EnemyHitDeathVisual).GetField("_hitBodyReaction", Hidden).FieldType, "Default");
        Call(controller, "PlayBodyImpact", reaction, false, true, 2);
        float start = Time.time;
        Call(controller, "UpdateExhaustion", motion, 11d, facing);
        Call(controller, "UpdateExhaustion", motion, 11.04d, facing);
        var drops = _boss.GetComponentsInChildren<SpriteRenderer>()
            .Where(r => r.enabled && r.name == "Treant Hit Fragment")
            .OrderByDescending(r => r.transform.localScale.x).ToArray();
        Assert.That(drops.Length, Is.EqualTo(1));
        var origin = drops[0].transform.position;
        Call(controller, "UpdateHitFragments", start + .10f);
        Assert.That(drops[0].transform.position.y, Is.LessThan(origin.y));
        bool spread = false;
        float previousY = origin.y;
        float ground = _boss.transform.TransformPoint(0f, -.008f, 0f).y;
        for (int frame = 11; frame <= 30; frame++)
        {
            Call(controller, "UpdateHitFragments", start + frame * .01f);
            var drop = drops[0].transform;
            Assert.That(drop.position.x, Is.EqualTo(origin.x).Within(.001f));
            Assert.That(drop.position.y, Is.InRange(ground - .001f, previousY + .001f));
            previousY = drop.position.y;
            if (drops[0].enabled && Mathf.Abs(previousY - ground) < .001f && drop.localScale.x > drop.localScale.y)
                spread = true;
        }
        Assert.That(spread, Is.True);
        Assert.That(drops.All(r => !r.enabled), Is.True);
        Set(_boss.GetComponent<EnemyHitDeathVisual>(), "_nextHitFlashTime", 0f);
        Call(controller, "PlayBodyImpact", reaction, false, true, 2);
        Call(controller, "UpdateExhaustion", motion, 11.3d, facing);
        Assert.That(_boss.GetComponentsInChildren<SpriteRenderer>()
            .Any(r => r.enabled && r.name == "Treant Hit Fragment"), Is.False);
        Assert.That(_boss.transform.Find("Amber Crack").GetComponent<SpriteRenderer>().enabled, Is.True);
    }

    private EnemyNetworkController RegisterTreant(ulong id)
    {
        var root = new GameObject("Test Treant");
        root.SetActive(false);
        SceneManager.MoveGameObjectToScene(root, _scene);
        root.AddComponent<Unity.Netcode.NetworkObject>();
        var actor = root.AddComponent<EnemyNetworkController>();
        var network = typeof(Unity.Netcode.NetworkBehaviour);
        network.GetProperty("NetworkObjectId").SetValue(actor, id);
        network.GetProperty("IsSpawned").SetValue(actor, true);
        Call(_boss.GetComponent<EnemySummonGenerator>(), "RegisterSummon", actor);
        network.GetProperty("IsSpawned").SetValue(actor, false);
        return actor;
    }

    private static void NotifyTreant(EnemyNetworkController actor, string notification = "DeathConfirmed")
    {
        var callback = (System.Action<ulong>)typeof(EnemyNetworkController).GetField(notification, Hidden).GetValue(actor);
        callback?.Invoke(actor.NetworkObjectId);
    }

    [TestCase(2000, 3f)]
    [TestCase(4000, 4f)]
    public void LastTreantDeath_ExposesOnceThenResumesRemainingPattern(int damage, float seconds)
    {
        var controller = PrepareController(damage);
        Call(controller, "OnEnable");
        var rule = _boss.GetComponent<BossDamageRule>();
        var first = RegisterTreant(1);
        var last = RegisterTreant(2);
        NotifyTreant(first);
        Assert.That(rule.IsProtectedBySummons, Is.True);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_charge));
        NotifyTreant(last);
        NotifyTreant(last, "Despawned");
        Assert.That(rule.IsProtectedBySummons, Is.False);
        Assert.That(CallSelectAbility(controller), Is.Null);
        Assert.That(controller.IsResting && rule.IsExposed, Is.True);
        Assert.That(Read(controller, "RestDuration"), Is.EqualTo(seconds));
        Assert.That(rule.ModifyDamage(100, TeamHJD.Game.Enemy.Contracts.AttackSourceType.Player), Is.EqualTo(188));
        Set(controller, "_waitEndsAt", -1d);
        controller.ExecuteBehavior();
        Assert.That(rule.IsExposed, Is.False);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_charge));
        for (int i = 0; i < 16 && Read(controller, "CurrentStep").ToString() != "Rest"; i++)
            Call(controller, "AdvanceStep");
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("Rest"));
        Assert.That(rule.IsExposed, Is.False);
        Set(controller, "_waitEndsAt", -1d);
        controller.ExecuteBehavior();
        NotifyTreant(RegisterTreant(3));
        Assert.That(CallSelectAbility(controller), Is.Null);
        Assert.That(rule.IsExposed, Is.True);
    }

    /// <summary>
    /// 이전에 소환한 트렌트를 처치해 탈진시킨 뒤 같은 사이클의 포효로 새 트렌트가 나오는 상황을 재현합니다.
    /// 마지막 개체가 죽는 즉시 포효가 끊기고 다시 약점이 노출되어야 합니다.
    /// </summary>
    /// <param name="damage">2페이즈와 3페이즈 진입에 필요한 누적 피해량입니다.</param>
    [TestCase(2000)]
    [TestCase(4000)]
    public void LastTreantDeath_InterruptsRoarAfterEarlierExhaustionInSameCycle(int damage)
    {
        var controller = PrepareController(damage);
        Call(controller, "OnEnable");
        var rule = _boss.GetComponent<BossDamageRule>();
        NotifyTreant(RegisterTreant(1));
        Assert.That(rule.IsExposed, Is.True);
        Set(controller, "_waitEndsAt", -1d);
        controller.ExecuteBehavior();
        Assert.That(rule.IsExposed, Is.False);

        // 다음 사이클로 넘어가면 기존의 사이클당 한 번 제한을 검출할 수 없어 첫 포효까지만 진행합니다.
        var roar = _boss.GetComponent<EnemySummonAbility>();
        Call(roar, "Awake");
        for (int i = 0; i < 12 && Read(controller, "CurrentStep").ToString() != "Roar"; i++)
        {
            Assert.That(Read(controller, "CurrentStep").ToString(), Is.Not.EqualTo("Rest"));
            Call(controller, "AdvanceStep");
        }
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("Roar"));
        controller.ExecuteBehavior();
        Assert.That(roar.IsExecuting, Is.True);

        // 네트워크 생성만 생략하고 포효의 방출 시점에 소환수를 직접 등록합니다.
        Set(roar, "summonSpawner", null);
        roar.OnSummonAnimationEvent();
        var first = RegisterTreant(2);
        var last = RegisterTreant(3);
        NotifyTreant(first);
        Assert.That(roar.IsExecuting, Is.True);
        Assert.That(rule.IsExposed, Is.False);
        NotifyTreant(last);
        Assert.That(roar.IsExecuting, Is.False);
        Assert.That(controller.IsExecutingAbility, Is.False);
        Assert.That(controller.IsResting && rule.IsExposed, Is.True);

        // 사망 후 뒤늦게 도착한 제거 알림이나 중복 사망으로 탈진이 다시 시작되면 안 됩니다.
        Set(controller, "_waitEndsAt", -1d);
        controller.ExecuteBehavior();
        NotifyTreant(last, "Despawned");
        NotifyTreant(last);
        Assert.That(rule.IsExposed, Is.False);
    }

    /// <summary>탈진 피해로 2,000에 닿으면 남은 약점 시간과 중단한 근접 공격을 버리고 바로 각성합니다.</summary>
    [Test]
    public void LastTreantDeath_CancelsSwingThenThresholdOverridesExhaustion()
    {
        var controller = PrepareController(2000);
        Call(controller, "OnEnable");
        Call(controller, "AdvanceStep");
        var victim = Player(Vector2.zero).GetComponent<EnemyAbilityDamageReceiver>();
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var rule = _boss.GetComponent<BossDamageRule>();
        controller.ExecuteBehavior();
        Assert.That(attack.IsExecuting, Is.True);
        NotifyTreant(RegisterTreant(1));
        Assert.That(rule.IsExposed, Is.True);
        Assert.That(attack.IsExecuting, Is.False);
        Assert.That(controller.IsExecutingAbility, Is.False);
        attack.OnBossMeleeHit();
        attack.OnBossMeleeAttackFinished();
        Assert.That(victim.CurrentHealth, Is.EqualTo(100));
        _boss.GetComponent<EnemyHealth>().TakeDamage(2000);
        // 탈진으로 피해가 증폭되어도 다음 페이즈의 체력을 미리 깎지 않습니다.
        Assert.That(_boss.GetComponent<EnemyHealth>().CurrentHealth, Is.EqualTo(2000));
        Assert.That(controller.Phase, Is.EqualTo(3));
        Assert.That(rule.IsExposed, Is.False);
        Assert.That(controller.IsResting, Is.False);
        var roar = _boss.GetComponent<EnemySummonAbility>();
        Call(roar, "Awake");
        controller.ExecuteBehavior();
        Assert.That(roar.IsExecuting, Is.True);
    }

    [TestCase(2000)]
    [TestCase(4000)]
    public void CycleEnd_WithLivingSummon_OnlyExposesAfterItsDeath(int damage)
    {
        var controller = PrepareController(damage);
        Call(controller, "OnEnable");
        var rule = _boss.GetComponent<BossDamageRule>();
        NotifyTreant(RegisterTreant(1), "Despawned");
        Assert.That(CallSelectAbility(controller), Is.SameAs(_charge));
        var replacement = RegisterTreant(3);
        NotifyTreant(RegisterTreant(2));
        Assert.That(CallSelectAbility(controller), Is.SameAs(_charge));
        for (int i = 0; i < 16 && Read(controller, "CurrentStep").ToString() != "Rest"; i++)
            Call(controller, "AdvanceStep");
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("Rest"));
        Assert.That(rule.IsProtectedBySummons, Is.True);
        Assert.That(rule.IsExposed, Is.False);
        Assert.That(rule.ModifyDamage(100, TeamHJD.Game.Enemy.Contracts.AttackSourceType.Player), Is.EqualTo(50));
        var end = typeof(Stage1BossController).GetField("_waitEndsAt", Hidden);
        double deadline = (double)end.GetValue(controller);
        NotifyTreant(replacement);
        controller.ExecuteBehavior();
        Assert.That(rule.IsProtectedBySummons, Is.False);
        Assert.That(rule.IsExposed, Is.True);
        Assert.That((double)end.GetValue(controller), Is.GreaterThan(deadline + 2d));
        Set(controller, "_waitEndsAt", -1d);
        controller.ExecuteBehavior();
        Assert.That(CallSelectAbility(controller), Is.SameAs(_charge));
        Assert.That(rule.IsExposed, Is.False);
    }

    [TestCase(2000, false)]
    [TestCase(4000, false)]
    [TestCase(2000, true)]
    [TestCase(4000, true)]
    public void CycleEnd_WithoutConfirmedLastDeath_NeverExposes(int damage, bool keepSummon)
    {
        var controller = PrepareController(damage);
        Call(controller, "OnEnable");
        var rule = _boss.GetComponent<BossDamageRule>();
        if (keepSummon) RegisterTreant(1);
        else NotifyTreant(RegisterTreant(1), "Despawned");
        for (int cycle = 0; cycle < 2; cycle++)
        {
            for (int i = 0; i < 16 && Read(controller, "CurrentStep").ToString() != "Rest"; i++)
                Call(controller, "AdvanceStep");
            Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("Rest"));
            Assert.That(CallSelectAbility(controller), Is.Null);
            Assert.That(rule.IsProtectedBySummons, Is.EqualTo(keepSummon));
            Assert.That(rule.IsExposed, Is.False);
            Set(controller, "_waitEndsAt", -1d);
            controller.ExecuteBehavior();
            Assert.That(CallSelectAbility(controller), Is.SameAs(_charge));
            Assert.That(rule.IsExposed, Is.False);
        }
    }

    /// <summary>첫 각성은 필드 시각에 맞춰 한 번만 방출하고, 마지막 자세를 마친 뒤에만 공격과 피해를 허용합니다.</summary>
    /// <param name="phase">체력 경계를 넘어 진입할 페이즈입니다.</param>
    /// <param name="release">트렌트를 방출하는 시각입니다. 단위는 각성 시작 후 초입니다.</param>
    /// <param name="duration">각성 시작부터 소환 잠금을 해제하기까지의 초입니다.</param>
    [TestCase(2, 2.70d, 4.0d)]
    [TestCase(3, 3.30d, 4.9d)]
    public void Awakening_ReleasesOnceAndProtectsUntilLastFrame(int phase, double release, double duration)
    {
        var controller = PrepareController(phase == 2 ? 0 : 2000);
        var summon = _boss.GetComponent<EnemySummonAbility>();
        Call(summon, "Awake");
        var health = _boss.GetComponent<EnemyHealth>();
        health.TakeDamage(int.MaxValue);
        controller.ExecuteBehavior();
        Assert.That(controller.Phase, Is.EqualTo(phase));
        Assert.That(summon.IsExecuting, Is.True);

        // 실제 네트워크 스폰 없이 예약 소비와 실행 잠금만 확인합니다.
        Set(summon, "summonSpawner", null);
        var pending = typeof(EnemySummonAbility).GetField("_summonPending", Hidden);
        Call(controller, "AdvanceAwakening", release - .01d);
        Assert.That(pending.GetValue(summon), Is.True);
        Call(controller, "AdvanceAwakening", release);
        Assert.That(pending.GetValue(summon), Is.False);
        Assert.That(Read(summon, "HasPlannedSummons"), Is.False);
        Call(controller, "AdvanceAwakening", duration - .01d);
        Assert.That(summon.IsExecuting, Is.True);
        Assert.That(health.TryTakeDamage(1, AttackSourceType.Player), Is.False);

        Call(controller, "AdvanceAwakening", duration);
        Assert.That(summon.IsExecuting, Is.False);
        controller.ExecuteBehavior();
        Assert.That(controller.IsResting, Is.True);
        Assert.That(health.TryTakeDamage(1, AttackSourceType.Player), Is.True);
    }

    /// <summary>서버가 보낸 방향으로 21장을 재생한 뒤 정면을 유지하고 두 효과가 본체와 함께 끝나는지 확인합니다.</summary>
    /// <param name="x">각성 직전 방향의 가로 성분입니다.</param>
    /// <param name="y">각성 직전 방향의 세로 성분입니다.</param>
    /// <param name="direction">전환 전 본체 시트에 기록된 방향입니다.</param>
    [TestCase(0, -1, "Down")]
    [TestCase(-1, 0, "Left")]
    [TestCase(1, 0, "Right")]
    [TestCase(0, 1, "Up")]
    public void Awakening_EntersFromEachDirectionAndStaysForward(int x, int y, string direction)
    {
        var controller = _boss.GetComponent<Stage1BossController>();
        var body = _boss.GetComponent<SpriteRenderer>();
        var original = body.sprite;
        var back = _boss.transform.Find("Melee Ground").GetComponent<SpriteRenderer>();
        var front = _boss.transform.Find("Melee Foreground").GetComponent<SpriteRenderer>();
        foreach (int phase in new[] { 2, 3 })
        {
            var entry = AwakeningEntry(phase, new Vector2(x, y), 4d);
            int count = phase == 2 ? 80 : 98;
            for (int frame = 0; frame < count; frame++)
            {
                // 50ms 1칸의 중앙을 표본으로 골라 부동소수점 반올림이 직전 장을 고르지 않도록 합니다.
                Call(controller, "UpdatePhaseVisual", entry, 4d + (frame + .5d) / 20d);
                string pose = frame < 21 ? direction : "Forward";
                Assert.That(body.sprite.name, Is.EqualTo($"Treant_Awakening{phase}_Body_{pose}_{frame:00}"));
                Assert.That(body.sprite.pixelsPerUnit, Is.EqualTo(100f));
                if (frame == 20)
                {
                    Assert.That(back.enabled && front.enabled, Is.True);
                    Assert.That(back.sprite.name, Is.EqualTo($"Treant_Awakening{phase}_Back_20"));
                    Assert.That(front.sprite.name, Is.EqualTo($"Treant_Awakening{phase}_Front_20"));
                    Assert.That(front.sortingOrder, Is.GreaterThan(body.sortingOrder));
                }
            }
            Call(controller, "UpdatePhaseVisual", entry, 4d + count / 20d);
            Assert.That(body.sprite, Is.SameAs(original));
            Assert.That(back.enabled || front.enabled, Is.False);
            Assert.That(_boss.transform.position, Is.EqualTo(Vector3.zero));
            Assert.That(_boss.transform.Find("Movement Debris"), Is.Null);
        }
    }

    /// <summary>중도 합류 시 남은 자세만 표시하고, 서버가 취소한 각성이 탈진 종료 후 되살아나지 않는지 확인합니다.</summary>
    [Test]
    public void Awakening_LateJoinResumesCurrentFrameUntilInterrupted()
    {
        var controller = _boss.GetComponent<Stage1BossController>();
        var entry = AwakeningEntry(3, Vector2.up, 4d);
        Call(controller, "UpdatePhaseVisual", entry, 7.325d);
        Assert.That(_boss.GetComponent<SpriteRenderer>().sprite.name, Is.EqualTo("Treant_Awakening3_Body_Forward_66"));
        Assert.That(_boss.GetComponentsInChildren<SpriteRenderer>().Any(r => r.enabled && r.name == "Treant Spore"), Is.False);
        entry.GetType().GetField("IsAwakening").SetValue(entry, false);
        Call(controller, "UpdatePhaseVisual", entry, 7.4d);
        Assert.That(_boss.transform.Find("Melee Foreground").GetComponent<SpriteRenderer>().enabled, Is.False);
        Assert.That(_boss.transform.Find("Melee Ground").GetComponent<SpriteRenderer>().enabled, Is.False);
        Assert.That(VisibleCircles(), Is.Empty);
    }

    /// <summary>전환 중에는 전용 시트만 쓰고 종료 후에는 단계별 감염색과 평상시 포자만 남는지 검사합니다.</summary>
    /// <param name="phase">첫 포효를 시작하는 페이즈입니다.</param>
    /// <param name="minPeak">평상시 묶음의 최대 동시 표시 수 하한입니다.</param>
    /// <param name="maxPeak">평상시 묶음의 최대 동시 표시 수 상한입니다.</param>
    [TestCase(2, 1, 3)]
    [TestCase(3, 7, 9)]
    public void Awakening_RestoresAmbientSporesBetweenGroups(int phase, int minPeak, int maxPeak)
    {
        var controller = _boss.GetComponent<Stage1BossController>();
        var entry = AwakeningEntry(phase, Vector2.down, 4d);
        int SporeCount() => _boss.GetComponentsInChildren<SpriteRenderer>()
            .Count(r => r.enabled && r.name == "Treant Spore");

        Call(_boss.GetComponent<EnemyHitDeathVisual>(), "Awake");
        var body = _boss.GetComponent<SpriteRenderer>();
        var properties = new MaterialPropertyBlock();
        float Tint()
        {
            body.GetPropertyBlock(properties);
            return properties.GetFloat("_Enrage");
        }
        var originalMaterial = body.sharedMaterial;
        Call(controller, "UpdatePhaseVisual", entry, 4.25d);
        Assert.That(SporeCount(), Is.Zero);
        Assert.That(body.sharedMaterial, Is.SameAs(originalMaterial));
        Assert.That(Tint(), Is.Zero);
        double end = 4d + (phase == 2 ? 4d : 4.9d);
        Call(controller, "UpdatePhaseVisual", entry, end);
        var spores = _boss.GetComponentsInChildren<SpriteRenderer>().Where(r => r.name == "Treant Spore").ToArray();
        int peak = 0, groups = 0;
        bool wasActive = false;
        for (int step = 0; step <= 240; step++)
        {
            double now = end + step * .025d;
            Call(controller, "UpdatePhaseVisual", entry, now);
            int visible = spores.Count(r => r.enabled);
            if (!wasActive && visible > 0) groups++;
            wasActive = visible > 0;
            if (visible <= peak) continue;
            peak = visible;
            var active = spores.Where(r => r.enabled).ToArray();
            var positions = active.Select(r => r.transform.localPosition).ToArray();
            Call(controller, "UpdatePhaseVisual", entry, now);
            Assert.That(active.Select(r => r.transform.localPosition), Is.EqualTo(positions));
            if (peak >= minPeak)
                Assert.That(positions.Select(p => Mathf.Sign(p.x)).Distinct().Count(), Is.EqualTo(phase == 3 ? 2 : 1));
        }
        Assert.That(groups, Is.GreaterThanOrEqualTo(3));
        Assert.That(peak, Is.InRange(minPeak, maxPeak));
        Assert.That(VisibleCircles(), Is.Empty);
        Assert.That(Tint(), Is.EqualTo(phase == 3 ? .34f : .1f).Within(.001f));
        // 각성 뒤 첫 대기 자세에서 3페이즈만 감염핵을 사용하고, 본체의 감염색은 그대로 유지해야 합니다.
        var breath = (Sprite[])typeof(Stage1BossController).GetField("breathFrames", Hidden).GetValue(controller);
        Call(controller, "ShowCombatFrame", breath, 8, Vector2.down, 0);
        Call(controller, "UpdateBlightCore", entry, end + 6d);
        Assert.That(body.sharedMaterial.IsKeywordEnabled("_BLIGHT_CORE"), Is.EqualTo(phase == 3));
        Assert.That(Tint(), Is.EqualTo(phase == 3 ? .34f : .1f).Within(.001f));
        if (phase == 3)
        {
            // 각성 전용 시트로 바뀐 뒤에도 대침식의 세 번째 파동에는 같은 풀에서 21개를 꺼내야 합니다.
            Call(controller, "DrawInvasionSpores", 2, .1f);
            Assert.That(SporeCount(), Is.EqualTo(21));
        }
        Call(controller, "HideStatusVisuals");
        Assert.That(Tint(), Is.Zero);
        Assert.That(_boss.transform.position, Is.EqualTo(Vector3.zero));
        Assert.That(body.sharedMaterial, Is.SameAs(originalMaterial));
        Assert.That(properties.GetVector("_BlightTile"), Is.EqualTo(Vector4.zero));
        Assert.That(SporeCount(), Is.Zero);
    }

    /// <summary>발을 구르면서 팔이 가슴을 가리는 측면 자세와 후면에서는 몸통 및 발광 픽셀이 남지 않아야 합니다.</summary>
    [Test]
    public void BlightCore_SelectsVisiblePixelsForEachStompPose()
    {
        var controller = _boss.GetComponent<Stage1BossController>();
        var frames = (Sprite[])typeof(Stage1BossController).GetField("stompFrames", Hidden).GetValue(controller);
        var entry = AwakeningEntry(3, Vector2.down, 0d);
        var body = _boss.GetComponent<SpriteRenderer>();
        var properties = new MaterialPropertyBlock();
        var atlas = new Texture2D(2, 2);
        try
        {
            // 게임용 텍스처의 읽기 옵션을 바꾸지 않고 원본 파일에서 두 영역의 투명도를 검사합니다.
            Call(controller, "ShowCombatFrame", frames, 16, Vector2.down, 0);
            Call(controller, "UpdateBlightCore", entry, 6d);
            var path = AssetDatabase.GetAssetPath(body.sharedMaterial.GetTexture("_BlightAtlas"));
            Assert.That(atlas.LoadImage(System.IO.File.ReadAllBytes(path)), Is.True);

            void CheckPose(Vector2 facing, int frame, bool visible)
            {
                Call(controller, "ShowCombatFrame", frames, 16, facing, frame);
                Call(controller, "UpdateBlightCore", entry, 6d);
                body.GetPropertyBlock(properties);
                Vector4 tile = properties.GetVector("_BlightTile");
                Assert.That(tile.w, Is.EqualTo(32));
                foreach (int offset in new[] { 0, atlas.width / 2 })
                {
                    var pixels = atlas.GetPixels((int)tile.x + offset, (int)tile.y, (int)tile.w, (int)tile.w);
                    Assert.That(pixels.Any(pixel => pixel.a > 0f), Is.EqualTo(visible));
                }
            }

            CheckPose(Vector2.down, 8, true);
            CheckPose(Vector2.left, 8, false);
            CheckPose(Vector2.left, 12, true);
            CheckPose(Vector2.right, 9, false);
            CheckPose(Vector2.right, 15, true);
            CheckPose(Vector2.up, 0, false);
        }
        finally
        {
            Object.DestroyImmediate(atlas);
        }
    }

    /// <summary>발을 디딘 채 물리 루트가 이동해도 같은 보행 프레임에서는 감염핵 위치가 유지되고 빛만 바뀝니다.</summary>
    [Test]
    public void BlightCore_PulsesWithoutChangingPlantedFrame()
    {
        var controller = _boss.GetComponent<Stage1BossController>();
        Call(_boss.GetComponent<EnemyHitDeathVisual>(), "Awake");
        var body = _boss.GetComponent<SpriteRenderer>();
        var properties = new MaterialPropertyBlock();
        var entry = AwakeningEntry(3, Vector2.right, 0d);
        Vector4 PulseAt(double now)
        {
            Call(controller, "UpdateWalkPose", .34f, Vector2.right);
            Call(controller, "UpdateBlightCore", entry, now);
            body.GetPropertyBlock(properties);
            return properties.GetVector("_BlightTile");
        }

        // 같은 자세로 첫 박동의 정점과 두 박동이 끝난 시각을 비교합니다.
        var peak = PulseAt(6.33d);
        var pose = body.sprite;
        var region = properties.GetVector("_BlightRegion");
        _boss.transform.position = Vector3.right * .12f;
        var rest = PulseAt(6.86d);
        Assert.That(body.sprite, Is.SameAs(pose));
        Assert.That(properties.GetVector("_BlightRegion"), Is.EqualTo(region));
        Assert.That((Vector2)rest, Is.EqualTo((Vector2)peak));
        Assert.That(rest.z, Is.LessThan(peak.z));
        Assert.That(_boss.transform.position, Is.EqualTo(Vector3.right * .12f));
    }

    /// <summary>
    /// 원격 화면이 아직 탈진 마지막 자세일 때 첫 공격이 먼저 도착하는 순서를 재현합니다.
    /// 종료 직전의 공격은 취소하고 종료 시각부터는 로컬 시계가 늦어도 첫 휘두르기를 표시해야 합니다.
    /// </summary>
    /// <param name="offset">서버의 탈진 종료 시각을 기준으로 한 공격 시작 시각의 차이입니다. 단위는 초입니다.</param>
    /// <param name="accepted">휘두르기를 표시해야 하면 참입니다.</param>
    [TestCase(-.001d, false)]
    [TestCase(0d, true)]
    [TestCase(.02d, true)]
    public void RemoteCleave_UsesServerStartWhenExhaustionClearIsLate(double offset, bool accepted)
    {
        var controller = PrepareController(2000);
        var motion = Read(_view, "CurrentExhaustion");
        var state = typeof(BossSkillNetworkView).GetField("_exhaustion", Hidden).GetValue(_view);
        motion.GetType().GetField("EndsAt").SetValue(motion, 13d);
        motion.GetType().GetField("Duration").SetValue(motion, 3f);
        state.GetType().GetMethod("Reset").Invoke(state, new[] { motion });
        Call(controller, "UpdateExhaustion", motion, 12.97d, Vector2.left);

        Call(_view, "ApplyRemoteSkill", BossSkill.Cleave, Vector2.right, Vector2.zero, Vector4.zero, 13d + offset);
        Call(controller, "UpdateExhaustion", Read(_view, "CurrentExhaustion"), 12.98d, Vector2.left);
        Assert.That(Read(_view, "IsExposed"), Is.EqualTo(!accepted));
        var frames = typeof(Stage1BossController).GetField("_activeMeleeFrames", Hidden).GetValue(controller);
        Assert.That(frames != null, Is.EqualTo(accepted));
        if (accepted)
        {
            Call(controller, "UpdateSwingVisual", .1f);
            Assert.That(_boss.GetComponent<SpriteRenderer>().sprite.name, Does.StartWith("Treant_Cleave_Right_"));
        }

        // 다음 소환수 전멸로 시작된 탈진은 앞선 휘두르기와 무관하게 표시해야 합니다.
        motion.GetType().GetField("EndsAt").SetValue(motion, 20d);
        state.GetType().GetMethod("Reset").Invoke(state, new[] { motion });
        Assert.That(Read(_view, "IsExposed"), Is.True);
    }

    /// <summary>각성 종료 통지가 늦어져도 탈진 자세에 현재 단계의 감염색과 3페이즈 가슴 박동이 남아야 합니다.</summary>
    /// <param name="x">탈진을 시작할 때의 가로 방향입니다.</param>
    /// <param name="y">탈진을 시작할 때의 세로 방향입니다.</param>
    /// <param name="direction">시트의 방향 이름입니다.</param>
    /// <param name="duration">2페이즈는 3초, 3페이즈는 4초 동안 서버 시각에 맞춰 재생합니다.</param>
    [TestCase(0, -1, "Down", 3f)]
    [TestCase(0, -1, "Down", 4f)]
    [TestCase(-1, 0, "Left", 4f)]
    [TestCase(1, 0, "Right", 3f)]
    [TestCase(0, 1, "Up", 4f)]
    public void Exhaustion_UsesServerTimeAndRestoresTheOriginalPose(int x, int y, string direction, float duration)
    {
        var controller = PrepareController(duration == 3f ? 2000 : 4000);
        Assert.That(Read(controller, "RestDuration"), Is.EqualTo(duration));
        var body = _boss.GetComponent<SpriteRenderer>();
        var original = body.sprite;
        var frames = (Sprite[])typeof(Stage1BossController).GetField("exhaustionFrames", Hidden).GetValue(controller);
        Assert.That(frames.Length, Is.EqualTo(144));
        Assert.That(frames.All(s => s != null && s.pixelsPerUnit == 100f &&
            Vector2.Distance(s.pivot, new Vector2(64f, 48.64f)) < .01f), Is.True);
        var motion = Read(_view, "CurrentExhaustion");
        motion.GetType().GetField("EndsAt").SetValue(motion, 10d + duration);
        motion.GetType().GetField("Duration").SetValue(motion, duration);
        var facing = new Vector2(x, y);
        // 포효 종료가 늦게 도착해도 공격 효과는 지우고 현재 페이즈의 감염색만 유지해야 합니다.
        Call(_boss.GetComponent<EnemyHitDeathVisual>(), "Awake");
        var entry = AwakeningEntry(controller.Phase, facing, 9.0d);
        Call(controller, "UpdatePhaseVisual", entry, 10d);
        var front = _boss.transform.Find("Melee Foreground").GetComponent<SpriteRenderer>();
        Assert.That(front.enabled, Is.True);
        void Display(double now, Vector2 currentFacing)
        {
            Call(controller, "UpdateExhaustion", motion, now, currentFacing);
            Call(controller, "UpdatePhaseVisual", entry, now);
            Call(controller, "UpdateBlightCore", entry, now);
        }
        Display(10.46d, facing);
        Assert.That(front.enabled, Is.False);
        Assert.That(_boss.transform.Find("Melee Ground").GetComponent<SpriteRenderer>().enabled, Is.False);
        var properties = new MaterialPropertyBlock();
        body.GetPropertyBlock(properties);
        float tint = controller.Phase == 3 ? .34f : .10f;
        Assert.That(properties.GetFloat("_Enrage"), Is.EqualTo(tint).Within(.001f));
        Assert.That(body.sharedMaterial.IsKeywordEnabled("_BLIGHT_CORE"), Is.EqualTo(controller.Phase == 3));
        Assert.That(VisibleCircles(), Is.Empty);
        Assert.That(_boss.GetComponentsInChildren<SpriteRenderer>().Count(r => r.enabled && r.name == "Treant Spore"),
            Is.LessThanOrEqualTo(1));
        Assert.That(body.sprite.name, Is.EqualTo($"Stage1Boss_Exhaustion_{direction}_05"));
        entry.GetType().GetField("IsAwakening").SetValue(entry, false);
        Display(11.04d, -facing);
        body.GetPropertyBlock(properties);
        Assert.That(properties.GetFloat("_Enrage"), Is.EqualTo(tint).Within(.001f));
        if (controller.Phase == 3)
            Assert.That(properties.GetVector("_BlightTile").z, Is.InRange(.04f, .44f));
        Assert.That(body.sprite.name, Is.EqualTo($"Stage1Boss_Exhaustion_{direction}_12"));
        Display(12.04d, -facing);
        Assert.That(body.sprite.name, Is.EqualTo($"Stage1Boss_Exhaustion_{direction}_{(duration == 3f ? 24 : 12)}"));
        Display(10d + duration - .96d, facing);
        Assert.That(body.sprite.name, Is.EqualTo($"Stage1Boss_Exhaustion_{direction}_24"));
        Display(10d + duration - .04d, facing);
        Assert.That(body.sprite.name, Is.EqualTo($"Stage1Boss_Exhaustion_{direction}_35"));
        Call(controller, "UpdateExhaustion", motion, 10d + duration, facing);
        Assert.That(body.sprite, Is.SameAs(original));
        var breath = (Sprite[])typeof(Stage1BossController).GetField("breathFrames", Hidden).GetValue(controller);
        Call(controller, "ShowCombatFrame", breath, 8, Vector2.down, 0);
        Display(10d + duration, facing);
        body.GetPropertyBlock(properties);
        Assert.That(properties.GetFloat("_Enrage"), Is.EqualTo(tint).Within(.001f));
        Assert.That(body.sharedMaterial.IsKeywordEnabled("_BLIGHT_CORE"), Is.EqualTo(controller.Phase == 3));
    }

    [TestCase("Windup")]
    [TestCase("Charging")]
    [TestCase("Recovery")]
    public void LastTreantDeath_StopsChargeAndSkipsFollowup(string state)
    {
        var controller = PrepareController(4000);
        Call(controller, "OnEnable");
        Player(Vector2.right * 23f); // 3페이즈에서는 횡이동하지 않는 원거리 대상에게 돌진을 우선합니다.
        var body = _boss.GetComponent<Rigidbody2D>();
        var spawned = typeof(Unity.Netcode.NetworkBehaviour).GetProperty("IsSpawned");
        spawned.SetValue(_view, true);
        try
        {
            controller.ExecuteBehavior();
            Assert.That(_charge.IsExecuting, Is.True);
            var chargeState = typeof(BossChargeAbility).GetField("_state", Hidden);
            chargeState.SetValue(_charge, System.Enum.Parse(chargeState.FieldType, state));
            body.linearVelocity = Vector2.right * 10f;
            NotifyTreant(RegisterTreant(1));
            Assert.That(_charge.IsExecuting, Is.False);
            Assert.That(_boss.GetComponent<BossDamageRule>().IsExposed, Is.True);
            Assert.That(body.linearVelocity, Is.EqualTo(Vector2.zero));
            Assert.That(body.bodyType, Is.EqualTo(RigidbodyType2D.Kinematic));
            Call(_charge, "FixedUpdate");
            Assert.That(chargeState.GetValue(_charge).ToString(), Is.EqualTo("Idle"));
            Set(controller, "_waitEndsAt", -1d);
            controller.ExecuteBehavior();
            Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("CleaveAndSlam"));
        }
        finally
        {
            spawned.SetValue(_view, false);
        }
    }

    [Test]
    public void LastTreantDeath_CancelsPendingRoarAndIgnoresLateAnimationEvents()
    {
        var controller = PrepareController(2000);
        Call(controller, "OnEnable");
        var roar = _boss.GetComponent<EnemySummonAbility>();
        Call(roar, "Awake");
        for (int i = 0; i < 12 && Read(controller, "CurrentStep").ToString() != "Roar"; i++)
            Call(controller, "AdvanceStep");
        controller.ExecuteBehavior();
        Assert.That(roar.IsExecuting, Is.True);
        // 방출 전에 마지막 소환수가 죽으면 예약한 위치도 함께 버려야 합니다.
        Set(roar, "_plannedPositions", new[] { Vector3.down });
        // 같은 페이즈에서 반복하는 소환에는 전환 무적이 없어야 합니다.
        Assert.That(_boss.GetComponent<EnemyHealth>().TryTakeDamage(1, AttackSourceType.Player), Is.True);
        NotifyTreant(RegisterTreant(1));
        Assert.That(roar.IsExecuting, Is.False);
        Assert.That(typeof(EnemySummonAbility).GetField("_summonPending", Hidden).GetValue(roar), Is.False);
        Assert.That(Read(roar, "HasPlannedSummons"), Is.False);
        roar.OnSummonAnimationEvent();
        roar.OnSummonAnimationFinished();
        Assert.That(controller.IsResting, Is.True);
        Set(controller, "_waitEndsAt", -1d);
        controller.ExecuteBehavior();
        Assert.That(CallSelectAbility(controller), Is.SameAs(_charge));
    }

    [Test]
    public void LastTreantDeath_CancelsNormalStompAndSkipsTheSecondWave()
    {
        var controller = PrepareController(2000);
        Call(controller, "OnEnable");
        for (int i = 0; i < 3; i++) Call(controller, "AdvanceStep");
        var victim = Player(Vector2.right * 6f).GetComponent<EnemyAbilityDamageReceiver>();
        Set(_stomp, "_isExecuting", true);
        Set(_stomp, "_remainingWaves", 2);
        typeof(BossEnemyController).GetField("_executingAbility", Hidden).SetValue(controller, _stomp);
        Call(_stomp, "BeginWarning");
        Assert.That(VisibleFissures(), Is.Not.Empty);
        NotifyTreant(RegisterTreant(1));
        Assert.That(_stomp.IsExecuting, Is.False);
        Assert.That(VisibleFissures(), Is.Empty);
        _stomp.OnStompAnimationFinished();
        Call(_stomp, "Update");
        Call(_stomp, "ResolveStrikes");
        Assert.That(victim.CurrentHealth, Is.EqualTo(100));
        Assert.That((double)Read(_view, "LastGroundImpactAt"), Is.EqualTo(double.NegativeInfinity));
        Set(controller, "_waitEndsAt", -1d);
        controller.ExecuteBehavior();
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("CleaveAndSlam"));
    }

    [Test]
    public void LastTreantDeath_ClearsOverlappingTrackingWarningsAndPendingHits()
    {
        var victim = Player(Vector2.up * 6f).GetComponent<EnemyAbilityDamageReceiver>();
        double start = BeginTracking();
        var controller = _boss.GetComponent<Stage1BossController>();
        Call(controller, "OnEnable");
        typeof(BossEnemyController).GetField("_executingAbility", Hidden).SetValue(controller, _stomp);
        Call(_stomp, "AdvanceTracking", start + .36d);
        Assert.That(VisibleFissures().Length, Is.GreaterThan(0));
        NotifyTreant(RegisterTreant(1));
        Assert.That(VisibleFissures(), Is.Empty);
        Assert.That(_stomp.IsExecuting, Is.False);
        Call(_stomp, "AdvanceTracking", start + 2d);
        _stomp.OnStompAnimationFinished();
        Assert.That(victim.CurrentHealth, Is.EqualTo(100));
        Assert.That(VisibleFissures(), Is.Empty);
        Set(controller, "_waitEndsAt", -1d);
        controller.ExecuteBehavior();
        // 추적 가시 뒤의 짧은 휴식은 탈진으로 대체되고, 다음 일반 공격부터 이어집니다.
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("CleaveAndSlam"));
    }

    [TestCase(0f)]
    [TestCase(12f)]
    public void LastTreantDuringInvasion_CancelsRemainingWavesAndSkipsFinalRest(float playerDistance)
    {
        var controller = PrepareController(4000);
        Call(controller, "OnEnable");
        var rule = _boss.GetComponent<BossDamageRule>();
        for (int i = 0; i < 16 && !(bool)Read(_stomp, "FinishWithRootInvasion"); i++)
            Call(controller, "AdvanceStep");
        Assert.That(Read(_stomp, "FinishWithRootInvasion"), Is.True);
        Set(_stomp, "_isExecuting", true);
        typeof(BossEnemyController).GetField("_executingAbility", Hidden).SetValue(controller, _stomp);
        Call(_stomp, "BeginRootInvasion", 10d);
        var victim = Player(Vector2.right * playerDistance).GetComponent<EnemyAbilityDamageReceiver>();
        NotifyTreant(RegisterTreant(1));
        Assert.That(_stomp.IsExecuting, Is.False);
        Assert.That(rule.IsExposed, Is.True);
        Call(_stomp, "AdvanceRootInvasion", 13d);
        controller.ExecuteBehavior();
        Call(_stomp, "AdvanceRootInvasion", 15.1d);
        controller.ExecuteBehavior();
        Assert.That(victim.CurrentHealth, Is.EqualTo(100));
        Assert.That(typeof(BossStompAbility).GetField("_nextRootWave", Hidden).GetValue(_stomp), Is.EqualTo(0));
        Assert.That(rule.IsExposed, Is.True);
        Set(controller, "_waitEndsAt", -1d);
        controller.ExecuteBehavior();
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("DoubleCharge"));
        // 탈진과 휴식이 끝난 뒤 첫 공격은 현재 플레이어 거리로 다시 결정합니다.
        EnemyAbility expected = playerDistance == 0f ? _boss.GetComponent<BossCloseRangeAbility>() : _charge;
        Assert.That(CallSelectAbility(controller), Is.SameAs(expected));
        Assert.That(rule.IsExposed, Is.False);
    }

    [Test]
    public void LastTreantDuringRecovery_ReplacesRecoveryAndResetsWhenDisabled()
    {
        var controller = PrepareController(2000);
        Call(controller, "OnEnable");
        Call(controller, "AdvanceStep");
        Call(controller, "AdvanceStep");
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("Recovery"));
        NotifyTreant(RegisterTreant(1));
        controller.ExecuteBehavior();
        var rule = _boss.GetComponent<BossDamageRule>();
        Assert.That(rule.IsExposed, Is.True);
        Set(controller, "_waitEndsAt", -1d);
        controller.ExecuteBehavior();
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
        Assert.That(rule.IsExposed, Is.False);
        Call(controller, "BeginCycle");
        NotifyTreant(RegisterTreant(2));
        Call(controller, "OnDisable");
        Call(controller, "OnEnable");
        Call(controller, "BeginCycle");
        Assert.That(CallSelectAbility(controller), Is.SameAs(_boss.GetComponent<EnemySummonAbility>()));
        Assert.That(rule.IsExposed, Is.False);
    }

    [Test]
    public void ShieldBreak_ReleasesFragmentsOnlyWhenTheVisibleShieldDisappears()
    {
        var controller = PrepareController(2000);
        // 프리팹에 연결된 보호막이 사라질 때만 좌우 파편을 한 번 방출하는지 확인합니다.
        var shield = (SpriteRenderer)new SerializedObject(controller).FindProperty("summonShield").objectReferenceValue;
        Assert.That(shield, Is.Not.Null);
        shield.enabled = true;
        Call(controller, "UpdateSummonShield", 10d);
        Call(controller, "UpdateSummonShield", 10.1d);
        Assert.That(shield.enabled, Is.False);
        var fragments = _boss.GetComponentsInChildren<SpriteRenderer>()
            .Where(r => r.enabled && r.name == "Treant Hit Fragment").ToArray();
        Assert.That(fragments.Length, Is.EqualTo(6));
        Assert.That(fragments.Count(r => r.transform.localPosition.x < 0f), Is.EqualTo(3));
    }

    [Test]
    public void RootInvasion_OnlyFollowsLastBarrageBeforePhaseThreeRest()
    {
        var controller = PrepareController(4000);
        // 근접 대상이 있어도 추격 가시와 필살기 위치를 일반 연타가 대체하지 않아야 합니다.
        Player(Vector2.right * .5f);
        int barrages = 0;
        for (int index = 0; index < 16 && Read(controller, "CurrentStep").ToString() != "Rest"; index++)
        {
            if (Read(controller, "CurrentStep").ToString() == "StompBarrage")
            {
                barrages++;
                Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
                Assert.That(Read(_stomp, "TrackPlayer"), Is.EqualTo(barrages == 1));
                Assert.That(Read(_stomp, "FinishWithRootInvasion"), Is.EqualTo(barrages == 2));
            }
            Call(controller, "AdvanceStep");
        }
        Assert.That(barrages, Is.EqualTo(2));
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("Rest"));
    }

    private double BeginTracking()
    {
        var controller = PrepareController(4000);
        for (int i = 0; i < 5; i++) Call(controller, "AdvanceStep");
        Assert.That(Read(_stomp, "TrackPlayer"), Is.True);
        Set(_stomp, "_isExecuting", true);
        Call(_stomp, "BeginWarning");
        return (double)Read(_view, "GroundWarningStartedAt");
    }

    /// <summary>추적 5회 동안 대상과 겹치는 예고를 유지하고, 별도의 준비 뒤 같은 대상의 새 진행 방향을 막는지 확인합니다.</summary>
    [Test]
    public void Tracking_ReacquiresOriginalPlayerAfterFifthStrikeAndLocksFinisher()
    {
        var player = Player(Vector2.up * 6f);
        var body = player.AddComponent<Rigidbody2D>();
        body.linearVelocity = Vector2.up * 17f;
        double start = BeginTracking();
        var preview = typeof(BossSkillNetworkView).GetField("_attackWarning", Hidden).GetValue(_view);
        void Tick(double elapsed)
        {
            Call(_stomp, "AdvanceTracking", start + elapsed);
            Call(preview, "Tick", start + elapsed);
        }
        bool Warned(Vector2 point) => VisibleFissures().Any(r => Vector2.Distance(r.transform.position, point) < .01f);
        Assert.That(Warned(new Vector2(0f, 12.25f)), Is.True);
        var other = Player(Vector2.zero);
        Tick(.349d);
        Assert.That(VisibleFissures().Length, Is.EqualTo(1));
        for (int wave = 1; wave < 5; wave++)
        {
            // 한 번 고른 플레이어가 탐색 반경을 벗어나도 가까운 다른 플레이어로 바뀌지 않는다.
            var feet = new Vector2(8f * wave, 6f);
            player.transform.position = feet;
            Physics2D.SyncTransforms();
            double warningAt = wave * .351d;
            Tick(warningAt);
            var previous = new Vector2(feet.x - 8f, 12.25f);
            Assert.That(Warned(previous), Is.True);
            Assert.That(VisibleFissures().Length, Is.EqualTo(2));
            Assert.That(Warned(feet + Vector2.up * 6.25f), Is.True);
            var victim = Player(previous).GetComponent<EnemyAbilityDamageReceiver>();
            Tick(warningAt + .098d);
            Assert.That(victim.CurrentHealth, Is.EqualTo(100));
            Tick(warningAt + .10d);
            Tick(warningAt + .10d);
            Assert.That(victim.CurrentHealth, Is.EqualTo(30));
            Assert.That(Warned(previous), Is.False);
            Assert.That(VisibleFissures().Length, Is.EqualTo(1));
        }

        double fifth = 4 * .351d + .451d;
        Tick(fifth);
        _stomp.OnStompAnimationFinished();
        Call(_stomp, "Update");
        Assert.That(_stomp.IsExecuting, Is.True);
        Assert.That(VisibleFissures(), Is.Empty);

        // 대기 중 타깃이 바뀌어도 처음 쫓던 플레이어의 발과 이동 방향을 다시 읽습니다.
        Vector2 lastFeet = new(40f, 6f);
        player.transform.position = lastFeet;
        body.linearVelocity = Vector2.down * 14.5f;
        Physics2D.SyncTransforms();
        Tick(fifth + .899d);
        Assert.That(VisibleFissures(), Is.Empty);
        double finisher = fifth + .901d;
        Tick(finisher);
        Assert.That(VisibleFissures().Length, Is.EqualTo(4));
        Assert.That(Warned(lastFeet), Is.True);
        for (int i = -1; i <= 1; i++)
            Assert.That(Warned(lastFeet + new Vector2(i * 6.25f, -11.6f)), Is.True);

        player.transform.position = lastFeet + Vector2.down * 11.6f;
        Physics2D.SyncTransforms();
        Tick(finisher + .799d);
        Assert.That(player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(100));
        Tick(finisher + .801d);
        Assert.That(VisibleFissures(), Is.Empty);
        Assert.That(player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(30));
        Assert.That(other.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(100));
        _stomp.OnStompAnimationFinished();
        Call(_stomp, "Update");
        Assert.That(_stomp.IsExecuting, Is.False);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Tracking_TargetLossPreservesPendingStrikesButDisablingCancelsThem(bool disable)
    {
        var player = Player(Vector2.right * 7f);
        double start = BeginTracking();
        player.SetActive(false);
        var victim = Player(Vector2.right * 7f).GetComponent<EnemyAbilityDamageReceiver>();
        if (disable) Call(_stomp, "OnDisable");
        Call(_stomp, "AdvanceTracking", start + .36d);
        Assert.That(VisibleFissures().Length, Is.EqualTo(disable ? 0 : 1));
        Call(_stomp, "AdvanceTracking", start + .46d);
        Assert.That(victim.CurrentHealth, Is.EqualTo(disable ? 100 : 30));
        Assert.That(VisibleFissures(), Is.Empty);
    }

    [TestCase(0, 1.4, 21)]
    [TestCase(1, 2.5, 21)]
    [TestCase(2, 3.9, 40)]
    public void RootInvasion_HitsOnlyMarkedCellsOncePerWave(int wave, double seconds, int count)
    {
        Vector2 center = new(8f, -12f);
        Set(_stomp, "_warningCenter", center);
        Set(_stomp, "_isExecuting", true);
        Call(_stomp, "BeginRootInvasion", 10d);
        Set(_stomp, "_nextRootWave", wave);
        var players = new EnemyAbilityDamageReceiver[7, 7];
        for (int row = 0; row < 7; row++)
        for (int col = 0; col < 7; col++)
        {
            var player = Player(center + new Vector2(col - 3, 3 - row) * 6f);
            player.AddComponent<BoxCollider2D>().isTrigger = true;
            players[col, row] = player.GetComponent<EnemyAbilityDamageReceiver>();
        }
        Physics2D.SyncTransforms();
        double hitAt = 10.45d + seconds;
        Call(_stomp, "AdvanceRootInvasion", hitAt - .01d);
        Assert.That(players.Cast<EnemyAbilityDamageReceiver>().All(p => p.CurrentHealth == 100), Is.True);
        Call(_stomp, "AdvanceRootInvasion", hitAt + .01d);
        Call(_stomp, "AdvanceRootInvasion", hitAt + .02d);
        for (int row = 0; row < 7; row++)
        for (int col = 0; col < 7; col++)
        {
            bool hit = wave == 0 ? col % 2 == 1 : wave == 1 ? row % 2 == 1 : col % 2 == 0 || row % 2 == 0;
            Assert.That(players[col, row].CurrentHealth, Is.EqualTo(hit ? 30 : 100), $"({col}, {row})");
        }
        Assert.That(players.Cast<EnemyAbilityDamageReceiver>().Count(p => p.CurrentHealth == 30), Is.EqualTo(count));
        Call(_stomp, "OnDisable");
        Assert.That(_stomp.IsExecuting, Is.False);
    }

    [TestCase(0, -1, "Down")]
    [TestCase(-1, 0, "Left")]
    [TestCase(1, 0, "Right")]
    [TestCase(0, 1, "Up")]
    public void RootInvasion_BodyKeepsFacingThroughAllImpactsAndRecovery(int x, int y, string direction)
    {
        var controller = PrepareController(4000);
        var body = _boss.GetComponent<SpriteRenderer>();
        var original = body.sprite;
        var facing = new Vector2(x, y);
        Call(_stomp, "BeginRootInvasion", 10d);
        var cast = typeof(BossStompAbility).GetField("_invasion", Hidden).GetValue(_stomp);

        void CheckPose(double elapsed, int frame)
        {
            Call(controller, "UpdateRootInvasionVisual", cast, 10d + elapsed, facing);
            Assert.That(body.sprite.name, Is.EqualTo($"Stage1Boss_RootInvasion_{direction}_{frame:D2}"));
            Assert.That(body.sprite.pixelsPerUnit, Is.EqualTo(100f));
            Assert.That(Vector2.Distance(body.sprite.pivot, new Vector2(64f, 48.64f)), Is.LessThan(.01f));
        }

        CheckPose(.18d, 3);
        facing = -facing;
        CheckPose(.45d, 5);
        CheckPose(1.85d, 13);
        CheckPose(2.95d, 17);
        CheckPose(3.90d, 32);
        CheckPose(4.05d, 33);
        CheckPose(4.35d, 23);
        CheckPose(4.52d, 36);
        CheckPose(4.84d, 25);
        CheckPose(5.06d, 0);
        Call(controller, "ResetMovementVisual");
        Assert.That(body.sprite, Is.SameAs(original));
    }

    [TestCase("Spread", 30, 320, 192, 96f)]
    [TestCase("Fissure", 96, 96, 96, 48f)]
    [TestCase("Eruption", 120, 128, 160, 56f)]
    [TestCase("Finale", 120, 128, 160, 56f)]
    [TestCase("Shockwave", 14, 256, 256, 128f)]
    public void RootInvasion_PrefabFramesUseExpectedOrderSizeAndPivot(string sheet, int count, int width, int height, float pivotY)
    {
        using var view = new SerializedObject(_view);
        var frames = view.FindProperty($"root{sheet}Frames");
        Assert.That(frames.arraySize, Is.EqualTo(count));
        for (int i = 0; i < count; i++)
        {
            var frame = frames.GetArrayElementAtIndex(i).objectReferenceValue as Sprite;
            Assert.That(frame, Is.Not.Null, $"{sheet} {i}");
            Assert.That(frame.name, Is.EqualTo($"Treant_RootInvasion_{sheet}_{i:D3}"));
            Assert.That(frame.rect.size, Is.EqualTo(new Vector2(width, height)));
            Assert.That(frame.pixelsPerUnit, Is.EqualTo(16f));
            Assert.That(frame.pivot, Is.EqualTo(new Vector2(width * .5f, pivotY)));
        }
    }

    [Test]
    public void RootInvasion_FinalImpactHasOneNonLoopingClip()
    {
        using var view = new SerializedObject(_view);
        var cue = view.FindProperty("rootImpactSound").objectReferenceValue as TeamHJD.Game.Presentation.GameAudioCue;
        Assert.That(cue, Is.Not.Null);
        Assert.That(cue.Class, Is.Not.Null);
        Assert.That(cue.Loop, Is.False);
        Assert.That(cue.MaximumInstances, Is.EqualTo(1));
        Assert.That(cue.Clips, Has.Length.EqualTo(1));
        Assert.That(cue.Clips[0], Is.Not.Null);
        Assert.That(cue.Clips[0].name, Is.EqualTo("TreantRootImpact"));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void RootInvasion_OnlyLastWaveHasGiantRootsAndOneShockwaveUntilInterrupted(bool death)
    {
        var controller = PrepareController(4000);
        Call(_view, "PrepareRootVisual");
        var visual = typeof(BossSkillNetworkView).GetField("_rootVisual", Hidden).GetValue(_view);
        Call(_stomp, "BeginRootInvasion", 10d);
        var cast = typeof(BossStompAbility).GetField("_invasion", Hidden).GetValue(_stomp);
        var feet = new Vector2(3f, -2f);
        SpriteRenderer[] Visible(string sheet) => _view.GetComponentsInChildren<SpriteRenderer>(true)
            .Where(r => r.enabled && r.sprite != null && r.sprite.name.StartsWith("Treant_RootInvasion_" + sheet)).ToArray();

        foreach (double time in new[] { 12d, 13.1d })
        {
            Call(visual, "Draw", cast, time, feet);
            Assert.That(Visible("Eruption"), Has.Length.EqualTo(21));
            Assert.That(Visible("Finale"), Is.Empty);
            Assert.That(Visible("Shockwave"), Is.Empty);
        }
        // 두 번째 타격 후 0.21초에는 다음 안전칸 9곳에서 잔상이 지워지고 나머지 12곳에만 뿌리가 남습니다.
        Call(visual, "Draw", cast, 13.16d, feet);
        Assert.That(Visible("Eruption"), Has.Length.EqualTo(12));
        Call(visual, "Draw", cast, 14.15d, feet);
        var spore = (Sprite)Read(controller, "RootSporeSprite");
        Assert.That(spore, Is.Not.Null);
        Assert.That(_view.GetComponentsInChildren<SpriteRenderer>(true).Count(r => r.enabled && r.sprite == spore),
            Is.EqualTo(40));
        Call(visual, "Draw", cast, 14.5d, feet);
        Assert.That(Visible("Eruption"), Is.Empty);
        Assert.That(Visible("Finale"), Has.Length.EqualTo(40));
        Assert.That(Visible("Shockwave"), Has.Length.EqualTo(1));
        Assert.That(Vector2.Distance(Visible("Shockwave")[0].transform.position, feet), Is.LessThan(.001f));

        if (death) Call(controller, "UpdateDeathVisual", .01f);
        else
        {
            var motion = Read(_view, "CurrentExhaustion");
            motion.GetType().GetField("EndsAt").SetValue(motion, 17d);
            motion.GetType().GetField("Duration").SetValue(motion, 3f);
            Call(controller, "UpdateExhaustion", motion, 14.5d, Vector2.left);
        }
        Assert.That(Visible(""), Is.Empty);
    }

    /// <summary>플레이어 발밑과 진행 방향의 예고를 실제 타격 시각과 대조합니다. 후속 가시는 예측값과 최대 간격을 모두 확인합니다.</summary>
    /// <param name="damage">검사할 페이즈를 선택하기 위해 미리 적용하는 피해입니다.</param>
    /// <param name="remaining">이번 타격을 포함한 남은 파동 수입니다.</param>
    /// <param name="speed">플레이어가 위로 이동하는 초당 거리입니다.</param>
    /// <param name="lead">예고 중심이 발보다 앞서는 거리입니다. 단위는 월드 유닛입니다.</param>
    /// <param name="duration">예고에서 피해까지 걸리는 시간입니다. 단위는 초입니다.</param>
    /// <param name="spacing">첫 파동의 전방 거리 또는 후속 파동의 좌우 간격입니다. 단위는 월드 유닛입니다.</param>
    [TestCase(0, 1, 5f, 0f, .8f, 6.25f)]
    [TestCase(0, 1, 10f, 0f, .8f, 8f)]
    [TestCase(0, 1, 14.5f, 0f, .8f, 10.5f)]
    [TestCase(0, 1, 17f, 0f, .8f, 10.5f)]
    [TestCase(2000, 2, 14.5f, 0f, .65f, 8f)]
    [TestCase(2000, 1, 14.5f, 7.975f, .55f, 6.25f)]
    [TestCase(2000, 1, 17f, 8f, .55f, 6.25f)]
    [TestCase(2000, 1, 10f, 6.25f, .55f, 6.25f)]
    public void Stomp_WarnsAtFeetAndAheadThenBlocksPredictedRoute(int damage, int remaining, float speed,
        float lead, float duration, float spacing)
    {
        var controller = PrepareController(damage);
        for (int step = 0; step < 3; step++) Call(controller, "AdvanceStep");
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo(damage == 0 ? "Stomp" : "DoubleStomp"));
        var player = Player(Vector2.right * 8f);
        player.AddComponent<Rigidbody2D>().linearVelocity = Vector2.up * speed;
        Set(_stomp, "_remainingWaves", remaining);
        Set(_stomp, "_isExecuting", true);
        Call(_stomp, "BeginWarning");
        var expected = (Vector2)player.transform.position + Vector2.up * lead;
        Assert.That(VisibleCircles(), Is.Empty);
        Assert.That(_boss.transform.Find("StompWarning/Fill").GetComponent<MeshRenderer>().enabled, Is.False);
        Assert.That(_boss.transform.Find("Rupture Countdown"), Is.Null);
        var cracks = VisibleFissures();
        var offsets = lead == 0f ? new[] { Vector2.zero, Vector2.up * spacing }
            : new[] { Vector2.zero, Vector2.left * spacing, Vector2.right * spacing };
        Assert.That(cracks.Length, Is.EqualTo(offsets.Length));
        foreach (var offset in offsets)
            Assert.That(cracks.Count(r => Vector2.Distance(r.transform.position, expected + offset) < .01f), Is.EqualTo(1));
        var crack = cracks.Single(r => Vector2.Distance(r.transform.position, expected) < .01f);
        var firstFrame = crack.sprite;
        Assert.That(firstFrame.name, Is.EqualTo("Treant_RootWarning_00"));
        Assert.That(crack.bounds.size.x, Is.EqualTo(6f).Within(.01f));
        var preview = typeof(BossSkillNetworkView).GetField("_attackWarning", Hidden).GetValue(_view);
        double start = (double)Read(_view, "GroundWarningStartedAt");
        double damageAt = (double)typeof(BossStompAbility).GetField("_damageAt", Hidden).GetValue(_stomp);
        Assert.That(damageAt - start, Is.EqualTo(duration).Within(.001d));
        Call(preview, "Tick", start + duration * .5d);
        var middleFrame = crack.sprite;
        Assert.That(middleFrame, Is.Not.SameAs(firstFrame));
        Call(preview, "Tick", start + duration * .5d);
        Assert.That(crack.sprite, Is.SameAs(middleFrame));
        Call(preview, "Tick", start + duration - .12d);
        Assert.That(crack.sprite.name, Is.EqualTo("Treant_RootWarning_14"));
        Call(preview, "Tick", start + duration * .95d);
        Assert.That(crack.sprite.name, Is.EqualTo("Treant_RootWarning_15"));
        Assert.That(crack.transform.lossyScale.x, Is.EqualTo(6f).Within(.01f));
        Assert.That(Vector2.Distance(crack.transform.position, expected), Is.LessThan(.01f));
        player.transform.position += Vector3.left * 14f;
        var victims = offsets.Select(offset => Player(expected + offset)).ToArray();
        Physics2D.SyncTransforms();
        Call(_stomp, "ResolveStrikes");
        Assert.That(crack.enabled, Is.False);
        var scar = _boss.GetComponentsInChildren<SpriteRenderer>().Single(r => r.enabled && r.name == "Root Scar" &&
            Vector2.Distance(r.transform.position, expected) < .01f);
        Assert.That(scar.sprite, Is.SameAs(crack.sprite));
        Assert.That(Vector2.Distance(scar.transform.position, expected), Is.LessThan(.01f));
        // 두 번째 파동은 가시만 더 높이 솟고, 발밑의 원형 자국은 예고한 지름을 유지합니다.
        Vector3 scale = scar.transform.parent.lossyScale;
        Assert.That(scale.y / scale.x, Is.EqualTo(damage == 2000 && remaining == 1 ? 1.18f : 1f).Within(.001f));
        Vector3 scarScale = scar.transform.lossyScale;
        Assert.That(scarScale.y / scarScale.x, Is.EqualTo(1f).Within(.001f));
        Assert.That(player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(100));
        foreach (var victim in victims)
            Assert.That(victim.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(30));
    }

    /// <summary>첫 파동과 정지 대상은 발밑을 공격합니다. 달리는 대상은 두 번째 예고를 보고 멈추거나 옆으로 피할 수 있습니다.</summary>
    /// <param name="remaining">첫 파동은 2, 후속 파동은 1입니다.</param>
    /// <param name="speed">예고 순간에 관측할 초당 이동 거리입니다. 처음부터 정지한 경우도 포함합니다.</param>
    [TestCase(2, 0f)]
    [TestCase(1, 0f)]
    [TestCase(2, 14.5f)]
    [TestCase(1, 14.5f)]
    public void PhaseTwoSpikes_CoverStationaryFeetAndStraightRunButAllowSidestep(int remaining, float speed)
    {
        var controller = PrepareController(2000);
        for (int step = 0; step < 3; step++) Call(controller, "AdvanceStep");
        Vector2 feet = Vector2.right * 12f;
        var stopped = Player(feet);
        var body = stopped.AddComponent<Rigidbody2D>();
        body.linearVelocity = Vector2.up * speed;
        Set(_stomp, "_remainingWaves", remaining);
        Set(_stomp, "_isExecuting", true);
        Call(_stomp, "BeginWarning");
        bool blocksPath = remaining == 1 && speed > 0f;
        Assert.That(VisibleFissures().Count(r => Vector2.Distance(r.transform.position, feet) < .01f),
            Is.EqualTo(blocksPath ? 0 : 1));

        // 예고 직후에는 멈춥니다. 보행을 유지한 경우의 도착점과 범위 밖으로 벗어난 지점도 같은 파동에서 검사합니다.
        body.linearVelocity = Vector2.zero;
        var runner = Player(feet + Vector2.up * (speed * (remaining == 2 ? .65f : .55f)));
        var dodged = Player(feet + Vector2.right * 4f + Vector2.down * 4f);
        Call(_stomp, "ResolveStrikes");
        Assert.That(stopped.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(blocksPath ? 100 : 30));
        Assert.That(runner.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(30));
        Assert.That(dodged.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(100));
    }

    /// <summary>정지한 플레이어의 발을 중심으로 가장 가까운 트렌트의 접근 방향에 수직인 가시가 놓이는지 확인합니다.</summary>
    /// <param name="coincident">가까운 트렌트가 플레이어와 겹쳐 더 먼 트렌트에서 방향을 구해야 하면 true입니다.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void PhaseTwoFollowupSpikes_UseNearestSummonDirectionForStationaryPlayer(bool coincident)
    {
        var controller = PrepareController(2000);
        for (int step = 0; step < 3; step++) Call(controller, "AdvanceStep");
        Vector2 feet = Vector2.right * 16f;
        Player(feet);
        RegisterTreant(1).transform.position = feet + Vector2.right * 8f;
        RegisterTreant(2).transform.position = coincident ? feet : feet + Vector2.down * 4f;
        Set(_stomp, "_remainingWaves", 1);
        Set(_stomp, "_isExecuting", true);
        Call(_stomp, "BeginWarning");

        Vector2 side = (coincident ? Vector2.up : Vector2.right) * 6.25f;
        var cracks = VisibleFissures();
        Assert.That(cracks, Has.Length.EqualTo(3));
        foreach (var center in new[] { feet, feet + side, feet - side })
            Assert.That(cracks.Count(r => Vector2.Distance(r.transform.position, center) < .01f), Is.EqualTo(1));
    }

    /// <summary>
    /// 2페이즈 후속 가시의 전방이 막히면 발밑으로 돌아오고, 옆이 막히면 그 방향만 제외합니다.
    /// 예고한 칸에만 피해가 들어오고, 전방이 열려 있으면 제자리에서 멈춘 플레이어가 안전해야 합니다.
    /// </summary>
    /// <param name="blockCenter">대상과 전방 위치 사이에 벽을 두면 true입니다.</param>
    /// <param name="blockBothSides">전방 두 옆 칸을 모두 막아 가운데만 남기는 조건입니다.</param>
    [TestCase(true, false)]
    [TestCase(false, false)]
    [TestCase(false, true)]
    public void PhaseTwoFollowupSpikes_AvoidWallsInWarningAndDamage(bool blockCenter, bool blockBothSides)
    {
        var controller = PrepareController(2000);
        for (int step = 0; step < 3; step++) Call(controller, "AdvanceStep");
        Vector2 feet = Vector2.right * 16f;
        Vector2 predicted = feet + Vector2.up * 8f;
        Vector2 side = Vector2.right * 6.25f;
        var player = Player(feet).AddComponent<Rigidbody2D>();
        player.linearVelocity = Vector2.up * 17f;
        var wall = new GameObject("Wall");
        SceneManager.MoveGameObjectToScene(wall, _scene);
        wall.transform.position = blockCenter ? feet + Vector2.up * 4f : predicted - side;
        wall.AddComponent<BoxCollider2D>();
        if (blockBothSides)
        {
            var otherWall = new GameObject("Right Wall");
            SceneManager.MoveGameObjectToScene(otherWall, _scene);
            otherWall.transform.position = predicted + side;
            otherWall.AddComponent<BoxCollider2D>();
        }
        Physics2D.SyncTransforms();
        Set(_stomp, "_remainingWaves", 1);
        Set(_stomp, "_isExecuting", true);
        Call(_stomp, "BeginWarning");

        Vector2 center = blockCenter ? feet : predicted;
        var expected = blockCenter ? new[] { center, center - side, center + side }
            : blockBothSides ? new[] { center } : new[] { center, center + side };
        var cracks = VisibleFissures();
        Assert.That(cracks.Length, Is.EqualTo(expected.Length));
        foreach (var point in expected)
            Assert.That(cracks.Count(r => Vector2.Distance(r.transform.position, point) < .01f), Is.EqualTo(1));

        var victims = expected.Select(point => Player(point).GetComponent<EnemyAbilityDamageReceiver>()).ToArray();
        var safe = Player(blockCenter ? predicted : predicted - side).GetComponent<EnemyAbilityDamageReceiver>();
        Call(_stomp, "ResolveStrikes");
        foreach (var victim in victims) Assert.That(victim.CurrentHealth, Is.EqualTo(30));
        Assert.That(safe.CurrentHealth, Is.EqualTo(100));
        Assert.That(player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(blockCenter ? 30 : 100));
    }

    // 1페이즈 예고 후 14.5유닛/초로 0.8초간 직진하면 11.6유닛에 도달합니다.
    // 직진한 대상만 맞고, 옆으로 벗어난 플레이어는 피해를 받지 않아야 합니다.
    [Test]
    public void OpeningStomp_LocksDiagonalPredictionAndAllowsSidestep()
    {
        var controller = PrepareController(0);
        for (int i = 0; i < 3; i++) Call(controller, "AdvanceStep");
        var origin = Vector2.right * 8f;
        var player = Player(origin);
        var heading = new Vector2(-1f, 1f).normalized;
        var body = player.AddComponent<Rigidbody2D>();
        body.linearVelocity = heading * 14.5f;
        Set(_stomp, "_remainingWaves", 1);
        Set(_stomp, "_isExecuting", true);
        Call(_stomp, "BeginWarning");
        Vector2 ahead = origin + heading * 10.5f;
        Assert.That(VisibleFissures().Any(r => Vector2.Distance(r.transform.position, ahead) < .01f), Is.True);

        player.transform.position = origin + heading * 11.6f;
        var dodged = Player(origin + Vector2.Perpendicular(heading) * 6f);
        Physics2D.SyncTransforms();
        Call(_stomp, "ResolveStrikes");
        Assert.That(player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(30));
        Assert.That(dodged.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(100));
        Assert.That(_boss.GetComponentsInChildren<SpriteRenderer>().Any(r => r.name == "Root Scar" &&
            r.enabled && Vector2.Distance(r.transform.position, ahead) < .01f), Is.True);
    }

    [TestCase(0f)]
    [TestCase(5f)]
    public void Stomp_OnlyTargetsFeetWhenWalkingCannotClearTheCircle(float speed)
    {
        var player = Player(Vector2.right * 8f);
        player.AddComponent<Rigidbody2D>().linearVelocity = Vector2.up * speed;
        Set(_stomp, "_remainingWaves", 1);
        Call(_stomp, "BeginWarning");
        Assert.That(VisibleFissures().Single().transform.position, Is.EqualTo(player.transform.position));
    }

    [Test]
    public void Barrage_WarnsAtFeetAndAcrossTheEscapeRouteAndHitsEachPlayerOnce()
    {
        Set(_stomp, "_isExecuting", true);
        var player = Player(Vector2.right * 6f);
        player.AddComponent<Rigidbody2D>().linearVelocity = Vector2.up * 17f;
        typeof(BossStompAbility).GetProperty("UseBarrage", Hidden).SetValue(_stomp, true);
        Call(_stomp, "BeginWarning");
        var centers = VisibleFissures().Select(r => (Vector2)r.transform.position).ToArray();
        Assert.That(centers.Length, Is.EqualTo(4));
        Assert.That(centers.Count(p => Vector2.Distance(p, player.transform.position) < .01f), Is.EqualTo(1));
        for (int i = -1; i <= 1; i++)
            Assert.That(centers.Any(p => Vector2.Distance(p, new Vector2(6f + 6.25f * i, 6.25f)) < .01f), Is.True);
        _boss.transform.position += Vector3.left;
        Call(_view, "LateUpdate");
        var fills = _boss.GetComponentsInChildren<MeshRenderer>().Where(r => r.enabled && r.name == "Fill").ToArray();
        Assert.That(fills, Is.Empty);
        Assert.That(VisibleCircles(), Is.Empty);
        var cracks = VisibleFissures();
        Assert.That(cracks.Length, Is.EqualTo(4));
        foreach (var center in centers)
            Assert.That(cracks.Count(r => Vector2.Distance(r.transform.position, center) < .01f), Is.EqualTo(1));
        var others = centers.Where(p => p.y > .1f).Select(p => Player(p)).ToArray();
        Call(_stomp, "ResolveStrikes");
        Assert.That(VisibleFissures(), Is.Empty);
        foreach (var target in others.Append(player))
            Assert.That(target.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(30));
        Assert.That(_boss.GetComponentsInChildren<MeshRenderer>().Any(r => r.enabled && r.name == "Fill"), Is.False);
    }

    [Test]
    public void Stomp_SpikesRiseQuicklyAndLeaveAFadingScarAtTheStrike()
    {
        var effect = _boss.GetComponent<BossGroundRuptureVisual>();
        var center = new Vector2(5f, 3f);
        _view.PlayGroundRupture(center, 3f);
        var spike = _boss.transform.Find("GroundRupture0").GetComponent<SpriteRenderer>();
        var scar = spike.transform.Find("Root Scar").GetComponent<SpriteRenderer>();
        Assert.That(spike.sprite.name, Does.EndWith("_05"));
        Assert.That(scar.sortingOrder, Is.LessThan(spike.sortingOrder));
        Assert.That(Vector2.Distance(scar.transform.position, center), Is.LessThan(.01f));
        Assert.That(scar.bounds.size.x, Is.EqualTo(6f).Within(.01f));
        Call(effect, "DrawTreantSpike", 0, .045f);
        Assert.That(spike.sprite.name, Does.EndWith("_07"));
        Call(effect, "DrawTreantSpike", 0, .065f);
        Assert.That(spike.sprite.name, Does.EndWith("_08"));
        Call(effect, "DrawTreantSpike", 0, .19f);
        Assert.That(spike.sprite.name, Does.EndWith("_14"));
        Call(effect, "DrawTreantSpike", 0, .27f);
        Assert.That(spike.sprite.name, Does.EndWith("_16"));
        Call(effect, "DrawTreantSpike", 0, .51f);
        Assert.That(spike.enabled, Is.False);
        Assert.That(scar.enabled, Is.True);
        Assert.That(scar.color.a, Is.InRange(.1f, .6f));
        Call(effect, "DrawTreantSpike", 0, .73f);
        Assert.That(scar.enabled, Is.False);
    }

    [Test]
    public void Barrage_SecondWaveReaimsWithoutMovingPreviousSpikes()
    {
        Set(_stomp, "_isExecuting", true);
        var player = Player(Vector2.right * 6f);
        typeof(BossStompAbility).GetProperty("UseBarrage", Hidden).SetValue(_stomp, true);
        var effect = _boss.GetComponent<BossGroundRuptureVisual>();
        SpriteRenderer[] Spikes() => (SpriteRenderer[])typeof(BossGroundRuptureVisual)
            .GetField("renderers", Hidden).GetValue(effect);

        Call(_stomp, "BeginWarning");
        Call(_stomp, "ResolveStrikes");
        var first = Spikes().Where(r => r.enabled).ToDictionary(r => r, r => r.transform.position);
        Assert.That(first.Count, Is.EqualTo(4));
        player.transform.position = Vector3.left * 6f;
        player.AddComponent<Rigidbody2D>().linearVelocity = Vector2.down * 17f;
        Physics2D.SyncTransforms();
        Call(_stomp, "BeginWarning");
        var secondCenters = VisibleFissures().Select(r => (Vector2)r.transform.position).ToArray();
        Assert.That(secondCenters.Length, Is.EqualTo(4));
        Assert.That(secondCenters.Count(point => Mathf.Abs(point.y + 6.25f) < .01f), Is.EqualTo(3));
        Call(_stomp, "ResolveStrikes");
        _boss.transform.position += Vector3.up;
        Call(effect, "LateUpdate");
        Assert.That(Spikes().Count(r => r.enabled), Is.EqualTo(8));
        foreach (var pair in first)
            Assert.That(Vector3.Distance(pair.Key.transform.position, pair.Value), Is.LessThan(.0001f));
        var second = Spikes().Where(r => r.enabled && !first.ContainsKey(r)).ToArray();
        foreach (var center in secondCenters)
            Assert.That(second.Count(r => Vector2.Distance(r.transform.position, center) < .01f), Is.EqualTo(1));
        var scars = _boss.GetComponentsInChildren<SpriteRenderer>().Where(r => r.name == "Root Scar").ToArray();
        Assert.That(scars.Count(r => r.enabled), Is.EqualTo(8));
        effect.Clear();
        Assert.That(Spikes().Any(r => r.enabled), Is.False);
        Assert.That(scars.Any(r => r.enabled), Is.False);
    }

    [TestCase(14.99f, true)]
    [TestCase(15f, true)]
    [TestCase(15.01f, false)]
    [TestCase(19f, false)]
    public void Stomp_PrefersPlayersOnlyInsideSearchRadius(float distance, bool inRange)
    {
        var candidate = Player(Vector2.right * distance);
        var detection = candidate.transform.Find("Feet").gameObject.AddComponent<CircleCollider2D>();
        detection.isTrigger = true;
        detection.radius = 4.5f;
        var assigned = Player(Vector2.left * 23f);
        assigned.GetComponent<TargetableComponent>().SetTargetType(TargetType.Turret);
        Physics2D.SyncTransforms();
        var selected = typeof(BossStompAbility).GetMethod("FindWarningTarget", Hidden).Invoke(_stomp, null);
        Assert.That(selected, Is.SameAs((inRange ? candidate : assigned).GetComponent<TargetableComponent>()));
    }

    [Test]
    public void Stomp_RejectsPlayerWhoLeftFieldAfterWarning()
    {
        var player = Player(Vector2.zero);
        using var clock = new MatchClock(new MatchId("stomp"), new UnityTimestampSource());
        using var service = BindFieldPlayer(player, clock);
        FieldSimulationActor.Attach(_boss, clock);
        var outsider = Player(Vector2.zero);
        using var otherClock = new MatchClock(new MatchId("other"), new UnityTimestampSource());
        using var otherService = BindFieldPlayer(outsider, otherClock);
        var presence = player.GetComponent<PlayerMatchPresence>();
        var health = player.GetComponent<EnemyAbilityDamageReceiver>();
        Set(_stomp, "_isExecuting", true);
        presence.Report(MatchPlayerLocation.Spaceship);
        Call(_stomp, "ApplyStrikes", Vector2.zero, 1, 0);
        Assert.That(health.CurrentHealth, Is.EqualTo(100));

        presence.Report(MatchPlayerLocation.Field);
        Call(_stomp, "ApplyStrikes", Vector2.zero, 1, 0);
        Assert.That(health.CurrentHealth, Is.EqualTo(30));
        Assert.That(outsider.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(100));
    }

    [Test]
    public void KingLanding_SkipsPausedPlayerUntilTheirFieldClockResumes()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Enemies/Runtime/Boss/SlimeKing.prefab");
        var king = (GameObject)PrefabUtility.InstantiatePrefab(prefab, _scene);
        var ability = king.GetComponent<SlimeKingSpikeAbility>();
        Call(ability, "Awake");
        var player = Player(Vector2.zero);
        using var clock = new MatchClock(new MatchId("king"), new UnityTimestampSource());
        using var service = BindFieldPlayer(player, clock);
        var health = player.GetComponent<EnemyAbilityDamageReceiver>();
        typeof(BossCloseRangeAbility).GetField("_isExecuting", Hidden).SetValue(ability, true);
        clock.SetPaused(true);
        Call(ability, "ApplyAreaDamage", Vector2.zero, 2.2f);
        Assert.That(health.CurrentHealth, Is.EqualTo(100));
        clock.SetPaused(false);
        Call(ability, "ApplyAreaDamage", Vector2.zero, 2.2f);
        Assert.That(health.CurrentHealth, Is.LessThan(100));
    }

    [Test]
    public void KingLanding_ExcludesPlayerInShipAtSamePosition()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Enemies/Runtime/Boss/SlimeKing.prefab");
        var king = (GameObject)PrefabUtility.InstantiatePrefab(prefab, _scene);
        var ability = king.GetComponent<SlimeKingSpikeAbility>();
        Call(ability, "Awake");
        var field = Player(Vector2.zero);
        var ship = Player(Vector2.zero);
        using var clock = new MatchClock(new MatchId("king"), new UnityTimestampSource());
        using var service = BindFieldPlayer(ship, clock);
        ship.GetComponent<PlayerMatchPresence>().Report(MatchPlayerLocation.Spaceship);
        typeof(BossCloseRangeAbility).GetField("_isExecuting", Hidden).SetValue(ability, true);
        Call(ability, "ApplyAreaDamage", Vector2.zero, 2.2f);
        Assert.That(field.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.LessThan(100));
        Assert.That(ship.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(100));
    }

    [Test]
    public void QueenGel_RejectsOtherMatchBeforeContactAndDuringSplash()
    {
        using var clock = new MatchClock(new MatchId("queen"), new UnityTimestampSource());
        using var otherClock = new MatchClock(new MatchId("other"), new UnityTimestampSource());
        var nearby = Player(Vector2.left * .2f);
        var outsider = Player(Vector2.right * .2f);
        using var local = BindFieldPlayer(nearby, clock);
        using var foreign = BindFieldPlayer(outsider, otherClock);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Prefabs/Enemies/Runtime/Projectile/SlimeQueenGel.prefab");
        var shot = ((GameObject)PrefabUtility.InstantiatePrefab(prefab, _scene)).GetComponent<SlimeQueenGelProjectile>();
        shot.transform.position = Vector3.zero;
        shot.BindOwner(FieldSimulationActor.Attach(_boss, clock));
        shot.Initialize(12, Vector2.right);
        Physics2D.SyncTransforms();

        typeof(EnemyDamageProjectile).GetMethod("OnTriggerEnter2D", Hidden)
            .Invoke(shot, new object[] { outsider.GetComponent<Collider2D>() });
        Assert.That(typeof(EnemyDamageProjectile).GetField("_hasHit", Hidden).GetValue(shot), Is.False);
        Assert.That(nearby.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(100));

        var direct = Player(Vector2.left * 1.5f);
        direct.GetComponent<TargetableComponent>().SetTargetType(TargetType.Turret);
        Call(shot, "OnHit", direct.GetComponent<TargetableComponent>());
        Assert.That(direct.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(88));
        Assert.That(nearby.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(88));
        Assert.That(outsider.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(100));
    }

    private static MatchPresenceService BindFieldPlayer(GameObject player, MatchClock clock)
    {
        var id = new PlayerId("boss-target");
        var config = new MatchConfig(clock.Snapshot.MatchId, MatchMode.Cooperative, new StageId("stage"),
            new DefinitionId("difficulty"), "test", 1, new[] { new PlayerLoadoutSnapshot(id, null) });
        var service = new MatchPresenceService(config, () => true, _ => { });
        player.AddComponent<PlayerMatchPresence>().Bind(service.RegisterActor(id), clock, default);
        return service;
    }

    [Test]
    public void Stomp_HitsBoundaryButIgnoresOverlappingUpperBodyOutside()
    {
        var edge = Player(Vector2.down * 3f);
        var outside = Player(Vector2.down * 3.01f);
        var upperBody = outside.GetComponent<CircleCollider2D>();
        upperBody.offset = Vector2.up * 1.5f;
        Physics2D.SyncTransforms();
        Set(_stomp, "_isExecuting", true);
        Call(_stomp, "ApplyStrikes", Vector2.zero, 1, 0);
        Assert.That(edge.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(30));
        Assert.That(outside.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(100));
    }

    [Test]
    public void Stomp_FirstCircleGrazingFeetDoesNotConsumeSecondCircleHit()
    {
        var player = Player(Vector2.right * 3.3f);
        player.transform.Find("Feet").GetComponent<CircleCollider2D>().radius = .5f;
        Physics2D.SyncTransforms();
        // 첫 원에 발 콜라이더만 걸쳐도 두 번째 원의 유효한 타격이 남는지 실제 배치 함수로 확인합니다.
        int layout = (int)typeof(BossStompAbility).Assembly.GetType("GroundStrikeLayout", true)
            .GetMethod("TreantSpikeLayout", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { Vector2.right });
        Set(_stomp, "_isExecuting", true);
        Call(_stomp, "ApplyStrikes", Vector2.zero, 2, layout);
        Assert.That(player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(30));
    }

    [TestCase(2.9f)]
    [TestCase(18f)]
    public void Recovery_EndsWithoutSideWarningsOrDamage(float distance)
    {
        var left = Player(Vector2.up * 4f);
        var right = Player(Vector2.down * 4f);
        Set(_charge, "_isExecuting", true);
        Set(_charge, "_remainingCharges", 1);
        Set(_charge, "_origin", Vector2.left * distance);
        Set(_charge, "_direction", Vector2.right);
        Call(_charge, "BeginRecovery");
        Assert.That(VisibleCircles(), Is.Empty);
        Assert.That(_charge.IsExecuting, Is.True);
        Set(_charge, "_stateEndsAt", -1d);
        Call(_charge, "FixedUpdate");
        Assert.That(_charge.IsExecuting, Is.False);
        Assert.That(VisibleCircles(), Is.Empty);
        Assert.That(left.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(100));
        Assert.That(right.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(100));
    }

    [Test]
    public void MovementVisual_UsesSeparateWorldSpaceParticles()
    {
        var controller = _boss.GetComponent<Stage1BossController>();
        Call(controller, "EmitDebris", Vector2.zero, 6, false);
        Call(controller, "EmitDebris", Vector2.right, 2, true);
        var debris = _boss.transform.Find("Movement Debris").GetComponent<ParticleSystem>();
        Assert.That(debris.main.simulationSpace, Is.EqualTo(ParticleSystemSimulationSpace.World));
        Assert.That(debris.particleCount, Is.EqualTo(8));
        debris.Stop(false, ParticleSystemStopBehavior.StopEmittingAndClear);
        Call(controller, "EmitDebris", Vector2.right, 2, true);
        Assert.That(debris.particleCount, Is.EqualTo(2));
        Assert.That(debris, Is.Not.SameAs(_boss.transform.Find("TreantHitBarkFX").GetComponent<ParticleSystem>()));
        Assert.That(_boss.GetComponentsInChildren<ParticleSystem>().Count(p => p.name == "Movement Debris"), Is.EqualTo(1));
    }

    [TestCase(0, -1)]
    [TestCase(0, 1)]
    [TestCase(-1, 0)]
    [TestCase(1, 0)]
    public void Walk_UsesTwoFootfallsAndClearsPoseWhenStopped(int x, int y)
    {
        var controller = _boss.GetComponent<Stage1BossController>();
        var animator = _boss.GetComponent<Animator>();
        var sprite = _boss.GetComponent<SpriteRenderer>();
        var properties = new MaterialPropertyBlock();
        Call(_boss.GetComponent<EnemyHitDeathVisual>(), "Awake");
        animator.Rebind();
        animator.SetBool("IsMoving", true);
        animator.SetFloat("MoveX", x);
        animator.SetFloat("MoveY", y);
        animator.SetFloat("MoveAnimSpeed", 1f);
        void Sample(float time)
        {
            animator.Play("Base Layer.Move", 0, time);
            animator.Update(0f);
            Call(controller, "UpdateWalkVisual");
            sprite.GetPropertyBlock(properties);
        }

        Sample(.30f);
        Assert.That(_boss.transform.Find("Movement Debris"), Is.Null);
        Sample(.40f);
        Assert.That(properties.GetVector("_HitSquash").y, Is.InRange(-.016f, -.014f));
        var support = _boss.transform.Find("Foot Contact").GetComponent<SpriteRenderer>();
        var second = _boss.transform.Find("Second Foot Contact").GetComponent<SpriteRenderer>();
        Assert.That(support.enabled, Is.True);
        Assert.That(second.enabled, Is.EqualTo(x != 0));
        float lean = properties.GetFloat("_HitLean");
        var debris = _boss.transform.Find("Movement Debris").GetComponent<ParticleSystem>();
        Assert.That(debris.particleCount, Is.EqualTo(2));
        Sample(.45f);
        Assert.That(debris.particleCount, Is.EqualTo(2));
        Sample(.90f);
        Assert.That(debris.particleCount, Is.EqualTo(4));
        Assert.That(Mathf.Sign(lean), Is.EqualTo(x == 0 ? (float)y : x));
        Assert.That(Mathf.Sign(properties.GetFloat("_HitLean")), Is.EqualTo(x == 0 ? (float)-y : x));
        animator.SetBool("IsMoving", false);
        Call(controller, "UpdateWalkVisual");
        Assert.That(support.enabled || second.enabled, Is.False);
        sprite.GetPropertyBlock(properties);
        Assert.That(properties.GetFloat("_HitLean"), Is.Zero);
        Assert.That(properties.GetVector("_HitSquash"), Is.EqualTo(Vector4.zero));
        Assert.That(_boss.transform.position, Is.EqualTo(Vector3.zero));
    }

    [Test]
    public void Walk_PlantsFootThenReleasesWithoutMovingPhysicsOrBaseShadow()
    {
        var controller = _boss.GetComponent<Stage1BossController>();
        var visual = _boss.GetComponent<EnemyHitDeathVisual>();
        Call(visual, "Awake");
        var baseShadow = _boss.transform.Find("Shadow");
        Vector3 rest = baseShadow.localPosition;
        Call(controller, "UpdateWalkPose", .34f, Vector2.right);
        Assert.That(_boss.GetComponent<SpriteRenderer>().sprite.name, Is.EqualTo("Treant_Stride_Right_0"));
        var contact = _boss.transform.Find("Foot Contact");
        Vector3 start = contact.position;
        _boss.transform.position = Vector3.right * .12f;
        Call(controller, "UpdateWalkPose", .38f, Vector2.right);
        Assert.That(Vector3.Distance(start, contact.position), Is.LessThan(.001f));
        Assert.That(((Vector2)Read(visual, "BodyOffset")).x, Is.EqualTo(-.12f).Within(.001f));
        Assert.That(_boss.transform.position, Is.EqualTo(Vector3.right * .12f));
        Assert.That(baseShadow.localPosition, Is.EqualTo(rest));

        _boss.transform.position = Vector3.right * .6f;
        Call(controller, "UpdateWalkPose", .51f, Vector2.right);
        Assert.That(((Vector2)Read(visual, "BodyOffset")).magnitude, Is.InRange(.01f, .20f));
        Call(controller, "UpdateWalkPose", .72f, Vector2.right);
        Assert.That(Read(visual, "BodyOffset"), Is.EqualTo(Vector2.zero));
        Call(controller, "UpdateWalkPose", .84f, Vector2.right);
        Assert.That(_boss.GetComponent<SpriteRenderer>().sprite.name, Is.EqualTo("Treant_Stride_Right_8"));
        _boss.transform.position = Vector3.up;
        Call(controller, "UpdateWalkPose", .87f, Vector2.up);
        Assert.That(Read(visual, "BodyOffset"), Is.EqualTo(Vector2.zero));
        Call(controller, "ResetMovementVisual");
        Assert.That(contact.GetComponent<SpriteRenderer>().enabled, Is.False);
    }

    [TestCase("Attack")]
    [TestCase("Stomp")]
    [TestCase("Roar")]
    public void AttackPose_DelaysChaseUntilAnimatorLeavesAttack(string state)
    {
        var controller = _boss.GetComponent<Stage1BossController>();
        var animator = _boss.GetComponent<Animator>();
        animator.Rebind();
        Call(_boss.GetComponent<EnemyAnimation>(), "Awake");
        Call(controller, "BeginCycle");
        Call(controller, "AdvanceStep");
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("Cleave"));
        Player(Vector2.right * .5f);
        animator.Play("Base Layer." + state, 0, .99f);
        animator.Update(0f);
        Assert.That(animator.GetCurrentAnimatorStateInfo(0).IsName("Base Layer." + state), Is.True);
        Assert.That(CallSelectAbility(controller), Is.Null);
        animator.Play("Base Layer.Idle", 0, 0f);
        animator.Update(0f);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_boss.GetComponent<BossCloseRangeAbility>()));
    }

    /// <summary>프리팹의 모든 근접 구간에서 1페이즈는 휘두르기 한 번, 2·3페이즈는 휘두르기와 내려찍기로 끝나는지 확인합니다.</summary>
    /// <param name="damage">최대 체력 6,000에서 각 페이즈에 진입하기 위해 미리 적용하는 피해량입니다.</param>
    /// <param name="step">해당 페이즈의 행동 배열에서 근접 공격이 배치된 위치입니다.</param>
    [TestCase(0, 1)]
    [TestCase(0, 5)]
    [TestCase(2000, 1)]
    [TestCase(2000, 4)]
    [TestCase(2000, 8)]
    [TestCase(4000, 1)]
    [TestCase(4000, 7)]
    public void MeleeCombo_StopsAtLastSwingForPhase(int damage, int step)
    {
        var controller = PrepareController(damage);
        for (int i = 0; i < step; i++) Call(controller, "AdvanceStep");
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var body = _boss.GetComponent<SpriteRenderer>();
        Player(Vector2.right * .5f);
        string combo = damage == 0 ? "Cleave" : "CleaveAndSlam";
        string[] motions = damage == 0 ? new[] { "Cleave" } : new[] { "Cleave", "Slam" };
        foreach (string motion in motions)
        {
            // 프리팹 순서와 플레이어 거리에 따라 다시 선택한 공격의 타수가 같아야 합니다.
            Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo(combo));
            Call(attack, "ResetCooldown");
            controller.ExecuteBehavior();
            Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo(combo));
            Assert.That(attack.IsExecuting, Is.True);

            // 내려찍기는 페이즈별로 다른 시간 동안 예고하고, 연계 간격은 첫 휘두르기의 시작부터 계산합니다.
            bool windup = motion == "Slam";
            Assert.That(Read(attack, "MeleeSkill"), Is.EqualTo(windup ? BossSkill.FissureSlam : BossSkill.Cleave));
            const float defaultHitDelay = 2f / 12f / .9f;
            float speed = _boss.GetComponent<Animator>().GetFloat("AttackAnimSpeed");
            float expectedSpeed = windup ? defaultHitDelay / (damage == 2000 ? .55f : .5f) : damage == 0 ? .6f : 1f;
            Assert.That(speed, Is.EqualTo(expectedSpeed).Within(.0001f));
            Assert.That((float)Read(attack, "HitDelay"), Is.EqualTo(defaultHitDelay / expectedSpeed).Within(.0001f));
            double nextUse = (double)typeof(EnemyAbility).GetField("_nextUseTime", Hidden).GetValue(attack);
            double interval = windup ? 1.8d : damage == 2000 ? 1.25d : 1.15d;
            Assert.That(nextUse - FieldSimulationTime.Seconds(attack), Is.EqualTo(interval).Within(.001d));

            // 타격 도중 방향이 바뀌어도 접촉 직전과 접촉 순간은 시작할 때 고른 방향을 유지합니다.
            _boss.GetComponent<EnemyAnimation>().SetFacingDirection(Vector2.left);
            Call(controller, "UpdateSwingVisual", 2f / 7f - .0001f);
            Assert.That(body.sprite.name, Is.EqualTo($"Treant_{motion}_Right_5"));
            Call(controller, "UpdateSwingVisual", 2f / 7f);
            Assert.That(body.sprite.name, Is.EqualTo($"Treant_{motion}_Right_6"));
            Call(controller, "ResetMovementVisual");

            // 첫 타 접근 기한이 지나도 연타를 끝내며 쿨타임 전에는 즉시 다음 타격이 나오지 않습니다.
            Set(controller, "_attackWaitEndsAt", -1d);
            attack.OnBossMeleeAttackFinished();
            controller.ExecuteBehavior();
            Assert.That(attack.IsExecuting, Is.False);
        }
        Assert.That(controller.IsResting, Is.True);
        Assert.That(Read(attack, "ComboHitIndex"), Is.EqualTo(0));
        // 1페이즈의 마지막 휘두르기 뒤에는 기본 후딜 1초를 포함해 총 2.2초 동안 쉽니다.
        double recovery = damage == 0 && step == 5 ? 2.2d : 1d;
        double deadline = (double)typeof(Stage1BossController).GetField("_waitEndsAt", Hidden).GetValue(controller);
        Assert.That(deadline - FieldSimulationTime.Seconds(controller), Is.EqualTo(recovery).Within(.001d));
    }

    /// <summary>돌진·가시 종료 직후 재공격을 막고 기존 후딜과 중복으로 기다리거나 다음 공격을 건너뛰지 않는지 검사합니다.</summary>
    /// <param name="index">다음 항목이 공격, 후딜 또는 휴식인 1페이즈 배열 위치입니다.</param>
    /// <param name="duration">다음 행동까지 한 번만 기다릴 시간입니다. 단위는 초입니다.</param>
    /// <param name="next">대기가 끝나면 진입해야 하는 배열의 공격 이름입니다.</param>
    [TestCase(0, 1d, "Cleave")]
    [TestCase(1, 1d, "Stomp")]
    [TestCase(5, 2.2d, "Charge")]
    public void OpeningRecovery_WaitsOnceBeforeNextAttack(int index, double duration, string next)
    {
        var controller = PrepareController(0);
        for (int i = 0; i < index; i++) Call(controller, "AdvanceStep");
        EnemyAbility completed = index == 0 ? _charge : _stomp;
        Call(controller, "OnAbilityCompleted", completed);
        Assert.That(CallSelectAbility(controller), Is.Null);
        double deadline = (double)typeof(Stage1BossController).GetField("_waitEndsAt", Hidden).GetValue(controller);
        Assert.That(deadline - FieldSimulationTime.Seconds(controller), Is.EqualTo(duration).Within(.001d));
        Set(controller, "_waitEndsAt", -1d);
        controller.ExecuteBehavior();
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo(next));
    }

    /// <summary>2페이즈의 공격 뒤에 후딜을 한 번만 적용하고 다음 공격이나 포효를 건너뛰지 않는지 확인합니다.</summary>
    /// <param name="index">프리팹에서 일반 공격, 포효 또는 사이클 마지막 가시가 배치된 위치입니다.</param>
    /// <param name="duration">모션 종료 후 다음 단계까지의 대기 시간입니다. 단위는 초입니다.</param>
    /// <param name="next">대기가 끝나면 진입해야 하는 기본 패턴입니다.</param>
    [TestCase(0, .7d, "CleaveAndSlam")]
    [TestCase(1, .7d, "DoubleStomp")]
    [TestCase(4, .7d, "Roar")]
    [TestCase(6, .8d, "Charge")]
    [TestCase(9, .7d, "Charge")]
    public void PhaseTwoRecovery_WaitsOnceAndPreservesNextStep(int index, double duration, string next)
    {
        var controller = PrepareController(2000);
        for (int i = 0; i < index; i++) Call(controller, "AdvanceStep");
        // 플레이어의 거리에 따라 기본 근접 단계도 가시로 바뀔 수 있습니다.
        EnemyAbility completed = index switch { 0 => _charge, 6 => _boss.GetComponent<EnemySummonAbility>(), _ => _stomp };
        Call(controller, "OnAbilityCompleted", completed);
        Assert.That(CallSelectAbility(controller), Is.Null);
        double deadline = (double)typeof(Stage1BossController).GetField("_waitEndsAt", Hidden).GetValue(controller);
        Assert.That(deadline - FieldSimulationTime.Seconds(controller), Is.EqualTo(duration).Within(.001d));
        Set(controller, "_waitEndsAt", -1d);
        controller.ExecuteBehavior();
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo(next));
    }

    /// <summary>3페이즈 포효, 추적 가시와 대침식이 끝났을 때 휴식이 겹치거나 다음 행동이 건너뛰어지지 않는지 확인합니다.</summary>
    /// <param name="step">프리팹의 3페이즈 배열에서 완료할 공격의 순서입니다.</param>
    /// <param name="duration">다음 행동까지 기다리는 시간입니다. 단위는 초입니다.</param>
    /// <param name="next">대기가 종료되면 준비할 행동입니다.</param>
    [TestCase(3, .8d, "DoubleCharge")]
    [TestCase(4, .4d, "StompBarrage")]
    [TestCase(5, 1.2d, "CleaveAndSlam")]
    [TestCase(8, 2d, "DoubleCharge")]
    public void PhaseThreeRecovery_PreservesTrackingAndInvasionOrder(int step, double duration, string next)
    {
        var controller = PrepareController(4000);
        for (int i = 0; i < step; i++) Call(controller, "AdvanceStep");
        EnemyAbility completed = step switch { 3 => _boss.GetComponent<EnemySummonAbility>(), 4 => _charge, _ => _stomp };
        Call(controller, "OnAbilityCompleted", completed);
        Assert.That(CallSelectAbility(controller), Is.Null);
        double deadline = (double)typeof(Stage1BossController).GetField("_waitEndsAt", Hidden).GetValue(controller);
        Assert.That(deadline - FieldSimulationTime.Seconds(controller), Is.EqualTo(duration).Within(.001d));
        Set(controller, "_waitEndsAt", -1d);
        controller.ExecuteBehavior();
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo(next));
    }

    /// <summary>첫 타가 끝났을 때 뿌리도 닿지 않거나 타깃이 사라지면 남은 연타를 취소하고 후딜을 적용합니다.</summary>
    /// <param name="loseTarget">타깃 참조까지 해제하면 true이며, false이면 사거리만 벗어납니다.</param>
    /// <param name="roll">후딜 뒤 12유닛 거리에서 가시와 돌진을 각각 검증하도록 고정한 선택값입니다.</param>
    [TestCase(false, .1f)]
    [TestCase(false, .9f)]
    [TestCase(true, .1f)]
    public void MeleeCombo_CancelsWhenPlayerEvadesOrLeaves(bool loseTarget, float roll)
    {
        // 첫 단계는 기본 돌진이므로 연타 취소 시 다음 공격을 소비하지 않고 후딜을 삽입해야 합니다.
        var controller = PrepareController(0);
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var player = Player(Vector2.right * .5f);
        controller.ExecuteBehavior();
        Assert.That(attack.IsExecuting, Is.True);
        player.transform.position = Vector2.right * 28.01f;
        if (loseTarget) _boss.GetComponent<EnemyTargeting>().SetTarget(null);
        Physics2D.SyncTransforms();

        attack.OnBossMeleeHit();
        attack.OnBossMeleeAttackFinished();
        controller.ExecuteBehavior();
        Assert.That(Read(attack, "ComboHitIndex"), Is.EqualTo(0));
        Assert.That(attack.IsExecuting, Is.False);
        Assert.That(controller.IsResting, Is.True);
        Assert.That(CallSelectAbility(controller), Is.Null);
        Assert.That(player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(100));
        Assert.That(_boss.transform.position, Is.EqualTo(Vector3.zero));
        Set(controller, "_waitEndsAt", -1d);
        controller.ExecuteBehavior();
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("Cleave"));
        if (!loseTarget)
        {
            player.transform.position = Vector2.right * 12f;
            Physics2D.SyncTransforms();
            Set(controller, "_phaseOneAttackRoll", roll);
            EnemyAbility expected = roll < .5f ? _stomp : _charge;
            Assert.That(CallSelectAbility(controller), Is.SameAs(expected));
        }
    }

    /// <summary>
    /// 첫 휘두르기 후 초당 14.5유닛으로 빠지는 상대에게 첫 타의 남은 대기시간을 건너뛰고 뿌리를 예고합니다.
    /// 좌우는 첫 타의 축으로 구분하며, 예고 방향과 실제 타격이 일치하고 다시 3타로 이어지지 않아야 합니다.
    /// </summary>
    /// <param name="damage">페이즈 진입에 필요한 누적 피해입니다.</param>
    /// <param name="side">직선 후퇴는 0, 위와 아래로 피하면 각각 1과 -1입니다.</param>
    /// <param name="windup">예고가 고정된 뒤 타격까지 기다릴 초입니다.</param>
    [TestCase(0, 0, .7f)]
    [TestCase(0, 1, .7f)]
    [TestCase(0, -1, .7f)]
    [TestCase(2000, 0, .65f)]
    [TestCase(2000, 1, .65f)]
    [TestCase(2000, -1, .65f)]
    [TestCase(4000, 0, .5f)]
    [TestCase(4000, 1, .5f)]
    [TestCase(4000, -1, .5f)]
    public void MeleeCombo_AnswersEvasionWithOneTelegraphedSlam(int damage, int side, float windup)
    {
        var controller = PrepareController(damage);
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var player = Player(Vector2.right * .5f);
        controller.ExecuteBehavior();
        Set(controller, "_followupRoll", .9f); // 연계 가능한 표본을 고정해 거리와 방향만 검사합니다.
        Vector2 velocity = (side == 0 ? Vector2.right : Vector2.up * side) * 14.5f;
        // 15유닛이면 위아래 모두 근접 연계 범위를 벗어나고, 가장 긴 예고가 끝나도 예상 위치가 뿌리 사거리 안에 남습니다.
        Vector2 position = side == 0 ? Vector2.right * 15f : new Vector2(.5f, 15f * side);
        player.transform.position = position;
        player.AddComponent<Rigidbody2D>().linearVelocity = velocity;
        Physics2D.SyncTransforms();
        attack.OnBossMeleeHit();
        attack.OnBossMeleeAttackFinished();
        controller.ExecuteBehavior();

        Assert.That(attack.IsExecuting, Is.True);
        Assert.That(Read(attack, "MeleeSkill"), Is.EqualTo(side == 0 ? BossSkill.RetreatSlam : BossSkill.FanSlam));
        Assert.That((float)Read(attack, "HitDelay"), Is.EqualTo(windup).Within(.001f));
        Call(controller, "UpdateSwingVisual", .2f);
        Vector2 predicted = position + velocity * windup;
        var center = _boss.transform.Find("Slam Fissure");
        Assert.That(Vector2.Distance(center.position, predicted.normalized * 14f), Is.LessThan(.001f));
        foreach (string branch in new[] { "Left", "Right" })
            Assert.That(_boss.transform.Find("Slam Fissure " + branch).GetComponent<SpriteRenderer>().enabled,
                Is.EqualTo(side != 0));

        player.transform.position = predicted;
        Physics2D.SyncTransforms();
        attack.OnBossMeleeHit();
        attack.OnBossMeleeHit();
        Assert.That(player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth,
            Is.EqualTo(60 - (controller.Phase - 1) * 5));
        attack.OnBossMeleeAttackFinished();
        controller.ExecuteBehavior();
        Assert.That(controller.IsResting, Is.True);
        Assert.That(Read(attack, "SlamOverride"), Is.Null);
        Assert.That(Read(attack, "ComboHitIndex"), Is.EqualTo(0));
    }

    /// <summary>
    /// 첫 타 도중 옆으로 크게 이동하면 1페이즈는 즉시 한 줄을 고정하고, 2·3페이즈는 일반 연계 대기를 시작합니다.
    /// 준비 도중 옆으로 더 멀어지면 남은 대기시간을 건너뛰고 부채꼴 내려찍기로 바꿉니다.
    /// </summary>
    /// <param name="damage">각 페이즈에 진입하기 위해 보스에게 미리 적용하는 피해량입니다.</param>
    /// <param name="leavesRange">첫 타의 대기시간이 끝나기 전에 플레이어가 연계 범위를 벗어나면 true입니다.</param>
    [TestCase(0, false)]
    [TestCase(0, true)]
    [TestCase(2000, false)]
    [TestCase(2000, true)]
    [TestCase(4000, false)]
    [TestCase(4000, true)]
    public void MeleeCombo_RechecksRangeBeforeCommittingToSlam(int damage, bool leavesRange)
    {
        var controller = PrepareController(damage);
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var player = Player(Vector2.right * .5f);
        controller.ExecuteBehavior();
        Set(controller, "_followupRoll", .9f); // 연계 가능한 표본을 고정해 거리와 방향만 검사합니다.

        // 보스 몸통이 위로 길어서 발이 12유닛 떨어져도 표면 간격은 4.8유닛 이내입니다.
        // 2페이즈는 발 기준 거리까지 정확히 12유닛인 지점에서 균열 사거리의 경계를 검사합니다.
        player.transform.position = new Vector2(damage == 2000 ? 0f : .5f, 12f);
        Physics2D.SyncTransforms();
        attack.OnBossMeleeHit();
        attack.OnBossMeleeAttackFinished();
        controller.ExecuteBehavior();

        if (damage == 0)
        {
            Assert.That(attack.IsExecuting, Is.True);
            Assert.That(Read(attack, "MeleeSkill"), Is.EqualTo(BossSkill.RetreatSlam));
            Vector2 locked = (Vector2)Read(attack, "PlayerAttackDirection");
            if (leavesRange) player.transform.position = new Vector2(.5f, 15f);
            Physics2D.SyncTransforms();
            controller.ExecuteBehavior();
            Assert.That(Read(attack, "PlayerAttackDirection"), Is.EqualTo(locked));
            attack.OnBossMeleeHit();
            attack.OnBossMeleeAttackFinished();
            controller.ExecuteBehavior();
            Assert.That(controller.IsResting, Is.True);
            Assert.That(Read(attack, "ComboHitIndex"), Is.Zero);
            return;
        }

        Assert.That(attack.IsExecuting, Is.False);

        Assert.That(controller.IsResting, Is.False);
        Assert.That(Read(attack, "ComboHitIndex"), Is.EqualTo(1));
        Assert.That(Read(attack, "IsOnCooldown"), Is.True);
        if (leavesRange)
        {
            player.transform.position = new Vector2(.5f, 15f);
            Physics2D.SyncTransforms();
        }
        else
        {
            // 제자리에 남은 경우에만 대기시간이 끝난 시점을 재현합니다.
            Call(attack, "ResetCooldown");
        }

        controller.ExecuteBehavior();
        Assert.That(attack.IsExecuting, Is.True);
        Assert.That(Read(attack, "MeleeSkill"), Is.EqualTo(leavesRange ? BossSkill.FanSlam : BossSkill.FissureSlam));
        Call(controller, "UpdateSwingVisual", .2f);
        var center = _boss.transform.Find("Slam Fissure").GetComponent<SpriteRenderer>();
        Assert.That(center.enabled, Is.True);
        float length = leavesRange ? 28f : damage == 2000 ? 12f : 14f;
        Assert.That(Vector2.Distance(center.transform.position, _boss.transform.position), Is.EqualTo(length * .5f).Within(.001f));
        foreach (string side in new[] { "Left", "Right" })
            Assert.That(_boss.transform.Find("Slam Fissure " + side).GetComponent<SpriteRenderer>().enabled,
                Is.EqualTo(leavesRange || damage == 4000));

        attack.OnBossMeleeHit();
        attack.OnBossMeleeHit();
        Assert.That(player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(damage == 2000 ? 55 : 50));
        attack.OnBossMeleeAttackFinished();
        controller.ExecuteBehavior();
        Assert.That(controller.IsResting, Is.True);
        Assert.That(Read(attack, "ComboHitIndex"), Is.Zero);
    }

    /// <summary>
    /// 2페이즈에서 몸통은 가깝지만 발이 12유닛 균열을 조금 넘어선 경우를 검증합니다.
    /// 짧은 내려찍기를 선택했다가 취소하지 않고, 옆으로 피한 대상을 향해 한 번만 내려찍습니다.
    /// </summary>
    [Test]
    public void MeleeCombo_UsesEvasionSlamWhenFeetExceedPhaseTwoFissureLength()
    {
        var controller = PrepareController(2000);
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var player = Player(Vector2.right * .5f);
        controller.ExecuteBehavior();
        player.transform.position = new Vector2(.5f, 12f);
        Physics2D.SyncTransforms();
        attack.OnBossMeleeHit();
        attack.OnBossMeleeAttackFinished();
        controller.ExecuteBehavior();

        Assert.That(attack.IsExecuting, Is.True);
        Assert.That(Read(attack, "MeleeSkill"), Is.EqualTo(BossSkill.FanSlam));
        attack.OnBossMeleeHit();
        Assert.That(player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(55));
        attack.OnBossMeleeAttackFinished();
        controller.ExecuteBehavior();
        Assert.That(controller.IsResting, Is.True);
    }

    /// <summary>보행 표본이 없어도 첫 타에서 이동한 방향으로 세 갈래를 고정합니다. 예고 뒤 갈래 사이로 피하면 피해가 없습니다.</summary>
    /// <param name="angle">시전 후 중앙에서 이동할 각도입니다. 좌우 20도는 갈래 중심이며 10도는 그 사이입니다.</param>
    /// <param name="health">타격 이후 플레이어의 예상 체력입니다.</param>
    [TestCase(-20f, 60)]
    [TestCase(10f, 100)]
    [TestCase(20f, 60)]
    public void MeleeCombo_FanLocksBranchesBeforeImpact(float angle, int health)
    {
        var controller = PrepareController(0);
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var player = Player(Vector2.right * .5f);
        controller.ExecuteBehavior();
        Set(controller, "_followupRoll", .9f); // 연계 가능한 표본을 고정해 거리와 방향만 검사합니다.
        player.transform.position = Vector2.up * 15f;
        Physics2D.SyncTransforms();
        attack.OnBossMeleeAttackFinished();
        controller.ExecuteBehavior();
        Assert.That(Read(attack, "MeleeSkill"), Is.EqualTo(BossSkill.FanSlam));
        player.transform.position = Quaternion.Euler(0f, 0f, angle) * Vector3.up * 15f;
        Physics2D.SyncTransforms();
        attack.OnBossMeleeHit();
        Assert.That(player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(health));
    }

    /// <summary>현재는 28유닛 안이어도 타격 전에 정면 범위를 벗어나면 균열을 낭비하지 않고 추격으로 전환합니다.</summary>
    [Test]
    public void MeleeCombo_PursuesWhenPredictedPositionIsOutOfRange()
    {
        var controller = PrepareController(0);
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var player = Player(Vector2.right * .5f);
        controller.ExecuteBehavior();
        Set(controller, "_followupRoll", .9f); // 연계 가능한 표본을 고정해 거리와 방향만 검사합니다.
        player.transform.position = Vector2.right * 18f;
        player.AddComponent<Rigidbody2D>().linearVelocity = Vector2.right * 14.5f;
        Physics2D.SyncTransforms();
        attack.OnBossMeleeAttackFinished();
        controller.ExecuteBehavior();

        Assert.That(attack.IsExecuting, Is.False);
        Assert.That(Read(attack, "ComboHitIndex"), Is.EqualTo(0));
        Assert.That(controller.IsResting, Is.True);
        Assert.That(typeof(Stage1BossController).GetField("_pursuitTarget", Hidden).GetValue(controller),
            Is.SameAs(player.GetComponent<TargetableComponent>()));
    }

    /// <summary>다른 플레이어가 바로 옆에 있어도 타깃이 바뀌면 진행 중인 연타를 넘기지 않습니다.</summary>
    [Test]
    public void MeleeCombo_DoesNotTransferToAnotherPlayer()
    {
        var controller = PrepareController(0);
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        Player(Vector2.right * .5f);
        controller.ExecuteBehavior();
        Player(Vector2.left * .5f);
        attack.OnBossMeleeAttackFinished();
        Call(attack, "ResetCooldown");
        controller.ExecuteBehavior();
        Assert.That(controller.IsResting, Is.True);
        Assert.That(attack.IsExecuting, Is.False);
    }

    /// <summary>가까운 플레이어에게 내려찍기를 예고한 뒤에는 첫 타의 축을 따라 고정된 중앙 균열 끝까지만 피해를 줍니다.</summary>
    /// <param name="damage">근접 내려찍기를 사용하는 페이즈로 진입하기 위한 피해량입니다.</param>
    /// <param name="distance">예고 후 플레이어가 이동한 전방 거리입니다. 단위는 월드 유닛입니다.</param>
    /// <param name="expectHit">고정된 균열의 끝을 포함해 피해를 받으면 true입니다.</param>
    [TestCase(2000, 12f, true)]
    [TestCase(2000, 12.01f, false)]
    [TestCase(4000, 14f, true)]
    [TestCase(4000, 14.01f, false)]
    public void MeleeCombo_SlamChecksFissureReach(int damage, float distance, bool expectHit)
    {
        var controller = PrepareController(damage);
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var player = Player(Vector2.right * .5f);
        controller.ExecuteBehavior();
        attack.OnBossMeleeAttackFinished();
        Call(attack, "ResetCooldown");
        controller.ExecuteBehavior();
        Assert.That(attack.IsExecuting, Is.True);
        Assert.That(Read(attack, "MeleeSkill"), Is.EqualTo(BossSkill.FissureSlam));

        player.transform.position = Vector2.right * distance;
        Physics2D.SyncTransforms();
        attack.OnBossMeleeHit();
        int health = player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth;
        Assert.That(health, Is.EqualTo(expectHit ? (damage == 2000 ? 55 : 50) : 100));
        attack.OnBossMeleeAttackFinished();
        controller.ExecuteBehavior();
        Assert.That(controller.IsResting, Is.True);
    }

    /// <summary>시설에는 휘두르기 후 2·3페이즈에서만 몸통 내려찍기를 사용하며 플레이어용 균열은 생성하지 않습니다.</summary>
    /// <param name="damage">시설 공격을 확인할 페이즈로 진입하기 위한 피해량입니다.</param>
    [TestCase(0)]
    [TestCase(2000)]
    [TestCase(4000)]
    public void MeleeCombo_FacilityUsesOnlyBodyStrikes(int damage)
    {
        var controller = PrepareController(damage);
        Call(controller, "AdvanceStep");
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        Player(Vector2.right * .5f).GetComponent<TargetableComponent>().SetTargetType(TargetType.Turret);
        controller.ExecuteBehavior();
        Assert.That(attack.IsExecuting, Is.True);
        Assert.That(Read(attack, "MeleeSkill"), Is.EqualTo(BossSkill.Cleave));
        attack.OnBossMeleeAttackFinished();
        Call(attack, "ResetCooldown");
        controller.ExecuteBehavior();
        if (damage != 0)
        {
            Assert.That(attack.IsExecuting, Is.True);
            Assert.That(Read(attack, "MeleeSkill"), Is.EqualTo(BossSkill.Slam));
            attack.OnBossMeleeAttackFinished();
            controller.ExecuteBehavior();
        }
        Assert.That(attack.IsExecuting, Is.False);
        Assert.That(controller.IsResting, Is.True);
    }

    /// <summary>발 피벗이 고정된 균열 폭을 벗어나면 빗나가고 몸통과 균열이 겹쳐도 한 번만 맞습니다.</summary>
    /// <param name="x">시전 후 플레이어의 전방 거리입니다.</param>
    /// <param name="y">시전 후 옆으로 이동한 거리입니다. 반폭 1.3을 기준으로 비교합니다.</param>
    /// <param name="health">타격 이벤트 후 기대하는 체력입니다.</param>
    [TestCase(7f, 1.29f, 55)]
    [TestCase(7f, 1.31f, 100)]
    [TestCase(.5f, 0f, 55)]
    public void Slam_LocksDirectionAndHitsOnlyOnce(float x, float y, int health)
    {
        PrepareController(2000);
        var player = Player(Vector2.right * 7f);
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        typeof(BossCloseRangeAbility).GetProperty("ComboHitIndex", Hidden).SetValue(attack, 1);
        Assert.That(attack.TryUse(), Is.True);
        player.transform.position = new Vector2(x, y);
        Physics2D.SyncTransforms();
        attack.OnBossMeleeHit();
        Assert.That(player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(health));
    }

    /// <summary>돌진 뒤 긴 파열이 닿지 않는 거리에서 단독 내려찍기를 쓰면 예고와 타격 경계가 일치하고 한 타로 끝나는지 확인합니다.</summary>
    /// <param name="x">타격 순간 발의 전방 거리입니다. 균열 끝인 18유닛 전후를 비교합니다.</param>
    /// <param name="y">시전 후 옆으로 피한 거리입니다. 반폭 2유닛 안팎을 비교합니다.</param>
    /// <param name="health">최초 타격으로 피해 45를 한 번만 받거나 피한 뒤의 체력입니다.</param>
    [TestCase(17.99f, 1.99f, 55)]
    [TestCase(18.01f, 0f, 100)]
    [TestCase(15f, 2.01f, 100)]
    public void PhaseTwoRangedSlam_LocksOneFissureAndStopsAfterOneHit(float x, float y, int health)
    {
        var controller = PrepareController(2000);
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var player = Player(Vector2.right * 11f);
        Set(controller, "_lastAttack", _charge);
        controller.ExecuteBehavior();
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("RangedSlam"));
        Assert.That(attack.IsExecuting, Is.True);
        Assert.That((float)Read(attack, "HitDelay"), Is.EqualTo(.65f).Within(.001f));
        Call(controller, "UpdateSwingVisual", .2f);
        var fissure = _boss.transform.Find("Slam Fissure").GetComponent<SpriteRenderer>();
        Assert.That(fissure.enabled, Is.True);
        Assert.That(Vector2.Distance(fissure.transform.position, Vector2.right * 9f), Is.LessThan(.001f));

        player.transform.position = new Vector2(x, y);
        Physics2D.SyncTransforms();
        attack.OnBossMeleeHit();
        attack.OnBossMeleeHit();
        Assert.That(player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(health));
        attack.OnBossMeleeAttackFinished();
        controller.ExecuteBehavior();
        Assert.That(controller.IsResting, Is.True);
        Assert.That(Read(attack, "SlamOverride"), Is.Null);
        Assert.That(Read(attack, "ComboHitIndex"), Is.EqualTo(0));
    }

    /// <summary>가시를 다시 쓸 수 없고 후퇴하는 상대를 끝까지 따라잡지 못하면 돌진을 소모하지 않고 접근하는지 확인합니다.</summary>
    [Test]
    public void PhaseTwoRetreat_ApproachesWhenNeitherSlamNorChargeCanReach()
    {
        var controller = PrepareController(2000);
        var player = Player(Vector2.right * 15f);
        player.AddComponent<Rigidbody2D>().linearVelocity = Vector2.right * 14.5f;
        typeof(EnemyAbility).GetField("_nextUseTime", Hidden).SetValue(_stomp, double.PositiveInfinity);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_boss.GetComponent<BossCloseRangeAbility>()));
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("CleaveAndSlam"));
        Assert.That(_charge.IsExecuting, Is.False);
    }

    /// <summary>3페이즈 내려찍기에서 세 갈래의 방향과 끝을 구분하고, 몸통과 갈래가 겹쳐도 한 번만 타격하는지 확인합니다.</summary>
    [Test]
    public void PhaseThreeSlam_HitsThreeLockedBranchesOnce()
    {
        var controller = PrepareController(4000);
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var left = (Vector2)(Quaternion.Euler(0f, 0f, 35f) * Vector3.right);
        var right = new Vector2(left.x, -left.y);
        EnemyAbilityDamageReceiver At(Vector2 point) => Player(point).GetComponent<EnemyAbilityDamageReceiver>();
        var overlap = At(Vector2.right * .5f);
        var nearLeft = At(left * 8.9f);
        var nearRight = At(right * 8.9f);
        var outside = At(left * 9.1f);
        var center = At(Vector2.right * 13.9f);
        typeof(BossCloseRangeAbility).GetProperty("ComboHitIndex", Hidden).SetValue(attack, 1);
        Assert.That(attack.TryUse(), Is.True);
        Call(_view, "ApplySkill", BossSkill.FissureSlam, Vector2.right, Vector2.zero);
        Call(controller, "UpdateSwingVisual", .2f);
        var layers = new[] { "Slam Fissure", "Slam Fissure Left", "Slam Fissure Right" }
            .Select(name => _boss.transform.Find(name).GetComponent<SpriteRenderer>()).ToArray();
        Assert.That(layers.All(layer => layer.enabled), Is.True);
        Assert.That(Vector2.Distance(layers[0].transform.position, Vector2.right * 7f), Is.LessThan(.001f));
        Assert.That(Vector2.Distance(layers[1].transform.position, left * 4.5f), Is.LessThan(.001f));
        Assert.That(Vector2.Distance(layers[2].transform.position, right * 4.5f), Is.LessThan(.001f));
        attack.OnBossMeleeHit();
        foreach (var player in new[] { overlap, center, nearLeft, nearRight })
            Assert.That(player.CurrentHealth, Is.EqualTo(50));
        Assert.That(outside.CurrentHealth, Is.EqualTo(100));
        Call(controller, "ResetMovementVisual");
        Assert.That(layers.Any(layer => layer.enabled), Is.False);
    }

    /// <summary>각 페이즈에서 보스와 플레이어의 발 사이 거리가 도약 범위에 들어오는지 검사합니다.</summary>
    /// <param name="damage">도약을 검사할 페이즈에 맞춰 보스의 최대 체력에서 뺄 값입니다.</param>
    /// <param name="distance">도약 경계 안팎을 비교할 발 사이 거리입니다.</param>
    /// <param name="expected">양쪽 경계를 포함하는 거리이면 true입니다.</param>
    [TestCase(0, 5.99f, false)]
    [TestCase(0, 6f, true)]
    [TestCase(0, 18f, true)]
    [TestCase(0, 18.01f, false)]
    [TestCase(2000, 5.99f, false)]
    [TestCase(2000, 6f, true)]
    [TestCase(2000, 22f, true)]
    [TestCase(2000, 22.01f, false)]
    [TestCase(4000, 5.99f, false)]
    [TestCase(4000, 6f, true)]
    [TestCase(4000, 26f, true)]
    [TestCase(4000, 26.01f, false)]
    public void Leap_UsesDistanceBetweenFeet(int damage, float distance, bool expected)
    {
        PrepareController(damage);
        Player(Vector2.right * distance);
        var approach = _boss.GetComponent<BossApproachAbility>();
        Assert.That(approach.IsInRange(_boss.GetComponent<EnemyTargeting>().TargetColliders), Is.EqualTo(expected));
    }

    /// <summary>도약 중 본체가 전진해도 예고 중심은 고정되며 착지 시각에 양팔과 지면이 함께 바뀌는지 확인합니다.</summary>
    /// <param name="damage">각 페이즈에 진입하기 위해 미리 입히는 피해입니다.</param>
    /// <param name="distance">서버에서 확정한 실제 도약 거리입니다. 단위는 월드 유닛입니다.</param>
    /// <param name="takeoff">예고부터 발을 떼는 시점까지 걸리는 시간입니다. 단위는 초입니다.</param>
    /// <param name="flight">이륙부터 착지까지의 체공 시간입니다. 단위는 초입니다.</param>
    /// <param name="height">해당 거리에서 기대하는 최대 높이입니다. 단위는 월드 유닛입니다.</param>
    /// <param name="duration">착지 후 복귀 시간을 포함한 전체 동작 길이입니다. 단위는 초입니다.</param>
    /// <param name="diameter">예고와 착지 시점에 표시할 실제 피해 지름입니다. 단위는 월드 유닛입니다.</param>
    /// <param name="shortLeap">서버에서 일반 도약과 구분해 보낸 짧은 도약 상태입니다.</param>
    [TestCase(0, 4f, .65f, .5f, 1.92f, 1.62f, 8f, true)]
    [TestCase(0, 8f, .35f, .44f, 3.2f, 1.26f, 12f)]
    [TestCase(2000, 8f, .30f, .44f, 3.2f, 1.06f, 13f)]
    [TestCase(4000, 8f, .25f, .44f, 3.2f, .96f, 14f)]
    [TestCase(0, 12f, .35f, .44f, 3.2f, 1.26f, 12f)]
    [TestCase(0, 18f, .35f, .56f, 4.28f, 1.38f, 12f)]
    [TestCase(2000, 22f, .30f, .64f, 5f, 1.26f, 13f)]
    [TestCase(4000, 26f, .25f, .72f, 5.72f, 1.24f, 14f)]
    public void Leap_WarningStaysAtDestinationUntilBothHandsLand(int damage, float distance, float takeoff,
        float flight, float height, float duration, float diameter, bool shortLeap = false)
    {
        var controller = PrepareController(damage);
        var visual = _boss.GetComponent<EnemyHitDeathVisual>();
        Call(visual, "Awake");
        var shadow = _boss.transform.Find("Shadow");
        Vector3 restScale = shadow.localScale;
        Vector3 restPosition = shadow.localPosition;
        var dust = _boss.transform.Find("Melee Ground").GetComponent<SpriteRenderer>();
        var clods = _boss.transform.Find("Melee Foreground").GetComponent<SpriteRenderer>();
        var body = _boss.GetComponent<SpriteRenderer>();
        var ground = _boss.transform.Find("Slam Fissure").GetComponent<SpriteRenderer>();
        var motion = Read(_view, "CurrentCharge");
        var type = motion.GetType();
        var state = type.GetField("State");
        state.SetValue(motion, System.Enum.Parse(state.FieldType, shortLeap ? "ShortLeap" : "Leap"));
        Vector2 origin = new(-4f, 2f);
        Vector2 travel = Vector2.right * distance;
        type.GetField("Origin").SetValue(motion, origin);
        type.GetField("Travel").SetValue(motion, travel);
        type.GetField("Duration").SetValue(motion, duration);
        type.GetField("StartedAt").SetValue(motion, 1d);

        // 이륙 직전까지 발을 떼지 않으며, 준비 중에도 실제 타격 지점에 예고가 표시되어야 합니다.
        _boss.transform.position = origin;
        Call(controller, "UpdateChargeVisual", motion, 1d + takeoff - .001d);
        Assert.That(body.sprite.name, Is.EqualTo("Stage1Boss_Leap_Right_4"));
        Assert.That(ground.enabled, Is.True);
        Assert.That(Vector2.Distance(ground.transform.position, origin + travel), Is.LessThan(.001f));
        Call(controller, "UpdateChargeVisual", motion, 1d + takeoff + .001d);
        Assert.That(body.sprite.name, Is.EqualTo("Stage1Boss_Leap_Right_5"));

        // 네트워크 위치가 이동 거리의 10%만큼 늦더라도 본체와 그림자가 같은 지점을 지나야 합니다.
        _boss.transform.position = origin + travel * .4f;
        Call(controller, "UpdateChargeVisual", motion, 1d + takeoff + flight * .5d);
        Vector2 offset = (Vector2)Read(visual, "BodyOffset");
        Assert.That(offset.x, Is.EqualTo(distance * .1f).Within(.001f));
        // 정점을 비행 중간보다 늦춰서 절반을 이동했을 때는 최고 높이의 약 98.3%입니다.
        Assert.That(offset.y, Is.EqualTo(height * .9831f).Within(.001f));

        // 소환수 연결선이 향하는 보호막은 그림자와 달리 높이까지 따라가며 같은 프레임에 두 번 갱신해도 변위가 누적되지 않습니다.
        var shield = _boss.transform.Find("Sap Shield");
        Vector3 shieldRest = shield.localPosition;
        Call(controller, "PositionSummonShield");
        Call(controller, "PositionSummonShield");
        Vector3 expectedCenter = _boss.transform.TransformPoint(shieldRest) + (Vector3)offset;
        Assert.That(Vector3.Distance(shield.position, expectedCenter), Is.LessThan(.001f));
        Call(controller, "HideSummonShield");
        Assert.That(shield.localPosition, Is.EqualTo(shieldRest));
        Assert.That(shadow.localScale.x, Is.LessThan(restScale.x));
        Assert.That(shadow.position.x - _boss.transform.TransformPoint(restPosition).x, Is.EqualTo(offset.x).Within(.001f));
        Assert.That(dust.enabled, Is.True);
        Assert.That(Vector2.Distance(dust.transform.position, origin), Is.LessThan(.001f));
        Assert.That(clods.enabled, Is.False);

        // 장거리에서도 실제로 착지할 때까지 예고를 유지하며, 96픽셀 중 지름 52픽셀만 피해 영역입니다.
        double impactAt = 1d + takeoff + flight;
        _boss.transform.position = origin + travel * .9f;
        Call(controller, "UpdateChargeVisual", motion, impactAt - .001d);
        Assert.That(body.sprite.name, Is.EqualTo("Stage1Boss_Leap_Right_13"));
        Assert.That(ground.sprite.name, Is.EqualTo("Treant_LeapImpact_13"));
        Assert.That(Vector2.Distance(ground.transform.position, origin + travel), Is.LessThan(.001f));
        Assert.That(ground.bounds.size.x * 52f / 96f, Is.EqualTo(diameter).Within(.001f));
        Assert.That(clods.enabled, Is.False);
        _boss.transform.position = origin + travel;
        Call(controller, "UpdateChargeVisual", motion, impactAt + .001d);
        Assert.That(body.sprite.name, Is.EqualTo("Stage1Boss_Leap_Right_14"));
        Assert.That(ground.sprite.name, Is.EqualTo("Treant_LeapImpact_14"));
        Assert.That(Vector2.Distance(ground.transform.position, origin + travel), Is.LessThan(.001f));
        Assert.That(ground.bounds.size.x * 52f / 96f, Is.EqualTo(diameter).Within(.001f));
        Assert.That(shadow.localScale, Is.EqualTo(restScale));
        Assert.That(dust.enabled && clods.enabled, Is.True);
        Assert.That(dust.sprite.name, Is.EqualTo("Treant_LandingFracture_00"));
        Assert.That(clods.sprite.name, Is.EqualTo("Treant_LandingClods_00"));
        Assert.That(Vector2.Distance(clods.transform.position, origin + travel), Is.LessThan(.001f));
        Assert.That(clods.sortingOrder, Is.GreaterThan(body.sortingOrder));
        Call(controller, "ResetMovementVisual");
        Assert.That(shadow.localPosition, Is.EqualTo(restPosition));
        Assert.That(shadow.localScale, Is.EqualTo(restScale));
        Assert.That((Vector2)Read(visual, "BodyOffset"), Is.EqualTo(Vector2.zero));
        Assert.That(ground.enabled || dust.enabled || clods.enabled, Is.False);
        Assert.That(clods.transform.localScale, Is.EqualTo(Vector3.one));
    }

    /// <summary>도약의 고정된 착지점을 기준으로 발 피벗이 반경 안에 있는 플레이어만 한 번씩 맞는지 확인합니다.</summary>
    /// <param name="damage">세 페이즈에서 동일한 착지 피해를 확인하기 위해 미리 주는 피해입니다.</param>
    /// <param name="radius">보스 페이즈에 따라 실제로 피해를 받아야 하는 최대 거리입니다. 단위는 월드 유닛입니다.</param>
    /// <param name="shortLeap">짧은 도약에만 적용되는 반경을 검사할 때 true입니다.</param>
    [TestCase(0, 6f)]
    [TestCase(2000, 6.5f)]
    [TestCase(4000, 7f)]
    [TestCase(0, 4f, true)]
    public void Leap_OnlyHitsFeetWithinLandingRadiusOnce(int damage, float radius, bool shortLeap = false)
    {
        PrepareController(damage);
        var approach = _boss.GetComponent<BossApproachAbility>();
        if (shortLeap) typeof(BossApproachAbility).GetProperty("IsShortLeap", Hidden).SetValue(approach, true);
        var body = _boss.GetComponent<Rigidbody2D>();
        Vector2 origin = new(-4f, 2f);
        Vector2 travel = Vector2.right * 8f;
        Vector2 landing = origin + travel;
        body.position = origin;
        _boss.transform.position = origin;
        // 셋 모두 발 콜라이더가 원에 걸치므로 발 피벗의 위치만으로 경계 포함 여부를 구분합니다.
        var boundary = Player(landing + Vector2.up * radius);
        var inside = Player(landing + Vector2.up * (radius - .01f));
        inside.transform.Find("Feet").gameObject.AddComponent<CircleCollider2D>().radius = .25f;
        var outside = Player(landing + Vector2.up * (radius + .01f));
        var target = Player(landing + Vector2.right);
        Call(approach, "BeginMovement", target.GetComponent<TargetableComponent>(), travel, true);

        // 프리뷰 씬에 보행면이 없어 마지막 이동까지 직접 재현하고 실제 착지 처리를 호출합니다.
        body.position = landing;
        _boss.transform.position = landing;
        Physics2D.SyncTransforms();
        Assert.That(target.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(100));
        Call(approach, "CompleteTravel");
        Call(approach, "CompleteTravel");
        Assert.That(inside.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(70));
        Assert.That(boundary.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(70));
        Assert.That(target.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(70));
        Assert.That(outside.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(100));
    }

    /// <summary>도약을 취소했거나 예고한 지점까지 이동하지 못하면 발밑과 예정지 모두 피해가 없는지 확인합니다.</summary>
    /// <param name="distance">예고한 이동 거리입니다. 0이면 도약 자체가 성립하지 않습니다.</param>
    /// <param name="reached">실제 이동한 거리입니다. 단위는 월드 유닛입니다.</param>
    /// <param name="cancel">목적지에 도달해도 착지 판정 직전에 취소한 경우 true입니다.</param>
    [TestCase(0f, 0f, false)]
    [TestCase(8f, 6f, false)]
    [TestCase(8f, 8f, true)]
    public void Leap_CancelledOrIncompleteTravelDoesNotHit(float distance, float reached, bool cancel)
    {
        PrepareController(4000);
        var approach = _boss.GetComponent<BossApproachAbility>();
        var player = Player(Vector2.right * distance);
        Call(approach, "BeginMovement", player.GetComponent<TargetableComponent>(), Vector2.right * distance, true);
        _boss.GetComponent<Rigidbody2D>().position = Vector2.right * reached;
        _boss.transform.position = Vector2.right * reached;
        Physics2D.SyncTransforms();
        if (cancel) Call(approach, "CancelMovement");
        Call(approach, "CompleteTravel");
        Assert.That(player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(100));
        Assert.That(approach.IsExecuting, Is.False);
        Assert.That(Read(_boss.GetComponentInChildren<EnemyContactDamage>(true), "SuppressContactDamage"), Is.False);
    }

    /// <summary>착지 대기 중에는 접촉 피해를 억제합니다. 대기가 끝나면 현재 거리로 연계를 결정하고 첫 타를 한 번만 적용합니다.</summary>
    /// <param name="damage">도약을 시작할 페이즈를 정하기 위해 주는 피해입니다.</param>
    /// <param name="duration">이동과 착지 대기를 합친 초 단위의 도약 잠금 시간입니다.</param>
    /// <param name="travelDistance">체공 시간에 반영할 실제 이동 거리입니다. 단위는 월드 유닛입니다.</param>
    /// <param name="distance">착지 후 같은 플레이어와 보스 발 사이의 거리입니다.</param>
    /// <param name="expectSwing">착지 대기가 끝나면 첫 타를 시작해야 하는 경우 true입니다.</param>
    [TestCase(0, 1.26d, 8f, .5f, true)]
    [TestCase(0, 1.26d, 8f, 8f, false)]
    [TestCase(0, 1.26d, 8f, 12f, false)]
    [TestCase(2000, 1.06d, 8f, .5f, true)]
    [TestCase(2000, 1.06d, 8f, 8f, false)]
    [TestCase(4000, .96d, 8f, .5f, true)]
    [TestCase(4000, .96d, 8f, 14f, false)]
    [TestCase(0, 1.38d, 18f, .5f, true)]
    [TestCase(2000, 1.26d, 22f, 8f, false)]
    [TestCase(4000, 1.24d, 26f, .5f, true)]
    public void Leap_RechecksPlayerAfterLanding(int damage, double duration, float travelDistance, float distance, bool expectSwing)
    {
        var controller = PrepareController(damage);
        var player = Player(Vector2.right * 9f);
        var approach = _boss.GetComponent<BossApproachAbility>();
        var contact = _boss.GetComponentInChildren<EnemyContactDamage>(true);
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        // 프리뷰 씬에는 보행면이 없으므로 경로 선택 이후의 이동 잠금과 착지 처리만 직접 진행합니다.
        Call(approach, "BeginMovement", player.GetComponent<TargetableComponent>(), Vector2.right * travelDistance, true);
        Call(controller, "PlaySelectedAbilityAnimation", approach);
        Assert.That(approach.IsExecuting, Is.True);
        Assert.That(Read(contact, "SuppressContactDamage"), Is.True);
        // 위치 이동을 먼저 마쳐도 페이즈별 잠금 종료 시각까지는 접촉 피해와 후속 공격을 허용하지 않습니다.
        Call(approach, "StopTravel");
        double now = FieldSimulationTime.Seconds(approach);
        Set(approach, "_startedAt", now - duration + .01d);
        Call(approach, "FixedUpdate");
        Assert.That(approach.IsExecuting, Is.True);
        Assert.That(Read(contact, "SuppressContactDamage"), Is.True);
        player.transform.position = Vector2.right * distance;
        Physics2D.SyncTransforms();
        Set(approach, "_startedAt", now - duration - .01d);
        Call(approach, "FixedUpdate");
        Assert.That(approach.IsExecuting, Is.False);
        Assert.That(Read(contact, "SuppressContactDamage"), Is.False);
        Call(controller, "OnAbilityCompleted", approach);
        controller.ExecuteBehavior();
        Assert.That(attack.IsExecuting, Is.EqualTo(expectSwing));
        Assert.That(Read(attack, "ComboHitIndex"), Is.EqualTo(0));
        if (expectSwing) Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo(damage == 0 ? "Cleave" : "CleaveAndSlam"));
        Assert.That(controller.IsResting, Is.EqualTo(!expectSwing));

        // 이 검사는 착지 피해를 건너뛰고 후속 공격만 확인합니다. 모션 시작만 성공하고 실제 피해가 빠져도 실패해야 합니다.
        var receiver = player.GetComponent<EnemyAbilityDamageReceiver>();
        Assert.That(receiver.CurrentHealth, Is.EqualTo(100));
        attack.OnBossMeleeHit();
        attack.OnBossMeleeHit();
        int expectedDamage = damage == 0 ? 40 : damage == 2000 ? 45 : 50;
        Assert.That(receiver.CurrentHealth, Is.EqualTo(expectSwing ? 100 - expectedDamage : 100));
    }

    /// <summary>첫 타 도중 체력 경계에 도달하면 남은 타격과 후딜을 버리고 각성을 시작합니다.</summary>
    [Test]
    public void MeleeCombo_InterruptsSwingAtPhaseThreshold()
    {
        var controller = PrepareController(0);
        Call(controller, "OnEnable");
        Call(controller, "AdvanceStep");
        var victim = Player(Vector2.zero).GetComponent<EnemyAbilityDamageReceiver>();
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var roar = _boss.GetComponent<EnemySummonAbility>();
        Call(roar, "Awake");
        controller.ExecuteBehavior();
        Assert.That(attack.IsExecuting, Is.True);
        _boss.GetComponent<EnemyHealth>().TakeDamage(2000);
        Assert.That(controller.Phase, Is.EqualTo(2));
        Assert.That(attack.IsExecuting, Is.False);
        attack.OnBossMeleeHit();
        attack.OnBossMeleeAttackFinished();
        Assert.That(victim.CurrentHealth, Is.EqualTo(100));
        controller.ExecuteBehavior();
        Assert.That(roar.IsExecuting, Is.True);
    }

    [TestCase("FinishCharge")]
    [TestCase("CancelCharge")]
    [TestCase("OnDisable")]
    public void Charge_IgnoresOnlyOwnSummonsAndRestoresPairs(string end)
    {
        var generator = _boss.GetComponent<EnemySummonGenerator>();
        var summons = (System.Collections.Generic.Dictionary<ulong, EnemyNetworkController>)
            typeof(EnemySummonGenerator).GetField("_aliveSummons", Hidden).GetValue(generator);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Enemies/Runtime/Melee/Treant.prefab");
        Collider2D CreateFoot(ulong id)
        {
            var treant = (GameObject)PrefabUtility.InstantiatePrefab(prefab, _scene);
            var network = treant.GetComponent<EnemyNetworkController>();
            Call(network, "Awake");
            if (id != 0) summons.Add(id, network);
            return treant.transform.Find("Foot").GetComponent<Collider2D>();
        }
        var bossFoot = _boss.transform.Find("Foot").GetComponent<Collider2D>();
        var summon = CreateFoot(1);
        var delayed = CreateFoot(2);
        var alreadyIgnored = CreateFoot(3);
        var unrelated = CreateFoot(0);
        delayed.enabled = false;
        Physics2D.IgnoreCollision(bossFoot, alreadyIgnored, true);
        Call(_charge, "IgnoreSummonFeet");
        Assert.That(Physics2D.GetIgnoreCollision(bossFoot, summon), Is.True);
        Assert.That(Physics2D.GetIgnoreCollision(bossFoot, unrelated), Is.False);
        delayed.enabled = true;
        Call(_charge, "IgnoreSummonFeet");
        Assert.That(Physics2D.GetIgnoreCollision(bossFoot, delayed), Is.True);
        summons.Remove(1);
        Call(_charge, end);
        Assert.That(Physics2D.GetIgnoreCollision(bossFoot, summon), Is.False);
        Assert.That(Physics2D.GetIgnoreCollision(bossFoot, delayed), Is.False);
        Assert.That(Physics2D.GetIgnoreCollision(bossFoot, alreadyIgnored), Is.True);
    }

    /// <summary>같은 첫 단계에서 발 사이 거리와 보스에게서 멀어지는 속도만 바꿔 공격 선택 경계를 검사합니다.</summary>
    /// <param name="damage">페이즈를 정하기 위해 미리 적용하는 피해량입니다.</param>
    /// <param name="distance">보스에서 오른쪽으로 떨어진 거리입니다. 단위는 월드 유닛입니다.</param>
    /// <param name="speed">오른쪽을 양수로 보는 초당 이동 거리입니다.</param>
    /// <param name="expected">해당 상황에서 선택해야 하는 공격 단계입니다.</param>
    [TestCase(0, .5f, 0f, "Cleave")]
    [TestCase(0, 8.99f, 0f, "Stomp")]
    [TestCase(0, 9f, 0f, "Charge")]
    [TestCase(0, 12f, 2f, "Stomp")]
    // 도약할 수 없는 프리뷰 씬에서 빠르게 후퇴하면 단독 내려찍기 없이 지면 가시로 견제합니다.
    [TestCase(0, 8.4f, 14.5f, "Stomp")]
    [TestCase(0, 10f, 14.5f, "Stomp")]
    [TestCase(2000, 8.5f, 0f, "Charge")]
    [TestCase(2000, 12f, 6f, "RangedSlam")]
    // 0.65초 뒤 각각 17.925유닛과 18.425유닛에 도착하므로 후자만 두 번째 가시로 퇴로를 막습니다.
    [TestCase(2000, 8.5f, 14.5f, "RangedSlam")]
    [TestCase(2000, 9f, 14.5f, "DoubleStomp")]
    [TestCase(2000, 24f, 14.5f, "DoubleStomp")]
    [TestCase(4000, 12f, -6f, "DoubleCharge")]
    [TestCase(4000, 12f, 14.5f, "DoubleStomp")]
    [TestCase(4000, 24f, 14.5f, "DoubleStomp")]
    public void PlayerAttack_UsesDistanceAndRetreatSpeed(int damage, float distance, float speed, string expected)
    {
        var controller = PrepareController(damage);
        var player = Player(Vector2.right * distance);
        player.AddComponent<Rigidbody2D>().linearVelocity = Vector2.right * speed;
        Assert.That(CallSelectAbility(controller), Is.Not.Null);
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo(expected));
    }

    /// <summary>가시를 쓸 때의 횡이동과 최근 가시 이력으로 다음 공격 간격을 결정하고 같은 선택 조회로 횟수를 소모하지 않습니다.</summary>
    [TestCase(0f, 2)]
    [TestCase(6f, 1)]
    public void OpeningSpikes_AdaptToMovementAndRecentUse(float speed, int expected)
    {
        var controller = PrepareController(0);
        var player = Player(Vector2.right * 5f);
        player.AddComponent<Rigidbody2D>().linearVelocity = Vector2.up * speed;
        var method = typeof(Stage1BossController).GetMethod("GetOpeningSpikeInterval", Hidden);
        object[] args = { player.GetComponent<TargetableComponent>() };
        Assert.That(method.Invoke(controller, args), Is.EqualTo(expected));
        Call(controller, "PlaySelectedAbilityAnimation", _stomp);
        Call(controller, "PlaySelectedAbilityAnimation", _charge);
        Assert.That(method.Invoke(controller, args), Is.EqualTo(3));
        Call(controller, "PlaySelectedAbilityAnimation", _charge);
        Call(controller, "PlaySelectedAbilityAnimation", _charge);
        Assert.That(method.Invoke(controller, args), Is.EqualTo(expected));
    }

    /// <summary>같은 난수에서 최근 사용 이력만 바꿔 단타와 연계 모두 휘두르기 재선택 비중을 낮추는지 확인합니다.</summary>
    [TestCase("Swing")]
    [TestCase("SwingAndSlam")]
    public void OpeningHistory_PenalizesRecentMelee(string recent)
    {
        var controller = PrepareController(0);
        Player(Vector2.right * .5f);
        Set(controller, "_lastAttack", _boss.GetComponent<BossCloseRangeAbility>());
        Set(controller, "_phaseOneAttackRoll", .6f);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_boss.GetComponent<BossCloseRangeAbility>()));
        var history = typeof(Stage1BossController).GetField("_latestOpeningAttack", Hidden);
        history.SetValue(controller, System.Enum.Parse(history.FieldType, recent));
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
        Assert.That(history.GetValue(controller).ToString(), Is.EqualTo(recent));
    }

    /// <summary>가시를 선호해도 휘두르기 직후에는 후딜을 건너뛰지 않고, 뒤로 넘어간 상대에게는 직선 내려찍기를 쓰지 않습니다.</summary>
    [TestCase(false, .1f, true)]
    [TestCase(true, .9f, false)]
    public void OpeningFollowup_RecoversBeforeRepositionOrSpikes(bool behind, float roll, bool prefer)
    {
        var controller = PrepareController(0);
        var player = Player(Vector2.right * .5f);
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        controller.ExecuteBehavior();
        Set(controller, "_followupRoll", roll);
        player.transform.position = behind ? Vector3.left : Vector3.up + Vector3.right;
        Physics2D.SyncTransforms();
        attack.OnBossMeleeHit();
        attack.OnBossMeleeAttackFinished();
        controller.ExecuteBehavior();
        Assert.That(controller.IsResting, Is.True);
        Assert.That(_stomp.IsExecuting || attack.IsExecuting, Is.False);
        Assert.That(typeof(Stage1BossController).GetField("_preferSpikesAfterSwing", Hidden).GetValue(controller), Is.EqualTo(prefer));
    }

    /// <summary>짧은 도약은 1페이즈 근거리에서만 발동하며 지정한 착지 시각과 반경을 사용합니다.</summary>
    [TestCase(0, 2.99f, false)]
    [TestCase(0, 3f, true)]
    [TestCase(0, 7f, true)]
    [TestCase(0, 7.01f, false)]
    [TestCase(2000, 5f, false)]
    [TestCase(4000, 5f, false)]
    public void ShortLeap_UsesOpeningRangeOnly(int damage, float distance, bool expected)
    {
        PrepareController(damage);
        Player(Vector2.right * distance);
        var approach = _boss.GetComponent<BossApproachAbility>();
        typeof(BossApproachAbility).GetProperty("IsShortLeap", Hidden).SetValue(approach, true);
        Assert.That(approach.IsInRange(null), Is.EqualTo(expected));
        var timing = ((float, float, float, float))Read(approach, "ShortLeapMotion");
        Assert.That(timing.Item1, Is.EqualTo(.65f));
        Assert.That(timing.Item2, Is.EqualTo(1.15f).Within(.001f));
        Assert.That(Read(approach, "ShortLeapRadius"), Is.EqualTo(4f));
    }

    /// <summary>보스 주위를 도는 상대의 회전 방향을 따라 짧게 뛰고, 착지가 끝나면 연타를 예약하지 않습니다.</summary>
    [TestCase(5f)]
    [TestCase(-5f)]
    public void ShortLeap_LeadsOrbitAndEndsWithoutSwing(float speed)
    {
        var controller = PrepareController(0);
        Player(Vector2.right * 4f);
        var approach = _boss.GetComponent<BossApproachAbility>();
        var predict = typeof(BossApproachAbility).GetMethod("PredictShortLeap", Hidden);
        var travel = (Vector2)predict.Invoke(approach, new object[] { Vector2.right * 4f, Vector2.up * speed });
        Assert.That(travel.magnitude, Is.EqualTo(4f).Within(.001f));
        Assert.That(travel.y * speed, Is.GreaterThan(0f));
        typeof(BossApproachAbility).GetProperty("IsShortLeap", Hidden).SetValue(approach, true);
        Call(controller, "PlaySelectedAbilityAnimation", approach);
        Call(approach, "CancelMovement");
        Call(controller, "OnAbilityCompleted", approach);
        Assert.That(controller.IsResting, Is.True);
        Assert.That(CallSelectAbility(controller), Is.Null);
        Assert.That(Read(approach, "IsShortLeap"), Is.False);
    }

    /// <summary>같은 공격 기회를 다시 조회해도 선택이 바뀌지 않고, 가시 제한은 실제 공격 전까지 유지됩니다.</summary>
    [TestCase(.1f, 0, "Cleave")]
    [TestCase(.9f, 0, "Stomp")]
    [TestCase(.9f, 1, "Cleave")]
    public void PhaseOne_ChoosesAmongReadyAttacksOnce(float roll, int remaining, string expected)
    {
        var controller = PrepareController(0);
        Player(Vector2.right * .5f);
        Set(controller, "_lastAttack", _boss.GetComponent<BossCloseRangeAbility>());
        Set(controller, "_phaseOneAttackRoll", roll);
        Set(controller, "_attacksUntilSpikes", remaining);
        var selected = CallSelectAbility(controller);
        Assert.That(CallSelectAbility(controller), Is.SameAs(selected));
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo(expected));
        Assert.That(typeof(Stage1BossController).GetField("_attacksUntilSpikes", Hidden).GetValue(controller), Is.EqualTo(remaining));
    }

    /// <summary>근접만 세 번 사용했을 때 가시가 준비됐다면 낮은 선택값이어도 근접을 반복하지 않습니다.</summary>
    [Test]
    public void PhaseOne_StopsMeleeStreakWhenSpikesAreReady()
    {
        var controller = PrepareController(0);
        Player(Vector2.right * .5f);
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        Set(controller, "_lastAttack", attack);
        Set(controller, "_consecutiveMeleeGroups", 3);
        Set(controller, "_phaseOneAttackRoll", 0f);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
        Call(controller, "PlaySelectedAbilityAnimation", _stomp);
        Assert.That(typeof(Stage1BossController).GetField("_consecutiveMeleeGroups", Hidden).GetValue(controller), Is.Zero);
    }

    /// <summary>가시를 쓰기 직전이라도 옆으로 피하면 연계하고, 직전 근접이 내려찍기였다면 한 번 쉽니다.</summary>
    [TestCase(false)]
    [TestCase(true)]
    public void PhaseOne_FollowupDependsOnMovementAndLastSlam(bool previousSlam)
    {
        var controller = PrepareController(0);
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var player = Player(Vector2.right * .5f);
        var history = typeof(Stage1BossController).GetField("_latestOpeningAttack", Hidden);
        if (previousSlam) history.SetValue(controller, System.Enum.Parse(history.FieldType, "SwingAndSlam"));
        controller.ExecuteBehavior();
        Set(controller, "_followupRoll", .9f);
        player.transform.position += Vector3.up * 2f;
        Physics2D.SyncTransforms();
        attack.OnBossMeleeHit();
        attack.OnBossMeleeAttackFinished();
        controller.ExecuteBehavior();
        Assert.That(attack.IsExecuting, Is.EqualTo(!previousSlam));
        Assert.That(history.GetValue(controller).ToString(), Is.EqualTo(previousSlam ? "Swing" : "SwingAndSlam"));
    }

    /// <summary>외벽 방향으로 빠르게 달려도 발밑만 예고하고 맵 밖에는 원거리 가시 피해가 없어야 합니다.</summary>
    [Test]
    public void OpeningSpikes_ExcludePredictedImpactOutsideRoom()
    {
        var controller = PrepareController(0);
        for (int i = 0; i < 3; i++) Call(controller, "AdvanceStep");
        var feet = Vector2.right * 8f;
        var player = Player(feet);
        player.AddComponent<Rigidbody2D>().linearVelocity = Vector2.right * 14.5f;
        Set(_stomp, "_boundsScene", _scene);
        Set(_stomp, "_roomBounds", new Bounds(Vector3.zero, new Vector3(24, 24, 0)));
        Set(_stomp, "_remainingWaves", 1);
        Set(_stomp, "_isExecuting", true);
        Call(_stomp, "BeginWarning");
        Assert.That(VisibleFissures().Single().transform.position, Is.EqualTo(player.transform.position));
        var outside = Player(feet + Vector2.right * 10.5f).GetComponent<EnemyAbilityDamageReceiver>();
        Physics2D.SyncTransforms();
        Call(_stomp, "ResolveStrikes");
        Assert.That(outside.CurrentHealth, Is.EqualTo(100));
        Assert.That(player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.LessThan(100));
    }

    /// <summary>대각선 내려찍기 세 갈래의 폭까지 모두 방 안에 남고, 벽에서 먼 끝은 줄어들지 않아야 합니다.</summary>
    [Test]
    public void FanSlam_ClipsAllLanesAgainstRoomWalls()
    {
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var bounds = new Bounds(Vector3.zero, new Vector3(30f, 30f, 0f));
        // 원격 보스가 보스방과 다른 씬에 있어도 전달된 내벽을 우선해야 합니다.
        Call(_stomp, "SetRemoteRoomBounds", bounds);
        var lanes = typeof(BossCloseRangeAbility).GetMethod("GetSlamFissures", Hidden)
            .Invoke(attack, new object[] { 3, Vector2.zero, Vector2.one.normalized, BossSkill.FanSlam });
        foreach (var field in lanes.GetType().GetFields())
        {
            var lane = field.GetValue(lanes);
            var center = (Vector2)field.FieldType.GetField("Center").GetValue(lane);
            var axis = (Vector2)field.FieldType.GetField("Direction").GetValue(lane);
            var size = (Vector2)field.FieldType.GetField("Size").GetValue(lane);
            Assert.That(size.x, Is.GreaterThan(0f).And.LessThan(28f));
            Assert.That(Vector2.Distance(center, axis * (size.x * .5f)), Is.LessThan(.001f));
            foreach (float sign in new[] { -1f, 1f })
            {
                Vector2 corner = center + axis * (size.x * .5f) + Vector2.Perpendicular(axis) * (sign * size.y * .5f);
                Assert.That(Mathf.Max(Mathf.Abs(corner.x), Mathf.Abs(corner.y)), Is.LessThanOrEqualTo(15.001f));
            }
        }
    }

    /// <summary>진행 방향이 벽을 향하면 추격 가시는 발밑으로, 마지막 T자는 가로줄로 전환합니다.</summary>
    /// <param name="finisher">추적 도중 한 곳만 예고하는지, 마지막 네 곳을 결정하는지 구분합니다.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void TrackingSpikes_ReturnToFeetWhenPredictionLeavesRoom(bool finisher)
    {
        PrepareController(4000);
        var player = Player(Vector2.right * 8f);
        player.AddComponent<Rigidbody2D>().linearVelocity = Vector2.right * 14.5f;
        Set(_stomp, "_boundsScene", _scene);
        Set(_stomp, "_roomBounds", new Bounds(Vector3.zero, new Vector3(24, 24, 0)));
        Set(_stomp, "_trackingTarget", player.GetComponent<TargetableComponent>());
        Set(_stomp, "_remainingWaves", finisher ? 1 : 3);
        Set(_stomp, "_isExecuting", true);
        Call(_stomp, "AdvanceTracking", 1d);
        var points = VisibleFissures().Select(r => (Vector2)r.transform.position).ToArray();
        Assert.That(points.Length, Is.EqualTo(finisher ? 3 : 1));
        Assert.That(points.All(point => Mathf.Abs(point.x - 8f) < .001f && Mathf.Abs(point.y) <= 6.251f), Is.True);
    }

    /// <summary>내벽 직전에 끝나는 중앙 줄 이후에는 지면 파열도 연결되지 않는 갈래도 표시하지 않습니다.</summary>
    [Test]
    public void RootRupture_StopsBeforeWallAndOmitsUnreachableBranches()
    {
        var controller = PrepareController(2000);
        Player(Vector2.right * 15f);
        Call(_view, "PrepareRootVisual");
        Set(_stomp, "_boundsScene", _scene);
        Set(_stomp, "_roomBounds", new Bounds(Vector3.zero, new Vector3(26, 26, 0)));
        typeof(BossStompAbility).GetProperty("UseBranchingRupture", Hidden).SetValue(_stomp, true);
        Call(_stomp, "BeginRupture");
        var cast = typeof(BossStompAbility).GetField("_rupture", Hidden).GetValue(_stomp);
        Assert.That(cast.GetType().GetField("CenterCount").GetValue(cast), Is.EqualTo(3));
        Assert.That(cast.GetType().GetProperty("SideCount").GetValue(cast), Is.EqualTo(0));
    }

    /// <summary>
    /// 보스방 상단에서 플레이어의 발이 벽에 걸려 측면 후보가 전부 탈락해도 보스 쪽에 자리를 확보합니다.
    /// 실제 보스방의 보행면을 독립된 위치에 올리고 방출 전에 한 자리만 막아 새 위치가 생기지 않는지도 확인합니다.
    /// </summary>
    [Test]
    public void PhaseThreeRoar_FillsFromBossAndOnlyReleasesAnnouncedPositions()
    {
        var data = AssetDatabase.LoadAssetAtPath<UnityEngine.AI.NavMeshData>(
            "Assets/Scenes/Gameplay/BossRoom/Stage_1_BossRoom/NavMesh-NavMesh2D.asset");
        var offset = new Vector3(1000f, 1000f, 0f);
        var nav = UnityEngine.AI.NavMesh.AddNavMeshData(data, offset + new Vector3(-317.8278f, -100.74905f, 0f),
            Quaternion.Euler(-90f, 0f, 0f));
        try
        {
            var treant = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Enemies/Runtime/Melee/Treant.prefab");
            var generator = _boss.GetComponent<EnemySummonGenerator>();
            var resolve = typeof(EnemySummonGenerator).GetMethod("ResolveBossPositions", Hidden);
            _boss.transform.position = offset + new Vector3(-332.8664f, -93.55925f, 0f);
            var origin = _boss.transform.position + Vector3.up * 2.63f;
            var player = Player(origin);
            var wall = new GameObject("North wall");
            SceneManager.MoveGameObjectToScene(wall, _scene);
            wall.transform.position = origin;
            wall.AddComponent<BoxCollider2D>().size = new Vector2(40f, .5f);
            Physics2D.SyncTransforms();

            Vector3[] Resolve(Vector3[] planned) => (Vector3[])resolve.Invoke(generator,
                new object[] { treant, player.transform, 4, 6.5f, null, origin, planned });
            var preview = Resolve(null);
            Assert.That(preview.Length, Is.EqualTo(4));
            Assert.That(preview.Distinct().Count(), Is.EqualTo(4));
            Assert.That(preview.All(point => point.y < origin.y), Is.True);
            var obstacle = new GameObject("Occupied");
            SceneManager.MoveGameObjectToScene(obstacle, _scene);
            obstacle.transform.position = preview[0];
            obstacle.layer = LayerMask.NameToLayer("EnemyFeetBox");
            obstacle.AddComponent<BoxCollider2D>();
            Physics2D.SyncTransforms();
            Assert.That(Resolve(preview), Is.EquivalentTo(preview.Skip(1)));
        }
        finally
        {
            if (nav.valid) nav.Remove();
        }
    }

    /// <summary>1페이즈 가시 다음 첫 근접 공격에서 제자리에 남은 플레이어와 옆으로 피한 플레이어를 구분합니다.</summary>
    /// <param name="sidestep">휘두른 뒤 근접 거리 안에서 옆으로 두 유닛 움직였는지 여부입니다.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void PhaseOneMeleeAfterSpikes_OnlyAnswersMovingPlayerWithSingleLane(bool sidestep)
    {
        var controller = PrepareController(0);
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var player = Player(Vector2.right * .5f);
        // 이미 가시를 사용한 직후부터 시작해 첫 휘두르기와 후속타가 서로 다른 공격 묶음으로 세어지지 않는지도 확인합니다.
        Set(controller, "_attacksUntilSpikes", 2);
        controller.ExecuteBehavior();
        Set(controller, "_followupRoll", .9f); // 연계 가능한 표본을 고정해 거리와 방향만 검사합니다.
        Assert.That(attack.IsExecuting, Is.True);
        if (sidestep) player.transform.position += Vector3.up * 2f;
        Physics2D.SyncTransforms();
        attack.OnBossMeleeHit();
        attack.OnBossMeleeAttackFinished();
        controller.ExecuteBehavior();

        Assert.That(attack.IsExecuting, Is.EqualTo(sidestep));
        Assert.That(typeof(Stage1BossController).GetField("_attacksUntilSpikes", Hidden).GetValue(controller), Is.EqualTo(1));
        if (sidestep) Assert.That(Read(attack, "MeleeSkill"), Is.EqualTo(BossSkill.RetreatSlam));
        else Assert.That(controller.IsResting, Is.True);
    }

    /// <summary>첫 가시 뒤에 다른 공격 두 묶음을 시도합니다. 후보를 두 번 조회해도 실제로 발동한 돌진과 도약만 셉니다.</summary>
    [Test]
    public void PhaseTwoSpikes_CountOnlyStartedAttackGroups()
    {
        var controller = PrepareController(2000);
        Player(Vector2.right * 15f).AddComponent<Rigidbody2D>().linearVelocity = Vector2.up * 14.5f;
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
        Call(controller, "PlaySelectedAbilityAnimation", _stomp);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_charge));
        Assert.That(CallSelectAbility(controller), Is.SameAs(_charge));

        Call(controller, "PlaySelectedAbilityAnimation", _charge);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_charge));
        Call(controller, "PlaySelectedAbilityAnimation", _boss.GetComponent<BossApproachAbility>());
        Assert.That(typeof(Stage1BossController).GetField("_attacksUntilSpikes", Hidden).GetValue(controller), Is.Zero);
        Call(controller, "AdvanceStep");
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
    }

    /// <summary>2페이즈 가시 간격을 채우기 전이라도 다른 공격이 닿지 않는 원거리에서는 가시로 견제를 이어갑니다.</summary>
    [Test]
    public void PhaseTwoSpikes_AllowFallbackOutsideAllOtherRanges()
    {
        var controller = PrepareController(2000);
        Player(Vector2.right * 29f);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
        Call(controller, "PlaySelectedAbilityAnimation", _stomp);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("DoubleStomp"));
    }

    /// <summary>직전 돌진 이후 실제 도달 가능한 위치만 뿌리로 겨냥합니다. 느린 후퇴와 전력 질주를 비교합니다.</summary>
    /// <param name="speed">돌진 제동 후 시선 방향으로 멀어지는 초당 이동 거리입니다.</param>
    /// <param name="step">속도를 유지했을 때 적중 가능한 공격입니다.</param>
    [TestCase(4f, "RootRupture")]
    [TestCase(14.5f, "DoubleStomp")]
    public void PhaseTwoCharge_ConsidersRuptureArrivalTime(float speed, string step)
    {
        var controller = PrepareController(2000);
        Call(_view, "PrepareRootVisual");
        Player(Vector2.right * 16f).AddComponent<Rigidbody2D>().linearVelocity = Vector2.right * speed;
        Set(controller, "_lastAttack", _charge);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo(step));
    }

    /// <summary>제동 후 근접 범위에 남은 플레이어에게는 소환수가 살아 있어도 휘두르기를 먼저 시도합니다.</summary>
    [Test]
    public void PhaseTwoCharge_UsesCleaveAtCloseRangeBeforeSupportingTreants()
    {
        var controller = PrepareController(2000);
        Player(Vector2.right * .5f);
        RegisterTreant(1);
        Set(controller, "_lastAttack", _charge);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_boss.GetComponent<BossCloseRangeAbility>()));
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("CleaveAndSlam"));
    }

    /// <summary>추적 가시 다음에 횡이동해도 일반 가시를 반복하지 않습니다. 접근이 오래 걸려도 대침식 순서는 보존합니다.</summary>
    [Test]
    public void PhaseThreeTracking_AllowsChargeOrApproachBeforeFinalBarrage()
    {
        var controller = PrepareController(4000);
        var player = Player(Vector2.right * 18f);
        player.AddComponent<Rigidbody2D>().linearVelocity = Vector2.up * 14.5f;
        for (int i = 0; i < 5; i++) Call(controller, "AdvanceStep");
        Call(controller, "PlaySelectedAbilityAnimation", _stomp);
        Call(controller, "AdvanceStep");
        Call(controller, "AdvanceStep");
        Assert.That(CallSelectAbility(controller), Is.SameAs(_charge));
        player.transform.position = Vector2.right * 32f;
        Physics2D.SyncTransforms();
        Assert.That(CallSelectAbility(controller), Is.SameAs(_boss.GetComponent<BossCloseRangeAbility>()));
        Set(controller, "_attackWaitEndsAt", -1d);
        Assert.That(CallSelectAbility(controller), Is.Null);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
        Assert.That(Read(_stomp, "FinishWithRootInvasion"), Is.True);
    }

    /// <summary>대침식이 정상 종료된 경우에만 2초간 서서 숨을 고릅니다. 탈진 추가 피해는 열지 않습니다.</summary>
    [Test]
    public void PhaseThreeInvasion_RecoveryIsVisualOnlyAndRequiresCompletedCast()
    {
        var controller = PrepareController(4000);
        Call(_stomp, "BeginRootInvasion", 10d);
        object cast = typeof(BossStompAbility).GetField("_invasion", Hidden).GetValue(_stomp);
        var method = typeof(Stage1BossController).GetMethod("UpdateInvasionRecovery", Hidden);
        bool Display(object state, double now) =>
            (bool)method.Invoke(controller, new object[] { state, now, Vector2.left });

        Assert.That(Display(cast, 15.6d), Is.False);
        Assert.That(Display(System.Activator.CreateInstance(cast.GetType()), 15.6d), Is.False);
        // 서버가 정상 종료를 알릴 때는 시작 시각을 보존하고 활성 상태만 해제합니다.
        cast.GetType().GetField("Active").SetValue(cast, false);
        Assert.That(Display(cast, 15.6d), Is.True);
        var breath = (Sprite[])typeof(Stage1BossController).GetField("breathFrames", Hidden).GetValue(controller);
        Assert.That(breath, Does.Contain(_boss.GetComponent<SpriteRenderer>().sprite));
        Call(controller, "UpdateBlightCore", AwakeningEntry(3, Vector2.left, 0d), 15.6d);
        Assert.That(_boss.GetComponent<SpriteRenderer>().sharedMaterial.IsKeywordEnabled("_BLIGHT_CORE"), Is.True);
        Assert.That(_boss.GetComponent<BossDamageRule>().IsExposed, Is.False);
        Assert.That(Display(cast, 17.1d), Is.False);
    }

    /// <summary>페이즈별 파열의 최소·최대 거리와 조준선을 이탈하는 횡이동에 대한 대체 공격을 확인합니다.</summary>
    /// <param name="damage">페이즈 진입을 위해 적용하는 피해입니다.</param>
    /// <param name="distance">보스와 플레이어의 발 사이 거리입니다.</param>
    /// <param name="lateralSpeed">진행축에 수직인 초당 이동 거리입니다.</param>
    /// <param name="expected">거리와 이동 방향에 따라 선택할 공격입니다.</param>
    [TestCase(0, 13.99f, 0f, "Charge")]
    [TestCase(0, 14f, 0f, "RootRupture")]
    [TestCase(0, 18f, 0f, "RootRupture")]
    [TestCase(0, 18.01f, 0f, "RootRupture")]
    [TestCase(0, 28f, 0f, "RootRupture")]
    [TestCase(0, 28.01f, 0f, "Stomp")]
    [TestCase(0, 24f, 14.5f, "Stomp")]
    [TestCase(2000, 11.99f, 0f, "Charge")]
    [TestCase(2000, 12f, 0f, "RootRupture")]
    [TestCase(2000, 21.99f, 0f, "RootRupture")]
    [TestCase(2000, 22f, 0f, "RootRupture")]
    [TestCase(2000, 28f, 0f, "RootRupture")]
    [TestCase(2000, 28.01f, 0f, "DoubleStomp")]
    [TestCase(2000, 24f, 14.5f, "DoubleStomp")]
    [TestCase(4000, 11.99f, 0f, "DoubleCharge")]
    [TestCase(4000, 12f, 0f, "RootRupture")]
    [TestCase(4000, 26f, 0f, "RootRupture")]
    [TestCase(4000, 26.01f, 0f, "RootRupture")]
    [TestCase(4000, 28f, 0f, "RootRupture")]
    [TestCase(4000, 28.01f, 0f, "DoubleStomp")]
    [TestCase(4000, 27f, 14.5f, "DoubleStomp")]
    public void PlayerAttack_ChoosesRootRuptureWithinReach(int damage, float distance, float lateralSpeed, string expected)
    {
        var controller = PrepareController(damage);
        Call(_view, "PrepareRootVisual");
        Player(Vector2.right * distance).AddComponent<Rigidbody2D>().linearVelocity = Vector2.up * lateralSpeed;
        CallSelectAbility(controller);
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo(expected));
        Assert.That(Read(_stomp, "UseBranchingRupture"), Is.EqualTo(damage == 2000 && expected == "RootRupture"));
        Assert.That(Read(_stomp, "UseEnhancedRupture"), Is.EqualTo(damage == 4000 && expected == "RootRupture"));
    }

    /// <summary>2페이즈 소환수가 살아 있을 때는 돌진보다 지면 공격을 우선하고, 방금 파열을 사용했다면 다시 돌진을 허용합니다.</summary>
    /// <param name="lateralSpeed">정지와 횡이동을 구분하기 위한 초당 이동 거리입니다.</param>
    /// <param name="expected">소환수 지원에 사용할 지면 공격입니다.</param>
    [TestCase(0f, "RootRupture")]
    [TestCase(14.5f, "DoubleStomp")]
    public void PhaseTwo_SupportsLivingSummonsBeforeClosingIn(float lateralSpeed, string expected)
    {
        var controller = PrepareController(2000);
        Call(_view, "PrepareRootVisual");
        var body = Player(Vector2.right * 11f).AddComponent<Rigidbody2D>();
        Assert.That(CallSelectAbility(controller), Is.SameAs(_charge));
        RegisterTreant(1);
        body.linearVelocity = Vector2.up * lateralSpeed;
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo(expected));
        Assert.That(Read(_stomp, "UseRootRupture"), Is.EqualTo(expected == "RootRupture"));
        Assert.That(Read(_stomp, "UseBranchingRupture"), Is.EqualTo(expected == "RootRupture"));

        // 방금 지면 공격을 썼으면 소환수가 여전히 살아 있어도 정지한 플레이어에게 돌진합니다.
        Set(controller, "_lastAttack", _stomp);
        Set(controller, "_lastWasRupture", true);
        body.linearVelocity = Vector2.zero;
        Assert.That(CallSelectAbility(controller), Is.SameAs(_charge));
        Assert.That(Read(_stomp, "UseRootRupture"), Is.False);
        Assert.That(Read(_stomp, "UseBranchingRupture"), Is.False);
    }

    /// <summary>소환수를 지원할 때 정지한 플레이어에게만 9~28유닛의 분기 파열을 우선하는지 확인합니다.</summary>
    /// <param name="distance">보스와 플레이어의 발 사이 거리입니다. 단위는 월드 유닛입니다.</param>
    /// <param name="branches">양쪽 경계 안에 들어 분기 파열을 예고할 때 true입니다.</param>
    [TestCase(8.99f, false)]
    [TestCase(9f, true)]
    [TestCase(28f, true)]
    [TestCase(28.01f, false)]
    public void PhaseTwo_SupportRuptureIncludesBothRangeLimits(float distance, bool branches)
    {
        var controller = PrepareController(2000);
        Call(_view, "PrepareRootVisual");
        RegisterTreant(1);
        Player(Vector2.right * distance);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo(branches ? "RootRupture" : "DoubleStomp"));
        Assert.That(Read(_stomp, "UseBranchingRupture"), Is.EqualTo(branches));
    }

    /// <summary>소환수 지원용 파열을 예고한 직후 마지막 트렌트가 죽으면 모든 구간의 피해가 취소되어야 합니다.</summary>
    [Test]
    public void PhaseTwo_LastSummonDeathCancelsSupportRupture()
    {
        var controller = PrepareController(2000);
        Call(controller, "OnEnable");
        Call(_view, "PrepareRootVisual");
        var last = RegisterTreant(1);
        var player = Player(Vector2.right * 15f);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
        Call(_stomp, "BeginRupture");
        Assert.That(_stomp.IsExecuting, Is.True);
        typeof(BossEnemyController).GetField("_executingAbility", Hidden).SetValue(controller, _stomp);
        NotifyTreant(last);
        Assert.That(_boss.GetComponent<BossDamageRule>().IsExposed, Is.True);
        Assert.That(_stomp.IsExecuting, Is.False);
        Assert.That(Read(_stomp, "UseRootRupture"), Is.False);
        Assert.That(Read(_stomp, "UseBranchingRupture"), Is.False);
        Call(_stomp, "AdvanceRupture", FieldSimulationTime.Seconds(controller) + 2d);
        Assert.That(player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(100));
    }

    /// <summary>직선 파열은 예고한 축을 유지하고 발 피벗이 이번 구간에 닿을 때만 한 번 타격합니다.</summary>
    /// <param name="interruption">첫 타격 직후 능력 또는 컨트롤러를 끄거나 사망하면 나머지 여섯 칸의 피해를 취소합니다.</param>
    [TestCase("None")]
    [TestCase("Ability")]
    [TestCase("Controller")]
    [TestCase("Death")]
    public void RootRupture_LocksDirectionAndHitsEachPlayerOnlyOnce(string interruption)
    {
        var controller = PrepareController(0);
        Call(_view, "PrepareRootVisual");
        var first = Player(new Vector2(2f, 2f)).GetComponent<EnemyAbilityDamageReceiver>();
        var outside = Player(new Vector2(2f, 2.01f)).GetComponent<EnemyAbilityDamageReceiver>();
        var last = Player(Vector2.right * 28f).GetComponent<EnemyAbilityDamageReceiver>();
        var beyond = Player(Vector2.right * 28.01f).GetComponent<EnemyAbilityDamageReceiver>();
        var target = Player(Vector2.right * 24f);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
        // 프리뷰에는 네트워크 스폰이 없으므로 권한 검사 이후의 시전부터 필드 시각으로 진행합니다.
        Assert.That(Read(_stomp, "UseRootRupture"), Is.True);
        Call(_stomp, "BeginRupture");
        Assert.That(_stomp.IsExecuting, Is.True);
        var cast = typeof(BossStompAbility).GetField("_rupture", Hidden).GetValue(_stomp);
        double start = (double)cast.GetType().GetField("StartedAt").GetValue(cast);
        target.transform.position = Vector2.up * 24f;
        Physics2D.SyncTransforms();
        Call(_stomp, "AdvanceRupture", start + .649d);
        Assert.That(first.CurrentHealth, Is.EqualTo(100));
        Call(_stomp, "AdvanceRupture", start + .651d);
        Assert.That(first.CurrentHealth, Is.EqualTo(30));
        Assert.That(outside.CurrentHealth, Is.EqualTo(100));

        // 첫 타에 맞은 플레이어가 다음 구간으로 이동해도 같은 시전에서 중복 피해를 받지 않습니다.
        first.transform.position = Vector2.right * 6f;
        Physics2D.SyncTransforms();
        switch (interruption)
        {
            case "Ability": Call(_stomp, "OnDisable"); break;
            case "Controller": Call(controller, "OnDisable"); break;
            case "Death": controller.OnDeath(); break;
        }
        bool cancel = interruption != "None";
        Assert.That(_stomp.IsExecuting, Is.EqualTo(!cancel));
        double finalImpact = start + .65d + 24d / 26d;
        Call(_stomp, "AdvanceRupture", finalImpact - .001d);
        Assert.That(last.CurrentHealth, Is.EqualTo(100));
        Call(_stomp, "AdvanceRupture", finalImpact + .001d);
        Assert.That(last.CurrentHealth, Is.EqualTo(cancel ? 100 : 30));
        Assert.That(first.CurrentHealth, Is.EqualTo(30));
        Assert.That(beyond.CurrentHealth, Is.EqualTo(100));
        Assert.That(target.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(100));
    }

    /// <summary>분기점부터 첫 칸까지 예고 면이 붙어 있고, 파열을 끝낸 후 대침식 격자의 머티리얼이 복원되는지 검사합니다.</summary>
    [Test]
    public void RootRupture_JoinsBothSidesAndRestoresTheGridMaterial()
    {
        var controller = PrepareController(2000);
        Call(_view, "PrepareRootVisual");
        Player(Vector2.left * 18f);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
        Call(_stomp, "BeginRupture");
        double start = (double)Read(_view, "GroundWarningStartedAt");
        SpriteRenderer[] Visible(string prefix) => _view.GetComponentsInChildren<SpriteRenderer>(true)
            .Where(r => r.enabled && r.sprite != null && r.sprite.name.StartsWith("Treant_" + prefix)).ToArray();

        Call(_view, "DrawRootInvasion", start + .2d, null);
        var tiles = Visible("RootInvasion_Fissure");
        Assert.That(tiles.Length, Is.EqualTo(13)); // 피해 칸 11개에 양쪽 연결부 두 곳을 더합니다.
        var warning = tiles[0].sharedMaterial;
        Assert.That(warning.shader.name, Is.EqualTo("TheDeveloper/Enemy/TreantRupture"));
        Assert.That(ShaderUtil.ShaderHasError(warning.shader), Is.False);
        Assert.That(tiles.All(r => r.sharedMaterial == warning), Is.True);
        // 왼쪽으로 쏠 때 분기점에서 양쪽 첫 칸까지의 중심선이 끊기면 안 됩니다.
        Vector2 junction = Vector2.left * 14f;
        bool Covers(SpriteRenderer r, Vector2 point) =>
            r.sprite.bounds.Contains(r.transform.InverseTransformPoint(new Vector3(point.x, point.y, r.transform.position.z)));
        foreach (int sign in new[] { -1, 1 })
        {
            Vector2 offset = new(-4f, sign * 4f);
            var first = tiles.Single(r => Vector2.Distance(r.transform.position, junction + offset) < .001f);
            Assert.That(first.color.r + first.color.g, Is.Zero, "연결부와 만나는 안쪽에 끝단 감쇠가 남아 있습니다.");
            for (int sample = 1; sample < 50; sample++)
                Assert.That(tiles.Any(r => Covers(r, junction + offset * (sample / 50f))), Is.True);
        }

        // 측면이 솟을 때도 흙이 끊기지 않고, 첫 칸의 0.45초 잔상과 함께 회수됩니다.
        Call(_view, "DrawRootInvasion", start + 1.37d, null);
        Assert.That(Visible("RootInvasion_Fissure").Count(r => r.transform.lossyScale.y * 6f < 3.5f), Is.EqualTo(2));
        Assert.That(Visible("RisingBriar").Length, Is.GreaterThan(0));
        Assert.That(Visible("RisingBriar").All(r => r.sharedMaterial != warning), Is.True);
        Call(_view, "DrawRootInvasion", start + 1.82d, null);
        Assert.That(Visible("RootInvasion_Fissure").All(r => r.transform.lossyScale.y * 6f > 3.5f), Is.True);

        Call(_stomp, "CancelStomp");
        Call(_stomp, "BeginRootInvasion", 10d);
        var cast = typeof(BossStompAbility).GetField("_invasion", Hidden).GetValue(_stomp);
        var visual = typeof(BossSkillNetworkView).GetField("_rootVisual", Hidden).GetValue(_view);
        Call(visual, "Draw", cast, 12d, Vector2.zero);
        var grid = Visible("RootInvasion_Fissure");
        Assert.That(grid, Is.Not.Empty);
        Assert.That(grid.All(r => r.sharedMaterial != null && r.sharedMaterial != warning), Is.True);
    }

    /// <summary>대각선 중앙 경로의 일곱 칸, 첫 파열의 공통 뿌리 표시와 마지막 타격 후 표시 회수를 확인합니다.</summary>
    /// <param name="damage">직선 파열과 분기 파열의 중앙 경로를 각각 검사하기 위해 적용하는 피해량입니다.</param>
    [TestCase(0)]
    [TestCase(2000)]
    public void RootRupture_ShowsFixedPathAndRecoversAfterLastCell(int damage)
    {
        var controller = PrepareController(damage);
        Call(_view, "PrepareRootVisual");
        Vector2 direction = new Vector2(3f, 4f).normalized;
        Player(direction * 24f);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
        Call(_stomp, "BeginRupture");
        double start = (double)Read(_view, "GroundWarningStartedAt");
        SpriteRenderer[] Visible(string sheet) => _view.GetComponentsInChildren<SpriteRenderer>(true)
            .Where(r => r.enabled && r.sprite != null && r.sprite.name.StartsWith("Treant_" + sheet)).ToArray();

        Call(_view, "DrawRootInvasion", start + .64d, null);
        var cracks = Visible("RootInvasion_Fissure").Where(r => r.transform.lossyScale.y * 6f > 3.5f).ToArray();
        Assert.That(cracks.Length, Is.EqualTo(damage == 0 ? 7 : 11));
        Assert.That(Visible("RootInvasion_Eruption"), Is.Empty);
        Assert.That(Visible("RisingBriar"), Is.Empty);
        foreach (var crack in cracks)
            Assert.That(crack.transform.lossyScale.x * 6f, Is.EqualTo(4f).Within(.001f));
        for (int i = 0; i < 7; i++)
            Assert.That(cracks.Count(r => Vector2.Distance(r.transform.position, direction * (2f + 4f * i)) < .001f),
                Is.EqualTo(1));

        _stomp.OnStompAnimationFinished();
        Call(_stomp, "AdvanceRupture", start + .66d);
        Call(_view, "DrawRootInvasion", start + .66d, null);
        var briars = Visible("RisingBriar");
        Assert.That(Visible("RootInvasion_Eruption"), Is.Empty);
        Assert.That(briars, Has.Length.EqualTo(1));
        // 진행 방향이 대각선이어도 줄기는 위로 자라며, 발밑의 균열 중심은 움직이지 않습니다.
        Assert.That(Quaternion.Angle(briars[0].transform.rotation, Quaternion.identity), Is.LessThan(.01f));
        Assert.That(Vector2.Distance(briars[0].transform.position, direction * 2f), Is.LessThan(.001f));
        Assert.That(briars[0].sprite.name, Is.EqualTo("Treant_RisingBriar_00"));
        Assert.That(Read(_view, "HasGroundWarning"), Is.False);
        Assert.That(_stomp.IsExecuting, Is.True);
        // Animator가 먼저 대기로 돌아가도 마지막 칸과 잔상이 남아 있는 동안 본체는 디딘 자세에서 일어납니다.
        var body = _boss.GetComponent<SpriteRenderer>();
        Call(controller, "UpdateActionVisual", default(AnimatorStateInfo), Vector2.right, start + 1.5d);
        Assert.That(body.sprite.name, Is.EqualTo("Treant_RootStomp_Right_14"));
        Call(controller, "UpdateActionVisual", default(AnimatorStateInfo), Vector2.right, start + 1.9d);
        Assert.That(body.sprite.name, Is.EqualTo("Treant_RootStomp_Right_15"));
        Call(_stomp, "AdvanceRupture", start + 2.03d);
        Assert.That(Read(_view, "RuptureEndsAt"), Is.EqualTo(double.NegativeInfinity));
        // 지면 연출을 회수한 다음 갱신에서도 포효 직전까지 마지막 디딤 자세가 유지됩니다.
        var animator = _boss.GetComponent<Animator>();
        animator.Play("Base Layer.Idle", 0, 0f);
        animator.Update(0f);
        var idle = animator.GetCurrentAnimatorStateInfo(0);
        Call(controller, "UpdateActionVisual", idle, Vector2.right, start + 2.04d);
        Assert.That(body.sprite.name, Is.EqualTo("Treant_RootStomp_Right_15"));
        Call(controller, "UpdateActionVisual", idle, Vector2.right, start + 2.12d);
        Assert.That(body.sprite.name, Does.StartWith("Treant_Breath_"));
        Assert.That(_stomp.IsExecuting, Is.False);
        Assert.That(Visible("RootInvasion_Fissure"), Is.Empty);
        Assert.That(Visible("RootInvasion_Eruption"), Is.Empty);
        Assert.That(Visible("RisingBriar"), Is.Empty);
    }

    /// <summary>
    /// 중앙 네 번째 칸이 솟고 0.25초 뒤 양쪽 첫 칸이, 4유닛을 더 진행한 뒤 끝 칸이 솟는지 확인합니다.
    /// 예고 후 대상이 움직여도 경로는 고정되고 중앙에서 이미 피해를 받았으면 갈래에서 중복으로 맞지 않습니다.
    /// </summary>
    [Test]
    public void PhaseTwoRupture_HitsEachPredictedBranchOnceAfterTheJunction()
    {
        var controller = PrepareController(2000);
        Call(_view, "PrepareRootVisual");
        var junction = Player(Vector2.right * 14f).GetComponent<EnemyAbilityDamageReceiver>();
        Vector2 upper = new(18f, 4f);
        Vector2 lower = new(18f, -4f);
        Vector2 upperEnd = upper + new Vector2(1f, 1f).normalized * 4f;
        Vector2 lowerEnd = lower + new Vector2(1f, -1f).normalized * 4f;
        var firstUpper = Player(upper).GetComponent<EnemyAbilityDamageReceiver>();
        var firstLower = Player(lower).GetComponent<EnemyAbilityDamageReceiver>();
        var lastLower = Player(lowerEnd).GetComponent<EnemyAbilityDamageReceiver>();
        var target = Player(Vector2.right * 24f).GetComponent<EnemyAbilityDamageReceiver>();
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
        Call(_stomp, "BeginRupture");
        double start = (double)Read(_view, "GroundWarningStartedAt");
        target.transform.position = upperEnd;
        Physics2D.SyncTransforms();
        Call(_view, "DrawRootInvasion", start + .64d, null);
        int CountAt(string sheet, Vector2 point) => _view.GetComponentsInChildren<SpriteRenderer>(true).Count(r =>
            r.enabled && r.sprite != null && r.sprite.name.StartsWith("Treant_" + sheet) &&
            Vector2.Distance(r.transform.position, point) < .001f);
        foreach (var point in new[] { upper, lower, upperEnd, lowerEnd })
            Assert.That(CountAt("RootInvasion_Fissure", point), Is.EqualTo(1));

        double middleAt = start + .65d + 12d / 26d;
        double firstAt = middleAt + .25d;
        double lastAt = firstAt + 4d / 26d;
        Call(_stomp, "AdvanceRupture", middleAt + .001d);
        Assert.That(junction.CurrentHealth, Is.EqualTo(30));
        junction.transform.position = lowerEnd;
        Physics2D.SyncTransforms();
        Call(_stomp, "AdvanceRupture", firstAt - .001d);
        Assert.That(firstUpper.CurrentHealth, Is.EqualTo(100));
        Assert.That(firstLower.CurrentHealth, Is.EqualTo(100));
        Call(_stomp, "AdvanceRupture", firstAt + .001d);
        Call(_view, "DrawRootInvasion", firstAt + .001d, null);
        Assert.That(firstUpper.CurrentHealth, Is.EqualTo(30));
        Assert.That(firstLower.CurrentHealth, Is.EqualTo(30));
        Assert.That(CountAt("RisingBriar", upper), Is.EqualTo(1));
        Assert.That(CountAt("RisingBriar", lower), Is.EqualTo(1));

        Call(_stomp, "AdvanceRupture", lastAt - .001d);
        Assert.That(target.CurrentHealth, Is.EqualTo(100));
        Assert.That(lastLower.CurrentHealth, Is.EqualTo(100));
        Call(_stomp, "AdvanceRupture", lastAt + .001d);
        Assert.That(target.CurrentHealth, Is.EqualTo(30));
        Assert.That(lastLower.CurrentHealth, Is.EqualTo(30));
        Assert.That(junction.CurrentHealth, Is.EqualTo(30));
    }

    /// <summary>3페이즈 장거리 파열은 전 경로를 먼저 예고하고, 이동한 플레이어를 다시 조준하지 않고 양쪽 갈래를 늦게 타격합니다.</summary>
    [Test]
    public void PhaseThreeRupture_PreviewsAllBranchesAndDelaysBothSides()
    {
        var controller = PrepareController(4000);
        Call(_view, "PrepareRootVisual");
        var left = (Vector2)(Quaternion.Euler(0f, 0f, 25f) * Vector3.right);
        var right = new Vector2(left.x, -left.y);
        var overlap = Player(Vector2.right * 2f).GetComponent<EnemyAbilityDamageReceiver>();
        var opposite = Player(right * 18f).GetComponent<EnemyAbilityDamageReceiver>();
        var target = Player(Vector2.right * 27f).GetComponent<EnemyAbilityDamageReceiver>();
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
        Call(_stomp, "BeginRupture");
        double start = (double)Read(_view, "GroundWarningStartedAt");
        target.transform.position = left * 18f;
        Physics2D.SyncTransforms();
        Call(_view, "DrawRootInvasion", start + .64d, null);
        Assert.That(_view.GetComponentsInChildren<SpriteRenderer>(true).Count(r =>
            r.enabled && r.sprite != null && r.sprite.name.StartsWith("Treant_RootInvasion_Fissure")), Is.EqualTo(17));
        // 4유닛씩 4칸을 진행한 뒤 좌우 마지막 칸을 타격합니다. 첫 중앙 칸과 측면이 겹쳐도 피해는 한 번입니다.
        double lastSideImpact = start + .65d + .3d + 16d / 26d;
        Call(_stomp, "AdvanceRupture", lastSideImpact - .001d);
        Assert.That(overlap.CurrentHealth, Is.EqualTo(30));
        Assert.That(target.CurrentHealth, Is.EqualTo(100));
        Assert.That(opposite.CurrentHealth, Is.EqualTo(100));
        Call(_stomp, "AdvanceRupture", lastSideImpact + .001d);
        Assert.That(target.CurrentHealth, Is.EqualTo(30));
        Assert.That(opposite.CurrentHealth, Is.EqualTo(30));
        Call(_stomp, "CancelStomp");
        Assert.That(Read(_stomp, "UseEnhancedRupture"), Is.False);
        Assert.That(_stomp.IsExecuting, Is.False);
    }

    /// <summary>세 페이즈 모두 실제 착지 시점까지의 변위를 예측하고, 보행 예측과 도약 거리의 상한을 지키는지 확인합니다.</summary>
    /// <param name="damage">페이즈 진입을 위해 적용하는 피해입니다.</param>
    /// <param name="distance">플레이어의 초기 거리입니다. 단위는 월드 유닛입니다.</param>
    /// <param name="speed">보스에게서 멀어지는 초당 이동 거리입니다.</param>
    /// <param name="expected">예측한 착지 변위입니다. 착지 반경을 벗어날 것으로 예상해 도약을 취소하면 0입니다.</param>
    [TestCase(0, 6f, 14.5f, 12f)]
    [TestCase(0, 9f, 14.5f, 15.87f)]
    [TestCase(0, 15f, 14.5f, 18f)]
    [TestCase(2000, 6f, 14.5f, 12f)]
    [TestCase(2000, 9f, 14.5f, 15.87f)]
    // 22유닛을 뛸 때 0.94초 동안 대상이 13.63유닛을 이동하므로 시작 거리 14.87유닛에서 착지 원 끝에 닿습니다.
    [TestCase(2000, 14.86f, 14.5f, 22f)]
    [TestCase(2000, 14.88f, 14.5f, 0f)]
    [TestCase(4000, 6f, 14.5f, 12f)]
    // 26유닛을 뛸 때 0.97초 뒤의 예상 발 위치가 사거리와 반경의 합인 33유닛을 넘는지 검사합니다.
    [TestCase(4000, 18.93f, 14.5f, 26f)]
    [TestCase(4000, 18.94f, 14.5f, 0f)]
    [TestCase(4000, 9f, 14.5f, 15.87f)]
    // 상한에 닿지 않는 속도로 3페이즈 준비를 포함한 착지 시점과 전체 모션 종료 시점을 구분합니다.
    [TestCase(4000, 6f, 5f, 8.45f)]
    public void Leap_PredictsLandingByPhase(int damage, float distance, float speed, float expected)
    {
        PrepareController(damage);
        var player = Player(Vector2.right * distance);
        player.AddComponent<Rigidbody2D>().linearVelocity = Vector2.right * speed;
        var approach = _boss.GetComponent<BossApproachAbility>();
        var travel = (Vector2)typeof(BossApproachAbility).GetMethod("CalculateTravel", Hidden)
            .Invoke(approach, new object[] { player.GetComponent<TargetableComponent>() });
        Assert.That(Vector2.Distance(travel, Vector2.right * expected), Is.LessThan(.001f));
        if (expected != 0f) return;

        // 선택 이후 플레이어가 더 멀어졌다면 실행 직전에도 취소해 접촉 피해나 다음 행동이 잠기지 않아야 합니다.
        Call(approach, "Activate");
        Assert.That(approach.IsExecuting, Is.False);
        Assert.That(Read(_boss.GetComponentInChildren<EnemyContactDamage>(true), "SuppressContactDamage"), Is.False);
    }

    /// <summary>가까운 동료가 있어도 일반 가시는 전투 대상을 조준하고 전용 연속 가시는 기존 근거리 탐색을 유지합니다.</summary>
    [Test]
    public void Stomp_ReactiveWarningMatchesAssignedPlayer()
    {
        PrepareController(0);
        var nearby = Player(Vector2.left * 4f);
        var assigned = Player(Vector2.right * 12f);
        Set(_stomp, "_isExecuting", true);
        Call(_stomp, "BeginWarning");
        var center = typeof(BossStompAbility).GetField("_warningCenter", Hidden);
        Assert.That(center.GetValue(_stomp), Is.EqualTo((Vector2)assigned.transform.position));
        typeof(BossStompAbility).GetProperty("UseBarrage", Hidden).SetValue(_stomp, true);
        Call(_stomp, "BeginWarning");
        Assert.That(center.GetValue(_stomp), Is.EqualTo((Vector2)nearby.transform.position));
    }

    /// <summary>같은 원거리에서 돌진 직후에는 가시를 고르고, 두 능력이 모두 대기 중이면 근접 접근을 재개합니다.</summary>
    [Test]
    public void PlayerAttack_AlternatesReadyAttacksAndApproachesWhileCoolingDown()
    {
        var controller = PrepareController(0);
        Player(Vector2.right * 12f);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_charge));
        Call(controller, "PlaySelectedAbilityAnimation", _charge);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));

        var nextUse = typeof(EnemyAbility).GetField("_nextUseTime", Hidden);
        nextUse.SetValue(_stomp, double.PositiveInfinity);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_charge));
        nextUse.SetValue(_charge, double.PositiveInfinity);
        var refreshTime = typeof(MovingEnemyController).GetField("_nextPathRefreshTime", Hidden);
        refreshTime.SetValue(controller, -1d);
        controller.ExecuteBehavior();
        Assert.That((double)refreshTime.GetValue(controller), Is.GreaterThan(-1d));
    }

    /// <summary>재사용 대기 중인 돌진 대신 가시를 고르고, 돌진이 준비되어 예고를 시작하면 물리 이동을 멈춥니다.</summary>
    [Test]
    public void Charge_CooldownSelectsSpikesThenWindupHoldsBodyStill()
    {
        var controller = PrepareController(0);
        Player(Vector2.right * 17f); // 1페이즈에서는 9유닛 밖에 정지한 대상에게 돌진을 우선합니다.
        var body = _boss.GetComponent<Rigidbody2D>();
        var spawned = typeof(Unity.Netcode.NetworkBehaviour).GetProperty("IsSpawned");
        spawned.SetValue(_view, true);
        try
        {
            Assert.That(_charge.CheckCondition(), Is.True);
            typeof(EnemyAbility).GetField("_nextUseTime", Hidden).SetValue(_charge, double.PositiveInfinity);
            Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
            Assert.That(_charge.IsExecuting, Is.False);
            Assert.That(body.bodyType, Is.EqualTo(RigidbodyType2D.Kinematic));

            Call(_charge, "ResetCooldown");
            body.linearVelocity = Vector2.right * 5f;
            controller.ExecuteBehavior();
            Assert.That(_charge.IsExecuting, Is.True);
            double windupEnd = (double)typeof(BossChargeAbility).GetField("_stateEndsAt", Hidden).GetValue(_charge);
            Assert.That(windupEnd - FieldSimulationTime.Seconds(_charge), Is.EqualTo(.9d).Within(.001d));
            Assert.That(body.linearVelocity, Is.EqualTo(Vector2.zero));
            body.linearVelocity = Vector2.right;
            Call(_charge, "FixedUpdate");
            Assert.That(body.linearVelocity, Is.EqualTo(Vector2.zero));
            Assert.That(Read(_charge, "IsCharging"), Is.False);
        }
        finally
        {
            spawned.SetValue(_view, false);
        }
    }

    /// <summary>2페이즈의 0.65초 예고 동안 횡이동만 최대 4유닛까지 예측하며 예고 후에는 방향을 바꾸지 않는지 확인합니다.</summary>
    /// <param name="retreatSpeed">플레이어가 보스에게서 멀어지는 초당 거리입니다. 음수이면 접근합니다.</param>
    /// <param name="lateralSpeed">진행축에 수직인 초당 이동 거리입니다. 음수이면 아래로 이동합니다.</param>
    /// <param name="lead">예고 시점의 발 위치에서 위쪽으로 조준을 이동할 거리입니다. 단위는 월드 유닛입니다.</param>
    [TestCase(6f, 0f, 0f)]
    [TestCase(-6f, 4f, 2.6f)]
    [TestCase(0f, 14.5f, 4f)]
    [TestCase(0f, -14.5f, -4f)]
    public void PhaseTwoCharge_LocksLateralLeadDuringWindup(float retreatSpeed, float lateralSpeed, float lead)
    {
        PrepareController(2000);
        var player = Player(Vector2.right * 16f).AddComponent<Rigidbody2D>();
        player.linearVelocity = new Vector2(retreatSpeed, lateralSpeed);
        // 프리뷰 씬에서는 네트워크 스폰 여부만 재현하고 공격 선택과 독립적으로 실제 돌진 준비를 실행합니다.
        var spawned = typeof(Unity.Netcode.NetworkBehaviour).GetProperty("IsSpawned");
        spawned.SetValue(_view, true);
        try
        {
            Call(_charge, "Activate");
            Assert.That(_charge.IsExecuting, Is.True);
            double end = (double)typeof(BossChargeAbility).GetField("_stateEndsAt", Hidden).GetValue(_charge);
            Assert.That(end - FieldSimulationTime.Seconds(_charge), Is.EqualTo(.65d).Within(.001d));
            var direction = typeof(BossChargeAbility).GetField("_direction", Hidden);
            Vector2 expected = new Vector2(16f, lead).normalized;
            Assert.That(Vector2.Distance((Vector2)direction.GetValue(_charge), expected), Is.LessThan(.001f));
            player.linearVelocity = Vector2.down * 14.5f;
            player.position = Vector2.up * 16f;
            Physics2D.SyncTransforms();
            Call(_charge, "FixedUpdate");
            Assert.That(Read(_charge, "IsCharging"), Is.False);
            Assert.That(Vector2.Distance((Vector2)direction.GetValue(_charge), expected), Is.LessThan(.001f));
        }
        finally
        {
            spawned.SetValue(_view, false);
        }
    }

    /// <summary>조준 후 멀어진 플레이어에게 닿지 못한 경우에만 추가 제동 시간을 부여하는지 확인합니다.</summary>
    /// <param name="touching">예고가 끝나는 순간 이미 제동 거리에 들어왔으면 true입니다.</param>
    [TestCase(false)]
    [TestCase(true)]
    public void Charge_OnlyAddsRecoveryAfterMissingPlayer(bool touching)
    {
        PrepareController(0);
        var player = Player(Vector2.right * 12f);
        Set(_charge, "_isExecuting", true);
        Set(_charge, "_remainingCharges", 1);
        Call(_charge, "BeginWindup", 0f);
        if (touching)
        {
            player.transform.position = Vector2.right * .5f;
            Physics2D.SyncTransforms();
            Call(_charge, "FixedUpdate");
        }
        else
        {
            Call(_charge, "BeginRecovery");
        }
        double endsAt = (double)typeof(BossChargeAbility).GetField("_stateEndsAt", Hidden).GetValue(_charge);
        Assert.That(endsAt - FieldSimulationTime.Seconds(_charge), Is.EqualTo(touching ? .45d : .9d).Within(.001d));
    }

    /// <summary>
    /// 3페이즈 돌진이 보행 경계에서 막히면 즉시 다시 돌진하지 않고 제동을 마친 후 같은 대상을 추적합니다.
    /// 다음 돌진을 시작할 때에는 앞선 충돌 기록을 지우는지도 확인합니다.
    /// </summary>
    [Test]
    public void PhaseThreeCharge_PursuesAfterBrakingAtNavigationBoundary()
    {
        var controller = PrepareController(4000);
        var player = Player(Vector2.right * 14f);
        Set(_charge, "_isExecuting", true);
        Set(_charge, "_remainingCharges", 2);
        // 활성 씬의 베이크 상태와 관계없이 첫 이동부터 보행 가능한 영역이 없도록 설정합니다.
        Set(_charge, "_chargeNavigationFilter", new UnityEngine.AI.NavMeshQueryFilter { areaMask = 0 });
        Call(_charge, "BeginWindup", 0f);
        Call(_charge, "FixedUpdate");
        Assert.That(Read(_charge, "BlockedByTerrain"), Is.True);
        Assert.That(_charge.IsExecuting, Is.True);
        Assert.That(typeof(BossChargeAbility).GetMethod("CanFollowUp", Hidden).Invoke(_charge, null), Is.False);
        var pursuit = typeof(Stage1BossController).GetField("_pursuitTarget", Hidden);
        Assert.That(pursuit.GetValue(controller), Is.Null);

        Set(_charge, "_stateEndsAt", -1d);
        Call(_charge, "FixedUpdate");
        Assert.That(_charge.IsExecuting, Is.False);
        Call(controller, "OnAbilityCompleted", _charge);
        Assert.That(pursuit.GetValue(controller), Is.SameAs(player.GetComponent<TargetableComponent>()));
        Call(_charge, "BeginWindup", .5f);
        Assert.That(Read(_charge, "BlockedByTerrain"), Is.False);
    }

    /// <summary>3페이즈 첫 돌진이 플레이어에게 닿으면 추가 돌진을 취소하고 빗나가면 재조준 기회만 남깁니다.</summary>
    /// <param name="touching">준비 직후 이미 몸통에 닿은 경우를 재현합니다.</param>
    [TestCase(true)]
    [TestCase(false)]
    public void PhaseThreeCharge_OnlyKeepsSecondAttemptAfterMiss(bool touching)
    {
        PrepareController(4000);
        var player = Player(Vector2.right * 12f);
        Set(_charge, "_isExecuting", true);
        Set(_charge, "_remainingCharges", 2);
        Call(_charge, "BeginWindup", 0f);
        if (touching)
        {
            player.transform.position = Vector2.right * .5f;
            Physics2D.SyncTransforms();
            Call(_charge, "FixedUpdate");
        }
        else Call(_charge, "BeginRecovery");
        Assert.That(typeof(BossChargeAbility).GetField("_remainingCharges", Hidden).GetValue(_charge),
            Is.EqualTo(touching ? 0 : 1));
        // 첫 타깃 대신 다른 플레이어를 선택한 경우에는 남은 돌진을 전환하지 않습니다.
        Player(Vector2.up * 12f);
        Assert.That(typeof(BossChargeAbility).GetMethod("CanFollowUp", Hidden).Invoke(_charge, null), Is.False);
    }

    /// <summary>정북과 위 대각선의 본체 방향을 구분하고, 진행 흔적은 실제 돌진 벡터를 따르는지 확인합니다.</summary>
    /// <param name="horizontal">위쪽 10유닛에 대한 좌우 변위입니다. 단위는 월드 유닛입니다.</param>
    /// <param name="direction">돌진 중에 앞세울 어깨를 보여 주는 시트의 방향입니다.</param>
    [TestCase(-7f, "Left")]
    [TestCase(7f, "Right")]
    [TestCase(0f, "Up")]
    public void Charge_UpwardStridePreservesDirectionOfTravel(float horizontal, string direction)
    {
        var controller = PrepareController(2000);
        var motion = Read(_view, "CurrentCharge");
        var type = motion.GetType();
        var state = type.GetField("State");
        state.SetValue(motion, System.Enum.Parse(state.FieldType, "Charging"));
        var travel = new Vector2(horizontal, 10f);
        type.GetField("Travel").SetValue(motion, travel);
        type.GetField("Duration").SetValue(motion, .6f);
        Call(controller, "UpdateChargeVisual", motion, .01d);
        Assert.That(_boss.GetComponent<SpriteRenderer>().sprite.name, Does.StartWith($"Treant_Rush_{direction}_"));
        var trail = _boss.transform.Find("Melee Ground");
        Vector2 axis = horizontal == 0f ? Vector2.up : horizontal < 0f ? Vector2.left : Vector2.right;
        Assert.That(Vector2.Distance(trail.TransformDirection(axis), travel.normalized), Is.LessThan(.001f));
        if (horizontal != 0f) return;

        // 0.6초 돌진의 20번째 자세에서 반대 발이 닿습니다. 발이 떠 있을 때에는 그림자를 남기지 않습니다.
        var contact = _boss.transform.Find("Foot Contact").GetComponent<SpriteRenderer>();
        float firstX = contact.transform.localPosition.x;
        Call(controller, "UpdateChargeVisual", motion, .21d);
        Assert.That(contact.enabled, Is.False);
        Call(controller, "UpdateChargeVisual", motion, .29d);
        Assert.That(contact.enabled, Is.True);
        Assert.That(contact.transform.localPosition.x * firstX, Is.LessThan(0f));
        Assert.That(_boss.transform.position, Is.EqualTo(Vector3.zero));
    }

    /// <summary>예고와 네 방향의 40개 자세가 연결되고, 발을 디딘 자리에만 흙이 남는지 확인합니다.</summary>
    /// <param name="damage">확인할 페이즈에 진입하기 위해 최대 체력에서 뺄 값입니다.</param>
    /// <param name="x">돌진 방향의 수평 성분입니다.</param>
    /// <param name="y">돌진 방향의 수직 성분입니다.</param>
    /// <param name="direction">표시할 본체 스프라이트의 방향 이름입니다.</param>
    [TestCase(0, 0, -1, "Down")]
    [TestCase(0, -1, 0, "Left")]
    [TestCase(0, 1, 0, "Right")]
    [TestCase(0, 0, 1, "Up")]
    [TestCase(2000, 1, 0, "Right")]
    [TestCase(4000, 0, 1, "Up")]
    public void ChargeMotion_UsesDedicatedFramesAndRestoresAnimator(int damage, int x, int y, string direction)
    {
        var controller = PrepareController(damage);
        var renderer = _boss.GetComponent<SpriteRenderer>();
        var original = renderer.sprite;
        var motion = Read(_view, "CurrentCharge");
        var type = motion.GetType();
        var phase = type.GetField("State");
        type.GetField("Travel").SetValue(motion, new Vector2(x, y) * (float)Read(_charge, "ChargeDistance"));
        type.GetField("Duration").SetValue(motion, .6f);
        var warning = (LineRenderer)typeof(BossSkillNetworkView).GetField("chargeWarning", Hidden).GetValue(_view);
        var seen = new System.Collections.Generic.HashSet<Sprite>();
        var path = warning.transform.Find("Charge Direction").GetComponent<SpriteRenderer>();
        var skid = _boss.transform.Find("Slam Fissure").GetComponent<SpriteRenderer>();
        void Sample(string state, int expectedPose, double time)
        {
            phase.SetValue(motion, System.Enum.Parse(phase.FieldType, state));
            Call(_view, "DrawChargeWarning", motion);
            Call(controller, "UpdateChargeVisual", motion, time);
            Assert.That(warning.enabled, Is.EqualTo(state == "Windup"));
            if (warning.enabled)
            {
                float expectedWidth = y > 0 ? 4.4f : y < 0 ? 3.1f : 5.2f;
                Assert.That(warning.startWidth, Is.EqualTo(expectedWidth).Within(.01f));
            }
            Assert.That(path.enabled, Is.EqualTo(warning.enabled));
            if (path.enabled)
            {
                // 예고의 끝이 경로 밖으로 밀리거나 새 시트의 여백 때문에 판정 폭과 달라지면 실패합니다.
                float length = Vector3.Distance(warning.GetPosition(0), warning.GetPosition(1));
                Assert.That(path.sprite.name, Is.EqualTo("Treant_ChargePath_0"));
                Assert.That(path.sprite.rect.width / path.sprite.pixelsPerUnit * Mathf.Abs(path.transform.lossyScale.x),
                    Is.EqualTo(length).Within(.01f));
                Assert.That(path.sprite.rect.height / path.sprite.pixelsPerUnit * Mathf.Abs(path.transform.lossyScale.y),
                    Is.EqualTo(warning.startWidth).Within(.01f));
            }
            Assert.That(renderer.sprite.name, Is.EqualTo($"Treant_Rush_{direction}_{expectedPose}"));
            Assert.That(renderer.sprite.pivot.y, Is.EqualTo(27.64f).Within(.01f));
            Assert.That(seen.Add(renderer.sprite), Is.True);
        }
        var trail = _boss.transform.Find("Melee Ground").GetComponent<SpriteRenderer>();
        var brake = _boss.transform.Find("Melee Foreground").GetComponent<SpriteRenderer>();
        double[] windupMs = { 30, 90, 150, 220, 285, 360, 490, 615 };
        for (int i = 0; i < windupMs.Length; i++)
        {
            Sample("Windup", i, windupMs[i] * .6d / 650d);
            if (x != 0) continue;
            var support = _boss.transform.Find("Foot Contact");
            var other = _boss.transform.Find("Second Foot Contact");
            Assert.That(Mathf.Abs(support.localPosition.x - other.localPosition.x), Is.EqualTo(.11f).Within(.0001f));
            Assert.That(support.localPosition.y, Is.EqualTo(other.localPosition.y));
        }
        Assert.That(skid.enabled || trail.enabled || brake.enabled, Is.False);
        // 마지막 준비 예고를 다시 생성하지 않고 같은 0.6초 안에서 균열이 중간과 끝까지 자라는지 확인합니다.
        var preview = typeof(BossSkillNetworkView).GetField("_attackWarning", Hidden).GetValue(_view);
        Call(preview, "Tick", .31d);
        Assert.That(path.sprite.name, Is.EqualTo("Treant_ChargePath_6"));
        Call(preview, "Tick", .59d);
        Assert.That(path.sprite.name, Is.EqualTo("Treant_ChargePath_11"));
        var startedAt = type.GetField("StartedAt");
        startedAt.SetValue(motion, .6d);
        type.GetField("Duration").SetValue(motion, .8f);
        for (int i = 0; i < 26; i++)
        {
            Sample("Charging", 8 + i, .6d + (i + .1d) * .8d / 26d);
            if (i == 0) Assert.That(trail.sprite.name, Is.EqualTo($"Treant_Drive_{direction}_0"));
            if (i < 12) Assert.That(skid.enabled, Is.False);
            if (i == 12) Assert.That(skid.sprite.name, Is.EqualTo($"Treant_Skid_{direction}_0"));
            if (i < 25) Assert.That(brake.enabled, Is.False);
        }
        Assert.That(brake.sprite.name, Is.EqualTo($"Treant_Brake_{direction}_0"));
        Vector3 stop = brake.transform.position;
        startedAt.SetValue(motion, 1.4d);
        type.GetField("Duration").SetValue(motion, .9f);
        // 빗나간 경우에도 처음 0.45초 동안 제동하고 같은 발의 파편을 다시 시작하지 않습니다.
        double[] recoverySeconds = { .03, .12, .23, .32, .38, .44 };
        for (int i = 0; i < recoverySeconds.Length; i++)
        {
            Sample("Recovery", 34 + i, 1.4d + recoverySeconds[i]);
            if (i == 0)
            {
                Assert.That(brake.sprite.name, Is.EqualTo($"Treant_Brake_{direction}_1"));
                Assert.That(brake.transform.position, Is.EqualTo(stop));
            }
        }
        Call(controller, "UpdateChargeVisual", motion, 2.2d);
        Assert.That(renderer.sprite.name, Is.EqualTo($"Treant_Rush_{direction}_39"));
        Assert.That(skid.enabled || trail.enabled || brake.enabled, Is.False);
        Call(controller, "ResetMovementVisual");
        Assert.That(renderer.sprite, Is.SameAs(original));
        Assert.That(_boss.transform.position, Is.EqualTo(Vector3.zero));
        Assert.That(brake.transform.localRotation, Is.EqualTo(Quaternion.identity));
        Assert.That(trail.transform.localScale, Is.EqualTo(Vector3.one));
    }

    /// <summary>두 번째 접지 전에 충돌하면 실제 제동 위치에만 흙이 튀고 재돌진 준비 때 지워지는지 확인합니다.</summary>
    [Test]
    public void Charge_EarlyRecoveryPlantsAtStopAndClearsOnNextWindup()
    {
        var controller = PrepareController(4000);
        var motion = Read(_view, "CurrentCharge");
        var type = motion.GetType();
        var state = type.GetField("State");
        type.GetField("Travel").SetValue(motion, Vector2.up * (float)Read(_charge, "ChargeDistance"));
        type.GetField("Duration").SetValue(motion, .8f);
        state.SetValue(motion, System.Enum.Parse(state.FieldType, "Charging"));
        Call(controller, "UpdateChargeVisual", motion, .01d);
        var launch = _boss.transform.Find("Melee Ground");
        var start = launch.position;
        _boss.transform.position = Vector3.up * 5f;
        Call(controller, "UpdateChargeVisual", motion, .18d);
        Assert.That(Vector3.Distance(launch.position, start), Is.LessThan(.001f));

        type.GetField("StartedAt").SetValue(motion, .2d);
        type.GetField("Duration").SetValue(motion, .45f);
        type.GetField("Travel").SetValue(motion, Vector2.up);
        state.SetValue(motion, System.Enum.Parse(state.FieldType, "Recovery"));
        Call(controller, "UpdateChargeVisual", motion, .21d);
        var brake = _boss.transform.Find("Melee Foreground").GetComponent<SpriteRenderer>();
        Assert.That(brake.sprite.name, Is.EqualTo("Treant_Brake_Up_0"));
        Assert.That(brake.transform.position, Is.EqualTo(_boss.transform.TransformPoint(.04f, 0f, 0f)));
        Assert.That(_boss.transform.Find("Slam Fissure").GetComponent<SpriteRenderer>().enabled, Is.False);

        state.SetValue(motion, System.Enum.Parse(state.FieldType, "Windup"));
        Call(controller, "UpdateChargeVisual", motion, .7d);
        Assert.That(brake.enabled || launch.GetComponent<SpriteRenderer>().enabled, Is.False);
    }

    /// <summary>예고 중 발을 들고 실제 파열에 맞춰 한 번씩 디딥니다. 같은 타격을 여러 화면에서 샘플링해도 파편을 중복 생성하지 않습니다.</summary>
    [Test]
    public void StompMotion_HoldsLiftAndLandsOncePerGroundWave()
    {
        var controller = PrepareController(0);
        var renderer = _boss.GetComponent<SpriteRenderer>();
        void Sample(double now, double impact, bool warning, int frame)
        {
            Call(controller, "UpdateStompVisual", Vector2.right, now, impact, warning);
            Assert.That(renderer.sprite.name, Is.EqualTo("Treant_RootStomp_Right_" + frame));
        }
        Sample(.08d, double.NegativeInfinity, true, 1);
        Sample(.95d, double.NegativeInfinity, true, 7);
        Sample(1d, 1d, true, 8);
        var particles = _boss.transform.Find("Movement Debris").GetComponent<ParticleSystem>();
        Sample(1.1d, 1d, true, 11);
        Sample(1.17d, 1d, true, 14);
        Assert.That(particles.particleCount, Is.EqualTo(10));
        Sample(1.45d, 1d, true, 4);
        Sample(1.5d, 1.5d, false, 8);
        Assert.That(particles.particleCount, Is.EqualTo(20));
        Sample(1.8d, 1.5d, false, 0);
        Assert.That(_boss.transform.position, Is.EqualTo(Vector3.zero));
    }

    /// <summary>각 방향의 내려찍기가 같은 피벗에서 접촉하고 중단 시 본체와 효과가 함께 복구되는지 확인합니다.</summary>
    /// <param name="x">서버에서 전달한 공격 방향의 가로 성분입니다.</param>
    /// <param name="y">서버에서 전달한 공격 방향의 세로 성분입니다.</param>
    /// <param name="direction">시트에 기록된 방향 이름입니다.</param>
    [TestCase(0, -1, "Down")]
    [TestCase(-1, 0, "Left")]
    [TestCase(1, 0, "Right")]
    [TestCase(0, 1, "Up")]
    public void MeleeSlam_AlignsLayersAndClearsThemOnInterruption(int x, int y, string direction)
    {
        var controller = PrepareController(2000);
        var body = _boss.GetComponent<SpriteRenderer>();
        var original = body.sprite;
        var ground = _boss.transform.Find("Melee Ground").GetComponent<SpriteRenderer>();
        var foreground = _boss.transform.Find("Melee Foreground").GetComponent<SpriteRenderer>();
        var fissure = _boss.transform.Find("Slam Fissure").GetComponent<SpriteRenderer>();
        Call(_view, "ApplySkill", BossSkill.FissureSlam, new Vector2(x, y), Vector2.zero);
        Call(controller, "UpdateSwingVisual", 0f);
        Assert.That(ground.enabled || foreground.enabled, Is.False);

        // 무기를 든 동안 균열의 길이와 방향이 이미 보이며 타격 직후 배속이 원래대로 돌아옵니다.
        var animator = _boss.GetComponent<Animator>();
        Call(controller, "UpdateSwingVisual", .2f);
        Assert.That(fissure.enabled, Is.True);
        Assert.That(body.sprite.name, Is.EqualTo($"Treant_Slam_{direction}_4"));
        Assert.That(animator.GetFloat("AttackAnimSpeed"), Is.LessThan(1f));
        Vector3 warningCenter = fissure.transform.position;
        Call(controller, "UpdateSwingVisual", 2f / 7f);
        Assert.That(animator.GetFloat("AttackAnimSpeed"), Is.EqualTo(1f));
        Assert.That(fissure.transform.position, Is.EqualTo(warningCenter));
        Assert.That(fissure.sprite.name, Is.EqualTo("Treant_FissureFan_12"));
        Assert.That(body.sprite.name, Is.EqualTo($"Treant_Slam_{direction}_6"));
        Assert.That(ground.enabled, Is.True);
        Assert.That(ground.sprite.name, Is.EqualTo($"Treant_Slam_Ground_{direction}_6"));
        Assert.That(fissure.enabled, Is.True);
        Assert.That(fissure.sortingOrder, Is.LessThan(ground.sortingOrder));
        Assert.That(Vector2.Distance(fissure.transform.position, new Vector2(x, y) * 6f), Is.LessThan(.001f));
        Assert.That(ground.sortingLayerName, Is.EqualTo("Default"));
        Assert.That(ground.sprite.pivot, Is.EqualTo(body.sprite.pivot));
        Assert.That(ground.transform.localPosition, Is.EqualTo(Vector3.zero));
        Call(controller, "UpdateSwingVisual", 297f / 648f);
        // 위로 내리칠 때는 본체 뒤에서 흙이 튀므로 전면 시트가 비어 있습니다.
        Assert.That(foreground.enabled, Is.EqualTo(y != 1));
        if (y != 1)
        {
            Assert.That(foreground.sprite.name, Is.EqualTo($"Treant_Slam_FX_{direction}_9"));
            Assert.That(foreground.sortingOrder, Is.GreaterThan(body.sortingOrder));
            Assert.That(foreground.sprite.pivot, Is.EqualTo(body.sprite.pivot));
        }

        Call(controller, "ResetMovementVisual");
        Assert.That(ground.enabled || foreground.enabled || fissure.enabled, Is.False);
        Assert.That(body.sprite, Is.SameAs(original));
        // 시설에 사용하는 제자리 내려찍기에는 먼 곳까지 뻗는 균열을 표시하지 않습니다.
        Call(_view, "ApplySkill", BossSkill.Slam, new Vector2(x, y), Vector2.zero);
        Call(controller, "UpdateSwingVisual", 2f / 7f);
        Assert.That(ground.enabled, Is.True);
        Assert.That(fissure.enabled, Is.False);
        Call(controller, "ResetMovementVisual");
        Assert.That(_boss.transform.position, Is.EqualTo(Vector3.zero));
    }

    [TestCase(1, 0)]
    [TestCase(-1, 0)]
    [TestCase(0, 1)]
    [TestCase(0, -1)]
    public void MeleeHit_ReachesPlayerAtBodyEdge(int x, int y)
    {
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var player = PlayerAtBodyEdge(attack, new Vector2(x, y));
        Assert.That(attack.TryUse(), Is.True);
        int hp = player.CurrentHealth;
        attack.OnBossMeleeHit();
        Assert.That(player.CurrentHealth, Is.EqualTo(hp - 40));
        attack.OnBossMeleeHit();
        Assert.That(player.CurrentHealth, Is.EqualTo(hp - 40));
    }

    /// <summary>플레이어가 위쪽으로 이동하며 몸통 중심을 지나도 첫 휘두르기는 발 방향을 기준으로 한 번만 맞아야 합니다.</summary>
    /// <param name="damage">첫 타의 방향과 페이즈별 피해를 검사하기 위한 누적 피해량입니다.</param>
    [TestCase(0)]
    [TestCase(2000)]
    [TestCase(4000)]
    public void MeleeHit_UsesFeetDirectionWhenPlayerCrossesBodyCenter(int damage)
    {
        var controller = PrepareController(damage);
        // 직전 이동과 공격 방향이 달라도 보스는 위를 보고 때려야 합니다.
        _boss.GetComponent<EnemyAnimation>().SetFacingDirection(Vector2.left);
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var body = (Collider2D)new SerializedObject(attack).FindProperty("_bodyCollider").objectReferenceValue;
        Physics2D.SyncTransforms();
        Vector2 center = body.bounds.center;
        // 시전 때와 타격 때 몸통 중심 기준 방향만 뒤집히고, 보스 발 기준으로는 계속 위쪽입니다.
        var player = Player(center + Vector2.down * .65f);
        Assert.That(player.transform.position.y, Is.GreaterThan(_boss.transform.position.y));
        Assert.That(attack.TryUse(), Is.True);
        Call(controller, "PlaySelectedAbilityAnimation", attack);
        Call(controller, "UpdateSwingVisual", 0f);
        Assert.That(_boss.GetComponent<SpriteRenderer>().sprite.name, Is.EqualTo("Treant_Cleave_Up_0"));
        player.transform.position = center + Vector2.up;
        Physics2D.SyncTransforms();
        attack.OnBossMeleeHit();
        attack.OnBossMeleeHit();
        Assert.That(player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(60 - (controller.Phase - 1) * 5));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void MeleeHit_MissesPlayerWhoLeavesRangeOrGoesBehind(bool dodge)
    {
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var player = PlayerAtBodyEdge(attack, Vector2.right);
        Assert.That(attack.TryUse(), Is.True);
        int hp = player.CurrentHealth;
        var point = player.transform.position;
        point.x = dodge ? point.x + 1f : -point.x + .7f;
        player.transform.position = point;
        Physics2D.SyncTransforms();
        attack.OnBossMeleeHit();
        Assert.That(player.CurrentHealth, Is.EqualTo(hp));
    }

    /// <summary>스프라이트가 상하와 좌우로 전환되는 대각선 양쪽에서도 폭과 경로 중심이 연속인지 확인합니다.</summary>
    /// <param name="angle">네 사분면에서 방향 분류가 바뀌는 경계각입니다. 단위는 도입니다.</param>
    [TestCase(45f)]
    [TestCase(135f)]
    [TestCase(225f)]
    [TestCase(315f)]
    public void ChargeWarning_ChangesContinuouslyAtDiagonal(float angle)
    {
        var motion = Read(_view, "CurrentCharge");
        var type = motion.GetType();
        var state = type.GetField("State");
        state.SetValue(motion, System.Enum.Parse(state.FieldType, "Windup"));
        type.GetField("Duration").SetValue(motion, .65f);
        var warning = (LineRenderer)typeof(BossSkillNetworkView).GetField("chargeWarning", Hidden).GetValue(_view);

        void Show(float degrees)
        {
            float radians = degrees * Mathf.Deg2Rad;
            type.GetField("Travel").SetValue(motion, new Vector2(Mathf.Cos(radians), Mathf.Sin(radians)) * 18f);
            Call(_view, "DrawChargeWarning", motion);
        }

        Show(angle - .05f);
        float width = warning.startWidth;
        var start = warning.GetPosition(0);
        var end = warning.GetPosition(1);
        Show(angle + .05f);
        Assert.That(warning.startWidth, Is.EqualTo(width).Within(.01f));
        Assert.That(warning.startWidth, Is.EqualTo(angle < 180f ? 4.8f : 4.15f).Within(.01f));
        Assert.That(Vector3.Distance(start, warning.GetPosition(0)), Is.LessThan(.01f));
        Assert.That(Vector3.Distance(end, warning.GetPosition(1)), Is.LessThan(.05f));
    }

    /// <summary>좌우 예고선 위로 벗어나면 예전 몸통 영역 안이라도 멈추지 않고 다시 띠에 닿을 때만 제동합니다.</summary>
    /// <param name="sign">오른쪽은 1, 왼쪽은 -1입니다.</param>
    [TestCase(1)]
    [TestCase(-1)]
    public void ChargeStop_UsesSideStripInsteadOfWholeBody(int sign)
    {
        PrepareController(0);
        var player = Player(new Vector2(sign * .5f, 5.4f));
        // 반지름 0.25의 일반 피격 콜라이더만 남겨 띠 상단 5.1과의 교차를 검사합니다.
        foreach (var collider in player.GetComponents<Collider2D>())
            if (collider.isTrigger) collider.enabled = false;
        Set(_charge, "_direction", Vector2.right * sign);
        var state = typeof(BossChargeAbility).GetField("_state", Hidden);
        state.SetValue(_charge, System.Enum.Parse(state.FieldType, "Windup"));
        Physics2D.SyncTransforms();
        Assert.That(_charge.IsInStoppingRange, Is.False);
        player.transform.position = new Vector2(sign * .5f, 5.3f);
        Physics2D.SyncTransforms();
        Assert.That(_charge.IsInStoppingRange, Is.True);
    }

    /// <summary>예고에서 고정한 방향으로 실제 이동한 뒤 플레이어와 접촉한 경우에만 피해를 한 번 주고 제동합니다.</summary>
    /// <param name="x">돌진의 가로 방향 성분입니다.</param>
    /// <param name="y">돌진의 세로 방향 성분입니다.</param>
    [TestCase(1, 0)]
    [TestCase(-1, 0)]
    [TestCase(0, 1)]
    [TestCase(0, -1)]
    public void ChargeHit_DamagesPlayerBeforeStoppingWithoutTrigger(int x, int y)
    {
        PrepareController(0);
        var direction = new Vector2(x, y);
        var player = PlayerAtBodyEdge(_charge, direction);
        var contact = _boss.GetComponentInChildren<EnemyContactDamage>();
        Call(contact, "Awake");
        Set(_boss.GetComponent<EnemyNetworkController>(), "runOffline", true);
        int hp = player.CurrentHealth;
        Set(_charge, "_isExecuting", true);
        Set(_charge, "_direction", direction);
        Set(_charge, "_origin", -direction * 4f);
        var phase = typeof(BossChargeAbility).GetField("_state", Hidden);
        // 발과 몸통 중심의 높이 차이로 새 조준이 대각선이 되지 않도록 준비 시점의 정방향을 고정합니다.
        phase.SetValue(_charge, System.Enum.Parse(phase.FieldType, "Windup"));
        if (y == 0)
        {
            // 근접용 몸통과 0.65 떨어져 있어도 비대칭 피격 폴리곤의 모서리는 캡슐에 닿지 않을 수 있습니다.
            // 좌우 정면의 반원 중심에서 실제 피격면까지의 거리로 접촉을 독립적으로 검증합니다.
            var side = PlayerHurtbox(player.gameObject);
            Vector2 cap = (Vector2)_boss.transform.position + new Vector2(x * .825f, 2.5f);
            bool touches = Vector2.Distance(cap, side.ClosestPoint(cap)) <= 2.6f;
            Assert.That(_charge.IsInStoppingRange, Is.EqualTo(touches));

            // 높이를 캡슐 중심에 맞추고 정면 끝 3.425의 바깥과 안쪽에서 모두 검사합니다.
            var bounds = side.bounds;
            float near = x > 0 ? bounds.min.x : bounds.max.x;
            player.transform.position += new Vector3(x * 3.55f - near, 2.5f - bounds.center.y, 0f);
            Physics2D.SyncTransforms();
            Assert.That(_charge.IsInStoppingRange, Is.False);
            player.transform.position -= (Vector3)direction * .30f;
            Physics2D.SyncTransforms();
        }
        Assert.That(_charge.IsInStoppingRange, Is.EqualTo(y == 0));
        phase.SetValue(_charge, System.Enum.Parse(phase.FieldType, "Charging"));
        Set(_charge, "_stateEndsAt", double.PositiveInfinity);
        if (y != 0)
        {
            AssertMiss();
            var hurtbox = PlayerHurtbox(player.gameObject);
            if (y > 0)
            {
                // 하단이 6.1보다 낮아도 머리 옆 빈 공간이면 통과한다.
                MoveHurtbox(-2.8f, 5.6f);
                AssertMiss();
                MoveHurtbox(2.8f, 5.6f);
                AssertMiss();
                MoveHurtbox(0f, 6.15f);
                AssertMiss();
                MoveHurtbox(0f, 6f);
            }
            else
            {
                MoveHurtbox(0f, -.15f);
                AssertMiss();
                MoveHurtbox(0f, -.05f);
            }

            void MoveHurtbox(float centerX, float nearEdgeY)
            {
                Bounds bounds = hurtbox.bounds;
                float edgeY = y > 0 ? bounds.min.y : bounds.max.y;
                player.transform.position += _boss.transform.position +
                    new Vector3(centerX - bounds.center.x, nearEdgeY - edgeY, 0f);
                Physics2D.SyncTransforms();
            }

            void AssertMiss()
            {
                Assert.That(_charge.IsInStoppingRange, Is.False);
                Call(_charge, "CheckChargeContacts", true);
                Assert.That(player.CurrentHealth, Is.EqualTo(hp));
            }
        }
        Assert.That(_charge.IsInStoppingRange, Is.True);
        Call(_charge, "FixedUpdate");
        Assert.That(phase.GetValue(_charge).ToString(), Is.EqualTo("Recovery"));
        Assert.That(player.CurrentHealth, Is.EqualTo(hp - 20));
        Call(_charge, "FixedUpdate");
        Assert.That(player.CurrentHealth, Is.EqualTo(hp - 20));
    }

    private static Collider2D PlayerHurtbox(GameObject instance) =>
        instance.GetComponentsInChildren<Collider2D>().First(c =>
            c.enabled && !c.isTrigger && c.gameObject.layer == LayerMask.NameToLayer("PlayerHurtbox"));

    private PlayerInfo PlayerAtBodyEdge(EnemyAbility ability, Vector2 direction)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab");
        var instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab, _scene);
        var player = instance.GetComponent<PlayerInfo>();
        Call(player, "Awake");
        instance.GetComponent<TargetableComponent>().SetHealth(player.CurrentHealth, player.MaxHealth);
        var hurtbox = PlayerHurtbox(instance);
        var body = (Collider2D)new SerializedObject(ability).FindProperty("_bodyCollider").objectReferenceValue;
        Physics2D.SyncTransforms();
        instance.transform.position += body.bounds.center - hurtbox.bounds.center + (Vector3)direction * 6f;
        Physics2D.SyncTransforms();
        instance.transform.position += (Vector3)direction * (.65f - body.Distance(hurtbox).distance);
        Physics2D.SyncTransforms();
        Assert.That(body.Distance(hurtbox).distance, Is.InRange(.45f, .79f));
        _boss.GetComponent<EnemyTargeting>().SetTarget(instance.transform);
        return player;
    }

    /// <summary>특정 페이즈에서 시작하는 테스트는 전환 무적을 건너뛰는 공격을 가정하지 않고 시작 체력을 직접 설정합니다.</summary>
    /// <param name="missingHealth">최대 체력에서 뺄 초기 결손 체력입니다.</param>
    private void SetInitialHealth(int missingHealth)
    {
        var health = _boss.GetComponent<EnemyHealth>();
        Call(health, "RestoreCheckpoint", health.MaxHealth, health.MaxHealth - missingHealth, true);
    }


    /// <summary>예고 뒤에는 조준을 고정하고 재돌진 예고 때만 현재 속도로 다시 조준하는지 확인합니다.</summary>
    [Test]
    public void PhaseThreeCharge_ReaimsOnlyOnNewWindup()
    {
        PrepareController(4000);
        var player = Player(Vector2.right * 16f).AddComponent<Rigidbody2D>();
        var direction = typeof(BossChargeAbility).GetField("_direction", Hidden);
        player.linearVelocity = Vector2.up * 14.5f;
        Call(_charge, "BeginWindup", .65f);
        player.linearVelocity = Vector2.down * 14.5f;
        Vector2 aim = new(16f, 9.425f);
        Assert.That(Vector2.Distance((Vector2)direction.GetValue(_charge), aim.normalized), Is.LessThan(.001f));

        Call(_charge, "BeginWindup", .5f);
        aim = new Vector2(16f, -7.25f);
        Assert.That(Vector2.Distance((Vector2)direction.GetValue(_charge), aim.normalized), Is.LessThan(.001f));

        // 빠른 보행도 전방 예측이 10유닛을 넘지 않습니다.
        player.linearVelocity = Vector2.up * 17f;
        Call(_charge, "BeginWindup", .65f);
        aim = new Vector2(16f, 10f);
        Assert.That(Vector2.Distance((Vector2)direction.GetValue(_charge), aim.normalized), Is.LessThan(.001f));
    }

    /// <summary>장거리에서 옆으로 계속 달리는 대상이 착지 원에 들어오도록 연장한 체공 시간을 반영합니다.</summary>
    /// <param name="damage">검증할 페이즈의 진입 피해입니다.</param>
    /// <param name="distance">각 페이즈에서 허용하는 최대 발 사이 거리입니다. 단위는 월드 유닛입니다.</param>
    /// <param name="landingTime">예고부터 착지까지 걸리는 시간입니다. 단위는 초입니다.</param>
    /// <param name="radius">해당 페이즈의 예고 원과 피해 판정이 공유하는 반경입니다. 단위는 월드 유닛입니다.</param>
    [TestCase(0, 18f, .91f, 6f)]
    [TestCase(2000, 22f, .94f, 6.5f)]
    [TestCase(4000, 26f, .97f, 7f)]
    public void Leap_LongRangeLateralMovementRemainsInsideLandingCircle(int damage, float distance,
        float landingTime, float radius)
    {
        PrepareController(damage);
        var player = Player(Vector2.right * distance);
        var velocity = Vector2.up * 14.5f;
        player.AddComponent<Rigidbody2D>().linearVelocity = velocity;
        var approach = _boss.GetComponent<BossApproachAbility>();
        var travel = (Vector2)typeof(BossApproachAbility).GetMethod("CalculateTravel", Hidden)
            .Invoke(approach, new object[] { player.GetComponent<TargetableComponent>() });
        Assert.That(travel.magnitude, Is.EqualTo(distance).Within(.001f));
        Vector2 predicted = (Vector2)player.transform.position + velocity * landingTime;
        Assert.That(Vector2.Distance(travel, predicted), Is.LessThanOrEqualTo(radius));
    }

    /// <summary>도약 중에도 같은 방향으로 걷는 것만으로 착지 원을 벗어나는 플레이어에게는 가시를 선택합니다.</summary>
    [Test]
    public void PhaseThreeLeap_ReplacesUnreachableLandingWithSpikes()
    {
        var controller = PrepareController(4000);
        // 발 사이는 약 25.61유닛이지만 계속 이동하면 0.97초 뒤에 최대 도달 거리 33유닛을 벗어납니다.
        var player = Player(new Vector2(20f, 16f)).AddComponent<Rigidbody2D>();
        player.linearVelocity = Vector2.up * 14.5f;
        // 프리뷰 씬의 네트워크 스폰 여부와 무관하게 착지점 계산 자체가 도약을 제외하는지 먼저 확인합니다.
        var approach = _boss.GetComponent<BossApproachAbility>();
        var travel = (Vector2)typeof(BossApproachAbility).GetMethod("CalculateTravel", Hidden)
            .Invoke(approach, new object[] { player.GetComponent<TargetableComponent>() });
        Assert.That(travel, Is.EqualTo(Vector2.zero));
        Assert.That(CallSelectAbility(controller), Is.SameAs(_stomp));
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("DoubleStomp"));
    }

    /// <summary>3페이즈 첫 타에서 후퇴하면 긴 직선 한 갈래를 예고하고 폭 안에 남은 플레이어만 한 번 타격합니다.</summary>
    /// <param name="lateralOffset">시전 후 정면 축에서 벗어날 거리입니다. 경계 양쪽에서 예고와 피해를 비교합니다.</param>
    /// <param name="health">공격이 끝났을 때 남아야 할 체력입니다.</param>
    [TestCase(1.99f, 50)]
    [TestCase(2.01f, 100)]
    public void PhaseThreeCombo_RetreatSlamLocksOneLaneAfterCleave(float lateralOffset, int health)
    {
        var controller = PrepareController(4000);
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var player = Player(Vector2.right * .5f);
        controller.ExecuteBehavior();
        attack.OnBossMeleeAttackFinished();
        player.transform.position = Vector2.right * 10f;
        player.AddComponent<Rigidbody2D>().linearVelocity = Vector2.right * 14.5f;
        Physics2D.SyncTransforms();
        controller.ExecuteBehavior();
        Assert.That(Read(attack, "MeleeSkill"), Is.EqualTo(BossSkill.RetreatSlam));
        Assert.That((float)Read(attack, "HitDelay"), Is.EqualTo(.5f).Within(.001f));
        Call(controller, "UpdateSwingVisual", .20f);
        var lane = _boss.transform.Find("Slam Fissure").GetComponent<SpriteRenderer>();
        Assert.That(lane.enabled, Is.True);
        Assert.That(lane.transform.position.x, Is.EqualTo(14f).Within(.001f));
        foreach (string side in new[] { "Left", "Right" })
            Assert.That(_boss.transform.Find("Slam Fissure " + side).GetComponent<SpriteRenderer>().enabled, Is.False);

        // 28유닛 전체에 경고가 먼저 나오고, 타격 뒤에만 일곱 뿌리가 균열 위로 솟습니다.
        Assert.That(_boss.transform.Find("Slam Root 0"), Is.Null);
        Call(controller, "UpdateSwingVisual", .48f);
        var roots = _boss.GetComponentsInChildren<SpriteRenderer>()
            .Where(r => r.enabled && r.sprite != null && r.sprite.name.StartsWith("Treant_RisingBriar")).ToArray();
        Assert.That(roots.Length, Is.EqualTo(7));
        foreach (var root in roots)
        {
            Assert.That(root.transform.position.x, Is.InRange(0f, 28f));
            Assert.That(root.transform.up, Is.EqualTo(Vector3.up));
            Assert.That(root.sortingLayerID, Is.EqualTo(lane.sortingLayerID));
            Assert.That(root.sortingOrder, Is.GreaterThan(lane.sortingOrder));
        }

        player.transform.position = new Vector2(17.25f, lateralOffset);
        Physics2D.SyncTransforms();
        attack.OnBossMeleeHit();
        attack.OnBossMeleeHit();
        Assert.That(player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(health));
        attack.OnBossMeleeAttackFinished();
        controller.ExecuteBehavior();
        Assert.That(controller.IsResting, Is.True);
        Assert.That(Read(attack, "SlamOverride"), Is.Null);
        Call(controller, "ResetMovementVisual");
        Assert.That(roots.All(r => !r.enabled), Is.True);
        Assert.That(lane.color, Is.EqualTo(Color.white));
    }

    /// <summary>일반 가시와 전용 가시가 이어질 때 지정된 차례에서만 이전 재사용 대기를 정리하는지 확인합니다.</summary>
    /// <param name="index">3페이즈의 일반 공격, 추적 가시, 대침식 직전 가시 순서입니다.</param>
    /// <param name="canAttack">앞선 가시가 아직 대기 중이어도 시전할 수 있는 차례이면 true입니다.</param>
    [TestCase(4, false)]
    [TestCase(5, true)]
    [TestCase(8, true)]
    public void PhaseThreeStomp_OnlyReleasesCooldownAtScheduledBarrage(int index, bool canAttack)
    {
        var controller = PrepareController(4000);
        var nextUse = typeof(EnemyAbility).GetField("_nextUseTime", Hidden);
        nextUse.SetValue(_stomp, double.PositiveInfinity);
        Set(controller, "_patternIndex", index);
        Call(controller, "EnterStep");
        Assert.That((double)nextUse.GetValue(_stomp), Is.EqualTo(canAttack ? 0d : double.PositiveInfinity));
    }

    /// <summary>4마리는 플레이어의 좌우에 두 줄로 나뉘고 취소한 포효의 측면 배치는 다음 소환으로 넘어가지 않습니다.</summary>
    [Test]
    public void PhaseThreeRoar_SplitsFlanksAndClearsCancelledPlacement()
    {
        var controller = PrepareController(4000);
        var player = Player(Vector2.right * 10f);
        var summon = _boss.GetComponent<EnemySummonAbility>();
        var generator = _boss.GetComponent<EnemySummonGenerator>();
        var slot = typeof(EnemySummonGenerator).GetMethod("GetFlankingSpawnPosition", Hidden);
        Call(summon, "Awake");
        Set(summon, "_summonPending", true);
        Call(controller, "PlaySelectedAbilityAnimation", summon);
        var spacing = typeof(EnemySummonAbility).GetField("_flankSpacing", Hidden);
        Assert.That(Read(summon, "HasPlannedSummons"), Is.True);
        Assert.That(spacing.GetValue(summon), Is.EqualTo(6.5f));
        // 실행기 없는 편집용 씬에서도 예고 기준점을 읽고, 취소 시 참조가 비워지는지 확인합니다.
        Call(summon, "PlanSummons", (object)null);
        var origin = typeof(EnemySummonAbility).GetField("_plannedFlankOrigin", Hidden);
        Assert.That(origin.GetValue(summon), Is.EqualTo(player.transform.position));
        for (int i = 0; i < 4; i++)
        {
            var point = (Vector3)slot.Invoke(generator, new object[] { player.transform, i, 6.5f });
            Assert.That(point.x, Is.EqualTo(i < 2 ? 13.25f : 6.75f).Within(.001f));
            Assert.That(point.y, Is.EqualTo(i % 2 == 0 ? 6.5f : -6.5f).Within(.001f));
        }
        // 소환 능력이 활성 상태여도 컨트롤러가 먼저 꺼지면 늦게 도착한 방출 이벤트를 무시해야 합니다.
        Call(controller, "OnDisable");
        Assert.That(Read(summon, "HasPlannedSummons"), Is.False);
        Assert.That(spacing.GetValue(summon), Is.EqualTo(0f));
        Assert.That(origin.GetValue(summon), Is.Null);
        Assert.That(typeof(EnemySummonAbility).GetField("_summonPending", Hidden).GetValue(summon), Is.False);
    }

    /// <summary>필드 연결이 없는 보스방에서 최초 소환과 안전장치 복원 후의 소환이 같은 전투에 속하고 퇴장 시 해제되는지 확인합니다.</summary>
    [Test]
    public void BossRoom_BindsSummonRequestsForOriginalAndRestoredBossUntilRelease()
    {
        var room = new GameObject("Boss Encounter");
        SceneManager.MoveGameObjectToScene(room, _scene);
        var executor = room.AddComponent<EnemySpawnExecutor>();
        var source = room.AddComponent<FinalBattleBossSource>();
        Set(source, "executor", executor);
        var match = new MatchId("boss-room");
        using var clock = new MatchClock(match, new UnityTimestampSource());
        using var gameplay = new System.Threading.CancellationTokenSource();
        Call(source, "BindBattle", clock, gameplay.Token);
        try
        {
            Assert.That(Read(executor, "SummonRequests"), Is.SameAs(source));
            var contract = typeof(EnemySpawnExecutor).GetProperty("SummonRequests", Hidden).PropertyType;
            var begin = contract.GetMethod("BeginSummon");
            EncounterExecutionContext Request(EncounterExecutionContext parent) =>
                (EncounterExecutionContext)begin.Invoke(source, new object[] { parent, "Treant", 2 });

            var original = new EncounterExecutionContext(match, 1, 0, EncounterRequestSource.StageProgression,
                requestGuid: System.Guid.NewGuid(), spawnCancellation: gameplay.Token);
            var first = Request(original);
            Assert.That(first.MatchId, Is.EqualTo(match));
            Assert.That(first.Source, Is.EqualTo(EncounterRequestSource.EnemySkill));
            Assert.That(first.RequestId, Is.GreaterThan(original.RequestId));
            Assert.That(first.CauseEventId, Is.EqualTo(original.RequestGuid));
            Assert.That(first.SpawnCancellation, Is.EqualTo(gameplay.Token));

            // 안전장치 복원 시 실행기가 다시 만드는 부모에는 원래 생성 요청 번호와 GUID가 없습니다.
            var restored = new EncounterExecutionContext(match, 0, 0, EncounterRequestSource.Unspecified,
                spawnCancellation: gameplay.Token);
            var next = Request(restored);
            Assert.That(next.RequestId, Is.GreaterThan(first.RequestId));
            Assert.That(next.RequestGuid, Is.Not.EqualTo(first.RequestGuid));
            Assert.That(Request(new EncounterExecutionContext(new MatchId("other"), 1, 0,
                EncounterRequestSource.StageProgression)), Is.Null);
            gameplay.Cancel();
            Assert.That(Request(restored), Is.Null);
        }
        finally
        {
            source.ReleaseFinalBoss();
        }
        Assert.That(Read(executor, "SummonRequests"), Is.Null);
    }

    /// <summary>두 입장 지점이 카메라 경계보다 남쪽에 있어도 실제 바닥을 덮는 대침식에서 안전지대로 남지 않는지 검사합니다.</summary>
    [Test]
    public void RootInvasion_CoversBothArrivalPointsOnTheBossRoomFloor()
    {
        const string path = "Assets/Scenes/Gameplay/BossRoom/Stage_1_BossRoom.unity";
        var scene = SceneManager.GetSceneByPath(path);
        bool openedHere = !scene.isLoaded;
        if (openedHere) scene = EditorSceneManager.OpenScene(path, OpenSceneMode.Additive);
        try
        {
            var layout = scene.GetRootGameObjects().Select(root =>
                root.GetComponent<TeamHJD.Game.Bootstrap.SceneComposition.FinalBattleSceneLayout>()).Single(item => item != null);
            var type = typeof(BossStompAbility).GetField("_invasion", Hidden).FieldType;
            var cast = type.GetMethod("Create", BindingFlags.Static | BindingFlags.NonPublic)
                .Invoke(null, new object[] { scene, Vector2.zero, 10d });
            var size = (Vector2)Read(cast, "Size");
            Assert.That(Vector2.Distance(size, Vector2.one * 51f), Is.LessThan(.001f));
            Assert.That(layout.playerStarts.Length, Is.EqualTo(2));
            var hits = type.GetMethod("Hits", Hidden);
            foreach (var point in layout.playerStarts)
                Assert.That(Enumerable.Range(0, 3).Any(wave =>
                    (bool)hits.Invoke(cast, new object[] { wave, (Vector2)point.position })), Is.True);
        }
        finally
        {
            if (openedHere) EditorSceneManager.CloseScene(scene, true);
        }
    }

    /// <summary>네트워크 연결 없이 화면에 전달되는 서버의 각성 시작 정보를 구성합니다.</summary>
    /// <param name="phase">서버가 진입한 페이즈입니다.</param>
    /// <param name="facing">전환 직전 몸이 향한 방향입니다.</param>
    /// <param name="startedAt">서버 필드 시각 기준 시작 초입니다.</param>
    /// <returns>실제 화면 갱신에 전달할 각성 상태입니다.</returns>
    private object AwakeningEntry(int phase, Vector2 facing, double startedAt)
    {
        var entry = Read(_view, "CurrentPhaseEntry");
        var type = entry.GetType();
        type.GetField("Phase").SetValue(entry, phase);
        type.GetField("InitialFacing").SetValue(entry, facing);
        type.GetField("StartedAt").SetValue(entry, startedAt);
        type.GetField("IsAwakening").SetValue(entry, true);
        return entry;
    }

    private Stage1BossController PrepareController(int damage)
    {
        _boss.GetComponent<Animator>().Rebind();
        Call(_boss.GetComponent<EnemyAnimation>(), "Awake");
        Call(_boss.GetComponent<EnemyMovement>(), "Awake");
        var controller = _boss.GetComponent<Stage1BossController>();
        SetInitialHealth(damage);
        Call(controller, "BeginCycle");
        if (controller.Phase > 1) Call(controller, "BeginCycle");
        return controller;
    }

    private static EnemyAbility CallSelectAbility(Stage1BossController controller) =>
        (EnemyAbility)typeof(Stage1BossController).GetMethod("SelectAbility", Hidden).Invoke(controller, null);

    private GameObject Player(Vector2 point)
    {
        var player = new GameObject("Player");
        SceneManager.MoveGameObjectToScene(player, _scene);
        player.transform.position = point;
        player.layer = LayerMask.NameToLayer("PlayerHurtbox");
        player.AddComponent<CircleCollider2D>().radius = .25f;
        player.AddComponent<CircleCollider2D>().isTrigger = true;
        var feet = new GameObject("Feet") { layer = LayerMask.NameToLayer("PlayerFeetBox") };
        feet.transform.SetParent(player.transform, false);
        feet.AddComponent<CircleCollider2D>().radius = .25f;
        player.AddComponent<EnemyAbilityDamageReceiver>();
        var target = player.AddComponent<TargetableComponent>();
        target.SetTargetType(TargetType.Player);
        target.SetHealth(100, 100);
        _boss.GetComponent<EnemyTargeting>().SetTarget(player.transform);
        Physics2D.SyncTransforms();
        return player;
    }

    private LineRenderer[] VisibleCircles() =>
        _view.GetComponentsInChildren<LineRenderer>().Where(c => c.enabled && c.loop).ToArray();

    private SpriteRenderer[] VisibleFissures() =>
        _view.GetComponentsInChildren<SpriteRenderer>().Where(r => r.enabled && r.name == "Root Fissure").ToArray();

    private static object Read(object instance, string name) =>
        instance.GetType().GetProperty(name, Hidden).GetValue(instance);

    private static void Set(object instance, string name, object value) =>
        instance.GetType().GetField(name, Hidden).SetValue(instance, value);

    private static void Call(object instance, string name, params object[] args) =>
        instance.GetType().GetMethod(name, Hidden).Invoke(instance, args);
}
