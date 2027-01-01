using System;
using System.Collections;
using System.IO;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Infrastructure;
using TeamHJD.Game.Presentation;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

public sealed class PlayerProgressionInstallationRuntimeTests
{
    private Scene _scene;
    private GameObject _player;
    private PlayerExperience _experience;
    private PlayerSkillResearch _research;
    private PlayerArmory _armory;
    private PlayerInstallationHealthHud _hud;
    private Camera _camera;
    private InputLockService _locks;
    private MatchConfig _config;
    private CheckpointCaptureContext _context;
    private BinaryCheckpointPayloadCodec _codec;

    [UnitySetUp]
    public IEnumerator SetUp()
    {
        yield return new EnterPlayMode();
        _scene = SceneManager.CreateScene("Progression installation regression");
        _player = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab"),new Vector3(60000,60000),Quaternion.identity);
        SceneManager.MoveGameObjectToScene(_player,_scene);
        _player.GetComponent<PlayerInputHandler>().enabled = false;
        _player.GetComponent<PlayerMovement>().enabled = false;
        _player.GetComponent<Rigidbody2D>().simulated = false;
        _experience = _player.GetComponent<PlayerExperience>(); _research = _player.GetComponent<PlayerSkillResearch>();
        _armory = _player.GetComponent<PlayerArmory>(); _hud = _player.GetComponent<PlayerInstallationHealthHud>();
        _locks = new InputLockService(); _hud.BindInputBlocker(_locks);
        var cameraObject = new GameObject("Installation test camera",typeof(Camera)); SceneManager.MoveGameObjectToScene(cameraObject,_scene);
        _camera = cameraObject.GetComponent<Camera>(); _camera.orthographic = true; _camera.orthographicSize = 8;
        _camera.transform.position = _player.transform.position + Vector3.back*10;
        var id = new PlayerId("installation-player");
        (_player.GetComponent<PlayerActorIdentity>()??_player.AddComponent<PlayerActorIdentity>()).Bind(id,0);
        _config = new MatchConfig(new MatchId("installation-regression"),MatchMode.Story,new StageId("stage"),new DefinitionId("normal"),"test",1,new[]{new PlayerLoadoutSnapshot(id,null)});
        _context = new CheckpointCaptureContext(_config,0,Guid.NewGuid()); _codec = new BinaryCheckpointPayloadCodec();
        yield return null;
    }
    [UnityTearDown]
    public IEnumerator TearDown()
    {
        foreach(var root in _scene.GetRootGameObjects()) Object.Destroy(root);
        yield return null; yield return SceneManager.UnloadSceneAsync(_scene); yield return new ExitPlayMode();
    }
    private CheckpointRestoreContext RestoreContext(CheckpointSection section) => new(_context,
        new CheckpointData(Guid.NewGuid(),DateTimeOffset.UtcNow,_config.MatchId,_config.StageId,_config.DifficultyProfileId,_config.Mode,1,"test",0,1,new[]{section}),CheckpointRestorePolicy.Default);
    private ICheckpointRestoreStep ExperienceStep(long total)
    {
        var writer = (ICheckpointParticipant)_experience; var data = new SerializedObject(_experience);
        var section = _codec.Write(writer.Key,1,CheckpointSectionKind.Progression,w=>
        {
            _codec.WriteText(w,"installation-player");
            w.Write(data.FindProperty("_firstLevelExperience").intValue);w.Write(data.FindProperty("_experienceIncreasePerLevel").intValue);w.Write(data.FindProperty("_maximumLevel").intValue);w.Write(total);
        });
        return writer.PrepareRestore(RestoreContext(section),section,_codec);
    }
    private ICheckpointRestoreStep LegacySkillStep(int tokens)
    {
        var writer = (ICheckpointParticipant)_player.GetComponent<PlayerSkillController>();
        var section = _codec.Write(writer.Key,3,CheckpointSectionKind.World,w=>
        {
            _codec.WriteText(w,"installation-player");w.Write((int)PlayerSkillId.None);w.Write((int)PlayerSkillId.None);w.Write(true);
            w.Write(tokens);w.Write(1);w.Write(1<<(int)PlayerSkillId.Bomb);
            w.Write((int)PlayerSkillId.Bomb);for(int i=0;i<3;i++)w.Write((int)PlayerSkillId.None);
            for(int i=0;i<7;i++)w.Write(0);
        });
        return writer.PrepareRestore(RestoreContext(section),section,_codec);
    }

