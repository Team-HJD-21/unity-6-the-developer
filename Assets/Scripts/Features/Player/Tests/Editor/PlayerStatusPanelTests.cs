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
    private InputSettings _inputSettings;
    private InputSettings.BackgroundBehavior _previousBackgroundBehavior;
    private InputSettings.EditorInputBehaviorInPlayMode _previousEditorInputBehavior;

    [UnitySetUp]
    public IEnumerator SetUp()
    {
        UnityEditor.SceneManagement.EditorSceneManager.NewScene(
            UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
        yield return new EnterPlayMode();
        _previousKeyboard = Keyboard.current;
        _inputSettings = InputSystem.settings;
        _previousBackgroundBehavior = _inputSettings.backgroundBehavior;
        _previousEditorInputBehavior = _inputSettings.editorInputBehaviorInPlayMode;
        // 배치 실행에서도 테스트 장치의 입력을 Play Mode에서 처리합니다.
        _inputSettings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        _inputSettings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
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
        if (_inputSettings != null)
        {
            _inputSettings.editorInputBehaviorInPlayMode = _previousEditorInputBehavior;
            _inputSettings.backgroundBehavior = _previousBackgroundBehavior;
        }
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
            var debug = panel.GetComponentInChildren<PlayerProgressionDebugPanel>();
            Assert.That(debug.transform.Find("Debug Level 100").GetComponent<Button>().interactable, Is.True);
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
    public IEnumerator FirstHubWithoutEventSystemAcceptsSkillStationAndStatusPointerClicks()
    {
        _hud.SetActive(false);_player.GetComponent<PlayerMovement>().enabled=false;_player.GetComponent<Rigidbody2D>().simulated=false;
        var previous=Object.FindObjectsByType<UnityEngine.EventSystems.EventSystem>(FindObjectsSortMode.None);
        var enabled=System.Array.ConvertAll(previous,item=>item.enabled);var mouseBefore=Mouse.current;var mouse=InputSystem.AddDevice<Mouse>();var cursorBefore=Cursor.lockState;
        var binding=_player.GetComponent<PlayerHubStatusBinding>();
        var station = new GameObject("Test skill upgrade table").AddComponent<PlayerSkillUpgradeStation>();
        station.transform.position = _player.transform.position;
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
            PlayerSkillResearchTestHub.Reach(_player.GetComponent<PlayerSkillResearch>(), 2, 12);
            Assert.That(_player.GetComponent<PlayerBaseStats>().TryClaimAllRewards(),Is.True);
            Assert.That(panel.TryOpen(),Is.True);
            var tree=panel.GetComponentInChildren<PlayerSkillTreePanel>(true);
            var shortcut = (Button)typeof(PlayerSkillTreePanel).GetField("_openButton", Private).GetValue(tree);
            Assert.That(shortcut.gameObject.activeInHierarchy, Is.False);
            Assert.That(tree.IsOpen, Is.False);
            panel.Close();
            Press(Key.F);
            typeof(PlayerSkillUpgradeStation).GetMethod("Update", Private).Invoke(station, null);
            Press();
            Assert.That(tree.IsOpen,Is.True);
            yield return null;
            var research = _player.GetComponent<PlayerSkillResearch>();
            Button Tab(string id) => (Button)typeof(PlayerSkillTreePanel).GetField(id, Private).GetValue(tree);
            yield return ClickThroughInput(Tab("_passiveTab"), created, mouse);
            var globals = (RectTransform)typeof(PlayerSkillTreePanel).GetField("_globals", Private).GetValue(tree);
            yield return ClickThroughInput(globals.Find("Attack Plus").GetComponent<Button>(), created, mouse);
            Assert.That(research.PassiveRank(PlayerPassiveSkill.Attack), Is.EqualTo(1));
            yield return ClickThroughInput(Tab("_activeTab"), created, mouse);
            var map = (RectTransform)typeof(PlayerSkillTreePanel).GetField("_map", Private).GetValue(tree);
            var dualWield = System.Array.Find(map.GetComponentsInChildren<Button>(), button =>
                button.transform.Find("Title").GetComponent<TMP_Text>().text == PlayerSkillDescriptions.Name(PlayerSkillId.DualWield));
            yield return ClickThroughInput(dualWield, created, mouse);
            int tokens = research.Tokens;
            Assert.That(tokens, Is.GreaterThanOrEqualTo(2));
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
            Assert.That(panel.IsOpen, Is.False);
            Assert.That(panel.TryOpen(), Is.True);
            Assert.That(shortcut.gameObject.activeInHierarchy, Is.False);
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
            Object.DestroyImmediate(station.gameObject);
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
        Assert.That(open.gameObject.activeInHierarchy, Is.False);
        tree.Open();
        Assert.That(tree.IsOpen, Is.True);
        Assert.That(window.sizeDelta.y, Is.GreaterThan(originalWindowSize.y), "The skill view expands vertically.");
        Assert.That(window.sizeDelta.x, Is.GreaterThan(originalWindowSize.x));
        Assert.That(scroll.gameObject.activeInHierarchy, Is.False);
        Assert.That(_panel.IsOpen, Is.True);
        foreach (var section in sections) Assert.That(section.activeSelf, Is.False);
        var map = (RectTransform)typeof(PlayerSkillTreePanel).GetField("_map", Private).GetValue(tree);
        var active = map.GetComponentsInChildren<Button>();
        Assert.That(active.Length, Is.EqualTo(12));
        foreach (PlayerSkillId id in System.Enum.GetValues(typeof(PlayerSkillId)))
        {
            if (id == PlayerSkillId.None) continue;
            var card = System.Array.Find(active, item => item.transform.Find("Title").GetComponent<TMP_Text>().text ==
                PlayerSkillDescriptions.Name(id));
            Assert.That(card, Is.Not.Null, id.ToString());
            var image = card.transform.Find("Icon").GetComponent<Image>();
            Assert.That(image.sprite.name, Is.EqualTo(id.ToString()));
            Assert.That(image.sprite.texture.filterMode, Is.EqualTo(FilterMode.Point));
            Assert.That(image.preserveAspect, Is.True);
        }
        var passive = (Button)typeof(PlayerSkillTreePanel).GetField("_passiveTab", Private).GetValue(tree);
        passive.onClick.Invoke();
        Assert.That(scroll.gameObject.activeInHierarchy, Is.True);
        Assert.That(scroll.content.GetComponentsInChildren<Button>().Length, Is.EqualTo(18));
        Assert.That(map.Find("OrbitalStrike Node").gameObject.activeInHierarchy, Is.False);
        back.onClick.Invoke();
        Assert.That(tree.IsOpen, Is.False);
        Assert.That(window.sizeDelta, Is.EqualTo(originalWindowSize), "Returning to status restores its original frame.");
        foreach (var section in sections) Assert.That(section.activeSelf, Is.True);
        Assert.That(open.gameObject.activeInHierarchy, Is.False);
        tree.Open();
        Assert.That(map.GetComponentsInChildren<Button>().Length, Is.EqualTo(12));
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
    public IEnumerator SkillStationOpensTheTreeWhileIOpensOnlyStatus()
    {
        _hud.SetActive(false);
        _player.GetComponent<PlayerMovement>().enabled = false;
        _player.GetComponent<Rigidbody2D>().simulated = false;
        using var locks = new TeamHJD.Game.Application.InputLockService();
        var binding = _player.GetComponent<PlayerHubStatusBinding>();
        var station = new GameObject("Test skill upgrade table").AddComponent<PlayerSkillUpgradeStation>();
        var updateStation = typeof(PlayerSkillUpgradeStation).GetMethod("Update", Private);
        var updateStatus = typeof(PlayerStatusPanel).GetMethod("Update", Private);
        try
        {
            _player.GetComponent<PlayerControlState>().BindHub(locks);
            binding.BindHub(locks);
            yield return null;
            var panel = binding.Panel;
            var tree = panel.GetComponent<PlayerSkillTreePanel>();
            var back = (Button)typeof(PlayerSkillTreePanel).GetField("_backButton", Private).GetValue(tree);
            var backLabel = back.GetComponentInChildren<TMP_Text>(true);

            station.transform.position = _player.transform.position + Vector3.right * 10;
            Press(Key.F);
            updateStation.Invoke(station, null);
            Assert.That(panel.IsOpen, Is.False);

            Press();
            station.transform.position = _player.transform.position;
            Press(Key.F);
            updateStation.Invoke(station, null);
            Assert.That(tree.IsOpen, Is.True);
            Assert.That(backLabel.text, Is.EqualTo("닫기"));
            Assert.That(backLabel.font.HasCharacters(backLabel.text), Is.True);

            var research = _player.GetComponent<PlayerSkillResearch>();
            PlayerSkillResearchTestHub.GrantCombatTokens(research, 2);
            tree.Select(PlayerSkillId.DualWield);
            tree.Unlock();
            tree.Upgrade();
            Assert.That(tree.Assign(3), Is.True);
            Assert.That(research.Level(PlayerSkillId.DualWield), Is.EqualTo(2));
            Assert.That(research.Candidate(3), Is.EqualTo(PlayerSkillId.DualWield));

            Press();
            yield return null;
            Press(Key.Escape);
            updateStatus.Invoke(panel, null);
            Assert.That(panel.IsOpen, Is.False);
            Assert.That(UIEscapeInput.WasPressedThisFrame, Is.False);

            Press();
            yield return null;
            Press(Key.F);
            updateStation.Invoke(station, null);
            Assert.That(tree.IsOpen, Is.True);
            back.onClick.Invoke();
            Assert.That(panel.IsOpen, Is.False);

            Press();
            Press(Key.I);
            updateStatus.Invoke(panel, null);
            Assert.That(panel.IsOpen, Is.True);
            var open = (Button)typeof(PlayerSkillTreePanel).GetField("_openButton", Private).GetValue(tree);
            Assert.That(open.gameObject.activeInHierarchy, Is.False);
            open.onClick.Invoke();
            Assert.That(tree.IsOpen, Is.False);

            panel.Close();
            Press(Key.F);
            updateStation.Invoke(station, null);
            Assert.That(tree.IsOpen, Is.True);
            station.transform.position += Vector3.right * 10;
            Press();
            updateStation.Invoke(station, null);
            Assert.That(panel.IsOpen, Is.False);
        }
        finally
        {
            Object.DestroyImmediate(station.gameObject);
            binding.UnbindHub();
        }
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
        typeof(PlayerWeaponAmmo).GetMethod("RestoreCheckpoint", Private, null,
            new[] { typeof(PlayerWeaponAmmoState.CheckpointState) }, null).Invoke(ammo, new object[] { null });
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
        Assert.That(Field<TMP_Text>("_ammoValue").text, Is.EqualTo("97%"));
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
    public IEnumerator LevelAndExperienceFitTogether()
    {
        Assert.That(_panel.TryOpen(), Is.True);
        var xp = _player.GetComponent<PlayerExperience>();
        var level = Field<TMP_Text>("_levelValue");
        var experience = Field<TMP_Text>("_experienceValue");
        yield return null;
        foreach (var (target, toNext) in new[] { (1, 0), (8, 70), (99, 1), (100, 0) })
        {
            int amount = (int)xp.RemainingToLevel(toNext > 0 ? target + 1 : target) - toNext;
            if (amount > 0) Assert.That(xp.AddExperience(amount), Is.True);
            Invoke("RefreshValues"); // 경험치 변경 직후 같은 프레임에서 표시를 갱신한다.
            Canvas.ForceUpdateCanvases();
            level.ForceMeshUpdate();
            experience.ForceMeshUpdate();
            Assert.That(level.text, Is.EqualTo($"LV. {target:00}"));
            Assert.That(experience.text, Is.EqualTo(xp.IsMaximumLevel ? "XP MAX" : $"{xp.ExperienceInLevel} / {xp.RequiredExperience} XP"));
            Assert.That(experience.textInfo.lineCount, Is.EqualTo(1));
            Assert.That(experience.isTextOverflowing, Is.False);
            float left = level.rectTransform.anchoredPosition.x + level.textBounds.max.x;
            float right = experience.rectTransform.anchoredPosition.x + experience.textBounds.min.x;
            Assert.That(right - left, Is.GreaterThanOrEqualTo(11f), $"LV. {target}"); // 폰트 외곽에 1 단위 오차를 허용한다.
        }
    }

    [UnityTest]
    public IEnumerator DebugLevel100GrantsOnlyMissingExperienceAndLeavesRewardsUnclaimed()
    {
        var experience = _player.GetComponent<PlayerExperience>();
        var stats = _player.GetComponent<PlayerBaseStats>();
        Assert.That(experience.AddExperience(147), Is.True);
        Assert.That(_panel.TryOpen(), Is.True);
        var debug = Field<PlayerProgressionDebugPanel>("_debugPanel");
        var button = debug.transform.Find("Debug Level 100").GetComponent<Button>();
        Assert.That(button.GetComponentInChildren<TMP_Text>().text, Is.EqualTo("100레벨"));
        int granted = 0;
        experience.ExperienceGranted += amount => granted += amount;
        button.onClick.Invoke();
        Assert.That(granted, Is.EqualTo(PlayerExperienceState.Campaign().TotalRequiredForLevel(100) - 147));
        Assert.That(experience.Level, Is.EqualTo(100));
        Assert.That(stats.AvailablePoints, Is.Zero);
        Assert.That(stats.CanClaimReward(100), Is.True);
        Assert.That(stats.TryClaimAllRewards(), Is.True);
        Assert.That(stats.AvailablePoints, Is.EqualTo(99));
        _panel.Close();
        Assert.That(_panel.TryOpen(), Is.True);
        yield return null;
        Assert.That(debug.transform.Find("Debug Level 100").GetComponent<Button>(), Is.SameAs(button));
        Assert.That(button.interactable, Is.False);
    }

    [UnityTest]
    public IEnumerator CombatXpBarTracksTheCurrentCampaignLevel()
    {
        var xp = _player.GetComponent<PlayerExperience>();
        var hud = _hud.GetComponent<PlayerExperienceView>();
        T Read<T>(string name) => (T)typeof(PlayerExperienceView).GetField(name, Private).GetValue(hud);
        Assert.That(xp.AddExperience((int)xp.RequiredExperience / 2), Is.True);
        yield return null;
        var clip = Read<RectTransform>("_experienceClip");
        var label = Read<TMP_Text>("_experienceText");
        Assert.That(clip.rect.width, Is.EqualTo(Read<float>("_barWidth") / 2).Within(.01f));
        Assert.That(label.text, Is.EqualTo($"XP {50f:0.0}%"));
        Assert.That(xp.AddExperience((int)xp.RemainingToNextLevel), Is.True);
        Assert.That(clip.rect.width, Is.EqualTo(0).Within(.01f));
        Assert.That(Read<TMP_Text>("_levelText").text, Is.EqualTo("02"));
    }

    [UnityTest]
    public IEnumerator SkillProgressLocksUpdateWithoutSpendingTokensWhileTheTreeIsOpen()
    {
        var research = _player.GetComponent<PlayerSkillResearch>();
        PlayerSkillResearchTestHub.GrantTokens(research, 2);
        Assert.That(_panel.TryOpen(), Is.True);
        var tree = Field<PlayerSkillTreePanel>("_skillTree");
        tree.Open();
        tree.Select(PlayerSkillId.PlayerTurret);
        var map = (RectTransform)typeof(PlayerSkillTreePanel).GetField("_map", Private).GetValue(tree);
        var turret = System.Array.Find(map.GetComponentsInChildren<Button>(), button =>
            button.transform.Find("Title").GetComponent<TMP_Text>().text == PlayerSkillDescriptions.Name(PlayerSkillId.PlayerTurret));
        var shade = turret.transform.Find("Progress Lock").GetComponent<Image>();
        Assert.That(shade.gameObject.activeInHierarchy, Is.True);
        Assert.That(shade.raycastTarget, Is.False);
        Assert.That(shade.GetComponentInChildren<TMP_Text>().text, Is.EqualTo("Lv.4"));
        Assert.That(research.TryUnlock(PlayerSkillId.PlayerTurret), Is.False);
        Assert.That(research.Tokens, Is.EqualTo(2));
        PlayerSkillResearchTestHub.Reach(research, 1, 4);
        yield return null;
        Assert.That(shade.gameObject.activeSelf, Is.False);
        Assert.That(research.TryUnlock(PlayerSkillId.PlayerTurret), Is.True);
        PlayerSkillResearchTestHub.Reach(research, 1, 12);
        Assert.That(research.TryUnlock(PlayerSkillId.DualWield), Is.False);
        Assert.That(research.Tokens, Is.EqualTo(1));
        PlayerSkillResearchTestHub.Reach(research, 2, 12);
        Assert.That(research.TryUnlock(PlayerSkillId.DualWield), Is.True);
        Assert.That(research.Tokens, Is.Zero);
    }

    [UnityTest]
    public IEnumerator SkillRowsShowPrerequisitesFirstAndMatchTheirPassiveTraits()
    {
        Assert.That(_panel.TryOpen(), Is.True);
        var tree = Field<PlayerSkillTreePanel>("_skillTree");
        tree.Open();
        yield return null;
        T Tree<T>(string field) => (T)typeof(PlayerSkillTreePanel).GetField(field, Private).GetValue(tree);
        var cards = Tree<RectTransform>("_map").GetComponentsInChildren<Button>();
        var traits = Tree<ScrollRect>("_scroll").content;
        // 프리팹에 저장된 순서 대신 화면에서 위에서 아래, 왼쪽에서 오른쪽으로 읽는 순서를 검사합니다.
        System.Array.Sort(cards, (a, b) =>
        {
            var left = a.transform.localPosition;
            var right = b.transform.localPosition;
            return left.y == right.y ? left.x.CompareTo(right.x) : right.y.CompareTo(left.y);
        });
        var expected = new[]
        {
            PlayerSkillId.Bomb, PlayerSkillId.PlayerTurret, PlayerSkillId.DualWield, PlayerSkillId.AttackDrone,
            PlayerSkillId.EnergyBarrier, PlayerSkillId.LureBeacon, PlayerSkillId.Portal, PlayerSkillId.Hologram,
            PlayerSkillId.FocusedBarrage, PlayerSkillId.CryoBurst, PlayerSkillId.PrecisionShot, PlayerSkillId.OrbitalStrike
        };
        Assert.That(cards.Length, Is.EqualTo(expected.Length));
        for (int i = 0; i < cards.Length; i++)
        {
            cards[i].onClick.Invoke();
            Assert.That(Tree<PlayerSkillId>("_selected"), Is.EqualTo(expected[i]));
            var prerequisite = PlayerSkillResearch.Prerequisite(expected[i]);
            if (prerequisite != PlayerSkillId.None)
                Assert.That(System.Array.IndexOf(expected, prerequisite), Is.InRange(0, i - 1));
        }

        Tree<Button>("_passiveTab").onClick.Invoke();
        string[] nodes = { "ChainDetonation Node", "PlayerTurret Preview", "DualWield Preview", "LaserAmplifier Node",
            "EnergyBarrier Preview", "LureBeacon Preview", "Portal Preview", "ProjectionTime Node",
            "FocusedBarrage Preview", "CryoBurst Preview", "PrecisionShot Preview", "BlastRadius Node" };
        for (int i = 1; i < nodes.Length; i++)
        {
            var current = traits.Find(nodes[i]).localPosition;
            var previous = traits.Find(nodes[i - 1]).localPosition;
            if (i % 4 == 0) Assert.That(current.y, Is.LessThan(previous.y));
            else
            {
                Assert.That(current.y, Is.EqualTo(previous.y));
                Assert.That(current.x, Is.GreaterThan(previous.x));
            }
        }
    }

    [UnityTest]
    public IEnumerator WeaponRankButtonsPreviewAllEffectsAndOnlyBuyTheNextEligibleRank()
    {
        var research = _player.GetComponent<PlayerSkillResearch>();
        PlayerSkillResearchTestHub.GrantTokens(research, 1);
        Assert.That(_panel.TryOpen(), Is.True);
        var tree = Field<PlayerSkillTreePanel>("_skillTree");
        tree.Open();
        T Tree<T>(string field) => (T)typeof(PlayerSkillTreePanel).GetField(field, Private).GetValue(tree);
        Tree<Button>("_passiveTab").onClick.Invoke();
        yield return null;
        var map = Tree<ScrollRect>("_scroll").content;
        var upgrade = Tree<Button>("_upgrade");
        int[] Levels(PlayerPassiveSkill id) => id switch
        {
            PlayerPassiveSkill.DefaultGunTrait => new[] { 3, 7, 15, 27, 40 },
            PlayerPassiveSkill.CryoTrait => new[] { 5, 10, 18, 30, 45 },
            PlayerPassiveSkill.SniperTrait => new[] { 9, 12, 25, 35, 50 },
            _ => throw new System.ArgumentOutOfRangeException(nameof(id))
        };
        string[] DetailNames(PlayerPassiveSkill id) => id switch
        {
            PlayerPassiveSkill.DefaultGunTrait => new[] { "확장 탄창", "강화 탄환", "가속 사격", "폭발 탄두", "오버클럭" },
            PlayerPassiveSkill.CryoTrait => new[] { "사거리 증가", "확장 노즐", "감속 지대", "동상", "빙하기" },
            PlayerPassiveSkill.SniperTrait => new[] { "장거리 저격", "연속 사격", "집중 사격", "퀵 스코프", "약점 간파" },
            _ => throw new System.ArgumentOutOfRangeException(nameof(id))
        };
        void SelectRank(PlayerPassiveSkill id, int rank)
        {
            var step = map.Find($"{id} Node/Rank {rank}");
            Assert.That(step, Is.Not.Null, $"{id} {rank}단계 카드가 필요합니다.");
            var title = step.Find("Name")?.GetComponent<TMP_Text>();
            Assert.That(title, Is.Not.Null);
            Assert.That(title.text, Is.Not.Empty);
            var button = step.GetComponent<Button>();
            Assert.That(button.IsInteractable() && step.GetComponent<Image>().raycastTarget, Is.True);
            button.onClick.Invoke();
            Assert.That(Tree<TMP_Text>("_selectionText").text, Is.EqualTo(DetailNames(id)[rank - 1]));
            Assert.That(Tree<TMP_Text>("_detailLevel").text, Does.Contain($"필요 Lv.{Levels(id)[rank - 1]}"));
            Assert.That(Tree<TMP_Text>("_upgradeStats").text, Is.Not.Empty);
        }
        foreach (var id in new[] { PlayerPassiveSkill.DefaultGunTrait, PlayerPassiveSkill.CryoTrait, PlayerPassiveSkill.SniperTrait })
        {
            for (int rank = 1; rank <= Levels(id).Length; rank++)
            {
                SelectRank(id, rank);
                Assert.That(upgrade.interactable, Is.False);
                tree.Upgrade();
            }
            Assert.That(research.TryUpgradePassive(id), Is.False);
        }
        Assert.That(research.Tokens, Is.EqualTo(1));

        const PlayerPassiveSkill gun = PlayerPassiveSkill.DefaultGunTrait;
        int[] levels = Levels(gun);
        for (int rank = 1; rank <= levels.Length; rank++)
        {
            int required = levels[rank - 1];
            PlayerSkillResearchTestHub.Reach(research, 1, required - 1);
            if (rank > 1) PlayerSkillResearchTestHub.GrantTokens(research, 1);
            Assert.That(research.TryUpgradePassive(gun), Is.False);
            PlayerSkillResearchTestHub.Reach(research, 1, required);
            yield return null;
            if (rank < levels.Length)
            {
                SelectRank(gun, rank + 1);
                Assert.That(upgrade.interactable, Is.False);
                tree.Upgrade();
                Assert.That(research.Tokens, Is.EqualTo(1));
            }
            SelectRank(gun, rank);
            Assert.That(upgrade.interactable, Is.True);
            upgrade.onClick.Invoke();
            Assert.That(research.PassiveRank(gun), Is.EqualTo(rank));
            Assert.That(research.Tokens, Is.Zero);
            Assert.That(upgrade.interactable, Is.False);
        }
        Assert.That(research.IsUnlocked(PlayerSkillId.DualWield), Is.False);
    }

    [UnityTest]
    public IEnumerator PassiveListScrollsFromThreeWeaponRowsToCombatAndSkillUpgrades()
    {
        var research = _player.GetComponent<PlayerSkillResearch>();
        PlayerSkillResearchTestHub.GrantCombatTokens(research, 10);
        Assert.That(research.TryUnlock(PlayerSkillId.DualWield), Is.True);
        Assert.That(research.TryUnlock(PlayerSkillId.Hologram), Is.True);
        Assert.That(_panel.TryOpen(), Is.True);
        var tree = Field<PlayerSkillTreePanel>("_skillTree");
        tree.Open();
        T Tree<T>(string field) => (T)typeof(PlayerSkillTreePanel).GetField(field, Private).GetValue(tree);
        Tree<Button>("_passiveTab").onClick.Invoke();
        yield return null;
        var scroll = Tree<ScrollRect>("_scroll");
        var globals = Tree<RectTransform>("_globals");
        var details = Tree<RectTransform>("_details");
        var fixedPositions = (globals.position, details.position);
        RectTransform Node(PlayerPassiveSkill id) => (RectTransform)scroll.content.Find(id + " Node");
        Bounds BoundsOf(RectTransform node) => RectTransformUtility.CalculateRelativeRectTransformBounds(scroll.viewport, node);
        var view = scroll.viewport.rect;
        float previous = view.yMax;
        foreach (var id in new[] { PlayerPassiveSkill.DefaultGunTrait, PlayerPassiveSkill.CryoTrait, PlayerPassiveSkill.SniperTrait })
        {
            var node = Node(id);
            var bounds = BoundsOf(node);
            Assert.That(bounds.max.y, Is.LessThanOrEqualTo(previous + .1f));
            Assert.That(bounds.min.y, Is.GreaterThanOrEqualTo(view.yMin - .1f));
            previous = bounds.min.y;
            Assert.That(node.Find("Rank 5"), Is.Not.Null);
        }
        var gun = Node(PlayerPassiveSkill.DefaultGunTrait);
        Assert.That(gun.Find("Rank 2/Title").GetComponent<TMP_Text>().text, Is.EqualTo("강화 탄환"));
        gun.GetComponent<Button>().onClick.Invoke();
        Tree<Button>("_upgrade").onClick.Invoke();
        Assert.That(Tree<TMP_Text>("_upgradeStats").text, Does.Contain("5회").And.Contain("200%"));
        var combat = Node(PlayerPassiveSkill.CryoShatter);
        var skill = Node(PlayerPassiveSkill.ProjectionTime);
        Assert.That(BoundsOf(combat).min.y, Is.GreaterThan(view.yMin));
        Assert.That(BoundsOf(skill).max.y, Is.LessThan(view.yMin));
        var wheel = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current)
            { scrollDelta = Vector2.down * 20 };
        UnityEngine.EventSystems.ExecuteEvents.ExecuteHierarchy(Node(PlayerPassiveSkill.CryoTrait).gameObject, wheel,
            UnityEngine.EventSystems.ExecuteEvents.scrollHandler);
        yield return null;
        Assert.That(BoundsOf(combat).max.y, Is.LessThan(view.yMax));
        Assert.That(BoundsOf(skill).min.y, Is.GreaterThan(view.yMin));
        Assert.That(BoundsOf(Node(PlayerPassiveSkill.DefaultGunTrait)).min.y, Is.GreaterThan(view.yMax));
        int tokens = research.Tokens;
        scroll.content.Find("Portal Preview").GetComponent<Button>().onClick.Invoke();
        Assert.That(Tree<TMP_Text>("_detailLevel").text, Does.Contain("포털"));
        Assert.That(Tree<Button>("_upgrade").interactable, Is.False);
        tree.Upgrade();
        Assert.That(research.Tokens, Is.EqualTo(tokens));
        Assert.That(research.PassiveRank(PlayerPassiveSkill.DefaultGunTrait), Is.EqualTo(1));
        skill.GetComponent<Button>().onClick.Invoke();
        Tree<Button>("_upgrade").onClick.Invoke();
        yield return null;
        Assert.That(research.PassiveRank(PlayerPassiveSkill.ProjectionTime), Is.EqualTo(1));
        Assert.That(scroll.verticalNormalizedPosition, Is.EqualTo(0).Within(.01f));
        Assert.That((globals.position, details.position), Is.EqualTo(fixedPositions));
        Tree<Button>("_activeTab").onClick.Invoke();
        Assert.That(scroll.gameObject.activeInHierarchy, Is.False);
        Tree<Button>("_passiveTab").onClick.Invoke();
        Assert.That(scroll.verticalNormalizedPosition, Is.EqualTo(0).Within(.01f));
        tree.Close();
        tree.Open();
        Tree<Button>("_passiveTab").onClick.Invoke();
        Assert.That(scroll.verticalNormalizedPosition, Is.EqualTo(1).Within(.01f));
    }

    [UnityTest]
    public IEnumerator SkillTerminalShowsAllUpgradeDescriptionsWithoutClipping()
    {
        var research = _player.GetComponent<PlayerSkillResearch>();
        PlayerSkillResearchTestHub.GrantCombatTokens(research, 40);
        foreach (var id in new[] { PlayerSkillId.DualWield, PlayerSkillId.PlayerTurret, PlayerSkillId.EnergyBarrier,
            PlayerSkillId.LureBeacon, PlayerSkillId.Portal, PlayerSkillId.Hologram, PlayerSkillId.AttackDrone })
            Assert.That(research.TryUnlock(id), Is.True, id.ToString());
        foreach (var trait in new[] { PlayerPassiveSkill.DefaultGunTrait, PlayerPassiveSkill.SniperTrait, PlayerPassiveSkill.CryoTrait })
            Assert.That(research.TryUpgradePassive(trait), Is.True);
        foreach (var id in new[] { PlayerSkillId.FocusedBarrage, PlayerSkillId.PrecisionShot, PlayerSkillId.CryoBurst, PlayerSkillId.OrbitalStrike })
            Assert.That(research.TryUnlock(id), Is.True, id.ToString());
        Assert.That(_panel.TryOpen(), Is.True);
        var tree = Field<PlayerSkillTreePanel>("_skillTree");
        tree.Open();
        var details = (RectTransform)typeof(PlayerSkillTreePanel).GetField("_details", Private).GetValue(tree);
        void CheckDetails()
        {
            foreach (var text in details.GetComponentsInChildren<TMP_Text>())
            {
                text.ForceMeshUpdate();
                Assert.That(text.isTextTruncated, Is.False, text.name + " " + text.text);
            }
        }
        foreach (PlayerSkillId id in System.Enum.GetValues(typeof(PlayerSkillId)))
        {
            if (id == PlayerSkillId.None) continue;
            tree.Select(id);
            var timing = details.Find("Timing").GetComponent<TMP_Text>();
            Assert.That(timing.text, Is.Not.Empty, id.ToString());
            if (id == PlayerSkillId.Bomb) Assert.That(timing.text, Does.Contain("30초마다 1개"));
            if (id == PlayerSkillId.CryoBurst) Assert.That(timing.text, Does.Contain("35초").And.Contain("5초"));
            CheckDetails();
        }
        ((Button)typeof(PlayerSkillTreePanel).GetField("_passiveTab", Private).GetValue(tree)).onClick.Invoke();
        var map = ((ScrollRect)typeof(PlayerSkillTreePanel).GetField("_scroll", Private).GetValue(tree)).content;
        foreach (var button in map.GetComponentsInChildren<Button>())
        {
            button.onClick.Invoke();
            CheckDetails();
            foreach (var label in button.GetComponentsInChildren<TMP_Text>())
            {
                label.ForceMeshUpdate();
                Assert.That(label.isTextTruncated, Is.False, label.text);
            }
        }
        yield return null;
    }

    [UnityTest]
    public IEnumerator LevelRewardAndMergedPassivesAffectTheActualPlayer()
    {
        Assert.That(_panel.TryOpen(), Is.True);
        var debug = Field<PlayerProgressionDebugPanel>("_debugPanel");
        var addXp = (Button)typeof(PlayerProgressionDebugPanel).GetField("_nextLevelButton", Private).GetValue(debug);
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
        Assert.That(Field<Button[]>("_investButtons")[1].gameObject.activeSelf, Is.False);
        var tree = Field<PlayerSkillTreePanel>("_skillTree");
        tree.Open();
        Assert.That(tree.IsOpen, Is.True);
        T Tree<T>(string field) => (T)typeof(PlayerSkillTreePanel).GetField(field, Private).GetValue(tree);
        var map = Tree<RectTransform>("_map");
        var passiveList = Tree<ScrollRect>("_scroll").content;
        var globals = Tree<RectTransform>("_globals");
        var upgrade = Tree<Button>("_upgrade");
        var research = _player.GetComponent<PlayerSkillResearch>();
        var levelText = Tree<TMP_Text>("_detailLevel");
        Assert.That(Tree<Image[]>("_candidateIcons")[1].sprite, Is.SameAs(MissionUiArt.EmptySkill));
        Tree<Button>("_passiveTab").onClick.Invoke();
        Assert.That(globals.gameObject.activeInHierarchy, Is.True);
        Assert.That(tree.Assign(2), Is.False);
        globals.Find("Movement Plus").GetComponent<Button>().onClick.Invoke();
        Assert.That(movement.MoveSpeed, Is.EqualTo(movement.BaseMoveSpeed * 1.02f).Within(.001f));
        Assert.That(stats.AvailablePoints, Is.Zero);
        Assert.That(experience.AddExperience((int)experience.RemainingToNextLevel), Is.True);
        Assert.That(stats.TryClaimAllRewards(), Is.True);
        foreach (PlayerPassiveSkill passive in System.Enum.GetValues(typeof(PlayerPassiveSkill)))
        {
            var node = (passive <= PlayerPassiveSkill.CriticalChance ? globals : passiveList).Find(passive + " Node");
            Assert.That(node.gameObject.activeInHierarchy, Is.True);
            var icon = node.Find("Icon").GetComponent<Image>();
            Assert.That(icon.sprite, Is.Not.Null, passive.ToString());
            Assert.That(icon.sprite.texture.filterMode, Is.EqualTo(FilterMode.Point));
            Assert.That(icon.preserveAspect, Is.True);
        }
        foreach (var (skill, passive) in new[]
        {
            ("Hologram", "ProjectionTime"), ("AttackDrone", "LaserAmplifier"), ("OrbitalStrike", "BlastRadius")
        })
        {
            var icon = map.Find(skill + " Node/Icon").GetComponent<Image>();
            passiveList.Find(passive + " Node").GetComponent<Button>().onClick.Invoke();
            Assert.That(Tree<Image>("_detailIcon").sprite, Is.SameAs(icon.sprite));
            Assert.That(levelText.text, Does.Contain("0 / 5"));
        }
        globals.Find("Attack Node").GetComponent<Button>().onClick.Invoke();
        upgrade.onClick.Invoke();
        Assert.That(_player.GetComponent<PlayerAttack>().TryGetCurrentWeaponStats(out var weapon), Is.True);
        Assert.That(weapon.Damage, Is.EqualTo(13 * 1.05f).Within(.001f));
        Assert.That(stats.ScaleWeaponDamage(20), Is.EqualTo(21).Within(.001f));
        PlayerSkillResearchTestHub.Reach(research, 2, 12);
        PlayerSkillResearchTestHub.GrantTokens(research, 15);
        yield return null;
        for (int level = 2; level <= 5; level++)
        {
            Assert.That(upgrade.interactable, Is.True);
            upgrade.onClick.Invoke();
            Assert.That(levelText.text, Does.Contain($"{level} / 15"));
            Assert.That(stats.ScaleWeaponDamage(20), Is.EqualTo(20 + level).Within(.001f));
        }
        Assert.That(upgrade.interactable, Is.False);
        Assert.That(Tree<TMP_Text>("_requirement").text, Does.Contain("양손 무기"));
        upgrade.onClick.Invoke();
        Assert.That(research.PassiveRank(PlayerPassiveSkill.Attack), Is.EqualTo(5));
        Assert.That(research.Tokens, Is.EqualTo(11));
        tree.Select(PlayerSkillId.DualWield);
        Assert.That(Tree<Button>("_unlock").gameObject.activeInHierarchy, Is.True);
        tree.Unlock();
        Tree<Button>("_passiveTab").onClick.Invoke();
        for (int level = 6; level <= 15; level++)
        {
            Assert.That(upgrade.interactable, Is.True);
            upgrade.onClick.Invoke();
            Assert.That(levelText.text, Does.Contain($"{level} / 15"));
        }
        Assert.That(research.Tokens, Is.Zero);
        Assert.That(stats.ScaleWeaponDamage(20), Is.EqualTo(35).Within(.001f));
        Assert.That(upgrade.interactable, Is.False);
        Assert.That(Tree<Button>("_unlock").gameObject.activeSelf, Is.False);
        Assert.That(globals.Find("Attack Plus").GetComponent<Button>().interactable, Is.False);
    }

    [UnityTest]
    public IEnumerator ClaimAllButtonInBothHudsCollectsOffscreenRewardsOnceAndHonorsLocks()
    {
        var experience = _player.GetComponent<PlayerExperience>();
        var stats = _player.GetComponent<PlayerBaseStats>();
        var controls = _player.GetComponent<PlayerControlState>();
        foreach (string prefab in new[] { "InitialStagePlayerHUD", "PlayerHubStatusHUD" })
        {
            Assert.That(experience.AddExperience((int)experience.RemainingToLevel(experience.Level + 20)), Is.True);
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
                Assert.That(rewardText.text, Is.EqualTo("스킬 토큰 +1 · 무기 토큰 +1"));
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
                Assert.That(armory.State.Tokens, Is.EqualTo(weaponsBefore + 3));
                Assert.That(research.Tokens, Is.EqualTo(skillsBefore + pending));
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
        Assert.That(experience.AddExperience((int)experience.RemainingToLevel(5)), Is.True);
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
            Assert.That(_player.GetComponent<PlayerSkillResearch>().Tokens, Is.EqualTo(4));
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
        Assert.That(experience.AddExperience((int)experience.RemainingToLevel(51)), Is.True);
        for (int level = 2; level <= 4; level++)
        { Assert.That(stats.TryClaimReward(level), Is.True); Assert.That(stats.TryInvest(PlayerBaseStat.CriticalChance), Is.True); }
        var random = new CriticalRandom();
        typeof(PlayerBaseStats).GetField("_criticalRandom", Private).SetValue(stats, random);
        Assert.That(stats.CriticalChance, Is.EqualTo(.03f).Within(.0001f));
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
