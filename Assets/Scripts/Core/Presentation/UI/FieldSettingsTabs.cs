using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TeamHJD.Game.Presentation
{
    /// <summary>공용 설정의 기존 버튼 스타일을 사용해 지도 옵션과 Field Debug를 연결합니다.</summary>
    internal sealed class FieldSettingsTabs
    {
        private readonly AppSettingsView _view;
        private readonly UiDisplaySettings _display;
        private readonly List<GameObject> _generalContent = new();
        private readonly RectTransform _debugContent;
        private readonly Button _minimap, _overview, _compact, _territory, _reveal, _reset, _advance, _auto;
        private readonly Button _generalTab, _debugTab;
        private bool _debugSelected;

        public GameObject FocusTarget => _debugSelected ? _debugTab.gameObject : _view.HudScale.gameObject;

        public FieldSettingsTabs(AppSettingsView view, UiDisplaySettings display)
        {
            _view = view;
            _display = display;
            foreach (Transform child in view.Panel)
                if (child.name.StartsWith("HUD ", StringComparison.Ordinal) || child.name.Contains("Volume", StringComparison.Ordinal) ||
                    child.name is "Minimum" or "Maximum" or "Audio Section" or "Preview Label" || child == view.Preview)
                    _generalContent.Add(child.gameObject);

            _generalTab = MakeButton("일반", view.Panel, new Vector2(560, -33), 110, () => Show(false));
            _debugTab = MakeButton("Debug", view.Panel, new Vector2(686, -33), 110, () => Show(true));
            _debugTab.gameObject.SetActive(UiDisplaySettings.CanShowFieldDebug || FindActions() != null);

            _minimap = MakeButton("", view.Panel, new Vector2(42, -552), 310,
                () => { _display.SetMapViews(!_display.ShowFieldMinimap, _display.ShowTacticalOverview); RefreshLabels(); });
            _overview = MakeButton("", view.Panel, new Vector2(368, -552), 310,
                () => { _display.SetMapViews(_display.ShowFieldMinimap, !_display.ShowTacticalOverview); RefreshLabels(); });
            _compact = MakeButton("", view.Panel, new Vector2(42, -598), 310,
                () => { _display.CompactMinimap = !_display.CompactMinimap; RefreshLabels(); });
            _territory = MakeButton("", view.Panel, new Vector2(368, -598), 310, CycleTerritory);
            _generalContent.Add(_minimap.gameObject);
            _generalContent.Add(_overview.gameObject);
            _generalContent.Add(_compact.gameObject);
            _generalContent.Add(_territory.gameObject);

            _debugContent = (RectTransform)new GameObject("Field Debug settings", typeof(RectTransform)).transform;
            _debugContent.SetParent(view.Panel, false);
            _debugContent.anchorMin = Vector2.zero;
            _debugContent.anchorMax = Vector2.one;
            _debugContent.offsetMin = _debugContent.offsetMax = Vector2.zero;
            _reveal = MakeButton("", _debugContent, new Vector2(42, -151), 360, ToggleReveal);
            _reveal.gameObject.SetActive(UiDisplaySettings.CanShowFieldDebug);
            _reset = MakeButton("날씨와 시간 초기화", _debugContent, new Vector2(42, -220), 360, () => FindActions()?.ResetWeather());
            _advance = MakeButton("낮·밤 전환", _debugContent, new Vector2(42, -289), 360, () => FindActions()?.AdvanceWeather());
            _auto = MakeButton("터렛 자동 활성화", _debugContent, new Vector2(42, -358), 360, () => FindActions()?.RequestAutoActivation());
            Show(false, focus: false);
        }

        private void ToggleReveal()
        {
            if (FindActions() == null) return;
            _display.SetFieldDebugReveal(!_display.RevealFieldForDebug);
            RefreshLabels();
        }

        private void CycleTerritory()
        {
            _display.FieldTerritory = _display.FieldTerritory switch
            {
                TerritoryDisplay.Always => TerritoryDisplay.Changes,
                TerritoryDisplay.Changes => TerritoryDisplay.Hidden,
                _ => TerritoryDisplay.Always
            };
            RefreshLabels();
        }

        private void Show(bool debug, bool focus = true)
        {
            _debugSelected = debug;
            _debugContent.gameObject.SetActive(debug);
            foreach (var content in _generalContent) content.SetActive(!debug);
            _generalTab.interactable = debug;
            _debugTab.interactable = !debug;
            if (debug)
            {
                var actions = FindActions();
                _reveal.interactable = actions != null;
                _reset.interactable = _advance.interactable = actions?.CanChangeWeather == true;
                _auto.interactable = actions != null;
            }
            RefreshLabels();
            if (focus && EventSystem.current != null) EventSystem.current.SetSelectedGameObject(debug
                ? (_reveal.isActiveAndEnabled && _reveal.interactable ? _reveal.gameObject : _generalTab.gameObject)
                : _view.HudScale.gameObject);
        }

        public void RefreshLabels()
        {
            Label(_minimap, "Field 미니맵" + OnOff(_display.ShowFieldMinimap));
            Label(_overview, "전술지도 전체도" + OnOff(_display.ShowTacticalOverview));
            Label(_compact, _display.CompactMinimap ? "미니맵 크기 · 소" : "미니맵 크기 · 기본");
            Label(_territory, _display.FieldTerritory switch
            {
                TerritoryDisplay.Changes => "점유 경계 · 변화",
                TerritoryDisplay.Hidden => "점유 경계 · OFF",
                _ => "점유 경계 · ON"
            });
            Label(_reveal, "전체 정보 공개" + OnOff(_display.RevealFieldForDebug));
        }

        private static string OnOff(bool enabled) => enabled ? " · ON" : " · OFF";

        private static void Label(Button button, string caption)
        {
            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.text = caption;
        }

        private static IFieldSettingsDebugActions FindActions()
        {
            foreach (var candidate in Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
                if (candidate is IFieldSettingsDebugActions actions && actions.IsAvailable) return actions;
            return null;
        }

        private Button MakeButton(string caption, RectTransform parent, Vector2 point, float width, Action action)
        {
            var button = Object.Instantiate(_view.Defaults, parent, false);
            button.name = caption.Length > 0 ? caption : "Display option";
            var rect = (RectTransform)button.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
            rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = point;
            rect.sizeDelta = new Vector2(width, 40);
            button.navigation = new Navigation { mode = Navigation.Mode.Automatic };
            var label = button.GetComponentInChildren<TMP_Text>(true);
            if (label != null) label.text = caption;
            button.onClick.AddListener(() => action());
            return button;
        }
    }
}
