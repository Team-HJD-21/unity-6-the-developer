using System;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

/// <summary>겹친 장판, 속박 시계, Client 표시와 제작 프리팹의 효과 연결을 검사합니다.</summary>
public sealed class PlayerMovementEffectsTests
{
    private const BindingFlags PrivateInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    private GameObject _player;
    private PlayerSlowEffects _effects;
    private PlayerMovement _movement;
    private PlayerDash _dash;
    private PlayerControlState _controls;
    private Clock _clock;

    [TearDown]
    public void TearDown()
    {
        if (_player != null) Object.DestroyImmediate(_player);
    }

    [Test]
    public void RemovingOneAreaLeavesOtherAreasAndTimedSlowsIntact()
    {
        CreatePlayer();
        _effects.SetAreaSlow(10, .85f);
        _effects.SetAreaSlow(20, .7f);
        _effects.ApplySlow(.75f, 1f);
        Assert.That(_effects.SpeedMultiplier, Is.EqualTo(.7f));

        _effects.ClearAreaSlow(20);
        Assert.That(_effects.SpeedMultiplier, Is.EqualTo(.75f));
        _clock.Now = 1;
        Assert.That(_effects.SpeedMultiplier, Is.EqualTo(.85f));
        _effects.SetAreaSlow(10, .8f);
        Assert.That(_effects.ActiveEffectCount, Is.EqualTo(1));
        _effects.ClearAreaSlow(10);
        Assert.That(_effects.SpeedMultiplier, Is.EqualTo(1f));
    }

    [Test]
    public void RootStopsWalkingAndDashAndRejectsRefreshThroughTheImmunityWindow()
    {
        CreatePlayer();
        var input = _player.GetComponent<PlayerInputHandler>();
        typeof(PlayerInputHandler).GetProperty(nameof(PlayerInputHandler.MoveInput)).SetValue(input, Vector2.right);
        var body = _player.GetComponent<Rigidbody2D>();
        Assert.That(_dash.TryDash(), Is.True);
        Invoke(_movement, "FixedUpdate");
        Assert.That(body.linearVelocity.x, Is.GreaterThan(_movement.MoveSpeed));

        Assert.That(_effects.TryApplyRoot(.5f, 2f), Is.True);
        Assert.That(_dash.IsDashing, Is.False);
        Assert.That(body.linearVelocity, Is.EqualTo(Vector2.zero));
        Assert.That(_dash.CanUseInput, Is.False);
        Assert.That(_movement.CanAcceptInput, Is.True, "포털 이동은 이 조건을 사용합니다.");
        Assert.That(_controls.CanAct, Is.True);
        _clock.Now = .4;
        Assert.That(_effects.TryApplyRoot(5f, 5f), Is.False);
        Invoke(_movement, "FixedUpdate");
        Assert.That(body.linearVelocity, Is.EqualTo(Vector2.zero));

        _clock.Now = .5;
        Assert.That(_effects.IsRooted, Is.False);
        Invoke(_movement, "FixedUpdate");
        Assert.That(body.linearVelocity.x, Is.EqualTo(_movement.MoveSpeed));
        _clock.Now = 2.499;
        Assert.That(_effects.TryApplyRoot(5f, 5f), Is.False);
        _clock.Now = 2.5;
        Assert.That(_effects.TryApplyRoot(.5f, 2f), Is.True);
    }

    [Test]
    public void FieldEpochChangeClearsAreasAndRootImmunity()
    {
        CreatePlayer();
        _effects.SetAreaSlow(10, .85f);
        Assert.That(_effects.TryApplyRoot(.5f, 2f), Is.True);
        _clock.Epoch = Guid.NewGuid();
        Assert.That(_effects.SpeedMultiplier, Is.EqualTo(1f));
        Assert.That(_effects.IsRooted, Is.False);
        Assert.That(_effects.TryApplyRoot(.5f, 2f), Is.True);
    }

