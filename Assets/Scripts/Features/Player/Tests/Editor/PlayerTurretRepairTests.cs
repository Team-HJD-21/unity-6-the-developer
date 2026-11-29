using System;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Content;
using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.FieldTurrets.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

public sealed class PlayerTurretRepairTests
{
    private readonly List<Object> _objects = new();
    private static readonly Vector3 Origin = new(50000f, 50000f, 0f);
    private PlayerTurretRepair _repair;
    private PlayerInputHandler _input;
    private PlayerControlState _controls;
    private Rigidbody2D _body;
    private FieldTurretDefinition _definition;
    private float _timeScale;
    private bool _hasTimeScaleSnapshot;

    [SetUp]
    public void SetUp()
    {
        _timeScale = Time.timeScale;
        _hasTimeScaleSnapshot = true;
        Time.timeScale = 1f;
        // Use temporary objects away from the game map, like other EditMode
        // physics tests. Do not create/save/replace the user's open scenes.
        var player = Track(new GameObject("Hold repair test player"));
        player.transform.position = Origin;
        _body = player.AddComponent<Rigidbody2D>();
        _body.bodyType = RigidbodyType2D.Kinematic;
        _input = player.AddComponent<PlayerInputHandler>();
        _controls = player.AddComponent<PlayerControlState>();
        _repair = player.AddComponent<PlayerTurretRepair>();
        // EditMode tests explicitly initialize components; no gameplay Update is run.
        _definition = Track(ScriptableObject.CreateInstance<FieldTurretDefinition>());
        SetField(_definition, "_id", "hold-repair-" + Guid.NewGuid());
        SetField(_definition, "_maxHealth", 100);
    }

    [TearDown]
    public void TearDown()
    {
        try
        {
            foreach (Object value in _objects)
                if (value is RepairTestFieldTurret turret) FieldTurretInstanceRegistry.Unregister(turret);
            for (int i = _objects.Count - 1; i >= 0; i--)
                if (_objects[i] != null) Object.DestroyImmediate(_objects[i]);
        }
        finally
        {
            _objects.Clear();
            // Failed initialization/cleanup must never leave the project paused.
            // Restore only a value actually captured before this test changed it.
            if (_hasTimeScaleSnapshot) Time.timeScale = _timeScale;
            _hasTimeScaleSnapshot = false;
        }
    }

    [TestCase(100, 30)]
    [TestCase(100, 60)]
    [TestCase(200, 120)]
    public void StrikeRepairScalesWithMaximumHealthAndAccumulatesFractionalAmounts(int maximum, int ticks)
    {
        SetField(_definition, "_maxHealth", maximum);
        var turret = CreateTurret(maximum / 2);
        for (int i = 0; i < ticks; i++) Assert.That(Strike(interval: 1f / ticks), Is.True);
        Assert.That(turret.CurrentHealth, Is.EqualTo(maximum / 2 + maximum / 10));
    }

    [TestCase("input")]
    [TestCase("velocity")]
    [TestCase("position")]
    public void StrikeRepairStillWorksWhileMovingOrPushed(string movement)
    {
        var turret = CreateTurret(50);
        Assert.That(Strike(), Is.True);
        if (movement == "input") SetField(_input, "<MoveInput>k__BackingField", Vector2.right);
        if (movement == "velocity") _body.linearVelocity = Vector2.right;
        if (movement == "position") _repair.transform.position += Vector3.right * .1f;
        Assert.That(Strike(), Is.True);
        Assert.That(turret.CurrentHealth, Is.EqualTo(62));
    }

    [Test]
    public void EachStrikeRechecksRangeAndCanHitAgainAfterReturning()
    {
        var turret = CreateTurret(50);
        Assert.That(Strike(), Is.True);
        _repair.transform.position = Origin + new Vector3(10f, 0f);
        Assert.That(Strike(), Is.False);
        Assert.That(turret.CurrentHealth, Is.EqualTo(56));
        _repair.transform.position = Origin;
        Assert.That(Strike(), Is.True);
        Assert.That(turret.CurrentHealth, Is.EqualTo(62));
    }

    [Test]
    public void EachStrikeChoosesOnlyTheClosestDamagedTurretThatItTouches()
    {
        var first = CreateTurret(50, new Vector2(2f, 0f));
        Assert.That(Strike(), Is.True);
        var second = CreateTurret(40, Vector2.right);
        Assert.That(Strike(), Is.True);
        Assert.That(first.CurrentHealth, Is.EqualTo(56));
        Assert.That(second.CurrentHealth, Is.EqualTo(46));
    }

    [TestCase(false)]
    [TestCase(true)]
    public void InputLockOrPauseRejectsStrikesWithoutConsumingARepair(bool pause)
    {
        var turret = CreateTurret(50);
        Assert.That(Strike(), Is.True);
        if (pause) Time.timeScale = 0f;
        else _controls.SetInputBlocked(true);
        Assert.That(Strike(), Is.False);
        Time.timeScale = 1f;
        _controls.SetInputBlocked(false);
        Assert.That(turret.CurrentHealth, Is.EqualTo(56));
        Assert.That(Strike(), Is.True);
        Assert.That(turret.CurrentHealth, Is.EqualTo(62));
    }

