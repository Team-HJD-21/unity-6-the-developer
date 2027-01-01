using NUnit.Framework;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor;
using UnityEngine;

public sealed class AllyPlayerCombatTests
{
    private sealed class TestClock : IMatchTime
    {
        public double ElapsedSeconds => 0;
        public bool IsAvailable => true;
        public MatchTimeSnapshot Snapshot { get; } = new(
            new MatchId("ally-combat"), System.Guid.NewGuid(), 0, 0, 0, 1, false, true);
    }

    private readonly TestClock _clock = new();
    private GameObject _root;
    private AllyPlayerCombat _combat;
    private PlayerWeaponAmmo _ammo;

    [SetUp]
    public void SetUp()
    {
        _root = new GameObject("Ally combat test");
        _root.transform.position = new Vector3(12000, 12000);
        var ally = Create("Ally", Vector2.zero);
        var attack = ally.AddComponent<PlayerAttack>();
        var weapons = ally.GetComponent<PlayerWeaponSelection>();
        _ammo = ally.AddComponent<PlayerWeaponAmmo>();
        var loadout = new SerializedObject(weapons);
        loadout.FindProperty("_bulletPrefab").objectReferenceValue =
            AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/PlayerBullet.prefab");
        loadout.ApplyModifiedPropertiesWithoutUndo();
        var settings = new SerializedObject(attack);
        settings.FindProperty("_selection").objectReferenceValue = weapons;
        settings.ApplyModifiedPropertiesWithoutUndo();
        var shots = new AllyPlayerShotPlanner(attack, weapons, ally.GetComponent<PlayerInputHandler>());
        _combat = new AllyPlayerCombat(ally, null, shots, _clock, null, AllyPlayerCombat.WeaponBands.SpannerCryoDefault);
        _combat.SetDebugOverrides(WeaponType.DefaultGun, true);
    }

    [TearDown]
    public void TearDown()
    {
        _combat?.Unbind();
        Object.DestroyImmediate(_root);
    }

    [Test]
    public void NearestFiringTarget_IsReplacedImmediatelyWhenInvalidated()
    {
        var far = Enemy(Vector2.right * 5);
        var near = Enemy(Vector2.up * 3);
        var candidates = _combat.ObserveCandidates(0, false);
        Assert.That(candidates.Count, Is.EqualTo(1));
        Assert.That(candidates[0].Target, Is.EqualTo(near.transform));

        near.Deactivate();
        candidates = _combat.ObserveCandidates(.01, false);
        Assert.That(candidates.Count, Is.EqualTo(1));
        Assert.That(candidates[0].Target, Is.EqualTo(far.transform));
    }

    [Test]
    public void BlockedNearest_IsSkippedUntilTheNextRiskAssessment()
    {
        var near = Enemy(Vector2.up * 3);
        var far = Enemy(Vector2.right * 5);
        var wall = Create("Wall", Vector2.up * 1.5f).AddComponent<BoxCollider2D>();
        Physics2D.SyncTransforms();
        var candidates = _combat.ObserveCandidates(0, false);
        Assert.That(candidates.Count, Is.EqualTo(1));
        Assert.That(candidates[0].Target, Is.EqualTo(far.transform));

        wall.enabled = false;
        Physics2D.SyncTransforms();
        candidates = _combat.ObserveCandidates(.01, true);
        Assert.That(candidates[0].Target, Is.EqualTo(near.transform));
    }

    [Test]
    public void EmptyMagazine_KeepsReloadCandidatesWhenNoEnemyCanBeShot()
    {
        Enemy(Vector2.up * 3);
        Enemy(Vector2.right * 5);
        int rounds = _ammo.GetRounds(WeaponType.DefaultGun);
        for (int i = 0; i < rounds; i++)
            Assert.That(_ammo.TryConsumeRound(WeaponType.DefaultGun), Is.True);

        var candidates = _combat.ObserveCandidates(0, false);
        Assert.That(candidates.Count, Is.EqualTo(2));
        foreach (var candidate in candidates)
        {
            Assert.That(candidate.CanAttackNow, Is.False);
            Assert.That(candidate.NeedsApproach, Is.False);
        }
    }

    private EnemyHealth Enemy(Vector2 position)
    {
        var enemy = Create("Enemy", position).AddComponent<EnemyHealth>();
        enemy.Initialize();
        FieldSimulationActor.Attach(enemy.gameObject, _clock);
        return enemy;
    }

    private GameObject Create(string name, Vector2 position)
    {
        var item = new GameObject(name);
        item.transform.SetParent(_root.transform, false);
        item.transform.localPosition = position;
        return item;
    }
}
