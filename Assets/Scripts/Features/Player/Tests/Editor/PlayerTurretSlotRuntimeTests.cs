using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.FieldTurrets.Contracts;
using TeamHJD.Game.Infrastructure;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.Tilemaps;
using UnityEngine.UI;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Object = UnityEngine.Object;

public sealed class PlayerTurretSlotRuntimeTests
{
    private Scene _scene;
    private GameObject _player;
    private PlayerSkillController _controller;
    private PlayerTurretSkill _skill;
    private PlayerSkillHud _hud;
    private Tile _tile;
    private Mouse _mouse;
    private InputSettings _pointerSettings;
    private InputSettings.BackgroundBehavior _pointerBackground;
    private InputSettings.EditorInputBehaviorInPlayMode _pointerEditorBehavior;
    private float _pointerMaximumDelta;
    private Camera _pointerCamera;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly Vector3 Origin = new(26000, 26000);

    [UnitySetUp]
    public IEnumerator SetUp()
    {
        yield return new EnterPlayMode();
        _mouse = InputSystem.AddDevice<Mouse>();
        MovePointer(new Vector2(Screen.width * .5f, Screen.height * .7f));
        _scene = SceneManager.CreateScene("Player turret slots");
        var grid = Create("Land Grid"); grid.AddComponent<Grid>(); grid.transform.position = Origin;
        var mapObject = Create("Land"); mapObject.transform.SetParent(grid.transform, false);
        var map = mapObject.AddComponent<Tilemap>(); mapObject.AddComponent<TilemapCollider2D>();
        _tile = ScriptableObject.CreateInstance<Tile>(); _tile.colliderType = Tile.ColliderType.None;
        for (int y = -15; y <= 15; y++) for (int x = -15; x <= 15; x++) map.SetTile(new Vector3Int(x, y), _tile);
        _player = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab"), Origin, Quaternion.identity);
        _player.GetComponent<PlayerWeaponVisual>().BindPresentationRandom(new TeamHJD.Game.Application.RandomService(123));
        SceneManager.MoveGameObjectToScene(_player, _scene);
        _controller = _player.GetComponent<PlayerSkillController>(); _skill = _player.GetComponent<PlayerTurretSkill>();
        Assert.That(_player.GetComponent<PlayerExperience>().AddExperience((int)PlayerExperienceState.Campaign().TotalRequiredForLevel(10)), Is.True);
        Assert.That(_player.GetComponent<PlayerBaseStats>().TryClaimAllRewards(), Is.True);
        Assert.That(_controller.Research.TryUnlock(PlayerSkillId.PlayerTurret), Is.True);
        Assert.That(PlayerSkillResearchTestHub.Assign(_controller.Research, 1, PlayerSkillId.PlayerTurret), Is.True);
        var data = new SerializedObject(_skill); data.FindProperty("_placementGround").objectReferenceValue = map; data.ApplyModifiedPropertiesWithoutUndo();
        var hudObject = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/PlayerSkillHUD.prefab"));
        SceneManager.MoveGameObjectToScene(hudObject, _scene); _hud = hudObject.GetComponent<PlayerSkillHud>();
        _hud.GetComponent<PlayerSkillHudSceneBinding>().enabled = false;
        Assert.That(_controller.BindHud(_hud), Is.True);
        Assert.That(_controller.TrySelect(PlayerSkillId.PlayerTurret), Is.True);
        yield return null;
    }
    [UnityTearDown]
    public IEnumerator TearDown()
    {
        if (_pointerSettings != null)
        {
            Time.maximumDeltaTime = _pointerMaximumDelta;
            _pointerSettings.backgroundBehavior = _pointerBackground;
            _pointerSettings.editorInputBehaviorInPlayMode = _pointerEditorBehavior;
            _pointerSettings = null;
        }
        if (_scene.IsValid()) yield return SceneManager.UnloadSceneAsync(_scene);
        if (_tile != null) Object.DestroyImmediate(_tile);
        if (_mouse != null) InputSystem.RemoveDevice(_mouse);
        if (Application.isPlaying) yield return new ExitPlayMode();
    }
    private GameObject Create(string name)
    { var go = new GameObject(name); SceneManager.MoveGameObjectToScene(go, _scene); return go; }
    private void MovePointer(Vector2 position)
    { InputSystem.QueueStateEvent(_mouse, new MouseState { position = position }); InputSystem.Update(); }
    private PlayerTurret Deploy(int slot, Vector2 direction)
    {
        _skill.CancelPlacement(); _skill.Tick(_skill.SkillCooldown);
        Assert.That(_controller.TryUse(PlayerSkillId.PlayerTurret), Is.True);
        Assert.That(_skill.IsSelecting && !_skill.IsPlacing, Is.True);
        Assert.That(_skill.TrySelectSlot(slot), Is.True);
        bool placed = _skill.TryConfirmPlacement(Origin + (Vector3)direction * 4);
        Assert.That(placed, Is.True, "slot=" + slot + ", direction=" + direction + ", placement=" + _skill.PlacementFeedback);
        return Find(slot);
    }
    private PlayerTurret Find(int slot) => Object.FindObjectsByType<PlayerTurret>(FindObjectsSortMode.None)
        .Single(t => t.gameObject.scene == _player.scene && t.SlotIndex == slot);

    [UnityTest]
    public IEnumerator SlotCardsRequireSelectionShowIndependentStatesAndPreserveRecoveredHealth()
    {
        Assert.That(_controller.TryUse(PlayerSkillId.PlayerTurret), Is.True, "canUse=" + _controller.CanUse +
            ", selection=" + _controller.IsSelectionOpen + ", controls=" + _player.GetComponent<PlayerControlState>().CanAct +
            ", scale=" + Time.timeScale + ", ready=" + _skill.IsReady + ", equipped=" + _controller.Loadout.Contains(PlayerSkillId.PlayerTurret));
        Assert.That(_skill.IsSelecting, Is.True); Assert.That(_skill.IsPlacing, Is.False);
        Assert.That(_controller.IsPlacingSkill, Is.True);
        MovePointer(new Vector2(Screen.width * .5f, 5));
        yield return null;
        Assert.That(_hud.IsOpen, Is.False, "The hover picker must not steal the turret slot selection.");
        Assert.That(_skill.IsSelecting, Is.True);
        var panel = _hud.GetComponent<PlayerTurretSlotPanel>(); panel.Refresh();
        Assert.That(panel.IsConfigured, Is.True);
        var data = new SerializedObject(panel);
        ((Button)data.FindProperty("_buttons").GetArrayElementAtIndex(2).objectReferenceValue).onClick.Invoke();
        Assert.That(_skill.SelectedSlotIndex, Is.EqualTo(2)); Assert.That(_skill.IsPlacing, Is.True);
        _skill.CancelPlacement(); Assert.That(_skill.AvailableCount, Is.EqualTo(3));
        var recovered = Deploy(2, Vector2.right);
        float halfHealth = recovered.Health.MaxHealth * .5f;
        recovered.Health.TakeDamage(halfHealth);
        Assert.That(recovered.TryRecover(_skill), Is.True);
        var deployed = Deploy(0, Vector2.down);
        var destroyed = Deploy(1, Vector2.left); destroyed.Health.TakeDamage(destroyed.Health.MaxHealth);
        _skill.Tick(_skill.SkillCooldown);
        Assert.That(_controller.TryUse(PlayerSkillId.PlayerTurret), Is.True); panel.Refresh();
        Assert.That(panel.Select(0), Is.False); Assert.That(panel.Select(1), Is.False);
        Assert.That(_skill.GetSlot(2).HealthRatio, Is.EqualTo(.5f));
        deployed.Health.TakeDamage(deployed.Health.MaxHealth * .4f); panel.Refresh();
        string Text(int i) => ((TMPro.TMP_Text)data.FindProperty("_statuses").GetArrayElementAtIndex(i).objectReferenceValue).text;
        Assert.That(Text(0), Does.Contain("설치됨").And.Contain("60%"));
        Assert.That(Text(1), Does.Contain("복구 중"));
        Assert.That(Text(2), Does.Contain("설치 가능").And.Contain("50%"));
        yield return null;
        Assert.That(panel.Select(2), Is.True);
        Assert.That(_skill.TryConfirmPlacement(Origin + Vector3.right * 4), Is.True);
        Assert.That(Find(2).Health.Health, Is.EqualTo(halfHealth).Within(.001f));
    }

