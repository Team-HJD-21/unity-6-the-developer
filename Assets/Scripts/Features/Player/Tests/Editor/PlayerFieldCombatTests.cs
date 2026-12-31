using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.Tilemaps;

/// <summary>플레이어 프리팹을 사용해 호스트의 실행과 게스트의 표시가 중복되지 않는지 검사합니다.</summary>
public sealed class PlayerFieldCombatTests
{
    [Test]
    public void SafetyReturnKeepsLevelAndDoesNotGrantRewardsAgain()
    {
        var actor = new GameObject("Recovery XP", typeof(PlayerExperience), typeof(PlayerInfo));
        try
        {
            var xp = actor.GetComponent<PlayerExperience>();
            Assert.That(xp.AddExperience(237), Is.True);
            int grants = 0, levels = 0, changes = 0, saves = 0;
            xp.Changed += () => changes++;
            xp.ExperienceGranted += _ => grants++;
            xp.LevelChanged += (_, _) => levels++;
            xp.GrowthChanged += _ => saves++;
            var receiver = actor.GetComponent<ISafetyRecoveryParticipant>();
            receiver.OnSafetyRecoveryCompleted();
            receiver.OnSafetyRecoveryCompleted();
            Assert.That((xp.Level, xp.ExperienceInLevel, xp.TotalExperience), Is.EqualTo((3, 0L, 200L)));
            Assert.That((changes, saves, grants, levels), Is.EqualTo((1, 1, 0, 0)));
        }
        finally { Object.DestroyImmediate(actor); }
    }

