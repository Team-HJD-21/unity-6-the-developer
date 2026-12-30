using System;
using TeamHJD.Game.Contracts;
using UnityEngine;
using UnityEngine.EventSystems;

namespace TeamHJD.Game.Presentation
{
    /// <summary>크기의 미리보기와 확정/취소를 분리하고 해당 화면의 정상 입력 수명만 닫습니다.</summary>
    public sealed class SettingsScreenPresenter : IScreenPresenter
    {
        private readonly AppSettingsView _view;
        private readonly UiDisplaySettings _display;
        private readonly Action _close, _released;
        private readonly float _before;
        private readonly bool _minimapBefore, _overviewBefore, _terrainDetailBefore;
        private readonly bool _compactBefore;
        private readonly FieldTurretInfoMode _turretInfoBefore;
        private readonly TerritoryDisplay _territoryBefore;
        private readonly SkillDockPosition _skillDockBefore;
        private readonly SkillPickerInput _skillInputBefore;
        private readonly FacilityAlertPlacement _facilityAlertsBefore;
        private readonly bool _reduceMotionBefore;
        private readonly bool _teammateBearingBefore;
        private readonly int _lowFacilityHealthBefore, _facilityHitHoldBefore;
        private readonly FieldSettingsTabs _fieldTabs;
        private readonly GameAudioSettings _audio;
        private readonly AudioVolumeState _audioBefore;
        private GameObject _previousSelection;
        private bool _accepted, _disposed;
        public SettingsScreenPresenter(Transform parent, AppSettingsView prefab, UiDisplaySettings display, Action close, Action released, GameAudioSettings audio = null)
        {
            _display = display ?? throw new ArgumentNullException(nameof(display));
            _close = close ?? throw new ArgumentNullException(nameof(close)); _released = released ?? throw new ArgumentNullException(nameof(released));
            _before = display.HudScale;
            _minimapBefore = display.ShowFieldMinimap;
            _overviewBefore = display.ShowTacticalOverview;
            _terrainDetailBefore = display.ShowTerrainDetail;
            _compactBefore = display.CompactMinimap;
            _turretInfoBefore = display.TurretInfo;
            _territoryBefore = display.FieldTerritory;
            _skillDockBefore = display.SkillDock;
            _skillInputBefore = display.SkillInput;
            _facilityAlertsBefore = display.FacilityAlerts;
            _reduceMotionBefore = display.ReduceHudMotion;
            _teammateBearingBefore = display.ShowTeammateBearing;
            _lowFacilityHealthBefore = display.LowFacilityHealthPercent;
            _facilityHitHoldBefore = display.FacilityHitHoldSeconds;
            _audio = audio ?? new GameAudioSettings(); _audioBefore = _audio.Values;
            _previousSelection = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            _view = UnityEngine.Object.Instantiate(prefab, parent, false); _view.name = "Screen:Settings";
            _view.HudScale.minValue = Mathf.RoundToInt(UiDisplaySettings.MinimumScale * 100);
            _view.HudScale.maxValue = Mathf.RoundToInt(UiDisplaySettings.MaximumScale * 100);
            _view.ShowHudPreview(_display);
            _view.ShowAudio(_audioBefore);
            _view.HudScale.onValueChanged.AddListener(Preview);
            if (_view.HasAudioControls)
            {
                _view.MasterVolume.onValueChanged.AddListener(PreviewAudio);
                _view.MusicVolume.onValueChanged.AddListener(PreviewAudio);
                _view.EffectsVolume.onValueChanged.AddListener(PreviewAudio);
            }
            _fieldTabs = new FieldSettingsTabs(_view, _display, _audio);
            _view.Defaults.onClick.AddListener(Defaults); _view.Back.onClick.AddListener(Cancel); _view.Apply.onClick.AddListener(Apply);
        }
        private void Preview(float percent)
        {
            _display.SetHudScale(percent / 100);
            _view.ShowHudPreview(_display);
        }
        private void PreviewAudio(float ignored)
        {
            _audio.Set(_view.MasterVolume.value / 100, _view.MusicVolume.value / 100, _view.EffectsVolume.value / 100);
            _fieldTabs.RefreshAudio();
        }
        private void Defaults()
        {
            Preview(UiDisplaySettings.DefaultScale * 100);
            _audio.Restore(new AudioVolumeState(1, 1, 1));
            _fieldTabs.RefreshAudio();
            _display.SetMapViews(true, false);
            _display.ShowTerrainDetail = true;
            _display.CompactMinimap = false;
            _display.TurretInfo = FieldTurretInfoMode.Hover;
            _display.FieldTerritory = TerritoryDisplay.Always;
            _display.SkillDock = SkillDockPosition.Left;
            _display.SkillInput = SkillPickerInput.Scroll;
            _display.FacilityAlerts = FacilityAlertPlacement.ScreenEdge;
            _display.ReduceHudMotion = false;
            _display.ShowTeammateBearing = true;
            _display.LowFacilityHealthPercent = 10;
            _display.FacilityHitHoldSeconds = 0;
            _fieldTabs.RefreshLabels();
        }
        private void Cancel() => _close();
        private void Apply() { _accepted = true; _display.Save(); _audio.Save(); _close(); }
        public void SetFocused(bool focused)
        {
            if (_disposed) return;
            _view.SetFocused(focused);
            if (focused)
            {
                AppScreenPresenter.EnsureEventSystem();
                EventSystem.current.SetSelectedGameObject(_fieldTabs.FocusTarget);
            }
        }
        public void Dispose()
        {
            if (_disposed) return; _disposed = true;
            _view.HudScale.onValueChanged.RemoveListener(Preview);
            _view.Defaults.onClick.RemoveListener(Defaults); _view.Back.onClick.RemoveListener(Cancel); _view.Apply.onClick.RemoveListener(Apply);
            if (_view.HasAudioControls)
            {
                _view.MasterVolume.onValueChanged.RemoveListener(PreviewAudio);
                _view.MusicVolume.onValueChanged.RemoveListener(PreviewAudio);
                _view.EffectsVolume.onValueChanged.RemoveListener(PreviewAudio);
            }
            if (!_accepted)
            {
                _display.SetHudScale(_before); _audio.Restore(_audioBefore);
                _display.SetMapViews(_minimapBefore, _overviewBefore);
                _display.ShowTerrainDetail = _terrainDetailBefore;
                _display.CompactMinimap = _compactBefore;
                _display.TurretInfo = _turretInfoBefore;
                _display.FieldTerritory = _territoryBefore;
                _display.SkillDock = _skillDockBefore;
                _display.SkillInput = _skillInputBefore;
                _display.FacilityAlerts = _facilityAlertsBefore;
                _display.ReduceHudMotion = _reduceMotionBefore;
                _display.ShowTeammateBearing = _teammateBearingBefore;
                _display.LowFacilityHealthPercent = _lowFacilityHealthBefore;
                _display.FacilityHitHoldSeconds = _facilityHitHoldBefore;
            }
            if (EventSystem.current != null && EventSystem.current.currentSelectedGameObject != null &&
                EventSystem.current.currentSelectedGameObject.transform.IsChildOf(_view.transform))
                EventSystem.current.SetSelectedGameObject(_previousSelection != null && _previousSelection.activeInHierarchy ? _previousSelection : null);
            _released(); _view.CloseAndDestroy();
        }
    }
}
