using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.FieldTurrets;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

/// <summary>실제 PlayerTest 씬에서 연습 조작과 전투 스킬을 이어서 검증합니다.</summary>
public sealed class PlayerPracticeSceneTests
{
    private const string ScenePath = "Assets/Scenes/Tests/PlayerTest.unity";
    private const BindingFlags PracticeMethods = BindingFlags.Instance | BindingFlags.NonPublic;

    private SceneAsset _previousStartScene;

    // 편집 중인 씬을 닫지 않고 재생할 때만 연습장을 엽니다.
    [UnitySetUp]
    public IEnumerator EnterPractice()
    {
        _previousStartScene = EditorSceneManager.playModeStartScene;
        var practice = AssetDatabase.LoadAssetAtPath<SceneAsset>(ScenePath);
        Assert.That(practice, Is.Not.Null, ScenePath);
        EditorSceneManager.playModeStartScene = practice;
        yield return new EnterPlayMode();
        yield return null;
    }

    [UnityTearDown]
    public IEnumerator LeavePractice()
    {
        EditorSceneManager.playModeStartScene = _previousStartScene;
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator PracticeTabsChangeSkillLevelsWithoutSpendingOrGrantingTokens()
    {
        var practice = Object.FindFirstObjectByType<PlayerFeaturePractice>();
        var player = Object.FindFirstObjectByType<PlayerSkillController>();
        var research = player.Research;
        var ammo = player.GetComponent<PlayerWeaponAmmo>();
        Assert.That(player.GetComponent<PlayerBaseStats>().HasCriticalRandom, Is.True);
        int tokens = research.Tokens;
        var panel = practice.transform.Find("Player Practice HUD/Practice controls");
        void Click(string path)
        {
            var button = panel.Find(path).GetComponent<Button>();
            Assert.That(button.isActiveAndEnabled && button.IsInteractable(), Is.True, path);
            button.onClick.Invoke();
        }

        foreach (PlayerSkillId id in Enum.GetValues(typeof(PlayerSkillId)))
        {
            if (id == PlayerSkillId.None) continue;
            Click($"Active skills/{id}/Q");
            Assert.That(player.Loadout.Q, Is.EqualTo(id));
            Click($"Active skills/{id}/+");
            Assert.That(research.Level(id), Is.EqualTo(2));
            Click($"Active skills/{id}/-");
            Assert.That(research.Level(id), Is.EqualTo(1));
        }

        Click("패시브");
        Assert.That(panel.Find("Active skills").gameObject.activeSelf, Is.False);
        int notifications = 0;
        void OnChanged() => notifications++;
        research.Changed += OnChanged;
        foreach (PlayerPassiveSkill passive in Enum.GetValues(typeof(PlayerPassiveSkill)))
        {
            string path = $"Passive skills/{passive}/";
            int limit = passive is PlayerPassiveSkill.Attack or PlayerPassiveSkill.Movement or PlayerPassiveSkill.CriticalChance ? 15 : 5;
            notifications = 0;
            Click(path + "최대");
            Assert.That(notifications, Is.EqualTo(1), passive.ToString());
            Assert.That(research.PassiveRank(passive), Is.EqualTo(limit), passive.ToString());
            Assert.That(research.TryUpgradePassive(passive), Is.False, passive.ToString());
            Click(path + "-");
            Assert.That(research.PassiveRank(passive), Is.EqualTo(limit - 1));
            Click(path + "+");
            Assert.That(research.PassiveRank(passive), Is.EqualTo(limit));
        }
        research.Changed -= OnChanged;
        Assert.That(ammo.GetCapacity(WeaponType.DefaultGun), Is.EqualTo(30));
        var attack = player.GetComponent<PlayerAttack>();
        var shots = typeof(PlayerAttack).GetField("_defaultGunShots", PracticeMethods);
        var hits = (IList)typeof(PlayerAttack).GetField("_sniperHits", PracticeMethods).GetValue(attack);
        shots.SetValue(attack, 2);
        hits.Add(1);
        Click("Passive skills/SniperTrait/-");
        Assert.That(hits, Is.Empty);
        Assert.That(shots.GetValue(attack), Is.EqualTo(2));
        hits.Add(2);
        Click("Passive skills/DefaultGunTrait/-");
        Assert.That(hits.Count, Is.EqualTo(1));
        Assert.That(shots.GetValue(attack), Is.Zero);
        practice.GetComponentsInChildren<Button>().Single(b => b.name == "패시브 초기화").onClick.Invoke();
        Assert.That(hits, Is.Empty);
        foreach (PlayerPassiveSkill passive in Enum.GetValues(typeof(PlayerPassiveSkill)))
            Assert.That(research.PassiveRank(passive), Is.Zero);
        Assert.That(ammo.GetCapacity(WeaponType.DefaultGun), Is.EqualTo(15));
        Assert.That(research.Tokens, Is.EqualTo(tokens));
        Click("액티브");
        Click("Active skills/AttackDrone/E");
        Assert.That(player.Loadout.E, Is.EqualTo(PlayerSkillId.AttackDrone));
        yield return null;
    }

    [UnityTest]
    public IEnumerator PracticeAllowsEquipmentEditingAndReusingSkills()
    {
        var practice = Object.FindFirstObjectByType<PlayerFeaturePractice>();
        var player = Object.FindFirstObjectByType<PlayerSkillController>();
        Assert.That(practice, Is.Not.Null);
        Assert.That(player.Loadout.Q, Is.EqualTo(PlayerSkillId.FocusedBarrage));
        Assert.That(player.Loadout.E, Is.EqualTo(PlayerSkillId.CryoBurst));
        foreach (PlayerSkillId skill in Enum.GetValues(typeof(PlayerSkillId)))
            if (skill != PlayerSkillId.None) Assert.That(player.IsAvailable(skill), Is.True, skill.ToString());

        var equip = typeof(PlayerFeaturePractice).GetMethod("EquipSkill", PracticeMethods);
        Assert.That(equip.Invoke(practice, new object[] { 0, PlayerSkillId.DualWield }), Is.True);
        Assert.That(player.Research.Tokens, Is.Zero);
        Assert.That(player.Research.TryUpgrade(PlayerSkillId.DualWield), Is.True);
        Assert.That(player.Research.Level(PlayerSkillId.DualWield), Is.EqualTo(2));

        var armory = player.GetComponent<PlayerArmory>();
        var configure = typeof(PlayerArmory).GetMethod("TryConfigureForPractice", PracticeMethods);
        Assert.That(configure.Invoke(armory, new object[] { WeaponType.Sniper, 1, false }), Is.True);
        Assert.That(configure.Invoke(armory, new object[] { WeaponType.Sniper, 1, true }), Is.True);
        Assert.That(armory.Level(WeaponType.Sniper), Is.EqualTo(2));
        Assert.That(player.GetComponent<PlayerWeaponSelection>().TrySelectWeapon(WeaponType.Sniper), Is.True);

        Assert.That(player.TryUseSlot(0), Is.True);
        var dual = player.GetComponent<PlayerDualWieldSkill>();
        Assert.That(dual.RemainingCooldown, Is.Positive);
        practice.GetComponentsInChildren<Button>().Single(button => button.name == "쿨타임 초기화").onClick.Invoke();
        Assert.That(dual.RemainingCooldown, Is.Zero);
        Assert.That(player.TryUseSlot(0), Is.True);

        Assert.That(Object.FindObjectsByType<EnemyHealth>(FindObjectsSortMode.None)
            .Count(target => target.GetComponent<PlayerPracticeDummy>() == null), Is.EqualTo(7));
        var turret = Object.FindFirstObjectByType<FieldTurretBase>();
        Assert.That(turret.CurrentHealth, Is.Positive.And.LessThan(turret.MaxHealth));
        yield return null;
    }

    [UnityTest]
    public IEnumerator PracticeGroundSupportsAllFivePlacementSkills()
    {
        var practice = Object.FindFirstObjectByType<PlayerFeaturePractice>();
        var player = Object.FindFirstObjectByType<PlayerSkillController>();
        var ground = PlayerTurretPlacementRules.FindGround(player.gameObject.scene);
        Assert.That(ground, Is.Not.Null);
        Assert.That(ground.name, Is.EqualTo("Practice Ground"));
        Assert.That(Camera.main.orthographicSize, Is.EqualTo(18f));
        var start = player.transform.position;
        var equip = typeof(PlayerFeaturePractice).GetMethod("EquipSkill", PracticeMethods);

        void StartPlacement(PlayerSkillId id)
        {
            Assert.That(equip.Invoke(practice, new object[] { 0, id }), Is.True, id.ToString());
            Assert.That(player.TryUseSlot(0), Is.True, id.ToString());
        }

        void Place(PlayerPlacementSkillBase skill, Vector2 offset)
        {
            var position = start + (Vector3)offset;
            Assert.That(skill.TryConfirmPlacement(position), Is.True, $"{skill.Id} {position}: {skill.PlacementFailure}");
        }

        StartPlacement(PlayerSkillId.Bomb);
        var bomb = player.GetComponent<PlayerBomb>();
        Place(bomb, new Vector2(0, 6));
        Assert.That(bomb.CurrentBombCount, Is.EqualTo(bomb.MaxBombCount - 1));

        StartPlacement(PlayerSkillId.PlayerTurret);
        var turret = player.GetComponent<PlayerTurretSkill>();
        Assert.That(turret.TrySelectSlot(0), Is.True);
        Assert.That(turret.TryConfirmPlacement(start + Vector3.down * 5), Is.True, turret.PlacementFeedback.ToString());
        Assert.That(turret.GetSlot(0).Status, Is.EqualTo(PlayerTurretInventory.SlotStatus.Deployed));

        StartPlacement(PlayerSkillId.EnergyBarrier);
        var barrier = player.GetComponent<PlayerBarrierSkill>();
        Place(barrier, new Vector2(-7, 1));
        Place(barrier, new Vector2(-7, 5));
        Assert.That(barrier.HasFirstEmitter, Is.False);

        StartPlacement(PlayerSkillId.LureBeacon);
        var beacon = player.GetComponent<PlayerBeaconSkill>();
        Place(beacon, new Vector2(6, 5));
        Assert.That(beacon.RemainingCooldown, Is.Positive);

        var portal = player.GetComponent<PlayerPortalSkill>();
        StartPlacement(PlayerSkillId.Portal);
        Place(portal, new Vector2(6, -1));
        Assert.That(player.TryUseSlot(0), Is.True);
        Place(portal, new Vector2(9, -5));
        yield return null;
        Assert.That(portal.IsLinked, Is.True);
    }

    [UnityTest]
    public IEnumerator PracticeCryoSprayEmitsParticlesWithoutMatchSpawner()
    {
        var player = Object.FindFirstObjectByType<PlayerAttack>();
        player.enabled = false;
        var spray = player.GetComponent<PlayerCryoSpray>();
        Vector3 origin = player.transform.position + Vector3.right * 2f;
        var particlesField = typeof(PlayerCryoSpray).GetField("_particles", PracticeMethods);

        // 연습 씬이 직접 연결한 난수 스트림으로 기존 냉각 분사 파티클이 생성되는지 확인합니다.
        spray.Show(origin, Vector2.right);
        Assert.That(spray.IsEmitting, Is.True);
        var particles = (ParticleSystem[])particlesField.GetValue(spray);
        Assert.That(particles, Is.Not.Empty);
        float timeout = Time.realtimeSinceStartup + 2f;
        while (Time.realtimeSinceStartup < timeout && particles.All(system => system.particleCount == 0))
            yield return null;
        Assert.That(particles.Sum(system => system.particleCount), Is.Positive);
    }

    [UnityTest]
    public IEnumerator PracticeScarecrowCountsDamageAndSlimesRespawn()
    {
        var dummy = Object.FindFirstObjectByType<PlayerPracticeDummy>();
        Assert.That(dummy, Is.Not.Null);
        Assert.That(dummy.GetComponent<SpriteRenderer>().sprite, Is.Not.Null);
        Assert.That(dummy.gameObject.layer, Is.EqualTo(LayerMask.NameToLayer("EnemyHurtbox")));
        Assert.That(dummy.transform.localScale, Is.EqualTo(new Vector3(2f, 2f, 1f)));
        var hitbox = dummy.GetComponent<Collider2D>();
        Assert.That(hitbox.enabled, Is.True);
        var selection = Object.FindFirstObjectByType<PlayerWeaponSelection>();
        Assert.That(selection.TrySelectWeapon(WeaponType.DefaultGun), Is.True);
        Bounds hitboxBounds = hitbox.bounds;
        var start = new Vector3(hitboxBounds.min.x - 1.5f, hitboxBounds.center.y, dummy.transform.position.z);
        var bullet = Object.Instantiate(selection.CurrentBulletPrefab, start, Quaternion.identity).GetComponent<PlayerBullet>();
        Assert.That(bullet.Initialize(Color.white, 24, Vector2.right), Is.True);
        float timeout = Time.realtimeSinceStartup + 2f;
        while (Time.realtimeSinceStartup < timeout && dummy.TotalDamage == 0)
            yield return null;
        Assert.That(dummy.TotalDamage, Is.EqualTo(24));

        var health = dummy.GetComponent<EnemyHealth>();
        Assert.That(health.TryTakeDamage(int.MaxValue, AttackSourceType.Player), Is.True);
        Assert.That(health.IsDead, Is.False);
        Assert.That(health.CurrentHealth, Is.EqualTo(health.MaxHealth));
        Assert.That(health.TryTakeDamage(7, AttackSourceType.Player), Is.True);
        Assert.That(dummy.TotalDamage, Is.EqualTo((long)int.MaxValue + 31));
        Assert.That(dummy.GetComponentInChildren<TextMeshPro>().text, Is.EqualTo($"누적 피해  {dummy.TotalDamage:N0}"));
        var practice = Object.FindFirstObjectByType<PlayerFeaturePractice>();
        practice.GetComponentsInChildren<Button>().Single(b => b.name == "누적 피해 초기화").onClick.Invoke();
        Assert.That(dummy.TotalDamage, Is.Zero);

        var slime = Object.FindObjectsByType<EnemyHealth>(FindObjectsSortMode.None)
            .First(candidate => candidate != health);
        Transform spawn = slime.transform.parent;
        float defeatedAt = Time.time;
        Assert.That(slime.TryTakeDamage(slime.CurrentHealth, AttackSourceType.Player), Is.True);
        Assert.That(slime.gameObject.activeSelf, Is.False);
        yield return null;
        Assert.That(spawn.GetComponentInChildren<EnemyHealth>(), Is.Null);

        EnemyHealth replacement = null;
        while (Time.time < defeatedAt + 6 && replacement == null)
        {
            yield return null;
            replacement = spawn.GetComponentInChildren<EnemyHealth>();
        }
        Assert.That(replacement, Is.Not.Null);
        Assert.That(replacement, Is.Not.SameAs(slime));
        Assert.That(replacement.CurrentHealth, Is.EqualTo(replacement.MaxHealth));
        Assert.That(Time.time - defeatedAt, Is.GreaterThanOrEqualTo(2.9f));

        // 카메라 안에 두 표적을 놓고, 재생성된 표적과 허수아비가 같은 필드 표시를 한 번씩 쓰는지 확인합니다.
        var center = selection.transform.position;
        replacement.transform.position = center + Vector3.left * 4;
        dummy.transform.position = center + Vector3.right * 4;
        Assert.That(replacement.TryTakeDamage(9, AttackSourceType.Player), Is.True);
        Assert.That(health.TryTakeDamage(37, AttackSourceType.Player), Is.True);
        yield return null;
        var numbers = Object.FindObjectsByType<EnemyDamageNumbers>(FindObjectsSortMode.None).Single();
        Assert.That(numbers.GetComponentsInChildren<TextMeshProUGUI>().Select(label => label.text),
            Is.EquivalentTo(new[] { "9", "37" }));
        Assert.That(dummy.TotalDamage, Is.EqualTo(37));
    }
}
