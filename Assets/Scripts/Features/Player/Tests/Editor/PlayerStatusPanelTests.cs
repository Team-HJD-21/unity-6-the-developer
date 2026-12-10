using System.Collections;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Presentation;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed class PlayerStatusPanelTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private GameObject _hud, _player, _replacement;
    private PlayerStatusPanel _panel;
    private StagePlayerVitalsView _vitals;
    private Keyboard _keyboard, _previousKeyboard;

    [UnitySetUp]
    public IEnumerator SetUp()
    {
        UnityEditor.SceneManagement.EditorSceneManager.NewScene(
            UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
        yield return new EnterPlayMode();
        _previousKeyboard = Keyboard.current;
        _keyboard = InputSystem.AddDevice<Keyboard>();
        _player = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab"));
        _hud = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/InitialStagePlayerHUD.prefab"));
        _hud.GetComponent<InitialStagePlayerHUD>().enabled = false;
        _vitals = _hud.GetComponent<StagePlayerVitalsView>();
        _vitals.BindPlayer(_player.GetComponent<PlayerInfo>());
        _panel = _hud.GetComponent<PlayerStatusPanel>();
        yield return null;
    }

    [UnityTearDown]
    public IEnumerator TearDown()
    {
        if (_hud != null) Object.DestroyImmediate(_hud);
        if (_player != null) Object.DestroyImmediate(_player);
        if (_replacement != null) Object.DestroyImmediate(_replacement);
        if (_keyboard != null) InputSystem.RemoveDevice(_keyboard);
        if (_previousKeyboard != null && _previousKeyboard.added) _previousKeyboard.MakeCurrent();
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator StartingHubBindsItsOwnStatusWindowAndIWorksBeforeFirstFieldEntry()
    {
        _hud.SetActive(false);
        using(var locks=new TeamHJD.Game.Application.InputLockService())
        {
            var controls=_player.GetComponent<PlayerControlState>();controls.BindHub(locks);
            var binding=_player.GetComponent<PlayerHubStatusBinding>();Assert.That(binding,Is.Not.Null);
            binding.BindHub(locks);
            float playerDeadline = Time.realtimeSinceStartup + 2;
            while (binding.Panel?.Owner == null && Time.realtimeSinceStartup < playerDeadline) yield return null;
            var panel=binding.Panel;Assert.That(panel,Is.Not.Null);Assert.That(panel.Owner,Is.SameAs(_player.GetComponent<PlayerInfo>()));
            Press(Key.I);typeof(PlayerStatusPanel).GetMethod("Update",Private).Invoke(panel,null);
            Assert.That(panel.IsOpen,Is.True);
            Press();yield return null;
            var canvas=panel.GetComponent<Canvas>();Assert.That(canvas.enabled,Is.True);
            var statusRoot=(GameObject)typeof(PlayerStatusPanel).GetField("_panelRoot",Private).GetValue(panel);
            Assert.That(statusRoot.activeInHierarchy,Is.True);Assert.That(statusRoot.GetComponent<CanvasGroup>().ignoreParentGroups,Is.True);
            Assert.That(panel.GetComponent<CombatHudIntro>(),Is.Null);
            Assert.That(panel.GetComponent<TacticalCommandController>(),Is.Null);
            Press(Key.Escape);typeof(PlayerStatusPanel).GetMethod("Update",Private).Invoke(panel,null);Assert.That(panel.IsOpen,Is.False);
            binding.UnbindHub();Assert.That(binding.Panel,Is.Null);Assert.That(locks.Count,Is.Zero);
        }
    }

    private static IEnumerator ClickThroughInput(Button button,UnityEngine.EventSystems.EventSystem events,Mouse mouse)
    {
        var rect=(RectTransform)button.transform;
        Vector2 point;
        var hits=new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
        float deadline=Time.realtimeSinceStartup+2;
        // 렌더러가 렌더 깊이를 갖고 상태창이 실제 입력 대상으로 나타날 때 같은 위치를 클릭합니다.
        do
        {
            Canvas.ForceUpdateCanvases();
            point=RectTransformUtility.WorldToScreenPoint(null,rect.TransformPoint(rect.rect.center));
            events.RaycastAll(new UnityEngine.EventSystems.PointerEventData(events){position=point},hits);
            if(hits.Count>0 && hits[0].gameObject.GetComponentInParent<Button>()==button)break;
            yield return null;
        }
        while(Time.realtimeSinceStartup<deadline);
        Assert.That(hits.Count,Is.GreaterThan(0),button.name+" must receive a UI raycast.");
        Assert.That(hits[0].gameObject.GetComponentInParent<Button>(),Is.SameAs(button),button.name+" must be the top raycast target; actual: "+hits[0].gameObject.name+" / "+hits[0].sortingOrder);
        mouse.MakeCurrent();
        foreach(bool down in new[]{false,true,false})
        {
            var state=new MouseState{position=point};if(down)state=state.WithButton(MouseButton.Left);
            InputSystem.QueueStateEvent(mouse,state);InputSystem.Update();
            typeof(UnityEngine.EventSystems.EventSystem).GetMethod("Update",Private).Invoke(events,null);
        }
    }
    [UnityTest]
    public IEnumerator FirstHubWithoutEventSystemAcceptsSkillUnlockUpgradeAssignmentAndClosePointerClicks()
    {
        _hud.SetActive(false);_player.GetComponent<PlayerMovement>().enabled=false;_player.GetComponent<Rigidbody2D>().simulated=false;
        var previous=Object.FindObjectsByType<UnityEngine.EventSystems.EventSystem>(FindObjectsSortMode.None);
        var enabled=System.Array.ConvertAll(previous,item=>item.enabled);var mouseBefore=Mouse.current;var mouse=InputSystem.AddDevice<Mouse>();var cursorBefore=Cursor.lockState;
        var binding=_player.GetComponent<PlayerHubStatusBinding>();
        using(var locks=new TeamHJD.Game.Application.InputLockService())
        try
        {
            foreach(var events in previous)events.enabled=false;
            Assert.That(UnityEngine.EventSystems.EventSystem.current,Is.Null);Cursor.lockState=CursorLockMode.None;
            _player.GetComponent<PlayerControlState>().BindHub(locks);binding.BindHub(locks);
            yield return WaitForHubUiModule();
            var created=UnityEngine.EventSystems.EventSystem.current;
            Assert.That(created,Is.Not.Null,"The first hub needs a UI input system before the armory or field has been opened.");
            Assert.That(created.currentInputModule,Is.TypeOf<UnityEngine.InputSystem.UI.InputSystemUIInputModule>());
            var panel=binding.Panel;
            var experience=_player.GetComponent<PlayerExperience>();
            while(experience.Level<10)Assert.That(experience.AddExperience((int)experience.RemainingToNextLevel),Is.True);
            Assert.That(_player.GetComponent<PlayerBaseStats>().TryClaimAllRewards(),Is.True);
            Assert.That(panel.TryOpen(),Is.True);
            var tree=panel.GetComponentInChildren<PlayerSkillTreePanel>(true);
            yield return ClickThroughInput((Button)typeof(PlayerSkillTreePanel).GetField("_openButton",Private).GetValue(tree),created,mouse);
            Assert.That(tree.IsOpen,Is.True);
            yield return null;
            tree.Select(PlayerSkillId.DualWield);
            var research=_player.GetComponent<PlayerSkillResearch>();int tokens=research.Tokens;
            yield return ClickThroughInput((Button)typeof(PlayerSkillTreePanel).GetField("_unlock",Private).GetValue(tree),created,mouse);
            Assert.That(research.IsUnlocked(PlayerSkillId.DualWield),Is.True);
            yield return null;
            yield return ClickThroughInput((Button)typeof(PlayerSkillTreePanel).GetField("_upgrade",Private).GetValue(tree),created,mouse);
            Assert.That(research.Level(PlayerSkillId.DualWield),Is.EqualTo(2));Assert.That(research.Tokens,Is.EqualTo(tokens-2));
            yield return null;
            var candidates=(Button[])typeof(PlayerSkillTreePanel).GetField("_candidateButtons",Private).GetValue(tree);
            yield return ClickThroughInput(candidates[3],created,mouse);
            Assert.That(research.Candidate(3),Is.EqualTo(PlayerSkillId.DualWield));
            yield return null;
            yield return ClickThroughInput((Button)typeof(PlayerSkillTreePanel).GetField("_backButton",Private).GetValue(tree),created,mouse);
            Assert.That(tree.IsOpen,Is.False);
            yield return null;
            yield return ClickThroughInput((Button)typeof(PlayerStatusPanel).GetField("_closeButton",Private).GetValue(panel),created,mouse);
            Assert.That(panel.IsOpen,Is.False);
            Assert.That(UnityEngine.EventSystems.EventSystem.current,Is.SameAs(created),"Closing I must leave hub input available for other facilities.");
            binding.UnbindHub();
            yield return WaitForHubUiDestroy(created);
            Assert.That(locks.Count,Is.Zero);
        }
        finally
        {
            binding.UnbindHub();Cursor.lockState=cursorBefore;
            for(int i=0;i<previous.Length;i++)if(previous[i]!=null)previous[i].enabled=enabled[i];
            InputSystem.RemoveDevice(mouse);if(mouseBefore!=null&&mouseBefore.added)mouseBefore.MakeCurrent();
        }
    }

    [UnityTest]
    public IEnumerator HubStatusReusesExternalInputAndRecoversWhenThePreviousMenuSystemDisappears()
    {
        _hud.SetActive(false);
        var previous=Object.FindObjectsByType<UnityEngine.EventSystems.EventSystem>(FindObjectsSortMode.None);
        var enabled=System.Array.ConvertAll(previous,item=>item.enabled);
        GameObject provided=null;var binding=_player.GetComponent<PlayerHubStatusBinding>();
        using(var locks=new TeamHJD.Game.Application.InputLockService())
        try
        {
            foreach(var events in previous)events.enabled=false;
            provided=new GameObject("Existing menu EventSystem",typeof(UnityEngine.EventSystems.EventSystem),typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));
            var existing=provided.GetComponent<UnityEngine.EventSystems.EventSystem>();
            _player.GetComponent<PlayerControlState>().BindHub(locks);binding.BindHub(locks);yield return null;
            Assert.That(UnityEngine.EventSystems.EventSystem.current,Is.SameAs(existing));
            binding.UnbindHub();yield return null;
            Assert.That(existing!=null&&existing.isActiveAndEnabled,Is.True,"Hub cleanup must preserve a system it did not create.");
            binding.BindHub(locks);yield return null;Object.Destroy(provided);provided=null;
            yield return null;
            yield return WaitForHubUiModule();
            var created=UnityEngine.EventSystems.EventSystem.current;
            Assert.That(created,Is.Not.Null);Assert.That(created.transform.IsChildOf(binding.Panel.transform),Is.True);
            Assert.That(created.currentInputModule,Is.TypeOf<UnityEngine.InputSystem.UI.InputSystemUIInputModule>());
            binding.UnbindHub();
            yield return WaitForHubUiDestroy(created);
        }
        finally
        {
            binding.UnbindHub();if(provided!=null)Object.DestroyImmediate(provided);
            for(int i=0;i<previous.Length;i++)if(previous[i]!=null)previous[i].enabled=enabled[i];
        }
    }

    [UnityTest]
    public IEnumerator ReturningSpaceshipStatusPanelRendersOutsideFieldIntroMask()
    {
        using(var locks=new TeamHJD.Game.Application.InputLockService())
        {
            _player.GetComponent<PlayerControlState>().BindHub(locks);
            Press();Assert.That(_panel.TryOpen(),Is.True);
            var root=Field<GameObject>("_panelRoot");var canvas=root.GetComponent<Canvas>();
            Assert.That(_panel.IsOpen,Is.True);Assert.That(canvas.overrideSorting,Is.True);
            Assert.That(root.GetComponent<CanvasGroup>().ignoreParentGroups,Is.True);
            var intro=_hud.GetComponent<CombatHudIntro>();Assert.That(intro.Group.alpha,Is.Zero);
            Assert.That(root.activeInHierarchy,Is.True);
        }
        yield break;
    }

    [UnityTest]
    public IEnumerator IOpensAndEscapeClosesWithoutPassingTheSamePressToCore()
    {
        // TMP가 첫 활성화에 만드는 SubMesh UI는 상태창의 중복 생성으로 취급하지 않습니다.
        Assert.That(_panel.TryOpen(), Is.True);yield return null;_panel.Close();
        int count = _hud.GetComponentsInChildren<Transform>(true).Length;
        Assert.That(_panel.IsOpen, Is.False);
        Press(Key.I);
        Tick();
        Assert.That(_panel.IsOpen, Is.True);
        Press();
        yield return null;
        Press(Key.Escape);
        Tick();
        Assert.That(_panel.IsOpen, Is.False);
        Assert.That(UIEscapeInput.WasPressedThisFrame, Is.False, "Core must not also open its menu");
        Assert.That(GameInput.WasPressedThisFrame(GameKey.Escape), Is.False);
        Assert.That(_player.GetComponent<PlayerControlState>().IsBlocked, Is.False);
        Assert.That(_hud.GetComponentsInChildren<Transform>(true).Length, Is.EqualTo(count));
        Press();
        yield return null;
        Press(Key.Escape);
        Tick();
        Assert.That(UIEscapeInput.WasPressedThisFrame, Is.True, "A later ESC with the panel closed still reaches Core");
    }

    [UnityTest]
    public IEnumerator SkillTreeNavigationOnlyChangesTheViewAndEscapeReturnsToStatusFirst()
    {
        Assert.That(_panel.TryOpen(), Is.True);
        var tree = Field<PlayerSkillTreePanel>("_skillTree");
        var experience = _player.GetComponent<PlayerExperience>();
        var stats = _player.GetComponent<PlayerBaseStats>();
        long previousExperience = experience.TotalExperience;
        int previousPoints = stats.AvailablePoints;
        var open = (Button)typeof(PlayerSkillTreePanel).GetField("_openButton", Private).GetValue(tree);
        var back = (Button)typeof(PlayerSkillTreePanel).GetField("_backButton", Private).GetValue(tree);
        var scroll = (ScrollRect)typeof(PlayerSkillTreePanel).GetField("_scroll", Private).GetValue(tree);
        var sections = (GameObject[])typeof(PlayerSkillTreePanel).GetField("_statusSections", Private).GetValue(tree);
        var window = (RectTransform)typeof(PlayerSkillTreePanel).GetField("_window", Private).GetValue(tree);
        Vector2 originalWindowSize = window.sizeDelta;
        open.onClick.Invoke();
        Assert.That(tree.IsOpen, Is.True);
        Assert.That(window.sizeDelta.y, Is.GreaterThan(originalWindowSize.y), "The skill view expands vertically.");
        Assert.That(_panel.IsOpen, Is.True);
        foreach (var section in sections) Assert.That(section.activeSelf, Is.False);
        var titles = scroll.content.GetComponentsInChildren<TMP_Text>();
        foreach (var skill in new[] { PlayerSkillId.Bomb, PlayerSkillId.PlayerTurret, PlayerSkillId.EnergyBarrier, PlayerSkillId.LureBeacon })
            Assert.That(System.Array.Exists(titles, text => text.text == PlayerSkillDescriptions.Name(skill)), Is.True);
        foreach (float position in new[] { 0f, 1f })
        {
            scroll.verticalNormalizedPosition = position;
            Canvas.ForceUpdateCanvases();
            var bar = scroll.verticalScrollbar;
            var corners = new Vector3[4];
            bar.handleRect.GetWorldCorners(corners);
            var track = (RectTransform)bar.transform;
            foreach (var corner in corners)
            {
                Vector3 point = track.InverseTransformPoint(corner);
                Assert.That(point.x, Is.InRange(track.rect.xMin - .1f, track.rect.xMax + .1f));
                Assert.That(point.y, Is.InRange(track.rect.yMin - .1f, track.rect.yMax + .1f));
            }
            Assert.That(bar.handleRect.rect.height, Is.GreaterThan(0));
        }
        scroll.content.anchoredPosition = new Vector2(0, 1000);
        back.onClick.Invoke();
        Assert.That(tree.IsOpen, Is.False);
        Assert.That(window.sizeDelta, Is.EqualTo(originalWindowSize), "Returning to status restores its original frame.");
        foreach (var section in sections) Assert.That(section.activeSelf, Is.True);
        open.onClick.Invoke();
        Assert.That(scroll.content.anchoredPosition.y, Is.EqualTo(0).Within(.01f));
        Press(Key.Escape);
        Tick();
        Assert.That(tree.IsOpen, Is.False);
        Assert.That(_panel.IsOpen, Is.True);
        Assert.That(UIEscapeInput.WasPressedThisFrame, Is.False);
        Assert.That(experience.TotalExperience, Is.EqualTo(previousExperience));
        Assert.That(stats.AvailablePoints, Is.EqualTo(previousPoints));
        int firstEscapeFrame = Time.frameCount;
        Press();
        yield return new WaitUntil(() => Time.frameCount > firstEscapeFrame);
        Press(Key.Escape);
        Assert.That(UIEscapeInput.WasPressedThisFrame, Is.True);
        Tick();
        Assert.That(_panel.IsOpen, Is.False);
        Assert.That(tree.IsOpen, Is.False);
    }

    [UnityTest]
    public IEnumerator IAndTheAuthoredCloseButtonBothCloseThePanel()
    {
        Assert.That(_panel.TryOpen(), Is.True);
        Press(Key.I);
        Tick();
        Assert.That(_panel.IsOpen, Is.False);
        Press();
        yield return null;
        Assert.That(_panel.TryOpen(), Is.True);
        Field<Button>("_closeButton").onClick.Invoke();
        Assert.That(_panel.IsOpen, Is.False);
    }

    [UnityTest]
    public IEnumerator WeaponArrowsChangeEquipmentAndShowItsActualSettingsAndMagazine()
    {
        // 이 시험은 무기 표시를 검사합니다. 실제 마우스 유지 입력의 사격은 분리합니다.
        _player.GetComponent<PlayerAttack>().enabled = false;
        var ammo = _player.GetComponent<PlayerWeaponAmmo>();
        typeof(PlayerWeaponAmmo).GetMethod("RestoreCheckpoint", Private).Invoke(ammo, new object[] { null });
        var selection = _player.GetComponent<PlayerWeaponSelection>();
        Assert.That(selection.TrySelectWeapon(WeaponType.DefaultGun), Is.True);
        Assert.That(_panel.TryOpen(), Is.True);
        typeof(PlayerWeaponAmmo).GetMethod("TryConsumeRound", Private).Invoke(ammo, new object[] { WeaponType.DefaultGun });
        Invoke("LateUpdate");
        Assert.That(Field<TMP_Text>("_ammoValue").text, Is.EqualTo("14 / 15"));
        Field<Button>("_nextWeaponButton").onClick.Invoke();
        Assert.That(selection.CurrentWeapon, Is.EqualTo(WeaponType.CryoBlaster));
        Assert.That(Field<TMP_Text>("_ammoValue").text, Is.EqualTo("100%"));
        typeof(PlayerWeaponAmmo).GetMethod("TryConsumeRound", Private).Invoke(ammo, new object[] { WeaponType.CryoBlaster });
        Invoke("LateUpdate");
        Assert.That(Field<TMP_Text>("_ammoValue").text, Is.EqualTo("94%"));
        Assert.That(Field<TMP_Text>("_reloadValue").text, Is.EqualTo("0.75초"));
        Assert.That(_player.GetComponent<PlayerAttack>().TryGetCurrentWeaponStats(out var stats), Is.True);
        Assert.That(Field<TMP_Text>("_damageValue").text, Is.EqualTo(stats.Damage.ToString("0.#")));
        Assert.That(stats.IsSpray, Is.True);
        Assert.That(Field<TMP_Text>("_projectilesValue").text, Is.EqualTo("연속 분사"));
        Assert.That(Field<TMP_Text>("_weaponTitle").text, Is.EqualTo("냉각총"));
        Field<Button>("_previousWeaponButton").onClick.Invoke();
        Assert.That(selection.CurrentWeapon, Is.EqualTo(WeaponType.DefaultGun));
        Assert.That(Field<TMP_Text>("_ammoValue").text, Is.EqualTo("14 / 15"));
        Field<Button>("_previousWeaponButton").onClick.Invoke();
        Assert.That(selection.CurrentWeapon, Is.EqualTo(WeaponType.Spanner));
        Assert.That(Field<TMP_Text>("_ammoValue").text, Is.EqualTo("∞"));
        Assert.That(Field<TMP_Text>("_projectileSpeedValue").text, Is.EqualTo("—"));
        yield return null;
    }

    [UnityTest]
    public IEnumerator WeaponArrowAndCloseButtonConsumeTheirClicks()
    {
        var previousMouse = Mouse.current;
        var mouse = InputSystem.AddDevice<Mouse>();
        try
        {
            Assert.That(_panel.TryOpen(), Is.True);
            InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left));
            InputSystem.Update();
            Field<Button>("_nextWeaponButton").onClick.Invoke();
            Assert.That(GameInput.PrimaryPointerWasConsumed, Is.True);
            InputSystem.QueueStateEvent(mouse, new MouseState());
            InputSystem.Update();
            yield return null;
            InputSystem.QueueStateEvent(mouse, new MouseState().WithButton(MouseButton.Left));
            InputSystem.Update();
            Field<Button>("_closeButton").onClick.Invoke();
            Assert.That(_panel.IsOpen, Is.False);
            Assert.That(GameInput.PrimaryPointerWasConsumed, Is.True);
        }
        finally
        {
            InputSystem.RemoveDevice(mouse);
            if (previousMouse != null && previousMouse.added) previousMouse.MakeCurrent();
        }
    }

    [UnityTest]
    public IEnumerator OwnerReplacementAndUnbindCloseThePanelInsteadOfShowingTheOldPlayer()
    {
        Assert.That(_panel.TryOpen(), Is.True);
        _replacement = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab"));
        var replacement = _replacement.GetComponent<PlayerInfo>();
        replacement.curHp = 123;
        _vitals.BindPlayer(replacement);
        Tick();
        Assert.That(_panel.IsOpen, Is.False);
        Assert.That(_panel.Owner, Is.SameAs(replacement));
        Assert.That(_panel.TryOpen(), Is.True);
        Assert.That(Field<TMP_Text>("_healthValue").text, Is.EqualTo($"123 / {replacement.MaxHealth}"));
        _vitals.BindPlayer(null);
        Tick();
        Assert.That(_panel.IsOpen, Is.False);
        Assert.That(_panel.TryOpen(), Is.False);
        yield return null;
    }

    [UnityTest]
    public IEnumerator DebugExperienceRewardClaimAndStatButtonsAffectTheActualPlayer()
    {
        Assert.That(_panel.TryOpen(), Is.True);
        var debug = Field<PlayerProgressionDebugPanel>("_debugPanel");
        var addXp = (Button)typeof(PlayerProgressionDebugPanel).GetField("_addHundredButton", Private).GetValue(debug);
        addXp.onClick.Invoke();
        var experience = _player.GetComponent<PlayerExperience>();
        var stats = _player.GetComponent<PlayerBaseStats>();
        Assert.That(experience.Level, Is.EqualTo(2));
        Assert.That(stats.AvailablePoints, Is.Zero, "Level-up must not silently auto-claim a reward");
        var rewards = Field<PlayerLevelRewardsView>("_levelRewards");
        typeof(PlayerLevelRewardsView).GetMethod("LateUpdate", Private).Invoke(rewards, null);
        var rows = (PlayerLevelRewardRow[])typeof(PlayerLevelRewardsView).GetField("_rows", Private).GetValue(rewards);
        var claim = (Button)typeof(PlayerLevelRewardRow).GetField("_claimButton", Private).GetValue(rows[0]);
        claim.onClick.Invoke(); claim.onClick.Invoke();
        Assert.That(stats.AvailablePoints, Is.EqualTo(1));
        var movement = _player.GetComponent<PlayerMovement>();
        Field<Button[]>("_investButtons")[1].onClick.Invoke();
        Assert.That(movement.MoveSpeed, Is.EqualTo(movement.BaseMoveSpeed * 1.02f).Within(.001f));
        Assert.That(stats.AvailablePoints, Is.Zero);
        Field<Button[]>("_refundButtons")[1].onClick.Invoke();
        Assert.That(movement.MoveSpeed, Is.EqualTo(movement.BaseMoveSpeed));
        Field<Button[]>("_investButtons")[0].onClick.Invoke();
        Assert.That(_player.GetComponent<PlayerAttack>().TryGetCurrentWeaponStats(out var weapon), Is.True);
        Assert.That(weapon.Damage, Is.EqualTo(13 * 1.05f).Within(.001f));
        Assert.That(stats.ScaleWeaponDamage(20), Is.EqualTo(21).Within(.001f));
        yield return null;
    }

    [UnityTest]
    public IEnumerator ClaimAllButtonInBothHudsCollectsOffscreenRewardsOnceAndHonorsLocks()
    {
        var experience = _player.GetComponent<PlayerExperience>();
        var stats = _player.GetComponent<PlayerBaseStats>();
        var controls = _player.GetComponent<PlayerControlState>();
        foreach (string prefab in new[] { "InitialStagePlayerHUD", "PlayerHubStatusHUD" })
        {
            Assert.That(experience.AddExperience(2000), Is.True);
            Assert.That(stats.TryClaimReward(experience.Level), Is.True);
            var authored = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Prefabs/UI/{prefab}.prefab")
                .GetComponentInChildren<PlayerLevelRewardsView>(true);
            Assert.That(authored.IsConfigured, Is.True);
            var view = Object.Instantiate(authored);
            try
            {
                view.Bind(_player.GetComponent<PlayerInfo>());
                var claim = (Button)typeof(PlayerLevelRewardsView).GetField("_claimAllButton", Private).GetValue(view);
                var text = (TMP_Text)typeof(PlayerLevelRewardsView).GetField("_claimAllText", Private).GetValue(view);
                var scroll = (ScrollRect)typeof(PlayerLevelRewardsView).GetField("_scroll", Private).GetValue(view);
                Assert.That(claim.transform.IsChildOf(scroll.transform), Is.False, "Claim-all must stay visible outside the scrolling rows.");
                void Refresh() => typeof(PlayerLevelRewardsView).GetMethod("LateUpdate", Private).Invoke(view, null);
                Refresh();
                int pending = stats.ClaimableRewardPoints, before = stats.AvailablePoints;
                Assert.That(pending, Is.EqualTo(19), "Rewards beyond the eight visible rows must be counted.");
                Assert.That(text.text, Is.EqualTo("모두 받기"));
                var armory = _player.GetComponent<PlayerArmory>();
                var research = _player.GetComponent<PlayerSkillResearch>();
                int weaponsBefore = armory.State.Tokens, skillsBefore = research.Tokens;
                var rows = (PlayerLevelRewardRow[])typeof(PlayerLevelRewardsView).GetField("_rows", Private).GetValue(view);
                rows[0].Refresh(stats, 10, experience.Level);
                var rewardText = (TMP_Text)typeof(PlayerLevelRewardRow).GetField("_rewardText", Private).GetValue(rows[0]);
                Assert.That(rewardText.text, Is.EqualTo("스탯 +1 · 스킬 토큰 +1 · 무기 토큰 +1"));
                foreach (char character in rewardText.text)
                    if (!char.IsWhiteSpace(character)) Assert.That(rewardText.font.HasCharacter(character), Is.True, character.ToString());
                controls.SetInputBlocked(true); Refresh();
                Assert.That(claim.interactable, Is.False);
                Assert.That(text.text, Is.EqualTo("모두 받기"));
                claim.onClick.Invoke();
                Assert.That(stats.AvailablePoints, Is.EqualTo(before), "A stale UI event cannot bypass the input lock.");
                controls.SetInputBlocked(false); Refresh();
                Assert.That(claim.interactable, Is.True);
                int changes = 0, saves = 0;
                System.Action changed = () => changes++;
                System.Action<TeamHJD.Game.Contracts.GrowthSaveUrgency> saved = _ => saves++;
                stats.Changed += changed; stats.GrowthChanged += saved;
                try { claim.onClick.Invoke(); claim.onClick.Invoke(); }
                finally { stats.Changed -= changed; stats.GrowthChanged -= saved; }
                Assert.That(stats.AvailablePoints, Is.EqualTo(before + pending));
                Assert.That(armory.State.Tokens, Is.EqualTo(weaponsBefore + 4));
                Assert.That(research.Tokens, Is.EqualTo(skillsBefore + 4));
                Assert.That(stats.ClaimableRewardPoints, Is.Zero);
                Assert.That(changes, Is.EqualTo(1)); Assert.That(saves, Is.EqualTo(1));
                Assert.That(claim.interactable, Is.False);
                Assert.That(text.text, Is.EqualTo("모두 받기"));
                foreach (var row in rows)
                {
                    if (!row.gameObject.activeSelf) continue;
                    var rowClaim = (Button)typeof(PlayerLevelRewardRow).GetField("_claimButton", Private).GetValue(row);
                    var rowText = (TMP_Text)typeof(PlayerLevelRewardRow).GetField("_buttonText", Private).GetValue(row);
                    Assert.That(rowClaim.interactable, Is.False, "Visible rows must refresh in the same click.");
                    Assert.That(rowText.text, Is.EqualTo("수령 완료"));
                }
                view.Bind(null); Refresh(); claim.onClick.Invoke();
                Assert.That(claim.interactable, Is.False);
                Assert.That(stats.AvailablePoints, Is.EqualTo(before + pending));
            }
            finally { controls.SetInputBlocked(false); Object.DestroyImmediate(view.gameObject); }
        }
        yield return null;
    }

    [UnityTest]
    public IEnumerator RewardBindingAndIndividualClaimsRefreshWithoutWaitingForAFrame()
    {
        var experience = _player.GetComponent<PlayerExperience>();
        var stats = _player.GetComponent<PlayerBaseStats>();
        Assert.That(experience.AddExperience(400), Is.True);
        Assert.That(experience.Level, Is.EqualTo(5));
        _replacement = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab"));
        var otherStats = _replacement.GetComponent<PlayerBaseStats>();
        var authored = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/InitialStagePlayerHUD.prefab")
            .GetComponentInChildren<PlayerLevelRewardsView>(true);
        var view = Object.Instantiate(authored);
        try
        {
            var rows = (PlayerLevelRewardRow[])typeof(PlayerLevelRewardsView).GetField("_rows", Private).GetValue(view);
            var claim = (Button)typeof(PlayerLevelRewardRow).GetField("_claimButton", Private).GetValue(rows[0]);
            var rowText = (TMP_Text)typeof(PlayerLevelRewardRow).GetField("_buttonText", Private).GetValue(rows[0]);
            var all = (Button)typeof(PlayerLevelRewardsView).GetField("_claimAllButton", Private).GetValue(view);
            var label = (TMP_Text)typeof(PlayerLevelRewardsView).GetField("_claimAllText", Private).GetValue(view);
            view.Bind(_player.GetComponent<PlayerInfo>());
            Assert.That(claim.interactable, Is.True);
            Assert.That(label.text, Is.EqualTo("모두 받기"));
            view.Bind(_replacement.GetComponent<PlayerInfo>());
            Assert.That(claim.interactable, Is.False, "Rebinding must clear the previous actor's claimable rows immediately.");
            Assert.That(rowText.text, Is.EqualTo("미달성"));
            claim.onClick.Invoke();
            Assert.That(stats.AvailablePoints, Is.Zero);
            Assert.That(otherStats.AvailablePoints, Is.Zero);
            view.Bind(_player.GetComponent<PlayerInfo>());
            claim.onClick.Invoke();
            Assert.That(rowText.text, Is.EqualTo("수령 완료"));
            Assert.That(claim.interactable, Is.False);
            Assert.That(label.text, Is.EqualTo("모두 받기"));
            view.Bind(null);
            Assert.That(all.interactable, Is.False);
            Assert.That(label.text, Is.EqualTo("모두 받기"));
            Assert.That(System.Array.TrueForAll(rows, row => !row.gameObject.activeSelf), Is.True);
            claim.onClick.Invoke();
            Assert.That(stats.AvailablePoints, Is.EqualTo(1));
            view.Bind(_player.GetComponent<PlayerInfo>());
            all.onClick.Invoke(); all.onClick.Invoke();
            Assert.That(stats.AvailablePoints, Is.EqualTo(4));
            Assert.That(_player.GetComponent<PlayerArmory>().State.Tokens, Is.EqualTo(1));
            Assert.That(_player.GetComponent<PlayerSkillResearch>().Tokens, Is.EqualTo(1));
            Assert.That(otherStats.AvailablePoints, Is.Zero);
        }
        finally { Object.DestroyImmediate(view.gameObject); }
        yield return null;
    }

    [UnityTest]
    public IEnumerator CriticalDamageUsesTheInjectedSourceAndStopsUsingItWhenUnavailable()
    {
        var experience = _player.GetComponent<PlayerExperience>();
        var stats = _player.GetComponent<PlayerBaseStats>();
        Assert.That(experience.AddExperience(5000), Is.True);
        for (int level = 2; level <= 51; level++)
        { Assert.That(stats.TryClaimReward(level), Is.True); Assert.That(stats.TryInvest(PlayerBaseStat.CriticalChance), Is.True); }
        var random = new CriticalRandom();
        typeof(PlayerBaseStats).GetField("_criticalRandom", Private).SetValue(stats, random);
        Assert.That(stats.CriticalChance, Is.EqualTo(.5f).Within(.0001f));
        Assert.That(stats.ResolveWeaponDamage(20), Is.EqualTo(30));
        Assert.That(random.Calls, Is.EqualTo(1));
        random.Available = false;
        Assert.That(stats.ResolveWeaponDamage(20), Is.EqualTo(20));
        Assert.That(random.Calls, Is.EqualTo(1));
        yield return null;
    }

    private sealed class CriticalRandom : TeamHJD.Game.Contracts.IRandomSource
    {
        public bool Available = true;
        public int Calls;
        public bool IsAvailable => Available;
        public double NextDouble() { Calls++; return 0; }
        public double NextDouble(double min, double max) => min;
        public float NextFloat() => 0;
        public float NextFloat(float min, float max) => min;
        public int NextInt(int min, int max) => min;
        public uint NextUInt32() => 0;
    }

    [UnityTest]
    public IEnumerator CoreInputLockClosesThePanelAndIsNotReleasedByClosingIt()
    {
        Assert.That(_panel.TryOpen(), Is.True);
        var controls = _player.GetComponent<PlayerControlState>();
        controls.SetInputBlocked(true);
        Tick();
        Assert.That(_panel.IsOpen, Is.False);
        Assert.That(_panel.TryOpen(), Is.False);
        _panel.Close();
        Assert.That(controls.IsBlocked, Is.True);
        controls.SetInputBlocked(false);
        Assert.That(_panel.TryOpen(), Is.True);
        yield return null;
    }

    private T Field<T>(string name) => (T)typeof(PlayerStatusPanel).GetField(name, Private).GetValue(_panel);
    private void Invoke(string name) => typeof(PlayerStatusPanel).GetMethod(name, Private).Invoke(_panel, null);
    private void Tick() => Invoke("Update");
    private void Press(params Key[] keys)
    {
        _keyboard.MakeCurrent();
        InputSystem.QueueStateEvent(_keyboard, new KeyboardState(keys));
        InputSystem.Update();
    }

    private static IEnumerator WaitForHubUiModule()
    {
        float deadline = Time.realtimeSinceStartup + 2;
        while (UnityEngine.EventSystems.EventSystem.current?.currentInputModule == null &&
            Time.realtimeSinceStartup < deadline) yield return null;
    }

    private static IEnumerator WaitForHubUiDestroy(UnityEngine.EventSystems.EventSystem owned)
    {
        Assert.That(owned == null || !owned.isActiveAndEnabled, Is.True);
        float deadline = Time.realtimeSinceStartup + 2;
        while (owned != null && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(owned == null, Is.True);
    }
}