    [UnityTest]
    public IEnumerator ExperienceMigratesFractionAndRoundTripsHighestStageWithoutGrantingRewards()
    {
        using (var old = ExperienceStep(350)) old.Apply();
        Assert.That(_experience.Level, Is.EqualTo(4));
        Assert.That(_experience.Progress, Is.EqualTo(.5f));
        PlayerSkillResearchTestHub.Reach(_research, 3, 4);
        var writer = (ICheckpointParticipant)_experience;
        var saved = writer.Capture(_context, _codec);
        using (var old = ExperienceStep(0)) old.Apply();
        Assert.That(_experience.HighestStage, Is.EqualTo(1));
        using (var step = writer.PrepareRestore(RestoreContext(saved), saved, _codec))
        {
            step.Apply();
            Assert.That(_experience.HighestStage, Is.EqualTo(3));
            Assert.That(_experience.Level, Is.EqualTo(4));
            Assert.That(_experience.Progress, Is.EqualTo(.5f));
            step.Rollback();
        }
        yield return null;
        Assert.That(_experience.HighestStage, Is.EqualTo(1));
        Assert.That(_experience.Level, Is.EqualTo(1));
        Assert.That(_research.Tokens, Is.Zero);
    }

    [UnityTest]
    public IEnumerator PreviousCampaignKeepsLevelFractionAndStageAfterRebalancing()
    {
        var writer = (ICheckpointParticipant)_experience;
        var saved = _codec.Write(writer.Key, 2, CheckpointSectionKind.Progression, w =>
        {
            _codec.WriteText(w, "installation-player");
            w.Write(_experience.MaximumLevel);
            w.Write(327500L); // 이전 표에서 11레벨의 절반입니다.
            w.Write(2);
        });
        using (var step = writer.PrepareRestore(RestoreContext(saved), saved, _codec)) step.Apply();
        Assert.That(_experience.Level, Is.EqualTo(11));
        Assert.That(_experience.Progress, Is.EqualTo(.5f));
        Assert.That(_experience.HighestStage, Is.EqualTo(2));
        var current = writer.Capture(_context, _codec);
        Assert.That(current.Version, Is.EqualTo(3));
        using (var step = writer.PrepareRestore(RestoreContext(current), current, _codec)) step.Apply();
        yield return null;
        Assert.That(_experience.Level, Is.EqualTo(11));
        Assert.That(_experience.Progress, Is.EqualTo(.5f));
        Assert.That(_research.Tokens, Is.Zero);
    }