    private GameObject CreateTurretOwner(Vector3 position)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab");
        var player = Object.Instantiate(prefab, position, Quaternion.identity);
        SceneManager.MoveGameObjectToScene(player, _scene);
        var controller = player.GetComponent<PlayerSkillController>();
        var research = controller.Research;
        PlayerSkillResearchTestHub.GrantCombatTokens(research, 1);
        Assert.That(research.TryUnlock(PlayerSkillId.PlayerTurret), Is.True);
        Assert.That(PlayerSkillResearchTestHub.Assign(research, 1, PlayerSkillId.PlayerTurret), Is.True);
        Assert.That(controller.TryEquip(0, PlayerSkillId.PlayerTurret), Is.True);
        return player;
    }

    [UnityTest]
    public IEnumerator AbortedTravelKeepsFieldTurretAndBlocksManualRecoveryAcrossScenes()
    {
        var deployed = Deploy(0, Vector2.right);
        deployed.Health.TakeDamage(30);
        var remaining = deployed.Health.Health;
        Assert.That(_skill.RecoverableTurret, Is.SameAs(deployed));
        var other = SceneManager.CreateScene("Turret owner in boss room");
        var control = _player.GetComponent<PlayerControlState>();
        control.BindRemoteAuthority();
        IFieldCombatBinding actor = control;
        try
        {
            // 같은 좌표를 유지해 씬이 다르다는 이유만으로 회수와 표시가 차단되는지 검사합니다.
            SceneManager.MoveGameObjectToScene(_player, other);
            Assert.That(_skill.RecoverableTurret, Is.Null);
            Assert.That(_controller.TryRecoverNearest(), Is.False);
            Assert.That(deployed.TryRecover(_skill), Is.False);
            var status = actor.CaptureCombatStatus();
            Assert.That(status.Turrets[0].Phase, Is.EqualTo(FieldTurretPhase.DeployedElsewhere));
            Assert.That(status.Turrets[0].Health, Is.EqualTo(remaining));
            Assert.That(actor.CapturePose().PlacedTurrets[0].Phase, Is.EqualTo(FieldTurretPhase.Empty));
            var copy = CreateTurretOwner(Origin + Vector3.down * 10);
            var replica = copy.GetComponent<PlayerControlState>();
            replica.BindLocalReplica();
            ((IFieldCombatBinding)replica).ApplyCombatStatus(status);
            var replicaSkill = copy.GetComponent<PlayerTurretSkill>();
            copy.GetComponent<IPlayerTurretRecall>().RecallForSceneTravel();
            Assert.That(replicaSkill.GetSlot(0).Status, Is.EqualTo(PlayerTurretInventory.SlotStatus.Deployed));
            Assert.That(replicaSkill.GetSlot(0).HealthRatio, Is.EqualTo(deployed.Health.HealthRatio).Within(.001f));
            Assert.That(replicaSkill.CurrentTurretCount, Is.EqualTo(2));
            Assert.That(Object.FindObjectsByType<PlayerTurret>(FindObjectsSortMode.None)
                .Count(t => t.gameObject.scene == _scene), Is.EqualTo(1));
            ((IFieldCombatBinding)replica).UnbindFieldCombat();
        }
        finally
        {
            SceneManager.MoveGameObjectToScene(_player, _scene);
            SceneManager.UnloadSceneAsync(other);
        }
        Physics2D.SyncTransforms();
        Assert.That(_skill.RecoverableTurret, Is.SameAs(deployed));
        Assert.That(actor.CaptureCombatStatus().Turrets[0].Phase, Is.EqualTo(FieldTurretPhase.Deployed));
        actor.UnbindFieldCombat();
        yield break;
    }

    [UnityTest]
    public IEnumerator ConfirmedTravelRecallsLiveSlotsAndAllowsRedeploymentOnDestinationGround()
    {
        var first = Deploy(0, Vector2.right);
        first.Health.TakeDamage(first.Health.MaxHealth * .25f);
        var broken = Deploy(1, Vector2.left);
        broken.Health.TakeDamage(broken.Health.MaxHealth);
        var last = Deploy(2, Vector2.down);
        last.Health.TakeDamage(last.Health.MaxHealth * .5f);
        _skill.Tick(.5f);
        float repair = _skill.GetSlot(1).Remaining;
        float cooldown = _skill.SkillCooldown - .5f;
        var destination = SceneManager.CreateScene("Turret travel destination");
        try
        {
            // 원래 지면을 남겨 둔 채 이동해도 도착한 씬의 타일맵에 다시 설치할 수 있어야 합니다.
            var grid = Object.Instantiate(_scene.GetRootGameObjects().Single(go => go.name == "Land Grid"));
            SceneManager.MoveGameObjectToScene(grid, destination);
            SceneManager.MoveGameObjectToScene(_player, destination);
            var recall = _player.GetComponent<IPlayerTurretRecall>();
            recall.RecallForSceneTravel();
            recall.RecallForSceneTravel();
            Assert.That(first.gameObject.activeSelf || last.gameObject.activeSelf, Is.False);
            Assert.That(_skill.CurrentTurretCount, Is.EqualTo(2));
            Assert.That(_skill.GetSlot(0).HealthRatio, Is.EqualTo(.75f).Within(.001f));
            Assert.That(_skill.GetSlot(1).Status, Is.EqualTo(PlayerTurretInventory.SlotStatus.Rebuilding));
            Assert.That(_skill.GetSlot(1).Remaining, Is.EqualTo(repair).And.Positive);
            Assert.That(_skill.GetSlot(2).HealthRatio, Is.EqualTo(.5f).Within(.001f));
            Assert.That(_skill.RemainingCooldown, Is.EqualTo(cooldown));
            Assert.That(_controller.TryUse(PlayerSkillId.PlayerTurret), Is.True);
            Assert.That(_skill.CanSelectSlot(0), Is.False);
            var reinstalled = Deploy(0, Vector2.right);
            Assert.That(reinstalled.Health.HealthRatio, Is.EqualTo(.75f).Within(.001f));
            recall.RecallForSceneTravel();
        }
        finally
        {
            SceneManager.MoveGameObjectToScene(_player, _scene);
            SceneManager.UnloadSceneAsync(destination);
        }
        yield break;
    }

    [UnityTest]
    public IEnumerator GuestSeesOwnTurretAndRecoversItWithTheHealthConfirmedByHost()
    {
        var remote = CreateTurretOwner(Origin);
        var remoteSkill = remote.GetComponent<PlayerTurretSkill>();
        var hostControls = remote.GetComponent<PlayerControlState>();
        var guestControls = _player.GetComponent<PlayerControlState>();
        IFieldCombatBinding host = hostControls;
        IFieldCombatBinding guest = guestControls;
        // 같은 장면에서 호스트 캐릭터와 게스트 표시가 서로 밀리지 않게 합니다.
        foreach (var body in _player.GetComponentsInChildren<Collider2D>()) body.enabled = false;
        hostControls.BindRemoteAuthority();
        guestControls.BindLocalReplica();
        guest.Requested += host.QueueRemoteRequest;
        var camera = Create("Guest recovery camera").AddComponent<Camera>();
        camera.orthographic = true;
        camera.transform.position = Origin + Vector3.back * 10;
        var prompt = _hud.GetComponentInChildren<PlayerTurretRecoveryPromptView>(true);
        typeof(PlayerTurretRecoveryPromptView).GetField("_worldCamera", Private).SetValue(prompt, camera);

        void Sync()
        {
            guest.ApplyCombatStatus(host.CaptureCombatStatus());
            Physics2D.SyncTransforms();
            prompt.Refresh();
        }

        void RequestDeployment()
        {
            Assert.That(_controller.TryUseSlot(0), Is.True);
            Assert.That(_skill.TrySelectSlot(1), Is.True);
            Assert.That(_skill.TryConfirmPlacement(Origin + Vector3.right * 4), Is.True);
        }

        Sync();
        RequestDeployment();
        Assert.That(_skill.RecoverableTurret, Is.Null);
        yield return null;
        Sync();
        var original = remoteSkill.RecoverableTurret;
        var view = _skill.RecoverableTurret;
        Assert.That(original, Is.Not.Null);
        Assert.That(view, Is.Not.Null.And.Not.SameAs(original));
        Assert.That(view.SlotIndex, Is.EqualTo(1));
        Assert.That(view.transform.position, Is.EqualTo(original.transform.position));
        Assert.That(prompt.gameObject.activeSelf, Is.True);
        Assert.That(view.GetComponent<TargetableComponent>().CanBeTargeted, Is.False);
        Assert.That(view.Health.ApplyDamage(20), Is.False);
        Assert.That(view.TryRecover(_skill), Is.False);
        float maximum = original.Health.MaxHealth;
        const float damage = 40f;
        float remaining = maximum - damage;
        float remainingRatio = remaining / maximum;
        original.Health.TakeDamage(damage);
        Sync();
        Assert.That(_skill.RecoverableTurret, Is.SameAs(view));
        Assert.That(view.Health.CurrentHealth, Is.EqualTo(Mathf.CeilToInt(remaining)));
        Assert.That(_skill.GetSlot(1).HealthRatio, Is.EqualTo(remainingRatio).Within(.001f));
        Assert.That(_skill.CurrentTurretCount, Is.EqualTo(2));

        // 호스트도 같은 슬롯 번호로 반대쪽에 설치합니다. 게스트가 양쪽 터렛의 회수 범위 안에 있습니다.
        var local = CreateTurretOwner(Origin + Vector3.left * 8);
        var localSkill = local.GetComponent<PlayerTurretSkill>();
        Assert.That(local.GetComponent<PlayerSkillController>().TryUseSlot(0), Is.True);
        Assert.That(localSkill.TrySelectSlot(1), Is.True);
        Assert.That(localSkill.TryConfirmPlacement(Origin + Vector3.left * 4), Is.True);
        Physics2D.SyncTransforms();
        var localTurret = localSkill.RecoverableTurret;
        Assert.That(localTurret, Is.Not.Null);
        var partnerId = new PlayerId("host");
        var partner = new FieldPartnerState(partnerId, new BattlefieldPoint(Origin.x - 8, Origin.y), 100, 100);
        IFieldCombatBinding partnerControl = local.GetComponent<PlayerControlState>();
        guest.ShowPartner(partner, partnerControl.CapturePose());
        guest.ShowPartner(partner, partnerControl.CapturePose());
        var partnerView = Object.FindObjectsByType<PlayerTurret>(FindObjectsSortMode.None).Single(t =>
            t.gameObject.scene == _scene && t != localTurret && t.transform.position == localTurret.transform.position);
        Assert.That(partnerView.Health.HasStateAuthority, Is.False);
        Assert.That(partnerView.SlotIndex, Is.EqualTo(view.SlotIndex));
        Assert.That(_skill.RecoverableTurret, Is.SameAs(view));
        Assert.That(_skill.GetSlot(1).HealthRatio, Is.EqualTo(remainingRatio).Within(.001f));
        Assert.That(partnerView.TryRecover(_skill), Is.False);
        guest.PresentConfirmed(partnerId, new FieldCombatAction(FieldCombatKind.TurretFire, Origin.x - 12, Origin.y, 1));
        var visualShot = Object.FindObjectsByType<PlayerTurretProjectile>(FindObjectsSortMode.None)
            .Single(p => p.gameObject.scene == _scene && !p.GetComponent<Rigidbody2D>().simulated);
        Assert.That(visualShot.transform.position.x, Is.LessThan(Origin.x), "동료의 포신에서 발사해야 합니다.");
        Assert.That(localTurret.TryRecover(remoteSkill), Is.False);
        Assert.That(original.TryRecover(localSkill), Is.False);
        Assert.That(_controller.TryUnequip(0), Is.True);
        yield return null;
        Sync();
        Assert.That(_controller.Loadout.Q, Is.EqualTo(PlayerSkillId.None));
        Assert.That(prompt.gameObject.activeSelf, Is.True);
        Assert.That(_controller.TryRecoverNearest(), Is.True);
        Assert.That(view.gameObject.activeSelf, Is.True, "회수 확정 전에는 표시를 유지합니다.");
        yield return null;
        Sync();
        Assert.That(prompt.gameObject.activeSelf, Is.False);
        Assert.That(_skill.RecoverableTurret, Is.Null);
        Assert.That(_skill.GetSlot(1).Status, Is.EqualTo(PlayerTurretInventory.SlotStatus.Available));
        Assert.That(_skill.GetSlot(1).HealthRatio, Is.EqualTo(remainingRatio).Within(.001f));
        Assert.That(localSkill.RecoverableTurret, Is.SameAs(localTurret));
        Assert.That(partnerView.gameObject.activeSelf, Is.True);
        Assert.That(localSkill.GetSlot(1).Status, Is.EqualTo(PlayerTurretInventory.SlotStatus.Deployed));

        Assert.That(_controller.TryEquip(0, PlayerSkillId.PlayerTurret), Is.True);
        yield return null;
        remoteSkill.Tick(remoteSkill.SkillCooldown);
        Sync();
        RequestDeployment();
        yield return null;
        Sync();
        Assert.That(_skill.RecoverableTurret.Health.CurrentHealth, Is.EqualTo(Mathf.CeilToInt(remaining)));
        Assert.That(local.GetComponent<PlayerSkillController>().TryRecoverNearest(), Is.True);
        guest.ShowPartner(partner, partnerControl.CapturePose());
        Assert.That(partnerView == null || !partnerView.gameObject.activeSelf, Is.True);
        Assert.That(remoteSkill.GetSlot(1).Status, Is.EqualTo(PlayerTurretInventory.SlotStatus.Deployed));
        var redeployed = remoteSkill.RecoverableTurret.Health;
        redeployed.TakeDamage(redeployed.MaxHealth);
        Sync();
        Assert.That(_skill.RecoverableTurret, Is.Null);
        Assert.That(prompt.gameObject.activeSelf, Is.False);
        Assert.That(_skill.GetSlot(1).Status, Is.EqualTo(PlayerTurretInventory.SlotStatus.Rebuilding));
        Assert.That(_skill.RepairRemaining, Is.EqualTo(remoteSkill.RepairRemaining).And.Positive);
        _skill.Tick(60);
        Assert.That(_skill.GetSlot(1).Status, Is.EqualTo(PlayerTurretInventory.SlotStatus.Rebuilding));
        remoteSkill.Tick(60);
        Sync();
        Assert.That(_skill.GetSlot(1).Status, Is.EqualTo(PlayerTurretInventory.SlotStatus.Available));
        Assert.That(_skill.GetSlot(1).HealthRatio, Is.EqualTo(1f));
        guest.UnbindFieldCombat();
        host.UnbindFieldCombat();
    }

    [UnityTest]
    public IEnumerator ConfirmedTurretShotUsesTheMatchingOwnerAndCannotDealDamageTwice()
    {
        var original = Deploy(0, Vector2.right);
        var hostControl = _player.GetComponent<PlayerControlState>();
        hostControl.BindRemoteAuthority();
        IFieldCombatBinding host = hostControl;
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab");
        var copy = Object.Instantiate(prefab, Origin + Vector3.down * 10, Quaternion.identity);
        SceneManager.MoveGameObjectToScene(copy, _scene);
        var owner = new PlayerId("guest");
        (copy.GetComponent<PlayerActorIdentity>() ?? copy.AddComponent<PlayerActorIdentity>()).Bind(owner);
        var guestControl = copy.GetComponent<PlayerControlState>();
        guestControl.BindLocalReplica();
        IFieldCombatBinding guest = guestControl;
        guest.ApplyCombatStatus(host.CaptureCombatStatus());
        var view = Object.FindObjectsByType<PlayerTurret>(FindObjectsSortMode.None)
            .Single(t => t.gameObject.scene == _scene && t != original);
        Assert.That(copy.GetComponent<PlayerTurretSkill>().RecoverableTurret, Is.Null, "멀리서는 회수할 수 없습니다.");
        Assert.That(view.TryRecover(_skill), Is.False);

        var enemy = Enemy(Origin + Vector3.right * 13 + Vector3.up * 4);
        int initialHealth = enemy.health.CurrentHealth;
        Physics2D.SyncTransforms();
        FieldCombatAction fired = default;
        host.Performed += action => fired = action;
        typeof(PlayerTurret).GetField("targetEnemy", Private).SetValue(original, enemy.hitbox.transform);
        Call(original, "AimAtTarget");
        Call(original, "Shoot");
        Assert.That(fired.Kind, Is.EqualTo(FieldCombatKind.TurretFire));
        var confirmed = host.CaptureCombatStatus();
        guest.ApplyCombatStatus(confirmed);
        var head = (Transform)new SerializedObject(view).FindProperty("turretHead").objectReferenceValue;
        Assert.That(head.eulerAngles.z, Is.EqualTo(confirmed.Turrets[0].Heading).Within(.01f));

        PlayerTurretProjectile[] Bullets() => Object.FindObjectsByType<PlayerTurretProjectile>(FindObjectsSortMode.None)
            .Where(b => b.gameObject.scene == _scene).ToArray();
        guest.PresentConfirmed(new PlayerId("host"), fired);
        Assert.That(Bullets(), Has.Length.EqualTo(1));
        guest.PresentConfirmed(owner, fired);
        var bullets = Bullets();
        Assert.That(bullets, Has.Length.EqualTo(2));
        var visual = bullets.Single(b => !b.GetComponent<Rigidbody2D>().simulated);
        Call(visual, "ProcessHit", enemy.hitbox);
        Assert.That(enemy.health.CurrentHealth, Is.EqualTo(initialHealth));
        Call(bullets.Single(b => b != visual), "ProcessHit", enemy.hitbox);
        AssertSingleShotDamage(enemy.health, initialHealth);
        guest.UnbindFieldCombat();
        Assert.That(view.gameObject.activeSelf, Is.False);
        Assert.That(original.Health.IsAlive, Is.True);
        host.UnbindFieldCombat();
        yield break;
    }

    [UnityTest]
    public IEnumerator EnemyTargetingAndRealMeleeDamageUseTheFieldTurretContractWithoutPower()
    {
        int controllers = Object.FindObjectsByType<FieldTurretController>(FindObjectsSortMode.None).Length;
        var turret = Deploy(0, Vector2.right);
        yield return null;
        var target = turret.GetComponent<TargetableComponent>();
        Assert.That(target.CanBeTargeted, Is.True); Assert.That(target.TargetType, Is.EqualTo(TargetType.Turret));
        Assert.That(TeamHJD.Game.Enemies.Targeting.EnemyTargetSelector.TryFindNearest(Origin,
            new[] { target }, TargetType.Turret, out var chosen), Is.True);
        Assert.That(chosen.TargetTransform, Is.EqualTo(turret.transform));
        var enemy = Create("Melee attacker"); enemy.transform.position = turret.Health.ApproachPoint(Origin) + Vector2.left * .1f;
        enemy.AddComponent<BoxCollider2D>().size = Vector2.one * .3f;
        var targeting = enemy.AddComponent<EnemyTargeting>();
        var member = enemy.AddComponent<SquadMember>(); var squad = new EnemySquad();
        Assert.That(member.JoinSquad(squad), Is.True); Assert.That(squad.SetTarget(candidates: new[] { target }), Is.True);
        Assert.That(targeting.Target, Is.EqualTo(turret.transform));
        var ability = enemy.AddComponent<EnemyCloseRangeAbility>();
        Physics2D.SyncTransforms();
        Assert.That(ability.TryUse(), Is.True);
        Assert.That(turret.Health.Health, Is.EqualTo(turret.Health.MaxHealth - 5));
        Assert.That(turret.GetComponent<IDamageableTarget>(), Is.Not.Null);
        Assert.That(turret.GetComponent<FieldTurretBase>(), Is.Null);
        Assert.That(Object.FindObjectsByType<FieldTurretController>(FindObjectsSortMode.None).Length, Is.EqualTo(controllers));
        Assert.That(turret.Health.ApplyDamage(Mathf.CeilToInt(turret.Health.MaxHealth)), Is.True);
        Assert.That(target.CanBeTargeted, Is.False);
        Assert.That(_skill.GetSlot(0).Status, Is.EqualTo(PlayerTurretInventory.SlotStatus.Rebuilding));
        _skill.Tick(30);
        Assert.That(_skill.GetSlot(0).Status, Is.EqualTo(PlayerTurretInventory.SlotStatus.Available));
        Assert.That(_skill.GetSlot(0).HealthRatio, Is.EqualTo(1));
    }

    [UnityTest]
    public IEnumerator EnemyProjectilePhysicallyHitsTheTurretAndUpdatesItsSlotHealth()
    {
        var turret = Deploy(0, Vector2.right);
        float maximum = turret.Health.MaxHealth;
        const int projectileDamage = 13;
        var point = turret.Health.ApproachPoint(Origin);
        var projectileObject = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Prefabs/Enemies/Runtime/Projectile/PlantLeaferProjectile.prefab"),
            (Vector3)(point + Vector2.left * .5f), Quaternion.identity);
        SceneManager.MoveGameObjectToScene(projectileObject, _scene);
        var projectile = projectileObject.GetComponent<EnemyDamageProjectile>();
        var data = new SerializedObject(projectile); data.FindProperty("projectileSpeed").floatValue = 10; data.ApplyModifiedPropertiesWithoutUndo();
        projectile.Initialize(projectileDamage, Vector2.right); Physics2D.SyncTransforms();
        float until = Time.realtimeSinceStartup + 1.5f;
        while (Time.realtimeSinceStartup < until && turret.Health.Health == maximum) yield return null;
        Assert.That(turret.Health.Health, Is.EqualTo(maximum - projectileDamage));
        Assert.That(_skill.GetSlot(0).HealthRatio, Is.EqualTo((maximum - projectileDamage) / maximum).Within(.001f));
    }

    [UnityTest]
    public IEnumerator SpannerImpactRepairsTheInstalledTurretShowsParticlesAndKeepsHealthAfterRecovery()
    {
        var turret = Deploy(0, Vector2.down);
        const float damage = 60f;
        float damaged = turret.Health.MaxHealth - damage;
        float repaired = damaged + turret.Health.MaxHealth * .06f;
        turret.Health.TakeDamage(damage);
        _player.transform.position = turret.transform.position + Vector3.up * 2.5f;
        Physics2D.SyncTransforms();
        _player.GetComponent<Rigidbody2D>().linearVelocity = Vector2.zero;
        var selection = _player.GetComponent<PlayerWeaponSelection>();
        Assert.That(selection.TrySelectWeapon(WeaponType.Spanner), Is.True);
        int attacks = 0;
        _player.GetComponent<PlayerAttack>().AttackPerformed += () => attacks++;
        yield return PressSpannerPrimaryAttack(turret.transform.position);
        Assert.That(turret.Health.Health, Is.EqualTo(damaged).Within(.001f), "Starting a swing must not repair before impact.");
        float until = Time.realtimeSinceStartup + 2;
        while (Time.realtimeSinceStartup < until && turret.Health.Health == damaged) yield return null;
        Assert.That(attacks, Is.EqualTo(1), "Use the ordinary LMB attack. " + PrimaryAttackState());
        ReleasePrimaryAttack();
        _player.GetComponent<PlayerWeaponVisual>().TryGetSpannerStrikeGeometry(Vector2.down,
            out var origin, out var range, out var minimumForward);
        Assert.That(turret.Health.Health, Is.EqualTo(repaired).Within(.001f),
            $"player={_player.transform.position}, turret={turret.transform.position}, origin={origin}, range={range}, inner={minimumForward}");
        Assert.That(Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None)
            .Any(p => p.gameObject.scene == _scene && p.name.StartsWith("SpannerRepairImpact") && p.isPlaying), Is.True);
        Assert.That(turret.TryRecover(_skill), Is.True);
        var restored = Deploy(0, Vector2.down);
        Assert.That(restored.Health.Health, Is.EqualTo(repaired).Within(.001f));
        Assert.That(restored.Health.Repair(float.NaN, 1), Is.EqualTo(FieldTurretRepairResult.InvalidRepairRate));
        yield break;
    }

    [UnityTest]
    public IEnumerator SpannerPrimaryAttackRepairsTheAuthoredFieldTurretAndShowsParticles()
    {
        var healthHud = _player.GetComponent<PlayerInstallationHealthHud>();
        using var healthLocks = new TeamHJD.Game.Application.InputLockService();
        healthHud.BindInputBlocker(healthLocks);
        var turret = CreateFieldTurret(.4f);
        int initial = turret.CurrentHealth;
        Assert.That(turret.IsInitialized && turret.CanRepair, Is.True);
        _player.transform.position = turret.transform.position + Vector3.up * 2.5f;
        Physics2D.SyncTransforms();
        Assert.That(_player.GetComponent<PlayerWeaponSelection>().TrySelectWeapon(WeaponType.Spanner), Is.True);
        int attacks = 0;
        _player.GetComponent<PlayerAttack>().AttackPerformed += () => attacks++;
        yield return PressSpannerPrimaryAttack(turret.transform.position);
        Assert.That(turret.CurrentHealth, Is.EqualTo(initial), "Do not heal before the scheduled impact.");
        float until = Time.realtimeSinceStartup + 2;
        while (Time.realtimeSinceStartup < until && turret.CurrentHealth == initial) yield return null;
        ReleasePrimaryAttack();
        Assert.That(attacks, Is.EqualTo(1), PrimaryAttackState());
        int healing = Mathf.FloorToInt(turret.MaxHealth * .1f * .6f);
        Assert.That(turret.CurrentHealth, Is.EqualTo(initial + healing));
        healthHud.Refresh(_pointerCamera, new Vector2(-1000, -1000), false);
        Assert.That(healthHud.View.IsVisible, Is.True, "A real field-turret strike must show the repair bar without hovering.");
        Assert.That(healthHud.View.HealthRatio, Is.EqualTo((float)turret.CurrentHealth / turret.MaxHealth).Within(.001f));
        Assert.That(healthHud.View.HealthText, Is.EqualTo($"{turret.CurrentHealth} / {turret.MaxHealth}"));
        Assert.That(Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None)
            .Any(p => p.gameObject.scene == _scene && p.name.StartsWith("SpannerRepairImpact") && p.isPlaying), Is.True,
            "Particles at impact: " + string.Join(",", Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None)
                .Select(p => $"{p.name}/{p.gameObject.scene.name}/playing={p.isPlaying}")) + $"; dt={Time.deltaTime}");
        TestContext.WriteLine($"Field turret HP: {initial} -> {turret.CurrentHealth}; attacks={attacks}; particles=playing");
    }

    [UnityTest]
    public IEnumerator DestroyedFieldTurretShowsRestorationPercentageUntilTheRepairHudExpires()
    {
        using var healthLocks = new TeamHJD.Game.Application.InputLockService();
        var healthHud = _player.GetComponent<PlayerInstallationHealthHud>();
        healthHud.BindInputBlocker(healthLocks);
        var turret = CreateFieldTurret(0f);
        Assert.That(turret.IsDestroyed, Is.True);
        _player.GetComponent<PlayerInputHandler>().enabled = false;
        _player.transform.position = turret.transform.position + Vector3.up * 2.5f;
        Physics2D.SyncTransforms();
        var camera = Create("Restoration HUD camera").AddComponent<Camera>();
        camera.transform.position = _player.transform.position + Vector3.back * 10;
        camera.orthographic = true;
        var selection = _player.GetComponent<PlayerWeaponSelection>();
        Assert.That(selection.TrySelectWeapon(WeaponType.Spanner), Is.True);
        var spanner = selection.Spanner;
        Vector2 offTarget = new(-1000, -1000);

        Assert.That(spanner.TryAttack(Vector2.down), Is.True);
        float timeout = Time.realtimeSinceStartup + 4;
        while (PlayerTurretRestoreProgress.GetProgress(turret) == 0f && Time.realtimeSinceStartup < timeout)
            yield return null;
        Assert.That(turret.CurrentHealth, Is.Zero);
        healthHud.Refresh(camera, offTarget, false);
        var view = healthHud.View;
        Assert.That(view.IsVisible, Is.True);
        Assert.That(view.HealthRatio, Is.EqualTo(.06f).Within(.001f));
        Assert.That(view.HealthText, Is.EqualTo("복구 6%"));
        var numbers = (TMPro.TMP_Text)typeof(PlayerInstallationHealthView).GetField("_health", Private).GetValue(view);
        Assert.That(numbers.isActiveAndEnabled && numbers.font.HasCharacters(numbers.text), Is.True);
        var panel = (RectTransform)typeof(PlayerInstallationHealthView).GetField("_panel", Private).GetValue(view);
        Assert.That(panel.GetComponentInChildren<TeamHJD.Game.Presentation.MissionMeter>().isActiveAndEnabled, Is.True);
        Assert.That(panel.GetComponent<Image>().isActiveAndEnabled, Is.False, "Restoration is attached directly to the turret.");
        Assert.That(panel.localScale, Is.EqualTo(Vector3.one));

        Assert.That(PlayerTurretRestoreProgress.TryAdvance(turret, .1f, 9f), Is.True);
        healthHud.Refresh(camera, offTarget, false);
        Assert.That(view.HealthText, Is.EqualTo("복구 96%"));
        timeout = Time.realtimeSinceStartup + 4;
        bool started = false;
        while (!(started = spanner.TryAttack(Vector2.down)) && Time.realtimeSinceStartup < timeout)
            yield return null;
        Assert.That(started, Is.True);
        while (turret.IsDestroyed && Time.realtimeSinceStartup < timeout)
            yield return null;
        Assert.That(turret.IsDestroyed, Is.False);
        healthHud.Refresh(camera, offTarget, false);
        Assert.That(view.IsVisible, Is.True);
        Assert.That(view.HealthRatio, Is.EqualTo(1f));
        Assert.That(view.HealthText, Is.EqualTo("복구 100%"));

        typeof(PlayerInstallationHealthHud).GetField("_repairVisibleUntil", Private).SetValue(healthHud, 0d);
        healthHud.Refresh(camera, offTarget, false);
        Assert.That(view.IsVisible, Is.False);
    }

    private FieldTurretBase CreateFieldTurret(float healthRatio)
    {
        var inactive = Create("Inactive field turret factory");
        inactive.SetActive(false);
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(
            "Assets/Prefabs/FieldTurrets/FieldTurrets/FieldCanonTurret/stage1/FieldCanonTurret LV1.prefab");
        var root = Object.Instantiate(prefab, inactive.transform);
        var turret = root.GetComponent<FieldTurretBase>();
        int initial = Mathf.RoundToInt(turret.Definition.MaxHealth * healthRatio);
        turret.PrepareInitialization(new FieldTurretInitializationData(turret.Definition, initial),
            FieldTurretController.GetOrCreateForScene(_scene));
        root.transform.position = Origin + Vector3.down * 4;
        root.transform.SetParent(null, true);
        return turret;
    }

    [UnityTest]
    public IEnumerator UpgradedSpannerPrimaryAttackIncreasesRepairAndShowsHealthWithoutHover()
    {
        Assert.That(_player.GetComponent<PlayerExperience>().AddExperience((int)_player.GetComponent<PlayerExperience>().RemainingToLevel(20)), Is.True);
        Assert.That(_player.GetComponent<PlayerBaseStats>().TryClaimAllRewards(), Is.True);
        var armory = _player.GetComponent<PlayerArmory>();
        Assert.That(armory.State.Upgrade(WeaponType.Spanner), Is.True);
        Assert.That(armory.State.Upgrade(WeaponType.Spanner), Is.True);
        var healthHud = _player.GetComponent<PlayerInstallationHealthHud>();
        healthHud.BindInputBlocker(new TeamHJD.Game.Application.InputLockService());
        var turret = Deploy(0, Vector2.down);
        const float damage = 60f;
        float maximum = turret.Health.MaxHealth;
        float damaged = maximum - damage;
        float repaired = damaged + maximum * .078f;
        turret.Health.TakeDamage(damage);
        _player.transform.position = turret.transform.position + Vector3.up * 2.5f;
        Physics2D.SyncTransforms();
        Assert.That(_player.GetComponent<PlayerWeaponSelection>().TrySelectWeapon(WeaponType.Spanner), Is.True);
        yield return PressSpannerPrimaryAttack(turret.transform.position);
        float until = Time.realtimeSinceStartup + 2;
        while (Time.realtimeSinceStartup < until && turret.Health.Health == damaged) yield return null;
        ReleasePrimaryAttack();
        _player.GetComponent<PlayerInputHandler>().enabled = false;
        Assert.That(turret.Health.Health, Is.EqualTo(repaired).Within(.001f));
        healthHud.Refresh(_pointerCamera, new Vector2(-1000, -1000), false);
        Assert.That(healthHud.View.IsVisible, Is.True);
        Assert.That(healthHud.View.HealthRatio, Is.EqualTo(repaired / maximum).Within(.001f));
        double hiddenAfter = TeamHJD.Game.Presentation.Scene.FieldSimulationTime.Seconds(healthHud) + 1.6;
        float timeout = Time.realtimeSinceStartup + 15;
        while (TeamHJD.Game.Presentation.Scene.FieldSimulationTime.Seconds(healthHud) < hiddenAfter && Time.realtimeSinceStartup < timeout)
            yield return null;
        healthHud.Refresh(_pointerCamera, new Vector2(-1000, -1000), false);
        Assert.That(turret.Health.Health, Is.EqualTo(repaired).Within(.001f), "Only the injected strike may repair the turret.");
        var deadline = typeof(PlayerInstallationHealthHud).GetField("_repairVisibleUntil", Private).GetValue(healthHud);
        Assert.That(healthHud.View.IsVisible, Is.False,
            $"now={TeamHJD.Game.Presentation.Scene.FieldSimulationTime.Seconds(healthHud)}, " +
            $"until={deadline}");
    }

    private IEnumerator PressSpannerPrimaryAttack(Vector3 target)
    {
        // BatchMode has no focused Game view. Restore both settings in teardown.
        _pointerSettings = InputSystem.settings;
        // Keep a brief burst observable even when BatchMode stalls while loading assets.
        _pointerMaximumDelta = Time.maximumDeltaTime;
        Time.maximumDeltaTime = Mathf.Min(_pointerMaximumDelta, .05f);
        _pointerBackground = _pointerSettings.backgroundBehavior;
        _pointerEditorBehavior = _pointerSettings.editorInputBehaviorInPlayMode;
        _pointerSettings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        _pointerSettings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        var cameraObject = Create("Spanner pointer camera");
        cameraObject.tag = "MainCamera";
        cameraObject.transform.position = _player.transform.position + Vector3.back * 10;
        var camera = cameraObject.AddComponent<Camera>();
        _pointerCamera = camera;
        camera.orthographic = true; camera.orthographicSize = 6;
        var input = _player.GetComponent<PlayerInputHandler>();
        var inputController = typeof(PlayerInputHandler).GetField("_controller", Private).GetValue(input);
        inputController.GetType().GetField("_mainCamera", Private).SetValue(inputController, camera);
        _mouse.MakeCurrent();
        Vector2 point = camera.WorldToScreenPoint(target);
        InputSystem.Update();
        InputState.Change(_mouse, new MouseState { position = point }, InputState.currentUpdateType);
        typeof(PlayerInputHandler).GetMethod("Update", Private).Invoke(input, null);
        yield return null;
        Assert.That(GameInput.IsPointerOverUi(), Is.False, "The pointer must be on the turret, outside the HUD.");
        // Inject device state into the active input buffer: BatchMode routes
        // queued pointer events away from the game without a focused Game view.
        // Run the normal input/attack lifecycle; impact still uses normal frames.
        InputSystem.Update();
        InputState.Change(_mouse, new MouseState { position = point }.WithButton(MouseButton.Left), InputState.currentUpdateType);
        Assert.That(GameInput.PrimaryPointerWasPressedThisFrame, Is.True,
            $"play={Application.isPlaying}, buffer={InputState.currentUpdateType}, " + PrimaryAttackState());
        typeof(PlayerInputHandler).GetMethod("Update", Private).Invoke(input, null);
        typeof(PlayerAttack).GetMethod("LateUpdate", Private)
            .Invoke(_player.GetComponent<PlayerAttack>(), null);
        yield return null;
    }

    private void ReleasePrimaryAttack()
    {
        InputState.Change(_mouse, new MouseState { position = GameInput.PointerPosition }, InputState.currentUpdateType);
        typeof(PlayerInputHandler).GetMethod("Update", Private).Invoke(_player.GetComponent<PlayerInputHandler>(), null);
    }

    private string PrimaryAttackState()
    {
        var input = _player.GetComponent<PlayerInputHandler>();
        var selection = _player.GetComponent<PlayerWeaponSelection>();
        return $"mouse={_mouse.leftButton.isPressed}, current={Mouse.current == _mouse}, enabled={_mouse.enabled}, " +
            $"attack={input.IsAttackPressed}, consumed={GameInput.PrimaryPointerWasConsumed}, placing={_controller.IsPlacingSkill}, " +
            $"ui={GameInput.IsPointerOverUi()}, canSelect={selection.CanSelectWeapon}, weapon={selection.CurrentWeapon}, " +
            $"spanner={selection.Spanner.isActiveAndEnabled}, aim={input.AimDirection}, update={InputSystem.settings.updateMode}";
    }

    [UnityTest]
    public IEnumerator MovingAwayBeforeSpannerImpactDoesNotRepairOrCreateParticles()
    {
        var turret = Deploy(0, Vector2.down);
        const float damage = 60f;
        turret.Health.TakeDamage(damage);
        _player.transform.position = turret.transform.position + Vector3.up * 2.5f;
        Physics2D.SyncTransforms();
        var selection = _player.GetComponent<PlayerWeaponSelection>();
        Assert.That(selection.TrySelectWeapon(WeaponType.Spanner), Is.True);
        Assert.That(selection.Spanner.TryAttack(Vector2.down), Is.True);
        _player.transform.position += Vector3.up * 10;
        yield return new WaitForSeconds(.5f);
        Assert.That(turret.Health.Health, Is.EqualTo(turret.Health.MaxHealth - damage).Within(.001f));
        Assert.That(Object.FindObjectsByType<ParticleSystem>(FindObjectsSortMode.None)
            .Any(p => p.gameObject.scene == _scene && p.name.StartsWith("SpannerRepairImpact") && p.isPlaying), Is.False);
    }

    [UnityTest]
    public IEnumerator CheckpointRoundTripRestoresSlotIdentityHealthRebuildAndSelectionWithoutRefilling()
    {
        var recovered = Deploy(0, Vector2.down);
        recovered.Health.TakeDamage(recovered.Health.MaxHealth * .6f); recovered.TryRecover(_skill);
        var deployed = Deploy(1, Vector2.right);
        float maximum = deployed.Health.MaxHealth;
        deployed.Health.TakeDamage(25);
        var destroyed = Deploy(2, Vector2.left); destroyed.Health.TakeDamage(destroyed.Health.MaxHealth);
        _skill.Tick(3); _controller.TryUse(PlayerSkillId.PlayerTurret);
        var codec = new BinaryCheckpointPayloadCodec();
        var write = (Action<BinaryWriter>)Call(_skill, "CaptureCheckpointState", codec);
        var section = codec.Write("slot-test", 2, CheckpointSectionKind.World, write);
        Assert.That(((ICheckpointParticipant)_skill).Version, Is.EqualTo(2));
        deployed.Health.TakeDamage(10); _skill.Tick(30); _skill.CancelPlacement();
        var prepare = _skill.GetType().GetMethod("PrepareCheckpointState", Private, null,
            new[] { typeof(BinaryReader), typeof(ICheckpointPayloadCodec) }, null);
        using var step = codec.Read(section, 2, reader => (ICheckpointRestoreStep)prepare.Invoke(_skill, new object[] { reader, codec }));
        step.Apply();
        Assert.That(_skill.IsSelecting, Is.True);
        Assert.That(_skill.GetSlot(0).HealthRatio, Is.EqualTo(.4f).Within(.0001f));
        Assert.That(_skill.GetSlot(1).Status, Is.EqualTo(PlayerTurretInventory.SlotStatus.Deployed));
        Assert.That(Find(1).Health.Health, Is.EqualTo(maximum - 25).Within(.001f));
        Assert.That(_skill.GetSlot(2).Status, Is.EqualTo(PlayerTurretInventory.SlotStatus.Rebuilding));
        Assert.That(_skill.GetSlot(2).Remaining, Is.InRange(26.9f, 27.1f));
        step.Rollback();
        Assert.That(Find(1).Health.Health, Is.EqualTo(maximum - 35).Within(.001f));
        Assert.That(_skill.GetSlot(2).Status, Is.EqualTo(PlayerTurretInventory.SlotStatus.Available));
        yield break;
    }

    private (EnemyHealth health, Collider2D feet, Collider2D sensor, Collider2D hitbox) Enemy(Vector3 position)
    {
        var group = Create("Untagged encounter parent"); var actor = Create("Enemy health root");
        actor.transform.SetParent(group.transform); actor.transform.position = position;
        actor.tag = "Enemy"; actor.layer = LayerMask.NameToLayer("EnemyFeetBox");
        var health = actor.AddComponent<EnemyHealth>(); health.Initialize();
        var feet = actor.AddComponent<BoxCollider2D>(); feet.size = Vector2.one * .3f;
        var sensing = Create("Sensor"); sensing.transform.SetParent(actor.transform, false); sensing.layer = LayerMask.NameToLayer("EnemySensor");
        var sensor = sensing.AddComponent<CircleCollider2D>(); sensor.isTrigger = true; sensor.radius = 12;
        var hurt = Create("HitBox"); hurt.transform.SetParent(actor.transform, false); hurt.layer = LayerMask.NameToLayer("EnemyHurtbox");
        var hitbox = hurt.AddComponent<BoxCollider2D>(); hitbox.isTrigger = true; hitbox.size = Vector2.one * .6f; hitbox.offset = Vector2.up;
        return (health, feet, sensor, hitbox);
    }

    private void AssertSingleShotDamage(EnemyHealth target, int initialHealth)
    {
        int damage = Mathf.RoundToInt(_skill.EffectDamage);
        Assert.That(damage, Is.GreaterThan(0));
        Assert.That(initialHealth - target.CurrentHealth, Is.EqualTo(damage));
    }

    [UnityTest]
    public IEnumerator TurretTargetsTheNestedHurtboxAndAimsAtItsBoundsInsteadOfTheSensorOrFeet()
    {
        var turret = Deploy(0, Vector2.right); turret.enabled = false;
        var enemy = Enemy(Origin + Vector3.right * 13); Physics2D.SyncTransforms();
        int initialHealth = enemy.health.CurrentHealth;
        var target = PlayerTurretTargeting.FindClosest(turret.transform.position, 21, "Enemy", turret);
        Assert.That(target, Is.EqualTo(enemy.hitbox.transform));
        typeof(PlayerTurret).GetField("targetEnemy", Private).SetValue(turret, target); Call(turret, "AimAtTarget");
        var data = new SerializedObject(turret);
        var head = (Transform)data.FindProperty("turretHead").objectReferenceValue;
        var muzzle = (Transform)data.FindProperty("firePoint").objectReferenceValue;
        var bullet = PlayerTurretWeapon.Fire(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/PlayerTurretProjectile.prefab"),
            target, muzzle, head, turret.ShotDamage, Color.white);
        Assert.That(bullet, Is.Not.Null);
        Assert.That(Vector2.Angle(bullet.GetComponent<Rigidbody2D>().linearVelocity,
            (Vector2)(enemy.hitbox.bounds.center - muzzle.position)), Is.LessThan(.01f));
        int hits = 0; TeamHJD.Game.Enemy.Contracts.AttackSourceType source = default;
        enemy.health.DamageApplied += (_, _, kind) => { hits++; source = kind; };
        Call(bullet, "ProcessHit", enemy.sensor); Call(bullet, "ProcessHit", enemy.feet);
        Assert.That(enemy.health.CurrentHealth, Is.EqualTo(initialHealth)); Assert.That(bullet.gameObject.activeSelf, Is.True);
        Call(bullet, "ProcessHit", enemy.hitbox); Call(bullet, "ProcessHit", enemy.hitbox);
        AssertSingleShotDamage(enemy.health, initialHealth);
        Assert.That(hits, Is.EqualTo(1));
        Assert.That(source, Is.EqualTo(TeamHJD.Game.Enemy.Contracts.AttackSourceType.Turret));
        yield break;
    }

    [UnityTest]
    public IEnumerator TurretAutomaticallyAcquiresAndFiresThroughSensorAndMovementBodyToHitTheHurtbox()
    {
        var turret = Deploy(0, Vector2.right);
        var enemy = Enemy(Origin + Vector3.right * 13);
        int initialHealth = enemy.health.CurrentHealth;
        var movement = Create("Movement body before hurtbox"); movement.transform.SetParent(enemy.health.transform, false);
        movement.layer = LayerMask.NameToLayer("EnemyFeetBox"); movement.transform.localPosition = new Vector3(-3, 1);
        var collider = movement.AddComponent<BoxCollider2D>(); collider.size = Vector2.one * .5f;
        Vector3 impact = Vector3.zero; int hits = 0; TeamHJD.Game.Enemy.Contracts.AttackSourceType source = default;
        enemy.health.DamageApplied += (_, _, kind) =>
        {
            hits++; source = kind;
            impact = Object.FindObjectsByType<PlayerTurretProjectile>(FindObjectsSortMode.None)
                .Single(b => b.gameObject.scene == _scene).transform.position;
        };
        Physics2D.SyncTransforms();
        float until = Time.realtimeSinceStartup + 1.5f;
        while (Time.realtimeSinceStartup < until && enemy.health.CurrentHealth == initialHealth) yield return new WaitForFixedUpdate();
        AssertSingleShotDamage(enemy.health, initialHealth);
        Assert.That(typeof(PlayerTurret).GetField("targetEnemy", Private).GetValue(turret), Is.EqualTo(enemy.hitbox.transform));
        Assert.That(hits, Is.EqualTo(1));
        Assert.That(source, Is.EqualTo(TeamHJD.Game.Enemy.Contracts.AttackSourceType.Turret));
        Assert.That(impact.x, Is.GreaterThan(collider.bounds.max.x + 1), "Sensor/feet must not consume the bullet before it reaches the hurtbox.");
    }

    [UnityTest]
    public IEnumerator AValidFacilityTargetIsKeptAndItsLossAllowsTheSquadToAcquireThePlayerTurret()
    {
        var turret = Deploy(0, Vector2.right); turret.enabled = false; yield return null;
        var facility = Create("Existing facility target").AddComponent<TargetableComponent>();
        facility.transform.position = Origin + Vector3.right * 30; facility.SetTargetType(TargetType.Turret); facility.SetHealth(100, 100);
        var enemy = Create("Assigned squad member"); enemy.transform.position = Origin;
        var targeting = enemy.AddComponent<EnemyTargeting>(); var member = enemy.AddComponent<SquadMember>();
        var squad = new EnemySquad(EnemySquadMode.Shared, EnemyTargetRule.TurretOnly, facility.transform);
        Assert.That(member.JoinSquad(squad), Is.True);
        Assert.That(squad.SetTarget(candidates: new[] { turret.GetComponent<TargetableComponent>() }), Is.True);
        Assert.That(targeting.Target, Is.EqualTo(facility.transform), "A newly placed turret does not override an existing valid squad goal.");
        facility.SetHealth(0, 100);
        Assert.That(targeting.Target, Is.EqualTo(turret.transform));
        Assert.That(targeting.TargetColliders, Does.Contain(turret.GetComponent<BoxCollider2D>()));
        Assert.That(turret.GetComponent<TargetableComponent>().AssignedAttackerCount, Is.EqualTo(1));
        member.LeaveSquad();
    }

    [UnityTest]
    public IEnumerator TurretRejectsOtherExecutionBodiesAndAssassinsWhileAcceptingTheSameFieldsClock()
    {
        var turret = Deploy(0, Vector2.right); turret.enabled = false;
        var clock = new CombatClock(); TeamHJD.Game.Presentation.Scene.FieldSimulationActor.Attach(turret.gameObject, clock);
        var valid = Enemy(Origin + Vector3.right * 15); var other = Enemy(Origin + Vector3.right * 10);
        TeamHJD.Game.Presentation.Scene.FieldSimulationActor.Attach(valid.health.gameObject, new TeamHJD.Game.Application.FieldSimulationClock(clock));
        TeamHJD.Game.Presentation.Scene.FieldSimulationActor.Attach(other.health.gameObject, new CombatClock());
        Physics2D.SyncTransforms();
        Assert.That(PlayerTurretTargeting.FindClosest(turret.transform.position, 21, "Enemy", turret), Is.EqualTo(valid.hitbox.transform));
        var detection = valid.health.gameObject.AddComponent<EnemyDetection>();
        valid.health.gameObject.AddComponent<EnemyAssassinDamageRule>(); valid.health.Initialize();
        detection.RegisterDetector(999);
        Assert.That(PlayerTurretTargeting.FindClosest(turret.transform.position, 21, "Enemy", turret), Is.Null,
            "Revealing an assassin must not change Turret damage into Player damage.");
        yield break;
    }

    public sealed class SquadMember : EnemyController
    {
        public override void ExecuteBehavior() { }
        protected override void OnTargetChanged(Transform target) { }
    }
    private sealed class CombatClock : IMatchTime
    {
        private readonly Guid _epoch = Guid.NewGuid(); public bool IsAvailable => true; public double ElapsedSeconds => 0;
        public MatchTimeSnapshot Snapshot => new(new MatchId("turret-combat"), _epoch, 0, 0, 0, 1, false, true);
    }

    private static object Call(object target, string method, params object[] args) => target.GetType().GetMethod(method, Private).Invoke(target, args);
}
