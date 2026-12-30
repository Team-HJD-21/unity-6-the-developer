using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.FieldTurrets.Contracts;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.SceneManagement;

public sealed class GoblinMageMovementEffectTests
{
    private const string Prefabs = "Assets/Prefabs/Enemies/Runtime/";
    private const BindingFlags HiddenInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly double[] StormShotTimes = { 1.2d, 1.48d, 1.74d, 1.98d, 2.2d, 2.4d, 2.58d, 2.74d, 2.88d, 3d };
    private Scene _scene;

    [SetUp]
    public void SetUp() => _scene = EditorSceneManager.NewPreviewScene();

    [TearDown]
    public void TearDown() => EditorSceneManager.ClosePreviewScene(_scene);

    /// <summary>킹과 메이지가 공격해도 서로의 난수나 배치 난수를 소비하지 않고, 복구하면 같은 추첨을 반복하는지 확인합니다.</summary>
    [Test]
    public void BossAttacks_UseSeparateMatchStreamsAndResumeAfterRestore()
    {
        var root = new GameObject("Boss test executor");
        SceneManager.MoveGameObjectToScene(root, _scene);
        var executor = root.AddComponent<EnemySpawnExecutor>();
        var king = InstantiatePrefab("Boss/SlimeKing.prefab").GetComponent<SlimeKingSpikeAbility>();
        var mage = InstantiatePrefab("Boss/GoblinMageMidboss.prefab").GetComponent<GoblinMageBossAbility>();
        using var random = new RandomService(42);
        using var binding = executor.BindRandom(random);
        Invoke(executor, "BindBossRandom", king.GetComponent<EnemyNetworkController>());
        Invoke(executor, "BindBossRandom", mage.GetComponent<EnemyNetworkController>());
        ulong State(string id) => random.Capture().Streams.Single(s => s.StreamId == id).State;

        ulong placement = State("encounter/placement");
        ulong firstKing = State("combat/slime-king");
        ulong firstMage = State("combat/goblin-mage");
        Invoke(king, "WarnSpikes", Vector2.zero, Vector2.zero);
        ulong nextKing = State("combat/slime-king");
        Assert.That(nextKing, Is.Not.EqualTo(firstKing));
        Assert.That(State("combat/goblin-mage"), Is.EqualTo(firstMage));

        var saved = random.Capture();
        Invoke(mage, "StartCircles", Vector2.zero, 1d);
        ulong nextMage = State("combat/goblin-mage");
        Assert.That(nextMage, Is.Not.EqualTo(firstMage));
        Assert.That(State("combat/slime-king"), Is.EqualTo(nextKing));
        Assert.That(State("encounter/placement"), Is.EqualTo(placement));
        random.Restore(saved);
        Invoke(mage, "StartCircles", Vector2.zero, 1d);
        Assert.That(State("combat/goblin-mage"), Is.EqualTo(nextMage));
    }

    [Test]
    public void SlowZone_HandlesEachPlayerOnceAndClearsOnExitOrDisable()
    {
        var boss = InstantiatePrefab("Boss/GoblinMageMidboss.prefab").GetComponent<GoblinMageBossAbility>();
        var first = CreateTarget(6.8f).GetComponent<MageMovementEffectTestReceiver>();
        var second = CreateTarget(7.2f).GetComponent<MageMovementEffectTestReceiver>();
        Physics2D.SyncTransforms();
        Invoke(boss, "Awake");

        Invoke(boss, "FixedUpdate");
        Invoke(boss, "FixedUpdate");
        Assert.That(first.AreaSets, Is.EqualTo(1));
        Assert.That(first.LastSpeedMultiplier, Is.EqualTo(0.85f));
        Assert.That(second.AreaSets, Is.Zero);

        first.transform.position = Vector3.right * 7.2f;
        second.transform.position = Vector3.right * 6.8f;
        Physics2D.SyncTransforms();
        Invoke(boss, "FixedUpdate");
        Assert.That(first.AreaClears, Is.EqualTo(1));
        Assert.That(second.AreaSets, Is.EqualTo(1));

        Invoke(boss, "OnDisable");
        Assert.That(second.AreaClears, Is.EqualTo(1));
        Assert.That(second.LastSourceId, Is.EqualTo(boss.GetInstanceID()));
    }

    [Test]
    public void MagePrefab_DetectsDistantPlayersAndFiresFasterAtMidRange()
    {
        var mage = CreateMage(32f, out var target);
        var sensor = mage.GetComponentInChildren<EnemyPlayerSensor>();
        Invoke(sensor, "Awake");
        Assert.That(sensor.IsTargetInside(target.transform), Is.True);
        Assert.That(mage.CheckCondition(), Is.False);
        Assert.That(mage.GetComponent<EnemyHealth>().MaxHealth, Is.EqualTo(2000));
        target.transform.position = Vector3.right * 14f;
        Physics2D.SyncTransforms();
        Assert.That(mage.TryUse(), Is.True);
        mage.OnProjectileFireAnimationEvent();
        var shot = Shots().Single();
        Assert.That(shot.linearVelocity.magnitude, Is.EqualTo(21f).Within(.01f));
        Assert.That(new SerializedObject(shot.GetComponent<ArcaneOrbProjectile>())
            .FindProperty("lifetime").floatValue, Is.EqualTo(1.5f));
    }

    [TestCase(2f, false)]
    [TestCase(2f, true)]
    [TestCase(24f, false)]
    [TestCase(24f, true)]
    [TestCase(24f, false, 17f, 0f)]
    [TestCase(24f, false, 0f, 17f)]
    [TestCase(24f, false, 17f, 0f, true)]
    public void Blink_RetreatsOrFlanksAndSkipsBlockedDestinations(float distance, bool blocked,
        float speedX = 0f, float speedY = 0f, bool blockAhead = false)
    {
        var mage = CreateMage(distance, out var target);
        var velocity = new Vector2(speedX, speedY);
        if (velocity != Vector2.zero)
            target.gameObject.AddComponent<Rigidbody2D>().linearVelocity = velocity;
        var movement = mage.GetComponent<EnemyMovement>();
        Invoke(movement, "Awake");
        if (blocked || blockAhead)
        {
            var wall = new GameObject("Blocked landing");
            SceneManager.MoveGameObjectToScene(wall, _scene);
            wall.layer = LayerMask.NameToLayer("WorldGeometry");
            if (blockAhead) wall.transform.position = target.transform.position + Vector3.right * 12f;
            wall.AddComponent<BoxCollider2D>().size = blockAhead ? new Vector2(10f, 30f) : Vector2.one * 90f;
        }
        Physics2D.SyncTransforms();
        // EditMode의 미리보기 씬에서는 Agent가 보행면에 붙지 않으므로 실제 NavMesh 쿼리를 검증한다.
        var rotation = Quaternion.Euler(-90f, 0f, 0f);
        var floor = new NavMeshBuildSource
        {
            shape = NavMeshBuildSourceShape.Box,
            transform = Matrix4x4.TRS(Vector3.forward * .5f, rotation, Vector3.one),
            size = new Vector3(90f, 1f, 90f)
        };
        var data = NavMeshBuilder.BuildNavMeshData(NavMesh.GetSettingsByID(0), new() { floor },
            new Bounds(Vector3.zero, new Vector3(92f, 4f, 92f)), Vector3.zero, rotation);
        var instance = NavMesh.AddNavMeshData(data);
        try
        {
            object[] args = { (Vector2)target.transform.position, movement, Vector3.zero };
            var select = typeof(GoblinMageBossAbility).GetMethod("TryFindBlinkDestination", HiddenInstance);
            Assert.That(select.Invoke(mage, args), Is.EqualTo(!blocked));
            if (blocked)
            {
                Invoke(mage, "FixedUpdate");
                Assert.That((double)typeof(GoblinMageBossAbility).GetField("_blinkReadyAt", HiddenInstance)
                    .GetValue(mage), Is.GreaterThan(Time.timeAsDouble));
                if (distance < 6f)
                {
                    Assert.That(mage.TryUse(), Is.True);
                    mage.OnProjectileFireAnimationEvent();
                    Assert.That(Shots().Length, Is.EqualTo(1));
                }
                Assert.That(mage.transform.position, Is.EqualTo(Vector3.zero));
            }
            else if (velocity != Vector2.zero && !blockAhead)
            {
                Vector2 offset = (Vector3)args[2] - target.transform.position;
                Assert.That(offset.magnitude, Is.InRange(12f, 14f));
                Assert.That(Vector2.Angle(velocity, offset), Is.InRange(18f, 30f));
                Assert.That(Vector2.Dot(offset, velocity.normalized), Is.GreaterThan(velocity.magnitude * .6f));
            }
            else
            {
                Vector2 offset = (Vector3)args[2] - target.transform.position;
                float minimum = distance <= 6f ? 8f : 6f;
                Assert.That(offset.magnitude, Is.InRange(minimum, minimum + 2f));
                Assert.That(Vector2.Angle(Vector2.left, offset), Is.GreaterThan(55f));
            }
        }
        finally
        {
            instance.Remove();
            Object.DestroyImmediate(data);
        }
    }

