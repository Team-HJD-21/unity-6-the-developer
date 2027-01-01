// 실제 제작 프리팹의 EventSystem 판정과 Player 장착 경계를 검사합니다. 사람의 수동 입력 검수와 별개입니다.
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UI;
using TeamHJD.Game.Presentation;

public sealed class CombatHudPresentationTests
{
    private GameObject _player, _hud, _events, _camera, _appCanvas;
    private Mouse _mouse;
    private readonly List<InputDevice> _mutedPointers = new();
    private InputSettings _testInputSettings, _originalInputSettings;

    [Test]
    public void SkillEquipConfirmationUsesTheLocalUiAudioBus()
    {
        var config = Resources.Load<GameAudioConfiguration>("Core/GameAudioConfiguration");
        Assert.That(config, Is.Not.Null);
        var cue = config.Cues.Single(c => c.Id == GameSound.SkillEquipUi);
        Assert.That(cue.Class.Bus, Is.EqualTo(GameAudioBus.UI));
        Assert.That(cue.Class.WorldSpace, Is.False);
        Assert.That(cue.Class.Output, Is.Not.Null);
        Assert.That(cue.Clips, Has.Length.EqualTo(1));
        Assert.That(cue.Clips[0].length, Is.InRange(.05f, .2f));
    }

    [TestCase(200, 201, "99%")]
    [TestCase(255, 256, "99%")]
    [TestCase(100000, 100001, "99%")]
    [TestCase(201, 201, "100%")]
    [TestCase(1, 201, "0.5%")]
    [TestCase(0, 201, "0%")]
    [TestCase(0, 0, "")]
    public void OccupancyDisplaysCompleteOnlyWhenAllEligibleCellsAreCaptured(int captured, int eligible, string expected)
    {
        _hud = new GameObject("Occupancy header QA", typeof(RectTransform));
        _hud.SetActive(false);
        var header = _hud.AddComponent<CombatHudHeader>();
        var clock = new GameObject("Clock", typeof(RectTransform), typeof(TMPro.TextMeshProUGUI));
        var occupancy = new GameObject("Occupancy", typeof(RectTransform), typeof(TMPro.TextMeshProUGUI));
        clock.transform.SetParent(_hud.transform, false);
        occupancy.transform.SetParent(_hud.transform, false);
        header.ClockLabel = clock.GetComponent<TMPro.TMP_Text>();
        header.OccupancyLabel = occupancy.GetComponent<TMPro.TMP_Text>();

        header.SetConfirmedOccupancy(captured, eligible);

        Assert.That(header.OccupancyLabel.text, Is.EqualTo(expected));
        Assert.That(header.OccupancyLabel.gameObject.activeSelf, Is.EqualTo(eligible > 0));
    }

