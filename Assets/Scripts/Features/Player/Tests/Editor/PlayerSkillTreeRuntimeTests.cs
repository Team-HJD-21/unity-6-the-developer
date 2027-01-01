using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Infrastructure;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.Tilemaps;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class PlayerSkillTreeRuntimeTests
{
    private GameObject _player, _hud, _skillsHud;
    private Scene _scene;
    private PlayerSkillController _controller;
    private PlayerSkillResearch _research;
    private Clock _clock;
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    [UnitySetUp]
    public IEnumerator SetUp()
    {
        yield return new EnterPlayMode();
        _scene = SceneManager.CreateScene("Skill tree integration");
        _player = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab"),new Vector3(60000,60000),Quaternion.identity);
        SceneManager.MoveGameObjectToScene(_player,_scene);
        _player.GetComponent<PlayerInputHandler>().enabled=false;
        _player.GetComponent<PlayerMovement>().enabled=false;
        _player.GetComponent<Rigidbody2D>().simulated=false;
        _controller=_player.GetComponent<PlayerSkillController>();_research=_player.GetComponent<PlayerSkillResearch>();
        _clock=new Clock();FieldSimulationActor.Attach(_player,_clock);
        Aim(new Vector2(8,3)); yield return null;
    }
    [UnityTearDown]
    public IEnumerator TearDown()
    {
        foreach(var root in _scene.GetRootGameObjects())Object.Destroy(root);
        yield return null;yield return SceneManager.UnloadSceneAsync(_scene);yield return new ExitPlayMode();
    }
    private void Aim(Vector2 offset)
    {
        var input=_player.GetComponent<PlayerInputHandler>();
        typeof(PlayerInputHandler).GetProperty("AimDirection").SetValue(input,offset.normalized);
        typeof(PlayerInputHandler).GetProperty("HasAimTarget").SetValue(input,true);
        typeof(PlayerInputHandler).GetProperty("MouseWorldPosition").SetValue(input,(Vector2)_player.transform.position+offset);
    }
    private void Reward() => PlayerSkillResearchTestHub.GrantCombatTokens(_research,5);

    private PlayerSkillController SpawnResearchReplacement(InputLockService scope, bool hub, int level)
    {
        var actor=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab"),_player.transform.position+Vector3.up*20,Quaternion.identity);
        SceneManager.MoveGameObjectToScene(actor,_scene);
        actor.GetComponent<PlayerInputHandler>().enabled=false;actor.GetComponent<PlayerMovement>().enabled=false;actor.GetComponent<Rigidbody2D>().simulated=false;
        if(level>1)Assert.That(actor.GetComponent<PlayerExperience>().AddExperience((int)PlayerExperienceState.Campaign().TotalRequiredForLevel(level)),Is.True);
        var skills=actor.GetComponent<PlayerSkillController>();
        if(hub){actor.GetComponent<PlayerControlState>().BindHub(scope);skills.BindHub(scope);}
        else skills.BindInputBlocker(scope);
        return skills;
    }

    [UnityTest]
    public IEnumerator GuestDepartureUsesOnlyPersonalResearchAndFiltersSessionSlots()
    {
        using var scope = new InputLockService();
        var (_, context, codec) = LoadoutCheckpoint();
        var owner = context.Config.Players.Single().PlayerId;
        var requirement = PlayerSkillResearch.UnlockRequirement(PlayerSkillId.PlayerTurret);
        PlayerSkillResearchTestHub.Reach(_research, requirement.Stage, requirement.Level);
        PlayerSkillResearchTestHub.GrantTokens(_research, 1);
        _player.GetComponent<PlayerControlState>().BindHub(scope);
        _controller.BindHub(scope);
        Assert.That(_research.TryUnlock(PlayerSkillId.PlayerTurret), Is.True);
        Assert.That(_research.TrySetCandidate(1, PlayerSkillId.PlayerTurret), Is.True);
        _controller.Loadout.Restore(PlayerSkillId.PlayerTurret, PlayerSkillId.Bomb);
        _controller.UnbindHub();

        // 세션에 포탑이 남아 있어도 개인 저장이 없으면 기본 폭탄만 유효합니다.
        IMatchSkillLoadout source = _controller;
        var fresh = source.ReadForDeparture(null, codec, owner, scope);
        Assert.That(source.IsValidForDeparture(fresh), Is.True);
        Assert.That(fresh.Level((int)PlayerSkillId.PlayerTurret), Is.Zero);
        Assert.That(fresh.Level((int)PlayerSkillId.Bomb), Is.EqualTo(1));
        Assert.That(fresh.Q, Is.Zero);
        Assert.That(fresh.E, Is.EqualTo((byte)PlayerSkillId.Bomb));

        var stats = (IGrowthCheckpointParticipant)_player.GetComponent<PlayerBaseStats>();
        var section = stats.Capture(context, codec);
        var growth = LoadoutData(context, new CheckpointSection(stats.PersistenceKey, section.Version,
            section.Kind, section.CopyPayload()));
        var known = source.ReadForDeparture(growth, codec, owner, scope);
        Assert.That(source.IsValidForDeparture(known), Is.True);
        Assert.That(known.Level((int)PlayerSkillId.PlayerTurret), Is.EqualTo(1));
        Assert.That(known.Q, Is.EqualTo((byte)PlayerSkillId.PlayerTurret));
        Assert.That(known.E, Is.EqualTo((byte)PlayerSkillId.Bomb));
        yield return null;
    }

    [UnityTest]
    public IEnumerator HubUpgradesCandidatesAndSpentTokensSurviveFieldAndHubActorReplacement()
    {
        using var scope=new InputLockService();
        PlayerSkillResearchTestHub.GrantTokens(_research,6);
        _player.GetComponent<PlayerControlState>().BindHub(scope);_controller.BindHub(scope);
        Assert.That(_research.TryUnlock(PlayerSkillId.PlayerTurret),Is.True);
        Assert.That(_research.TryUpgrade(PlayerSkillId.Bomb),Is.True);
        Assert.That(_research.TryUpgrade(PlayerSkillId.PlayerTurret),Is.True);
        Assert.That(PlayerSkillResearchTestHub.Assign(_research,1,PlayerSkillId.PlayerTurret),Is.True);
        // 허브는 전투 준비 대신 연구 화면만 허용하므로 사용 슬롯은 복원 진입점으로 기존 장착을 준비합니다.
        _controller.Loadout.Restore(PlayerSkillId.PlayerTurret,PlayerSkillId.Bomb);
        Assert.That(_research.Tokens,Is.EqualTo(3));
        var field=SpawnResearchReplacement(scope,false,7);var fieldResearch=field.Research;
        Assert.That(fieldResearch.Level(PlayerSkillId.Bomb),Is.EqualTo(2));
        Assert.That(fieldResearch.Level(PlayerSkillId.PlayerTurret),Is.EqualTo(2));
        Assert.That(fieldResearch.Candidate(1),Is.EqualTo(PlayerSkillId.PlayerTurret));
        Assert.That(field.Loadout.Q,Is.EqualTo(PlayerSkillId.PlayerTurret));Assert.That(field.Loadout.E,Is.EqualTo(PlayerSkillId.Bomb));
        Assert.That(fieldResearch.Tokens,Is.EqualTo(3));
        field.BindInputBlocker(scope);Assert.That(fieldResearch.Tokens,Is.EqualTo(3));
        field.GetComponent<PlayerExperience>().AddExperience((int)field.GetComponent<PlayerExperience>().RemainingToNextLevel); field.GetComponent<PlayerBaseStats>().TryClaimAllRewards();
        Assert.That(fieldResearch.Tokens,Is.EqualTo(4));Assert.That(fieldResearch.TryUpgrade(PlayerSkillId.Bomb),Is.True);
        // 이전 허브가 새 필드보다 늦게 정리돼도 예전 강화와 잔액을 저장하지 않아야 합니다.
        _player.SetActive(false);
        var returned=SpawnResearchReplacement(scope,true,8);
        Assert.That(returned.Research.Level(PlayerSkillId.Bomb),Is.EqualTo(3));Assert.That(returned.Research.Level(PlayerSkillId.PlayerTurret),Is.EqualTo(2));
        Assert.That(returned.Research.Tokens,Is.EqualTo(3));Assert.That(returned.Loadout.Q,Is.EqualTo(PlayerSkillId.PlayerTurret));
        Assert.That(returned.Research.TryUpgrade(PlayerSkillId.PlayerTurret),Is.True);
        field.gameObject.SetActive(false);
        returned.BindHub(scope);Assert.That(returned.Research.Tokens,Is.EqualTo(2));
        returned.UnbindHub();returned.gameObject.SetActive(false);
        var next=SpawnResearchReplacement(scope,false,8);
        Assert.That(next.Research.Level(PlayerSkillId.Bomb),Is.EqualTo(3));Assert.That(next.Research.Level(PlayerSkillId.PlayerTurret),Is.EqualTo(3));
        Assert.That(next.Research.Tokens,Is.EqualTo(2));Assert.That(next.Loadout.E,Is.EqualTo(PlayerSkillId.Bomb));
        yield return null;
        Assert.That(next.Research.Tokens,Is.EqualTo(2),"Restored XP must not pay the same level rewards twice.");
    }

    [UnityTest]
    public IEnumerator ResearchDoesNotCopyAcrossDifferentLocalInputScopes()
    {
        using var firstScope=new InputLockService();using var anotherScope=new InputLockService();
        PlayerSkillResearchTestHub.GrantTokens(_research,1);_controller.BindInputBlocker(firstScope);Assert.That(_research.TryUpgrade(PlayerSkillId.Bomb),Is.True);
        var independent=SpawnResearchReplacement(anotherScope,true,0);
        Assert.That(independent.Research.Level(PlayerSkillId.Bomb),Is.EqualTo(1));Assert.That(independent.Research.Tokens,Is.Zero);
        var same=SpawnResearchReplacement(firstScope,false,0);
        Assert.That(same.Research.Level(PlayerSkillId.Bomb),Is.EqualTo(2));Assert.That(same.Research.Tokens,Is.Zero);
        yield break;
    }
    private void UnlockAll()
    {
        Reward();
        foreach(var id in new[]{PlayerSkillId.DualWield,PlayerSkillId.PlayerTurret,PlayerSkillId.EnergyBarrier,PlayerSkillId.LureBeacon})
            Assert.That(_research.TryUnlock(id),Is.True,id.ToString());
    }
    private void ActivateDual(WeaponType weapon)
    {
        Reward();Assert.That(_research.TryUnlock(PlayerSkillId.DualWield),Is.True);
        Assert.That(PlayerSkillResearchTestHub.Assign(_research,1,PlayerSkillId.DualWield),Is.True);
        Assert.That(_controller.TryEquip(0,PlayerSkillId.DualWield),Is.True);
        var selection=_player.GetComponent<PlayerWeaponSelection>();
        if(weapon==WeaponType.Sniper)_player.GetComponent<PlayerArmory>().State.Equip(0,WeaponType.Sniper);
        Assert.That(selection.TrySelectWeapon(weapon),Is.True);
        Assert.That(_controller.TryUseSlot(0),Is.True);
    }
    [UnityTest]
    public IEnumerator BombIsTheOnlyFreeRootAndLevelRewardsUnlockPrerequisitesOnce()
    {
        Assert.That(_research.Tokens,Is.Zero);Assert.That(_research.IsUnlocked(PlayerSkillId.Bomb),Is.True);
        Assert.That(_research.Candidate(0),Is.EqualTo(PlayerSkillId.Bomb));Assert.That(_research.Candidate(1),Is.EqualTo(PlayerSkillId.None));
        Assert.That(_controller.TryEquip(0,PlayerSkillId.PlayerTurret),Is.False);
        Assert.That(_research.CanUnlock(PlayerSkillId.PlayerTurret),Is.False);
        Reward();Assert.That(_research.Tokens,Is.EqualTo(5));
        Assert.That(_research.TryUnlock(PlayerSkillId.EnergyBarrier),Is.False);
        Assert.That(_research.TryUnlock(PlayerSkillId.PlayerTurret),Is.True);
        Assert.That(_research.TryUnlock(PlayerSkillId.PlayerTurret),Is.False);
        Assert.That(_research.Tokens,Is.EqualTo(4));
        _research.enabled=false;_research.enabled=true;
        Assert.That(_research.Tokens,Is.EqualTo(4));
        Assert.That(_research.TryUnlock(PlayerSkillId.EnergyBarrier),Is.True);
        Assert.That(_research.TryUnlock(PlayerSkillId.Portal),Is.False,"Portal still requires the beacon prerequisite.");
        Assert.That(_research.CanUnlock(PlayerSkillId.CryoBurst), Is.False);
        Assert.That(_research.TryUnlock(PlayerSkillId.DualWield), Is.True);
        Assert.That(_research.CanUnlock(PlayerSkillId.PrecisionShot), Is.False);
        Assert.That(_research.CanUnlock(PlayerSkillId.FocusedBarrage), Is.False);
        Assert.That(_research.CanUnlock(PlayerSkillId.CryoBurst), Is.False);
        PlayerSkillResearchTestHub.GrantCombatTokens(_research, 2);
        var ammo = _player.GetComponent<PlayerWeaponAmmo>();
        int baseCapacity = ammo.GetCapacity(WeaponType.DefaultGun);
        int baseRounds = ammo.GetRounds(WeaponType.DefaultGun);
        float sniperReload = ammo.GetReloadDuration(WeaponType.Sniper);
        var spray = _player.GetComponent<PlayerCryoSpray>();
        float baseDuration = spray.SlowDuration;
        float baseRange = spray.Range;
        foreach (var trait in new[] { PlayerPassiveSkill.DefaultGunTrait, PlayerPassiveSkill.SniperTrait, PlayerPassiveSkill.CryoTrait })
            Assert.That(_research.TryUpgradePassive(trait), Is.True);
        Assert.That(ammo.GetCapacity(WeaponType.DefaultGun), Is.EqualTo(baseCapacity + 15));
        Assert.That(ammo.GetRounds(WeaponType.DefaultGun), Is.EqualTo(baseRounds));
        Assert.That(ammo.GetReloadDuration(WeaponType.Sniper), Is.EqualTo(sniperReload).Within(.001f));
        Assert.That(spray.SlowDuration, Is.EqualTo(baseDuration).Within(.001f));
        foreach (var hand in _player.GetComponentsInChildren<PlayerCryoSpray>(true))
            Assert.That(hand.Range, Is.EqualTo(baseRange * 1.35f).Within(.001f));
        Assert.That(_research.CanUnlock(PlayerSkillId.PrecisionShot), Is.True);
        Assert.That(_research.CanUnlock(PlayerSkillId.FocusedBarrage), Is.True);
        Assert.That(_research.CanUnlock(PlayerSkillId.CryoBurst), Is.True);
        yield break;
    }

    [UnityTest]
    public IEnumerator CandidatesCanOnlyChangeInSpaceshipButFieldQEUseAndUpgradesStillWork()
    {
        Reward();
        Assert.That(_research.TryUnlock(PlayerSkillId.PlayerTurret),Is.True);
        Assert.That(_research.TryUpgrade(PlayerSkillId.PlayerTurret),Is.True);
        Assert.That(_research.CanChangeCandidates,Is.False);
        Assert.That(_research.TrySetCandidate(1,PlayerSkillId.PlayerTurret),Is.False);
        Assert.That(PlayerSkillResearchTestHub.Assign(_research,1,PlayerSkillId.PlayerTurret),Is.True);
        Assert.That(_controller.TryEquip(0,PlayerSkillId.PlayerTurret),Is.True);
        Assert.That(_controller.TryEquip(1,PlayerSkillId.Bomb),Is.True);
        int tokens=_research.Tokens;
        _hud=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/InitialStagePlayerHUD.prefab"));SceneManager.MoveGameObjectToScene(_hud,_scene);
        _hud.GetComponent<InitialStagePlayerHUD>().enabled=false;
        _hud.GetComponent<StagePlayerVitalsView>().BindPlayer(_player.GetComponent<PlayerInfo>());
        var status=_hud.GetComponent<PlayerStatusPanel>();Assert.That(status.TryOpen(),Is.True);
        var tree=_hud.GetComponentInChildren<PlayerSkillTreePanel>(true);tree.Open();tree.Select(PlayerSkillId.PlayerTurret);
        var buttons=(Button[])typeof(PlayerSkillTreePanel).GetField("_candidateButtons",Private).GetValue(tree);
        var labels=(TMPro.TMP_Text[])typeof(PlayerSkillTreePanel).GetField("_candidateStates",Private).GetValue(tree);
        foreach(var button in buttons)Assert.That(button.interactable,Is.False);
        foreach(var label in labels)
        {
            Assert.That(label.text,Is.EqualTo("우주선에서 변경"));
            Assert.That(label.font.HasCharacters(label.text),Is.True,"The field guidance needs authored Korean glyphs.");
        }
        Assert.That(tree.Assign(0),Is.False);
        Assert.That(_research.Candidate(0),Is.EqualTo(PlayerSkillId.Bomb));Assert.That(_research.Tokens,Is.EqualTo(tokens));
        tree.Close();status.Close();
        Assert.That(_controller.TryEquip(1,PlayerSkillId.PlayerTurret),Is.True);
        Assert.That(_controller.Loadout.Q,Is.EqualTo(PlayerSkillId.Bomb));
        Assert.That(_controller.Loadout.E,Is.EqualTo(PlayerSkillId.PlayerTurret));
        Assert.That(_controller.TryUseSlot(0),Is.True,"The field can still use a previously configured skill.");
        yield break;
    }
    [UnityTest]
    public IEnumerator FourCandidatesSwapAndReplacingAnEquippedSkillClearsOnlyItsSlot()
    {
        UnlockAll();Assert.That(_controller.TryEquip(0,PlayerSkillId.Bomb),Is.True);
        Assert.That(PlayerSkillResearchTestHub.Assign(_research,1,PlayerSkillId.DualWield),Is.True);
        Assert.That(_controller.TryEquip(1,PlayerSkillId.DualWield),Is.True);
        Assert.That(PlayerSkillResearchTestHub.Assign(_research,0,PlayerSkillId.DualWield),Is.True);
        Assert.That(_research.Candidate(1),Is.EqualTo(PlayerSkillId.Bomb));
        Assert.That(_controller.Loadout.Q,Is.EqualTo(PlayerSkillId.Bomb));
        Assert.That(PlayerSkillResearchTestHub.Assign(_research,1,PlayerSkillId.PlayerTurret),Is.True);
        Assert.That(_controller.Loadout.Q,Is.EqualTo(PlayerSkillId.None));
        Assert.That(_controller.Loadout.E,Is.EqualTo(PlayerSkillId.DualWield));
        Assert.That(_controller.TryUse(PlayerSkillId.Bomb),Is.False);
        Assert.That(PlayerSkillResearchTestHub.Assign(_research,4,PlayerSkillId.Bomb),Is.False);
        yield break;
    }
    [UnityTest]
    public IEnumerator TreeButtonsUnlockAndPopulateRealBottomWedgesWithoutChangingQE()
    {
        Reward();
        using var hub=new PlayerSkillResearchTestHub(_research);
        _hud=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/InitialStagePlayerHUD.prefab"));SceneManager.MoveGameObjectToScene(_hud,_scene);
        _hud.GetComponent<InitialStagePlayerHUD>().enabled=false;
        _hud.GetComponent<Canvas>().enabled=true;
        _hud.GetComponent<StagePlayerVitalsView>().BindPlayer(_player.GetComponent<PlayerInfo>());
        var status=_hud.GetComponent<PlayerStatusPanel>();Assert.That(status.TryOpen(),Is.True);
        var tree=_hud.GetComponentInChildren<PlayerSkillTreePanel>(true);tree.Open();Assert.That(tree.IsOpen&&tree.IsConfigured,Is.True);
        var precision = tree.GetComponentsInChildren<Button>(true).Single(button => button.name == $"{PlayerSkillId.PrecisionShot} Node");
        var precisionTitle = precision.transform.Find("Title").GetComponent<TMPro.TMP_Text>();
        Assert.That(precisionTitle.text, Is.EqualTo("정밀 저격"));
        Assert.That(precisionTitle.font.HasCharacters(precisionTitle.text), Is.True);
        Assert.That(precision.transform.Find("Icon").GetComponent<Image>().sprite, Is.Not.Null);
        tree.Select(PlayerSkillId.DualWield);
        var unlock=(Button)typeof(PlayerSkillTreePanel).GetField("_unlock",Private).GetValue(tree);unlock.onClick.Invoke();
        Assert.That(_research.IsUnlocked(PlayerSkillId.DualWield),Is.True);Assert.That(tree.Assign(3),Is.True);
        var candidateNames=(TMPro.TMP_Text[])typeof(PlayerSkillTreePanel).GetField("_candidateNames",Private).GetValue(tree);
        var candidateStates=(TMPro.TMP_Text[])typeof(PlayerSkillTreePanel).GetField("_candidateStates",Private).GetValue(tree);
        var candidateIcons=(Image[])typeof(PlayerSkillTreePanel).GetField("_candidateIcons",Private).GetValue(tree);
        Assert.That(candidateNames[3].text,Is.EqualTo(PlayerSkillDescriptions.Name(PlayerSkillId.DualWield)));
        Assert.That(candidateStates[3].text,Is.EqualTo("배치됨"));Assert.That(candidateIcons[3].enabled&&candidateIcons[3].sprite!=null,Is.True);
        Assert.That(candidateNames[0].text,Is.EqualTo(PlayerSkillDescriptions.Name(PlayerSkillId.Bomb)));
        _skillsHud=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/PlayerSkillHUD.prefab"));SceneManager.MoveGameObjectToScene(_skillsHud,_scene);
        _skillsHud.GetComponent<PlayerSkillHudSceneBinding>().enabled=false;
        var hud=_skillsHud.GetComponent<PlayerSkillHud>();Assert.That(_controller.BindHud(hud),Is.True);
        Assert.That(_controller.Loadout.Q,Is.EqualTo(PlayerSkillId.None));Assert.That(_controller.Loadout.E,Is.EqualTo(PlayerSkillId.None));
        tree.Select(PlayerSkillId.Hologram);
        unlock.onClick.Invoke();
        Assert.That(tree.Assign(2), Is.True);
        Assert.That(candidateIcons[2].sprite, Is.SameAs(hud.Icon(PlayerSkillId.Hologram)));
        Assert.That(candidateNames[2].text, Is.EqualTo("홀로그램"));
        var statusCanvas=_hud.GetComponent<Canvas>();int order=statusCanvas.sortingOrder;
        statusCanvas.sortingOrder=30000;
        Canvas.ForceUpdateCanvases();
        if (!Application.isBatchMode) ScreenCapture.CaptureScreenshot("Docs/Local/PlayerArmory/skill-tree.png");
        yield return null;yield return null;
        statusCanvas.sortingOrder=order;
        tree.Close();status.Close();hub.Dispose();yield return null;
        Assert.That(_controller.TryEquip(0, PlayerSkillId.DualWield), Is.True);
        Assert.That(_controller.Loadout.Q,Is.EqualTo(PlayerSkillId.DualWield));
    }

    [UnityTest]
    public IEnumerator RemotePrecisionFireCannotSpendNormalAmmoWhenAimExpires()
    {
        var skill = EquipPrecision(upgrade: false);
        var controls = _player.GetComponent<PlayerControlState>();
        controls.BindRemoteAuthority();
        _player.GetComponent<PlayerInputHandler>().enabled = true;
        IFieldCombatBinding host = controls;
        var ammo = _player.GetComponent<PlayerWeaponAmmo>();
        int magazine = ammo.CurrentRounds;
        Vector2 target = (Vector2)_player.transform.position + Vector2.right * 8;
        var normal = new FieldCombatAction(FieldCombatKind.Fire, target.x, target.y);
        var precision = new FieldCombatAction(FieldCombatKind.PrecisionFire, target.x, target.y);

        host.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.SkillQ, target.x, target.y, (byte)PlayerSkillId.PrecisionShot));
        host.QueueRemoteRequest(normal);
        for (int i = 0; i < 3; i++) yield return null;
        Assert.That(skill.RoundsRemaining, Is.EqualTo(PlayerPrecisionShotSkill.ShotLimit),
            "일반 사격 요청으로 정밀 저격 탄을 사용하면 안 됩니다.");

        host.QueueRemoteRequest(precision);
        yield return null;
        yield return null;
        Assert.That(skill.RoundsRemaining, Is.EqualTo(PlayerPrecisionShotSkill.ShotLimit - 1));
        Assert.That(ammo.CurrentRounds, Is.EqualTo(magazine));

        // 게스트가 조준 중에 보낸 클릭을 호스트가 처리하기 전에 조준 시간이 끝납니다.
        host.QueueRemoteRequest(precision);
        _clock.Now += PlayerPrecisionShotSkill.AimDuration;
        yield return null;
        yield return null;
        Assert.That(skill.IsAiming, Is.False);
        Assert.That(ammo.CurrentRounds, Is.EqualTo(magazine));

        host.QueueRemoteRequest(normal);
        host.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.ReleaseFire, target.x, target.y));
        yield return null;
        yield return null;
        Assert.That(ammo.CurrentRounds, Is.EqualTo(magazine - 1), "이후 새 일반 사격은 정상 처리해야 합니다.");
    }

    [UnityTest]
    public IEnumerator PrecisionShotUsesSeparateRoundsAndScalesTheLastRoundWithSkillLevel()
    {
        var skill = EquipPrecision(upgrade: true);
        var selection = _player.GetComponent<PlayerWeaponSelection>();
        Assert.That(selection.CurrentWeapon, Is.EqualTo(WeaponType.DefaultGun));
        Assert.That(selection.IsWeaponAvailable(WeaponType.Sniper), Is.False);
        var cameraObject = new GameObject("Precision camera", typeof(Camera), typeof(MatchCameraFollow));
        SceneManager.MoveGameObjectToScene(cameraObject, _scene);
        cameraObject.GetComponent<Camera>().orthographic = true;
        var follow = cameraObject.GetComponent<MatchCameraFollow>();
        follow.Bind(_player.transform);
        _hud = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/InitialStagePlayerHUD.prefab"));
        SceneManager.MoveGameObjectToScene(_hud, _scene);
        _hud.GetComponent<StagePlayerVitalsView>().BindPlayer(_player.GetComponent<PlayerInfo>());
        var feedback = _hud.GetComponent<PlayerHitFeedback>();
        var beginCamera = typeof(PlayerHitFeedback).GetMethod("BeginCamera", Private);
        var endCamera = typeof(PlayerHitFeedback).GetMethod("EndCamera", Private);
        var advanceFeedback = typeof(PlayerHitFeedback).GetMethod("Advance", Private);

        float RecoilOffset()
        {
            var camera = follow.Manager.OutputCamera;
            Vector3 before = camera.transform.position;
            beginCamera.Invoke(feedback, new object[] { camera });
            float offset = camera.transform.position.x - before.x;
            endCamera.Invoke(feedback, new object[] { camera });
            Assert.That(camera.transform.position, Is.EqualTo(before));
            return offset;
        }

        var target = PrecisionTarget(new Vector2(8, 0));
        Aim(Vector2.right * 8);
        yield return null;
        Assert.That(_controller.TryUseSlot(0), Is.True);
        Assert.That(DisplayedWeapon(selection), Is.EqualTo(WeaponType.Sniper));
        Assert.That(selection.CurrentWeapon, Is.EqualTo(WeaponType.DefaultGun));
        Assert.That(selection.TrySelectWeapon(WeaponType.CryoBlaster), Is.False);
        Assert.That(follow.Manager.HasOverride, Is.True);
        Assert.That(skill.RoundsRemaining, Is.EqualTo(3));
        Assert.That(skill.FinisherBonus, Is.EqualTo(.345f).Within(.0001f));
        var attack = _player.GetComponent<PlayerAttack>();
        Assert.That(attack.TryFire(), Is.False);
        Assert.That(attack.TryGetWeaponStats(WeaponType.Sniper, 0, out var stats), Is.True);
        var ammo = _player.GetComponent<PlayerWeaponAmmo>();
        int magazine = ammo.CurrentRounds, sniperRounds = ammo.GetRounds(WeaponType.Sniper);
        WeaponType? shotWeapon = null;
        attack.ShotFired += weapon => shotWeapon = weapon;
        var position = (Vector2)target.transform.position + Vector2.up * .3f;
        var weaponVisual = _player.GetComponent<PlayerWeaponVisual>();
        object[] aim = { Vector2.zero, 0f };
        foreach (var offset in new[] { new Vector2(-8f, 5f), new Vector2(5f, -8f), new Vector2(1f, 9f) })
        {
            Aim(offset);
            Assert.That(typeof(PlayerAttack).GetMethod("TryGetPrecisionAim", Private).Invoke(attack, aim), Is.True);
            var cursor = (Vector2)_player.transform.position + offset;
            Assert.That(Vector2.Angle(weaponVisual.Renderer.transform.right, cursor - (Vector2)aim[0]), Is.LessThan(.1f));
        }
        Aim(position - (Vector2)_player.transform.position);
        Assert.That(typeof(PlayerAttack).GetMethod("TryGetPrecisionAim", Private).Invoke(attack, aim), Is.True);
        var muzzle = (Vector2)aim[0];
        Assert.That(FirePrecision(skill, position), Is.True);
        int baseDamage = Mathf.RoundToInt(stats.Damage);
        Assert.That(target.CurrentHealth, Is.EqualTo(500 - baseDamage));
        Assert.That(RecoilOffset(), Is.LessThan(-.1f));
        var flash = skill.transform.Find("Precision muzzle flash").GetComponent<SpriteRenderer>();
        var spark = skill.transform.Find("Precision hit spark").GetComponent<SpriteRenderer>();
        Assert.That(flash.enabled && spark.enabled, Is.True);
        Assert.That(flash.sprite.name, Is.EqualTo("Muzzle_00"));
        Assert.That(spark.sprite.name, Is.EqualTo("Ground_00"));
        var firstImpactFrame = spark.sprite;
        Assert.That((Vector2)flash.transform.position, Is.EqualTo(muzzle));
        Assert.That((Vector2)spark.transform.position, Is.EqualTo(position));
        Assert.That(skill.transform.Find("Precision scorch mark"), Is.Null);
        Assert.That(skill.transform.Find("Precision shot bullet"), Is.Null);

        _clock.Now += .12;
        var updateShotEffects = typeof(PlayerPrecisionShotSkill).GetMethod("UpdateShotEffects", Private);
        Vector3 playerPosition = _player.transform.position;
        _player.transform.position += Vector3.up;
        target.transform.position += Vector3.up * .25f;
        updateShotEffects.Invoke(skill, null);
        Assert.That(flash.enabled, Is.False);
        Assert.That(spark.enabled, Is.True);
        Assert.That(spark.sprite, Is.Not.SameAs(firstImpactFrame));
        Assert.That((Vector2)spark.transform.position, Is.EqualTo(position));
        target.transform.position -= Vector3.up * .25f;
        _player.transform.position = playerPosition;
        Physics2D.SyncTransforms();
        Assert.That(FirePrecision(skill, position), Is.False);
        _clock.Now += .28;
        advanceFeedback.Invoke(feedback, new object[] { .4f });
        Assert.That(RecoilOffset(), Is.Zero);
        Assert.That(FirePrecision(skill, position), Is.True);
        Assert.That(RecoilOffset(), Is.LessThan(-.1f));
        Assert.That(target.CurrentHealth, Is.EqualTo(500 - baseDamage * 2));
        _clock.Now += .4;
        updateShotEffects.Invoke(skill, null);
        Assert.That(flash.enabled, Is.False);
        advanceFeedback.Invoke(feedback, new object[] { .4f });
        Assert.That(FirePrecision(skill, position), Is.True);
        Assert.That(RecoilOffset(), Is.LessThan(-.1f));
        Assert.That(flash.enabled, Is.True, "The last round keeps its flash after precision stance ends.");
        Assert.That(target.CurrentHealth, Is.EqualTo(500 - baseDamage * 2 - Mathf.RoundToInt(stats.Damage * 1.345f)));
        Assert.That(shotWeapon, Is.EqualTo(WeaponType.Sniper));
        Assert.That(ammo.CurrentRounds, Is.EqualTo(magazine));
        Assert.That(ammo.GetRounds(WeaponType.Sniper), Is.EqualTo(sniperRounds));
        Assert.That(DisplayedWeapon(selection), Is.EqualTo(WeaponType.DefaultGun));
        Assert.That(selection.CanSelectWeapon, Is.True);
        Assert.That(skill.IsAiming || follow.Manager.HasOverride, Is.False);
        Assert.That(skill.RemainingCooldown, Is.EqualTo(24.2f).Within(.001f));
        var finisher = skill.GetComponentsInChildren<SpriteRenderer>().Single(s => s.name == "Precision hit spark" && s.enabled);
        Assert.That(finisher.sprite.name, Is.EqualTo("Finisher_00"));
        Assert.That((Vector2)finisher.transform.position, Is.EqualTo(position));
        Assert.That(skill.transform.Find("Precision final shockwave"), Is.Null);
        Assert.That(skill.transform.Find("Precision scorch mark"), Is.Null);
        _clock.Now += .5;
        updateShotEffects.Invoke(skill, null);
        Assert.That(finisher.enabled || flash.enabled, Is.False);
    }

    [UnityTest]
    public IEnumerator PrecisionShotLastRoundBoostsAllTargetsAndRollsCriticalOnce()
    {
        var skill = EquipPrecision(upgrade: false);
        var first = PrecisionTarget(new Vector2(8f, -.45f));
        var second = PrecisionTarget(new Vector2(8f, .65f));
        var edge = PrecisionTarget(new Vector2(8f, 1.3f));
        var outside = PrecisionTarget(new Vector2(8f, 2.4f));
        var extraHitbox = first.gameObject.AddComponent<CircleCollider2D>();
        extraHitbox.isTrigger = true;
        extraHitbox.radius = .4f;
        Physics2D.SyncTransforms();
        Aim(Vector2.right * 8f);
        yield return null;

        var attack = _player.GetComponent<PlayerAttack>();
        Assert.That(attack.TryGetWeaponStats(WeaponType.Sniper, 0, out var stats), Is.True);
        int normal = Mathf.RoundToInt(stats.Damage);
        Vector2 center = (Vector2)_player.transform.position + Vector2.right * 8f;
        Assert.That(_controller.TryUseSlot(0), Is.True);
        Assert.That(FirePrecision(skill, center), Is.True);
        Assert.That(first.CurrentHealth, Is.EqualTo(500 - normal));
        Assert.That(second.CurrentHealth, Is.EqualTo(500 - normal));
        Assert.That(edge.CurrentHealth, Is.EqualTo(500 - normal), "A hurtbox just outside the old aim radius must now count.");
        Assert.That(outside.CurrentHealth, Is.EqualTo(500));
        var firstBurst = skill.GetComponentsInChildren<SpriteRenderer>().Single(s => s.name == "Precision hit spark" && s.enabled);
        Assert.That((Vector2)firstBurst.transform.position, Is.EqualTo(center));
        Assert.That(skill.RoundsRemaining, Is.EqualTo(2));
        _clock.Now += .4;
        Assert.That(FirePrecision(skill, center + Vector2.down * 1.1f), Is.True);
        Assert.That(first.CurrentHealth, Is.EqualTo(500 - 2 * normal));
        Assert.That(second.CurrentHealth, Is.EqualTo(500 - normal));

        var lastOnly = PrecisionTarget(new Vector2(8f, .2f));
        var playerStats = _player.GetComponent<PlayerBaseStats>();
        Assert.That(playerStats.TryInvest(PlayerBaseStat.CriticalChance), Is.True);
        Assert.That(playerStats.CriticalChance, Is.InRange(.001f, .999f));
        using var random = new RandomService(19);
        using var expectedRandom = new RandomService(19);
        const string streamId = "combat/player-critical";
        typeof(PlayerBaseStats).GetField("_criticalRandom", Private).SetValue(playerStats, random.GetStream(streamId));
        bool critical = expectedRandom.GetStream(streamId).Chance(playerStats.CriticalChance);
        var statsSettings = (PlayerBaseStatsSettings)typeof(PlayerBaseStats).GetField("_settings", Private).GetValue(playerStats);
        int finisher = Mathf.RoundToInt(stats.Damage * 1.3f * (critical ? statsSettings.CriticalDamageMultiplier : 1f));
        _clock.Now += .4;
        typeof(PlayerPrecisionShotSkill).GetMethod("UpdateShotEffects", Private).Invoke(skill, null);
        Assert.That(FirePrecision(skill, center), Is.True);
        Assert.That(random.Capture().Streams.Single().State, Is.EqualTo(expectedRandom.Capture().Streams.Single().State));
        Assert.That(first.CurrentHealth, Is.EqualTo(500 - 2 * normal - finisher));
        Assert.That(second.CurrentHealth, Is.EqualTo(500 - normal - finisher));
        Assert.That(lastOnly.CurrentHealth, Is.EqualTo(500 - finisher));
        Assert.That(edge.CurrentHealth, Is.EqualTo(500 - normal - finisher));
        Assert.That(outside.CurrentHealth, Is.EqualTo(500));
        var finalBurst = skill.GetComponentsInChildren<SpriteRenderer>().Single(s => s.name == "Precision hit spark" && s.enabled);
        Assert.That((Vector2)finalBurst.transform.position, Is.EqualTo(center));
    }

    [UnityTest]
    public IEnumerator PrecisionShotBurstsAtGroundTilesButNotEmptySpace()
    {
        var skill = EquipPrecision(upgrade: false);
        var grid = new GameObject("Precision ground test grid", typeof(Grid));
        SceneManager.MoveGameObjectToScene(grid, _scene);
        grid.transform.position = _player.transform.position;
        var groundObject = new GameObject("Precision ground test tiles", typeof(Tilemap), typeof(TilemapCollider2D));
        groundObject.transform.SetParent(grid.transform, false);
        var ground = groundObject.GetComponent<Tilemap>();
        var tile = ScriptableObject.CreateInstance<Tile>();
        Vector2 groundPoint = (Vector2)_player.transform.position + new Vector2(8.5f, .5f);
        ground.SetTile(ground.WorldToCell(groundPoint), tile);
        try
        {
            Aim(Vector2.right * 8f);
            yield return null;
            Assert.That(_controller.TryUseSlot(0), Is.True);
            Assert.That(FirePrecision(skill, groundPoint + Vector2.right * 2f), Is.True);
            Assert.That(skill.transform.Find("Precision hit spark"), Is.Null);
            _clock.Now += .4;
            Assert.That(FirePrecision(skill, groundPoint), Is.True);
            var spark = skill.transform.Find("Precision hit spark").GetComponent<SpriteRenderer>();
            Assert.That(spark.enabled, Is.True);
            Assert.That(spark.sprite.name, Is.EqualTo("Ground_00"));
            Assert.That((Vector2)spark.transform.position, Is.EqualTo(groundPoint));
            Assert.That(skill.transform.Find("Precision scorch mark"), Is.Null);
        }
        finally { Object.Destroy(tile); }
    }

    [UnityTest]
    public IEnumerator PrecisionShotHitsThroughWallsCancelsOnDashAndRestoresCooldown()
    {
        var skill = EquipPrecision(upgrade: false);
        var selection = _player.GetComponent<PlayerWeaponSelection>();
        Assert.That(selection.TrySelectWeapon(WeaponType.Spanner), Is.True);
        var target = PrecisionTarget(new Vector2(8, 0));
        var wall = new GameObject("Precision line of sight test");
        SceneManager.MoveGameObjectToScene(wall, _scene);
        wall.transform.position = _player.transform.position + Vector3.right * 5;
        var wallCollider = wall.AddComponent<BoxCollider2D>();
        wallCollider.size = new Vector2(1, 6);
        Aim(Vector2.right * 8);
        Physics2D.SyncTransforms();
        yield return null;
        Assert.That(_controller.TryUseSlot(0), Is.True);
        Assert.That(selection.Spanner.gameObject.activeSelf, Is.False);
        var attack = _player.GetComponent<PlayerAttack>();
        object[] aim = { Vector2.zero, 0f };
        Assert.That(typeof(PlayerAttack).GetMethod("TryGetPrecisionAim", Private).Invoke(attack, aim), Is.True);
        Assert.That(Physics2D.LinecastAll((Vector2)aim[0], target.transform.position)
            .Any(hit => hit.collider == wallCollider), Is.True, "The wall must cross the shot path.");
        Assert.That(attack.TryGetWeaponStats(WeaponType.Sniper, 0, out var stats), Is.True);
        Assert.That(FirePrecision(skill, target.transform.position), Is.True);
        Assert.That(target.CurrentHealth, Is.EqualTo(500 - Mathf.RoundToInt(stats.Damage)));
        Assert.That(skill.RoundsRemaining, Is.EqualTo(2));
        var spark = skill.transform.Find("Precision hit spark").GetComponent<SpriteRenderer>();
        Assert.That(spark.enabled, Is.True);
        Assert.That(spark.sprite.name, Is.EqualTo("Ground_00"));
        Assert.That((Vector2)spark.transform.position, Is.EqualTo((Vector2)target.transform.position));

        var (writer, context, codec) = LoadoutCheckpoint();
        var saved = writer.Capture(context, codec);
        var data = LoadoutData(context, saved);
        using (var step = writer.PrepareRestore(new CheckpointRestoreContext(context, data, CheckpointRestorePolicy.Default), saved, codec))
        {
            step.Apply();
            Assert.That(skill.IsAiming, Is.False);
            Assert.That(selection.Spanner.gameObject.activeSelf, Is.True);
            Assert.That(spark.enabled, Is.False);
            Assert.That(skill.RemainingCooldown, Is.EqualTo(25f).Within(.001f));
            Assert.That(_controller.Loadout.Q, Is.EqualTo(PlayerSkillId.PrecisionShot));
            step.Rollback();
        }
        Assert.That(skill.RoundsRemaining, Is.EqualTo(2));
        Assert.That(DisplayedWeapon(selection), Is.EqualTo(WeaponType.Sniper));
        _player.GetComponent<PlayerInputHandler>().enabled = true;
        _player.GetComponent<PlayerMovement>().enabled = true;
        Assert.That(_player.GetComponent<PlayerDash>().TryDash(), Is.True);
        Assert.That(skill.IsAiming, Is.False);
        Assert.That(selection.Spanner.gameObject.activeSelf, Is.True);
        Assert.That(skill.RemainingCooldown, Is.GreaterThan(0));
        _clock.Now = 25;
        Assert.That(_controller.TryUseSlot(0), Is.True);
        _clock.Now += PlayerPrecisionShotSkill.AimDuration;
        yield return null;
        Assert.That(skill.IsAiming, Is.False);
        Assert.That(DisplayedWeapon(selection), Is.EqualTo(WeaponType.Spanner));
    }

    private PlayerPrecisionShotSkill EquipPrecision(bool upgrade)
    {
        Reward();
        Assert.That(_research.TryUnlock(PlayerSkillId.PrecisionShot), Is.False);
        Assert.That(_research.TryUnlock(PlayerSkillId.DualWield), Is.True);
        UnlockWeaponSkill(PlayerSkillId.PrecisionShot, PlayerPassiveSkill.SniperTrait);
        if (upgrade) Assert.That(_research.TryUpgrade(PlayerSkillId.PrecisionShot), Is.True);
        Assert.That(PlayerSkillResearchTestHub.Assign(_research, 1, PlayerSkillId.PrecisionShot), Is.True);
        Assert.That(_controller.TryEquip(0, PlayerSkillId.PrecisionShot), Is.True);
        return _player.GetComponent<PlayerPrecisionShotSkill>();
    }

    private void UnlockWeaponSkill(PlayerSkillId skill, PlayerPassiveSkill trait)
    {
        Assert.That(_research.TryUpgradePassive(trait), Is.True);
        Assert.That(_research.TryUnlock(skill), Is.True);
    }

    [UnityTest]
    public IEnumerator CryoBurstUsesTheHeldSlotAndCapsDamageSlowAndRadiusAtFiveSeconds()
    {
        EquipPrecision(upgrade: false);
        PlayerSkillResearchTestHub.GrantCombatTokens(_research, 2);
        UnlockWeaponSkill(PlayerSkillId.FocusedBarrage, PlayerPassiveSkill.DefaultGunTrait);
        UnlockWeaponSkill(PlayerSkillId.CryoBurst, PlayerPassiveSkill.CryoTrait);
        Assert.That(PlayerSkillResearchTestHub.Assign(_research, 2, PlayerSkillId.CryoBurst), Is.True);
        Assert.That(_controller.TryEquip(1, PlayerSkillId.CryoBurst), Is.True);
        var near = PrecisionTarget(Vector2.right * 2);
        var halfwayTarget = PrecisionTarget(Vector2.left * 7);
        var further = PrecisionTarget(Vector2.left * 14);
        var outside = PrecisionTarget(Vector2.right * 18);
        near.gameObject.AddComponent<CircleCollider2D>().isTrigger = true;
        var slow = near.gameObject.AddComponent<PlayerCryoSprayTests.SlowProbe>();
        var movement = halfwayTarget.gameObject.AddComponent<EnemyMovement>();
        further.gameObject.AddComponent<BossDamageRule>();
        var bossMovement = further.gameObject.AddComponent<EnemyMovement>();
        var input = _player.GetComponent<PlayerInputHandler>();
        var selection = _player.GetComponent<PlayerWeaponSelection>();
        Assert.That(selection.TrySelectWeapon(WeaponType.Spanner), Is.True);
        input.enabled = true;
        var keyboard = InputSystem.AddDevice<Keyboard>();
        var settings = InputSystem.settings;
        var previousBackground = settings.backgroundBehavior;
        var previousEditor = settings.editorInputBehaviorInPlayMode;
        settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        try
        {
            Sample(Key.E);
            Assert.That(DisplayedWeapon(selection), Is.EqualTo(WeaponType.CryoBlaster));
            Assert.That(selection.CurrentWeapon, Is.EqualTo(WeaponType.Spanner));
            _clock.Now = 2.5;
            Sample(Key.E);
            Assert.That(near.CurrentHealth, Is.EqualTo(500));
            var cryo = _player.GetComponent<PlayerCryoBurstSkill>();
            typeof(PlayerCryoBurstSkill).GetMethod("LateUpdate", Private).Invoke(cryo, null);
            var groundIce = (SpriteRenderer)typeof(PlayerCryoBurstSkill).GetField("_groundIce", Private).GetValue(cryo);
            Assert.That(groundIce.sprite, Is.Not.Null);
            Assert.That(groundIce.transform.parent, Is.Null);
            Assert.That(groundIce.sortingLayerName, Is.EqualTo("Territory"));
            Assert.That(groundIce.sharedMaterial.shader.name, Does.Contain("Unlit").Or.EqualTo("Sprites/Default"));
            var halfIce = groundIce.sprite;
            var gauge = _player.transform.Find("Cryo Charge Fill").GetComponent<SpriteRenderer>();
            Assert.That(gauge.enabled, Is.True);
            Assert.That(gauge.bounds.min.y, Is.GreaterThan(_player.GetComponent<SpriteRenderer>().bounds.max.y));
            float halfWidth = gauge.transform.localScale.x;
            Sample();
            Assert.That(gauge.enabled, Is.False);
            Assert.That(DisplayedWeapon(selection), Is.EqualTo(WeaponType.Spanner));
            Assert.That(near.CurrentHealth, Is.EqualTo(455));
            Assert.That(slow.Calls, Is.EqualTo(1));
            Assert.That(slow.Multiplier, Is.EqualTo(.7f).Within(.001f));
            Assert.That(slow.Duration, Is.EqualTo(3f));
            Assert.That(movement.SlowSpeedMultiplier, Is.EqualTo(.7f).Within(.001f));
            Assert.That(halfwayTarget.CurrentHealth, Is.EqualTo(455));
            Assert.That(further.CurrentHealth, Is.EqualTo(500));
            var burstRadius = typeof(PlayerCryoBurstSkill).GetField("_burstRadius", Private);
            Assert.That((float)burstRadius.GetValue(cryo), Is.EqualTo(8.75f).Within(.001f));
            Assert.That(_controller.RemainingCooldown(PlayerSkillId.CryoBurst), Is.EqualTo(35f).Within(.001f));
            Assert.That(_player.transform.Find("Cryo Burst Shards").GetComponent<SpriteRenderer>().sprite, Is.Not.Null);

            Assert.That(_controller.TryEquip(0, PlayerSkillId.CryoBurst), Is.True);
            _clock.Now = 40;
            PlayerSkillResearchTestHub.GrantTokens(_research, 1);
            Assert.That(_research.TryUnlock(PlayerSkillId.Hologram), Is.True);
            Assert.That(PlayerSkillResearchTestHub.Assign(_research, 3, PlayerSkillId.Hologram), Is.True);
            Assert.That(_controller.TryEquip(1, PlayerSkillId.Hologram), Is.True);
            Aim(Vector2.right * 36);
            Assert.That(_controller.TryUseSlot(1), Is.True);
            Sample(Key.Q);
            _clock.Now = 47;
            Sample(Key.Q);
            Assert.That(near.CurrentHealth, Is.EqualTo(455), "Full charge waits for key release.");
            typeof(PlayerCryoBurstSkill).GetMethod("LateUpdate", Private).Invoke(cryo, null);
            Assert.That(groundIce.sprite, Is.Not.EqualTo(halfIce));
            Assert.That(gauge.transform.localScale.x, Is.EqualTo(halfWidth * 2).Within(.001f));
            var copyIce = (SpriteRenderer)typeof(PlayerCryoBurstSkill).GetField("_projectedIce", Private).GetValue(cryo);
            Assert.That(copyIce.enabled, Is.True);
            Assert.That(copyIce.sprite, Is.EqualTo(groundIce.sprite));
            Assert.That(copyIce.transform.position.x - groundIce.transform.position.x, Is.EqualTo(36).Within(.01f));
            Sample();
            Assert.That(near.CurrentHealth, Is.EqualTo(365));
            Assert.That(slow.Multiplier, Is.EqualTo(.4f).Within(.001f));
            Assert.That(movement.SlowSpeedMultiplier, Is.LessThan(.001f));
            Assert.That(bossMovement.SlowSpeedMultiplier, Is.EqualTo(.4f).Within(.001f));
            Assert.That((float)burstRadius.GetValue(cryo), Is.EqualTo(16f).Within(.001f));
            Assert.That(further.CurrentHealth, Is.EqualTo(410));
            Assert.That(outside.CurrentHealth, Is.EqualTo(500));
            _clock.Now += .16;
            typeof(PlayerCryoBurstSkill).GetMethod("LateUpdate", Private).Invoke(cryo, null);
            var rising = _player.transform.Find("Cryo Ice Crystal 5");
            var foot = rising.position;
            float initialHeight = rising.localScale.y;
            _clock.Now += .09;
            typeof(PlayerCryoBurstSkill).GetMethod("LateUpdate", Private).Invoke(cryo, null);
            Assert.That(rising.position, Is.EqualTo(foot));
            Assert.That(rising.localScale.y, Is.GreaterThan(initialHeight));
            var spike = rising.GetComponent<SpriteRenderer>();
            var copy = _player.transform.Find("Projected Cryo Ice Crystal 5").GetComponent<SpriteRenderer>();
            Assert.That(spike.enabled && copy.enabled, Is.True);
            Assert.That(spike.sprite.name, Is.EqualTo("CryoSpire"));
            Assert.That(spike.sharedMaterial.shader.name, Is.EqualTo("Player/CryoSpire"));
            Assert.That(copy.sprite, Is.EqualTo(spike.sprite));
            Assert.That(copy.transform.localScale, Is.EqualTo(spike.transform.localScale));
            Assert.That(copy.transform.position.x - spike.transform.position.x, Is.EqualTo(36).Within(.01f));
            Assert.That(gauge.enabled, Is.False);
            _clock.Now += 1;
            typeof(PlayerCryoBurstSkill).GetMethod("LateUpdate", Private).Invoke(cryo, null);
            Assert.That(spike.enabled || copy.enabled || copyIce.enabled || groundIce.enabled, Is.False);
            _clock.Now = 48.99;
            Assert.That(movement.SlowSpeedMultiplier, Is.LessThan(.001f));
            _clock.Now = 49;
            Assert.That(movement.SlowSpeedMultiplier, Is.EqualTo(.4f).Within(.001f));
            _clock.Now = 50;
            Assert.That(bossMovement.SlowSpeedMultiplier, Is.EqualTo(1f));
            _clock.Now = 51.99;
            Assert.That(movement.SlowSpeedMultiplier, Is.EqualTo(.4f).Within(.001f));
            _clock.Now = 52;
            Assert.That(movement.SlowSpeedMultiplier, Is.EqualTo(1f));
        }
        finally
        {
            settings.backgroundBehavior = previousBackground;
            settings.editorInputBehaviorInPlayMode = previousEditor;
            InputSystem.RemoveDevice(keyboard);
        }

        void Sample(params Key[] keys)
        {
            keyboard.MakeCurrent();
            InputSystem.Update();
            InputState.Change(keyboard, new KeyboardState(keys), InputState.currentUpdateType);
            typeof(PlayerInputHandler).GetMethod("Update", Private).Invoke(input, null);
            typeof(PlayerSkillController).GetMethod("Update", Private).Invoke(_controller, null);
        }
        yield break;
    }

    [UnityTest]
    public IEnumerator FocusedBarrageLocksTheStartingAimFiresTwelveShotsAndRestoresItsCooldown()
    {
        EquipPrecision(upgrade: false);
        PlayerSkillResearchTestHub.GrantTokens(_research, 1);
        UnlockWeaponSkill(PlayerSkillId.FocusedBarrage, PlayerPassiveSkill.DefaultGunTrait);
        Assert.That(_research.TryUpgrade(PlayerSkillId.FocusedBarrage), Is.True);
        Assert.That(_controller.UpgradeStatValue(PlayerSkillId.FocusedBarrage), Is.EqualTo(20.7f).Within(.01f));
        Assert.That(PlayerSkillResearchTestHub.Assign(_research, 2, PlayerSkillId.FocusedBarrage), Is.True);
        Assert.That(_controller.TryEquip(1, PlayerSkillId.FocusedBarrage), Is.True);
        var attack = _player.GetComponent<PlayerAttack>();
        var selection = _player.GetComponent<PlayerWeaponSelection>();
        Assert.That(selection.TrySelectWeapon(WeaponType.Spanner), Is.True);
        int shots = 0;
        attack.ShotFired += _ => shots++;
        Aim(Vector2.right * 8);
        Assert.That(_controller.TryUseSlot(1), Is.True);
        Assert.That(DisplayedWeapon(selection), Is.EqualTo(WeaponType.DefaultGun));
        var first = Bullets();
        Assert.That(first.Length, Is.EqualTo(1));
        Assert.That(Mathf.Abs(Mathf.DeltaAngle(first[0].transform.eulerAngles.z, 0)), Is.LessThan(.1f));
        var flash = _player.transform.Find("Focused Barrage Flash").GetComponent<SpriteRenderer>();
        Assert.That(flash.sprite, Is.Not.Null);
        Assert.That(_controller.TryUseSlot(0), Is.False);
        Assert.That(attack.TryFire(), Is.False);

        Aim(Vector2.up * 8);
        _clock.Now += .13;
        yield return null;
        var next = Bullets().Except(first).ToArray();
        Assert.That(next.Length, Is.EqualTo(1));
        Assert.That(Mathf.Abs(Mathf.DeltaAngle(next[0].transform.eulerAngles.z, 0)), Is.LessThan(.1f));

        var (writer, context, codec) = LoadoutCheckpoint();
        var saved = writer.Capture(context, codec);
        using var step = writer.PrepareRestore(new CheckpointRestoreContext(context, LoadoutData(context, saved), CheckpointRestorePolicy.Default), saved, codec);
        for (int i = 2; i < 12; i++)
        {
            _clock.Now += .13;
            yield return null;
        }
        Assert.That(shots, Is.EqualTo(12));
        Assert.That(flash.sprite.name, Does.StartWith("FocusedBarrageFinal"));
        _clock.Now += .2;
        yield return null;
        Assert.That(DisplayedWeapon(selection), Is.EqualTo(WeaponType.Spanner));
        step.Apply();
        Assert.That(_controller.Loadout.E, Is.EqualTo(PlayerSkillId.FocusedBarrage));
        Assert.That(_controller.RemainingCooldown(PlayerSkillId.FocusedBarrage), Is.EqualTo(29.87f).Within(.01f));
        Assert.That(_research.Level(PlayerSkillId.FocusedBarrage), Is.EqualTo(2));
        Assert.That(_controller.TryUseSlot(0), Is.True, "A checkpoint restore ends the running barrage.");

        PlayerBullet[] Bullets() => _scene.GetRootGameObjects().Select(root => root.GetComponent<PlayerBullet>())
            .Where(bullet => bullet != null).ToArray();
    }

    [UnityTest]
    public IEnumerator FocusedBarrageBulletStopsAtTheFirstWall()
    {
        EquipPrecision(upgrade: false);
        UnlockWeaponSkill(PlayerSkillId.FocusedBarrage, PlayerPassiveSkill.DefaultGunTrait);
        Assert.That(PlayerSkillResearchTestHub.Assign(_research, 2, PlayerSkillId.FocusedBarrage), Is.True);
        Assert.That(_controller.TryEquip(1, PlayerSkillId.FocusedBarrage), Is.True);
        var wall = new GameObject("Focused barrage wall");
        SceneManager.MoveGameObjectToScene(wall, _scene);
        wall.transform.position = _player.transform.position + new Vector3(2.4f, .18f, 0);
        wall.AddComponent<BoxCollider2D>().size = new Vector2(.1f, 2.4f);
        Physics2D.SyncTransforms();
        Aim(Vector2.right * 8);
        Assert.That(_controller.TryUseSlot(1), Is.True);
        PlayerBullet blocked = _scene.GetRootGameObjects().Select(root => root.GetComponent<PlayerBullet>())
            .Single(bullet => bullet != null && Mathf.Abs(Mathf.DeltaAngle(bullet.transform.eulerAngles.z, 0)) < .1f);
        for (int i = 0; i < 4 && blocked != null; i++) yield return new WaitForFixedUpdate();
        Assert.That(blocked == null, Is.True, "The rightward bullet must retire at the wall while game time is held before lifetime expiry.");
    }

    [UnityTest]
    public IEnumerator VersionSevenLoadoutRestoresPrecisionAndLeavesFocusedBarrageLocked()
    {
        var (writer, context, codec) = LoadoutCheckpoint();
        var saved = codec.Write(writer.Key, 7, CheckpointSectionKind.World, w =>
        {
            codec.WriteText(w, "tree-player");
            w.Write((int)PlayerSkillId.PrecisionShot);
            w.Write((int)PlayerSkillId.None);
            w.Write(true);
            w.Write(1); w.Write(20); w.Write((1 << 1) | (1 << 6) | (1 << 7));
            foreach (int candidate in new[] { 1, 7, 0, 0 }) w.Write(candidate);
            foreach (int upgrade in new[] { 0, 0, 0, 0, 0, 0, 0, 1 }) w.Write(upgrade);
            w.Write(0);
            w.Write(20); w.Write(4); w.Write(0);
            w.Write(12f);
        });
        using var step = writer.PrepareRestore(new CheckpointRestoreContext(context, LoadoutData(context, saved), CheckpointRestorePolicy.Default), saved, codec);
        step.Apply();
        Assert.That(_controller.Loadout.Q, Is.EqualTo(PlayerSkillId.PrecisionShot));
        Assert.That(_controller.RemainingCooldown(PlayerSkillId.PrecisionShot), Is.EqualTo(12f).Within(.001f));
        Assert.That(_research.Level(PlayerSkillId.PrecisionShot), Is.EqualTo(2));
        Assert.That(_research.IsUnlocked(PlayerSkillId.FocusedBarrage), Is.False);
        yield break;
    }

    private static WeaponType DisplayedWeapon(PlayerWeaponSelection selection) =>
        (WeaponType)typeof(PlayerWeaponSelection).GetProperty("DisplayedWeapon", Private).GetValue(selection);

    [UnityTest]
    public IEnumerator PrecisionScopeStaysVisibleWithTheUiPointerAndClearsWhenAimEnds()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<CombatCursorView>("Assets/Prefabs/UI/Common/CombatCursor.prefab");
        var view = Object.Instantiate(prefab);
        SceneManager.MoveGameObjectToScene(view.gameObject, _scene);
        var point = new Vector2(Screen.width * .7f, Screen.height * .4f);
        view.Present(point, true, 3);
        var mask = view.GetComponentInChildren<CombatPrecisionScope>();
        Assert.That(mask, Is.Not.Null);
        Assert.That(mask.raycastTarget, Is.False);
        Assert.That(view.Reticle.gameObject.activeSelf, Is.False);
        Assert.That(mask.transform.Find("Precision rounds").childCount, Is.EqualTo(3));
        Assert.That(view.GetComponentsInChildren<RawImage>(true).Any(image => image.name == "Precision aim ring"), Is.False);
        Canvas.ForceUpdateCanvases();
        Assert.That(mask.material.shader.name, Is.EqualTo("The Developer/UI/CombatPrecisionScope"));
        Assert.That(mask.material.shader.isSupported, Is.True);
        Assert.That(mask.material.GetFloat("_OpeningFront"), Is.GreaterThan(0f));
        yield return new WaitForSecondsRealtime(.33f);
        const float scopeDiameter = 160f;
        view.Present(point, false, 2, scopeDiameter: scopeDiameter);
        Canvas.ForceUpdateCanvases();
        Assert.That(mask.gameObject.activeInHierarchy, Is.True);
        Assert.That(mask.color.a, Is.EqualTo(.84f).Within(.001f));
        Assert.That(mask.canvasRenderer.GetMesh().vertexCount, Is.EqualTo(4));
        Assert.That(mask.material.GetFloat("_ScopeRadius") * mask.canvas.scaleFactor,
            Is.EqualTo(scopeDiameter * .5f).Within(.5f));
        Assert.That(mask.material.GetFloat("_OpeningProgress"), Is.EqualTo(1f));
        Assert.That(mask.material.GetFloat("_OpeningFront"), Is.LessThan(0f));
        Assert.That(view.Reticle.gameObject.activeSelf, Is.False);
        view.Present(point, true);
        Assert.That(mask.gameObject.activeSelf, Is.False);
        Assert.That(view.Reticle.gameObject.activeInHierarchy, Is.True);
    }

    [UnityTest]
    public IEnumerator PrecisionScopeRecoilReturnsToSizeAndTheLastShotFadesOut()
    {
        var prefab = AssetDatabase.LoadAssetAtPath<CombatCursorView>("Assets/Prefabs/UI/Common/CombatCursor.prefab");
        var view = Object.Instantiate(prefab);
        SceneManager.MoveGameObjectToScene(view.gameObject, _scene);
        var point = new Vector2(Screen.width * .5f, Screen.height * .5f);
        const float diameter = 160f;
        var shotAt = typeof(CombatCursorView).GetField("_scopeShotAt", Private);
        view.Present(point, true, 3, scopeDiameter: diameter);
        var mask = view.GetComponentInChildren<CombatPrecisionScope>();
        yield return new WaitForSecondsRealtime(.33f);

        float Radius()
        {
            Canvas.ForceUpdateCanvases();
            return mask.material.GetFloat("_ScopeRadius") * mask.canvas.scaleFactor;
        }

        view.Shot(3);
        shotAt.SetValue(view, Time.unscaledTime - .04f);
        view.Present(point, true, 2, scopeDiameter: diameter);
        Assert.That(Radius(), Is.EqualTo(diameter * .56f).Within(.5f));
        shotAt.SetValue(view, Time.unscaledTime - .21f);
        view.Present(point, true, 2, scopeDiameter: diameter);
        Assert.That(Radius(), Is.EqualTo(diameter * .5f).Within(.5f));

        view.Shot(1);
        shotAt.SetValue(view, Time.unscaledTime - .10f);
        view.Present(point, true, scopeDiameter: diameter, allowFinishingPulse: true);
        Assert.That(mask.gameObject.activeInHierarchy, Is.True);
        Assert.That(mask.color.a, Is.InRange(.4f, .7f));
        shotAt.SetValue(view, Time.unscaledTime - .21f);
        view.Present(point, true, scopeDiameter: diameter, allowFinishingPulse: true);
        Assert.That(mask.gameObject.activeInHierarchy, Is.False);
    }

    private static bool FirePrecision(PlayerPrecisionShotSkill skill, Vector2 point)
        => (bool)typeof(PlayerPrecisionShotSkill).GetMethod("TryShoot", Private).Invoke(skill, new object[] { point });

    private EnemyHealth PrecisionTarget(Vector2 offset, Clock clock = null)
    {
        var actor = new GameObject("Precision target");
        SceneManager.MoveGameObjectToScene(actor, _scene);
        actor.layer = LayerMask.NameToLayer("EnemyHurtbox");
        actor.transform.position = _player.transform.position + (Vector3)offset;
        var hitbox = actor.AddComponent<CircleCollider2D>();
        hitbox.isTrigger = true;
        hitbox.radius = .7f;
        var enemy = actor.AddComponent<EnemyHealth>();
        typeof(EnemyHealth).GetField("maxHealth", Private).SetValue(enemy, 500);
        enemy.Initialize();
        FieldSimulationActor.Attach(actor, clock ?? _clock);
        Physics2D.SyncTransforms();
        return enemy;
    }
    [UnityTest]
    public IEnumerator DefaultGunTraitsCountSuccessfulVolleysAndEnhanceEveryPellet()
    {
        ActivateDual(WeaponType.DefaultGun);
        var armory = _player.GetComponent<PlayerArmory>().State;
        armory.GrantClaimedRewards(10, _ => true);
        Assert.That(armory.Upgrade(WeaponType.DefaultGun), Is.True);
        Assert.That(armory.Upgrade(WeaponType.DefaultGun), Is.True);
        _player.GetComponent<PlayerWeaponVisual>().Refresh();
        var attack = _player.GetComponent<PlayerAttack>();
        var ammo = _player.GetComponent<PlayerWeaponAmmo>();
        int initial = ammo.CurrentRounds;
        Reward();
        void Upgrade() => Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.DefaultGunTrait), Is.True);
        Upgrade();
        Upgrade();
        var seen = new System.Collections.Generic.HashSet<PlayerBullet>();
        float damage = 0;
        PlayerBullet Fire(bool enhanced)
        {
            Assert.That(attack.TryFire(), Is.True);
            Assert.That(attack.TryFire(), Is.False);
            var volley = Object.FindObjectsByType<PlayerBullet>(FindObjectsSortMode.None)
                .Where(b => b.gameObject.scene == _scene && seen.Add(b)).ToArray();
            Assert.That(volley.Length, Is.EqualTo(10));
            foreach (var bullet in volley)
            {
                float actual = (float)typeof(PlayerBullet).GetField("_damage", Private).GetValue(bullet);
                if (damage == 0) damage = actual;
                Assert.That(actual, Is.EqualTo(damage * (enhanced ? 2 : 1)).Within(.001f));
            }
            _clock.Now += .21;
            return volley[0];
        }

        for (int i = 1; i <= 5; i++) Fire(i == 5);
        Upgrade();
        Upgrade();
        for (int i = 0; i < 4; i++) Fire(false);
        double next = (double)typeof(PlayerAttack).GetField("_nextShotTime", Private).GetValue(attack);
        Assert.That(next - (_clock.Now - .21), Is.EqualTo(.2 / 1.3).Within(.001));
        var explosive = Fire(true);
        var direct = PrecisionTarget(Vector2.right * 8);
        direct.gameObject.tag = "Enemy";
        var nearby = PrecisionTarget(Vector2.right * 9);
        nearby.gameObject.AddComponent<CircleCollider2D>().isTrigger = true;
        var outside = PrecisionTarget(Vector2.right * 12);
        explosive.transform.position = direct.transform.position;
        Physics2D.SyncTransforms();
        typeof(PlayerBullet).GetMethod("ProcessHit", Private).Invoke(explosive, new object[] { direct.GetComponent<Collider2D>() });
        Assert.That(direct.CurrentHealth, Is.EqualTo(500 - Mathf.RoundToInt(damage * 2)));
        Assert.That(nearby.CurrentHealth, Is.EqualTo(500 - Mathf.RoundToInt(damage)));
        Assert.That(outside.CurrentHealth, Is.EqualTo(500));
        Upgrade();
        _clock.Now += 1;
        Fire(false);
        next = (double)typeof(PlayerAttack).GetField("_nextShotTime", Private).GetValue(attack);
        Assert.That(next - (_clock.Now - .21), Is.EqualTo(.2).Within(.001));
        Fire(false);
        Fire(true);
        Assert.That(ammo.CurrentRounds, Is.EqualTo(initial - 13));
        yield break;
    }

    [UnityTest]
    public IEnumerator DefaultGunFiresFromBothDisplayedMuzzlesAtOneTargetAndConsumesOneRound()
    { yield return DualProjectile(WeaponType.DefaultGun); }
    [UnityTest]
    public IEnumerator ChargeableSniperFiresOnceForATapWithinOneInputUpdate()
    {
        Reward();
        Assert.That(_research.TryUnlock(PlayerSkillId.DualWield), Is.True);
        for (int i = 0; i < 3; i++)
            Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.SniperTrait), Is.True);
        _player.GetComponent<PlayerArmory>().State.Equip(0, WeaponType.Sniper);
        Assert.That(_player.GetComponent<PlayerWeaponSelection>().TrySelectWeapon(WeaponType.Sniper), Is.True);
        var input = _player.GetComponent<PlayerInputHandler>();
        var attack = _player.GetComponent<PlayerAttack>();
        var ammo = _player.GetComponent<PlayerWeaponAmmo>();
        var update = typeof(PlayerAttack).GetMethod("LateUpdate", Private);
        Mouse mouse = null;
        var originalSettings = InputSystem.settings;
        var settings = Object.Instantiate(originalSettings);
        try
        {
            settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
            settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
            settings.updateMode = InputSettings.UpdateMode.ProcessEventsManually;
            InputSystem.settings = settings;
            mouse = InputSystem.AddDevice<Mouse>();
            yield return null;
            input.enabled = true;
            Aim(Vector2.right * 8);
            _player.GetComponent<PlayerWeaponVisual>().Refresh();
            mouse.MakeCurrent();
            // 입력 시스템이 같은 업데이트 안의 누름과 해제 두 전환을 모두 추적하게 합니다.
            var state = new MouseState { position = new Vector2(Screen.width / 2f, Screen.height / 2f) };
            _ = mouse.leftButton.wasPressedThisFrame;
            InputSystem.QueueStateEvent(mouse, state.WithButton(MouseButton.Left));
            InputSystem.QueueStateEvent(mouse, state.WithButton(MouseButton.Left, false));
            InputSystem.Update();
            mouse.MakeCurrent();
            Assert.That(mouse.wasUpdatedThisFrame, Is.True, "테스트 마우스 이벤트 반영");
            Assert.That(GameInput.PrimaryPointerWasPressedThisFrame, Is.True, "같은 프레임의 누름");
            Assert.That(mouse.leftButton.wasReleasedThisFrame, Is.True, "같은 프레임의 해제");
            int before = ammo.CurrentRounds;
            update.Invoke(attack, null);
            Assert.That(ammo.CurrentRounds, Is.EqualTo(before - 1));
            InputSystem.Update();
            update.Invoke(attack, null);
            Assert.That(ammo.CurrentRounds, Is.EqualTo(before - 1));

            float ReadDamage()
            {
                var bullet = Object.FindObjectsByType<PlayerBullet>(FindObjectsSortMode.None)
                    .Single(b => b.gameObject.scene == _scene);
                float result = (float)typeof(PlayerBullet).GetField("_damage", Private).GetValue(bullet);
                Object.DestroyImmediate(bullet.gameObject);
                return result;
            }

            float tap = ReadDamage();
            Assert.That(tap, Is.EqualTo(45f));
            foreach (var (seconds, multiplier) in new[] { (.75, 1.875f), (1.5, 3.5f), (2.0, 3.5f) })
            {
                _clock.Now += 1;
                InputSystem.QueueStateEvent(mouse, state.WithButton(MouseButton.Left));
                InputSystem.Update();
                update.Invoke(attack, null);
                _clock.Now += seconds;
                InputSystem.QueueStateEvent(mouse, state.WithButton(MouseButton.Left, false));
                InputSystem.Update();
                update.Invoke(attack, null);
                Assert.That(ReadDamage(), Is.EqualTo(tap * multiplier).Within(.001f), $"충전 {seconds}초");
            }
        }
        finally
        {
            if (mouse != null) InputSystem.RemoveDevice(mouse);
            InputSystem.settings = originalSettings;
            Object.Destroy(settings);
        }
    }

    [UnityTest]
    public IEnumerator SniperWeakPointChangesPerChargeAndOnlyConfirmsActualDamage()
    {
        PlayerSkillResearchTestHub.Reach(_research, 8, 50);
        Reward();
        Assert.That(_research.TryUnlock(PlayerSkillId.DualWield), Is.True);
        Reward();
        for (int i = 0; i < 5; i++)
            Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.SniperTrait), Is.True);
        _player.GetComponent<PlayerArmory>().State.Equip(0, WeaponType.Sniper);
        Assert.That(_player.GetComponent<PlayerWeaponSelection>().TrySelectWeapon(WeaponType.Sniper), Is.True);
        var view = new GameObject("Sniper camera", typeof(Camera), typeof(MatchCameraFollow));
        SceneManager.MoveGameObjectToScene(view, _scene);
        view.GetComponent<Camera>().orthographic = true;
        view.GetComponent<MatchCameraFollow>().Bind(_player.transform);
        var enemy = PrecisionTarget(Vector2.right * 7);
        enemy.tag = "Enemy";
        yield return null;
        var attack = _player.GetComponent<PlayerAttack>();
        var input = _player.GetComponent<PlayerInputHandler>();
        input.enabled = true;
        Aim(Vector2.right * 7);
        _player.GetComponent<PlayerWeaponVisual>().Refresh();
        var handle = typeof(PlayerAttack).GetMethod("HandleSniperInput", Private);
        void Hold() => handle.Invoke(attack, new object[] { true, false });
        void Cancel() => typeof(PlayerAttack).GetMethod("CancelSniperCharge", Private).Invoke(attack, null);
        Hold();
        var root = _player.transform.Find("Sniper Focus");
        Assert.That(root, Is.Not.Null);
        Assert.That(root.Find("Streak"), Is.Null);
        Assert.That(root.Find("Charge").GetComponent<SpriteRenderer>().enabled, Is.True);
        _clock.Now = .19;
        Hold();
        Assert.That(root.Find("Weak Point"), Is.Null);
        _clock.Now = .2;
        Hold();
        var marker = root.Find("Weak Point").GetComponent<SpriteRenderer>();
        var overlay = root.GetComponent<UnityEngine.Rendering.SortingGroup>();
        Assert.That(overlay.sortAtRoot, Is.True);
        Assert.That(SortingLayer.GetLayerValueFromID(overlay.sortingLayerID),
            Is.GreaterThan(SortingLayer.GetLayerValueFromID(SortingLayer.NameToID("Entities"))));
        Vector2 first = marker.transform.position;
        Vector3 start = _player.transform.position;
        _player.transform.position = start + Vector3.up * 3;
        Aim(Vector2.right * 7 + Vector2.down * 3);
        Hold();
        Assert.That((Vector2)marker.transform.position, Is.EqualTo(first), "충전 중 플레이어가 옆으로 움직여도 약점은 돌아가지 않습니다.");
        Vector3 targetStart = enemy.transform.position;
        enemy.transform.position = targetStart + Vector3.up * 100;
        Physics2D.SyncTransforms();
        Hold();
        Assert.That(marker.enabled, Is.False);
        enemy.transform.position = targetStart + Vector3.up;
        Physics2D.SyncTransforms();
        Hold();
        Assert.That(marker.enabled, Is.True);
        Assert.That((Vector2)marker.transform.position, Is.EqualTo(first + Vector2.up), "같은 적이 다시 보이면 처음 뽑은 위치가 그대로 따라옵니다.");
        _player.transform.position = start;
        enemy.transform.position = targetStart;
        Physics2D.SyncTransforms();
        Aim(Vector2.right * 7);
        Cancel();
        Assert.That(marker.enabled, Is.False);
        Hold();
        Assert.That(marker.enabled, Is.False, "재충전 직후에는 이전 약점이 노출되지 않습니다.");
        _clock.Now += .21;
        Hold();
        Vector2 point = marker.transform.position;
        Assert.That(Vector2.Distance(first, point), Is.GreaterThan(.15f));
        Assert.That(point.x, Is.LessThan(enemy.transform.position.x));
        Assert.That(enemy.GetComponent<Collider2D>().OverlapPoint(point), Is.True);
        Aim(point - (Vector2)_player.transform.position);
        _player.GetComponent<PlayerWeaponVisual>().Refresh();
        Hold();
        Assert.That(marker.sprite.name, Is.EqualTo("Weak Lock"));
        Assert.That(attack.TryFire(), Is.True);
        Cancel();
        Assert.That(marker.enabled, Is.True);
        Assert.That(root.Find("Weak Hit Bonus"), Is.Null);
        var bullet = Object.FindObjectsByType<PlayerBullet>(FindObjectsSortMode.None).Single(b => b.gameObject.scene == _scene);
        float distance = Vector2.Distance(bullet.transform.position, enemy.transform.position);
        int before = enemy.CurrentHealth;
        Assert.That(typeof(PlayerBullet).GetMethod("TryDamageEnemy", Private).Invoke(bullet, new object[] { enemy }), Is.True);
        Assert.That(before - enemy.CurrentHealth, Is.EqualTo(Mathf.RoundToInt(45f * 1.5f * (1 + .5f * distance / 24f))));
        Assert.That(root.Find("Weak Hit Bonus").GetComponent<TMPro.TMP_Text>().text, Is.EqualTo("x1.5"));
        typeof(PlayerAttack).GetMethod("LateUpdate", Private).Invoke(attack, null);
        var gun = _player.GetComponent<PlayerWeaponVisual>().Renderer;
        var aura = gun.transform.Find("Sniper Aura").GetComponent<SpriteRenderer>();
        Assert.That(aura.enabled, Is.True);
        Assert.That(aura.sortingOrder, Is.LessThan(gun.sortingOrder));
        Assert.That(aura.flipY, Is.EqualTo(gun.flipY));
        Assert.That(aura.bounds.Contains(gun.bounds.min), Is.True);
        Assert.That(aura.bounds.Contains(gun.bounds.max), Is.True);
        Object.DestroyImmediate(bullet.gameObject);
        _clock.Now += 2;
        Hold();
        Assert.That(marker.enabled, Is.False);
        Assert.That(attack.TryFire(), Is.True);
        Cancel();
        var next = Object.FindObjectsByType<PlayerBullet>(FindObjectsSortMode.None).Single(b => b.gameObject.scene == _scene);
        var tint = next.GetComponent<SpriteRenderer>().color;
        Assert.That(tint, Is.Not.EqualTo(Color.white));
        Assert.That(tint, Is.EqualTo(new Color(aura.color.r, aura.color.g, aura.color.b, 1)));
        Assert.That(next.transform.Find("Tracer Glow").GetComponent<SpriteRenderer>().color.r, Is.EqualTo(tint.r));
        Assert.That(marker.enabled, Is.False, "약점 노출 전에 쏘면 조준 판정도 남지 않습니다.");
        Object.DestroyImmediate(next.gameObject);
        typeof(PlayerAttack).GetMethod("LateUpdate", Private).Invoke(attack, null);
        Assert.That(aura.enabled, Is.False, "빗나가면 무기를 감싸던 빛이 사라집니다.");
    }

    [UnityTest]
    public IEnumerator SniperCountsDualAndPiercingHitsOnceAndResetsOnlyAfterBothMiss()
    {
        PlayerSkillResearchTestHub.Reach(_research, 8, 50);
        ActivateDual(WeaponType.Sniper);
        Reward();
        for (int i = 0; i < 5; i++)
            Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.SniperTrait), Is.True);
        _player.GetComponent<PlayerWeaponVisual>().Refresh();
        var attack = _player.GetComponent<PlayerAttack>();
        var hits = (ICollection)typeof(PlayerAttack).GetField("_sniperHits", Private).GetValue(attack);
        var damage = typeof(PlayerBullet).GetMethod("TryDamageEnemy", Private);
        PlayerBullet[] Fire()
        {
            Assert.That(attack.TryFire(), Is.True);
            var bullets = Object.FindObjectsByType<PlayerBullet>(FindObjectsSortMode.None)
                .Where(b => b.gameObject.scene == _scene).ToArray();
            Assert.That(bullets.Length, Is.EqualTo(2));
            return bullets;
        }
        var pair = Fire();
        foreach (var bullet in pair)
        {
            Assert.That(damage.Invoke(bullet, new object[] { PrecisionTarget(Vector2.right * 6) }), Is.True);
            Assert.That(damage.Invoke(bullet, new object[] { PrecisionTarget(Vector2.right * 24) }), Is.True);
            Object.DestroyImmediate(bullet.gameObject);
        }
        Assert.That(hits.Count, Is.EqualTo(1));
        _clock.Now += 2;
        pair = Fire();
        Object.DestroyImmediate(pair[0].gameObject);
        Assert.That(hits.Count, Is.EqualTo(1));
        _clock.Now += .85;
        typeof(PlayerBullet).GetMethod("Update", Private).Invoke(pair[1], null);
        Assert.That(hits.Count, Is.Zero);
        yield break;
    }

    [UnityTest]
    public IEnumerator SniperFiresFromBothDisplayedMuzzlesWithoutLosingPenetrationOrExtraAmmo()
    { yield return DualProjectile(WeaponType.Sniper); }
    private IEnumerator DualProjectile(WeaponType weapon)
    {
        ActivateDual(weapon);
        var visual=_player.GetComponent<PlayerWeaponVisual>();visual.Refresh();
        Assert.That(visual.TryGetSecondaryMuzzle(out var muzzle,out var direction),Is.True);
        var target=_player.GetComponent<PlayerInputHandler>().MouseWorldPosition;
        Assert.That(Mathf.Abs(Vector2.SignedAngle(direction,target-(Vector2)muzzle)),Is.LessThan(.01f));
        Assert.That(visual.TryGetMuzzlePosition(out var primary),Is.True);
        Assert.That(Vector2.Distance(primary,muzzle),Is.InRange(.05f,.65f));
        int before=_player.GetComponent<PlayerWeaponAmmo>().CurrentRounds;
        Assert.That(_player.GetComponent<PlayerAttack>().TryFire(),Is.True);
        var bullets=Object.FindObjectsByType<PlayerBullet>(FindObjectsSortMode.None).Where(b=>b.gameObject.scene==_scene).ToArray();
        Assert.That(bullets.Length,Is.EqualTo(2));
        Assert.That(bullets.Select(b=>b.transform.position).Distinct().Count(),Is.EqualTo(2));
        foreach(var origin in new[]{primary,muzzle})
            Assert.That(bullets.Any(b=>Vector2.Distance(b.transform.position,origin)<.01f),Is.True,"A bullet must start at each displayed muzzle.");
        Assert.That(_player.GetComponent<PlayerWeaponAmmo>().CurrentRounds,Is.EqualTo(before-1));
        if(weapon==WeaponType.Sniper)foreach(var b in bullets)Assert.That(b.MaximumEnemyTargets,Is.EqualTo(2));
        yield break;
    }
    [UnityTest]
    public IEnumerator CryoIceAgeTriggersOnTheLastShotButNotManualReload()
    {
        PlayerSkillResearchTestHub.Reach(_research, 8, 45);
        Reward();
        Assert.That(_research.TryUnlock(PlayerSkillId.DualWield), Is.True);
        Reward();
        for (int i = 0; i < 5; i++)
            Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.CryoTrait), Is.True);
        Assert.That(_player.GetComponent<PlayerWeaponSelection>().TrySelectWeapon(WeaponType.CryoBlaster), Is.True);
        var attack = _player.GetComponent<PlayerAttack>();
        var ammo = _player.GetComponent<PlayerWeaponAmmo>();
        var input = _player.GetComponent<PlayerInputHandler>();
        input.enabled = true;
        Aim(Vector2.right * 8);
        _player.GetComponent<PlayerWeaponVisual>().Refresh();
        var target = PrecisionTarget(Vector2.right * 5);
        int initial = target.CurrentHealth;
        Assert.That(attack.TryFire(), Is.True);
        Assert.That(target.CurrentHealth, Is.EqualTo(initial - 8));
        Assert.That(ammo.TryReload(), Is.True);
        _clock.Now += 1;
        yield return null;
        Assert.That(target.CurrentHealth, Is.EqualTo(initial - 8));
        Assert.That(ammo.CurrentRounds, Is.EqualTo(30));
        Aim(Vector2.left * 8);
        _player.GetComponent<PlayerWeaponVisual>().Refresh();
        for (int i = 0; i < 29; i++)
        {
            _clock.Now += .11;
            Assert.That(attack.TryFire(), Is.True);
        }
        Assert.That(ammo.CurrentRounds, Is.EqualTo(1));
        Aim(Vector2.right * 8);
        _player.GetComponent<PlayerWeaponVisual>().Refresh();
        _clock.Now += .11;
        Assert.That(attack.TryFire(), Is.True);
        Assert.That(ammo.CurrentRounds, Is.Zero);
        Assert.That(target.CurrentHealth, Is.EqualTo(initial - 8 - 8 - 40));
        Assert.That(ammo.IsReloading, Is.True);
    }

    [UnityTest]
    public IEnumerator CryoUsesTwoIndependentSprayOriginsAndSameAmmoCost()
    {
        ActivateDual(WeaponType.CryoBlaster);
        var visual=_player.GetComponent<PlayerWeaponVisual>();visual.Refresh();
        Assert.That(visual.TryGetSecondaryMuzzle(out var second,out var direction),Is.True);
        Assert.That(visual.TryGetMuzzlePosition(out var first),Is.True);
        var enemyObject=new GameObject("Dual spray target");SceneManager.MoveGameObjectToScene(enemyObject,_scene);
        enemyObject.transform.position=(first+second)*.5f+(Vector3)direction*2f;
        enemyObject.layer=LayerMask.NameToLayer("EnemyHurtbox");
        var hitbox=enemyObject.AddComponent<CircleCollider2D>();hitbox.isTrigger=true;hitbox.radius=.55f;
        var enemy=enemyObject.AddComponent<EnemyHealth>();
        typeof(EnemyHealth).GetField("maxHealth",Private).SetValue(enemy,100);enemy.Initialize();FieldSimulationActor.Attach(enemyObject,_clock);
        var movement = enemyObject.AddComponent<EnemyMovement>();
        int before=_player.GetComponent<PlayerWeaponAmmo>().CurrentRounds;
        Assert.That(_player.GetComponent<PlayerAttack>().TryFire(),Is.True);
        Assert.That(_player.GetComponent<PlayerWeaponAmmo>().CurrentRounds,Is.EqualTo(before-1));
        Assert.That(enemy.CurrentHealth,Is.EqualTo(84),"Each independent spray must damage the target once.");
        Assert.That(movement.SlowSpeedMultiplier,Is.EqualTo(.8f),"Both hands must use the same Player-source slow without multiplying the debuff.");
        Assert.That(_player.GetComponents<PlayerCryoSpray>().Length,Is.EqualTo(2));
        Assert.That(_player.GetComponents<PlayerCryoSpray>().All(s=>Mathf.Approximately(s.SlowDuration,1.5f)),Is.True);
        Assert.That(visual.SecondaryCryoSpray.IsConfigured,Is.True);
        Assert.That(Object.FindObjectsByType<PlayerBullet>(FindObjectsSortMode.None).Any(b=>b.gameObject.scene==_scene),Is.False);
        yield break;
    }
    [UnityTest]
    public IEnumerator DurationCooldownAndSpannerOrDeathRespectTheSameMatchClock()
    {
        ActivateDual(WeaponType.DefaultGun);var skill=_player.GetComponent<PlayerDualWieldSkill>();var visual=_player.GetComponent<PlayerWeaponVisual>();
        Assert.That(skill.ActiveRemaining,Is.EqualTo(8).Within(.001));
        _clock.Now=7;Assert.That(skill.IsActive,Is.True);
        _clock.Paused=true;yield return null;Assert.That(skill.ActiveRemaining,Is.EqualTo(1).Within(.001));
        _clock.Paused=false;
        Assert.That(_player.GetComponent<PlayerWeaponSelection>().TrySelectWeapon(WeaponType.Spanner),Is.True);visual.Refresh();
        Assert.That(visual.TryGetSecondaryMuzzle(out _,out _),Is.False);
        _clock.Now=8;Assert.That(skill.IsActive,Is.False);Assert.That(skill.RemainingCooldown,Is.EqualTo(12).Within(.001));
        _clock.Now=20;Assert.That(_controller.TryUseSlot(0),Is.False,"Cannot activate while using a spanner.");
        _player.GetComponent<PlayerWeaponSelection>().TrySelectWeapon(WeaponType.DefaultGun);Assert.That(_controller.TryUseSlot(0),Is.True);
        _player.GetComponent<PlayerInfo>().curHp=0;Assert.That(skill.IsActive,Is.False);
        typeof(PlayerDualWieldSkill).GetMethod("Update",Private).Invoke(skill,null);
        Assert.That(skill.ActiveRemaining,Is.Zero,"The death update must discard the remaining buff time.");
        _player.GetComponent<PlayerInfo>().curHp=400;Assert.That(skill.IsActive,Is.False,"Reviving must not resume a cancelled buff.");
    }
    [UnityTest]
    public IEnumerator CheckpointRestoresTokensUnlocksPaletteAndQEAtomicallyAndRollsBack()
    {
        ActivateDual(WeaponType.DefaultGun);
        var identity=_player.GetComponent<PlayerActorIdentity>()??_player.AddComponent<PlayerActorIdentity>();identity.Bind(new PlayerId("tree-player"),0);
        var config=new MatchConfig(new MatchId("skill-tree-test"),MatchMode.Story,new StageId("stage"),new DefinitionId("normal"),"test",1,
            new[]{new PlayerLoadoutSnapshot(new PlayerId("tree-player"),null)});
        Assert.That(_research.TryUpgrade(PlayerSkillId.DualWield),Is.True);
        Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.Attack), Is.True);
        var context=new CheckpointCaptureContext(config,0,Guid.NewGuid());var codec=new BinaryCheckpointPayloadCodec();
        var writer=(ICheckpointParticipant)_controller;var section=writer.Capture(context,codec);
        Assert.That(_research.TryUnlock(PlayerSkillId.PlayerTurret),Is.True);Assert.That(PlayerSkillResearchTestHub.Assign(_research,1,PlayerSkillId.PlayerTurret),Is.True);
        Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.SpannerRepair), Is.True);
        var target=new CheckpointData(Guid.NewGuid(),DateTimeOffset.UtcNow,config.MatchId,config.StageId,config.DifficultyProfileId,config.Mode,config.RandomSeed,config.ContentVersion,0,1,new[]{section});
        using(var step=writer.PrepareRestore(new CheckpointRestoreContext(context,target,CheckpointRestorePolicy.Default),section,codec))
        {
            step.Apply();Assert.That(_research.IsUnlocked(PlayerSkillId.PlayerTurret),Is.False);Assert.That(_research.Tokens,Is.EqualTo(2));
            Assert.That(_research.PassiveRank(PlayerPassiveSkill.Attack), Is.EqualTo(1));
            Assert.That(_research.PassiveRank(PlayerPassiveSkill.SpannerRepair), Is.Zero);
            Assert.That(_research.Level(PlayerSkillId.DualWield),Is.EqualTo(2));
            Assert.That(_research.Candidate(1),Is.EqualTo(PlayerSkillId.DualWield));Assert.That(_controller.Loadout.Q,Is.EqualTo(PlayerSkillId.DualWield));
            step.Rollback();Assert.That(_research.IsUnlocked(PlayerSkillId.PlayerTurret),Is.True);Assert.That(_research.Candidate(1),Is.EqualTo(PlayerSkillId.PlayerTurret));
            Assert.That(_research.PassiveRank(PlayerPassiveSkill.SpannerRepair), Is.EqualTo(1));
            Assert.That(_controller.Loadout.Q,Is.EqualTo(PlayerSkillId.None));
        }
        yield break;
    }

    private (ICheckpointParticipant writer, CheckpointCaptureContext context, BinaryCheckpointPayloadCodec codec) LoadoutCheckpoint()
    {
        (_player.GetComponent<PlayerActorIdentity>() ?? _player.AddComponent<PlayerActorIdentity>()).Bind(new PlayerId("tree-player"),0);
        var config=new MatchConfig(new MatchId("skill-tree-test"),MatchMode.Story,new StageId("stage"),new DefinitionId("normal"),"test",1,
            new[]{new PlayerLoadoutSnapshot(new PlayerId("tree-player"),null)});
        return ((ICheckpointParticipant)_controller,new CheckpointCaptureContext(config,0,Guid.NewGuid()),new BinaryCheckpointPayloadCodec());
    }
    private static CheckpointData LoadoutData(CheckpointCaptureContext context, params CheckpointSection[] sections)
    {
        var config=context.Config;
        return new CheckpointData(Guid.NewGuid(),DateTimeOffset.UtcNow,config.MatchId,config.StageId,config.DifficultyProfileId,
            config.Mode,config.RandomSeed,config.ContentVersion,0,1,sections);
    }

    // 구버전 시험용으로 새 스킬을 구매하지 않은 저장에서 v15에 추가된 칸만 제외합니다.
    private static byte[] Version14Payload(CheckpointSection section)
    {
        var data = section.CopyPayload().ToList();
        const int stateBytes = 3 * (sizeof(int) + 5 * sizeof(float));
        data.RemoveRange(data.Count - stateBytes, stateBytes);
        const int tailBytes = 6 * sizeof(int);
        data.RemoveRange(data.Count - tailBytes - 17 * sizeof(int), 3 * sizeof(int));
        int nameLength = BitConverter.ToInt32(data.ToArray(), 0);
        int oldUpgradesEnd = sizeof(int) + nameLength + 2 * sizeof(int) + sizeof(bool) + (7 + 10) * sizeof(int);
        data.RemoveRange(oldUpgradesEnd, 3 * sizeof(int));
        return data.ToArray();
    }

    [UnityTest]
    public IEnumerator ProjectionAndDronePairInEitherOrderAndOnlyReactToTheirOwnHits()
    {
        PlayerSkillResearchTestHub.GrantCombatTokens(_research, 4);
        foreach (var id in new[] { PlayerSkillId.DualWield, PlayerSkillId.Hologram, PlayerSkillId.PlayerTurret, PlayerSkillId.AttackDrone })
            Assert.That(_research.TryUnlock(id), Is.True);
        Assert.That(PlayerSkillResearchTestHub.Assign(_research, 1, PlayerSkillId.Hologram), Is.True);
        Assert.That(PlayerSkillResearchTestHub.Assign(_research, 2, PlayerSkillId.AttackDrone), Is.True);
        _controller.Loadout.Restore(PlayerSkillId.Hologram, PlayerSkillId.AttackDrone);
        var drone = _player.GetComponent<PlayerAttackDroneSkill>();
        bool Paired() => (bool)typeof(PlayerAttackDroneSkill).GetProperty("HasCopy", Private).GetValue(drone);
        Assert.That(_controller.TryUseSlot(1), Is.True);
        Assert.That(Paired(), Is.False);
        Aim(Vector2.right * 12);
        Assert.That(_controller.TryUseSlot(0), Is.True);
        Assert.That(Paired(), Is.True);
        Aim(Vector2.right * 6);
        var target = PrecisionTarget(Vector2.up * 6);
        var damage = typeof(PlayerBullet).GetMethod("TryDamageEnemy", Private);
        var ammo = _player.GetComponent<PlayerWeaponAmmo>();
        var selection = _player.GetComponent<PlayerWeaponSelection>();
        Assert.That(selection.TrySelectWeapon(WeaponType.DefaultGun), Is.True);
        _player.GetComponent<PlayerWeaponVisual>().Refresh();
        int rounds = ammo.CurrentRounds;
        Assert.That(_player.GetComponent<PlayerAttack>().TryFire(), Is.True);
        Assert.That(ammo.CurrentRounds, Is.EqualTo(rounds - 1));
        var shots = Object.FindObjectsByType<PlayerBullet>(FindObjectsSortMode.None)
            .Where(b => b.gameObject.scene == _scene).OrderBy(b => Vector3.Distance(b.transform.position, _player.transform.position)).ToArray();
        Assert.That(shots.Length, Is.EqualTo(2));
        Vector2 Direction(PlayerBullet shot) => (Vector2)typeof(PlayerBullet).GetField("_flightDirection", Private).GetValue(shot);
        Assert.That(Direction(shots[0]).x, Is.Positive);
        Assert.That(Direction(shots[1]).x, Is.Negative);
        Vector2 toCursor = (Vector2)(_player.transform.position - shots[1].transform.position) + Vector2.right * 6;
        Assert.That(Vector2.Dot(toCursor.normalized, Direction(shots[1])), Is.GreaterThan(.999f));
        var body = Object.FindObjectsByType<SpriteRenderer>(FindObjectsSortMode.None)
            .Single(r => r.gameObject.scene == _scene && r.name == "Player drone");
        Assert.That(body.sprite.name, Is.EqualTo("PlayerAttackDrone"));
        int BaseDamage(PlayerBullet shot) => Mathf.RoundToInt((float)typeof(PlayerBullet).GetField("_damage", Private).GetValue(shot));
        int Hit(PlayerBullet shot)
        {
            int before = target.CurrentHealth;
            damage.Invoke(shot, new object[] { target });
            return before - target.CurrentHealth;
        }
        Assert.That(Hit(shots[0]), Is.EqualTo(BaseDamage(shots[0]) + 8));
        Assert.That(Hit(shots[1]), Is.EqualTo(BaseDamage(shots[1]) + 4));

        // 다른 플레이어가 같은 적에게 발사한 탄환에는 기존 시전자의 드론이 반응하지 않습니다.
        var other = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab"),
            _player.transform.position + Vector3.left * 10, Quaternion.identity);
        SceneManager.MoveGameObjectToScene(other, _scene);
        FieldSimulationActor.Attach(other, _clock);
        var otherInput = other.GetComponent<PlayerInputHandler>();
        otherInput.enabled = false;
        typeof(PlayerInputHandler).GetProperty("AimDirection").SetValue(otherInput, Vector2.right);
        typeof(PlayerInputHandler).GetProperty("HasAimTarget").SetValue(otherInput, true);
        typeof(PlayerInputHandler).GetProperty("MouseWorldPosition").SetValue(otherInput, (Vector2)target.transform.position);
        Assert.That(other.GetComponent<PlayerWeaponSelection>().TrySelectWeapon(WeaponType.DefaultGun), Is.True);
        other.GetComponent<PlayerWeaponVisual>().Refresh();
        Assert.That(other.GetComponent<PlayerAttack>().TryFire(), Is.True);
        var foreign = Object.FindObjectsByType<PlayerBullet>(FindObjectsSortMode.None)
            .Single(b => b.gameObject.scene == _scene && !shots.Contains(b));
        Assert.That(Hit(foreign), Is.EqualTo(BaseDamage(foreign)));
        _clock.Now = 11;
        Assert.That(Paired(), Is.False);
        _clock.Now = 26;
        Aim(new Vector2(-4, 4));
        Assert.That(_controller.TryUseSlot(0), Is.True);
        Assert.That(_controller.TryUseSlot(1), Is.True);
        Assert.That(Paired(), Is.True);
        yield return null;
    }

    [UnityTest]
    public IEnumerator OrbitalStrikeRequiresOneUltimateAndRestoresWithoutReplayingImpacts()
    {
        var (writer, context, codec) = LoadoutCheckpoint();
        PlayerSkillResearchTestHub.GrantCombatTokens(_research, 22);
        Assert.That(_research.TryUnlock(PlayerSkillId.DualWield), Is.True);
        Assert.That(_research.TryUnlock(PlayerSkillId.OrbitalStrike), Is.False);
        Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.ProjectionTime), Is.False);
        Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.LaserAmplifier), Is.False);
        Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.BlastRadius), Is.False);
        UnlockWeaponSkill(PlayerSkillId.FocusedBarrage, PlayerPassiveSkill.DefaultGunTrait);
        foreach (var id in new[] { PlayerSkillId.OrbitalStrike, PlayerSkillId.Hologram, PlayerSkillId.PlayerTurret, PlayerSkillId.AttackDrone })
            Assert.That(_research.TryUnlock(id), Is.True);
        foreach (var passive in new[] { PlayerPassiveSkill.ProjectionTime, PlayerPassiveSkill.LaserAmplifier, PlayerPassiveSkill.BlastRadius })
        {
            for (int level = 1; level <= 5; level++) Assert.That(_research.TryUpgradePassive(passive), Is.True);
            Assert.That(_research.CanUpgradePassive(passive), Is.False);
        }
        Assert.That(_player.GetComponent<PlayerOrbitalStrikeSkill>().Radius, Is.EqualTo(15));
        Assert.That(PlayerSkillResearchTestHub.Assign(_research, 1, PlayerSkillId.OrbitalStrike), Is.True);
        _controller.Loadout.Restore(PlayerSkillId.OrbitalStrike, PlayerSkillId.None);
        var target = PrecisionTarget(new Vector2(8, 3));
        var outside = PrecisionTarget(new Vector2(25, 3));
        Assert.That(_controller.TryUseSlot(0), Is.True);
        _clock.Now = 1.6;
        yield return null;
        Assert.That(target.CurrentHealth, Is.EqualTo(280));
        var saved = writer.Capture(context, codec);
        using var step = writer.PrepareRestore(new CheckpointRestoreContext(context, LoadoutData(context, saved),
            CheckpointRestorePolicy.Default), saved, codec);
        step.Apply();
        _clock.Now = 2.5;
        yield return null;
        Assert.That(target.CurrentHealth, Is.EqualTo(60));
        Assert.That(outside.CurrentHealth, Is.EqualTo(500));
    }

    [UnityTest]
    public IEnumerator EveryPassiveNodeCanReachFiveButCannotConsumeATokenForLevelSix()
    {
        PlayerSkillResearchTestHub.Reach(_research, 8, 50);
        var passives = ((PlayerPassiveSkill[])Enum.GetValues(typeof(PlayerPassiveSkill)))
            .Where(id => id <= PlayerPassiveSkill.CryoTrait).ToArray();
        PlayerSkillResearchTestHub.GrantCombatTokens(_research, passives.Length * 5 + 2);
        Assert.That(_research.TryUnlock(PlayerSkillId.DualWield), Is.True);
        var ammo = _player.GetComponent<PlayerWeaponAmmo>();
        float initialReload = ammo.GetReloadDuration(WeaponType.Sniper);
        var upgradeNode = typeof(PlayerSkillResearch).GetMethod("TryUpgradePassiveNode", Private);

        // 냉기 파쇄는 냉각총 특성 구매 후 열립니다.
        foreach (var passive in passives.Where(passive => passive != PlayerPassiveSkill.CryoShatter)
                     .Append(PlayerPassiveSkill.CryoShatter))
        {
            for (int level = 1; level <= 5; level++)
            {
                Assert.That(upgradeNode.Invoke(_research, new object[] { passive, 1 }), Is.EqualTo(true), $"{passive} 1단계 {level}레벨");
                Assert.That(_research.PassiveRank(passive), Is.EqualTo(level));
            }
            Assert.That(upgradeNode.Invoke(_research, new object[] { passive, 1 }), Is.EqualTo(false), $"{passive} 1단계 6레벨");
            if (passive >= PlayerPassiveSkill.SpannerRepair)
                Assert.That(_research.TryUpgradePassive(passive), Is.False, $"{passive} 합산 6레벨");
        }
        Assert.That(_research.Tokens, Is.EqualTo(1));
        Assert.That(ammo.GetReloadDuration(WeaponType.Sniper), Is.EqualTo(initialReload).Within(.001f));
        var (writer, context, codec) = LoadoutCheckpoint();
        var before = writer.Capture(context, codec);
        Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.Attack), Is.True);
        var saved = writer.Capture(context, codec);
        var nodeLevel = typeof(PlayerSkillResearch).GetMethod("PassiveNodeLevel", Private);
        var v14 = new CheckpointSection(saved.Key, 14, saved.Kind, Version14Payload(saved));
        using var upgrade = writer.PrepareRestore(new CheckpointRestoreContext(context, LoadoutData(context, v14), CheckpointRestorePolicy.Default), v14, codec);
        upgrade.Apply();
        Assert.That(nodeLevel.Invoke(_research, new object[] { PlayerPassiveSkill.Attack, 2 }), Is.EqualTo(1));
        Assert.That(_research.PassiveRank(PlayerPassiveSkill.ProjectionTime), Is.Zero);
        upgrade.Rollback();
        // v13에는 같은 총 투자량만 저장되었습니다. 이 fixture는 1단계 배열이 합산 랭크와 같습니다.
        var previousPayload = Version14Payload(before);
        int trailerBytes = 5 * sizeof(float) + sizeof(int);
        var previous = new CheckpointSection(before.Key, 13, before.Kind,
            previousPayload[..^(trailerBytes + 14 * sizeof(int))].Concat(previousPayload[^trailerBytes..]).ToArray());
        using var legacy = writer.PrepareRestore(new CheckpointRestoreContext(context, LoadoutData(context, previous), CheckpointRestorePolicy.Default), previous, codec);
        legacy.Apply();
        Assert.That(nodeLevel.Invoke(_research, new object[] { PlayerPassiveSkill.Attack, 1 }), Is.EqualTo(1));
        Assert.That(nodeLevel.Invoke(_research, new object[] { PlayerPassiveSkill.Attack, 2 }), Is.EqualTo(1));
        Assert.That(nodeLevel.Invoke(_research, new object[] { PlayerPassiveSkill.Attack, 3 }), Is.EqualTo(3));
        Assert.That(_research.PassiveRank(PlayerPassiveSkill.Attack), Is.EqualTo(5));
        Assert.That(_research.Tokens, Is.EqualTo(1));
        using var restore = writer.PrepareRestore(new CheckpointRestoreContext(context, LoadoutData(context, saved), CheckpointRestorePolicy.Default), saved, codec);
        restore.Apply();
        Assert.That(nodeLevel.Invoke(_research, new object[] { PlayerPassiveSkill.Attack, 1 }), Is.EqualTo(5));
        Assert.That(nodeLevel.Invoke(_research, new object[] { PlayerPassiveSkill.Attack, 2 }), Is.EqualTo(1));
        Assert.That(_research.PassiveRank(PlayerPassiveSkill.Attack), Is.EqualTo(6));
        Assert.That(_research.Tokens, Is.Zero);
        yield break;
    }

    [UnityTest]
    public IEnumerator DefaultGunEnhancedRoundsSurviveReloadAndMatchTheActualShot()
    {
        PlayerSkillResearchTestHub.GrantCombatTokens(_research, 6);
        Assert.That(_research.TryUnlock(PlayerSkillId.DualWield), Is.True);
        var attack = _player.GetComponent<PlayerAttack>();
        var ammo = _player.GetComponent<PlayerWeaponAmmo>();
        var selection = _player.GetComponent<PlayerWeaponSelection>();
        Assert.That(selection.TrySelectWeapon(WeaponType.DefaultGun), Is.True);
        _player.GetComponent<PlayerWeaponVisual>().Refresh();
        _skillsHud = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/PlayerSkillHUD.prefab"));
        SceneManager.MoveGameObjectToScene(_skillsHud, _scene);
        _skillsHud.GetComponent<PlayerSkillHudSceneBinding>().enabled = false;
        Assert.That(_controller.BindHud(_skillsHud.GetComponent<PlayerSkillHud>()), Is.True);
        var view = _skillsHud.GetComponentInChildren<CombatPlayerIndicators>(true);
        yield return null;
        Assert.That(view.AmmoContent.Find("Enhanced rounds"), Is.Null);
        for (int i = 0; i < 2; i++) Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.DefaultGunTrait), Is.True);
        yield return null;
        var strip = view.AmmoContent.Find("Enhanced rounds").GetComponent<CombatHudSymbol>();
        void CheckStrip(int period, int fired)
        {
            Assert.That(strip.isActiveAndEnabled, Is.True);
            Assert.That(strip.Symbol, Is.EqualTo(CombatHudSymbol.Shape.EnhancedRounds));
            Assert.That(typeof(CombatHudSymbol).GetField("_period", Private).GetValue(strip), Is.EqualTo(period));
            Assert.That(typeof(CombatHudSymbol).GetField("_fired", Private).GetValue(strip), Is.EqualTo(fired));
        }
        CheckStrip(5, 0);
        for (int i = 0; i < 4; i++)
        {
            Assert.That(attack.TryFire(), Is.True);
            Assert.That(attack.TryFire(), Is.False);
            _clock.Now += .21;
        }
        yield return null;
        CheckStrip(5, 4);
        var input = _player.GetComponent<PlayerInputHandler>();
        input.enabled = true;
        Assert.That(ammo.TryReload(), Is.True);
        yield return null;
        Assert.That(view.ReloadVisible, Is.True);
        CheckStrip(5, 4);
        Assert.That(attack.TryFire(), Is.False);
        _clock.Now += 1;
        yield return null;
        input.enabled = false;
        Assert.That(ammo.CurrentRounds, Is.EqualTo(30));
        CheckStrip(5, 4);
        Assert.That(selection.TrySelectWeapon(WeaponType.CryoBlaster), Is.True);
        yield return null;
        Assert.That(strip.enabled, Is.False);
        Assert.That(selection.TrySelectWeapon(WeaponType.DefaultGun), Is.True);
        Aim(new Vector2(8, 3));
        yield return null;
        CheckStrip(5, 4);
        Assert.That(attack.TryFire(), Is.True);
        var tracers = Object.FindObjectsByType<PlayerBullet>(FindObjectsSortMode.None)
            .Where(b => b.gameObject.scene == _scene).SelectMany(b => b.GetComponentsInChildren<TrailRenderer>());
        Assert.That(tracers.Count(t => t.emitting), Is.EqualTo(1));
        yield return null;
        CheckStrip(5, 0);
        for (int i = 0; i < 3; i++) Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.DefaultGunTrait), Is.True);
        yield return null;
        CheckStrip(3, 0);
    }

    [UnityTest]
    public IEnumerator DefaultGunCheckpointRestoresVolleyProgressAndLiveExplosiveRounds()
    {
        var (loadout, context, codec) = LoadoutCheckpoint();
        var attack = _player.GetComponent<PlayerAttack>();
        var weapon = (ICheckpointParticipant)attack;
        PlayerSkillResearchTestHub.GrantCombatTokens(_research, 6);
        Assert.That(_research.TryUnlock(PlayerSkillId.DualWield), Is.True);
        for (int i = 0; i < 5; i++)
            Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.DefaultGunTrait), Is.True);
        Assert.That(_player.GetComponent<PlayerWeaponSelection>().TrySelectWeapon(WeaponType.DefaultGun), Is.True);
        _player.GetComponent<PlayerWeaponVisual>().Refresh();
        // 구버전 복원 후의 전체 페이로드를 비교하므로 기준 탄창도 가득 채웁니다.
        var ammo = _player.GetComponent<PlayerWeaponAmmo>();
        var state = (PlayerWeaponAmmoState)typeof(PlayerWeaponAmmo).GetField("_state", Private).GetValue(ammo);
        float reload = ammo.GetReloadDuration(WeaponType.DefaultGun);
        Assert.That(state.TryStartReload(WeaponType.DefaultGun, reload), Is.True);
        state.AdvanceReload(reload);
        var research = loadout.Capture(context, codec);
        var initial = weapon.Capture(context, codec);
        // 탄환이 없는 v5에는 저격 순서·실패 번호·명중 개수가 없고, v4에는 기본총 기록도 없습니다.
        var payload = initial.CopyPayload();
        var legacy = new CheckpointSection(initial.Key, 4, initial.Kind,
            payload.Take(payload.Length - sizeof(int) * 5 - sizeof(double)).ToArray());
        var previous = new CheckpointSection(initial.Key, 5, initial.Kind,
            payload.Take(payload.Length - sizeof(int) * 3).ToArray());
        ICheckpointRestoreStep Prepare(CheckpointSection section) => weapon.PrepareRestore(
            new CheckpointRestoreContext(context, LoadoutData(context, section, research), CheckpointRestorePolicy.Default), section, codec);
        for (int i = 0; i < 4; i++)
        {
            Assert.That(attack.TryFire(), Is.True);
            _clock.Now += .21;
        }
        var saved = weapon.Capture(context, codec);
        Assert.That(saved.Version, Is.EqualTo(6));
        using (var reset = Prepare(previous)) reset.Apply();
        Assert.That(weapon.Capture(context, codec).CopyPayload(), Is.EqualTo(initial.CopyPayload()));
        using (var reset = Prepare(legacy)) reset.Apply();
        Assert.That(weapon.Capture(context, codec).CopyPayload(), Is.EqualTo(initial.CopyPayload()));
        using (var restore = Prepare(saved)) restore.Apply();
        var bullets = Object.FindObjectsByType<PlayerBullet>(FindObjectsSortMode.None)
            .Where(b => b.gameObject.scene == _scene).ToArray();
        string TypeOf(PlayerBullet bullet) => typeof(PlayerBullet).GetProperty("Round", Private).GetValue(bullet).ToString();
        Assert.That(bullets.Count(b => TypeOf(b) == "Explosive"), Is.EqualTo(1));
        Assert.That(bullets.Single(b => TypeOf(b) == "Explosive").GetComponentInChildren<TrailRenderer>().emitting, Is.True);
        Assert.That(typeof(PlayerAttack).GetField("_defaultGunShots", Private).GetValue(attack), Is.EqualTo(1));
        Assert.That(typeof(PlayerAttack).GetField("_fireRateStacks", Private).GetValue(attack), Is.EqualTo(3));
        yield break;
    }

    [UnityTest]
    public IEnumerator OlderWorldRefillsUsingThePersonalMagazineUpgrade()
    {
        var (loadout, context, codec) = LoadoutCheckpoint();
        var weapon = (ICheckpointParticipant)_player.GetComponent<PlayerAttack>();
        var stats = (ICheckpointParticipant)_player.GetComponent<PlayerBaseStats>();
        var ammo = _player.GetComponent<PlayerWeaponAmmo>();
        int normal = ammo.GetCapacity(WeaponType.DefaultGun);
        var baseWeapon = weapon.Capture(context, codec);
        var baseLoadout = loadout.Capture(context, codec);
        PlayerSkillResearchTestHub.GrantCombatTokens(_research, 2);
        Assert.That(_research.TryUnlock(PlayerSkillId.DualWield), Is.True);
        Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.DefaultGunTrait), Is.True);
        var personal = stats.Capture(context, codec);
        var personalContext = new CheckpointRestoreContext(context, LoadoutData(context, personal), CheckpointRestorePolicy.Default);
        using (var step = stats.PrepareRestore(personalContext, personal, codec)) step.Apply();
        Assert.That(ammo.GetRounds(WeaponType.DefaultGun), Is.EqualTo(normal));

        var world = new CheckpointRestoreContext(context, LoadoutData(context, baseWeapon, baseLoadout), CheckpointRestorePolicy.Default);
        using var weaponStep = weapon.PrepareRestore(world, baseWeapon, codec);
        using var loadoutStep = loadout.PrepareRestore(world, baseLoadout, codec);
        weaponStep.Apply();
        loadoutStep.Apply();
        Assert.That(_research.PassiveRank(PlayerPassiveSkill.DefaultGunTrait), Is.EqualTo(1));
        Assert.That(ammo.GetCapacity(WeaponType.DefaultGun), Is.EqualTo(normal + 15));
        Assert.That(ammo.GetRounds(WeaponType.DefaultGun), Is.EqualTo(normal + 15));
        yield break;
    }

    [UnityTest]
    public IEnumerator CheckpointRefillsExpandedMagazineAndRollbackRestoresThePreviousReload()
    {
        var (loadoutWriter, context, codec) = LoadoutCheckpoint();
        var weaponWriter = (ICheckpointParticipant)_player.GetComponent<PlayerAttack>();
        var baseWeapon = weaponWriter.Capture(context, codec);
        var baseLoadout = loadoutWriter.Capture(context, codec);
        var ammo = _player.GetComponent<PlayerWeaponAmmo>();
        int normal = ammo.GetCapacity(WeaponType.DefaultGun);

        PlayerSkillResearchTestHub.GrantCombatTokens(_research, 6);
        Assert.That(_research.TryUnlock(PlayerSkillId.DualWield), Is.True);
        for (int rank = 1; rank <= 5; rank++)
            Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.DefaultGunTrait), Is.True);
        var ammoState = (PlayerWeaponAmmoState)typeof(PlayerWeaponAmmo).GetField("_state", Private).GetValue(ammo);
        float reload = ammo.GetReloadDuration(WeaponType.DefaultGun);
        Assert.That(ammoState.TryStartReload(WeaponType.DefaultGun, reload), Is.True);
        ammoState.AdvanceReload(reload);
        Assert.That(ammo.GetRounds(WeaponType.DefaultGun), Is.EqualTo(normal + 15));
        Assert.That(_player.GetComponent<PlayerWeaponSelection>().TrySelectWeapon(WeaponType.DefaultGun), Is.True);
        Assert.That(ammoState.TryConsumeRound(WeaponType.DefaultGun), Is.True);
        Assert.That(ammoState.TryConsumeRound(WeaponType.CryoBlaster), Is.True);
        Assert.That(ammoState.TryConsumeRound(WeaponType.Sniper), Is.True);
        Assert.That(ammoState.TryStartReload(WeaponType.DefaultGun, reload), Is.True);

        var expandedWeapon = weaponWriter.Capture(context, codec);
        var expandedLoadout = loadoutWriter.Capture(context, codec);
        var baseContext = new CheckpointRestoreContext(context, LoadoutData(context, baseWeapon, baseLoadout), CheckpointRestorePolicy.Default);
        using (var weapon = weaponWriter.PrepareRestore(baseContext, baseWeapon, codec))
        using (var loadout = loadoutWriter.PrepareRestore(baseContext, baseLoadout, codec))
        {
            weapon.Apply();
            loadout.Apply();
        }
        Assert.That(ammo.GetCapacity(WeaponType.DefaultGun), Is.EqualTo(normal));
        Assert.That(ammo.GetRounds(WeaponType.DefaultGun), Is.EqualTo(normal));

        var invalidContext = new CheckpointRestoreContext(context, LoadoutData(context, expandedWeapon, baseLoadout), CheckpointRestorePolicy.Default);
        Assert.Throws<InvalidDataException>(() => weaponWriter.PrepareRestore(invalidContext, expandedWeapon, codec));

        _player.GetComponent<PlayerWeaponSelection>().TrySelectWeapon(WeaponType.DefaultGun);
        var baseAmmoState = (PlayerWeaponAmmoState)typeof(PlayerWeaponAmmo).GetField("_state", Private).GetValue(ammo);
        Assert.That(baseAmmoState.TryConsumeRound(WeaponType.DefaultGun), Is.True);
        Assert.That(baseAmmoState.TryStartReload(WeaponType.DefaultGun, reload), Is.True);
        baseAmmoState.AdvanceReload(reload * .5);
        var expandedContext = new CheckpointRestoreContext(context, LoadoutData(context, expandedWeapon, expandedLoadout), CheckpointRestorePolicy.Default);
        using var expandedWeaponStep = weaponWriter.PrepareRestore(expandedContext, expandedWeapon, codec);
        using var expandedLoadoutStep = loadoutWriter.PrepareRestore(expandedContext, expandedLoadout, codec);
        expandedWeaponStep.Apply();
        expandedLoadoutStep.Apply();
        Assert.That(ammo.GetCapacity(WeaponType.DefaultGun), Is.EqualTo(normal + 15));
        Assert.That(ammo.GetRounds(WeaponType.DefaultGun), Is.EqualTo(normal + 15));
        Assert.That(ammo.GetRounds(WeaponType.CryoBlaster), Is.EqualTo(ammo.GetCapacity(WeaponType.CryoBlaster)));
        Assert.That(ammo.GetRounds(WeaponType.Sniper), Is.EqualTo(ammo.GetCapacity(WeaponType.Sniper)));
        Assert.That(ammo.IsReloading, Is.False);
        Assert.That(_research.PassiveRank(PlayerPassiveSkill.DefaultGunTrait), Is.EqualTo(5));
        expandedLoadoutStep.Rollback();
        expandedWeaponStep.Rollback();
        Assert.That(ammo.GetCapacity(WeaponType.DefaultGun), Is.EqualTo(normal));
        Assert.That(ammo.GetRounds(WeaponType.DefaultGun), Is.EqualTo(normal - 1));
        Assert.That(ammo.IsReloading, Is.True);
        Assert.That(ammo.ReloadProgress, Is.EqualTo(.5f).Within(.001f));
        yield break;
    }

    [UnityTest]
    public IEnumerator CombatPassivesRespectPrerequisitesAndRestoreAlongsideLegacyRanks()
    {
        var (writer, context, codec) = LoadoutCheckpoint();
        PlayerSkillResearchTestHub.GrantCombatTokens(_research, 8);
        Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.CryoShatter), Is.False);
        Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.EmergencyRepair), Is.False);
        Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.SpannerRepair), Is.True);

        // v10에는 네 패시브 랭크와 세 재사용 대기 시간까지만 있습니다.
        var current = writer.Capture(context, codec);
        var payload = Version14Payload(current);
        int cooldownBytes = 3 * sizeof(float);
        int extraRankBytes = 20 * sizeof(int);
        int shieldBytes = sizeof(int) + 2 * sizeof(float);
        var legacy = new CheckpointSection(current.Key, 10, current.Kind,
            payload[..^(cooldownBytes + extraRankBytes + shieldBytes)]
                .Concat(payload[^(cooldownBytes + shieldBytes)..^shieldBytes]).ToArray());

        Assert.That(_research.TryUnlock(PlayerSkillId.DualWield), Is.True);
        UnlockWeaponSkill(PlayerSkillId.CryoBurst, PlayerPassiveSkill.CryoTrait);
        Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.CryoShatter), Is.True);
        Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.EmergencyRepair), Is.True);
        Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.ChainDetonation), Is.True);
        Assert.That(_research.Tokens, Is.EqualTo(1));
        var grantShield = typeof(PlayerSkillResearch).GetMethod("GrantRepairShield", Private);
        grantShield.Invoke(_research, null);
        var health = _player.GetComponent<PlayerInfo>();
        int initialHealth = health.curHp;
        Assert.That(health.ApplyDamage(6), Is.True);
        Assert.That(health.curHp, Is.EqualTo(initialHealth));
        Assert.That(health.ShieldHealth, Is.EqualTo(14));
        var saved = writer.Capture(context, codec);
        Assert.That(saved.Version, Is.EqualTo(15));

        using var older = writer.PrepareRestore(new CheckpointRestoreContext(context, LoadoutData(context, legacy), CheckpointRestorePolicy.Default), legacy, codec);
        older.Apply();
        Assert.That(_research.PassiveRank(PlayerPassiveSkill.SpannerRepair), Is.EqualTo(1));
        Assert.That(_research.PassiveRank(PlayerPassiveSkill.ChainDetonation), Is.Zero);
        Assert.That(_research.PassiveRank(PlayerPassiveSkill.CryoShatter), Is.Zero);
        Assert.That(_research.PassiveRank(PlayerPassiveSkill.EmergencyRepair), Is.Zero);
        Assert.That(_research.PassiveRank(PlayerPassiveSkill.CryoTrait), Is.Zero);
        Assert.That(_research.Tokens, Is.EqualTo(7));
        Assert.That(health.ShieldHealth, Is.Zero);

        // v12는 패시브 열 개의 합산 랭크를 기록하며, 이 fixture의 랭크는 모두 0 또는 1입니다.
        var savedPayload = Version14Payload(saved);
        int trailerBytes = cooldownBytes + shieldBytes;
        var previousVersion = new CheckpointSection(saved.Key, 12, saved.Kind,
            savedPayload[..^(trailerBytes + 14 * sizeof(int))].Concat(savedPayload[^trailerBytes..]).ToArray());
        using var newer = writer.PrepareRestore(new CheckpointRestoreContext(context, LoadoutData(context, previousVersion), CheckpointRestorePolicy.Default), previousVersion, codec);
        newer.Apply();
        Assert.That(_research.PassiveRank(PlayerPassiveSkill.ChainDetonation), Is.EqualTo(1));
        Assert.That(_research.PassiveRank(PlayerPassiveSkill.CryoShatter), Is.EqualTo(1));
        Assert.That(_research.PassiveRank(PlayerPassiveSkill.EmergencyRepair), Is.EqualTo(1));
        Assert.That(_research.PassiveRank(PlayerPassiveSkill.CryoTrait), Is.EqualTo(1));
        Assert.That(_research.Tokens, Is.EqualTo(1));
        grantShield.Invoke(_research, null);
        Assert.That(health.ShieldHealth, Is.EqualTo(14), "복원한 쿨다운이 보호막 재생성을 막아야 합니다.");
        newer.Rollback();
        Assert.That(health.ShieldHealth, Is.Zero);
        older.Rollback();
        Assert.That(health.ShieldHealth, Is.EqualTo(14));

        PlayerSkillResearchTestHub.GrantCombatTokens(_research, 5);
        for (int rank = 2; rank <= 5; rank++)
            Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.EmergencyRepair), Is.True);
        Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.EmergencyRepair), Is.False);
        _clock.Now += 21;
        grantShield.Invoke(_research, null);
        Assert.That(health.ShieldHealth, Is.EqualTo(40));
        var upgraded = writer.Capture(context, codec);
        _clock.Now += 21;
        Assert.That(health.ShieldHealth, Is.Zero);
        using var upgradedStep = writer.PrepareRestore(new CheckpointRestoreContext(context, LoadoutData(context, upgraded), CheckpointRestorePolicy.Default), upgraded, codec);
        upgradedStep.Apply();
        Assert.That(health.ShieldHealth, Is.EqualTo(40));
        yield break;
    }

    [UnityTest]
    public IEnumerator OldCombatPassivesRefundOnlyExcessRanksAndKeepTheShield()
    {
        var (writer, context, codec) = LoadoutCheckpoint();
        PlayerSkillResearchTestHub.GrantTokens(_research, 19);
        Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.SpannerRepair), Is.True);
        for (int i = 0; i < 5; i++) Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.EmergencyRepair), Is.True);
        for (int i = 0; i < 3; i++) Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.ChainDetonation), Is.True);
        for (int i = 0; i < 10; i++) Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.Movement), Is.True);
        typeof(PlayerSkillResearch).GetMethod("GrantRepairShield", Private).Invoke(_research, null);
        var current = writer.Capture(context, codec);
        var payload = current.CopyPayload();
        // 옛 저장의 긴급 정비 5+5+5와 연쇄 폭파 1+1+1을 구성합니다. 투자 합계는 그대로 둡니다.
        int shield = payload.Length - 3 * (sizeof(int) + 5 * sizeof(float)) - 3 * sizeof(int);
        int first = shield - (3 + 13 + 7 * 2) * sizeof(int);
        void WriteRank(PlayerPassiveSkill id, int offset, int level) =>
            BitConverter.GetBytes(level).CopyTo(payload, first + (offset + (int)id) * sizeof(int));
        foreach (int offset in new[] { 0, 13, 20 })
        {
            WriteRank(PlayerPassiveSkill.Movement, offset, 0);
            WriteRank(PlayerPassiveSkill.EmergencyRepair, offset, 5);
            WriteRank(PlayerPassiveSkill.ChainDetonation, offset, 1);
        }
        BitConverter.GetBytes(90).CopyTo(payload, shield);
        var old = new CheckpointSection(current.Key, 15, current.Kind, payload);
        void Restore(CheckpointSection section)
        {
            using var step = writer.PrepareRestore(new CheckpointRestoreContext(context, LoadoutData(context, section),
                CheckpointRestorePolicy.Default), section, codec);
            step.Apply();
            Assert.That(_research.PassiveRank(PlayerPassiveSkill.EmergencyRepair), Is.EqualTo(5));
            Assert.That(_research.PassiveRank(PlayerPassiveSkill.ChainDetonation), Is.EqualTo(3));
            Assert.That(_player.GetComponent<PlayerInfo>().ShieldHealth, Is.EqualTo(40));
            Assert.That(_research.Tokens, Is.EqualTo(10));
        }
        Restore(new CheckpointSection(old.Key, 14, old.Kind, Version14Payload(old)));
        Restore(old);
        Restore(writer.Capture(context, codec));
        yield break;
    }

    [UnityTest]
    public IEnumerator BombCountsOnlyDistinctHurtboxesInTheCurrentMatch()
    {
        Reward();
        Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.ChainDetonation), Is.True);
        var skill = _player.GetComponent<PlayerBomb>();
        var charges = (PlayerSkillCharges)typeof(PlayerBomb).GetProperty("Charges", Private).GetValue(skill);
        Assert.That(charges.TryConsume(), Is.True);
        float remaining = charges.Remaining;

        var first = PrecisionTarget(Vector2.right * 2);
        first.gameObject.AddComponent<CircleCollider2D>().isTrigger = true;
        var second = PrecisionTarget(Vector2.left * 2);
        var outside = PrecisionTarget(Vector2.right * 12);
        var sensor = new GameObject("Enemy sensor");
        sensor.transform.SetParent(outside.transform, false);
        sensor.layer = LayerMask.NameToLayer("EnemySensor");
        sensor.AddComponent<CircleCollider2D>().radius = 6;
        var previousMatch = PrecisionTarget(Vector2.up * 2, new Clock());
        var explosion = SpawnPracticeBomb();
        Physics2D.SyncTransforms();
        Assert.That(explosion.Explode(), Is.True);

        int damage = Mathf.RoundToInt(explosion.Damage);
        Assert.That(first.CurrentHealth, Is.EqualTo(first.MaxHealth - damage));
        Assert.That(second.CurrentHealth, Is.EqualTo(second.MaxHealth - damage));
        Assert.That(outside.CurrentHealth, Is.EqualTo(outside.MaxHealth));
        Assert.That(previousMatch.CurrentHealth, Is.EqualTo(previousMatch.MaxHealth));
        Assert.That(charges.Remaining, Is.EqualTo(remaining));
        yield break;
    }

    private PlayerBombExplosion SpawnPracticeBomb()
    {
        var bomb = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/bomb.prefab"),
            _player.transform.position, Quaternion.identity);
        FieldSimulationTime.BindSpawned(bomb, _player.transform);
        var explosion = bomb.GetComponent<PlayerBombExplosion>();
        explosion.BindOwner(_player.transform);
        return explosion;
    }

    [UnityTest]
    public IEnumerator CombatPassivesAccelerateOnlyTheNextChargeAndShatterOncePerSlow()
    {
        PlayerSkillResearchTestHub.GrantCombatTokens(_research, 5);
        Assert.That(_research.TryUnlock(PlayerSkillId.DualWield), Is.True);
        UnlockWeaponSkill(PlayerSkillId.CryoBurst, PlayerPassiveSkill.CryoTrait);
        Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.CryoShatter), Is.True);
        Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.ChainDetonation), Is.True);

        EnemyHealth target = PrecisionTarget(new Vector2(2, 0));
        var mark = typeof(PlayerSkillResearch).GetMethod("MarkCryoShatter", Private);
        var multiplier = typeof(PlayerSkillResearch).GetMethod("CryoShatterMultiplier", Private);
        var markArgs = new object[] { target, 1.5f };
        var targetArgs = new object[] { target };
        mark.Invoke(_research, markArgs);
        Assert.That(multiplier.Invoke(_research, targetArgs), Is.EqualTo(1.2f).Within(.001f));
        typeof(PlayerSkillResearch).GetMethod("ConsumeCryoShatter", Private).Invoke(_research, targetArgs);
        _clock.Now = 1;
        mark.Invoke(_research, markArgs);
        Assert.That(multiplier.Invoke(_research, targetArgs), Is.EqualTo(1f));
        _clock.Now = 2.51;
        mark.Invoke(_research, markArgs);
        Assert.That(multiplier.Invoke(_research, targetArgs), Is.EqualTo(1.2f).Within(.001f));

        PrecisionTarget(new Vector2(2, 1));
        PrecisionTarget(new Vector2(2, -1));
        var skill = _player.GetComponent<PlayerBomb>();
        var charges = (PlayerSkillCharges)typeof(PlayerBomb).GetProperty("Charges", Private).GetValue(skill);
        Assert.That(charges.TryConsume() && charges.TryConsume(), Is.True);
        float cycle = charges.Remaining;
        charges.Tick(cycle - 1);
        Assert.That(SpawnPracticeBomb().Explode(), Is.True);
        Assert.That(charges.Current, Is.EqualTo(skill.MaxBombCount - 1));
        Assert.That(charges.Remaining, Is.EqualTo(cycle).Within(.001f));
        yield break;
    }

    [UnityTest]
    public IEnumerator LegacyLoadoutPreservesEveryVersionOneQESelectionAndResavesWithoutChargingTokens()
    {
        var (writer,context,codec)=LoadoutCheckpoint();
        for(int q=0;q<=4;q++)for(int e=0;e<=4;e++)
        {
            if(q!=0&&q==e)continue;
            var section=codec.Write(writer.Key,1,CheckpointSectionKind.World,w=>
            {codec.WriteText(w,"tree-player");w.Write(q);w.Write(e);});
            var before=writer.Capture(context,codec).CopyPayload();
            using(var step=writer.PrepareRestore(new CheckpointRestoreContext(context,LoadoutData(context,section),CheckpointRestorePolicy.Default),section,codec))
            {
                Assert.That(writer.Capture(context,codec).CopyPayload(),Is.EqualTo(before),"Prepare must not mutate live research or Q/E.");
                step.Apply();step.Apply();
                Assert.That(_controller.Loadout.Q,Is.EqualTo((PlayerSkillId)q));Assert.That(_controller.Loadout.E,Is.EqualTo((PlayerSkillId)e));
                Assert.That(_research.Tokens,Is.Zero,$"Legacy Q={q}, E={e} must not consume new research tokens.");
                Assert.That(_player.GetComponent<PlayerExperience>().Level,Is.EqualTo(1));
                int highest=Math.Max(q,e);
                for(int id=1;id<=6;id++)
                    Assert.That(_research.Level((PlayerSkillId)id),Is.EqualTo(id<=Math.Max(1,highest)?1:0));
                var candidates=Enumerable.Range(0,4).Select(_research.Candidate).Where(id=>id!=PlayerSkillId.None).ToArray();
                Assert.That(candidates.Distinct().Count(),Is.EqualTo(candidates.Length));
                Assert.That(candidates,Does.Contain(PlayerSkillId.Bomb));
                if(q!=0){Assert.That(candidates,Does.Contain((PlayerSkillId)q));Assert.That(_controller.IsAvailable((PlayerSkillId)q),Is.True);}
                if(e!=0){Assert.That(candidates,Does.Contain((PlayerSkillId)e));Assert.That(_controller.IsAvailable((PlayerSkillId)e),Is.True);}
                Assert.That(_research.IsUnlocked(PlayerSkillId.Portal),Is.False);Assert.That(_research.IsUnlocked(PlayerSkillId.DualWield),Is.False);
                var migrated=writer.Capture(context,codec);Assert.That(migrated.Version,Is.EqualTo(15));
                using(var resaved=writer.PrepareRestore(new CheckpointRestoreContext(context,LoadoutData(context,migrated),CheckpointRestorePolicy.Default),migrated,codec))
                    resaved.Apply();
                Assert.That(_research.Tokens,Is.Zero);Assert.That(_controller.Loadout.Q,Is.EqualTo((PlayerSkillId)q));
                step.Rollback();Assert.That(writer.Capture(context,codec).CopyPayload(),Is.EqualTo(before));
            }
        }
        yield return null;Assert.That(_research.Tokens,Is.Zero);
    }

    [UnityTest]
    public IEnumerator LegacyLoadoutAtLevelFiveKeepsPaidUpgradesAndRewardsAcrossResaveAndActorReplacement()
    {
        Reward();var (writer,context,codec)=LoadoutCheckpoint();
        using var scope=new InputLockService();_controller.BindInputBlocker(scope);
        var section=codec.Write(writer.Key,1,CheckpointSectionKind.World,w=>
        {codec.WriteText(w,"tree-player");w.Write((int)PlayerSkillId.LureBeacon);w.Write((int)PlayerSkillId.EnergyBarrier);});
        using(var step=writer.PrepareRestore(new CheckpointRestoreContext(context,LoadoutData(context,section),CheckpointRestorePolicy.Default),section,codec))step.Apply();
        yield return null;
        Assert.That(_research.Tokens,Is.EqualTo(5));Assert.That(_research.TryUpgrade(PlayerSkillId.LureBeacon),Is.True);
        Assert.That(_research.TryUnlock(PlayerSkillId.Portal),Is.True);Assert.That(_research.Tokens,Is.EqualTo(3));
        var saved=writer.Capture(context,codec);
        using(var step=writer.PrepareRestore(new CheckpointRestoreContext(context,LoadoutData(context,saved),CheckpointRestorePolicy.Default),saved,codec))step.Apply();
        var replacement=SpawnResearchReplacement(scope,false,6);
        Assert.That(replacement.Research.Level(PlayerSkillId.LureBeacon),Is.EqualTo(2));Assert.That(replacement.Research.Tokens,Is.EqualTo(3));
        Assert.That(replacement.Loadout.Q,Is.EqualTo(PlayerSkillId.LureBeacon));Assert.That(replacement.Loadout.E,Is.EqualTo(PlayerSkillId.EnergyBarrier));
        replacement.GetComponent<PlayerExperience>().AddExperience((int)replacement.GetComponent<PlayerExperience>().RemainingToNextLevel);replacement.GetComponent<PlayerBaseStats>().TryClaimAllRewards();
        Assert.That(replacement.Research.Tokens,Is.EqualTo(4));
        yield return null;Assert.That(replacement.Research.Tokens,Is.EqualTo(4));
    }

    [UnityTest]
    public IEnumerator LegacyLoadoutRejectsInvalidOldPayloadsBeforeChangingLiveState()
    {
        var (writer,context,codec)=LoadoutCheckpoint();var before=writer.Capture(context,codec).CopyPayload();
        foreach(var invalid in new[]{(-1,0),(99,0),(1,1),(5,0),(0,6)})
            Reject(codec.Write(writer.Key,1,CheckpointSectionKind.World,w=>{codec.WriteText(w,"tree-player");w.Write(invalid.Item1);w.Write(invalid.Item2);}));
        Reject(codec.Write(writer.Key,1,CheckpointSectionKind.World,w=>{codec.WriteText(w,"another-player");w.Write(1);w.Write(0);}));
        Reject(codec.Write(writer.Key,1,CheckpointSectionKind.World,w=>{codec.WriteText(w,"tree-player");w.Write(1);}));
        Reject(codec.Write(writer.Key,1,CheckpointSectionKind.World,w=>{codec.WriteText(w,"tree-player");w.Write(1);w.Write(0);w.Write(true);}));
        Reject(codec.Write(writer.Key,99,CheckpointSectionKind.World,w=>{}));
        void Reject(CheckpointSection section)
        {
            Assert.Throws<InvalidDataException>(()=>writer.PrepareRestore(new CheckpointRestoreContext(context,LoadoutData(context,section),CheckpointRestorePolicy.Default),section,codec));
            Assert.That(writer.Capture(context,codec).CopyPayload(),Is.EqualTo(before));
        }
        yield break;
    }

    [UnityTest]
    public IEnumerator LegacyLoadoutRejectsAnUnconfiguredOldSkillWithoutChangingResearch()
    {
        var (writer,context,codec)=LoadoutCheckpoint();var before=writer.Capture(context,codec).CopyPayload();
        var beacon=new SerializedObject(_player.GetComponent<PlayerBeaconSkill>());
        beacon.FindProperty("_prefab").objectReferenceValue=null;beacon.ApplyModifiedPropertiesWithoutUndo();
        var section=codec.Write(writer.Key,1,CheckpointSectionKind.World,w=>
        {codec.WriteText(w,"tree-player");w.Write((int)PlayerSkillId.LureBeacon);w.Write((int)PlayerSkillId.None);});
        Assert.Throws<InvalidDataException>(()=>writer.PrepareRestore(new CheckpointRestoreContext(context,LoadoutData(context,section),CheckpointRestorePolicy.Default),section,codec));
        Assert.That(writer.Capture(context,codec).CopyPayload(),Is.EqualTo(before));
        yield break;
    }

    [UnityTest]
    public IEnumerator LegacyLoadoutWithoutResearchKeepsTheOriginalQEOnlyConfiguration()
    {
        var (writer,context,codec)=LoadoutCheckpoint();
        Object.Destroy(_research);yield return null;Assert.That(_controller.Research,Is.Null);
        var section=codec.Write(writer.Key,1,CheckpointSectionKind.World,w=>
        {codec.WriteText(w,"tree-player");w.Write((int)PlayerSkillId.EnergyBarrier);w.Write((int)PlayerSkillId.Bomb);});
        using(var step=writer.PrepareRestore(new CheckpointRestoreContext(context,LoadoutData(context,section),CheckpointRestorePolicy.Default),section,codec))
        {
            step.Apply();Assert.That(_controller.Loadout.Q,Is.EqualTo(PlayerSkillId.EnergyBarrier));Assert.That(_controller.Loadout.E,Is.EqualTo(PlayerSkillId.Bomb));
            var saved=writer.Capture(context,codec);
            using(var resaved=writer.PrepareRestore(new CheckpointRestoreContext(context,LoadoutData(context,saved),CheckpointRestorePolicy.Default),saved,codec))resaved.Apply();
            Assert.That(_controller.Research,Is.Null);step.Rollback();Assert.That(_controller.Loadout.Q,Is.EqualTo(PlayerSkillId.None));
        }
    }

    [UnityTest]
    public IEnumerator LegacyLoadoutResearchVersionsThreeThroughSixStillRestoreAndRejectInvalidGrantAccounting()
    {
        var (writer,context,codec)=LoadoutCheckpoint();
        foreach(int version in new[]{3,4,5,6})
        {
            var section=ResearchSection(version,version==3?2:3,0);
            using(var step=writer.PrepareRestore(new CheckpointRestoreContext(context,LoadoutData(context,section),CheckpointRestorePolicy.Default),section,codec))
            {
                step.Apply();Assert.That(_research.Tokens,Is.EqualTo(3));Assert.That(_research.Level(PlayerSkillId.Bomb),Is.EqualTo(2));
                Assert.That(_research.Level(PlayerSkillId.PlayerTurret),Is.EqualTo(1));Assert.That(_controller.Loadout.E,Is.EqualTo(PlayerSkillId.PlayerTurret));
                step.Rollback();
            }
        }
        foreach(int grants in new[]{1<<1,1<<3,1<<5,1<<2})
        {
            // Bomb/new skills/not-unlocked skills cannot be legacy grants; even valid grant bits must balance the ledger.
            var section=ResearchSection(5,3,grants);
            Assert.Throws<InvalidDataException>(()=>writer.PrepareRestore(new CheckpointRestoreContext(context,LoadoutData(context,section),CheckpointRestorePolicy.Default),section,codec));
        }
        CheckpointSection ResearchSection(int version,int tokens,int grants)=>codec.Write(writer.Key,version,CheckpointSectionKind.World,w=>
        {
            codec.WriteText(w,"tree-player");w.Write((int)PlayerSkillId.Bomb);w.Write((int)PlayerSkillId.PlayerTurret);w.Write(true);
            w.Write(tokens);w.Write(5);w.Write((1<<1)|(1<<2));
            foreach(int id in new[]{1,2,0,0})w.Write(id);foreach(int upgrade in new[]{0,1,0,0,0,0,0})w.Write(upgrade);
            if(version>=5)w.Write(grants);
            if (version >= 6) { w.Write(5); w.Write(5); w.Write(0); } // Legacy reward through, total, and new claims.
        });
        yield break;
    }

    [UnityTest]
    public IEnumerator LegacyLoadoutPassesCheckpointServiceAndRollsBackWhenAnotherWorldFeatureFails()
    {
        var (writer,context,codec)=LoadoutCheckpoint();
        PlayerSkillResearchTestHub.GrantTokens(_research,1);Assert.That(_research.TryUpgrade(PlayerSkillId.Bomb),Is.True);Assert.That(_controller.TryEquip(0,PlayerSkillId.Bomb),Is.True);
        var before=writer.Capture(context,codec).CopyPayload();var runtime=new LoadoutCheckpointRuntime(context.Config,_clock);
        using var service=new CheckpointService(runtime,new LoadoutCheckpointStore(),codec);using var registration=service.Register(writer);
        var section=codec.Write(writer.Key,1,CheckpointSectionKind.World,w=>
        {codec.WriteText(w,"tree-player");w.Write((int)PlayerSkillId.LureBeacon);w.Write((int)PlayerSkillId.PlayerTurret);});
        var later=new LaterWorldFeature();using var laterRegistration=service.Register(later);
        var data=LoadoutData(context,section,later.Capture(context,codec));
        var failed=service.Restore(data);
        Assert.That(failed.Status,Is.EqualTo(CheckpointOperationStatus.Failed),failed.Reason);
        Assert.That(failed.Reason,Is.EqualTo("RestoreRolledBack"));Assert.That(runtime.Faulted,Is.False);
        Assert.That(writer.Capture(context,codec).CopyPayload(),Is.EqualTo(before));
        later.Fail=false;var restored=service.Restore(data);
        Assert.That(restored.Status,Is.EqualTo(CheckpointOperationStatus.Restored),restored.Reason);
        Assert.That(_controller.Loadout.Q,Is.EqualTo(PlayerSkillId.LureBeacon));Assert.That(_controller.Loadout.E,Is.EqualTo(PlayerSkillId.PlayerTurret));
        Assert.That(_research.Level(PlayerSkillId.Bomb),Is.EqualTo(1));
        yield return null;Assert.That(_research.Tokens,Is.EqualTo(1));
    }

    private sealed class LoadoutCheckpointRuntime : ICheckpointRuntime
    {
        public LoadoutCheckpointRuntime(MatchConfig config,IMatchTime time){Config=config;Time=time;}
        public MatchConfig Config {get;}public IMatchTime Time {get;}
        public bool IsCurrent=>true;public bool IsAuthority=>true;public bool CanCapture=>true;public bool CanRestore=>true;
        public CancellationToken Lifetime=>default;public bool Faulted;
        public IDisposable AcquirePause(string owner)=>new CheckpointRestoreStep(()=>{},()=>{});
        public void BeginRestore(double seconds){}public void FinishRestore(){}public void Fault(Exception error)=>Faulted=true;
    }
    private sealed class LoadoutCheckpointStore : ICheckpointStore
    {
        public Task SaveAsync(CheckpointSlot slot,CheckpointData data,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
        public Task<CheckpointData> LoadAsync(CheckpointSlot slot,CancellationToken cancellationToken=default)=>throw new NotSupportedException();
    }
    private sealed class LaterWorldFeature : ICheckpointParticipant
    {
        public bool Fail=true;public string Key=>"world/after-loadout";public int Version=>1;
        public CheckpointSectionKind Kind=>CheckpointSectionKind.World;public int RestoreOrder=>240;
        public CheckpointSection Capture(CheckpointCaptureContext context,ICheckpointPayloadCodec codec)=>codec.Write(Key,Version,Kind,w=>{});
        public ICheckpointRestoreStep PrepareRestore(CheckpointRestoreContext context,CheckpointSection section,ICheckpointPayloadCodec codec)
            =>new CheckpointRestoreStep(()=>{if(Fail)throw new InvalidOperationException("Deliberate later Feature failure.");},()=>{});
    }
    [UnityTest]
    public IEnumerator UpgradesConsumeTheSameTokensCapAtThreeAndChangeActualSkillStats()
    {
        PlayerSkillResearchTestHub.GrantCombatTokens(_research,15);
        foreach(var id in new[]{PlayerSkillId.DualWield,PlayerSkillId.PlayerTurret,PlayerSkillId.EnergyBarrier,PlayerSkillId.LureBeacon,PlayerSkillId.Portal})
            Assert.That(_research.TryUnlock(id),Is.True);
        var capture = typeof(PlayerSkillResearch).GetMethod("Capture",Private);
        var restore = typeof(PlayerSkillResearch).GetMethod("Restore",Private);
        var baseline = capture.Invoke(_research,null);
        foreach(var id in new[]{PlayerSkillId.Bomb,PlayerSkillId.DualWield,PlayerSkillId.PlayerTurret,PlayerSkillId.EnergyBarrier,PlayerSkillId.LureBeacon,PlayerSkillId.Portal})
        {
            restore.Invoke(_research,new[]{baseline});
            float before=_controller.UpgradeStatValue(id), hp=_controller.UpgradeHealthValue(id), duration=_controller.UpgradeDurationValue(id);int tokens=_research.Tokens;
            if (id == PlayerSkillId.Bomb) Assert.That(before, Is.EqualTo(50f));
            Assert.That(_research.TryUpgrade(id),Is.True);
            if (id == PlayerSkillId.Bomb) Assert.That(_controller.UpgradeStatValue(id), Is.EqualTo(100f));
            Assert.That(_research.TryUpgrade(id),Is.True);
            Assert.That(_research.Tokens,Is.EqualTo(tokens-2));Assert.That(_research.Level(id),Is.EqualTo(3));
            Assert.That(_controller.UpgradeStatValue(id),Is.EqualTo(id == PlayerSkillId.Bomb ? 150f : before * 1.3f).Within(.001f));
            Assert.That(_controller.UpgradeHealthValue(id),Is.EqualTo(hp*1.3f).Within(.001f));
            Assert.That(_controller.UpgradeDurationValue(id),Is.EqualTo(duration*1.3f).Within(.001f));
            Assert.That(_research.TryUpgrade(id),Is.False);
        }
        restore.Invoke(_research,new[]{baseline});
        foreach(var id in new[]{PlayerSkillId.Bomb,PlayerSkillId.PlayerTurret,PlayerSkillId.DualWield})
        { Assert.That(_research.TryUpgrade(id),Is.True);Assert.That(_research.TryUpgrade(id),Is.True); }
        var bomb=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/bomb.prefab"));SceneManager.MoveGameObjectToScene(bomb,_scene);
        bomb.GetComponent<PlayerBombExplosion>().BindOwner(_player.transform);
        Assert.That(bomb.GetComponent<PlayerBombExplosion>().Damage,Is.EqualTo(_controller.UpgradeStatValue(PlayerSkillId.Bomb)).Within(.001));
        var turret=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/PlayerTurret.prefab"));SceneManager.MoveGameObjectToScene(turret,_scene);
        turret.GetComponent<PlayerTurret>().AssignOwner(_player.GetComponent<PlayerTurretSkill>());
        Assert.That(turret.GetComponent<PlayerTurret>().ShotDamage,Is.EqualTo(_controller.UpgradeStatValue(PlayerSkillId.PlayerTurret)).Within(.001));
        Assert.That(PlayerSkillResearchTestHub.Assign(_research,1,PlayerSkillId.DualWield),Is.True);Assert.That(_controller.TryEquip(0,PlayerSkillId.DualWield),Is.True);
        _player.GetComponent<PlayerWeaponSelection>().TrySelectWeapon(WeaponType.DefaultGun);Assert.That(_controller.TryUseSlot(0),Is.True);
        Assert.That(_player.GetComponent<PlayerDualWieldSkill>().ActiveRemaining,Is.EqualTo(10.4f).Within(.001));
        Assert.That(_player.GetComponent<PlayerAttack>().TryFire(),Is.True);
        var bullets=Object.FindObjectsByType<PlayerBullet>(FindObjectsSortMode.None).Where(b=>b.gameObject.scene==_scene).ToArray();
        Assert.That(bullets.Length,Is.EqualTo(2));foreach(var bullet in bullets)
            Assert.That((float)typeof(PlayerBullet).GetField("_damage",Private).GetValue(bullet),Is.EqualTo(13*1.3f).Within(.001f));
        yield break;
    }
    [UnityTest]
    public IEnumerator UpgradedDevicesKeepTheirSpawnedHealthLifetimeAndCheckpointValues()
    {
        PlayerSkillResearchTestHub.GrantCombatTokens(_research,9);
        foreach(var id in new[]{PlayerSkillId.PlayerTurret,PlayerSkillId.EnergyBarrier,PlayerSkillId.LureBeacon})
        { Assert.That(_research.TryUnlock(id),Is.True);Assert.That(_research.TryUpgrade(id),Is.True);Assert.That(_research.TryUpgrade(id),Is.True); }
        var identity=_player.GetComponent<PlayerActorIdentity>();if(identity==null)identity=_player.AddComponent<PlayerActorIdentity>();identity.Bind(new PlayerId("tree-player"),0);
        var config=new MatchConfig(new MatchId("skill-tree-test"),MatchMode.Story,new StageId("stage"),new DefinitionId("normal"),"test",1,new[]{new PlayerLoadoutSnapshot(new PlayerId("tree-player"),null)});
        var context=new CheckpointCaptureContext(config,0,Guid.NewGuid());var codec=new BinaryCheckpointPayloadCodec();
        var beacon=_player.GetComponent<PlayerBeaconSkill>();var barrier=_player.GetComponent<PlayerBarrierSkill>();
        typeof(PlayerBeaconSkill).GetMethod("TryPlace",Private).Invoke(beacon,new object[]{_player.transform.position+Vector3.right*5,false});
        typeof(PlayerBarrierSkill).GetMethod("TryPlace",Private).Invoke(barrier,new object[]{_player.transform.position+Vector3.up*5,false});
        typeof(PlayerBarrierSkill).GetMethod("TryPlace",Private).Invoke(barrier,new object[]{_player.transform.position+new Vector3(5,5),false});
        barrier.CancelPlacement(); // 실제 배치 확정 경로처럼 첫 지점 선택 상태를 종료합니다.
        foreach(var skill in new PlayerSkillBase[]{beacon,barrier})
        {
            var kind=skill==beacon?PlayerFieldDeviceKind.Beacon:PlayerFieldDeviceKind.Barrier;
            PlayerFieldDevice Device()=>Object.FindObjectsByType<PlayerFieldDevice>(FindObjectsSortMode.None).Single(d=>d.gameObject.scene==_scene&&d.Kind==kind&&d.IsAlive);
            Assert.That(Device().Health,Is.EqualTo(kind==PlayerFieldDeviceKind.Beacon?104:390).Within(.001));
            Assert.That((float)typeof(PlayerFieldDevice).GetField("_remaining",Private).GetValue(Device()),Is.EqualTo(26f).Within(.001));
            var writer=(ICheckpointParticipant)skill;var saved=writer.Capture(context,codec);Device().TakeDamage(10);
            var checkpoint=new CheckpointData(Guid.NewGuid(),DateTimeOffset.UtcNow,config.MatchId,config.StageId,config.DifficultyProfileId,config.Mode,1,"test",0,1,new[]{saved});
            using(var step=writer.PrepareRestore(new CheckpointRestoreContext(context,checkpoint,CheckpointRestorePolicy.Default),saved,codec))
            {step.Apply();Assert.That(Device().Health,Is.EqualTo(kind==PlayerFieldDeviceKind.Beacon?104:390).Within(.001));step.Rollback();Assert.That(Device().Health,Is.EqualTo(kind==PlayerFieldDeviceKind.Beacon?94:380).Within(.001));}
        }
        var turret=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/PlayerTurret.prefab"));SceneManager.MoveGameObjectToScene(turret,_scene);
        var health=turret.GetComponent<PlayerTurretHealth>();typeof(PlayerTurretHealth).GetMethod("SetDeploymentHealth",Private).Invoke(health,new object[]{.5f,1.3f});
        float upgradedMaximum = health.BaseMaxHealth * 1.3f;
        Assert.That(health.MaxHealth, Is.EqualTo(upgradedMaximum).Within(.001f));
        Assert.That(health.Health, Is.EqualTo(upgradedMaximum * .5f).Within(.001f));
        var savedHealth=typeof(PlayerTurretHealth).GetMethod("CaptureCheckpoint",Private).Invoke(health,null);
        health.TakeDamage(10);
        typeof(PlayerTurretHealth).GetMethod("RestoreCheckpoint",Private).Invoke(health,new object[]{130f,65f,0f,0f});
        Assert.That(health.MaxHealth, Is.EqualTo(upgradedMaximum).Within(.001f));
        Assert.That(health.HealthRatio,Is.EqualTo(.5f).Within(.001));
        Assert.That(PlayerSkillDescriptions.UpgradeStats(PlayerSkillId.EnergyBarrier,_controller),Does.Contain("체력").And.Contain("지속시간").And.Contain("26"));
        yield break;
    }

    [UnityTest]
    public IEnumerator DualWieldKeepsOriginalGunPoseAndPlacesSecondHandJustToItsLeftForEveryAim()
    {
        var visual=_player.GetComponent<PlayerWeaponVisual>();
        var aims=new[]{Vector2.right*8,Vector2.left*8,Vector2.up*8,Vector2.down*8,new Vector2(-7,5)};
        var positions=new Vector3[aims.Length];var rotations=new Quaternion[aims.Length];var muzzles=new Vector3[aims.Length];
        for(int i=0;i<aims.Length;i++)
        {
            Aim(aims[i]);visual.Refresh();
            positions[i]=visual.Renderer.transform.localPosition;rotations[i]=visual.Renderer.transform.localRotation;
            Assert.That(visual.TryGetMuzzlePosition(out muzzles[i]),Is.True);
        }
        ActivateDual(WeaponType.DefaultGun);
        var secondary=(SpriteRenderer)typeof(PlayerWeaponVisual).GetField("_secondaryWeapon",Private).GetValue(visual);
        var authoredGrip=new SerializedObject(visual).FindProperty("_aimDefaultGun").FindPropertyRelative("grip").vector2Value;
        for(int i=0;i<aims.Length;i++)
        {
            Aim(aims[i]);visual.Refresh();
            Assert.That(Vector3.Distance(visual.Renderer.transform.localPosition,positions[i]),Is.LessThan(.001f),"Activating dual wield must keep the original gun in place.");
            Assert.That(Quaternion.Angle(visual.Renderer.transform.localRotation,rotations[i]),Is.LessThan(.01f));
            Assert.That(visual.TryGetMuzzlePosition(out var primary),Is.True);
            Assert.That(Vector3.Distance(primary,muzzles[i]),Is.LessThan(.01f));
            Vector3 Grip(SpriteRenderer renderer)
            {
                Vector2 p=(renderer.sprite.rect.size*authoredGrip-renderer.sprite.pivot)/renderer.sprite.pixelsPerUnit;
                if(renderer.flipY)p.y=-p.y;return _player.transform.InverseTransformPoint(renderer.transform.TransformPoint(p));
            }
            var first=Grip(visual.Renderer);var second=Grip(secondary);
            Assert.That(second.x,Is.EqualTo(first.x-.45f).Within(.01f));
            Assert.That(first.y,Is.EqualTo(second.y).Within(.01f));
            Assert.That(visual.TryGetSecondaryMuzzle(out var muzzle,out var direction),Is.True);
            Assert.That(Vector2.Angle(direction,_player.GetComponent<PlayerInputHandler>().MouseWorldPosition-(Vector2)muzzle),Is.LessThan(.01));
        }
        yield break;
    }
    [UnityTest]
    public IEnumerator GuestPortalTravelAndRecoveryUseTheOwnersAuthoritativeEndpoints()
    {
        Reward();
        foreach (var id in new[] { PlayerSkillId.PlayerTurret, PlayerSkillId.EnergyBarrier, PlayerSkillId.LureBeacon, PlayerSkillId.Portal })
            Assert.That(_research.TryUnlock(id), Is.True);
        Assert.That(PlayerSkillResearchTestHub.Assign(_research, 1, PlayerSkillId.Portal), Is.True);
        Assert.That(_controller.TryEquip(0, PlayerSkillId.Portal), Is.True);
        Assert.That(PlayerSkillResearchTestHub.Assign(_research, 2, PlayerSkillId.PlayerTurret), Is.True);
        Assert.That(_controller.TryEquip(1, PlayerSkillId.PlayerTurret), Is.True);
        var portal = _player.GetComponent<PlayerPortalSkill>();
        var turret = _player.GetComponent<PlayerTurretSkill>();
        var origin = _player.transform.position;
        var grid = new GameObject("Portal network grid", typeof(Grid));
        SceneManager.MoveGameObjectToScene(grid, _scene);
        grid.transform.position = origin;
        var map = new GameObject("Ground", typeof(Tilemap), typeof(TilemapCollider2D)).GetComponent<Tilemap>();
        map.transform.SetParent(grid.transform, false);
        var tile = ScriptableObject.CreateInstance<Tile>();
        tile.colliderType = Tile.ColliderType.None;
        for (int x = -4; x < 16; x++)
        for (int y = -5; y < 6; y++) map.SetTile(new Vector3Int(x, y, 0), tile);
        foreach (var device in new Component[] { portal, turret })
        {
            var data = new SerializedObject(device);
            data.FindProperty("_placementGround").objectReferenceValue = map;
            data.ApplyModifiedPropertiesWithoutUndo();
        }
        var control = _player.GetComponent<PlayerControlState>();
        control.BindRemoteAuthority();
        _player.GetComponent<PlayerInputHandler>().enabled = true;
        _player.GetComponent<PlayerMovement>().enabled = true;
        _player.GetComponent<Rigidbody2D>().simulated = true;
        IFieldCombatBinding host = control;
        // 두 실행 환경의 플레이어가 서로의 포털 진입과 도착을 가로막지 않도록 물리 씬을 분리합니다.
        var guestScene = SceneManager.CreateScene("Portal guest", new CreateSceneParameters(LocalPhysicsMode.Physics2D));
        var copy = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab"),
            origin + Vector3.up * 20, Quaternion.identity);
        SceneManager.MoveGameObjectToScene(copy, guestScene);
        var replica = copy.GetComponent<PlayerControlState>();
        replica.BindLocalReplica();
        var view = copy.GetComponent<PlayerPortalSkill>();
        IFieldCombatBinding client = replica;
        var sent = new System.Collections.Generic.List<FieldCombatKind>();
        client.Requested += action => { sent.Add(action.Kind); host.QueueRemoteRequest(action); };
        void Stand(GameObject actor, Vector3 point)
        {
            var feet = actor.GetComponent<PlayerDirectionalColliders>().GroundPosition;
            actor.transform.position += point - (Vector3)feet;
            actor.GetComponent<Rigidbody2D>().position = actor.transform.position;
            Physics2D.SyncTransforms();
        }
        void Press(bool travel)
        {
            int before = sent.Count;
            var input = copy.GetComponent<PlayerInputHandler>();
            typeof(PlayerInputHandler).GetProperty("WasReloadPressed").SetValue(input, travel);
            typeof(PlayerInputHandler).GetProperty("WasRecoverPressed").SetValue(input, !travel);
            typeof(PlayerSkillController).GetMethod("Update", Private).Invoke(copy.GetComponent<PlayerSkillController>(), null);
            typeof(PlayerWeaponAmmo).GetMethod("Update", Private).Invoke(copy.GetComponent<PlayerWeaponAmmo>(), null);
            Assert.That(sent.Count, Is.EqualTo(before + 1));
            Assert.That(sent[before], Is.EqualTo(travel ? FieldCombatKind.TravelPortal : FieldCombatKind.RecoverDevice));
        }
        IEnumerator AdvanceFrames(int count)
        {
            int until = Time.frameCount + count;
            while (Time.frameCount < until) yield return null;
        }
        try
        {
            var a = origin + Vector3.right * 5;
            var b = origin + Vector3.right * 10;
            host.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.PlaceSkillQ, a.x, a.y, (byte)PlayerSkillId.Portal));
            host.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.PlaceSkillQ, b.x, b.y, (byte)PlayerSkillId.Portal));
            yield return AdvanceFrames(3);
            Assert.That(portal.IsLinked, Is.True, portal.PlacementFailure);
            client.ApplyCombatStatus(host.CaptureCombatStatus());
            Assert.That(view.IsLinked, Is.True);
            Assert.That(view.GetEndpoint(0).GetComponentsInChildren<Collider2D>().Any(c => c.enabled), Is.False);
            Stand(copy, a);
            Assert.That(view.TryTravel(), Is.False);
            Assert.That(view.TryRecoverNearest(), Is.False);
            // 게스트만 A 근처에 보이고 호스트 기준으로는 아직 멀면 이동·회수 모두 거절합니다.
            Press(true);
            Press(false);
            yield return AdvanceFrames(3);
            Assert.That(portal.IsLinked, Is.True);
            Assert.That(portal.TravelRemaining, Is.Zero);
            Assert.That(_player.GetComponent<PlayerWeaponAmmo>().IsReloading, Is.False);
            Stand(_player, a + Vector3.down * 2);
            Press(true);
            yield return AdvanceFrames(2);
            Assert.That(Vector2.Distance(_player.GetComponent<PlayerDirectionalColliders>().GroundPosition, b),
                Is.LessThan(.05f), portal.InteractionFailure);
            Assert.That(view.IsLinked, Is.True);
            Stand(copy, b + Vector3.down * 2);
            Press(false);
            yield return AdvanceFrames(2);
            Assert.That(portal.GetEndpoint(0), Is.Not.Null);
            Assert.That(portal.GetEndpoint(1), Is.Null);
            Assert.That(view.IsLinked, Is.True, "회수 확정 상태가 도착하기 전에는 표시를 지우지 않습니다.");
            client.ApplyCombatStatus(host.CaptureCombatStatus());
            Assert.That(view.GetEndpoint(1), Is.Null);

            // 같은 F 입력으로 회수 가능한 터렛도 하나만 반환하고 남은 포털은 유지합니다.
            host.QueueRemoteRequest(new FieldCombatAction(FieldCombatKind.DeployTurretE, b.x + 4, b.y));
            yield return AdvanceFrames(2);
            Assert.That(turret.CurrentTurretCount, Is.EqualTo(turret.MaxTurretCount - 1));
            Stand(_player, b + Vector3.right * 2);
            Press(false);
            yield return AdvanceFrames(2);
            Assert.That(turret.CurrentTurretCount, Is.EqualTo(turret.MaxTurretCount));
            Assert.That(portal.GetEndpoint(0), Is.Not.Null);
            client.UnbindFieldCombat();
            Assert.That(copy.GetComponent<PlayerPortalSkill>().AvailableCount, Is.EqualTo(2));
        }
        finally
        {
            Object.Destroy(tile);
            SceneManager.UnloadSceneAsync(guestScene);
        }
    }

    [UnityTest]
    public IEnumerator AuthoredPortalPairTravelsWithRReservesReloadAndFRecoversOneEndpoint()
    {
        Reward();foreach(var id in new[]{PlayerSkillId.PlayerTurret,PlayerSkillId.EnergyBarrier,PlayerSkillId.LureBeacon,PlayerSkillId.Portal})Assert.That(_research.TryUnlock(id),Is.True);
        Reward();Assert.That(_research.TryUpgrade(PlayerSkillId.Portal),Is.True);Assert.That(_research.TryUpgrade(PlayerSkillId.Portal),Is.True);
        Assert.That(PlayerSkillResearchTestHub.Assign(_research,1,PlayerSkillId.Portal),Is.True);Assert.That(_controller.TryEquip(0,PlayerSkillId.Portal),Is.True);
        var grid=new GameObject("Portal ground",typeof(Grid));SceneManager.MoveGameObjectToScene(grid,_scene);grid.transform.position=_player.transform.position;
        var mapObject=new GameObject("Ground",typeof(UnityEngine.Tilemaps.Tilemap),typeof(UnityEngine.Tilemaps.TilemapCollider2D));mapObject.transform.SetParent(grid.transform,false);
        var map=mapObject.GetComponent<UnityEngine.Tilemaps.Tilemap>();var tile=ScriptableObject.CreateInstance<UnityEngine.Tilemaps.Tile>();tile.colliderType=UnityEngine.Tilemaps.Tile.ColliderType.None;
        var portal=_player.GetComponent<PlayerPortalSkill>();
        var data=new SerializedObject(portal);data.FindProperty("_placementGround").objectReferenceValue=map;data.ApplyModifiedPropertiesWithoutUndo();
        for(int x=-5;x<25;x++)for(int y=-8;y<9;y++)map.SetTile(new Vector3Int(x,y,0),tile);
        Vector3 start=_player.transform.position;
        foreach(float x in new[]{5f,11f})
        {Assert.That(_controller.TryUseSlot(0),Is.True);Assert.That(portal.TryConfirmPlacement(start+Vector3.right*x),Is.True,portal.PlacementFailure);}
        Assert.That(portal.IsLinked,Is.True);
        var firstBody=portal.GetEndpoint(0).GetComponentInChildren<SpriteRenderer>();
        var secondBody=portal.GetEndpoint(1).GetComponentInChildren<SpriteRenderer>();
        Assert.That(firstBody.sprite.name,Is.EqualTo("PortalGateA"));Assert.That(secondBody.sprite.name,Is.EqualTo("PortalGateB"));
        Assert.That(firstBody.bounds.size.y,Is.GreaterThan(firstBody.bounds.size.x));
        Assert.That(portal.GetEndpoint(0).FootprintAt(start).size.y,Is.LessThan(firstBody.bounds.size.y*.3f));
        Assert.That(firstBody.color,Is.EqualTo(Color.white));Assert.That(secondBody.color,Is.EqualTo(Color.white));
        var rigidbody=_player.GetComponent<Rigidbody2D>();rigidbody.simulated=true;
        void Stand(Vector3 feet)
        {var ground=_player.GetComponent<PlayerDirectionalColliders>().GroundPosition;var p=_player.transform.position+feet-(Vector3)ground;_player.transform.position=p;_player.GetComponent<Rigidbody2D>().position=p;Physics2D.SyncTransforms();}
        var endpoint=portal.GetEndpoint(0);
        var footColliders=endpoint.GetComponentsInChildren<BoxCollider2D>();
        Assert.That(footColliders.Length,Is.EqualTo(2));Assert.That(footColliders.All(c=>c.enabled&&!c.isTrigger),Is.True);
        // 물리 시뮬레이션으로 받침은 막히고 중앙 통로는 통과되는지 확인합니다.
        // EditMode 실행기의 코루틴 재개 횟수와 실제 물리 스텝 수가 다를 수 있어 물리 시계로 이동 시간을 잽니다.
        IEnumerator MoveForTwoUnits(Vector2 direction)
        {
            const float speed = 3;
            double end = Time.fixedTimeAsDouble + 2d / speed;
            double timeout = Time.realtimeSinceStartupAsDouble + 5;
            rigidbody.linearVelocity = direction * speed;
            while (Time.fixedTimeAsDouble < end)
            {
                Assert.That(Time.realtimeSinceStartupAsDouble, Is.LessThan(timeout), "물리 시계가 진행되지 않습니다.");
                yield return null;
            }
            rigidbody.linearVelocity = Vector2.zero;
            Physics2D.SyncTransforms();
        }
        Stand(endpoint.transform.position+Vector3.right*2.2f);
        Assert.That(portal.NearestInteractable,Is.SameAs(endpoint),"The portal's own frame must not hide R/F interaction from the side.");
        yield return MoveForTwoUnits(Vector2.left);
        Assert.That(_player.GetComponent<PlayerDirectionalColliders>().GroundPosition.x,Is.GreaterThan(endpoint.transform.position.x+1.2f),"The right foot must physically stop the player.");
        Stand(endpoint.transform.position+Vector3.down*1.2f);
        yield return MoveForTwoUnits(Vector2.up);
        Assert.That(_player.GetComponent<PlayerDirectionalColliders>().GroundPosition.y,Is.GreaterThan(endpoint.transform.position.y+.2f),"The center doorway must remain open.");
        rigidbody.linearVelocity=Vector2.zero;
        _player.GetComponent<PlayerInputHandler>().enabled=true;_player.GetComponent<PlayerMovement>().enabled=true;
        Stand(portal.GetEndpoint(0).transform.position);
        var keyboardBefore=UnityEngine.InputSystem.Keyboard.current;var keyboard=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
        try
        {
            var input=_player.GetComponent<PlayerInputHandler>();
            void Press(params UnityEngine.InputSystem.Key[] keys)
            {
                keyboard.MakeCurrent();UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState(keys));
                UnityEngine.InputSystem.InputSystem.Update();
                typeof(PlayerInputHandler).GetProperty("WasReloadPressed").SetValue(input,keys.Contains(UnityEngine.InputSystem.Key.R));
                typeof(PlayerInputHandler).GetProperty("WasRecoverPressed").SetValue(input,keys.Contains(UnityEngine.InputSystem.Key.F));
                typeof(PlayerSkillController).GetMethod("Update",Private).Invoke(_controller,null);
            }
            Press(UnityEngine.InputSystem.Key.R,UnityEngine.InputSystem.Key.F);Assert.That(_controller.PortalConsumesR,Is.True);
            Assert.That(portal.ShieldHealth,Is.EqualTo(26));Assert.That(portal.ShieldRemaining,Is.EqualTo(2.6f).Within(.001));
            Assert.That(portal.IsLinked,Is.True,"One frame cannot travel and recover the destination.");
            Assert.That(Vector2.Distance(_player.GetComponent<PlayerDirectionalColliders>().GroundPosition,portal.GetEndpoint(1).transform.position),Is.LessThan(.01));
            typeof(PlayerWeaponAmmo).GetMethod("Update",Private).Invoke(_player.GetComponent<PlayerWeaponAmmo>(),null);
            Assert.That(_player.GetComponent<PlayerWeaponAmmo>().IsReloading,Is.False);
            _clock.Now+=1;
            Press(UnityEngine.InputSystem.Key.R,UnityEngine.InputSystem.Key.LeftShift);
            Assert.That(portal.IsLinked,Is.True,"Shift+R must remain travel, never recovery.");
            Assert.That(Vector2.Distance(_player.GetComponent<PlayerDirectionalColliders>().GroundPosition,portal.GetEndpoint(0).transform.position),Is.LessThan(.01));
            Stand(portal.GetEndpoint(1).transform.position);
            Assert.That(_controller.RecoverablePortal,Is.SameAs(portal.GetEndpoint(1)));
            Press(UnityEngine.InputSystem.Key.F);Assert.That(_controller.PortalConsumesR,Is.False);
            Assert.That(portal.IsLinked,Is.False);Assert.That(portal.GetEndpoint(0),Is.Not.Null);Assert.That(portal.GetEndpoint(1),Is.Null);
        }
        finally{UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);if(keyboardBefore!=null)keyboardBefore.MakeCurrent();Object.Destroy(tile);}
        yield break;
    }
    [UnityTest]
    public IEnumerator RecoveryPromptAndFChooseOnlyTheNearestOwnedPortalOrTurret()
    {
        Reward();
        foreach(var id in new[]{PlayerSkillId.PlayerTurret,PlayerSkillId.EnergyBarrier,PlayerSkillId.LureBeacon,PlayerSkillId.Portal})Assert.That(_research.TryUnlock(id),Is.True);
        PlayerSkillResearchTestHub.Assign(_research,1,PlayerSkillId.Portal);PlayerSkillResearchTestHub.Assign(_research,2,PlayerSkillId.PlayerTurret);
        Assert.That(_controller.TryEquip(0,PlayerSkillId.Portal),Is.True);Assert.That(_controller.TryEquip(1,PlayerSkillId.PlayerTurret),Is.True);
        var grid=new GameObject("Recovery ground",typeof(Grid));SceneManager.MoveGameObjectToScene(grid,_scene);grid.transform.position=_player.transform.position;
        var mapObject=new GameObject("Ground",typeof(UnityEngine.Tilemaps.Tilemap),typeof(UnityEngine.Tilemaps.TilemapCollider2D));mapObject.transform.SetParent(grid.transform,false);
        var map=mapObject.GetComponent<UnityEngine.Tilemaps.Tilemap>();var tile=ScriptableObject.CreateInstance<UnityEngine.Tilemaps.Tile>();tile.colliderType=UnityEngine.Tilemaps.Tile.ColliderType.None;
        var portal=_player.GetComponent<PlayerPortalSkill>();var turret=_player.GetComponent<PlayerTurretSkill>();
        foreach(var component in new Component[]{portal,turret}){var data=new SerializedObject(component);data.FindProperty("_placementGround").objectReferenceValue=map;data.ApplyModifiedPropertiesWithoutUndo();}
        for(int x=-5;x<25;x++)for(int y=-8;y<12;y++)map.SetTile(new Vector3Int(x,y,0),tile);
        Vector3 start=_player.transform.position;
        Assert.That(_controller.TryUseSlot(0),Is.True);Assert.That(portal.TryConfirmPlacement(start+new Vector3(6,0)),Is.True,portal.PlacementFailure);
        Assert.That(_controller.TryUseSlot(1),Is.True);Assert.That(turret.TrySelectSlot(0),Is.True);
        Assert.That(turret.TryConfirmPlacement(start+new Vector3(4,4)),Is.True,turret.PlacementFeedback.ToString());
        void Stand(Vector3 feet)
        {var ground=_player.GetComponent<PlayerDirectionalColliders>().GroundPosition;var p=_player.transform.position+feet-(Vector3)ground;_player.transform.position=p;_player.GetComponent<Rigidbody2D>().position=p;Physics2D.SyncTransforms();}
        Vector3? nearPortal=null,nearTurret=null;
        for(float x=2;x<=8;x+=.5f)for(float y=0;y<=6;y+=.5f)
        {
            var feet=start+new Vector3(x,y);Stand(feet);
            if(portal.NearestInteractable==null||turret.RecoverableTurret==null)continue;
            if(_controller.RecoverablePortal!=null)nearPortal=feet;
            if(_controller.RecoverableTurret!=null)nearTurret=feet;
        }
        Assert.That(nearPortal.HasValue,Is.True,"Overlapping ranges must allow the closer portal.");
        Assert.That(nearTurret.HasValue,Is.True,"Overlapping ranges must allow the closer turret.");
        Stand(nearTurret.Value);Assert.That(_controller.RecoverablePortal,Is.Null);
        var input=_player.GetComponent<PlayerInputHandler>();typeof(PlayerInputHandler).GetProperty("WasRecoverPressed").SetValue(input,true);
        typeof(PlayerSkillController).GetMethod("Update",Private).Invoke(_controller,null);
        Assert.That(turret.CurrentTurretCount,Is.EqualTo(3));Assert.That(portal.GetEndpoint(0),Is.Not.Null,"F must not also recover the portal.");
        Stand(nearPortal.Value);Assert.That(_controller.RecoverableTurret,Is.Null);Assert.That(_controller.RecoverablePortal,Is.Not.Null);
        typeof(PlayerSkillController).GetMethod("Update",Private).Invoke(_controller,null);
        Assert.That(portal.GetEndpoint(0),Is.Null);Assert.That(turret.CurrentTurretCount,Is.EqualTo(3));
        Object.Destroy(tile);yield break;
    }
    private sealed class Clock : IMatchTime
    {
        public double Now;public bool Paused;
        private readonly Guid _epoch=Guid.NewGuid();public bool IsAvailable=>true;public double ElapsedSeconds=>Now;
        public MatchTimeSnapshot Snapshot=>new(new MatchId("skill-tree-test"),_epoch,0,Now,Now,Paused?0:1,Paused,true);
    }
}