    [Test]
    public void SolidObstacleBlocksRepairWhileTriggerDoesNot()
    {
        var turret = CreateTurret(50, new Vector2(2f, 0f));
        var obstacle = Track(new GameObject("Repair line of sight obstacle")).AddComponent<BoxCollider2D>();
        obstacle.transform.position = Origin + Vector3.right;
        obstacle.size = new Vector2(.2f, 1f);
        int ownerLayer=LayerMask.NameToLayer("PlayerFeetBox"), wallLayer=LayerMask.NameToLayer("WorldGeometry");
        _repair.gameObject.layer=ownerLayer;obstacle.gameObject.layer=wallLayer;
        bool ignored=Physics2D.GetIgnoreLayerCollision(ownerLayer,wallLayer);
        try
        {
            Physics2D.IgnoreLayerCollision(ownerLayer,wallLayer,false);Physics2D.SyncTransforms();
            Assert.That(Strike(), Is.False);
            Assert.That(turret.CurrentHealth, Is.EqualTo(50));
            obstacle.isTrigger = true;Physics2D.SyncTransforms();
            Assert.That(Strike(), Is.True);
            Assert.That(turret.CurrentHealth, Is.EqualTo(56));
        }
        finally{Physics2D.IgnoreLayerCollision(ownerLayer,wallLayer,ignored);}
    }

    [TestCase(0f, true)]
    [TestCase(30f, true)]
    [TestCase(90f, false)]
    [TestCase(180f, false)]
    public void StrikeChecksTheCurrentBarrelColliderRatherThanTheDistantTurretCenter(float rotation, bool hits)
    {
        var turret = CreateTurret(50, Vector2.right * 3.5f);
        turret.gameObject.AddComponent<BoxCollider2D>().size = Vector2.one * .5f;
        var barrel = new GameObject("Rotating repair test barrel");
        barrel.transform.SetParent(turret.transform, false);
        barrel.transform.localRotation = Quaternion.Euler(0, 0, rotation);
        var body = barrel.AddComponent<BoxCollider2D>();
        body.offset = Vector2.left * 1.5f;
        body.size = new Vector2(1f, .4f);
        Assert.That(Strike(), Is.EqualTo(hits));
        Assert.That(turret.CurrentHealth, Is.EqualTo(hits ? 56 : 50));
    }

    [TestCase(0f)]
    [TestCase(90f)]
    [TestCase(180f)]
    [TestCase(270f)]
    public void BodyRemainsRepairableFromEightApproachesAfterSmallPush(float barrelRotation)
    {
        var turret = CreateTurret(50, Vector2.zero);
        turret.gameObject.AddComponent<BoxCollider2D>().size = Vector2.one * .5f;
        var barrel = new GameObject("Approach test rotating barrel");
        barrel.transform.SetParent(turret.transform, false);
        barrel.transform.localRotation = Quaternion.Euler(0, 0, barrelRotation);
        var shape = barrel.AddComponent<BoxCollider2D>();
        shape.offset = Vector2.up * .7f;
        shape.size = new Vector2(.4f, 2);
        for (int i = 0; i < 8; i++)
        {
            Vector2 approach = Quaternion.Euler(0, 0, i * 45) * Vector2.right;
            _repair.transform.position = Origin + (Vector3)(approach * 2.15f);
            Assert.That(Strike(-approach), Is.True, $"Approach {i * 45}, barrel {barrelRotation}");
            Assert.That(turret.CurrentHealth, Is.EqualTo(50 + (i + 1) * 6));
        }
        _repair.transform.position = Origin + Vector3.right * 8;
        Assert.That(Strike(Vector2.left), Is.False, "A real range exit must still reject repair.");
    }

    [TestCase(1f, true)]
    [TestCase(3f, false)]
    [TestCase(-1f, false)]
    public void StrikeIgnoresLargeSensorAndUsesOnlyTheBodyInItsForwardRange(float bodyX, bool hits)
    {
        var turret = CreateTurret(50, Vector2.right * bodyX);
        turret.gameObject.AddComponent<BoxCollider2D>().size = Vector2.one * .5f;
        var sensor = turret.gameObject.AddComponent<CircleCollider2D>();
        sensor.isTrigger = true;
        sensor.radius = 10;
        Assert.That(Strike(), Is.EqualTo(hits));
        Assert.That(turret.CurrentHealth, Is.EqualTo(hits ? 56 : 50));
    }

    [Test]
    public void AddingPresenceWithoutAuthorityAfterAwakePreventsFurtherRepair()
    {
        var turret = CreateTurret(50);
        Assert.That(Strike(), Is.True);
        _repair.gameObject.AddComponent<PlayerMatchPresence>();
        Assert.That(Strike(), Is.False);
        Assert.That(turret.CurrentHealth, Is.EqualTo(56));
    }

    [Test]
    public void FullHealthCapsTheStrikeAndFurtherHitsCannotOverheal()
    {
        var turret = CreateTurret(99);
        Assert.That(Strike(), Is.True);
        Assert.That(turret.CurrentHealth, Is.EqualTo(100));
        Assert.That(Strike(), Is.False);
        Assert.That(turret.CurrentHealth, Is.EqualTo(100));
    }