    [UnityTearDown]
    public IEnumerator CleanUp()
    {
        if (_mouse != null && _mouse.added) InputSystem.RemoveDevice(_mouse);
        if (_testInputSettings != null)
        {
            InputSystem.settings = _originalInputSettings;
            Object.DestroyImmediate(_testInputSettings);
        }
        foreach (var device in _mutedPointers) if (device.added && !device.enabled) InputSystem.EnableDevice(device);
        _mutedPointers.Clear();
        if (_hud != null) Object.DestroyImmediate(_hud);
        if (_appCanvas != null) Object.DestroyImmediate(_appCanvas);
        if (_player != null) Object.DestroyImmediate(_player);
        if (_events != null) Object.DestroyImmediate(_events);
        if (_camera != null) Object.DestroyImmediate(_camera);
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator PortalShieldUsesBlueHealthBarSegmentAndUpdatesWithoutHealthLoss()
    {
        yield return new EnterPlayMode();
        _player=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab"),new Vector3(10000,10000),Quaternion.identity);
        _player.GetComponent<PlayerInputHandler>().enabled=false;
        var clock=new PlayerAutomaticRecoveryTests.Clock();
        TeamHJD.Game.Presentation.Scene.FieldSimulationActor.Attach(_player,clock);
        _hud=Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/InitialStagePlayerHUD.prefab"));
        _hud.GetComponent<InitialStagePlayerHUD>().enabled=false;
        _hud.GetComponent<Canvas>().enabled=true;
        var vitals=_hud.GetComponent<StagePlayerVitalsView>();var health=_player.GetComponent<PlayerInfo>();vitals.BindPlayer(health);
        var bar=_hud.GetComponentsInChildren<CombatVitalsGroup>(true).Single(group=>!group.RightEdge).Primary;
        var portal=_player.GetComponent<PlayerPortalSkill>();
        var grant=typeof(PlayerPortalSkill).GetMethod("GrantArrivalShield",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
        Assert.That(bar.ShieldFill,Is.Not.Null);Assert.That(_player.transform.Find("Portal Arrival Shield"),Is.Null);
        grant.Invoke(portal,null);
        yield return Until(()=>bar.Shield==20);
        Assert.That(bar.Current,Is.EqualTo(400));Assert.That(bar.Maximum,Is.EqualTo(400));
        Assert.That(bar.ShieldFill.enabled,Is.True);Assert.That(bar.ShieldFill.color.b,Is.GreaterThan(bar.ShieldFill.color.r));
        Assert.That(bar.Fill.fillAmount,Is.EqualTo(400f/420).Within(.001));Assert.That(bar.ShieldFill.fillAmount,Is.EqualTo(1));
        Assert.That(bar.ShieldFill.transform.GetSiblingIndex(),Is.LessThan(bar.Fill.transform.GetSiblingIndex()));
        health.ApplyDamage(7);yield return Until(()=>bar.Shield==13);
        Assert.That(bar.Current,Is.EqualTo(400));
        health.ApplyDamage(20);yield return Until(()=>bar.Shield==0&&bar.Current==393);
        Assert.That(bar.ShieldFill.enabled,Is.False);
        grant.Invoke(portal,null);Assert.That(portal.ShieldHealth,Is.Zero);
        clock.Now=15;grant.Invoke(portal,null);yield return Until(()=>bar.Shield==20);
        clock.Now=17.01;yield return Until(()=>bar.Shield==0);
        Assert.That(bar.ShieldFill.enabled,Is.False);vitals.Unbind();Assert.That(bar.Shield,Is.Zero);
    }

    [UnityTest]
    public IEnumerator CryoMagazineDockUpdatesPercentageOnActualHudFrames()
    {
        yield return new EnterPlayMode();
        _player = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab"),
            new Vector3(10000, 10000), Quaternion.identity);
        _player.GetComponent<PlayerInputHandler>().enabled = false;
        _player.GetComponent<PlayerAttack>().enabled = false;
        _hud = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/PlayerSkillHUD.prefab"));
        _hud.GetComponent<PlayerSkillHudSceneBinding>().enabled = false;
        var hud = _hud.GetComponent<PlayerSkillHud>();
        Assert.That(_player.GetComponent<PlayerSkillController>().BindHud(hud), Is.True);
        var selection = _player.GetComponent<PlayerWeaponSelection>();
        var view = _hud.GetComponentInChildren<CombatPlayerIndicators>(true);
        Assert.That(view.isActiveAndEnabled, Is.True);
        Assert.That(_hud.GetComponentInChildren<PlayerWeaponAmmoView>(true).enabled, Is.False,
            "HUD v6 uses CombatPlayerIndicators; the old ammo view must stay disabled.");
        yield return Until(() => view.WeaponHud.Owner == selection);
        Assert.That(selection.TrySelectWeapon(WeaponType.CryoBlaster), Is.True);
        yield return Until(() => view.RoundCount.GetParsedText() == "100%");
        Assert.That(view.AmmoGroup.alpha, Is.EqualTo(1));
        Assert.That(view.RoundCount.gameObject.activeInHierarchy, Is.True);
        Assert.That(selection.TrySelectWeapon(WeaponType.DefaultGun), Is.True);
        yield return Until(() => view.RoundCount.GetParsedText() == "15 / 15");
        Assert.That(selection.TrySelectWeapon(WeaponType.CryoBlaster), Is.True);
        yield return Until(() => view.RoundCount.GetParsedText() == "100%");
        var ammo = _player.GetComponent<PlayerWeaponAmmo>();
        Assert.That(ammo.CurrentCapacity, Is.EqualTo(30));
        Assert.That(ammo.CurrentRounds, Is.EqualTo(30));
        typeof(PlayerWeaponAmmo).GetMethod("TryConsumeRound", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
            .Invoke(ammo, new object[] { WeaponType.CryoBlaster });
        yield return Until(() => view.RoundCount.GetParsedText() == "97%");
        Assert.That(view.DisplayedRounds, Is.EqualTo(29));
    }

    [Test]
    public void RebuildingMagazinePreservesOneNumericTray()
    {
        var root = PrefabUtility.LoadPrefabContents("Assets/Prefabs/UI/PlayerSkillHUD.prefab");
        var flags = System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
        var builder = System.AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("HudV6PrefabSetup")).First(t => t != null);
        var dock = System.AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType("HudAmmoDockSetup")).First(t => t != null);
        var field = builder.GetField("S", flags); var previous = field.GetValue(null);
        try
        {
            var view = root.GetComponentInChildren<CombatPlayerIndicators>(true);
            var tray = view.AmmoRoot; var count = view.RoundCount;
            field.SetValue(null, view.Style);
            builder.GetMethod("HideGraphics", flags).Invoke(null, new object[] { root.GetComponentInChildren<PlayerWeaponHud>(true).transform });
            builder.GetMethod("ConfigureIndicators", flags).Invoke(null, new object[] { root, root.GetComponent<PlayerSkillHud>(), root.GetComponentInChildren<PlayerWeaponHud>(true), (RectTransform)root.transform });
            dock.GetMethod("Apply", flags).Invoke(null, new object[] { root, view.Style });
            dock.GetMethod("Apply", flags).Invoke(null, new object[] { root, view.Style });
            Assert.That(view.AmmoRoot, Is.SameAs(tray));
            Assert.That(view.RoundCount, Is.SameAs(count));
            Assert.That(tray.parent.Cast<Transform>().Count(t => t.name == "Ammo"), Is.EqualTo(1));
            Assert.That(tray.GetComponentsInChildren<Transform>(true).Any(t => t.name.StartsWith("Bullet ") || t.name.StartsWith("Spent Round ")), Is.False);
            Assert.That(view.RoundCount.enabled && view.InfiniteLabel.enabled, Is.True);
            Assert.That(view.ReloadArrows.GetComponentInChildren<CombatHudSymbol>(true).enabled, Is.True);
            var stack = root.GetComponentInChildren<CombatWeaponStack>(true);
            Assert.That(stack.NumberLabels.All(t => t.enabled) && stack.NumberButtons.All(b => b.targetGraphic.enabled), Is.True);
            Assert.That(stack.NameLabel.enabled, Is.True);
        }
        finally { field.SetValue(null, previous); PrefabUtility.UnloadPrefabContents(root); }
    }