    [TestCase("Down")]
    [TestCase("Up")]
    [TestCase("Left")]
    [TestCase("Right")]
    public void MageAttack_FiresOnStaffThrustAfterWindup(string direction)
    {
        const string path = "Assets/Art/Animations/Enemies/Runtime/Boss/GoblinMageMidboss/GoblinMageMidboss";
        var controller = AssetDatabase.LoadAssetAtPath<UnityEditor.Animations.AnimatorController>(path + ".controller");
        var states = controller.layers[0].stateMachine.states.Select(child => child.state);
        var single = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{path}_{direction}SingleShot.anim");
        var cast = AssetDatabase.LoadAssetAtPath<AnimationClip>($"{path}_{direction}Cast.anim");
        var binding = AnimationUtility.GetObjectReferenceCurveBindings(single).Single(b => b.propertyName == "m_Sprite");
        var frames = AnimationUtility.GetObjectReferenceCurve(single, binding);
        var chargeFrames = AnimationUtility.GetObjectReferenceCurve(cast, binding);
        Assert.That(frames[1].value, Is.Not.Null);
        Assert.That(frames[1].value, Is.EqualTo(chargeFrames[0].value));
        float fire = single.events.Single(e => e.functionName == "OnProjectileFireAnimationEvent").time;
        float volley = cast.events.Single(e => e.functionName == "OnProjectileFireAnimationEvent").time;
        Assert.That(fire, Is.EqualTo(frames[2].time).Within(.001f));
        Assert.That(fire / states.Single(s => s.name == "SingleShot").speed, Is.EqualTo(.35f).Within(.001f));
        Assert.That(volley / states.Single(s => s.name == "Attack").speed, Is.EqualTo(.6f).Within(.001f));
        float finish = single.events.Single(e => e.functionName == "OnProjectileAttackAnimationFinished").time;
        Assert.That(finish, Is.GreaterThan(fire).And.LessThanOrEqualTo(single.length));
    }

    [TestCase(TargetType.Player)]
    [TestCase(TargetType.Turret)]
    public void Volley_RecastsWithStaffFlashAndFiresExactlyTwoFromTheExtendedStaff(TargetType targetType)
    {
        var mage = CreateMage(5f, out var target);
        target.SetTargetType(targetType);
        var type = typeof(GoblinMageBossAbility);
        var deadline = type.GetField("_nextPhaseTime", HiddenInstance);
        type.GetField("_completedSingleShots", HiddenInstance).SetValue(mage, 2);
        Assert.That(mage.TryUse(), Is.True);
        mage.OnProjectileFireAnimationEvent();
        mage.OnProjectileAttackAnimationFinished();
        var first = Shots();
        Assert.That(first.Length, Is.EqualTo(3));

        target.transform.position = Vector3.up * 5f;
        deadline.SetValue(mage, Time.timeAsDouble - .01d);
        Invoke(mage, "Update");
        deadline.SetValue(mage, Time.timeAsDouble + .3d);
        Invoke(mage, "Update");
        var animator = mage.GetComponent<Animator>();
        animator.Update(0f);
        animator.Update(.25f);
        Invoke(mage, "LateUpdate");
        Assert.That(animator.GetCurrentAnimatorStateInfo(0).IsName("SingleShot"), Is.True);
        var flash = mage.transform.Find("Mage Staff Charge/Arcane Flash");
        Assert.That(flash.gameObject.activeInHierarchy, Is.True);
        Assert.That(flash.localScale.x, Is.GreaterThan(0f));
        mage.OnProjectileFireAnimationEvent();
        Assert.That(Shots().Length, Is.EqualTo(3));

        deadline.SetValue(mage, Time.timeAsDouble - .01d);
        Invoke(mage, "Update");
        mage.OnProjectileFireAnimationEvent();
        Invoke(mage, "Update");
        var pair = Shots().Except(first).ToArray();
        Assert.That(pair.Length, Is.EqualTo(2));
        Vector2 tip = (Vector2)type.GetField("castStaffTipUp", HiddenInstance).GetValue(mage);
        Vector2 origin = mage.transform.TransformPoint(tip);
        Assert.That(pair.All(shot => Vector2.Distance(shot.position, origin) < .001f), Is.True);
        Assert.That(Vector2.Angle(pair[0].linearVelocity, pair[1].linearVelocity), Is.EqualTo(18f).Within(.1f));
        Invoke(mage, "DrawCircles");
        var circles = mage.transform.Find("Mage Magic Circles");
        if (targetType == TargetType.Turret)
        {
            Assert.That(circles, Is.Null);
            return;
        }
        Assert.That(circles, Is.Not.Null);
        Assert.That(circles.position, Is.EqualTo(target.transform.position));
        Assert.That(circles.GetComponent<MeshFilter>().sharedMesh.vertexCount, Is.GreaterThan(0));
    }

    [Test]
    public void Volley_LocksTheApproachingPlayersPathAtWindup()
    {
        var mage = CreateMage(12f, out var player);
        var body = player.gameObject.AddComponent<Rigidbody2D>();
        body.linearVelocity = new Vector2(-12f, 8f);
        var predicted = body.position + body.linearVelocity * .6f;
        typeof(GoblinMageBossAbility).GetField("_completedSingleShots", HiddenInstance).SetValue(mage, 2);
        Assert.That(mage.TryUse(), Is.True);
        body.linearVelocity = Vector2.down * 17f;
        mage.OnProjectileFireAnimationEvent();
        var shots = Shots();
        Assert.That(shots.Length, Is.EqualTo(3));
        Assert.That(shots.Count(shot => Vector2.Angle(shot.linearVelocity, predicted - shot.position) < .1f), Is.EqualTo(1));
    }