    [Test]
    public void ReplicaDisplaysAuthorityStateAndRejectsLocalEffects()
    {
        CreatePlayer();
        _controls.BindLocalReplica();
        Assert.That(_effects.TryApplyRoot(.5f, 2f), Is.False);
        _effects.SetAreaSlow(10, .6f);
        _effects.ApplySlow(.6f, 5f);
        Assert.That(_effects.SpeedMultiplier, Is.EqualTo(1f));
        _controls.ApplyAuthorityState(Vector2.one, 200, 400, .85f, true);
        Assert.That(_effects.SpeedMultiplier, Is.EqualTo(.85f));
        Assert.That(_effects.IsRooted, Is.True);
        Assert.That(_dash.CanUseInput, Is.False);
        _controls.ApplyAuthorityState(Vector2.one, 200, 400, 1f, false);
        Assert.That(_effects.SpeedMultiplier, Is.EqualTo(1f));
        Assert.That(_effects.IsRooted, Is.False);
    }

    [Test]
    public void PrefabDisplaysSlowRingAndRootBracketsIndependently()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab");
        _player = Object.Instantiate(prefab);
        _movement = _player.GetComponent<PlayerMovement>();
        Invoke(_player.GetComponent<PlayerInfo>(), "Awake");
        Invoke(_movement, "Awake");
        _effects = _player.GetComponent<PlayerSlowEffects>();
        BindClock();
        var view = _player.GetComponent<PlayerMovementEffectsView>();
        Invoke(view, "Start");

        var receiver = _player.GetComponentInChildren<Collider2D>(true).GetComponentInParent<IMovementEffectReceiver>();
        Assert.That(receiver, Is.SameAs(_effects));
        receiver.SetAreaSlow(10, .85f);
        Invoke(view, "LateUpdate");
        var ring = _player.transform.Find("Player Slow Ring");
        Assert.That(ring, Is.Not.Null);
        Assert.That(ring.GetComponent<SpriteRenderer>().sprite, Is.Not.Null);
        Assert.That(_player.transform.Find("Player Root Brackets"), Is.Null);

        Assert.That(_effects.TryApplyRoot(.5f, 2f), Is.True);
        _effects.ClearAreaSlow(10);
        Invoke(view, "LateUpdate");
        Assert.That(ring.gameObject.activeSelf, Is.False);
        var brackets = _player.transform.Find("Player Root Brackets");
        Assert.That(brackets, Is.Not.Null);
        Assert.That(brackets.GetComponentsInChildren<LineRenderer>().Length, Is.EqualTo(2));
        _clock.Now = .5;
        Invoke(view, "LateUpdate");
        Assert.That(brackets.gameObject.activeSelf, Is.False);
    }

    private void CreatePlayer()
    {
        _player = new GameObject("Movement Effects Test", typeof(PlayerInputHandler), typeof(PlayerControlState),
            typeof(PlayerInfo), typeof(PlayerDash));
        _movement = _player.GetComponent<PlayerMovement>();
        _dash = _player.GetComponent<PlayerDash>();
        _controls = _player.GetComponent<PlayerControlState>();
        Invoke(_player.GetComponent<PlayerInfo>(), "Awake");
        Invoke(_movement, "Awake");
        Invoke(_dash, "Awake");
        _effects = _player.GetComponent<PlayerSlowEffects>();
        BindClock();
    }

    private void BindClock()
    {
        _clock = new Clock();
        FieldSimulationActor.Attach(_player, _clock, default, false);
    }

    private static void Invoke(MonoBehaviour component, string method) =>
        component.GetType().GetMethod(method, PrivateInstance).Invoke(component, null);

    private sealed class Clock : IMatchTime
    {
        public double Now;
        public Guid Epoch = Guid.NewGuid();
        public bool IsAvailable => true;
        public double ElapsedSeconds => Now;
        public MatchTimeSnapshot Snapshot => new(new MatchId("player-movement-effects"), Epoch, 0, Now, Now, 1, false, true);
    }
}