    [Test]
    public void AuthoredWeaponButtonsHaveRaycastSurfacesAndNoLegacyBackdrop()
    {
        var root = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/PlayerSkillHUD.prefab");
        var weapons = root.GetComponentInChildren<PlayerWeaponHud>(true);
        foreach (var symbol in root.GetComponentsInChildren<CombatHudSymbol>(true))
            Assert.That(symbol.GetComponent<CanvasRenderer>(), Is.Not.Null, "Vector symbols require an authored renderer.");
        Assert.That(root.GetComponent<CombatHudIntro>().MaterialTemplate.shader.isSupported, Is.True);
        var strip = root.GetComponentInChildren<CombatWeaponStack>(true);
        var magazine = root.GetComponentInChildren<CombatPlayerIndicators>(true);
        Assert.That(magazine.AmmoRoot.parent, Is.SameAs(strip.PanelRect), "Magazine must inherit the weapon panel's fold and scale.");
        Assert.That(root.GetComponent<CombatHudScaleBinding>().Elements.Any(e => e.Target == magazine.AmmoRoot), Is.False,
            "An already parented magazine must not receive HUD scaling twice.");
        Assert.That(strip.PanelRect.Find("Surface").GetComponent<Image>().raycastTarget, Is.True, "The magazine background must block shooting through UI.");
        Assert.That(magazine.AmmoRoot.anchoredPosition.x - magazine.AmmoRoot.rect.width * .5f,
            Is.GreaterThan(((RectTransform)strip.Slots[0].transform).rect.width));
        Assert.That(magazine.RoundCount.raycastTarget, Is.False);
        Assert.That(magazine.ReloadArrows.GetComponentsInChildren<CombatHudSymbol>(true).Length, Is.EqualTo(1));
        Assert.That(strip.NameGroup.blocksRaycasts, Is.False);
        // 동적 폰트는 앞선 검사에서 생성된 atlas 캐시 대신 실제 글리프 생성 가능성을 확인합니다.
        Assert.That(string.Concat(strip.WeaponNames).All(c => strip.NameLabel.font.HasCharacter(c, true, true)), Is.True);
        var cursor = root.GetComponent<CombatFieldCursor>().ViewPrefab;
        Assert.That(cursor.GetComponent<GraphicRaycaster>(), Is.Null, "The cursor cannot intercept field clicks.");
        Assert.That(cursor.GetComponentsInChildren<Graphic>(true).All(g => !g.raycastTarget), Is.True);
        Assert.That(strip.NumberButtons.Length, Is.EqualTo(4));
        Assert.That(strip.NumberButtons.All(b => b.navigation.mode == Navigation.Mode.None), Is.True,
            "World movement keys must not navigate the weapon number strip.");
        foreach (var graphic in weapons.GetComponents<Graphic>()) Assert.That(graphic.enabled, Is.False);
        foreach (var slot in weapons.GetComponentsInChildren<PlayerWeaponSlotView>(true))
        {
            var target = slot.GetComponent<Button>().targetGraphic;
            Assert.That(target.enabled && target.raycastTarget, Is.True, slot.name);
            Assert.That(slot.GetComponent<CanvasGroup>(), Is.Not.Null);
        }
        var picker = root.GetComponentInChildren<CombatSkillPicker>(true);
        Assert.That(picker.Cards.Length, Is.EqualTo(4));
        Assert.That(picker.Cards.All(card => card.Face.raycastTarget && !card.Edge.raycastTarget), Is.True);
        Assert.That(picker.EmptySlotArrows.All(arrow => !arrow.raycastTarget), Is.True);
        foreach (var slot in root.GetComponentsInChildren<CombatSkillSlotFeedback>(true))
        {
            var mask = slot.GetComponentsInChildren<Mask>(true).Single(m => m.name == "Whole Slot Cooldown");
            var fill = mask.GetComponentsInChildren<Image>(true).Single(i => i.transform != mask.transform);
            Assert.That(mask.showMaskGraphic, Is.False);
            Assert.That(mask.graphic, Is.TypeOf<CombatHudShape>(), "Soft sprite shadows must not expand the cooldown stencil into a rectangle.");
            Assert.That(((RectTransform)mask.transform).anchorMin, Is.EqualTo(Vector2.zero));
            Assert.That(((RectTransform)mask.transform).anchorMax, Is.EqualTo(Vector2.one));
            Assert.That(slot.Overlay.raycastTarget, Is.False);
            Assert.That(fill.sprite, Is.Not.Null);
            Assert.That(fill.type, Is.EqualTo(Image.Type.Filled));
            Assert.That(fill.rectTransform.anchorMin, Is.EqualTo(Vector2.zero));
            Assert.That(fill.rectTransform.anchorMax, Is.EqualTo(Vector2.one));
            Assert.That(fill.rectTransform.sizeDelta, Is.EqualTo(Vector2.zero), "Cooldown must span the entire card, not its artwork inset.");
        }
    }