    [Test]
    public void DestroyedFieldTurretRequiresSeventeenImpactsAndRestoresOncePoweredOff()
    {
        var turret = CreateTurret(0);
        for (int i = 0; i < 16; i++) Assert.That(Strike(), Is.True);
        Assert.That(turret.CurrentHealth, Is.Zero);
        Assert.That(PlayerTurretRestoreProgress.GetProgress(turret), Is.EqualTo(.96f).Within(.0001f));
        Assert.That(Strike(), Is.True);
        Assert.That(turret.CurrentHealth, Is.EqualTo(100));
        Assert.That(turret.IsActivated, Is.False);
        Assert.That(PlayerTurretRestoreProgress.GetProgress(turret), Is.Zero);
        Assert.That(Strike(), Is.False);
    }

    [Test]
    public void DestroyedTurretWithDisabledBodyCanBeStruckOnItsVisibleRubble()
    {
        var turret = CreateTurret(0);
        turret.gameObject.AddComponent<BoxCollider2D>().enabled = false;
        var display = turret.gameObject.AddComponent<SpriteRenderer>();
        display.sprite = Track(Sprite.Create(Texture2D.whiteTexture, new Rect(0, 0, 2, 2), Vector2.one * .5f, 2));
        Assert.That(Strike(), Is.True);
        Assert.That(PlayerTurretRestoreProgress.GetProgress(turret), Is.EqualTo(.06f).Within(.0001f));
    }

    [TestCase(false)] [TestCase(true)]
    public void AnotherMatchOrEpochCannotBeRepaired(bool differentMatch)
    {
        var turret = CreateTurret(50);
        var epoch = Guid.NewGuid();
        FieldSimulationActor.Attach(_repair.gameObject, new RepairClock("current-repair", epoch));
        FieldSimulationActor.Attach(turret.gameObject,
            new RepairClock(differentMatch ? "other-repair" : "current-repair", differentMatch ? epoch : Guid.NewGuid()));
        Assert.That(Strike(), Is.False);
        Assert.That(turret.CurrentHealth, Is.EqualTo(50));
    }

    private sealed class RepairClock : TeamHJD.Game.Contracts.IMatchTime
    {
        private readonly TeamHJD.Game.Domain.MatchTimeSnapshot _snapshot;
        public RepairClock(string match, Guid epoch) => _snapshot = new(new TeamHJD.Game.Domain.MatchId(match), epoch, 0, 0, 0, 1, false, true);
        public bool IsAvailable => true;
        public double ElapsedSeconds => 0;
        public TeamHJD.Game.Domain.MatchTimeSnapshot Snapshot => _snapshot;
    }

    private RepairTestFieldTurret CreateTurret(int health, Vector2? position = null, bool locked = false)
    {
        var root = Track(new GameObject("Hold repair test turret"));
        root.SetActive(false);
        var turret = Track(root.AddComponent<RepairTestFieldTurret>());
        SetField(turret, "_definition", _definition, typeof(FieldTurretBase));
        turret.PrepareInitialization(new FieldTurretInitializationData(_definition, health, isLocked: locked), new Power());
        Assert.That(turret.Initialize(), Is.True);
        root.transform.position = Origin + (Vector3)(position ?? Vector2.right);
        root.SetActive(true);
        FieldTurretInstanceRegistry.Register(turret);
        return turret;
    }

    private bool Strike(Vector2? direction = null, float interval = .6f)
    {
        foreach (var value in _objects)
            if (value is RepairTestFieldTurret turret && turret.GetComponent<Collider2D>() == null)
                turret.gameObject.AddComponent<BoxCollider2D>().size = Vector2.one * .5f;
        Physics2D.SyncTransforms();
        var spanner = _repair.GetComponent<PlayerSpannerRepair>() ?? _repair.gameObject.AddComponent<PlayerSpannerRepair>();
        object[] args = { _repair.transform, direction ?? Vector2.right, (Vector2)_repair.transform.position,
            2f, 100f, 0f, interval, Vector3.zero, null, false };
        return (bool)typeof(PlayerSpannerRepair).GetMethod("TryRepairStrike", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(spanner, args);
    }
    private static void Invoke(object target, string method, params object[] args) => target.GetType()
        .GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, args);
    private static void SetField(object target, string field, object value, Type owner = null) =>
        (owner ?? target.GetType()).GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).SetValue(target, value);
    private T Track<T>(T value) where T : Object { _objects.Add(value); return value; }
    private sealed class Power : IFieldTurretPowerSource
    {
        public int CurrentPower => 100;
        public int MaximumPower => 100;
        public event Action<int, int> PowerChanged { add { } remove { } }
        public bool TryConsumePower(int power) => true;
        public bool TryChangeReservation(int previousPower, int newPower) => true;
        public void ReleasePower(int power) { }
    }
}

public sealed class RepairTestFieldTurret : FieldTurretBase
{
    public bool Initialize() => ConfigureSceneActivation();
}