    [UnityTest]
    public IEnumerator RemoteEquipThenShotConsumesOneGuestRoundAndReplicaOnlyPresents()
    {
        yield return new EnterPlayMode();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab");
        var guest = Object.Instantiate(prefab, new Vector3(22000, 22000), Quaternion.identity);
        var copy = Object.Instantiate(prefab, new Vector3(22010, 22000), Quaternion.identity);
        var control = guest.GetComponent<PlayerControlState>();
        var replica = copy.GetComponent<PlayerControlState>();
        IFieldCombatBinding hostCombat = control;
        IFieldCombatBinding display = replica;
        var owner = new PlayerId("guest");
        (copy.GetComponent<PlayerActorIdentity>() ?? copy.AddComponent<PlayerActorIdentity>()).Bind(owner);
        control.BindRemoteAuthority();
        replica.BindLocalReplica();
        var ammo = guest.GetComponent<PlayerWeaponAmmo>();
        var weapon = guest.GetComponent<PlayerWeaponSelection>();
        var skills = guest.GetComponent<PlayerSkillController>();
        var ground = new GameObject("Combat test ground", typeof(Grid));
        ground.transform.position = guest.transform.position;
        var map = new GameObject("Placement", typeof(Tilemap), typeof(TilemapCollider2D)).GetComponent<Tilemap>();
        map.transform.SetParent(ground.transform, false);
        var tile = ScriptableObject.CreateInstance<Tile>();
        tile.colliderType = Tile.ColliderType.None;
        for (int x = -5; x <= 5; x++)
        for (int y = 1; y <= 11; y++) map.SetTile(new Vector3Int(x, y, 0), tile);
        var received = new List<FieldCombatKind>();
        int shots = 0, duplicateShots = 0;
        guest.GetComponent<PlayerAttack>().ShotFired += gun => { if (gun == WeaponType.DefaultGun) shots++; };
        copy.GetComponent<PlayerAttack>().ShotFired += _ => duplicateShots++;
        hostCombat.Performed += action => { received.Add(action.Kind); display.PresentConfirmed(owner, action); };
        display.Requested += hostCombat.QueueRemoteRequest;
        try
        {
            yield return null;
            Assert.That(control.CanAct, Is.False, "호스트의 로컬 입력은 차단해야 합니다.");
            Assert.That(copy.GetComponent<PlayerWeaponSelection>().TrySelectWeaponSlot(1), Is.True);
            yield return null;
            Assert.That(weapon.CurrentWeapon, Is.EqualTo(WeaponType.Spanner));
            int before = ammo.GetRounds(WeaponType.DefaultGun);
            hostCombat.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.Equip, 0, 0, 2));
            hostCombat.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.Fire, 22010, 22000));
            hostCombat.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.ReleaseFire, 22010, 22000));
            for (int i = 0; i < 5; i++) yield return null;
            Assert.That(received, Is.EqualTo(new[] { FieldCombatKind.Equip, FieldCombatKind.Equip, FieldCombatKind.Fire }));
            Assert.That((shots, duplicateShots), Is.EqualTo((1, 0)));
            Assert.That(ammo.CurrentRounds, Is.EqualTo(before - 1));
            Assert.That(copy.GetComponent<PlayerAttack>().TryFire(), Is.False);
            display.ApplyCombatStatus(hostCombat.CaptureCombatStatus());
            Assert.That(copy.GetComponent<PlayerWeaponAmmo>().CurrentRounds, Is.EqualTo(before - 1));
            hostCombat.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.Reload, 0, 0));
            yield return null;
            Assert.That(ammo.IsReloading, Is.True);
            hostCombat.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.EquipQ, 0, 0, (byte)PlayerSkillId.Bomb));
            yield return null;
            Assert.That(skills.Loadout.Q, Is.EqualTo(PlayerSkillId.Bomb));
            int bombs = skills.BombCount;
            hostCombat.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.SkillQ, 30000, 30000));
            yield return null;
            Assert.That(skills.BombCount, Is.EqualTo(bombs));
            Assert.That(received.Contains(FieldCombatKind.SkillQ), Is.False);
            var place = new FieldCombatAction(FieldCombatKind.SkillQ, 22000, 22006);
            hostCombat.QueueRemoteRequest(place);
            hostCombat.QueueRemoteRequest(place);
            yield return null;
            yield return null;
            Assert.That(skills.BombCount, Is.EqualTo(bombs - 1), guest.GetComponent<PlayerBomb>().PlacementFailure);
            Assert.That(received.FindAll(kind => kind == FieldCombatKind.SkillQ), Has.Count.EqualTo(1));
            Assert.That(skills.RemainingCooldown(PlayerSkillId.Bomb), Is.Positive);
            display.ApplyCombatStatus(hostCombat.CaptureCombatStatus());
            var clientSkills = copy.GetComponent<PlayerSkillController>();
            Assert.That(clientSkills.BombCount, Is.EqualTo(bombs - 1));
            Assert.That(clientSkills.RemainingCooldown(PlayerSkillId.Bomb), Is.Positive);
            hostCombat.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.EquipE, 0, 0, (byte)PlayerSkillId.Bomb));
            yield return null;
            display.ApplyCombatStatus(hostCombat.CaptureCombatStatus());
            Assert.That(clientSkills.Loadout.E, Is.EqualTo(PlayerSkillId.Bomb));
            Assert.That(clientSkills.Loadout.Q, Is.Not.EqualTo(PlayerSkillId.Bomb));
            Assert.That(clientSkills.BombCount, Is.EqualTo(bombs - 1));

            var bombView = GameObject.Find("Confirmed bomb");
            Assert.That(bombView, Is.Not.Null);
            Assert.That(bombView.GetComponent<PlayerTimeBombVisual>(), Is.Not.Null);
            Assert.That(bombView.GetComponentInChildren<PlayerBombExplosion>(), Is.Null);
            Assert.That(bombView.GetComponentsInChildren<Collider2D>(true), Is.Empty);
            double deadline = Time.timeAsDouble + 2;
            while (ammo.IsReloading && Time.timeAsDouble < deadline) yield return null;
            Assert.That(ammo.IsReloading, Is.False);
            Assert.That(ammo.CurrentRounds, Is.EqualTo(ammo.CurrentCapacity));
            hostCombat.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.Fire, 22010, 22000));
            yield return null;
            yield return null;
            Assert.That(shots, Is.EqualTo(2));
            hostCombat.CancelRemoteActions();
            deadline = Time.timeAsDouble + .45;
            while (Time.timeAsDouble < deadline) yield return null;
            Assert.That(shots, Is.EqualTo(2), "입력이 끊긴 뒤에는 연사가 멈춰야 합니다.");

            var xp = copy.GetComponent<PlayerExperience>();
            Assert.That(xp.AddExperience(137), Is.True);
            guest.GetComponent<ISafetyRecoveryParticipant>().OnSafetyRecoveryCompleted();
            var recovery = hostCombat.CaptureCombatStatus();
            display.ApplyCombatStatus(recovery);
            Assert.That((xp.Level, xp.ExperienceInLevel), Is.EqualTo((2, 0L)));
            xp.AddExperience(10);
            display.ApplyCombatStatus(recovery);
            Assert.That(xp.ExperienceInLevel, Is.EqualTo(10), "같은 복귀 횟수가 반복 수신돼도 새 경험치는 보존해야 합니다.");
            display.UnbindFieldCombat();
            replica.BindLocalReplica();
            display.ApplyCombatStatus(recovery);
            Assert.That(xp.ExperienceInLevel, Is.EqualTo(10), "전장을 재연결해도 이미 반영한 복귀는 건너뜁니다.");
            guest.GetComponent<ISafetyRecoveryParticipant>().OnSafetyRecoveryCompleted();
            display.ApplyCombatStatus(hostCombat.CaptureCombatStatus());
            Assert.That(xp.ExperienceInLevel, Is.Zero, "재연결 후 발생한 다음 복귀는 정상 적용합니다.");

            var peer = new PlayerId("host");
            display.ShowPartner(new FieldPartnerState(peer, new BattlefieldPoint(22020, 22000), 99, 100),
                new FieldActorPose(-1, 0, 2, .85f, true));
            var view = GameObject.Find("Field partner");
            Assert.That(view, Is.Not.Null);
            Assert.That(view.GetComponent<SpriteRenderer>().sprite, Is.Not.Null);
            Assert.That(view.transform.Find("Weapon").GetComponent<SpriteRenderer>().sprite, Is.Not.Null);
            Assert.That(view.GetComponentsInChildren<Collider2D>(), Is.Empty);
            Assert.That(view.GetComponentInChildren<PlayerAttack>(), Is.Null);
            Assert.That(view.transform.Find("Player Slow Ring").gameObject.activeSelf, Is.True);
            Assert.That(view.transform.Find("Player Root Brackets").gameObject.activeSelf, Is.True);
            display.ShowPartner(null, default);
            Assert.That(view.activeSelf, Is.False);
        }
        finally
        {
            hostCombat.UnbindFieldCombat();
            display.UnbindFieldCombat();
            Object.Destroy(ground);
            Object.Destroy(tile);
            Object.Destroy(guest);
            Object.Destroy(copy);
        }
        yield return new ExitPlayMode();
    }
}
