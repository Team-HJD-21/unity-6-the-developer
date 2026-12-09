using System.Collections;
using System.Linq;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Presentation;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;

public sealed class CommonUiSettingsTests
{
    private const string Key = "CBC.UI.HudScale";
    private GameObject _canvas;
    private SettingsScreenPresenter _presenter;
    private bool _hadPreference;
    private float _oldPreference;
    private readonly System.Collections.Generic.Dictionary<string, int> _oldSkillPreferences = new();
    private readonly System.Collections.Generic.Dictionary<string, float> _oldVolumes = new();

    [TestCase(.5f, UiDisplaySettings.MinimumScale)] [TestCase(2f, UiDisplaySettings.MaximumScale)] [TestCase(.856f, .86f)]
    public void ScaleIsFiniteClampedAndQuantized(float value, float expected)
    {
        var settings = new UiDisplaySettings(false);
        int changed = 0; settings.Changed += _ => changed++;
        settings.SetHudScale(value); settings.SetHudScale(expected);
        Assert.That(settings.HudScale, Is.EqualTo(expected).Within(.0001f));
        Assert.That(changed, Is.EqualTo(1));
        settings.SetHudScale(float.NaN);
        Assert.That(settings.HudScale, Is.EqualTo(UiDisplaySettings.DefaultScale));
    }

    [Test]
    public void SettingsBackReleasesOnlyItsLeaseAndLoadingRejectsSettings()
    {
        using var input = new InputLockService();
        using var unrelated = input.Acquire("unrelated");
        using var screens = new ScreenManager(input);
        screens.SetPresenterFactory(_ => new EmptyPresenter());
        var menu = screens.ShowMenu(); var settings = screens.ShowSettings();
        Assert.That(settings, Is.SameAs(screens.ShowSettings()));
        Assert.That(screens.Count, Is.EqualTo(2));
        Assert.That(screens.Back(), Is.True); Assert.That(screens.Top, Is.SameAs(menu));
        Assert.That(input.IsBlocked, Is.True);
        screens.ShowLoading(); Assert.That(screens.ShowSettings(), Is.Null);
        screens.Dispose(); Assert.That(input.IsBlocked, Is.True);
        unrelated.Dispose(); Assert.That(input.IsBlocked, Is.False);
    }

    [Test]
    public void CommonPrefabsAreAuthoredAndDoNotIncludeFillerInstructions()
    {
        var style = Resources.Load<AppScreenStyle>("Core/AppScreenStyle");
        Assert.That(style.HasAuthoredViews, Is.True);
        Assert.That(style.SettingsPrefab.HudScale.wholeNumbers, Is.True);
        Assert.That(style.SettingsPrefab.HudScale.minValue, Is.EqualTo(UiDisplaySettings.MinimumScale * 100));
        Assert.That(style.SettingsPrefab.HudScale.maxValue, Is.EqualTo(UiDisplaySettings.MaximumScale * 100));
        foreach (var panel in new[] { style.MenuPrefab, style.SettingsPrefab, style.ResultPrefab })
        {
            var opaque = panel.Panel.Find("Opaque Interior").GetComponent<Image>();
            Assert.That(opaque.sprite, Is.Null, "단색 차폐에 투명 여백 스프라이트를 늘리지 않습니다.");
            Assert.That(opaque.color.a, Is.EqualTo(1));
            Assert.That(panel.GetComponentsInChildren<TMPro.TMP_Text>(true).Any(t => t.text.Contains("메뉴를 닫") || t.text.Contains("TIP")), Is.False);
        }
    }