    [Test]
    public void Circles_ReaimOnlyNewWarningsAndKeepTheFullDodgeWindow()
    {
        var mage = CreateMage(5f, out var player);
        var body = player.gameObject.AddComponent<Rigidbody2D>();
        body.gravityScale = 0f;
        body.linearVelocity = Vector2.right * 17f;
        double start = Time.timeAsDouble - .76d;
        Invoke(mage, "StartCircles", (Vector2)player.transform.position, start);
        var first = CirclePositions(mage).Single();
        Assert.That(first, Is.EqualTo((Vector2)player.transform.position));
        Invoke(mage, "AdvanceCircles", start + .74d);
        Assert.That(CirclePositions(mage).Length, Is.EqualTo(1));
        player.transform.position = Vector3.right * 8.4f;
        body.linearVelocity = Vector2.up * 17f;
        Invoke(mage, "AdvanceCircles", start + .76d);
        var positions = CirclePositions(mage);
        Assert.That(positions.Length, Is.EqualTo(2));
        Assert.That(positions[0], Is.EqualTo(first));
        Assert.That(positions[1].y, Is.EqualTo(5.5f).Within(.001f));
        RoundTripSpells(mage);
        Assert.That(CirclePositions(mage), Is.EqualTo(positions));
        body.linearVelocity = Vector2.left * 17f;
        player.transform.position = Vector3.right * 18f;
        Physics2D.SyncTransforms();
        Invoke(mage, "AdvanceCircles", start + 1.25d);
        var third = CirclePositions(mage)[2];
        Assert.That(third.x, Is.InRange(12.5f, 13.5f));
        Assert.That(third.y, Is.LessThan(-1.65f));
        Assert.That(Vector2.Distance(third, player.transform.position), Is.EqualTo(5.5f).Within(.001f));
        player.transform.position = third;
        Physics2D.SyncTransforms();
        var receiver = player.GetComponent<MageMovementEffectTestReceiver>();
        Invoke(mage, "AdvanceCircles", start + 1.59d);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(100));
        Invoke(mage, "AdvanceCircles", start + 1.61d);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(76));
    }

    [Test]
    public void Circles_PredictRemoteMotionFromPositionSamplesAndCoverTheLeftFlank()
    {
        var mage = CreateMage(5f, out var player);
        var field = mage.GetType().GetField("_playerMotion", HiddenInstance);
        object prediction = field.GetValue(mage);
        var observe = prediction.GetType().GetMethod("Observe", HiddenInstance);
        Invoke(mage, "StartCircles", (Vector2)player.transform.position, 0d);
        player.transform.position = Vector3.right * 14f;
        observe.Invoke(prediction, new object[] { player, .65d });
        player.transform.position += Vector3.right * (14.45f * .1001f);
        observe.Invoke(prediction, new object[] { player, .7501d });
        field.SetValue(mage, prediction);
        Invoke(mage, "AdvanceCircles", .7501d);
        var second = CirclePositions(mage)[1];
        Assert.That(second.x, Is.EqualTo(player.transform.position.x + 14.45f * .35f).Within(.001f));
        player.transform.position += Vector3.right * 2.89f;
        Invoke(mage, "AdvanceCircles", .9502d);
        var third = CirclePositions(mage)[2];
        Assert.That(Vector2.Distance(second, third), Is.GreaterThan(3.3f));
        Assert.That(third.x, Is.EqualTo(second.x + 2.89f).Within(.25f));
        Assert.That(third.y, Is.GreaterThan(1.65f));
        Assert.That(Vector2.Distance(third, player.transform.position), Is.LessThanOrEqualTo(5.5f));
    }

    [Test]
    public void Circles_EnragedRunAlternatesPathAndBothFlanks()
    {
        var mage = CreateMage(5f, out var player);
        SetHealth(mage, 1000);
        Invoke(mage, "UpdateEnrage", 0d);
        Invoke(mage, "UpdateEnrage", 1.3d);
        var body = player.gameObject.AddComponent<Rigidbody2D>();
        body.linearVelocity = Vector2.right * 17f;
        Invoke(mage, "StartCircles", (Vector2)player.transform.position, 2d);
        for (int i = 0; i < 4; i++)
        {
            double elapsed = .6501d + i * .2001d;
            player.transform.position = Vector3.right * (5f + 17f * (float)elapsed);
            Invoke(mage, "AdvanceCircles", 2d + elapsed);
        }
        var centers = CirclePositions(mage);
        Assert.That(centers.Length, Is.EqualTo(5));
        Assert.That(centers[1].y, Is.Zero);
        Assert.That(centers[2].y, Is.GreaterThan(1.65f));
        Assert.That(centers[3].y, Is.Zero);
        Assert.That(centers[4].y, Is.LessThan(-1.65f));
        for (int i = 1; i < centers.Length; i++)
            Assert.That(Vector2.Distance(centers[i], centers[i - 1]), Is.GreaterThan(3.3f));
    }

    [TestCase(1, 76)]
    [TestCase(-1, 100)]
    public void Circles_StraightRunHitsButReversingAfterWarningDodges(int direction, int expectedHealth)
    {
        var mage = CreateMage(5f, out var player);
        var body = player.gameObject.AddComponent<Rigidbody2D>();
        body.gravityScale = 0f;
        body.linearVelocity = Vector2.right * 17f;
        Invoke(mage, "StartCircles", (Vector2)player.transform.position, 0d);
        player.transform.position += Vector3.right * (17f * .7501f);
        Invoke(mage, "AdvanceCircles", .7501d);
        var second = CirclePositions(mage)[1];
        Assert.That(second.x - player.transform.position.x, Is.EqualTo(5.5f).Within(.001f));
        body.linearVelocity *= direction;
        player.transform.position += Vector3.right * (direction * 17f * .351f);
        Physics2D.SyncTransforms();
        Invoke(mage, "AdvanceCircles", 1.1011d);
        Assert.That(CirclePositions(mage)[1], Is.EqualTo(second));
        Assert.That(player.GetComponent<MageMovementEffectTestReceiver>().CurrentHealth, Is.EqualTo(expectedHealth));
    }

    [Test]
    public void Circles_StopAddingWarningsWhenPlayerIsLostButKeepTheFirstBlast()
    {
        var mage = CreateMage(5f, out var player);
        double start = Time.timeAsDouble;
        Invoke(mage, "StartCircles", (Vector2)player.transform.position, start);
        mage.GetComponent<EnemyTargeting>().SetTarget(null);
        Invoke(mage, "AdvanceCircles", start + .76d);
        Assert.That(CirclePositions(mage).Length, Is.EqualTo(1));
        Invoke(mage, "AdvanceCircles", start + .91d);
        Assert.That(player.GetComponent<MageMovementEffectTestReceiver>().CurrentHealth, Is.EqualTo(76));
        Assert.That(mage.IsExecuting, Is.False);
    }

    [TestCase(1.64f, 76)]
    [TestCase(1.65f, 76)]
    [TestCase(1.66f, 100)]
    [TestCase(5f, 100)]
    public void Circles_CheckFootPivotAtImpactEvenWhenDetectionTriggerOverlaps(float distance, int expectedHealth)
    {
        var mage = CreateMage(0f, out var player);
        var receiver = player.GetComponent<MageMovementEffectTestReceiver>();
        var detection = player.transform.Find("Feet").gameObject.AddComponent<CircleCollider2D>();
        detection.isTrigger = true;
        detection.radius = 4.5f;
        Invoke(mage, "StartCircles", Vector2.zero, 0d);
        player.transform.position = Vector3.right * distance;
        Physics2D.SyncTransforms();
        Invoke(mage, "AdvanceCircles", .899d);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(100));
        Invoke(mage, "AdvanceCircles", .9d);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(expectedHealth));
    }

    [Test]
    public void Blink_IgnoresTriggerAndHurtboxWithoutSolidFeet()
    {
        var mage = CreateMage(5f, out var player);
        player.GetComponentInChildren<CapsuleCollider2D>().isTrigger = true;
        Vector2 center = player.transform.position;
        Invoke(mage, "StartBlinkCircle", center, center, 0d);
        Physics2D.SyncTransforms();
        Invoke(mage, "AdvanceCircles", .75d);
        Assert.That(player.GetComponent<MageMovementEffectTestReceiver>().CurrentHealth, Is.EqualTo(100));
    }

    [Test]
    public void Circles_HitPlayersOncePerBlastAndAllowDodging()
    {
        var mage = CreateMage(5f, out var player);
        var dodger = CreateTarget(5f);
        var turret = CreateTarget(5f);
        turret.SetTargetType(TargetType.Turret);
        double now = Time.timeAsDouble;
        Invoke(mage, "StartCircles", (Vector2)player.transform.position, now);
        object cast = mage.GetType().GetField("_circles", HiddenInstance).GetValue(mage);
        int count = (int)cast.GetType().GetField("Count").GetValue(cast);
        Assert.That(count, Is.InRange(3, 5));
        Assert.That(CirclePositions(mage).Single(), Is.EqualTo((Vector2)player.transform.position));
        dodger.transform.position = Vector3.up * 25f;
        Physics2D.SyncTransforms();
        var receiver = player.GetComponent<MageMovementEffectTestReceiver>();
        for (int i = 0; i < count; i++)
        {
            if (i + 1 < count)
                Invoke(mage, "AdvanceCircles", now + .7501d + i * .2001d);
            var positions = CirclePositions(mage);
            for (int j = 0; j < i; j++)
                Assert.That(Vector2.Distance(positions[i], positions[j]), Is.GreaterThan(3.3f));
            double deadline = now + .9d + i * .2d;
            player.transform.position = positions[i];
            Physics2D.SyncTransforms();
            Invoke(mage, "AdvanceCircles", deadline - .01d);
            Assert.That(mage.IsExecuting, Is.True);
            Assert.That(receiver.CurrentHealth, Is.EqualTo(100 - i * 24));
            Invoke(mage, "AdvanceCircles", deadline + .01d);
            Invoke(mage, "AdvanceCircles", deadline + .02d);
            Assert.That(receiver.CurrentHealth, Is.EqualTo(100 - (i + 1) * 24));
        }
        Assert.That(mage.IsExecuting, Is.False);
        Assert.That(dodger.GetComponent<MageMovementEffectTestReceiver>().CurrentHealth, Is.EqualTo(100));
        Assert.That(turret.GetComponent<MageMovementEffectTestReceiver>().CurrentHealth, Is.EqualTo(100));
        Assert.That(receiver.RootRequests, Is.Zero);
    }

    [TestCase(11)]
    [TestCase(12)]
    [TestCase(13)]
    [TestCase(14)]
    [TestCase(15)]
    public void Circles_CheckpointDoesNotRepeatConsumedBlast(int version)
    {
        var mage = CreateMage(5f, out var player);
        double now = Time.timeAsDouble;
        Invoke(mage, "StartCircles", (Vector2)player.transform.position, now - .95d);
        Invoke(mage, "AdvanceCircles", now - .1999d);
        var positions = CirclePositions(mage);
        Invoke(mage, "AdvanceCircles", now);
        var receiver = player.GetComponent<MageMovementEffectTestReceiver>();
        Assert.That(receiver.CurrentHealth, Is.EqualTo(76));
        object saved = mage.GetType().GetMethod("CaptureSpells", HiddenInstance).Invoke(mage, null);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        if (version <= 13)
        {
            writer.Write(0d);
            writer.Write(0);
            writer.Write(0d);
            if (version == 13)
            {
                writer.Write((byte)0);
                writer.Write(0d);
            }
            if (version >= 12)
            {
                System.Array.Resize(ref positions, 3);
                const int oldSeed = 81352731;
                writer.Write(positions.Length);
                writer.Write(positions[0].x);
                writer.Write(positions[0].y);
                writer.Write(oldSeed);
                writer.Write(1);
                writer.Write(.95d);
                var radial = typeof(BossSkillNetworkView).Assembly.GetType("GroundStrikeLayout", true)
                    .GetMethod("GetRadialStrikeCenter", BindingFlags.Static | BindingFlags.NonPublic);
                for (int i = 1; i < positions.Length; i++)
                    positions[i] = (Vector2)radial.Invoke(null, new object[] { positions[0], 1.65f, positions.Length, oldSeed, i });
            }
        }
        else
        {
            saved.GetType().GetMethod("Write", HiddenInstance).Invoke(saved, new object[] { writer });
            if (version == 14)
            {
                // v14에는 전환 시간 뒤의 마력 폭풍 대기시간이 없다.
                const int offset = sizeof(double) * 3 + sizeof(int) + sizeof(byte);
                byte[] data = stream.ToArray();
                stream.SetLength(offset);
                stream.Position = offset;
                writer.Write(data, offset + sizeof(double), data.Length - offset - sizeof(double));
            }
        }
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var restored = saved.GetType().GetMethod("Read", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { reader, version });
        Assert.That(stream.Position, Is.EqualTo(stream.Length));
        Invoke(mage, "OnDisable");
        Invoke(mage, "RestoreSpells", restored);
        if (version >= 12) Assert.That(CirclePositions(mage), Is.EqualTo(positions));
        Invoke(mage, "AdvanceCircles", now + .05d);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(76));
        Assert.That(mage.IsExecuting, Is.EqualTo(version >= 12));
        if (version == 11) return;
        player.transform.position = positions[1];
        Physics2D.SyncTransforms();
        Invoke(mage, "AdvanceCircles", now + .16d);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(52));
    }

    [Test]
    public void Circles_CaptureBeforeAfterglowCleanupDoesNotRepeatDamage()
    {
        var mage = CreateMage(5f, out var player);
        double now = Time.timeAsDouble;
        Invoke(mage, "StartCircles", (Vector2)player.transform.position, now - 3d);
        AnnounceRemainingCircles(mage, now - 3d);
        int count = CirclePositions(mage).Length;
        Invoke(mage, "AdvanceCircles", now - 3d + .91d + (count - 1) * .2d);
        var saved = mage.GetType().GetMethod("CaptureSpells", HiddenInstance).Invoke(mage, null);
        Invoke(mage, "RestoreSpells", saved);
        Invoke(mage, "AdvanceCircles", now + .01d);
        Assert.That(CirclePositions(mage), Is.Empty);
        Assert.That(player.GetComponent<MageMovementEffectTestReceiver>().CurrentHealth, Is.EqualTo(76));
    }

    [Test]
    public void Circles_UseTheSameClockForRuneChargeImpactAndFade()
    {
        var mage = CreateMage(5f, out var player);
        var frames = (Sprite[])mage.GetType().GetField("circleFrames", HiddenInstance).GetValue(mage);
        Assert.That(frames.Length, Is.EqualTo(49));
        for (int i = 0; i < frames.Length; i++)
        {
            Assert.That(frames[i], Is.Not.Null);
            Assert.That(frames[i].rect, Is.EqualTo(new Rect(i % 7 * 128, (6 - i / 7) * 128, 128, 128)));
            Assert.That(frames[i].bounds.size.x, Is.EqualTo(5.36f).Within(.001f));
        }

        Invoke(mage, "StartCircles", (Vector2)player.transform.position, 0d);
        Invoke(mage, "DrawCircles");
        var visual = (MonoBehaviour)mage.GetType().GetField("_circleVisual", HiddenInstance).GetValue(mage);
        var cast = mage.GetType().GetField("_circles", HiddenInstance).GetValue(mage);
        var runes = visual.GetComponentsInChildren<SpriteRenderer>();
        Invoke(visual, "Draw", cast, .01d);
        Assert.That(runes.Count(r => r.enabled), Is.EqualTo(1));
        Assert.That(runes[0].sprite, Is.SameAs(frames[0]));
        Invoke(mage, "AdvanceCircles", .7501d);
        cast = mage.GetType().GetField("_circles", HiddenInstance).GetValue(mage);
        Invoke(visual, "Draw", cast, .7501d);
        Assert.That(runes.Count(r => r.enabled), Is.EqualTo(2));
        Assert.That(runes[1].sprite, Is.SameAs(frames[0]));
        Invoke(visual, "Draw", cast, .89d);
        Assert.That(runes[0].sprite, Is.SameAs(frames[20]));
        Invoke(visual, "Draw", cast, .9d);
        Assert.That(runes[0].sprite, Is.SameAs(frames[21]));
        Assert.That(runes[1].sprite, Is.Not.SameAs(frames[21]));
        Invoke(visual, "Draw", cast, 1.101d);
        Assert.That(runes[0].sprite, Is.SameAs(frames[31]));
        Assert.That(runes[1].sprite, Is.SameAs(frames[21]));
        Invoke(visual, "Draw", cast, 1.445d);
        Assert.That(runes[0].sprite, Is.SameAs(frames[48]));
        Invoke(visual, "Draw", cast, 1.46d);
        Assert.That(runes[0].enabled, Is.False);
        Assert.That(runes[1].enabled, Is.True);
        Invoke(mage, "OnDisable");
        Assert.That(runes.Any(r => r.enabled), Is.False);
    }

    [Test]
    public void Circles_OnDisableClearsWarningsAndPendingDamage()
    {
        var mage = CreateMage(5f, out var player);
        double now = Time.timeAsDouble;
        Invoke(mage, "StartCircles", (Vector2)player.transform.position, now);
        Invoke(mage, "DrawCircles");
        var warning = mage.transform.Find("Mage Magic Circles").GetComponent<MeshRenderer>();
        Assert.That(warning.enabled, Is.True);
        Invoke(mage, "OnDisable");
        Invoke(mage, "AdvanceCircles", now + 3d);
        Assert.That(warning.enabled, Is.False);
        Assert.That(mage.IsExecuting, Is.False);
        Assert.That(player.GetComponent<MageMovementEffectTestReceiver>().CurrentHealth, Is.EqualTo(100));
    }

    private static void AnnounceRemainingCircles(GoblinMageBossAbility mage, double start)
    {
        for (int i = 1; i < 5; i++)
            Invoke(mage, "AdvanceCircles", start + .55d + i * .2001d);
    }

    private static Vector2[] CirclePositions(GoblinMageBossAbility mage)
    {
        object cast = mage.GetType().GetField("_circles", HiddenInstance).GetValue(mage);
        int count = (int)cast.GetType().GetProperty("Announced", HiddenInstance).GetValue(cast);
        var position = cast.GetType().GetMethod("Position", HiddenInstance);
        return Enumerable.Range(0, count).Select(i => (Vector2)position.Invoke(cast, new object[] { i })).ToArray();
    }

    [Test]
    public void Orbit_GrowsNextOrbWithoutTintOrFlash()
    {
        var mage = CreateMage(5f, out _);
        Invoke(mage, "StartOrbit", Time.timeAsDouble - .8d);
        Invoke(mage, "LateUpdate");
        var orbs = mage.GetComponentsInChildren<SpriteRenderer>()
            .Where(sprite => sprite.name == "Orbiting Arcane Orb").ToArray();
        Assert.That(mage.transform.Find("Arcane Flash"), Is.Null);
        Assert.That(orbs.Length, Is.EqualTo(4));
        Assert.That(orbs.All(orb => orb.color == Color.white), Is.True);
        Assert.That(orbs[0].transform.localScale.x, Is.GreaterThan(orbs[1].transform.localScale.x));
    }

    [TestCase(4, .12d)]
    [TestCase(4, .8d)]
    [TestCase(6, .8d)]
    [TestCase(10, 1.1d)]
    public void Orbit_OrbsFaceTheirMotionAndPassBehindTheMage(int count, double elapsed)
    {
        var mage = CreateMage(5f, out _);
        var body = mage.GetComponent<SpriteRenderer>();
        double now = Time.timeAsDouble;
        if (count == 6)
        {
            SetHealth(mage, 1000);
            Invoke(mage, "UpdateEnrage", now - 1.3d);
            Invoke(mage, "UpdateEnrage", now);
        }
        string start = count == 10 ? "StartStorm" : "StartOrbit";
        Invoke(mage, start, now - elapsed);
        Invoke(mage, "DrawOrbit");
        var orbs = mage.GetComponentsInChildren<SpriteRenderer>()
            .Where(sprite => sprite.enabled && sprite.name == "Orbiting Arcane Orb").ToArray();
        Assert.That(orbs.Length, Is.EqualTo(count));
        var positions = orbs.Select(orb => orb.transform.position).ToArray();
        var headings = orbs.Select(orb => orb.transform.right).ToArray();

        Invoke(mage, start, now - elapsed - .01d);
        Invoke(mage, "DrawOrbit");
        for (int i = 0; i < count; i++)
        {
            Vector3 movement = orbs[i].transform.position - positions[i];
            Assert.That(Vector3.Dot(headings[i], movement.normalized), Is.GreaterThan(.999f), $"Orb {i}");
            bool behind = orbs[i].transform.position.y > mage.transform.position.y + 1.55f;
            Assert.That(orbs[i].sortingLayerID, Is.EqualTo(body.sortingLayerID));
            Assert.That(orbs[i].sortingOrder, Is.EqualTo(body.sortingOrder + (behind ? -1 : 1)), $"Orb {i}");
        }
    }

    [Test]
    public void Orbit_SameOrbMovesFromFrontToBackDuringStorm()
    {
        var mage = CreateMage(5f, out _);
        var body = mage.GetComponent<SpriteRenderer>();
        double now = Time.timeAsDouble;
        Invoke(mage, "StartStorm", now - .7d);
        Invoke(mage, "DrawOrbit");
        var orb = mage.GetComponentsInChildren<SpriteRenderer>()
            .Where(sprite => sprite.name == "Orbiting Arcane Orb").ElementAt(4);
        Assert.That(orb.sortingOrder, Is.GreaterThan(body.sortingOrder));

        Invoke(mage, "StartStorm", now - 1.05d);
        Invoke(mage, "DrawOrbit");
        Assert.That(orb.sortingOrder, Is.LessThan(body.sortingOrder));
    }

    [Test]
    public void Orbit_ReaimsWithoutLockingTheNextSingleShot()
    {
        var mage = CreateMage(5f, out var target);
        Assert.That(mage.TryUse(), Is.True);
        mage.OnProjectileFireAnimationEvent();
        mage.OnProjectileAttackAnimationFinished();
        Assert.That(mage.IsExecuting, Is.False);
        Invoke(mage, "DrawOrbit");
        var visuals = mage.GetComponentsInChildren<SpriteRenderer>()
            .Where(sprite => sprite.name == "Orbiting Arcane Orb").ToArray();
        Assert.That(visuals.Length, Is.EqualTo(4));
        Assert.That(visuals.All(orb => orb.enabled && orb.sprite != null && !orb.GetComponent<Collider2D>()), Is.True);
        var initial = Shots().Single();
        double now = Time.timeAsDouble;
        Invoke(mage, "AdvanceOrbit", now + .8d);
        Assert.That(Shots().Length, Is.EqualTo(1));
        target.transform.position = Vector3.up * 5f;
        Invoke(mage, "AdvanceOrbit", now + .91d);
        var shot = Shots().Single(s => s != initial);
        Assert.That(Vector2.Angle(shot.linearVelocity, (Vector2)target.transform.position - shot.position),
            Is.LessThan(.1f));
        Invoke(shot.GetComponent<ArcaneOrbProjectile>(), "OnHit", target);
        var receiver = target.GetComponent<MageMovementEffectTestReceiver>();
        Assert.That(receiver.CurrentHealth, Is.EqualTo(88));
        Assert.That(receiver.RootRequests, Is.Zero);
        typeof(EnemyAbility).GetMethod("ResetCooldown", HiddenInstance).Invoke(mage, null);
        Assert.That(mage.TryUse(), Is.True);
        mage.OnProjectileFireAnimationEvent();
        Assert.That(Shots().Length, Is.EqualTo(3));
        Invoke(mage, "DrawOrbit");
        Assert.That(visuals.Count(orb => orb.enabled), Is.EqualTo(3));
    }

    [TestCase(4, .4d)]
    [TestCase(6, .28d)]
    [TestCase(10, 0d)]
    public void Orbit_LeadsOnlySelectedShotsAndKeepsStormDirect(int count, double interval)
    {
        var mage = CreateMage(10f, out var player);
        var body = player.gameObject.AddComponent<Rigidbody2D>();
        body.linearVelocity = Vector2.up * 12f;
        if (count > 4)
        {
            SetHealth(mage, 1000);
            Invoke(mage, "UpdateEnrage", 0d);
            Invoke(mage, "UpdateEnrage", 1.3d);
            Invoke(mage, "ClearOrbit");
        }
        Invoke(mage, count == 10 ? "StartStorm" : "StartOrbit", 2d);
        for (int i = 0; i < count; i++)
        {
            var previous = Shots();
            Invoke(mage, "AdvanceOrbit", count == 10 ? 2.001d + StormShotTimes[i] : 2.901d + i * interval);
            var shot = Shots().Except(previous).Single();
            bool leads = (count == 4 && i is 1 or 3) || (count == 6 && i is 1 or 4);
            float crossingTime = (body.position.x - shot.position.x) / shot.linearVelocity.x;
            Assert.That(crossingTime, Is.InRange(.01f, 1.5f));
            float expectedY = body.position.y + (leads ? body.linearVelocity.y * crossingTime : 0f);
            Assert.That(shot.position.y + shot.linearVelocity.y * crossingTime,
                Is.EqualTo(expectedY).Within(.01f), $"Orb {i + 1}");
        }
    }

    [Test]
    public void Orbit_LimitsLeadAgainstDistantRunners()
    {
        var mage = CreateMage(15f, out var player);
        var body = player.gameObject.AddComponent<Rigidbody2D>();
        body.linearVelocity = Vector2.up * 17f;
        Invoke(mage, "StartOrbit", 0d);
        Invoke(mage, "AdvanceOrbit", .901d);
        var first = Shots().Single();
        Invoke(mage, "AdvanceOrbit", 1.301d);
        var second = Shots().Single(shot => shot != first);
        Vector2 expected = body.position + Vector2.up * 12f - second.position;
        Assert.That(Vector2.Angle(expected, second.linearVelocity), Is.LessThan(.1f));
    }

    [Test]
    public void Orbit_RestoresOnlyRemainingShots()
    {
        var mage = CreateMage(5f, out _);
        var type = typeof(GoblinMageBossAbility);
        double now = Time.timeAsDouble;
        Invoke(mage, "StartOrbit", now - .91d);
        Invoke(mage, "AdvanceOrbit", now);
        Invoke(mage, "DrawOrbit");
        var visuals = mage.GetComponentsInChildren<SpriteRenderer>()
            .Where(sprite => sprite.name == "Orbiting Arcane Orb").ToArray();
        var saved = type.GetMethod("CaptureSpells", HiddenInstance).Invoke(mage, null);
        Invoke(mage, "OnDisable");
        Assert.That(visuals.Any(orb => orb.enabled), Is.False);
        Invoke(mage, "RestoreSpells", saved);
        int before = Shots().Length;
        Invoke(mage, "AdvanceOrbit", now + .3d);
        Assert.That(Shots().Length, Is.EqualTo(before));
        for (int i = 1; i <= 4; i++)
            Invoke(mage, "AdvanceOrbit", now + i * .4d);
        Assert.That(Shots().Length, Is.EqualTo(before + 3));
        Invoke(mage, "DrawOrbit");
        Assert.That(visuals.Any(orb => orb.enabled), Is.False);
    }

    [Test]
    public void Orbit_CancelsOnLosingPlayer()
    {
        var mage = CreateMage(5f, out _);
        Invoke(mage, "StartOrbit", Time.timeAsDouble);
        mage.GetComponent<EnemyTargeting>().SetTarget(null);
        Invoke(mage, "AdvanceOrbit", Time.timeAsDouble + 1d);
        Invoke(mage, "DrawOrbit");
        Assert.That(Shots(), Is.Empty);
        Assert.That(mage.transform.Find("Orbiting Arcane Orb"), Is.Null);
    }

    [TestCase(false)]
    [TestCase(true)]
    public void Blink_LeavesOneEnragedBlastWithoutDelayingTheVolley(bool enraged)
    {
        var mage = CreateMage(5f, out var player);
        double now = Time.timeAsDouble;
        if (enraged)
        {
            SetHealth(mage, 1000);
            Invoke(mage, "UpdateEnrage", now - 1.3d);
            Invoke(mage, "UpdateEnrage", now);
            Invoke(mage, "ClearOrbit");
        }
        Vector3 previous = player.transform.position;
        mage.transform.position = Vector3.left * 4f;
        Physics2D.SyncTransforms();
        Invoke(mage, "FinishBlink", previous, (Vector2)player.transform.position, now);
        if (enraged)
        {
            Invoke(mage, "LateUpdate");
            var ghost = mage.transform.Find("Mage Enrage/Mage Blink Departure").GetComponent<SpriteRenderer>();
            Assert.That(ghost.enabled, Is.True);
            Assert.That(Vector2.Distance(ghost.transform.position, previous), Is.LessThan(.00001f));
            Assert.That(ghost.sprite.name, Is.EqualTo("GoblinMageBlink_0"));
        }
        Assert.That(mage.TryUse(), Is.True);
        mage.OnProjectileFireAnimationEvent();
        Assert.That(Shots().Length, Is.EqualTo(3));
        if (!enraged)
        {
            Assert.That(CirclePositions(mage), Is.Empty);
            return;
        }

        Assert.That(CirclePositions(mage).Single(), Is.EqualTo((Vector2)previous));
        var receiver = player.GetComponent<MageMovementEffectTestReceiver>();
        Invoke(mage, "AdvanceCircles", now + .74d);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(100));
        Invoke(mage, "AdvanceCircles", now + .76d);
        Invoke(mage, "AdvanceCircles", now + .9d);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(76));
    }

    [Test]
    public void Blink_RestoresPendingBlastOnceAndKeepsItsWorldPosition()
    {
        var mage = CreateMage(5f, out var player);
        double now = Time.timeAsDouble;
        SetHealth(mage, 1000);
        Invoke(mage, "UpdateEnrage", now - 1.3d);
        Invoke(mage, "UpdateEnrage", now);
        Invoke(mage, "ClearOrbit");
        Invoke(mage, "FinishBlink", player.transform.position, (Vector2)player.transform.position, now - .4d);
        RoundTripSpells(mage);
        mage.transform.position = Vector3.left * 7f;
        Physics2D.SyncTransforms();
        Assert.That(CirclePositions(mage).Single(), Is.EqualTo((Vector2)player.transform.position));
        var receiver = player.GetComponent<MageMovementEffectTestReceiver>();
        Invoke(mage, "AdvanceCircles", now + .3d);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(100));
        Invoke(mage, "AdvanceCircles", now + .4d);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(76));
        RoundTripSpells(mage);
        Invoke(mage, "AdvanceCircles", now + 1d);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(76));
    }

    [TestCase("stormFrames", "GoblinMageStorm", 19)]
    [TestCase("blinkFrames", "GoblinMageBlink", 6)]
    public void Mage_PrefabUsesFourOrderedRowsOfFrames(string property, string sheet, int columns)
    {
        var mage = CreateMage(5f, out _);
        using var serialized = new SerializedObject(mage);
        var frames = serialized.FindProperty(property);
        Assert.That(frames.arraySize, Is.EqualTo(4 * columns));
        for (int i = 0; i < frames.arraySize; i++)
        {
            var sprite = frames.GetArrayElementAtIndex(i).objectReferenceValue as Sprite;
            Assert.That(sprite, Is.Not.Null, $"{property}[{i}]");
            Assert.That(sprite.name, Is.EqualTo($"{sheet}_{i}"));
            Assert.That(sprite.rect, Is.EqualTo(new Rect(i % columns * 128, (3 - i / columns) * 128, 128, 128)));
        }
    }

    [TestCase(0f, -5f, 0)]
    [TestCase(-5f, 0f, 1)]
    [TestCase(5f, 0f, 2)]
    [TestCase(0f, 5f, 3)]
    public void Storm_LiftsTheFacingSpriteWithoutMovingTheRoot(float x, float y, int row)
    {
        var mage = CreateMage(5f, out var player);
        Vector3 start = mage.transform.position;
        player.transform.position = start + new Vector3(x, y, 0f);
        Physics2D.SyncTransforms();
        double now = Time.timeAsDouble;
        SetHealth(mage, 1000);
        Invoke(mage, "UpdateEnrage", now - 1.3d);
        Invoke(mage, "UpdateEnrage", now);
        Invoke(mage, "ClearOrbit");
        Invoke(mage, "StartStorm", now - 1.31d);
        var shadow = mage.transform.Find("Shadow");
        Vector3 shadowScale = shadow.localScale;
        Invoke(mage, "LateUpdate");
        var lifted = mage.transform.Find("Mage Enrage/Mage Lift").GetComponent<SpriteRenderer>();
        Assert.That(lifted.sprite.name, Is.EqualTo($"GoblinMageStorm_{19 * row + 5}"));
        Assert.That(mage.transform.position, Is.EqualTo(start));
        Assert.That(shadow.localScale.x, Is.LessThan(shadowScale.x));
        Assert.That(mage.GetComponent<SpriteRenderer>().forceRenderingOff, Is.True);
        Invoke(mage, "OnDisable");
        Assert.That(shadow.localScale, Is.EqualTo(shadowScale));
        Assert.That(mage.GetComponent<SpriteRenderer>().forceRenderingOff, Is.False);
    }

    [Test]
    public void Storm_ChargesFiresTenShotsThenLocksTheFinalCircleAndRecovers()
    {
        var mage = CreateMage(5f, out var player);
        double now = Time.timeAsDouble;
        SetHealth(mage, 1000);
        Invoke(mage, "UpdateEnrage", now - 1.3d);
        Invoke(mage, "UpdateEnrage", now);
        Invoke(mage, "ClearOrbit");
        typeof(GoblinMageBossAbility).GetField("_stormReadyAt", HiddenInstance).SetValue(mage, now);
        Assert.That(mage.TryUse(), Is.True);
        Invoke(mage, "AdvanceOrbit", now + 1.19d);
        Assert.That(Shots(), Is.Empty);
        for (int i = 0; i < 10; i++)
        {
            Invoke(mage, "AdvanceOrbit", now + StormShotTimes[i] - .001d);
            Assert.That(Shots().Length, Is.EqualTo(i));
            Invoke(mage, "AdvanceOrbit", now + StormShotTimes[i] + .001d);
            Assert.That(Shots().Length, Is.EqualTo(i + 1));
        }
        Invoke(mage, "AdvanceStorm", now + 3.21d);
        var centers = CirclePositions(mage);
        Assert.That(centers.Length, Is.EqualTo(5));
        Vector2 center = player.transform.position;
        Assert.That(centers[4], Is.EqualTo(center));
        Assert.That(centers[3], Is.EqualTo(center + Vector2.left * 6.5f));
        Assert.That(centers[0], Is.EqualTo(center + Vector2.right * 6.5f));
        var outside = CreateTarget(center.x);
        outside.transform.position = center + Vector2.up * 4.01f;
        player.transform.position = center + Vector2.up * 3.99f;
        Physics2D.SyncTransforms();
        var receiver = player.GetComponent<MageMovementEffectTestReceiver>();
        Invoke(mage, "AdvanceCircles", now + 4d);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(100));
        Invoke(mage, "AdvanceCircles", now + 4.02d);
        Invoke(mage, "AdvanceCircles", now + 4.03d);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(64));
        Assert.That(outside.GetComponent<MageMovementEffectTestReceiver>().CurrentHealth, Is.EqualTo(100));
        Invoke(mage, "AdvanceStorm", now + 5.5d);
        Assert.That(mage.IsExecuting, Is.True);
        Invoke(mage, "AdvanceStorm", now + 5.52d);
        Assert.That(mage.IsExecuting, Is.False);
    }

    [Test]
    public void Storm_BlastsFourDirectionsBeforeTheCenterAndLeavesDiagonalsOpen()
    {
        var mage = CreateMage(5f, out var player);
        var body = player.gameObject.AddComponent<Rigidbody2D>();
        body.linearVelocity = Vector2.up * 17f;
        Vector2 center = player.transform.position;
        double now = Time.timeAsDouble + 3.21d;
        Invoke(mage, "StartStorm", Time.timeAsDouble);
        Invoke(mage, "ClearOrbit");
        Invoke(mage, "AdvanceStorm", now);
        var centers = CirclePositions(mage);
        Assert.That(centers, Is.EqualTo(new[] { center + Vector2.up * 9.5f, center + Vector2.left * 9.5f,
            center + Vector2.right * 9.5f, center + Vector2.down * 9.5f, center }));

        Invoke(mage, "DrawCircles");
        var visual = mage.transform.Find("Mage Magic Circles");
        var runes = visual.GetComponentsInChildren<SpriteRenderer>();
        Assert.That(runes.Count(r => r.enabled), Is.EqualTo(5));
        for (int i = 0; i < centers.Length; i++)
        {
            Assert.That(Vector2.Distance(runes[i].transform.position, centers[i]), Is.LessThan(.001f));
            Assert.That(runes[i].transform.localScale.x, Is.EqualTo(i == 4 ? 4f / 1.65f : 1f).Within(.001f));
        }
        var cast = mage.GetType().GetField("_circles", HiddenInstance).GetValue(mage);
        var frames = (Sprite[])mage.GetType().GetField("circleFrames", HiddenInstance).GetValue(mage);
        var circleVisual = (MonoBehaviour)mage.GetType().GetField("_circleVisual", HiddenInstance).GetValue(mage);
        Invoke(circleVisual, "Draw", cast, now + .601d);
        Assert.That(runes.Take(4).All(r => r.sprite == frames[21]), Is.True);
        Assert.That(runes[4].sprite, Is.Not.SameAs(frames[21]));
        Invoke(circleVisual, "Draw", cast, now + .801d);
        Assert.That(runes[4].sprite, Is.SameAs(frames[21]));

        var runners = centers.Take(4).Select(position =>
        {
            var runner = CreateTarget(0f);
            runner.transform.position = position;
            return runner.GetComponent<MageMovementEffectTestReceiver>();
        }).ToArray();
        var outside = CreateTarget(0f);
        outside.transform.position = centers[0] + Vector2.right * 2.5f;
        player.transform.position = center + new Vector2(1f, -1f).normalized * 9.5f;
        Physics2D.SyncTransforms();
        Invoke(mage, "AdvanceCircles", now + .59d);
        Assert.That(runners.All(r => r.CurrentHealth == 100), Is.True);
        Invoke(mage, "AdvanceCircles", now + .61d);
        Assert.That(runners.All(r => r.CurrentHealth == 76), Is.True);
        Invoke(mage, "AdvanceCircles", now + .81d);
        Assert.That(runners.All(r => r.CurrentHealth == 76), Is.True);
        Assert.That(player.GetComponent<MageMovementEffectTestReceiver>().CurrentHealth, Is.EqualTo(100));
        Assert.That(outside.GetComponent<MageMovementEffectTestReceiver>().CurrentHealth, Is.EqualTo(100));
        Assert.That(CirclePositions(mage), Is.EqualTo(centers));
    }

    private static void SetHealth(GoblinMageBossAbility mage, int hp)
    {
        var health = new SerializedObject(mage.GetComponent<EnemyHealth>());
        health.FindProperty("currentHealth").intValue = hp;
        health.ApplyModifiedPropertiesWithoutUndo();
    }

    private static void RoundTripSpells(GoblinMageBossAbility mage)
    {
        object saved = mage.GetType().GetMethod("CaptureSpells", HiddenInstance).Invoke(mage, null);
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        saved.GetType().GetMethod("Write", HiddenInstance).Invoke(saved, new object[] { writer });
        stream.Position = 0;
        using var reader = new BinaryReader(stream);
        var restored = saved.GetType().GetMethod("Read", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[] { reader, 15 });
        Assert.That(stream.Position, Is.EqualTo(stream.Length));
        Invoke(mage, "OnDisable");
        Invoke(mage, "RestoreSpells", restored);
    }

    [Test]
    public void Enrage_FinishesTheQueuedShotWithoutStartingAnotherOrbit()
    {
        var mage = CreateMage(5f, out _);
        var health = mage.GetComponent<EnemyHealth>();
        health.Initialize();
        Invoke(mage, "OnEnable");
        Assert.That(mage.TryUse(), Is.True);
        health.TakeDamage(1000);
        health.Heal(100);
        Invoke(mage, "Update");
        mage.OnProjectileFireAnimationEvent();
        mage.OnProjectileAttackAnimationFinished();
        Assert.That(Shots().Single().linearVelocity.magnitude, Is.EqualTo(21f).Within(.01f));
        Invoke(mage, "Update");
        Invoke(mage, "LateUpdate");
        Assert.That(mage.transform.Find("Orbiting Arcane Orb"), Is.Null);
        Assert.That(mage.transform.Find("Mage Enrage").gameObject.activeSelf, Is.True);
        Assert.That(mage.IsExecuting, Is.True);
        health.TakeDamage(20);
        Assert.That(health.CurrentHealth, Is.EqualTo(1080));
    }

    [Test]
    public void Enrage_FinishesOrdinaryOrbsBeforeTransitionAndSkipsSummonAgainstTurrets()
    {
        var mage = CreateMage(5f, out var target);
        double now = Time.timeAsDouble;
        Invoke(mage, "StartOrbit", now);
        SetHealth(mage, 700);
        Invoke(mage, "UpdateEnrage", now);
        for (int i = 0; i < 4; i++)
        {
            Invoke(mage, "UpdateEnrage", now + .91d + i * .4d);
            Invoke(mage, "AdvanceOrbit", now + .91d + i * .4d);
        }
        Assert.That(Shots().Length, Is.EqualTo(4));
        Assert.That(Shots().All(s => Mathf.Abs(s.linearVelocity.magnitude - 21f) < .01f), Is.True);
        target.SetTargetType(TargetType.Turret);
        Invoke(mage, "UpdateEnrage", now + 2.2d);
        Invoke(mage, "UpdateEnrage", now + 3.5d);
        Assert.That(mage.TryUse(), Is.True);
        mage.OnProjectileFireAnimationEvent();
        Invoke(mage, "AdvanceOrbit", now + 6d);
        Assert.That(Shots().Length, Is.EqualTo(5));
        Assert.That(Shots().Count(s => Mathf.Abs(s.linearVelocity.magnitude - 24f) < .01f), Is.EqualTo(1));
    }

    [Test]
    public void Enrage_WaitsForTheLastBlastAndPersistsThroughHealing()
    {
        var mage = CreateMage(5f, out var target);
        double now = Time.timeAsDouble;
        SetHealth(mage, 1001);
        Invoke(mage, "UpdateEnrage", now);
        Assert.That(mage.IsExecuting, Is.False);
        Invoke(mage, "StartCircles", (Vector2)target.transform.position, now);
        SetHealth(mage, 1000);
        Invoke(mage, "UpdateEnrage", now);
        SetHealth(mage, 1100);
        Invoke(mage, "AdvanceCircles", now + .8d);
        Assert.That(target.GetComponent<MageMovementEffectTestReceiver>().CurrentHealth, Is.EqualTo(100));
        for (int i = 1; i < 4; i++)
            Invoke(mage, "AdvanceCircles", now + .8d + i * .2001d);
        Invoke(mage, "AdvanceCircles", now + 2.5d);
        Assert.That(target.GetComponent<MageMovementEffectTestReceiver>().CurrentHealth, Is.EqualTo(76));
        Invoke(mage, "UpdateEnrage", now + 2.5d);
        Assert.That(mage.TryUse(), Is.False);
        Invoke(mage, "UpdateEnrage", now + 3.69d);
        Assert.That(mage.IsExecuting, Is.True);
        Invoke(mage, "UpdateEnrage", now + 3.71d);
        Assert.That(mage.IsExecuting, Is.False);
        Assert.That(mage.GetComponent<EnemyMovement>().MoveSpeed, Is.EqualTo(8.5f));
        SetHealth(mage, 450);
        Invoke(mage, "UpdateEnrage", now + 4d);
        Assert.That(mage.IsExecuting, Is.False);
    }

    [Test]
    public void Enrage_RestoresSummoningAndOnlyFiresSixEmpoweredOrbs()
    {
        var mage = CreateMage(5f, out _);
        double now = Time.timeAsDouble;
        SetHealth(mage, 1000);
        Invoke(mage, "UpdateEnrage", now - 1d);
        Invoke(mage, "UpdateEnrage", now);
        mage.OnProjectileFireAnimationEvent();
        Assert.That(Shots(), Is.Empty);
        RoundTripSpells(mage);
        Invoke(mage, "LateUpdate");
        Assert.That(mage.GetComponentsInChildren<SpriteRenderer>()
            .Count(s => s.name == "Orbiting Arcane Orb" && s.enabled), Is.EqualTo(6));
        Invoke(mage, "UpdateEnrage", now + .19d);
        Assert.That(mage.IsExecuting, Is.True);
        Invoke(mage, "UpdateEnrage", now + .21d);
        Assert.That(mage.IsExecuting, Is.False);
        Invoke(mage, "AdvanceOrbit", now + .64d);
        Assert.That(Shots(), Is.Empty);
        for (int i = 0; i < 6; i++)
        {
            Invoke(mage, "AdvanceOrbit", now + .66d + i * .28d);
            Assert.That(Shots().Length, Is.EqualTo(i + 1));
        }
        Invoke(mage, "AdvanceOrbit", now + 3d);
        Assert.That(Shots().Length, Is.EqualTo(6));
        Assert.That(Shots().All(s => Mathf.Abs(s.linearVelocity.magnitude - 24f) < .01f), Is.True);
    }

    [Test]
    public void Enrage_UsesOneSingleThenSpreadAndFiveFasterCircles()
    {
        var mage = CreateMage(18f, out var target);
        double now = Time.timeAsDouble;
        Assert.That(mage.CheckCondition(), Is.False);
        SetHealth(mage, 799);
        Invoke(mage, "UpdateEnrage", now - 1.3d);
        Invoke(mage, "UpdateEnrage", now);
        Assert.That(mage.TryUse(), Is.True);
        mage.OnProjectileFireAnimationEvent();
        mage.OnProjectileAttackAnimationFinished();
        Assert.That(Shots().Length, Is.EqualTo(1));
        Assert.That((float)mage.GetType().GetProperty("AttackCooldown", HiddenInstance).GetValue(mage),
            Is.EqualTo(1.15f));
        typeof(EnemyAbility).GetMethod("ResetCooldown", HiddenInstance).Invoke(mage, null);
        Assert.That(mage.TryUse(), Is.True);
        mage.OnProjectileFireAnimationEvent();
        mage.OnProjectileAttackAnimationFinished();
        Assert.That(Shots().Length, Is.EqualTo(4));
        Assert.That(Shots().All(s => Mathf.Abs(s.linearVelocity.magnitude - 24f) < .01f), Is.True);
        Invoke(mage, "StartCircles", (Vector2)target.transform.position, now);
        Assert.That(CirclePositions(mage).Length, Is.EqualTo(1));
        RoundTripSpells(mage);
        var receiver = target.GetComponent<MageMovementEffectTestReceiver>();
        Invoke(mage, "AdvanceCircles", now + .6501d);
        Invoke(mage, "AdvanceCircles", now + .74d);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(100));
        Invoke(mage, "AdvanceCircles", now + .76d);
        Assert.That(receiver.CurrentHealth, Is.EqualTo(76));
        for (int i = 1; i < 4; i++)
            Invoke(mage, "AdvanceCircles", now + .6501d + i * .2001d);
        Assert.That(CirclePositions(mage).Length, Is.EqualTo(5));
    }

    [Test]
    public void Enrage_BlinkLeavesEmbersAtBothEndsWithoutMovingTheBody()
    {
        var mage = CreateMage(5f, out _);
        double now = Time.timeAsDouble;
        SetHealth(mage, 1000);
        Invoke(mage, "UpdateEnrage", now - 2d);
        Invoke(mage, "UpdateEnrage", now);
        Invoke(mage, "LateUpdate");
        mage.transform.position = Vector3.right * 8f;
        Invoke(mage, "LateUpdate");
        var embers = mage.GetComponentsInChildren<SpriteRenderer>()
            .Where(s => s.name == "Arcane Ember").ToArray();
        Assert.That(embers.Any(s => Mathf.Abs(s.transform.position.x) < .1f), Is.True);
        Assert.That(embers.Any(s => Mathf.Abs(s.transform.position.x - 8f) < .1f), Is.True);
        Assert.That(mage.GetComponent<SpriteRenderer>().forceRenderingOff, Is.False);
    }

    [Test]
    public void Enrage_DisableRestoresBodyAndCancelsTheTransition()
    {
        var mage = CreateMage(5f, out _);
        double now = Time.timeAsDouble;
        SetHealth(mage, 1000);
        Invoke(mage, "UpdateEnrage", now - .6d);
        Invoke(mage, "LateUpdate");
        Assert.That(mage.transform.position, Is.EqualTo(Vector3.zero));
        Assert.That(mage.GetComponent<SpriteRenderer>().forceRenderingOff, Is.True);
        Invoke(mage, "OnDisable");
        Assert.That(mage.GetComponent<SpriteRenderer>().forceRenderingOff, Is.False);
        Assert.That(mage.transform.Find("Mage Enrage").gameObject.activeSelf, Is.False);
        Assert.That(mage.GetComponent<EnemyMovement>().MoveSpeed, Is.EqualTo(7f));
    }

    private GoblinMageBossAbility CreateMage(float distance, out TargetableComponent player)
    {
        var mage = InstantiatePrefab("Boss/GoblinMageMidboss.prefab").GetComponent<GoblinMageBossAbility>();
        mage.transform.position = Vector3.zero;
        mage.GetComponent<Animator>().Rebind();
        Invoke(mage.GetComponent<EnemyAnimation>(), "Awake");
        Invoke(mage, "Awake");
        player = CreateTarget(distance);
        player.GetComponent<BoxCollider2D>().isTrigger = false;
        mage.GetComponent<EnemyTargeting>().SetTarget(player.transform);
        Physics2D.SyncTransforms();
        return mage;
    }

    private Rigidbody2D[] Shots() => _scene.GetRootGameObjects()
        .Where(obj => obj.GetComponent<ArcaneOrbProjectile>() != null)
        .Select(obj => obj.GetComponent<Rigidbody2D>()).ToArray();

    /// <summary>
    /// 실제 플레이어 수신자 하나로 메이지 영역에 진입했다가 이탈한 뒤 두 종류의 탄환에 맞습니다.
    /// 영역 감속만 해제되고 일반탄의 시간제 감속과 중간보스 탄의 속박이 함께 적용되는지 확인합니다.
    /// </summary>
    [Test]
    public void PlayerSlowEffects_ReceivesMageZoneAndBothProjectileTypes()
    {
        var player = new GameObject("Player") { layer = LayerMask.NameToLayer("PlayerHurtbox") };
        SceneManager.MoveGameObjectToScene(player, _scene);
        player.AddComponent<CircleCollider2D>().isTrigger = true;
        player.AddComponent<EnemyAbilityDamageReceiver>();
        var effects = player.AddComponent<PlayerSlowEffects>();
        var target = player.AddComponent<TargetableComponent>();
        target.SetTargetType(TargetType.Player);
        target.SetHealth(100, 100);

        Assert.That(target.GetComponentInParent<ISlowEffectReceiver>(), Is.SameAs(effects));
        Assert.That(target.GetComponentInParent<IMovementEffectReceiver>(), Is.SameAs(effects));

        var boss = InstantiatePrefab("Boss/GoblinMageMidboss.prefab").GetComponent<GoblinMageBossAbility>();
        Invoke(boss, "Awake");
        player.transform.position = Vector3.right * 6.8f;
        Physics2D.SyncTransforms();
        Invoke(boss, "FixedUpdate");
        Assert.That(effects.SpeedMultiplier, Is.EqualTo(0.85f));

        player.transform.position = Vector3.right * 7.2f;
        Physics2D.SyncTransforms();
        Invoke(boss, "FixedUpdate");
        Assert.That(effects.SpeedMultiplier, Is.EqualTo(1f));

        void Hit(string prefabName)
        {
            var shot = InstantiatePrefab($"Projectile/{prefabName}.prefab").GetComponent<ArcaneOrbProjectile>();
            shot.Initialize(12, Vector2.right, false);
            Invoke(shot, "OnHit", target);
        }

        Hit("GoblinMageProjectile");
        Assert.That(effects.SpeedMultiplier, Is.EqualTo(0.8f));
        Assert.That(effects.IsRooted, Is.False);
        Hit("GoblinMageMidbossProjectile");
        Assert.That(effects.IsRooted, Is.True);
        Assert.That(effects.SpeedMultiplier, Is.EqualTo(0.8f));
        Assert.That(effects.ActiveEffectCount, Is.EqualTo(1));
    }

    [TestCase("GoblinMageMidbossProjectile", false, true, 1, 0)]
    [TestCase("GoblinMageMidbossProjectile", true, true, 0, 0)]
    [TestCase("GoblinMageMidbossProjectile", false, false, 0, 0)]
    [TestCase("GoblinMageProjectile", false, true, 0, 1)]
    public void Projectile_RequestsTheEffectConfiguredForTheHit(string prefabName, bool suppressesSecondaryEffects,
        bool acceptsDamage, int expectedRoots, int expectedSlows)
    {
        var projectile = InstantiatePrefab($"Projectile/{prefabName}.prefab").GetComponent<ArcaneOrbProjectile>();
        TargetableComponent target = CreateTarget(1f);
        var receiver = target.GetComponent<MageMovementEffectTestReceiver>();
        receiver.AcceptsDamage = acceptsDamage;
        projectile.Initialize(12, Vector2.right, suppressesSecondaryEffects);
        Invoke(projectile, "OnHit", target);

        Assert.That(receiver.CurrentHealth, Is.EqualTo(acceptsDamage ? 88 : 100));
        Assert.That(receiver.RootRequests, Is.EqualTo(expectedRoots));
        Assert.That(receiver.TimedSlows, Is.EqualTo(expectedSlows));
        if (expectedRoots > 0)
        {
            Assert.That(receiver.RootSeconds, Is.EqualTo(0.5f));
            Assert.That(receiver.ImmunitySeconds, Is.EqualTo(2f));
        }
    }

    private GameObject InstantiatePrefab(string path)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(Prefabs + path);
        Assert.That(prefab, Is.Not.Null);
        return (GameObject)PrefabUtility.InstantiatePrefab(prefab, _scene);
    }

    private TargetableComponent CreateTarget(float x)
    {
        var obj = new GameObject("Player Test Receiver");
        SceneManager.MoveGameObjectToScene(obj, _scene);
        obj.transform.position = Vector3.right * x;
        obj.layer = LayerMask.NameToLayer("PlayerHurtbox");
        obj.AddComponent<BoxCollider2D>().isTrigger = true;
        obj.AddComponent<CircleCollider2D>().isTrigger = true;
        var feet = new GameObject("Feet") { layer = LayerMask.NameToLayer("PlayerFeetBox") };
        feet.transform.SetParent(obj.transform, false);
        var capsule = feet.AddComponent<CapsuleCollider2D>();
        capsule.direction = CapsuleDirection2D.Horizontal;
        capsule.size = new Vector2(1f, .4f);
        capsule.offset = Vector2.up * .085f;
        obj.AddComponent<MageMovementEffectTestReceiver>();
        var target = obj.AddComponent<TargetableComponent>();
        target.SetTargetType(TargetType.Player);
        target.SetHealth(100, 100);
        return target;
    }

    private static void Invoke(MonoBehaviour component, string method, params object[] arguments) =>
        component.GetType().GetMethod(method, HiddenInstance).Invoke(component, arguments);
}