    [UnityTest]
    public IEnumerator VersionOneBaseStatsImportOnlyTheFirstSuccessfulWorldResearch()
    {
        using (var xp = ExperienceStep(1900)) xp.Apply();
        var stats = _player.GetComponent<PlayerBaseStats>();
        var growth = (ICheckpointParticipant)stats;
        var settings = (PlayerBaseStatsSettings)typeof(PlayerBaseStats)
            .GetField("_settings", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(stats);
        var legacy = _codec.Write(growth.Key, 1, growth.Kind, w =>
        {
            _codec.WriteText(w, "installation-player");
            w.Write(_experience.MaximumLevel);
            w.Write(settings.AttackPerPoint); w.Write(settings.MovementPerPoint);
            w.Write(settings.CriticalChancePerPoint); w.Write(settings.CriticalChanceCap);
            w.Write(settings.CriticalDamageMultiplier); w.Write(settings.PointsPerLevelReward);
            w.Write(0); w.Write(0); w.Write(0);
            w.Write(2); w.Write(2); w.Write(10);
        });
        using (var step = growth.PrepareRestore(RestoreContext(legacy), legacy, _codec)) step.Apply();
        yield return null;
        Assert.That(stats.IsRewardClaimed(2), Is.True);
        Assert.That(stats.IsRewardClaimed(10), Is.True);
        Assert.That(stats.IsRewardClaimed(3), Is.False);
        Assert.That(_research.Tokens, Is.EqualTo(2));

        // 월드 복원 전 XP 등의 이유로 개인 저장을 다시 기록해도 이전 기회가 남아야 합니다.
        var interim = growth.Capture(_context, _codec);
        using (var step = growth.PrepareRestore(RestoreContext(interim), interim, _codec)) step.Apply();
        var world = (ICheckpointParticipant)_player.GetComponent<PlayerSkillController>();
        var empty = world.Capture(_context, _codec);
        PlayerSkillResearchTestHub.Reach(_research, 2, 12);
        Assert.That(_research.TryUnlock(PlayerSkillId.DualWield), Is.True);
        Assert.That(_research.TryUpgradePassive(PlayerPassiveSkill.DefaultGunTrait), Is.True);
        Assert.That(PlayerSkillResearchTestHub.Assign(_research, 1, PlayerSkillId.DualWield), Is.True);
        var upgraded = world.Capture(_context, _codec);
        using (var step = world.PrepareRestore(RestoreContext(empty), empty, _codec)) step.Apply();

        int saves = 0;
        stats.GrowthChanged += _ => saves++;
        using (var step = world.PrepareRestore(RestoreContext(upgraded), upgraded, _codec))
        {
            step.Apply();
            step.Rollback();
        }
        Assert.That(saves, Is.Zero);
        Assert.That(_research.IsUnlocked(PlayerSkillId.DualWield), Is.False);
        using (var step = world.PrepareRestore(RestoreContext(upgraded), upgraded, _codec)) step.Apply();
        Assert.That(saves, Is.EqualTo(1));
        var migrated = growth.Capture(_context, _codec);
        using (var step = growth.PrepareRestore(RestoreContext(migrated), migrated, _codec)) step.Apply();
        using (var step = world.PrepareRestore(RestoreContext(empty), empty, _codec)) step.Apply();
        yield return null;
        Assert.That(_research.PassiveRank(PlayerPassiveSkill.DefaultGunTrait), Is.EqualTo(1));
        Assert.That(_research.Candidate(1), Is.EqualTo(PlayerSkillId.DualWield));
        Assert.That(_research.Tokens, Is.Zero);
        Assert.That(saves, Is.EqualTo(1));
    }

    [UnityTest]
    public IEnumerator PersonalResearchSurvivesAnOlderWorldAndRefundsOnlyOnce()
    {
        var stats = _player.GetComponent<PlayerBaseStats>();
        var growth = (ICheckpointParticipant)stats;
        var world = (ICheckpointParticipant)_player.GetComponent<PlayerSkillController>();
        using (var step = ExperienceStep(1900)) step.Apply();
        yield return null;
        Assert.That(stats.TryClaimAllRewards(), Is.True);
        int available = _research.Tokens;
        var oldWorld = world.Capture(_context, _codec);
        int saves = 0;
        int notifications = 0;
        stats.Changed += () => notifications++;
        stats.GrowthChanged += urgency =>
        {
            Assert.That(urgency, Is.EqualTo(GrowthSaveUrgency.Immediate));
            saves++;
        };
        Assert.That(stats.TryInvest(PlayerBaseStat.Attack), Is.True);
        Assert.That(_research.TryUpgrade(PlayerSkillId.Bomb), Is.True);
        Assert.That(notifications, Is.EqualTo(1));
        var saved = growth.Capture(_context, _codec);
        Assert.That(stats.TryRefund(PlayerBaseStat.Attack), Is.True);
        Assert.That(notifications, Is.EqualTo(2));
        Assert.That(saves, Is.EqualTo(3));
        using (var restore = growth.PrepareRestore(RestoreContext(saved), saved, _codec))
        {
            restore.Apply();
            Assert.That(stats.Invested(PlayerBaseStat.Attack), Is.EqualTo(1));
            restore.Rollback();
            Assert.That(stats.Invested(PlayerBaseStat.Attack), Is.Zero);
        }
        using (var step = growth.PrepareRestore(RestoreContext(saved), saved, _codec)) step.Apply();
        using (var step = world.PrepareRestore(RestoreContext(oldWorld), oldWorld, _codec)) step.Apply();
        yield return null;
        Assert.That(stats.Invested(PlayerBaseStat.Attack), Is.EqualTo(1));
        Assert.That(_research.Level(PlayerSkillId.Bomb), Is.EqualTo(2));
        Assert.That(_research.Tokens, Is.EqualTo(available - 2));
        Assert.That(saves, Is.EqualTo(3));
        notifications = 0;
        Assert.That(stats.TryResetInvestments(), Is.True);
        Assert.That(stats.TryResetInvestments(), Is.False);
        Assert.That(notifications, Is.EqualTo(1));
        Assert.That(saves, Is.EqualTo(4));
        Assert.That(_research.Tokens, Is.EqualTo(available - 1));
    }

    [UnityTest]
    public IEnumerator VersionNineKeepsLegacyRangeAndAlreadyPaidLevels()
    {
        using (var step = ExperienceStep(1900)) step.Apply();
        yield return null;
        var stats = _player.GetComponent<PlayerBaseStats>();
        Assert.That(stats.TryClaimAllRewards(), Is.True);
        var world = (ICheckpointParticipant)_player.GetComponent<PlayerSkillController>();
        var section = _codec.Write(world.Key, 9, CheckpointSectionKind.World, w =>
        {
            _codec.WriteText(w, "installation-player");
            w.Write(0); w.Write(0); w.Write(true);
            w.Write(7); w.Write(20); w.Write(1 << (int)PlayerSkillId.Bomb);
            w.Write((int)PlayerSkillId.Bomb);
            for (int i = 0; i < 3; i++) w.Write(0);
            for (int i = 0; i <= (int)PlayerSkillId.CryoBurst; i++) w.Write(0);
            w.Write(0);
            // 5레벨까지 5개, 이후 10·15레벨의 보상도 이미 지급된 저장입니다.
            w.Write(5); w.Write(5); w.Write(2); w.Write(10); w.Write(15);
            w.Write(0f); w.Write(0f); w.Write(0f);
        });
        using (var step = world.PrepareRestore(RestoreContext(section), section, _codec)) step.Apply();
        yield return null;
        Assert.That(_research.Tokens, Is.EqualTo(7 + 15 - 2));
        _research.enabled = false;
        _research.enabled = true;
        Assert.That(_research.Tokens, Is.EqualTo(20));
    }

    [UnityTest]
    public IEnumerator RestoredAndMissedLevelsPayClaimedMilestonesWithoutRefundingSpentTokens()
    {
        Assert.That(_research.Tokens,Is.Zero);Assert.That(_armory.State.Tokens,Is.Zero);
        int levelUps=0;_experience.LevelChanged+=(_,_)=>levelUps++;
        using(var step=ExperienceStep(1900))step.Apply();
        yield return null;
        Assert.That(_experience.Level,Is.EqualTo(20));Assert.That(levelUps,Is.Zero);
        Assert.That(_research.Tokens,Is.Zero);Assert.That(_armory.State.Tokens,Is.Zero);
        Assert.That(_player.GetComponent<PlayerBaseStats>().TryClaimAllRewards(),Is.True);
        Assert.That(_research.Tokens,Is.EqualTo(19));Assert.That(_armory.State.Tokens,Is.EqualTo(3));
        Assert.That(_research.TryUnlock(PlayerSkillId.PlayerTurret),Is.True);Assert.That(_research.TryUpgrade(PlayerSkillId.Bomb),Is.True);
        Assert.That(_armory.State.Upgrade(WeaponType.DefaultGun),Is.True);
        using(var step=ExperienceStep(1900))step.Apply();
        yield return null;
        Assert.That(_research.Tokens,Is.EqualTo(17));Assert.That(_armory.State.Tokens,Is.EqualTo(2));
        _research.enabled=false;_armory.enabled=false;
        Assert.That(_experience.AddExperience((int)_experience.RemainingToLevel(30)),Is.True);
        Assert.That(_player.GetComponent<PlayerBaseStats>().TryClaimAllRewards(),Is.True);
        _research.enabled=true;_armory.enabled=true;
        Assert.That(_research.Tokens,Is.EqualTo(27));Assert.That(_armory.State.Tokens,Is.EqualTo(4));
        _research.enabled=false;_armory.enabled=false;_research.enabled=true;_armory.enabled=true;
        Assert.That(_research.Tokens,Is.EqualTo(27));Assert.That(_armory.State.Tokens,Is.EqualTo(4));
    }
    [UnityTest]
    public IEnumerator FailedExperienceRestoreDoesNotPayTheIntermediateLevel()
    {
        using(var step=ExperienceStep(800)){step.Apply();step.Rollback();}
        yield return null;
        Assert.That(_experience.Level,Is.EqualTo(1));Assert.That(_research.Tokens,Is.Zero);Assert.That(_armory.State.Tokens,Is.Zero);
    }
    [UnityTest]
    public IEnumerator LegacySkillSaveAddsInitialTokenOnceAndRejectsInvalidOldAccounting()
    {
        using(var step=LegacySkillStep(0))
        {
            step.Apply();Assert.That(_research.Tokens,Is.EqualTo(1));
            step.Apply();Assert.That(_research.Tokens,Is.EqualTo(1));step.Rollback();
        }
        yield return null;
        Assert.That(_research.Tokens,Is.Zero);Assert.Throws<InvalidDataException>(()=>LegacySkillStep(1));
        var writer=(ICheckpointParticipant)_player.GetComponent<PlayerSkillController>();Assert.That(writer.Capture(_context,_codec).Version,Is.EqualTo(writer.Version));
    }

    [UnityTest]
    public IEnumerator BombCheckpointRestoresFiveSecondRechargeAtThirtySeconds()
    {
        var legacyActor = new GameObject("Legacy bomb checkpoint writer");
        SceneManager.MoveGameObjectToScene(legacyActor, _scene);
        legacyActor.SetActive(false);
        legacyActor.AddComponent<PlayerActorIdentity>().Bind(new PlayerId("installation-player"), 0);
        var legacyBomb = legacyActor.AddComponent<PlayerBomb>();
        using (var settings = new SerializedObject(legacyBomb))
        {
            settings.FindProperty("bombRechargeTime").floatValue = 5f;
            settings.ApplyModifiedPropertiesWithoutUndo();
        }

        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
        var chargeProperty = typeof(PlayerBomb).GetProperty("Charges", Private);
        var legacyCharges = (PlayerSkillCharges)chargeProperty.GetValue(legacyBomb);
        Assert.That(legacyCharges.CaptureState().RechargeSeconds, Is.EqualTo(5f));
        var legacyWriter = (ICheckpointParticipant)legacyBomb;
        var full = legacyWriter.Capture(_context, _codec);
        Assert.That(legacyCharges.TryConsume() && legacyCharges.TryConsume(), Is.True);
        legacyCharges.Tick(3f);
        typeof(PlayerBomb).GetField("_remainingCooldown", Private).SetValue(legacyBomb, .4f);
        var legacy = legacyWriter.Capture(_context, _codec);
        Assert.That(legacy.Version, Is.EqualTo(1));

        var bomb = _player.GetComponent<PlayerBomb>();
        var charges = (PlayerSkillCharges)chargeProperty.GetValue(bomb);
        var writer = (ICheckpointParticipant)bomb;
        Assert.That(charges.CaptureState().RechargeSeconds, Is.EqualTo(30f));
        Assert.That(charges.TryConsume(), Is.True);
        charges.Tick(9f);
        var before = writer.Capture(_context, _codec);
        CheckpointSection migrated;
        using (var step = writer.PrepareRestore(RestoreContext(legacy), legacy, _codec))
        {
            Assert.That(writer.Capture(_context, _codec).CopyPayload(), Is.EqualTo(before.CopyPayload()));
            step.Apply();
            Assert.That(bomb.CurrentBombCount, Is.EqualTo(bomb.MaxBombCount - 2));
            Assert.That(charges.Remaining, Is.EqualTo(12f).Within(.001f));
            Assert.That(bomb.RemainingCooldown, Is.EqualTo(.4f));
            migrated = writer.Capture(_context, _codec);
            charges.Tick(charges.Remaining);
            Assert.That(bomb.CurrentBombCount, Is.EqualTo(bomb.MaxBombCount - 1));
            Assert.That(charges.Remaining, Is.EqualTo(30f).Within(.001f));
            step.Rollback();
            Assert.That(writer.Capture(_context, _codec).CopyPayload(), Is.EqualTo(before.CopyPayload()));
        }

        using (var step = writer.PrepareRestore(RestoreContext(full), full, _codec)) step.Apply();
        Assert.That(bomb.CurrentBombCount, Is.EqualTo(bomb.MaxBombCount));
        Assert.That(charges.Remaining, Is.Zero);
        using (var step = writer.PrepareRestore(RestoreContext(migrated), migrated, _codec)) step.Apply();
        Assert.That(charges.Remaining, Is.EqualTo(12f).Within(.001f));
        yield break;
    }

    [UnityTest]
    public IEnumerator TimedInstallationsStartAtTwentySecondsAndUpgradeToTwentySix()
    {
        var barrier=_player.GetComponent<PlayerBarrierSkill>();var beacon=_player.GetComponent<PlayerBeaconSkill>();
        Assert.That(barrier.EffectDuration,Is.EqualTo(20));Assert.That(beacon.EffectDuration,Is.EqualTo(20));
        foreach(var skill in new MonoBehaviour[]{barrier,beacon})
        {var data=new SerializedObject(skill);data.FindProperty("_duration").floatValue=8;data.ApplyModifiedPropertiesWithoutUndo();}
        Assert.That(barrier.EffectDuration,Is.EqualTo(20));Assert.That(beacon.EffectDuration,Is.EqualTo(20));
        PlayerSkillResearchTestHub.GrantCombatTokens(_research,9);
        foreach(var id in new[]{PlayerSkillId.PlayerTurret,PlayerSkillId.EnergyBarrier,PlayerSkillId.LureBeacon})Assert.That(_research.TryUnlock(id),Is.True);
        foreach(var id in new[]{PlayerSkillId.EnergyBarrier,PlayerSkillId.LureBeacon})
        {Assert.That(_research.TryUpgrade(id),Is.True);Assert.That(_research.TryUpgrade(id),Is.True);}
        Assert.That(barrier.EffectDuration,Is.EqualTo(26).Within(.001));Assert.That(beacon.EffectDuration,Is.EqualTo(26).Within(.001));
        yield break;
    }
    private GameObject Spawn(string name,Vector3 offset)
    {
        var instance=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/"+name+".prefab"),_player.transform.position+offset,Quaternion.identity);
        SceneManager.MoveGameObjectToScene(instance,_scene);return instance;
    }
    [UnityTest]
    public IEnumerator BeaconHoverShowsActualHealthAndHidesForMenusPointerExitOrDestruction()
    {
        var beacon=Spawn("LureBeacon",Vector3.right*3);var device=beacon.GetComponent<PlayerFieldDevice>();
        device.Initialize(PlayerFieldDeviceKind.Beacon,beacon.transform.position,beacon.transform.position,.3f,80,20,12,_player.transform);
        device.TakeDamage(20);var point=(Vector2)beacon.GetComponentInChildren<SpriteRenderer>().bounds.center;
        _hud.Refresh(_camera,point,false);Assert.That(_hud.View.IsVisible,Is.True);Assert.That(_hud.View.HealthText,Is.EqualTo("60 / 80"));Assert.That(_hud.View.HealthRatio,Is.EqualTo(.75f).Within(.001));
        _hud.Refresh(_camera,point,true);Assert.That(_hud.View.IsVisible,Is.False);
        _hud.Refresh(_camera,point+Vector2.up*10,false);Assert.That(_hud.View.IsVisible,Is.False);
        using(_locks.Acquire("Test menu")){_hud.Refresh(_camera,point,false);Assert.That(_hud.View.IsVisible,Is.False);}
        _hud.Refresh(_camera,point,false);Assert.That(_hud.View.IsVisible,Is.True);
        device.TakeDamage(100);_hud.Refresh(_camera,point,false);Assert.That(_hud.View.IsVisible,Is.False);
        yield break;
    }
    [UnityTest]
    public IEnumerator RepairDisplaysTheSharedCardAtHoverSizeAboveTheTurretUntilItExpires()
    {
        var turret = Spawn("PlayerTurret", Vector3.left * 3);
        var health = turret.GetComponent<PlayerTurretHealth>(); health.TakeDamage(50);
        float maxHealth = health.MaxHealth;
        var point = (Vector2)turret.GetComponent<SpriteRenderer>().bounds.center;
        _hud.Refresh(_camera, point, false);
        var view = _hud.View;
        var fill = (Image)typeof(PlayerInstallationHealthView).GetField("_fill", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(view);
        var numbers = (TMPro.TMP_Text)typeof(PlayerInstallationHealthView).GetField("_health", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(view);
        var panel = (RectTransform)typeof(PlayerInstallationHealthView).GetField("_panel", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(view);
        var track = fill.transform.parent.GetComponent<Image>();
        var meter = fill.GetComponentInChildren<MissionMeter>(true);
        Assert.That(view.IsVisible, Is.True);
        Assert.That(meter, Is.Not.Null);
        Color hoverColor = meter.color;
        Vector2 hoverSize = track.rectTransform.sizeDelta;
        Vector2 hoverPosition = panel.anchoredPosition;
        Vector3 hoverScale = panel.localScale;
        Vector2 offTarget = new(-1000, -1000);
        _hud.ShowRepairTarget(turret.transform);
        _hud.Refresh(_camera, offTarget, false);
        Assert.That(view.IsVisible, Is.True);
        Assert.That(view.HealthRatio, Is.EqualTo((maxHealth - 50f) / maxHealth).Within(.001f));
        Assert.That(view.HealthText, Is.EqualTo($"{maxHealth - 50f:0} / {maxHealth:0}"));
        Assert.That(fill.GetComponentInChildren<MissionMeter>(), Is.SameAs(meter));
        Assert.That(meter.color, Is.EqualTo(hoverColor));
        Assert.That(track.rectTransform.sizeDelta, Is.EqualTo(hoverSize));
        Assert.That(numbers.isActiveAndEnabled && meter.isActiveAndEnabled, Is.True);
        Assert.That(panel.localScale, Is.EqualTo(hoverScale));
        Canvas.ForceUpdateCanvases();
        Vector2 panelBottom = RectTransformUtility.WorldToScreenPoint(null,
            panel.TransformPoint(new Vector3(panel.rect.center.x, panel.rect.yMin)));
        Bounds turretBounds = turret.GetComponent<SpriteRenderer>().bounds;
        Vector2 turretTop = _camera.WorldToScreenPoint(new Vector3(
            turretBounds.center.x, turretBounds.max.y, turretBounds.center.z));
        Assert.That(panelBottom.x, Is.EqualTo(turretTop.x).Within(1f));
        Assert.That(panelBottom.y, Is.GreaterThan(turretTop.y));
        Vector2 repairPosition = panel.anchoredPosition;
        var head = turret.transform.Find("Head");
        if (head != null) head.localRotation = Quaternion.Euler(0, 0, 135);
        _hud.Refresh(_camera, offTarget, false);
        Assert.That(panel.anchoredPosition, Is.EqualTo(repairPosition), "Rotating the barrel must not shift the repair card.");
        health.Repair(25, 1);
        _hud.Refresh(_camera, offTarget, false);
        Assert.That(view.HealthRatio, Is.EqualTo((maxHealth - 25f) / maxHealth).Within(.001f));
        Assert.That(view.HealthText, Is.EqualTo($"{maxHealth - 25f:0} / {maxHealth:0}"));
        typeof(PlayerInstallationHealthHud).GetField("_repairVisibleUntil", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(_hud, 0d);
        _hud.Refresh(_camera, offTarget, false);
        Assert.That(view.IsVisible, Is.False);
        _hud.Refresh(_camera, point, false);
        Assert.That(view.IsVisible, Is.True);
        Assert.That(view.HealthText, Is.EqualTo($"{maxHealth - 25f:0} / {maxHealth:0}"));
        Assert.That(panel.localScale, Is.EqualTo(hoverScale));
        Assert.That(panel.anchoredPosition, Is.EqualTo(hoverPosition));
        _hud.ShowRepairTarget(turret.transform);
        using (_locks.Acquire("Test repair menu"))
        { _hud.Refresh(_camera, point, false); Assert.That(view.IsVisible, Is.False); }
        yield break;
    }

    [UnityTest]
    public IEnumerator TurretHoverRefreshesAfterRepairAndLocalHudCleansUpOnDisable()
    {
        var turret=Spawn("PlayerTurret",Vector3.left*3);var health=turret.GetComponent<PlayerTurretHealth>();health.TakeDamage(50);
        var point=(Vector2)turret.GetComponentInChildren<SpriteRenderer>().bounds.center;
        float maxHealth = health.MaxHealth;
        _hud.Refresh(_camera,point,false);Assert.That(_hud.View.HealthText,Is.EqualTo($"{maxHealth - 50f:0} / {maxHealth:0}"));
        health.Repair(50,1);_hud.Refresh(_camera,point,false);Assert.That(_hud.View.HealthText,Is.EqualTo($"{maxHealth:0} / {maxHealth:0}"));
        _hud.enabled=false;Assert.That(_hud.View,Is.Null);_hud.enabled=true;Assert.That(_hud.View,Is.Not.Null);
        yield break;
    }
    [UnityTest]
    public IEnumerator BothBarrierEmittersAndMembraneShowTheSameSharedHealth()
    {
        var barrier=Spawn("EnergyBarrier",Vector3.up*3);var device=barrier.GetComponent<PlayerFieldDevice>();
        Vector3 start=barrier.transform.position,end=start+Vector3.right*6;
        device.Initialize(PlayerFieldDeviceKind.Barrier,start,end,.3f,300,20,0,_player.transform);device.TakeDamage(75);
        foreach(var point in new[]{start,end,(start+end)*.5f})
        {_hud.Refresh(_camera,point,false);Assert.That(_hud.View.IsVisible,Is.True);Assert.That(_hud.View.HealthText,Is.EqualTo("225 / 300"));}
        var other=SceneManager.CreateScene("Other installation scene");SceneManager.MoveGameObjectToScene(barrier,other);
        _hud.Refresh(_camera,start,false);Assert.That(_hud.View.IsVisible,Is.False);
        Object.Destroy(barrier);yield return null;yield return SceneManager.UnloadSceneAsync(other);
    }

}