    [UnityTest]
    public IEnumerator PreviewCancelApplyAndDefaultUseOneTransaction()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        yield return ExerciseSettings();
    }

    [UnityTest]
    public IEnumerator SettingsGroupsKeepMapValuesAndKeyboardFocusInSync()
    {
        EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        yield return new EnterPlayMode();
        yield return ExerciseSettingsGroups();
    }

    private IEnumerator ExerciseSettingsGroups()
    {
        _hadPreference = PlayerPrefs.HasKey(Key);
        _oldPreference = PlayerPrefs.GetFloat(Key);
        var style = Resources.Load<AppScreenStyle>("Core/AppScreenStyle");
        _canvas = Object.Instantiate(style.CanvasPrefab).gameObject;
        var parent = _canvas.GetComponent<AppScreenCanvasView>().Screens;
        var settings = new UiDisplaySettings(false);
        var audio = new GameAudioSettings(false);
        _presenter = new SettingsScreenPresenter(parent, style.SettingsPrefab, settings,
            () => _presenter.Dispose(), () => { }, audio);
        _presenter.SetFocused(true);
        yield return null;
        var view = _canvas.GetComponentInChildren<AppSettingsView>();
        var general = view.Panel.Find("General settings");
        var gameplay = view.Panel.Find("Gameplay settings");
        var audioPage = view.Panel.Find("Audio settings");

        Button FindButton(string name) => view.Panel.GetComponentsInChildren<Button>(true).Single(b => b.name == name);
        string Value(Button button) => button.GetComponentsInChildren<TMP_Text>(true).Last().text;
        void MoveFocus(MoveDirection direction) => ExecuteEvents.Execute(EventSystem.current.currentSelectedGameObject,
            new AxisEventData(EventSystem.current) { moveDir = direction }, ExecuteEvents.moveHandler);
        void Submit() => ExecuteEvents.Execute(EventSystem.current.currentSelectedGameObject,
            new BaseEventData(EventSystem.current), ExecuteEvents.submitHandler);
        void AssertAudioRow(string name, Slider slider, TMP_Text value, Button mute)
        {
            Bounds BoundsOf(Transform control) => RectTransformUtility.CalculateRelativeRectTransformBounds(audioPage, control);
            var labelBounds = BoundsOf(audioPage.Find(name));
            var controlBounds = BoundsOf(slider.transform);
            var valueBounds = BoundsOf(value.rectTransform);
            Assert.That(controlBounds.min.x, Is.GreaterThan(labelBounds.max.x), name);
            Assert.That(valueBounds.min.x, Is.GreaterThan(controlBounds.max.x), name);
            Assert.That(BoundsOf(mute.transform).min.x, Is.GreaterThan(valueBounds.max.x), name);
        }

        var minimap = FindButton("Field minimap");
        var compact = FindButton("Minimap size");
        var overview = FindButton("Tactical overview");
        var territory = FindButton("Territory line");
        var turretInfo = FindButton("Field turret info");
        var alerts = FindButton("Facility alerts");
        var reduceMotion = FindButton("Reduce HUD motion");
        var displayTab = FindButton("일반");
        var gameplayTab = FindButton("Gameplay");
        var audioTab = FindButton("Audio");
        var debugTab = FindButton("Debug");
        Assert.That(gameplay.gameObject.activeSelf, Is.False);
        Assert.That(alerts.transform.parent, Is.SameAs(general));
        Assert.That(compact.transform.parent, Is.SameAs(general));
        Assert.That(minimap.transform.parent, Is.SameAs(general));
        Assert.That(minimap.gameObject.activeInHierarchy, Is.True);
        Assert.That(settings.TurretInfo, Is.EqualTo(FieldTurretInfoMode.Hover));
        Assert.That(settings.FacilityAlerts, Is.EqualTo(FacilityAlertPlacement.ScreenEdge));
        alerts.onClick.Invoke();
        Assert.That(settings.FacilityAlerts, Is.EqualTo(FacilityAlertPlacement.AroundPlayer));
        Assert.That(Value(alerts), Is.EqualTo("플레이어 주변"));
        Assert.That(view.Preview.GetComponentsInChildren<MissionHealthRing>().Length, Is.EqualTo(2));
        reduceMotion.onClick.Invoke();
        Assert.That(settings.ReduceHudMotion, Is.True);
        var skillDock = FindButton("Q/E 위치 가운데");
        var skillInput = FindButton("스킬 교체 클릭 후 휠");
        Assert.That(view.HudScale.navigation.selectOnDown, Is.SameAs(FindButton("Q/E 위치 왼쪽")));
        Assert.That(skillDock.navigation.selectOnRight, Is.SameAs(FindButton("Q/E 위치 오른쪽")));
        Assert.That(skillDock.navigation.selectOnDown, Is.SameAs(minimap));
        skillDock.onClick.Invoke();
        Assert.That(settings.SkillDock, Is.EqualTo(SkillDockPosition.Center));
        Assert.That(((RectTransform)view.Preview.Find("Skill 0")).anchorMin.x, Is.EqualTo(.5f));
        Assert.That(view.Preview.Find("Stage terrain").gameObject.activeSelf, Is.True);
        AssertVitalsPreview();
        view.HudScale.value = 100;
        Assert.That(view.Preview.Find("Stage terrain").gameObject.activeSelf, Is.True);
        Assert.That(view.Preview.Find("Skill 0").localScale.x, Is.EqualTo(1));
        Assert.That(FindButton("Preview field layout").image.sprite.name, Is.EqualTo("selected-key"));
        FindButton("Preview actual size").onClick.Invoke();
        view.HudScale.value = 90;
        Assert.That(view.Preview.Find("Stage terrain").gameObject.activeSelf, Is.False);
        Assert.That(view.Preview.Find("Skill 0").localScale.x, Is.EqualTo(.9f).Within(.001f));
        Assert.That(FindButton("Preview actual size").image.sprite.name, Is.EqualTo("selected-key"));
        AssertVitalsPreview();
        Assert.That(view.HudScale.navigation.selectOnRight, Is.Null, "Left and right should adjust the slider.");
        Assert.That(view.MasterVolume.gameObject.activeInHierarchy, Is.False);

        void AssertVitalsPreview()
        {
            var face = view.Preview.Find("Control Unit/Slide/Vitals preview face");
            Assert.That(face.Find("Vitals emblem plate"), Is.Null);
            Assert.That(face.Find("Vitals emblem"), Is.Not.Null);
            var health = (RectTransform)face.Find("CU health cells");
            var power = (RectTransform)face.Find("CU power cells");
            foreach (var track in new[] { health, power })
            {
                Assert.That(track.localRotation, Is.EqualTo(Quaternion.identity));
                Assert.That(track.rect.width, Is.GreaterThan(track.rect.height * 6));
            }
            var backing = face.Find("Vitals backing").gameObject;
            var value = face.Find("CU power value plate").gameObject;
            Assert.That(value.activeSelf, Is.False);
            ExecuteEvents.Execute(backing, new PointerEventData(EventSystem.current), ExecuteEvents.pointerEnterHandler);
            Assert.That(value.activeSelf, Is.True);
            var label = value.GetComponentInChildren<TMP_Text>();
            label.ForceMeshUpdate();
            Assert.That(label.GetParsedText(), Is.EqualTo("360 / 500"));
            Assert.That(label.rectTransform.localScale, Is.EqualTo(Vector3.one));
            ExecuteEvents.Execute(backing, new PointerEventData(EventSystem.current), ExecuteEvents.pointerExitHandler);
            Assert.That(value.activeSelf, Is.False);
        }
        Assert.That(compact.interactable, Is.True);
        compact.onClick.Invoke();
        Assert.That(settings.CompactMinimap, Is.True);
        Assert.That(Value(compact), Is.EqualTo("작게"));
        Assert.That(Value(minimap), Is.EqualTo("켜짐"));
        Assert.That(view.Preview.Find("Minimap").gameObject.activeInHierarchy, Is.True);
        minimap.onClick.Invoke();
        Assert.That(Value(minimap), Is.EqualTo("꺼짐"));
        Assert.That(view.Preview.Find("Minimap").gameObject.activeInHierarchy, Is.False);
        Assert.That(compact.interactable, Is.False);
        Assert.That(Value(compact), Is.EqualTo("꺼짐"));

        EventSystem.current.SetSelectedGameObject(view.HudScale.gameObject);
        MoveFocus(MoveDirection.Up);
        Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(displayTab.gameObject));
        MoveFocus(MoveDirection.Down);
        Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(gameplayTab.gameObject));
        Submit();
        Assert.That(gameplay.gameObject.activeSelf, Is.True);
        Assert.That(general.gameObject.activeSelf, Is.False);
        Assert.That(gameplayTab.image.sprite.name, Is.EqualTo("selected-key"));
        Assert.That(skillInput.transform.parent, Is.SameAs(gameplay));
        Assert.That(overview.transform.parent, Is.SameAs(gameplay));
        Assert.That(minimap.gameObject.activeInHierarchy, Is.False);
        Assert.That(FindButton("Low facility health").transform.parent, Is.SameAs(gameplay));
        Assert.That(FindButton("Facility hit hold").transform.parent, Is.SameAs(gameplay));
        MoveFocus(MoveDirection.Right);
        Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(FindButton("스킬 교체 바로 휠").gameObject));
        MoveFocus(MoveDirection.Right);
        Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(skillInput.gameObject));
        Submit();
        Assert.That(settings.SkillInput, Is.EqualTo(SkillPickerInput.ClickThenScroll));
        Assert.That(skillInput.navigation.selectOnDown, Is.SameAs(overview));
        turretInfo.onClick.Invoke();
        Assert.That(settings.TurretInfo, Is.EqualTo(FieldTurretInfoMode.OnScreen));
        Assert.That(Value(turretInfo), Is.EqualTo("화면 안"));
        turretInfo.onClick.Invoke();
        Assert.That(settings.TurretInfo, Is.EqualTo(FieldTurretInfoMode.Hidden));
        Assert.That(Value(turretInfo), Is.EqualTo("끄기"));
        Assert.That(overview.navigation.selectOnRight, Is.SameAs(turretInfo));
        territory.onClick.Invoke();
        Assert.That(Value(territory), Is.EqualTo("변화 시"));
        Assert.That(settings.FieldTerritory, Is.EqualTo(TerritoryDisplay.Changes));

        MoveFocus(MoveDirection.Up);
        Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(gameplayTab.gameObject));
        MoveFocus(MoveDirection.Down);
        Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(audioTab.gameObject));
        Submit();
        Assert.That(audioPage.gameObject.activeSelf, Is.True);
        Assert.That(general.gameObject.activeSelf, Is.False);
        Assert.That(gameplay.gameObject.activeSelf, Is.False);
        Assert.That(audioTab.image.sprite.name, Is.EqualTo("selected-key"));
        Canvas.ForceUpdateCanvases();
        AssertAudioRow("Master Volume Label", view.MasterVolume, view.MasterValue, FindButton("Master mute"));
        AssertAudioRow("Music Volume Label", view.MusicVolume, view.MusicValue, FindButton("Music mute"));
        AssertAudioRow("Effects Volume Label", view.EffectsVolume, view.EffectsValue, FindButton("Effects mute"));
        MoveFocus(MoveDirection.Right);
        Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(view.MasterVolume.gameObject));
        Assert.That(view.MasterVolume.transform.parent, Is.SameAs(audioPage));
        Assert.That(view.MasterVolume.handleRect.rect.height, Is.LessThan(view.MasterVolume.GetComponent<RectTransform>().rect.height));
        view.MasterVolume.value = 60;
        MoveFocus(MoveDirection.Right);
        Assert.That(audio.Values.Master, Is.EqualTo(.61f).Within(.001f));
        Assert.That(view.MasterValue.text, Is.EqualTo("61%"));
        MoveFocus(MoveDirection.Down);
        Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(FindButton("Master mute").gameObject));
        Submit();
        Assert.That(audio.Values.MasterOutput, Is.Zero);
        Assert.That(audio.Values.Master, Is.EqualTo(.61f).Within(.001f));
        Assert.That(audio.Values.IsMusicSilent && audio.Values.AreEffectsSilent, Is.True);
        Assert.That(view.MasterVolume.value, Is.EqualTo(61));
        MoveFocus(MoveDirection.Down);
        Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(view.MusicVolume.gameObject));
        FindButton("Music mute").onClick.Invoke();
        Assert.That(audio.Values.MusicMuted, Is.True);
        MoveFocus(MoveDirection.Up);
        MoveFocus(MoveDirection.Up);
        MoveFocus(MoveDirection.Up);
        MoveFocus(MoveDirection.Down);
        Assert.That(EventSystem.current.currentSelectedGameObject, Is.SameAs(debugTab.gameObject));
        Submit();
        Assert.That(general.gameObject.activeSelf, Is.False);
        Assert.That(audioPage.gameObject.activeSelf, Is.False);
        Assert.That(view.Panel.Find("Field Debug settings").gameObject.activeSelf, Is.True);
        Assert.That(FindButton("터렛 자동 활성화").interactable, Is.False);
        Assert.That(FindButton("날씨와 시간 초기화").interactable, Is.False);
        Assert.That(debugTab.image.sprite.name, Is.EqualTo("selected-key"));
        displayTab.onClick.Invoke();
        Assert.That(general.gameObject.activeSelf, Is.True);
        Assert.That(displayTab.image.sprite.name, Is.EqualTo("selected-key"));
        Assert.That(Value(minimap), Is.EqualTo("꺼짐"), "Switching tabs keeps pending preferences.");

        view.Back.onClick.Invoke();
        Assert.That(settings.ShowFieldMinimap, Is.True);
        Assert.That(settings.CompactMinimap, Is.False);
        Assert.That(settings.FieldTerritory, Is.EqualTo(TerritoryDisplay.Always));
        Assert.That(settings.TurretInfo, Is.EqualTo(FieldTurretInfoMode.Hover), "Back restores pending turret label changes.");
        Assert.That(settings.SkillDock, Is.EqualTo(SkillDockPosition.Left));
        Assert.That(settings.SkillInput, Is.EqualTo(SkillPickerInput.Scroll));
        Assert.That(settings.FacilityAlerts, Is.EqualTo(FacilityAlertPlacement.ScreenEdge));
        Assert.That(settings.ReduceHudMotion, Is.False);
        Assert.That(audio.Values.Master, Is.EqualTo(1));
        Assert.That(audio.Values.MasterMuted || audio.Values.MusicMuted || audio.Values.EffectsMuted, Is.False);
    }

    private IEnumerator ExerciseSettings()
    {
        _hadPreference = PlayerPrefs.HasKey(Key); _oldPreference = PlayerPrefs.GetFloat(Key);
        foreach (var key in new[] { "CBC.UI.SkillDock", "CBC.UI.SkillPickerInput", "CBC.UI.FieldMinimap", "CBC.UI.TacticalOverview",
                     "CBC.UI.CompactMinimap", "CBC.UI.FieldTerritory", "CBC.UI.FieldTurretInfo",
                     "CBC.UI.FacilityAlertPlacement", "CBC.UI.ReduceHudMotion",
                     "CBC.UI.LowFacilityHealthPercent", "CBC.UI.FacilityHitHoldSeconds",
                     GameAudioSettings.MasterMuteKey, GameAudioSettings.MusicMuteKey, GameAudioSettings.EffectsMuteKey })
            _oldSkillPreferences[key] = PlayerPrefs.GetInt(key, -1);
        foreach (var key in new[] { GameAudioSettings.MasterKey, GameAudioSettings.MusicKey, GameAudioSettings.EffectsKey })
            _oldVolumes[key] = PlayerPrefs.GetFloat(key, -1);
        var style = Resources.Load<AppScreenStyle>("Core/AppScreenStyle");
        _canvas = Object.Instantiate(style.CanvasPrefab).gameObject;
        var parent = _canvas.GetComponent<AppScreenCanvasView>().Screens;
        var settings = new UiDisplaySettings(false);
        int released = 0;
        System.Action close = () => { _presenter.Dispose(); _presenter = null; };
        _presenter = new SettingsScreenPresenter(parent, style.SettingsPrefab, settings, close, () => released++);
        _presenter.SetFocused(true); yield return null;
        var view = _canvas.GetComponentInChildren<AppSettingsView>();
        view.HudScale.value = 125; Assert.That(settings.HudScale, Is.EqualTo(1.25f));
        Assert.That(view.Preview.Find("Skill 0").localScale.x, Is.EqualTo(1.25f));
        view.Back.onClick.Invoke();
        Assert.That(settings.HudScale, Is.EqualTo(.85f)); Assert.That(released, Is.EqualTo(1));
        yield return new WaitForSecondsRealtime(.25f);
        _presenter = new SettingsScreenPresenter(parent, style.SettingsPrefab, settings, close, () => released++);
        _presenter.SetFocused(true); yield return null;
        view = _canvas.GetComponentInChildren<AppSettingsView>();
        view.HudScale.value = 75;
        Button Option(string name) => view.Panel.GetComponentsInChildren<Button>(true).Single(b => b.name == name);
        Option("Q/E 위치 가운데").onClick.Invoke();
        Option("Facility alerts").onClick.Invoke();
        Option("Reduce HUD motion").onClick.Invoke();
        Option("Gameplay").onClick.Invoke();
        Option("스킬 교체 클릭 후 휠").onClick.Invoke();
        view.Apply.onClick.Invoke();
        Assert.That(settings.HudScale, Is.EqualTo(.75f));
        Assert.That(new UiDisplaySettings().HudScale, Is.EqualTo(.75f));
        Assert.That(new UiDisplaySettings().SkillDock, Is.EqualTo(SkillDockPosition.Center));
        Assert.That(new UiDisplaySettings().SkillInput, Is.EqualTo(SkillPickerInput.ClickThenScroll));
        Assert.That(new UiDisplaySettings().FacilityAlerts, Is.EqualTo(FacilityAlertPlacement.AroundPlayer));
        Assert.That(new UiDisplaySettings().ReduceHudMotion, Is.True);
        yield return new WaitForSecondsRealtime(.25f);
        _presenter = new SettingsScreenPresenter(parent, style.SettingsPrefab, settings, close, () => released++);
        _presenter.SetFocused(true); yield return null;
        view = _canvas.GetComponentInChildren<AppSettingsView>(); view.Defaults.onClick.Invoke();
        Assert.That(settings.HudScale, Is.EqualTo(.85f));
        Assert.That(settings.SkillDock, Is.EqualTo(SkillDockPosition.Left));
        Assert.That(settings.SkillInput, Is.EqualTo(SkillPickerInput.Scroll));
        view.Back.onClick.Invoke();
        Assert.That(settings.SkillDock, Is.EqualTo(SkillDockPosition.Center));
        Assert.That(settings.HudScale, Is.EqualTo(.75f)); Assert.That(released, Is.EqualTo(3));
    }

    [UnityTearDown]
    public IEnumerator Cleanup()
    {
        _presenter?.Dispose(); _presenter = null;
        if (_canvas != null) Object.DestroyImmediate(_canvas);
        if (Application.isPlaying)
        {
            if (_hadPreference) PlayerPrefs.SetFloat(Key, _oldPreference); else PlayerPrefs.DeleteKey(Key);
            foreach (var saved in _oldSkillPreferences)
                if (saved.Value < 0) PlayerPrefs.DeleteKey(saved.Key); else PlayerPrefs.SetInt(saved.Key, saved.Value);
            _oldSkillPreferences.Clear();
            foreach (var saved in _oldVolumes)
                if (saved.Value < 0) PlayerPrefs.DeleteKey(saved.Key); else PlayerPrefs.SetFloat(saved.Key, saved.Value);
            _oldVolumes.Clear();
            PlayerPrefs.Save(); yield return new ExitPlayMode();
        }
    }
    private sealed class EmptyPresenter : IScreenPresenter
    { public void SetFocused(bool focused) { } public void Dispose() { } }
}
