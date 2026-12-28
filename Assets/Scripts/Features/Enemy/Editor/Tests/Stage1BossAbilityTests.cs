using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Infrastructure;
using TeamHJD.Game.Presentation.Scene;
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
                     _charge, _stomp, _boss.GetComponent<BossCloseRangeAbility>(), _boss.GetComponent<Stage1BossController>() })
            Call(component, "Awake");
    }

    [TearDown]
    public void TearDown() => EditorSceneManager.ClosePreviewScene(_scene);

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

    [TestCase(0, 1, 4.5f, 23f, 18f, 40)]
    [TestCase(2000, 2, 5.5f, 25f, 20f, 45)]
    [TestCase(4000, 3, 6.5f, 28f, 22f, 50)]
    public void PhaseScalesMovementChargeAndMeleeOnce(int damage, int phase, float speed,
        float chargeSpeed, float distance, int meleeDamage)
    {
        var controller = _boss.GetComponent<Stage1BossController>();
        _boss.GetComponent<EnemyHealth>().TakeDamage(damage);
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

    [Test]
    public void LastTreantDeath_CancelsSwingImmediatelyThenAllowsPhaseChangeAfterRest()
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
        controller.ExecuteBehavior();
        Assert.That(controller.Phase, Is.EqualTo(2));
        Assert.That(rule.IsExposed, Is.True);
        Set(controller, "_waitEndsAt", -1d);
        controller.ExecuteBehavior();
        Assert.That(CallSelectAbility(controller), Is.SameAs(_boss.GetComponent<EnemySummonAbility>()));
        Assert.That(controller.Phase, Is.EqualTo(3));
        Assert.That(rule.IsExposed, Is.False);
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

    [TestCase(2, 18, 1, 3)]
    [TestCase(3, 28, 7, 9)]
    public void Roar_ScattersSporesOnceThenPausesBetweenGroups(int phase, int burst, int minPeak, int maxPeak)
    {
        var controller = _boss.GetComponent<Stage1BossController>();
        var entry = Read(_view, "CurrentPhaseEntry");
        entry.GetType().GetField("Phase").SetValue(entry, phase);
        entry.GetType().GetField("StartedAt").SetValue(entry, 4d);
        int SporeCount() => _boss.GetComponentsInChildren<SpriteRenderer>()
            .Count(r => r.enabled && r.name == "Treant Spore");

        Call(controller, "UpdatePhaseVisual", entry, 4.25d);
        Assert.That(SporeCount(), Is.EqualTo(burst));
        Assert.That(_boss.transform.Find("Movement Debris"), Is.Null);
        Call(controller, "UpdatePhaseVisual", entry, 4.55d);
        Assert.That(VisibleCircles().Length, Is.EqualTo(phase == 3 ? 1 : 0));
        var debris = _boss.transform.Find("Movement Debris").GetComponent<ParticleSystem>();
        int count = debris.particleCount;
        Assert.That(count, Is.GreaterThan(0));
        Call(controller, "UpdatePhaseVisual", entry, 4.6d);
        Assert.That(debris.particleCount, Is.EqualTo(count));
        var spores = _boss.GetComponentsInChildren<SpriteRenderer>().Where(r => r.name == "Treant Spore").ToArray();
        int peak = 0, groups = 0;
        bool wasActive = false;
        for (int step = 0; step <= 240; step++)
        {
            double now = 5.25d + step * .025d;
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
        Assert.That(_boss.transform.position, Is.EqualTo(Vector3.zero));
        Call(controller, "HideStatusVisuals");
        Assert.That(SporeCount(), Is.Zero);
    }

    [TestCase(0, -1, "Down", 3f)]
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
        Call(controller, "UpdateExhaustion", motion, 10.46d, facing);
        Assert.That(body.sprite.name, Is.EqualTo($"Stage1Boss_Exhaustion_{direction}_05"));
        Call(controller, "UpdateExhaustion", motion, 11.04d, -facing);
        Assert.That(body.sprite.name, Is.EqualTo($"Stage1Boss_Exhaustion_{direction}_12"));
        Call(controller, "UpdateExhaustion", motion, 12.04d, -facing);
        Assert.That(body.sprite.name, Is.EqualTo($"Stage1Boss_Exhaustion_{direction}_{(duration == 3f ? 24 : 12)}"));
        Call(controller, "UpdateExhaustion", motion, 10d + duration - .96d, facing);
        Assert.That(body.sprite.name, Is.EqualTo($"Stage1Boss_Exhaustion_{direction}_24"));
        Call(controller, "UpdateExhaustion", motion, 10d + duration - .04d, facing);
        Assert.That(body.sprite.name, Is.EqualTo($"Stage1Boss_Exhaustion_{direction}_35"));
        Call(controller, "UpdateExhaustion", motion, 10d + duration, facing);
        Assert.That(body.sprite, Is.SameAs(original));
    }

    [TestCase("Windup")]
    [TestCase("Charging")]
    [TestCase("Recovery")]
    public void LastTreantDeath_StopsChargeAndSkipsFollowup(string state)
    {
        var controller = PrepareController(4000);
        Call(controller, "OnEnable");
        Player(Vector2.right * 10f);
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
            Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("TripleAttack"));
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
        NotifyTreant(RegisterTreant(1));
        Assert.That(roar.IsExecuting, Is.False);
        Assert.That(typeof(EnemySummonAbility).GetField("_summonPending", Hidden).GetValue(roar), Is.False);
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
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("Attack"));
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
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("Roar"));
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
        // 다음 사이클 첫 돌진은 이미 플레이어와 붙어 있을 때만 건너뛴다.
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
        int barrages = 0;
        for (int index = 0; index < 16 && Read(controller, "CurrentStep").ToString() != "Rest"; index++)
        {
            if (Read(controller, "CurrentStep").ToString() == "StompBarrage")
            {
                barrages++;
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
        for (int i = 0; i < 3; i++) Call(controller, "AdvanceStep");
        Assert.That(Read(_stomp, "TrackPlayer"), Is.True);
        Set(_stomp, "_isExecuting", true);
        Call(_stomp, "BeginWarning");
        return (double)Read(_view, "GroundWarningStartedAt");
    }

    [Test]
    public void Tracking_LocksThePlayerAndOverlapsFivePredictionsThenOneT()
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
        for (int wave = 1; wave <= 5; wave++)
        {
            // 한 번 고른 플레이어가 탐색 반경을 벗어나도 가까운 다른 플레이어로 바뀌지 않는다.
            var feet = new Vector2(8f * wave, 6f);
            player.transform.position = feet;
            if (wave == 5) body.linearVelocity = Vector2.down * 17f;
            Physics2D.SyncTransforms();
            double warningAt = wave * .351d;
            Tick(warningAt);
            var previous = new Vector2(feet.x - 8f, 12.25f);
            Assert.That(Warned(previous), Is.True);
            Assert.That(VisibleFissures().Length, Is.EqualTo(wave == 5 ? 5 : 2));
            if (wave < 5) Assert.That(Warned(feet + Vector2.up * 6.25f), Is.True);
            else
            {
                Assert.That(Warned(feet), Is.True);
                for (int i = -1; i <= 1; i++)
                    Assert.That(Warned(feet + new Vector2(i * 6.25f, -6.25f)), Is.True);
            }
            var victim = Player(previous).GetComponent<EnemyAbilityDamageReceiver>();
            Tick(warningAt + .098d);
            Assert.That(victim.CurrentHealth, Is.EqualTo(100));
            Tick(warningAt + .10d);
            Tick(warningAt + .10d);
            Assert.That(victim.CurrentHealth, Is.EqualTo(30));
            Assert.That(Warned(previous), Is.False);
            Assert.That(VisibleFissures().Length, Is.EqualTo(wave == 5 ? 4 : 1));
        }
        Tick(5 * .351d + .451d);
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

    [TestCase(0, 1, 0f, .5f)]
    [TestCase(2000, 2, 0f, .45f)]
    [TestCase(2000, 1, 6.25f, .4f)]
    public void Stomp_WarnsAtFeetAndAheadThenBlocksPredictedRoute(int damage, int remaining, float lead, float duration)
    {
        var controller = PrepareController(damage);
        for (int step = 0; step < 3; step++) Call(controller, "AdvanceStep");
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo(damage == 0 ? "Stomp" : "DoubleStomp"));
        var player = Player(Vector2.right * 8f);
        player.AddComponent<Rigidbody2D>().linearVelocity = Vector2.up * 17f;
        Set(_stomp, "_remainingWaves", remaining);
        Set(_stomp, "_isExecuting", true);
        Call(_stomp, "BeginWarning");
        var expected = (Vector2)player.transform.position + Vector2.up * lead;
        Assert.That(VisibleCircles(), Is.Empty);
        Assert.That(_boss.transform.Find("StompWarning/Fill").GetComponent<MeshRenderer>().enabled, Is.False);
        Assert.That(_boss.transform.Find("Rupture Countdown"), Is.Null);
        var cracks = VisibleFissures();
        var offsets = lead == 0f ? new[] { Vector2.zero, Vector2.up * 6.25f }
            : new[] { Vector2.zero, Vector2.left * 6.25f, Vector2.right * 6.25f };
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
        Assert.That(player.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(100));
        foreach (var victim in victims)
            Assert.That(victim.GetComponent<EnemyAbilityDamageReceiver>().CurrentHealth, Is.EqualTo(30));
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
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("DoubleAttack"));
        Player(Vector2.right * 10f);
        animator.Play("Base Layer." + state, 0, .99f);
        animator.Update(0f);
        Assert.That(animator.GetCurrentAnimatorStateInfo(0).IsName("Base Layer." + state), Is.True);
        Assert.That(CallSelectAbility(controller), Is.Null);
        animator.Play("Base Layer.Idle", 0, 0f);
        animator.Update(0f);
        Assert.That(CallSelectAbility(controller), Is.SameAs(_boss.GetComponent<BossCloseRangeAbility>()));
    }

    [TestCase(0, true)]
    [TestCase(0, false)]
    [TestCase(4000, true)]
    [TestCase(4000, false)]
    public void MeleeCombo_LeavingRangeCancelsRemainingHits(int damage, bool duringSwing)
    {
        var controller = PrepareController(damage);
        Call(controller, "AdvanceStep");
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        var player = Player(Vector2.zero);
        controller.ExecuteBehavior();
        Assert.That(attack.IsExecuting, Is.True);

        if (!duringSwing) attack.OnBossMeleeAttackFinished();
        player.transform.position = Vector2.right * 10f;
        Physics2D.SyncTransforms();
        controller.ExecuteBehavior();
        if (duringSwing)
        {
            Assert.That(attack.IsExecuting, Is.True);
            player.transform.position = Vector2.zero;
            Physics2D.SyncTransforms();
            attack.OnBossMeleeAttackFinished();
            controller.ExecuteBehavior();
        }

        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("Recovery"));
        Assert.That(attack.IsExecuting, Is.False);
    }

    [Test]
    public void MeleeCombo_InRangeWaitsForCooldownThenSwingsAgain()
    {
        var controller = PrepareController(0);
        Call(controller, "AdvanceStep");
        var attack = _boss.GetComponent<BossCloseRangeAbility>();
        Player(Vector2.zero);
        controller.ExecuteBehavior();
        Assert.That(attack.IsExecuting, Is.True);
        attack.OnBossMeleeAttackFinished();
        controller.ExecuteBehavior();
        Assert.That(attack.IsExecuting, Is.False);
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("DoubleAttack"));
        Call(attack, "ResetCooldown");
        controller.ExecuteBehavior();
        Assert.That(attack.IsExecuting, Is.True);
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

    [Test]
    public void Charge_WaitsWithoutRefreshingPathThenMeleeCanApproach()
    {
        var controller = PrepareController(0);
        Player(Vector2.right * 8f);
        // 미리보기 씬에서는 Agent가 보행면에 붙지 않아 추적 경로 갱신 여부로 구분한다.
        var refreshTime = typeof(MovingEnemyController).GetField("_nextPathRefreshTime", Hidden);
        refreshTime.SetValue(controller, -1d);
        Assert.That(_charge.CheckCondition(), Is.False);
        controller.ExecuteBehavior();
        Assert.That(refreshTime.GetValue(controller), Is.EqualTo(-1d));
        Assert.That(Read(controller, "CurrentStep").ToString(), Is.EqualTo("Charge"));
        Call(controller, "AdvanceStep");
        controller.ExecuteBehavior();
        Assert.That((double)refreshTime.GetValue(controller), Is.GreaterThan(-1d));
    }

    [Test]
    public void Charge_CooldownKeepsMovementLockedThenWindupHoldsBodyStill()
    {
        var controller = PrepareController(0);
        Player(Vector2.right * 8f);
        var body = _boss.GetComponent<Rigidbody2D>();
        var spawned = typeof(Unity.Netcode.NetworkBehaviour).GetProperty("IsSpawned");
        spawned.SetValue(_view, true);
        try
        {
            Assert.That(_charge.CheckCondition(), Is.True);
            typeof(EnemyAbility).GetField("_nextUseTime", Hidden).SetValue(_charge, double.PositiveInfinity);
            _boss.GetComponent<EnemyAnimation>().PlayMovementAnimation(4f, 4f);
            controller.ExecuteBehavior();
            Assert.That(_boss.GetComponent<Animator>().GetBool("IsMoving"), Is.False);
            Assert.That(_charge.IsExecuting, Is.False);
            Assert.That(body.bodyType, Is.EqualTo(RigidbodyType2D.Kinematic));

            Call(_charge, "ResetCooldown");
            body.linearVelocity = Vector2.right * 5f;
            controller.ExecuteBehavior();
            Assert.That(_charge.IsExecuting, Is.True);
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

    [TestCase(0, -1, "Down")]
    [TestCase(-1, 0, "Left")]
    [TestCase(1, 0, "Right")]
    [TestCase(0, 1, "Up")]
    public void ChargeMotion_UsesDedicatedFramesAndRestoresAnimator(int x, int y, string direction)
    {
        var controller = PrepareController(0);
        var renderer = _boss.GetComponent<SpriteRenderer>();
        var original = renderer.sprite;
        var motion = Read(_view, "CurrentCharge");
        var type = motion.GetType();
        var phase = type.GetField("State");
        type.GetField("Travel").SetValue(motion, new Vector2(x, y) * 18f);
        type.GetField("Duration").SetValue(motion, .6f);
        var warning = (LineRenderer)typeof(BossSkillNetworkView).GetField("chargeWarning", Hidden).GetValue(_view);
        var seen = new System.Collections.Generic.HashSet<Sprite>();
        void Sample(string state, string pose, double time)
        {
            phase.SetValue(motion, System.Enum.Parse(phase.FieldType, state));
            Call(_view, "DrawChargeWarning", motion);
            Call(controller, "UpdateChargeVisual", motion, time);
            Assert.That(warning.enabled, Is.EqualTo(state == "Windup"));
            if (warning.enabled)
            {
                float expectedWidth = y > 0 ? 4.4f : y < 0 ? 3.1f : 9.55f;
                Assert.That(warning.startWidth, Is.EqualTo(expectedWidth).Within(.01f));
            }
            Assert.That(warning.transform.Find("Charge Direction").GetComponent<SpriteRenderer>().enabled,
                Is.EqualTo(warning.enabled));
            Assert.That(renderer.sprite.name, Does.StartWith("Stage1Boss_" + direction + pose + "_"));
            Assert.That(renderer.sprite.pivot.y, Is.EqualTo(48.64f).Within(.01f));
            Assert.That(seen.Add(renderer.sprite), Is.True);
        }
        foreach (double t in new[] { 0d, .2d, .5d }) Sample("Windup", "Windup", t);
        for (int i = 0; i < 6; i++) Sample("Charging", "Rush", (i + .1d) / 18d);
        foreach (double t in new[] { 0d, .2d, .5d }) Sample("Recovery", "Brake", t);
        Call(controller, "ResetMovementVisual");
        Assert.That(renderer.sprite, Is.SameAs(original));
        Assert.That(_boss.transform.position, Is.EqualTo(Vector3.zero));
    }

    [Test]
    public void StompMotion_HoldsLiftAndLandsOncePerGroundWave()
    {
        var controller = PrepareController(0);
        var renderer = _boss.GetComponent<SpriteRenderer>();
        void Sample(double now, double impact, bool warning, int frame)
        {
            Call(controller, "UpdateStompVisual", Vector2.right, now, impact, warning);
            Assert.That(renderer.sprite.name, Is.EqualTo("Mushroom_Treant_Attack_1_" + (12 + frame)));
        }
        Sample(.05d, double.NegativeInfinity, true, 1);
        Sample(.95d, double.NegativeInfinity, true, 2);
        Sample(1d, 1d, true, 3);
        var particles = _boss.transform.Find("Movement Debris").GetComponent<ParticleSystem>();
        Sample(1.1d, 1d, true, 4);
        Sample(1.17d, 1d, true, 5);
        Assert.That(particles.particleCount, Is.EqualTo(10));
        Sample(1.45d, 1d, true, 2);
        Sample(1.5d, 1.5d, false, 3);
        Assert.That(particles.particleCount, Is.EqualTo(20));
        Sample(1.8d, 1.5d, false, 0);
        Assert.That(_boss.transform.position, Is.EqualTo(Vector3.zero));
    }

    [Test]
    public void SwingMotion_ChangesLeanAndEmitsOnlyAtHit()
    {
        var controller = PrepareController(0);
        Call(_boss.GetComponent<EnemyHitDeathVisual>(), "Awake");
        var properties = new MaterialPropertyBlock();
        float Sample(float time)
        {
            Call(controller, "UpdateSwingVisual", time, Vector2.right);
            _boss.GetComponent<SpriteRenderer>().GetPropertyBlock(properties);
            return properties.GetFloat("_HitLean");
        }
        Assert.That(Sample(1f / 7f), Is.LessThan(0f));
        Assert.That(_boss.transform.Find("Movement Debris"), Is.Null);
        Assert.That(Sample(2f / 7f), Is.GreaterThan(0f));
        Assert.That(Sample(1f), Is.Zero.Within(.001f));
        Assert.That(_boss.transform.Find("Movement Debris").GetComponent<ParticleSystem>().particleCount, Is.EqualTo(4));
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
        Assert.That(_charge.IsInStoppingRange, Is.EqualTo(y == 0));
        int hp = player.CurrentHealth;
        Set(_charge, "_isExecuting", true);
        Set(_charge, "_direction", direction);
        Set(_charge, "_origin", -direction * 4f);
        var phase = typeof(BossChargeAbility).GetField("_state", Hidden);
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

    private Stage1BossController PrepareController(int damage)
    {
        _boss.GetComponent<Animator>().Rebind();
        Call(_boss.GetComponent<EnemyAnimation>(), "Awake");
        Call(_boss.GetComponent<EnemyMovement>(), "Awake");
        var controller = _boss.GetComponent<Stage1BossController>();
        _boss.GetComponent<EnemyHealth>().TakeDamage(damage);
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