    [UnityTest]
    public IEnumerator SkillDockAndCarouselPreserveWeaponHudAndLoadout()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        // 도메인 재로드 뒤 새 iterator에서 캡처를 만듭니다. 재로드 전 display-class를 이어 쓰지 않습니다.
        yield return ExercisePresentation();
    }

    private IEnumerator ExercisePresentation()
    {
        _originalInputSettings = InputSystem.settings;
        _testInputSettings = Object.Instantiate(_originalInputSettings);
        // Batch Mode has no focused Game view. Give the test's virtual devices the player input buffer.
        _testInputSettings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        _testInputSettings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        InputSystem.settings = _testInputSettings;
        _mouse = InputSystem.AddDevice<Mouse>();
        // This automated fixture owns one pointer. Desktop activity must not replace it mid-hover.
        foreach (var pointer in InputSystem.devices.OfType<Mouse>().Where(m => m != _mouse && m.enabled).ToArray())
        { _mutedPointers.Add(pointer); InputSystem.DisableDevice(pointer); }
        _camera = new GameObject("HUD test camera", typeof(Camera));
        _camera.tag = "MainCamera";
        _camera.transform.position = new Vector3(10000, 10000, -10);
        _camera.GetComponent<Camera>().orthographic = true;
        _events = new GameObject("HUD test EventSystem", typeof(EventSystem), typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));
        _player = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab"),
            new Vector3(10000, 10000), Quaternion.identity);
        _player.GetComponent<PlayerInputHandler>().enabled = false;
        _hud = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/PlayerSkillHUD.prefab"));
        _hud.GetComponent<PlayerSkillHudSceneBinding>().enabled = false;
        var hud = _hud.GetComponent<PlayerSkillHud>();
        _appCanvas = Object.Instantiate(Resources.Load<AppScreenStyle>("Core/AppScreenStyle").CanvasPrefab).gameObject;
        var alerts = _hud.GetComponent<CombatHudAlertLayout>();
        alerts.View = _appCanvas.GetComponent<AppScreenCanvasView>().Alerts;
        var owner = _player.GetComponent<PlayerSkillController>();
        // Presentation exercises the four authored skills after normal research unlocks.
        PlayerSkillResearchTestHub.GrantCombatTokens(_player.GetComponent<PlayerSkillResearch>(),3);
        var research = _player.GetComponent<PlayerSkillResearch>();
        foreach(var id in new[]{PlayerSkillId.PlayerTurret,PlayerSkillId.EnergyBarrier,PlayerSkillId.LureBeacon})
        {
            Assert.That(research.TryUnlock(id), Is.True);
            Assert.That(PlayerSkillResearchTestHub.Assign(research,(int)id-1,id), Is.True);
        }
        Assert.That(owner.BindHud(hud), Is.True);
        Assert.That(owner.TryEquip(0, PlayerSkillId.Bomb), Is.True);
        Assert.That(owner.TryEquip(1, PlayerSkillId.EnergyBarrier), Is.True);
        var picker = hud.CombatPicker;
        var selection = _player.GetComponent<PlayerWeaponSelection>();
        var weapons = _hud.GetComponentInChildren<PlayerWeaponHud>();
        yield return Until(() => weapons.Owner == selection);
        yield return Until(() => _hud.GetComponent<CombatHudIntro>().Completed, timeout: 6);
        var magazine = _hud.GetComponentInChildren<CombatPlayerIndicators>(true);
        yield return Until(() => magazine.DisplayedRounds == 15);
        Vector2 magazineHome = magazine.AmmoRoot.anchoredPosition;
        var attack = _player.GetComponent<PlayerAttack>();
        Assert.That(attack.TryFire(), Is.True);
        Assert.That(magazine.ShotPulse, Is.GreaterThan(.99f), "Feedback comes from the accepted shot, not a weapon's lower capacity.");
        Assert.That(attack.TryFire(), Is.False, "A second request during shot cooldown is not another shot.");
        yield return Until(() => magazine.DisplayedRounds == 14);
        Assert.That(magazine.RoundCount.text, Does.StartWith("14<size="));
        // 이 탄약 표시 fixture는 기본총·스나이퍼 장착 상태를 사용합니다.
        _player.GetComponent<PlayerArmory>().State.Equip(1, WeaponType.Sniper);
        Assert.That(selection.TrySelectWeapon(WeaponType.Sniper), Is.True);
        Assert.That(magazine.ShotPulse, Is.Zero, "Switching 14→5 rounds must not simulate firing.");
        yield return Until(() => magazine.DisplayedRounds == 5);
        Assert.That(magazine.RoundCount.text, Does.StartWith("5<size="));
        Assert.That(selection.TrySelectWeapon(WeaponType.Spanner), Is.True);
        yield return Until(() => magazine.InfiniteLabel.gameObject.activeSelf);
        Assert.That(magazine.ReloadVisible, Is.False);
        Assert.That(magazine.RoundCount.gameObject.activeSelf, Is.False);
        Assert.That(selection.TrySelectWeapon(WeaponType.DefaultGun), Is.True);
        yield return Until(() => magazine.DisplayedRounds == 14);
        _player.transform.position += Vector3.right * 8;
        _camera.transform.position += Vector3.right * 8;
        yield return null;
        Assert.That(magazine.AmmoRoot.anchoredPosition, Is.EqualTo(magazineHome), "The magazine must not follow the Player or camera.");
        var stack = _hud.GetComponentInChildren<CombatWeaponStack>(true);
        foreach (var button in stack.NumberButtons)
        {
            var hits = new List<RaycastResult>();
            Vector2 point = RectTransformUtility.WorldToScreenPoint(null, button.transform.position);
            EventSystem.current.RaycastAll(new PointerEventData(EventSystem.current) { position = point }, hits);
            Assert.That(hits[0].gameObject.GetComponentInParent<Button>(), Is.SameAs(button), "The selected gun must not cover number clicks.");
        }
        var binding = _hud.GetComponent<CombatHudScaleBinding>(); float originalScale = binding.CurrentScale;
        var settings = new UiDisplaySettings(false); settings.SetHudScale(1.1f); binding.BindUiDisplaySettings(settings);
        Canvas.ForceUpdateCanvases();
        yield return null;
        var left = ScreenRect(hud.SlotRect(0));
        var second = ScreenRect(hud.SlotRect(1));
        Assert.That(left.center.x, Is.EqualTo(second.center.x).Within(1));
        Assert.That(left.yMin, Is.GreaterThan(second.yMax));
        Assert.That(second.yMin, Is.GreaterThan(ScreenRect(stack.PanelRect).yMax));
        settings.SkillDock = SkillDockPosition.Center;
        yield return Until(() => ScreenRect(hud.SlotRect(0)).xMin > left.xMax);
        var center = ScreenRect(hud.SlotRect(0));
        Assert.That(center.center.x, Is.GreaterThan(left.center.x));
        Assert.That(center.center.y, Is.EqualTo(ScreenRect(hud.SlotRect(1)).center.y).Within(1));
        settings.SkillDock = SkillDockPosition.Right;
        yield return Until(() => ScreenRect(hud.SlotRect(0)).xMin > center.xMax);
        Assert.That(ScreenRect(hud.SlotRect(0)).center.x, Is.GreaterThan(center.center.x));
        Assert.That(ScreenRect(hud.SlotRect(1)).xMax, Is.LessThan(Screen.width));
        owner.ClearSelection();
        foreach (var dock in new[] { SkillDockPosition.Right, SkillDockPosition.Center, SkillDockPosition.Left })
        {
            settings.SkillDock = dock;
            var expectedSide = dock == SkillDockPosition.Right ? Vector2.left : dock == SkillDockPosition.Left ? Vector2.right : Vector2.up;
            yield return Until(() => picker.EmptySlotArrows.All(arrow => arrow.enabled &&
                arrow.rectTransform.anchorMin == (Vector2.one + expectedSide) * .5f));
            for (int slot = 0; slot < 2; slot++)
            {
                var arrow = picker.EmptySlotArrows[slot];
                var hint = ScreenRect(arrow.rectTransform);
                var card = ScreenRect(hud.SlotRect(slot));
                Assert.That(hint.Overlaps(card) || hint.Overlaps(ScreenRect(hud.SlotRect(1 - slot))), Is.False);
                Assert.That(Vector2.Dot(hint.center - card.center, expectedSide), Is.GreaterThan(0));
                Assert.That(Vector2.Dot(arrow.rectTransform.localRotation * Vector2.down, -expectedSide), Is.EqualTo(1).Within(.01f));
            }
        }
        settings.SetHudScale(originalScale);
        int attempts = 0;
        System.Action<int, PlayerSkillId, bool> attempted = (slot, id, accepted) =>
        { Assert.That(slot, Is.Zero); Assert.That(id, Is.EqualTo(PlayerSkillId.None)); Assert.That(accepted, Is.False); attempts++; };
        owner.SlotUseAttempted += attempted;
        Assert.That(owner.TryUseSlot(-1), Is.False);
        _player.GetComponent<PlayerControlState>().SetInputBlocked(true);
        Assert.That(owner.TryUseSlot(0), Is.False);
        Assert.That(attempts, Is.Zero, "Blocked input must neither flash a slot nor produce an unassigned alert.");
        _player.GetComponent<PlayerControlState>().SetInputBlocked(false);
        Assert.That(owner.TryUseSlot(0), Is.False);
        Assert.That(attempts, Is.EqualTo(1));
        var qView = (PlayerSkillSlotView)new SerializedObject(hud).FindProperty("_qSlot").objectReferenceValue;
        var qFeedback = qView.GetComponent<CombatSkillSlotFeedback>();
        Assert.That(qFeedback.Overlay.color.a, Is.GreaterThan(0));
        yield return null;
        yield return Until(() => qFeedback.Overlay.color.a < .001f);
        Assert.That(qFeedback.transform.localScale.x, Is.EqualTo(1).Within(.001f));
        alerts.RefreshLayout();
        Assert.That(ScreenRect((RectTransform)alerts.View.transform).Overlaps(ScreenRect(picker.CompactRect)), Is.False);
        owner.SlotUseAttempted -= attempted;
        owner.TryEquip(0, PlayerSkillId.Bomb); owner.TryEquip(1, PlayerSkillId.EnergyBarrier);
        yield return null; // indicators follows the weapon owner in its later presentation pass.
        var popups = Object.FindObjectsByType<CombatExperiencePopup>(FindObjectsInactive.Include, FindObjectsSortMode.None);
        Assert.That(popups.Length, Is.EqualTo(4));
        Assert.That(popups.Any(p => p.gameObject.activeSelf), Is.False);
        Assert.That(_player.GetComponent<PlayerExperience>().AddExperience(10), Is.True);
        Assert.That(popups.Count(p => p.gameObject.activeSelf), Is.EqualTo(1));
        var gained = popups.Single(p => p.gameObject.activeSelf);
        Assert.That(gained.Label.text, Is.EqualTo("+10 XP"));
        Assert.That(gained.GetComponent<Canvas>().renderMode, Is.EqualTo(RenderMode.WorldSpace));
        yield return Until(() => popups.All(p => !p.gameObject.activeSelf));

        var outside = new Vector2(Screen.width * .5f, Screen.height * .8f);
        MovePointer(outside);
        yield return null;
        var q = ScreenRect(hud.SlotRect(0)).center;
        MovePointer(q);
        yield return Until(() => picker.EditingSlot == 0 && picker.Reveal > .99f);
        Assert.That(picker.FocusedSkill, Is.EqualTo(PlayerSkillId.Bomb));
        Assert.That(picker.PointerHint, Is.EqualTo(CombatSkillPicker.PointerMode.Choose));
        Assert.That(picker.TooltipRect.Find("Skill Controls")?.gameObject.activeSelf, Is.Not.True);
        VerifyCarouselGap();
        SendPointer(q, scroll: -120);
        yield return Until(() => picker.FocusedSkill == PlayerSkillId.PlayerTurret);
        Assert.That(picker.TooltipTitle.text, Is.EqualTo(PlayerSkillDescriptions.Name(PlayerSkillId.PlayerTurret)));
        Assert.That(picker.WheelPulse, Is.GreaterThan(0));
        yield return new WaitForSecondsRealtime(picker.Style.HoverSeconds + .02f);
        VerifyCarouselGap();
        Assert.That(owner.Loadout.Q, Is.EqualTo(PlayerSkillId.Bomb));
        MovePointer(ScreenRect(picker.TooltipRect).center);
        yield return Until(() => picker.PointerHint == CombatSkillPicker.PointerMode.Browse);
        SendPointer(outside, buttons: 1);
        yield return Until(() => picker.EditingSlot < 0);
        Assert.That(picker.PointerHint, Is.EqualTo(CombatSkillPicker.PointerMode.None));
        Assert.That(GameInput.PrimaryPointerWasConsumed, Is.True);
        Assert.That(owner.Loadout.Q, Is.EqualTo(PlayerSkillId.Bomb));
        MovePointer(outside);
        yield return null;

        settings.SkillInput = SkillPickerInput.ClickThenScroll;
        MovePointer(q);
        yield return Until(() => picker.PointerHint == CombatSkillPicker.PointerMode.Open);
        Assert.That(picker.EditingSlot, Is.EqualTo(-1));
        SendPointer(q, buttons: 1);
        yield return Until(() => picker.EditingSlot == 0);
        Assert.That(owner.Loadout.Q, Is.EqualTo(PlayerSkillId.Bomb));
        MovePointer(q);
        yield return null;
        SendPointer(q, scroll: -120);
        yield return Until(() => picker.FocusedSkill == PlayerSkillId.PlayerTurret);
        SendPointer(q, buttons: 1);
        yield return Until(() => owner.Loadout.Q == PlayerSkillId.PlayerTurret);
        Assert.That(owner.Loadout.E, Is.EqualTo(PlayerSkillId.EnergyBarrier));
        Assert.That(qFeedback.Overlay.color.a, Is.GreaterThan(0));
        MovePointer(q);
        yield return null;
        SendPointer(q, buttons: 2);
        yield return Until(() => owner.Loadout.Q == PlayerSkillId.None);
        Assert.That(owner.Loadout.E, Is.EqualTo(PlayerSkillId.EnergyBarrier));
        Assert.That(picker.EmptySlotArrows[0].enabled, Is.False);
        Assert.That(owner.TryUseSlot(0), Is.False);
        yield return Until(() => picker.EmptySlotArrows[0].enabled);
        Assert.That(ScreenRect(picker.EmptySlotArrows[0].rectTransform).xMin, Is.GreaterThan(ScreenRect(hud.SlotRect(0)).xMax));

        MovePointer(outside);
        yield return null;
        using (HudPresentationVisibility.Suppress())
        {
            MovePointer(q);
            yield return Until(() => picker.CompactGroup.alpha == 0);
            Assert.That(picker.CompactGroup.alpha, Is.Zero);
        }
        yield return null;
        Assert.That(picker.EditingSlot, Is.EqualTo(-1));
        hud.Unbind();
        alerts.RefreshLayout();
        Assert.That(((RectTransform)alerts.View.transform).anchoredPosition.y, Is.EqualTo(alerts.View.DefaultBottom).Within(.001f));
        Assert.That(picker.PickerGroup.alpha + picker.TooltipGroup.alpha, Is.Zero);

        void VerifyCarouselGap()
        {
            var candidates = picker.Cards.Where(card => card.Rect.gameObject.activeSelf).Select(card => ScreenRect(card.Rect)).ToArray();
            float expected = 12 * hud.GetComponent<Canvas>().scaleFactor;
            Assert.That(candidates.Min(card => card.xMin) - ScreenRect(hud.SlotRect(0)).xMax, Is.EqualTo(expected).Within(2));
            Assert.That(ScreenRect(picker.TooltipRect).xMin - candidates.Max(card => card.xMax), Is.EqualTo(expected).Within(2));
        }
    }

    private void MovePointer(Vector2 point) => SendPointer(point);
    private void SendPointer(Vector2 point, ushort buttons = 0, float scroll = 0)
    {
        _mouse.MakeCurrent();
        InputSystem.QueueStateEvent(_mouse, new MouseState { position = point, buttons = buttons, scroll = new Vector2(0, scroll) });
    }
    private static Rect ScreenRect(RectTransform rect)
    {
        var corners = new Vector3[4]; rect.GetWorldCorners(corners);
        Vector2 a = RectTransformUtility.WorldToScreenPoint(null, corners[0]);
        Vector2 b = RectTransformUtility.WorldToScreenPoint(null, corners[2]);
        return Rect.MinMaxRect(a.x, a.y, b.x, b.y);
    }
    private static IEnumerator Until(System.Func<bool> condition, [System.Runtime.CompilerServices.CallerLineNumber] int line = 0, float timeout = 2)
    {
        float deadline = Time.realtimeSinceStartup + timeout;
        while (!condition() && Time.realtimeSinceStartup < deadline) yield return null;
        var picker = Object.FindAnyObjectByType<CombatSkillPicker>();
        Vector2 local = default;
        if (picker != null)
            RectTransformUtility.ScreenPointToLocalPointInRectangle(picker.CanvasRect, GameInput.PointerPosition, null, out local);
        Assert.That(condition(), Is.True, $"HUD transition/source at line {line} did not settle within {timeout} seconds. " +
            $"Screen={Screen.width}x{Screen.height}, pointer={GameInput.PointerPosition}, reveal={picker?.Reveal}, " +
            $"visible={picker?.Hud?.AreCombatControlsVisible}, prepare={picker?.Hud?.Owner?.CanPrepare}, selectingTurret={picker?.Hud?.Owner?.IsSelectingTurret}, " +
            $"canvas={picker?.CanvasRect.rect}, localPointer={local}, pickerScale={picker?.PickerRect.localScale}.");
    }
}