public sealed class MageMovementEffectTestReceiver : MonoBehaviour, IMovementEffectReceiver, IDamageableTarget
{
    public int AreaSets { get; private set; }
    public int AreaClears { get; private set; }
    public int LastSourceId { get; private set; }
    public float LastSpeedMultiplier { get; private set; }
    public int TimedSlows { get; private set; }
    public int RootRequests { get; private set; }
    public float RootSeconds { get; private set; }
    public float ImmunitySeconds { get; private set; }
    public bool AcceptsDamage { get; set; } = true;
    public int CurrentHealth { get; private set; } = 100;
    public int MaxHealth => 100;
    public bool IsDestroyed => CurrentHealth <= 0;

    public void SetAreaSlow(int sourceId, float speedMultiplier)
    {
        AreaSets++;
        LastSourceId = sourceId;
        LastSpeedMultiplier = speedMultiplier;
    }

    public void ClearAreaSlow(int sourceId)
    {
        AreaClears++;
        LastSourceId = sourceId;
    }

    public bool TryApplyRoot(float durationSeconds, float immunityAfterRootSeconds)
    {
        RootRequests++;
        RootSeconds = durationSeconds;
        ImmunitySeconds = immunityAfterRootSeconds;
        return true;
    }

    public void ApplySlow(float speedMultiplier, float duration) => TimedSlows++;

    public bool ApplyDamage(int damage)
    {
        if (!AcceptsDamage)
            return false;
        CurrentHealth -= damage;
        return true;
    }
}
