using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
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
            long levelThree = xp.RemainingToLevel(3);
            Assert.That(xp.AddExperience((int)levelThree + 37), Is.True);
            int grants = 0, levels = 0, changes = 0, saves = 0;
            xp.Changed += () => changes++;
            xp.ExperienceGranted += _ => grants++;
            xp.LevelChanged += (_, _) => levels++;
            xp.GrowthChanged += _ => saves++;
            var receiver = actor.GetComponent<ISafetyRecoveryParticipant>();
            receiver.OnSafetyRecoveryCompleted();
            receiver.OnSafetyRecoveryCompleted();
            Assert.That((xp.Level, xp.ExperienceInLevel, xp.TotalExperience), Is.EqualTo((3, 0L, levelThree)));
            Assert.That((changes, saves, grants, levels), Is.EqualTo((1, 1, 0, 0)));
        }
        finally { Object.DestroyImmediate(actor); }
    }

    [UnityTest]
    public IEnumerator GuestCanReuseChargedBarrierAndOpenTurretPanelWhileDeploymentIsBlocked()
    {
        yield return new EnterPlayMode();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab");
        var replica = Object.Instantiate(prefab, new Vector3(22010, 22000), Quaternion.identity);
        var controls = replica.GetComponent<PlayerControlState>();
        IFieldCombatBinding combat = controls;
        var skills = replica.GetComponent<PlayerSkillController>();
        var research = replica.GetComponent<PlayerSkillResearch>();
        var barrier = replica.GetComponent<PlayerBarrierSkill>();
        var turret = replica.GetComponent<PlayerTurretSkill>();
        try
        {
            PlayerSkillResearchTestHub.GrantCombatTokens(research, 2);
            Assert.That(research.TryUnlock(PlayerSkillId.PlayerTurret), Is.True);
            Assert.That(research.TryUnlock(PlayerSkillId.EnergyBarrier), Is.True);
            Assert.That(PlayerSkillResearchTestHub.Assign(research, 1, PlayerSkillId.EnergyBarrier), Is.True);
            Assert.That(PlayerSkillResearchTestHub.Assign(research, 2, PlayerSkillId.PlayerTurret), Is.True);
            controls.BindLocalReplica();
            yield return null;

            combat.ApplyCombatStatus(Status(barrierCount: 2, turretCount: 2, turretCooldown: 2f));
            Assert.That(skills.RemainingCooldown(PlayerSkillId.EnergyBarrier), Is.EqualTo(12f));
            Assert.That(skills.TryUseSlot(0), Is.True);
            Assert.That(barrier.IsPlacing, Is.True);
            barrier.CancelPlacement();

            Assert.That(skills.TryUseSlot(1), Is.True);
            Assert.That(turret.IsSelecting, Is.True);
            Assert.That(turret.CanSelectSlot(1), Is.False, "설치 대기 중에는 남은 포탑이 있어도 선택할 수 없습니다.");

            combat.ApplyCombatStatus(Status(barrierCount: 0, turretCount: 2, turretCooldown: 0f));
            Assert.That(turret.CanSelectSlot(0), Is.False, "호스트가 사용 불가로 표시한 슬롯을 막습니다.");
            Assert.That(turret.CanSelectSlot(1), Is.True);
            turret.CancelPlacement();
            Assert.That(skills.TryUseSlot(0), Is.False, "남은 방벽이 없으면 미리보기를 시작할 수 없습니다.");

            combat.ApplyCombatStatus(Status(barrierCount: 0, turretCount: 0, turretCooldown: 10f));
            Assert.That(skills.TryUseSlot(1), Is.True, "설치할 포탑이 없어도 상태창을 열 수 있습니다.");
            Assert.That(turret.IsSelecting, Is.True);
            for (int i = 0; i < turret.MaxTurretCount; i++)
                Assert.That(turret.CanSelectSlot(i), Is.False);
        }
        finally { Object.Destroy(replica); }
        yield return new ExitPlayMode();

        static FieldCombatStatus Status(int barrierCount, int turretCount, float turretCooldown)
        {
            var rebuilding = new FieldTurretSlot(FieldTurretPhase.Rebuilding, remaining: 10);
            var other = turretCount > 0 ? new FieldTurretSlot(FieldTurretPhase.Available, 100, 100) : rebuilding;
            return new FieldCombatStatus(2, 15, 15, -1,
                new FieldSkillStatus((byte)PlayerSkillId.EnergyBarrier, barrierCount, 12f, 18f, barrierCount > 0),
                new FieldSkillStatus((byte)PlayerSkillId.PlayerTurret, turretCount, turretCooldown, 30f, true),
                0, 0, turrets: new FieldTurretSlots(rebuilding, other, other));
        }
    }

    [UnityTest]
    public IEnumerator RepeatedBarrierStatusShowsOnlyLiveWallsWithoutClientCollisions()
    {
        yield return new EnterPlayMode();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab");
        var copy = Object.Instantiate(prefab, new Vector3(22000, 22000), Quaternion.identity);
        var replica = copy.GetComponent<PlayerControlState>();
        replica.BindLocalReplica();
        IFieldCombatBinding display = replica;
        try
        {
            var walls = new FieldBarrierSlots(new FieldBarrier(22001, 22002, 22005, 22002, 255),
                new FieldBarrier(22001, 22004, 22005, 22004, 125), default);
            var state = new FieldCombatStatus(2, 14, 15, -1, default, default, 0, 0, barriers: walls);
            display.ApplyCombatStatus(state);
            var views = Object.FindObjectsByType<PlayerFieldDevice>(FindObjectsSortMode.None)
                .Where(d => d.Kind == PlayerFieldDeviceKind.Barrier && d.Position.x == 22003).ToArray();
            Assert.That(views.Length, Is.EqualTo(2));
            display.ApplyCombatStatus(state);
            foreach (var view in views)
            {
                Assert.That(view.gameObject.activeInHierarchy, Is.True);
                Assert.That(view.IsAlive, Is.False, "표시물은 피격 대상에 등록하지 않습니다.");
                Assert.That(view.GetComponentsInChildren<Collider2D>(true).Any(c => c.enabled), Is.False);
            }
            display.ApplyCombatStatus(new FieldCombatStatus(2, 14, 15, -1, default, default, 0, 0));
            Assert.That(views.Any(d => d.gameObject.activeSelf), Is.False);
            yield return null;
            Assert.That(Object.FindObjectsByType<PlayerFieldDevice>(FindObjectsSortMode.None)
                .Any(d => d.Kind == PlayerFieldDeviceKind.Barrier && d.Position.x == 22003), Is.False);
        }
        finally
        {
            display.UnbindFieldCombat();
            Object.Destroy(copy);
        }
        yield return new ExitPlayMode();
    }

    // EditMode의 코루틴은 Player.Update보다 자주 진행될 수 있습니다. 원격 명령을 소비할 게임 프레임을 기다립니다.
    private static IEnumerator WaitForGameFrames(int count = 1)
    {
        int target = Time.frameCount + count;
        double deadline = EditorApplication.timeSinceStartup + 3;
        while (Time.frameCount < target && EditorApplication.timeSinceStartup < deadline) yield return null;
        Assert.That(Time.frameCount, Is.GreaterThanOrEqualTo(target), "전투 명령을 처리할 게임 프레임이 진행되지 않았습니다.");
    }

    [UnityTest]
    public IEnumerator GuestReleasingSkillAfterEquipEndsHostCryoChargeBeforeStatusArrives()
    {
        yield return new EnterPlayMode();
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab");
        var hostActor = Object.Instantiate(prefab, new Vector3(22000, 22000), Quaternion.identity);
        var replica = Object.Instantiate(prefab, new Vector3(22010, 22000), Quaternion.identity);
        var hostControls = hostActor.GetComponent<PlayerControlState>();
        var guestControls = replica.GetComponent<PlayerControlState>();
        IFieldCombatBinding host = hostControls;
        IFieldCombatBinding guest = guestControls;
        var hostSkills = hostActor.GetComponent<PlayerSkillController>();
        var guestSkills = replica.GetComponent<PlayerSkillController>();
        var sent = new List<FieldCombatKind>();
        var previousSettings = InputSystem.settings;
        var settings = Object.Instantiate(previousSettings);
        settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually;
        Keyboard keyboard = null;
        try
        {
            InputSystem.settings = settings;
            keyboard = InputSystem.AddDevice<Keyboard>();
            keyboard.MakeCurrent();
            PrepareLoadout(hostActor, hostSkills);
            PrepareLoadout(replica, guestSkills);
            hostControls.BindRemoteAuthority();
            guestControls.BindLocalReplica();
            guest.Requested += action => { sent.Add(action.Kind); host.QueueRemoteRequest(action); };
            guest.ApplyCombatStatus(host.CaptureCombatStatus());

            Assert.That(guestSkills.IsSkillReady(PlayerSkillId.DualWield), Is.True);
            Assert.That(guestSkills.TryEquip(0, PlayerSkillId.CryoBurst), Is.True);
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.Q));
            InputSystem.Update();
            Assert.That(GameInput.IsPressed(GameKey.Q), Is.True);
            Assert.That(guestSkills.TryUseSlot(0), Is.True);
            InputSystem.Update();
            yield return WaitForGameFrames(6);
            Assert.That(sent, Is.EqualTo(new[] { FieldCombatKind.EquipQ, FieldCombatKind.SkillQ }));
            Assert.That(hostSkills.Loadout.Q, Is.EqualTo(PlayerSkillId.CryoBurst));
            Assert.That(host.CaptureCombatStatus().Pose, Is.EqualTo(FieldSkillPose.Normal));
            Assert.That(guestSkills.Loadout.Q, Is.EqualTo(PlayerSkillId.DualWield));

            guest.ApplyCombatStatus(host.CaptureCombatStatus());
            Assert.That(guestSkills.TryUseSlot(0), Is.True);
            for (int i = 0; i < 6 && host.CaptureCombatStatus().Pose != FieldSkillPose.CryoCharge; i++)
                yield return WaitForGameFrames();
            Assert.That(host.CaptureCombatStatus().Pose, Is.EqualTo(FieldSkillPose.CryoCharge));
            InputSystem.QueueStateEvent(keyboard, new KeyboardState());
            InputSystem.Update();
            Assert.That(GameInput.IsPressed(GameKey.Q), Is.False);
            yield return WaitForGameFrames(6);
            Assert.That(sent, Is.EqualTo(new[] { FieldCombatKind.EquipQ, FieldCombatKind.SkillQ, FieldCombatKind.SkillQ, FieldCombatKind.ReleaseQ }));
            Assert.That(host.CaptureCombatStatus().Pose, Is.EqualTo(FieldSkillPose.Normal));
            Assert.That(hostSkills.RemainingCooldown(PlayerSkillId.CryoBurst), Is.Positive);
        }
        finally
        {
            if (keyboard != null) InputSystem.RemoveDevice(keyboard);
            InputSystem.settings = previousSettings;
            Object.Destroy(settings);
            host.UnbindFieldCombat();
            guest.UnbindFieldCombat();
            Object.Destroy(hostActor);
            Object.Destroy(replica);
        }
        yield return new ExitPlayMode();

        static void PrepareLoadout(GameObject actor, PlayerSkillController skills)
        {
            var research = actor.GetComponent<PlayerSkillResearch>();
            PlayerSkillResearchTestHub.GrantCombatTokens(research, 6);
            Assert.That(research.TryUnlock(PlayerSkillId.DualWield), Is.True);
            Assert.That(research.TryUpgradePassive(PlayerPassiveSkill.CryoTrait), Is.True);
            Assert.That(research.TryUnlock(PlayerSkillId.CryoBurst), Is.True);
            Assert.That(PlayerSkillResearchTestHub.Assign(research, 1, PlayerSkillId.DualWield), Is.True);
            Assert.That(PlayerSkillResearchTestHub.Assign(research, 2, PlayerSkillId.CryoBurst), Is.True);
            Assert.That(skills.TryEquip(0, PlayerSkillId.DualWield), Is.True);
            Assert.That(actor.GetComponent<PlayerWeaponSelection>().TrySelectWeapon(WeaponType.DefaultGun), Is.True);
        }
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
            yield return WaitForGameFrames();
            Assert.That(control.CanAct, Is.False, "호스트의 로컬 입력은 차단해야 합니다.");
            Assert.That(copy.GetComponent<PlayerWeaponSelection>().TrySelectWeaponSlot(1), Is.True);
            yield return WaitForGameFrames();
            Assert.That(weapon.CurrentWeapon, Is.EqualTo(WeaponType.Spanner));
            int before = ammo.GetRounds(WeaponType.DefaultGun);
            hostCombat.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.Equip, 0, 0, 2));
            hostCombat.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.Fire, 22010, 22000));
            hostCombat.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.ReleaseFire, 22010, 22000));
            yield return WaitForGameFrames(5);
            Assert.That(received, Is.EqualTo(new[] { FieldCombatKind.Equip, FieldCombatKind.Equip, FieldCombatKind.Fire }));
            Assert.That((shots, duplicateShots), Is.EqualTo((1, 0)));
            Assert.That(ammo.CurrentRounds, Is.EqualTo(before - 1));
            Assert.That(copy.GetComponent<PlayerAttack>().TryFire(), Is.False);
            display.ApplyCombatStatus(hostCombat.CaptureCombatStatus());
            Assert.That(copy.GetComponent<PlayerWeaponAmmo>().CurrentRounds, Is.EqualTo(before - 1));
            var replicaWeapons = copy.GetComponent<PlayerWeaponSelection>();
            Assert.That(replicaWeapons.SelectAdjacentWeapon(1), Is.True);
            Assert.That(replicaWeapons.SelectAdjacentWeapon(1), Is.True);
            yield return WaitForGameFrames(5);
            Assert.That(weapon.CurrentWeapon, Is.EqualTo(WeaponType.Spanner));
            Assert.That(replicaWeapons.CurrentWeapon, Is.EqualTo(WeaponType.Spanner));
            Assert.That(replicaWeapons.TrySelectWeaponSlot(2), Is.True);
            yield return WaitForGameFrames();
            hostCombat.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.Reload, 0, 0));
            yield return WaitForGameFrames();
            Assert.That(ammo.IsReloading, Is.True);
            hostCombat.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.EquipQ, 0, 0, (byte)PlayerSkillId.Bomb));
            yield return WaitForGameFrames();
            Assert.That(skills.Loadout.Q, Is.EqualTo(PlayerSkillId.Bomb));
            int bombs = skills.BombCount;
            hostCombat.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.SkillQ, 22000, 22006, (byte)PlayerSkillId.DualWield));
            hostCombat.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.SkillQ, 22000, 22006, (byte)PlayerSkillId.Bomb));
            hostCombat.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.PlaceSkillQ, 30000, 30000, (byte)PlayerSkillId.Bomb));
            yield return WaitForGameFrames(3);
            Assert.That(skills.BombCount, Is.EqualTo(bombs));
            Assert.That(received.Contains(FieldCombatKind.SkillQ), Is.False);
            var place = new FieldCombatAction(FieldCombatKind.PlaceSkillQ, 22000, 22006, (byte)PlayerSkillId.Bomb);
            hostCombat.QueueRemoteRequest(place);
            hostCombat.QueueRemoteRequest(place);
            yield return WaitForGameFrames(2);
            Assert.That(skills.BombCount, Is.EqualTo(bombs - 1), guest.GetComponent<PlayerBomb>().PlacementFailure);
            Assert.That(received.FindAll(kind => kind == FieldCombatKind.SkillQ), Has.Count.EqualTo(1));
            Assert.That(skills.RemainingCooldown(PlayerSkillId.Bomb), Is.Positive);
            display.ApplyCombatStatus(hostCombat.CaptureCombatStatus());
            var clientSkills = copy.GetComponent<PlayerSkillController>();
            Assert.That(clientSkills.BombCount, Is.EqualTo(bombs - 1));
            Assert.That(clientSkills.RemainingCooldown(PlayerSkillId.Bomb), Is.Positive);
            hostCombat.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.EquipE, 0, 0, (byte)PlayerSkillId.Bomb));
            yield return WaitForGameFrames();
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
            yield return WaitForGameFrames(2);
            Assert.That(shots, Is.EqualTo(2));
            hostCombat.CancelRemoteActions();
            deadline = Time.timeAsDouble + .45;
            while (Time.timeAsDouble < deadline) yield return null;
            Assert.That(shots, Is.EqualTo(2), "입력이 끊긴 뒤에는 연사가 멈춰야 합니다.");

            var xp = copy.GetComponent<PlayerExperience>();
            Assert.That(xp.AddExperience((int)xp.RemainingToLevel(2) + 37), Is.True);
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
            Assert.That(replica.PartnerBodyBounds, Is.EqualTo(view.GetComponent<SpriteRenderer>().bounds));
            Assert.That(view.transform.Find("Weapon").GetComponent<SpriteRenderer>().sprite, Is.Not.Null);
            Assert.That(view.GetComponentsInChildren<Collider2D>(), Is.Empty);
            Assert.That(view.GetComponentInChildren<PlayerAttack>(), Is.Null);
            Assert.That(view.transform.Find("Player Slow Ring").gameObject.activeSelf, Is.True);
            Assert.That(view.transform.Find("Player Root Brackets").gameObject.activeSelf, Is.True);
            display.ShowPartner(null, default);
            Assert.That(view.activeSelf, Is.False);
            Assert.That(replica.PartnerBodyBounds, Is.Null);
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
