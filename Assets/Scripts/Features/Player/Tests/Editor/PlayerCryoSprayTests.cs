using System;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

public sealed class PlayerCryoSprayTests
{
    private Scene _scene;
    private PlayerCryoSpray _spray;
    private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Instance;

    [SetUp]
    public void SetUp()
    {
        _scene = EditorSceneManager.NewPreviewScene();
        _spray = Create("Spray owner", Vector2.zero).AddComponent<PlayerCryoSpray>();
        typeof(PlayerCryoSpray).GetField("_vfxPrefab", Private).SetValue(_spray,
            AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/CryoSprayVfx.prefab"));
        Call("Awake");
    }

    [TearDown]
    public void TearDown()
    {
        foreach (var root in _scene.GetRootGameObjects()) if (root != null) Object.DestroyImmediate(root);
        EditorSceneManager.ClosePreviewScene(_scene);
    }

    [TestCase(0f)] [TestCase(45f)] [TestCase(90f)] [TestCase(180f)] [TestCase(-90f)]
    public void TaperedAreaDamagesOnlyBodiesInsideItsRange(float angle)
    {
        Quaternion rotation = Quaternion.Euler(0, 0, angle);
        Vector2 direction = rotation * Vector2.right;
        var inside = Enemy(rotation * new Vector2(2, .35f));
        var outerEdge = Enemy(rotation * new Vector2(6.25f, -1.5f), .04f);
        var beyondEdge = Enemy(rotation * new Vector2(6.25f, -1.73f), .04f);
        var outside = Enemy(rotation * new Vector2(2, 1.6f));
        var distant = Enemy(direction * (_spray.Range + 1f));
        var behind = Enemy(-direction);
        // One health owns two hitboxes; both are queried but damage is applied once.
        inside.gameObject.AddComponent<CircleCollider2D>().radius = .1f;
        Assert.That(_spray.ApplyDamage(Vector2.zero, direction, 3), Is.True);
        Assert.That(inside.CurrentHealth, Is.EqualTo(inside.MaxHealth - 3));
        Assert.That(outerEdge.CurrentHealth, Is.EqualTo(outerEdge.MaxHealth - 3));
        foreach (var untouched in new[] { outside, distant, behind, beyondEdge })
            Assert.That(untouched.CurrentHealth, Is.EqualTo(untouched.MaxHealth));
    }

    [Test]
    public void LongerSprayHitsBeyondTheOldRangeAndBothAuthoredHandsUseTheSameArea()
    {
        Assert.That(_spray.Range, Is.EqualTo(6.5f));
        var distant = Enemy(new Vector2(5.7f, .15f));
        Assert.That(_spray.ApplyDamage(Vector2.zero, Vector2.right, 1), Is.True);
        Assert.That(distant.CurrentHealth, Is.EqualTo(distant.MaxHealth - 1));
        var player = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab");
        var sprays = player.GetComponentsInChildren<PlayerCryoSpray>(true);
        Assert.That(sprays.Length, Is.EqualTo(2));
        foreach (var spray in sprays)
        {
            Assert.That(spray.Range, Is.EqualTo(6.5f));
            Assert.That(spray.Contains(new Vector2(6.25f, 1.5f), Vector2.zero, Vector2.right), Is.True);
            Assert.That(spray.Contains(new Vector2(6.25f, 1.73f), Vector2.zero, Vector2.right), Is.False);
        }
    }

    [Test]
    public void CryoTraitExtendsDamageAndParticleTravelToTheSameRange()
    {
        var target = Enemy(new Vector2(7.2f, 0));
        Assert.That(_spray.ApplyDamage(Vector2.zero, Vector2.right, 1), Is.True);
        Assert.That(target.CurrentHealth, Is.EqualTo(target.MaxHealth));

        _spray.BindPresentationRandom(new PresentationRandom());
        _spray.Show(Vector3.zero, Vector2.right);
        var particles = (ParticleSystem[])typeof(PlayerCryoSpray).GetField("_particles", Private).GetValue(_spray);
        var baseLifetime = particles[0].main.startLifetime;
        var research = _spray.gameObject.AddComponent<PlayerSkillResearch>();
        var ranks = (int[])typeof(PlayerSkillResearch).GetField("_passiveLevels", Private).GetValue(research);
        ranks[(int)PlayerPassiveSkill.CryoTrait] = 1;

        Assert.That(_spray.Range, Is.EqualTo(7.8f).Within(.001f));
        Assert.That(_spray.Contains(new Vector2(6.25f, 1.5f), Vector2.zero, Vector2.right), Is.True);
        Assert.That(_spray.Contains(new Vector2(7.5f, 1.65f), Vector2.zero, Vector2.right), Is.False);
        Assert.That(_spray.Contains(new Vector2(7.9f, 0), Vector2.zero, Vector2.right), Is.False);
        _spray.Show(Vector3.zero, Vector2.right);
        _spray.Show(Vector3.zero, Vector2.right);
        var extendedLifetime = particles[0].main.startLifetime;
        Assert.That(extendedLifetime.constantMin, Is.EqualTo(baseLifetime.constantMin * 1.2f).Within(.001f));
        Assert.That(extendedLifetime.constantMax, Is.EqualTo(baseLifetime.constantMax * 1.2f).Within(.001f));
        Assert.That(_spray.ApplyDamage(Vector2.zero, Vector2.right, 1), Is.True);
        Assert.That(target.CurrentHealth, Is.EqualTo(target.MaxHealth - 1));

        target.transform.position = new Vector3(7f, 2f);
        ranks[(int)PlayerPassiveSkill.CryoTrait] = 5;
        _spray.Show(Vector3.zero, Vector2.right);
        Assert.That(_spray.Range, Is.EqualTo(7.8f).Within(.001f));
        Assert.That(_spray.SlowDuration, Is.EqualTo(1.5f).Within(.001f));
        Assert.That(particles[0].main.startLifetime.constantMax, Is.EqualTo(baseLifetime.constantMax * 1.2f).Within(.001f));
        Assert.That(_spray.ApplyDamage(Vector2.zero, Vector2.right, 1), Is.True);
        Assert.That(target.CurrentHealth, Is.EqualTo(target.MaxHealth - 2));
    }

    [Test]
    public void ContinuousCryoFreezesAndFrozenDeathHitsNearbyEnemyOnce()
    {
        var clock = new Clock();
        FieldSimulationActor.Attach(_spray.gameObject, clock);
        var research = _spray.gameObject.AddComponent<PlayerSkillResearch>();
        var ranks = (int[])typeof(PlayerSkillResearch).GetField("_passiveLevels", Private).GetValue(research);
        ranks[(int)PlayerPassiveSkill.CryoTrait] = 5;
        var target = Enemy(new Vector2(3, 0));
        typeof(EnemyHealth).GetField("maxHealth", Private).SetValue(target, 100);
        target.Initialize();
        FieldSimulationActor.Attach(target.gameObject, clock);
        var probe = target.gameObject.AddComponent<SlowProbe>();
        for (int i = 0; i <= 20; i++)
        {
            clock.Now = i * .1;
            Assert.That(_spray.ApplyDamage(Vector2.zero, Vector2.right, 1), Is.True);
            if (i < 20) Assert.That(probe.Multiplier, Is.EqualTo(.8f));
        }
        Assert.That(probe.Multiplier, Is.LessThan(.001f));
        Assert.That(probe.Duration, Is.EqualTo(1f));
        var adjacent = Enemy(new Vector2(3, 2));
        typeof(EnemyHealth).GetField("maxHealth", Private).SetValue(adjacent, 100);
        adjacent.Initialize();
        FieldSimulationActor.Attach(adjacent.gameObject, clock);
        adjacent.gameObject.AddComponent<SlowProbe>();
        Physics2D.SyncTransforms();
        Assert.That(target.TryTakeDamage(target.MaxHealth, AttackSourceType.Player), Is.True);
        Call("TickColdEffects");
        Call("TickColdEffects");
        Assert.That(adjacent.CurrentHealth, Is.EqualTo(adjacent.MaxHealth - 40));
    }

    [Test]
    public void IceFieldSlowsLateEntrantsAndExpiresWithoutDoingDamage()
    {
        var clock = new Clock();
        FieldSimulationActor.Attach(_spray.gameObject, clock);
        var research = _spray.gameObject.AddComponent<PlayerSkillResearch>();
        var ranks = (int[])typeof(PlayerSkillResearch).GetField("_passiveLevels", Private).GetValue(research);
        ranks[(int)PlayerPassiveSkill.CryoTrait] = 3;
        Assert.That(_spray.ApplyDamage(Vector2.zero, Vector2.right, 1), Is.True);
        var target = Enemy(new Vector2(3, 0));
        FieldSimulationActor.Attach(target.gameObject, clock);
        var probe = target.gameObject.AddComponent<SlowProbe>();
        Physics2D.SyncTransforms();
        clock.Now = 2.5;
        Call("TickColdEffects");
        Assert.That(probe.Calls, Is.EqualTo(1));
        clock.Now = 3.1;
        Call("TickColdEffects");
        Assert.That(probe.Calls, Is.EqualTo(1));
        // 지대가 모두 만료된 뒤에도 다시 분사하면 새 위치의 지대가 작동해야 합니다.
        Assert.That(_spray.ApplyDamage(Vector2.zero, Vector2.up, 1), Is.True);
        target.transform.position = new Vector2(0, 3);
        Physics2D.SyncTransforms();
        clock.Now = 3.4;
        Call("TickColdEffects");
        Assert.That(probe.Calls, Is.EqualTo(2));
        Assert.That(target.CurrentHealth, Is.EqualTo(target.MaxHealth));
    }

    [Test]
    public void CryoSlowTakesPriorityOverHitFlashAndFadesToOriginalColor()
    {
        var clock = new Clock(); FieldSimulationActor.Attach(_spray.gameObject, clock);
        var target = Enemy(Vector2.right * 2); FieldSimulationActor.Attach(target.gameObject, clock);
        target.gameObject.AddComponent<Rigidbody2D>().gravityScale = 0;
        var movement = target.gameObject.AddComponent<EnemyMovement>();
        typeof(EnemyMovement).GetMethod("Awake", Private).Invoke(movement, null);
        var display = target.gameObject.AddComponent<SpriteRenderer>();
        Color original = new(.8f, .65f, .5f, .45f); display.color = original;
        var visual = target.gameObject.AddComponent<EnemyHitDeathVisual>();
        typeof(EnemyHitDeathVisual).GetMethod("Awake", Private).Invoke(visual, null);
        visual.ResetPresentation();
        var elapsed = typeof(EnemyHitDeathVisual).GetField("_hitReactionElapsed", Private);
        var update = typeof(EnemyHitDeathVisual).GetMethod("LateUpdate", Private);
        target.DamageApplied += (_, _, _) => visual.PlayHitFlash();

        int hpBeforeSpray = target.CurrentHealth;
        Assert.That(_spray.ApplyDamage(Vector2.zero, Vector2.right, 1), Is.True);
        Assert.That(target.CurrentHealth, Is.EqualTo(hpBeforeSpray - 1));
        Assert.That(movement.SlowSpeedMultiplier, Is.EqualTo(.8f).Within(.001f));
        // 적의 냉기 틴트가 일반 피격 색을 덮으며 감속 종료 후 잠깐에 걸쳐 사라집니다.
        var cold = display.color;
        Assert.That(cold.r, Is.LessThan(original.r));
        Assert.That(cold.b, Is.GreaterThan(cold.r));
        Assert.That(display.color.a, Is.EqualTo(original.a));
        elapsed.SetValue(visual, .12f);
        update.Invoke(visual, null);
        Assert.That(display.color, Is.EqualTo(cold));
        Assert.That(movement.SlowSpeedMultiplier, Is.LessThan(1f));

        clock.Now = 1.51;
        update.Invoke(visual, null);
        Assert.That(movement.SlowSpeedMultiplier, Is.EqualTo(1f));
        clock.Now = 1.7;
        update.Invoke(visual, null);
        Assert.That(display.color, Is.EqualTo(original));
    }

    [Test]
    public void FrontBodyBlocksTheSameLaneWhileOtherSprayLanesCanHit()
    {
        var front = Enemy(new Vector2(1.3f, 0), .3f);
        var behind = Enemy(new Vector2(2.7f, 0));
        var beside = Enemy(new Vector2(2.7f, .75f));
        Assert.That(_spray.ApplyDamage(Vector2.zero, Vector2.right, 20), Is.True);
        Assert.That(front.CurrentHealth, Is.Zero);
        Assert.That(behind.CurrentHealth, Is.EqualTo(behind.MaxHealth), "A kill must not leak through in the same damage tick.");
        Assert.That(beside.CurrentHealth, Is.Zero, "Another visible lane of the spray still deals damage.");
        _spray.ApplyDamage(Vector2.zero, Vector2.right, 3);
        Assert.That(behind.CurrentHealth, Is.EqualTo(behind.MaxHealth - 3), "A dead body no longer shields the next tick.");
    }

    [Test]
    public void SensorAndMovementBodyCannotTakeOrBlockSprayDamage()
    {
        var sensor = Enemy(new Vector2(.7f, 0), .4f, "EnemySensor");
        var movement = Enemy(new Vector2(1.4f, 0), .4f, "Enemy");
        var target = Enemy(new Vector2(2.5f, 0));
        _spray.ApplyDamage(Vector2.zero, Vector2.right, 3);
        Assert.That(target.CurrentHealth, Is.EqualTo(target.MaxHealth - 3));
        Assert.That(sensor.CurrentHealth, Is.EqualTo(sensor.MaxHealth));
        Assert.That(movement.CurrentHealth, Is.EqualTo(movement.MaxHealth));
    }

    [TestCase(false)] [TestCase(true)]
    public void WallAndMuzzleInsideWallStopDamageEvenWithoutStartInsideRaycasts(bool muzzleInside)
    {
        var target = Enemy(new Vector2(2.5f, 0));
        var wall = Create("Forest body", new Vector2(muzzleInside ? 0 : 1, 0));
        wall.layer = LayerMask.NameToLayer("Forest");
        wall.AddComponent<BoxCollider2D>().size = new Vector2(.5f, 3);
        bool original = Physics2D.queriesStartInColliders;
        try
        {
            Physics2D.queriesStartInColliders = false;
            Assert.That(_spray.ApplyDamage(Vector2.zero, Vector2.right, 3), Is.True);
            Assert.That(target.CurrentHealth, Is.EqualTo(target.MaxHealth));
        }
        finally { Physics2D.queriesStartInColliders = original; }
    }

    [Test]
    public void MuzzleInsideEnemyHitsThatEnemyAndStopsAtItsBody()
    {
        var touching = Enemy(Vector2.zero, .4f);
        var behind = Enemy(new Vector2(2, 0));
        _spray.ApplyDamage(Vector2.zero, Vector2.right, 3);
        Assert.That(touching.CurrentHealth, Is.EqualTo(touching.MaxHealth - 3));
        Assert.That(behind.CurrentHealth, Is.EqualTo(behind.MaxHealth));
    }

    [Test]
    public void MatchPauseAndOtherMatchBodiesDoNotReceiveDamageOrBlockSameMatchTargets()
    {
        var clock = new Clock();
        FieldSimulationActor.Attach(_spray.gameObject, clock);
        var target = Enemy(new Vector2(2.5f, 0));
        FieldSimulationActor.Attach(target.gameObject, clock);
        var otherMatch = Enemy(new Vector2(1, 0), .4f);
        FieldSimulationActor.Attach(otherMatch.gameObject, new Clock());
        _spray.ApplyDamage(Vector2.zero, Vector2.right, 3);
        Assert.That(target.CurrentHealth, Is.EqualTo(target.MaxHealth - 3));
        Assert.That(otherMatch.CurrentHealth, Is.EqualTo(otherMatch.MaxHealth));
        clock.Paused = true;
        Assert.That(_spray.ApplyDamage(Vector2.zero, Vector2.right, 3), Is.False);
        Assert.That(target.CurrentHealth, Is.EqualTo(target.MaxHealth - 3));
    }

    [Test]
    public void SharedMatchAndFieldClocksAllowDamageAndOcclusionButRejectOtherMatchesAndEpochs()
    {
        var clock = new Clock();
        var field = new FieldSimulationClock(clock);
        FieldSimulationActor.Attach(_spray.gameObject, clock);
        var front = Enemy(new Vector2(1.3f, 0), .3f);
        var behind = Enemy(new Vector2(2.7f, 0));
        var beside = Enemy(new Vector2(2.7f, .75f));
        foreach (var enemy in new[] { front, behind, beside }) FieldSimulationActor.Attach(enemy.gameObject, field);
        var otherEpoch = Enemy(new Vector2(.6f, 0), .2f);
        FieldSimulationActor.Attach(otherEpoch.gameObject, new Clock());
        var otherMatch = Enemy(new Vector2(.9f, 0), .2f);
        FieldSimulationActor.Attach(otherMatch.gameObject, new Clock("other-match", clock.Snapshot.Epoch));

        Assert.That(_spray.ApplyDamage(Vector2.zero, Vector2.right, 3), Is.True);
        Assert.That(front.CurrentHealth, Is.EqualTo(front.MaxHealth - 3));
        Assert.That(behind.CurrentHealth, Is.EqualTo(behind.MaxHealth), "The field-clock front body must still block its lane.");
        Assert.That(beside.CurrentHealth, Is.EqualTo(beside.MaxHealth - 3));
        Assert.That(otherEpoch.CurrentHealth, Is.EqualTo(otherEpoch.MaxHealth));
        Assert.That(otherMatch.CurrentHealth, Is.EqualTo(otherMatch.MaxHealth));
        field.SetHeld(true);
        _spray.ApplyDamage(Vector2.zero, Vector2.right, 3);
        Assert.That(front.CurrentHealth, Is.EqualTo(front.MaxHealth - 3), "A held field cannot receive player damage.");
        field.SetHeld(false);
        _spray.ApplyDamage(Vector2.zero, Vector2.right, 3);
        Assert.That(front.CurrentHealth, Is.EqualTo(front.MaxHealth - 6));
    }

    [Test]
    public void DamageCallsAttackAwareSlowReceiverOnceWithPlayerSource()
    {
        var target = Enemy(Vector2.right);
        var receiver = target.gameObject.AddComponent<SlowProbe>();
        target.gameObject.AddComponent<CircleCollider2D>().isTrigger = true;
        _spray.ApplyDamage(Vector2.zero, Vector2.right, 3);
        Assert.That(target.CurrentHealth, Is.EqualTo(target.MaxHealth - 3));
        Assert.That(receiver.Calls, Is.EqualTo(1)); Assert.That(receiver.Source, Is.EqualTo(AttackSourceType.Player));
        Assert.That(receiver.Multiplier, Is.EqualTo(.8f)); Assert.That(receiver.Duration, Is.EqualTo(1.5f));
    }

    [TestCase(1, .8f)] [TestCase(2, .65f)] [TestCase(3, .5f)]
    public void ActualEnemyMovementUsesTheWeaponUpgradeSlowAndRecoversAfterRefreshedExpiry(int level, float expected)
    {
        var settings = ScriptableObject.CreateInstance<PlayerArmorySettings>();
        try
        {
            var armory = _spray.gameObject.AddComponent<PlayerArmory>();
            typeof(PlayerArmory).GetField("_settings", Private).SetValue(armory, settings);
            armory.State.GrantClaimedRewards(10, _ => true);
            for (int i = 1; i < level; i++) Assert.That(armory.State.Upgrade(WeaponType.CryoBlaster), Is.True);
            var clock = new Clock(); FieldSimulationActor.Attach(_spray.gameObject, clock);
            var target = Enemy(Vector2.right * 2); FieldSimulationActor.Attach(target.gameObject, clock);
            var movement = target.gameObject.AddComponent<EnemyMovement>();
            typeof(EnemyMovement).GetMethod("Awake", Private).Invoke(movement, null);
            Assert.That(_spray.ApplyDamage(Vector2.zero, Vector2.right, 1), Is.True);
            Assert.That(movement.SlowSpeedMultiplier, Is.EqualTo(expected));
            Assert.That(movement.MoveSpeed, Is.EqualTo(movement.BaseMoveSpeed * expected).Within(.001));
            clock.Now = .3; Assert.That(_spray.ApplyDamage(Vector2.zero, Vector2.right, 1), Is.True);
            clock.Now = 1.6; Assert.That(movement.SlowSpeedMultiplier, Is.EqualTo(expected), "Held spray refreshes the same effect.");
            clock.Now = 1.81; Assert.That(movement.MoveSpeed, Is.EqualTo(movement.BaseMoveSpeed));
        }
        finally { Object.DestroyImmediate(settings); }
    }

    [Test]
    public void DeadOccludedAndOutsideTargetsDoNotReceiveSlow()
    {
        var front = Enemy(new Vector2(1.3f, 0), .3f); var behind = Enemy(new Vector2(2.7f, 0)); var outside = Enemy(new Vector2(2, 2));
        var killed = front.gameObject.AddComponent<SlowProbe>(); var blocked = behind.gameObject.AddComponent<SlowProbe>();
        var missed = outside.gameObject.AddComponent<SlowProbe>();
        Assert.That(_spray.ApplyDamage(Vector2.zero, Vector2.right, 20), Is.True);
        Assert.That(killed.Calls, Is.Zero); Assert.That(blocked.Calls, Is.Zero); Assert.That(missed.Calls, Is.Zero);
    }

    [Test]
    public void CryoSprayDamagesAndSlowsUndetectedAssassin()
    {
        var target = Enemy(Vector2.right * 2);
        var detection = target.gameObject.AddComponent<EnemyDetection>();
        target.gameObject.AddComponent<EnemyAssassinDamageRule>();
        target.Initialize();
        var movement = target.gameObject.AddComponent<EnemyMovement>();
        typeof(EnemyMovement).GetMethod("Awake", Private).Invoke(movement, null);
        Assert.That(detection.IsDetected, Is.False);
        Assert.That(_spray.ApplyDamage(Vector2.zero, Vector2.right, 1), Is.True);
        Assert.That(target.CurrentHealth, Is.EqualTo(19)); Assert.That(movement.SlowSpeedMultiplier, Is.EqualTo(.8f));
    }

    [TestCase(0f)] [TestCase(90f)] [TestCase(-135f)]
    public void BoundPresentationReusesEffectStopsAtEnemyAndClearsWhenDisabled(float angle)
    {
        var random = new PresentationRandom(); _spray.BindPresentationRandom(random);
        Vector3 origin = new Vector3(53, -71, 0);
        Vector2 direction = Quaternion.Euler(0, 0, angle) * Vector2.right;
        var target = Enemy((Vector2)origin + direction * 1.5f, .4f);
        Physics2D.SyncTransforms();
        _spray.Show(origin, direction);
        _spray.Show(origin, direction);
        Assert.That(_spray.IsEmitting, Is.True);
        Assert.That(random.Draws, Is.EqualTo(3), "Repeated held frames must reuse the effect and its seeds.");
        var systems = (ParticleSystem[])typeof(PlayerCryoSpray).GetField("_particles", Private).GetValue(_spray);
        foreach (var ps in systems) ps.Clear(false);
        var buffer = new[] { new ParticleSystem.Particle { position = new Vector3(3, 0, 0), startLifetime = 1, remainingLifetime = 1, startSize = .1f } };
        systems[0].SetParticles(buffer, 1);
        Call("AdvanceParticles", 0f);
        int count = systems[0].GetParticles(new ParticleSystem.Particle[256]);
        Assert.That(count, Is.Zero, "Cold past the front body's surface must not remain visible.");
        Object.DestroyImmediate(target.gameObject);
        Call("AdvanceParticles", .2f);
        Assert.That(Array.Exists(systems, ps => ps.particleCount > 0), Is.True);
        _spray.Stop();
        Call("AdvanceParticles", .6f);
        Assert.That(Array.TrueForAll(systems, ps => ps.particleCount == 0), Is.True, "Released spray fades without emitting new particles.");
        _spray.Show(origin, direction);
        _spray.enabled = false; Call("OnDisable");
        Assert.That(_spray.IsEmitting, Is.False);
        Assert.That(Array.TrueForAll(systems, ps => ps.particleCount == 0), Is.True);
    }

    private GameObject Create(string name, Vector2 position)
    {
        var item = new GameObject(name); SceneManager.MoveGameObjectToScene(item, _scene);
        item.transform.position = position; return item;
    }

    private EnemyHealth Enemy(Vector2 position, float radius = .1f, string layer = "EnemyHurtbox")
    {
        var item = Create("Spray enemy", position); item.tag = "Enemy"; item.layer = LayerMask.NameToLayer(layer);
        var collider = item.AddComponent<CircleCollider2D>(); collider.isTrigger = true; collider.radius = radius;
        var health = item.AddComponent<EnemyHealth>(); health.Initialize(); return health;
    }
    private void Call(string method, params object[] args) => typeof(PlayerCryoSpray).GetMethod(method, Private).Invoke(_spray, args);
    public sealed class SlowProbe : MonoBehaviour, IAttackSlowEffectReceiver
    {
        public int Calls; public float Multiplier, Duration; public AttackSourceType Source;
        public void ApplySlow(float multiplier, float duration) => Assert.Fail("Player attacks must specify their source.");
        public bool TryApplySlow(float multiplier, float duration, AttackSourceType source)
        { Calls++; Multiplier = multiplier; Duration = duration; Source = source; return true; }
    }
    private sealed class Clock : IMatchTime
    {
        private readonly Guid _epoch;
        private readonly MatchId _match;
        public Clock(string match = "spray-test", Guid? epoch = null)
        { _epoch = epoch ?? Guid.NewGuid(); _match = new MatchId(match); }
        public bool Paused;
        public double Now;
        public bool IsAvailable => true;
        public double ElapsedSeconds => Now;
        public MatchTimeSnapshot Snapshot => new(_match, _epoch, 0, Now, Now, Paused ? 0 : 1, Paused, true);
    }
    private sealed class PresentationRandom : IRandomStreams, IRandomSource
    {
        public int Draws;
        public bool IsAvailable => true;
        public IRandomSource GetStream(string id) { Assert.That(id, Is.EqualTo("vfx/player-cryo-spray")); return this; }
        public int NextInt(int min, int max) => 123 + Draws++;
        public uint NextUInt32() => throw new NotSupportedException();
        public float NextFloat() => throw new NotSupportedException();
        public float NextFloat(float min, float max) => throw new NotSupportedException();
        public double NextDouble() => throw new NotSupportedException();
        public double NextDouble(double min, double max) => throw new NotSupportedException();
    }
}
