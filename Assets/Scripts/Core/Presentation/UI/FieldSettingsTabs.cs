using System;
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TeamHJD.Game.Presentation
{
    /// <summary>설정 프리팹의 HUD·음량과 공용 버튼을 배치하고, 표시 옵션과 현장 개발 명령을 연결합니다.</summary>
    internal sealed class FieldSettingsTabs
    {
        private const float Left = 232, HudWidth = 565, ContentWidth = 1320;
        private const float OptionWidth = (HudWidth - 16) * .5f, OptionRight = Left + OptionWidth + 16;
        private const float PreviewLeft = 834, PreviewWidth = Left + ContentWidth - PreviewLeft;
        private static readonly Color Muted = new(.74f, .78f, .75f);
        private static readonly Color Divider = new(.28f, .33f, .32f);
        private static readonly Color Insert = new(.094f, .118f, .122f);

        private enum Page { Display, Audio, Debug }

        private readonly AppSettingsView _view;
        private readonly UiDisplaySettings _display;
        private readonly GameAudioSettings _audio;
        private readonly RectTransform _generalContent, _audioContent, _debugContent;
        private readonly Button _generalTab, _audioTab, _debugTab, _reset, _advance, _auto;
        private readonly (Button button, TMP_Text value) _minimap, _overview, _compact, _territory, _turretInfo, _reveal;
        private readonly (Button button, TMP_Text value) _facilityAlerts, _reduceMotion;
        private readonly Button[] _dockChoices, _inputChoices;
        private readonly Button[] _muteButtons = new Button[3];
        private readonly Button _sizePreview, _layoutPreview;
        private readonly TMP_Text _debugAvailability;
        private readonly bool _showDebug;
        private Page _page;

        public GameObject FocusTarget => _page switch
        {
            Page.Audio => _view.MasterVolume.gameObject,
            Page.Debug => _debugTab.gameObject,
            _ => _view.HudScale.gameObject
        };

        public FieldSettingsTabs(AppSettingsView view, UiDisplaySettings display, GameAudioSettings audio)
        {
            _view = view;
            _display = display;
            _audio = audio;
            _showDebug = UiDisplaySettings.CanShowFieldDebug || FindActions() != null;

            var shell = view.Panel.Find("Surface")?.GetComponent<Image>();
            MissionUiArt.UseSprite(shell, MissionUiArt.Shell, Color.white);
            if (view.Panel.Find("Edge") is Transform oldEdge) oldEdge.gameObject.SetActive(false);
            if (view.Panel.Find("Opaque Interior") is Transform oldInterior) oldInterior.gameObject.SetActive(false);
            var navigation = NewRect("Settings console", view.Panel);
            Place(navigation, 10, 10, 192, 798);
            var navigationSurface = navigation.gameObject.AddComponent<Image>();
            MissionUiArt.UseSprite(navigationSurface, MissionUiArt.Shell, new Color(.73f, .66f, .59f));
            navigationSurface.raycastTarget = false;
            _generalContent = NewRect("General settings", view.Panel);
            _audioContent = NewRect("Audio settings", view.Panel);
            _debugContent = NewRect("Field Debug settings", view.Panel);
            Stretch(_generalContent);
            Stretch(_audioContent);
            Stretch(_debugContent);

            view.Panel.sizeDelta = new Vector2(1600, 920);
            view.Title.text = "설정";
            view.Title.fontSize = 48;
            Place(view.Title.rectTransform, 28, 30, 175, 62);
            view.Title.rectTransform.SetAsLastSibling();
            if (view.Panel.Find("Rule") is RectTransform tabRule)
                tabRule.gameObject.SetActive(false);
            _generalTab = MakeTab("일반", "화면", 118, Page.Display);
            _audioTab = MakeTab("Audio", "오디오", 178, Page.Audio);
            _debugTab = MakeTab("Debug", "개발 도구", _view.HasAudioControls ? 238 : 178, Page.Debug);
            _audioTab.gameObject.SetActive(_view.HasAudioControls);
            _debugTab.gameObject.SetActive(_showDebug);
            BuildGeneralLayout();
            _sizePreview = MakeButton("Preview actual size", "실제 크기", _generalContent, 1198, 112, 168, 39, () => SelectPreview(false));
            _layoutPreview = MakeButton("Preview field layout", "전장 배치", _generalContent, 1378, 112, 174, 39, () => SelectPreview(true));
            SelectPreview(false);
            BuildAudioLayout();
            _minimap = MakeOption("Field minimap", "미니맵", _generalContent, Left, 480, OptionWidth, () =>
            {
                _display.SetMapViews(!_display.ShowFieldMinimap, _display.ShowTacticalOverview);
                SelectPreview(true);
                RefreshLabels();
            });
            _overview = MakeOption("Tactical overview", "전술 전체도", _generalContent, Left, 565, OptionWidth, () =>
            {
                _display.SetMapViews(_display.ShowFieldMinimap, !_display.ShowTacticalOverview);
                RefreshLabels();
            });
            _compact = MakeOption("Minimap size", "미니맵 크기", _generalContent, OptionRight, 480, OptionWidth, () =>
            {
                if (!_display.ShowFieldMinimap) return;
                _display.CompactMinimap = !_display.CompactMinimap;
                SelectPreview(true);
                RefreshLabels();
            });
            _territory = MakeOption("Territory line", "지역 경계", _generalContent, OptionRight, 565, OptionWidth, CycleTerritory);
            _turretInfo = MakeOption("Field turret info", "터렛 호버 정보", _generalContent, Left, 650, HudWidth, () =>
            {
                _display.ShowFieldTurretInfo = !_display.ShowFieldTurretInfo;
                RefreshLabels();
            });
            _facilityAlerts = MakeOption("Facility alerts", "시설 경보 위치", _generalContent, Left, 735, HudWidth, () =>
            {
                _display.FacilityAlerts = _display.FacilityAlerts == FacilityAlertPlacement.ScreenEdge
                    ? FacilityAlertPlacement.AroundPlayer : FacilityAlertPlacement.ScreenEdge;
                SelectPreview(true);
                RefreshLabels();
            });
            _reduceMotion = MakeOption("Reduce HUD motion", "동작 효과", _generalContent, 1280, 735, 272, () =>
            {
                _display.ReduceHudMotion = !_display.ReduceHudMotion;
                RefreshLabels();
            });

            _dockChoices = MakeChoices("Q/E 위치", 267, new[] { "왼쪽", "가운데", "오른쪽" }, index =>
            {
                _display.SkillDock = (SkillDockPosition)index;
                SelectPreview(true);
                RefreshLabels();
            });
            _inputChoices = MakeChoices("스킬 교체", 345, new[] { "바로 휠", "클릭 후 휠" }, index =>
            {
                _display.SkillInput = (SkillPickerInput)index;
                RefreshLabels();
            });

            _reveal = MakeOption("Reveal field", "전체 정보 공개", _debugContent, Left, 202, ContentWidth, ToggleReveal);
            _reveal.button.gameObject.SetActive(UiDisplaySettings.CanShowFieldDebug);
            Section(_debugContent, "정찰", Left, 161).gameObject.SetActive(UiDisplaySettings.CanShowFieldDebug);
            var commandsY = UiDisplaySettings.CanShowFieldDebug ? 266 : 161;
            Section(_debugContent, "전투 테스트", Left, commandsY);
            _reset = DebugCommand("날씨와 시간 초기화", "날씨와 시간", "초기화", commandsY + 43,
                () => { var actions = FindActions(); if (actions?.CanChangeWeather == true) actions.ResetWeather(); });
            _advance = DebugCommand("낮·밤 전환", "낮·밤", "전환", commandsY + 128,
                () => { var actions = FindActions(); if (actions?.CanChangeWeather == true) actions.AdvanceWeather(); });
            _auto = DebugCommand("터렛 자동 활성화", "터렛 자동 활성화", "실행", commandsY + 213,
                () => FindActions()?.RequestAutoActivation());
            _debugAvailability = Label(_debugContent, "", Left, commandsY + 287, ContentWidth, 32, 20, Muted);

            Rule(view.Panel, Left, 811, ContentWidth);
            Place((RectTransform)view.Defaults.transform, Left, 839, 184, 54);
            Place((RectTransform)view.Back.transform, 1093, 839, 168, 54);
            Place((RectTransform)view.Apply.transform, 1277, 839, 187, 54);
            MissionUiArt.SkinButton(view.Defaults);
            MissionUiArt.SkinButton(view.Back);
            MissionUiArt.SkinButton(view.Apply, MissionUiArt.KeyFace.Brass);
            Show(Page.Display, focus: false);
        }

        private void BuildGeneralLayout()
        {
            Section(_generalContent, "전투 HUD", Left, 114);
            Section(_generalContent, "전장 표시", Left, 431);
            MoveLabel(_generalContent, "HUD Scale Label", Left, 162, 295, 40, 26, "표시 크기");
            Move(_view.ScaleValue.rectTransform, _generalContent, Left + HudWidth - 114, 162, 114, 40);
            PositionSlider(_view.HudScale, _generalContent, Left, 205, HudWidth);
            if (_view.Panel.Find("Minimum") is Transform minimum) minimum.gameObject.SetActive(false);
            if (_view.Panel.Find("Maximum") is Transform maximum) maximum.gameObject.SetActive(false);
            Rule(_generalContent, Left, 418, HudWidth);

            MoveLabel(_generalContent, "Preview Label", PreviewLeft, 114, 264, 35, 25,
                "HUD 미리보기", TextAlignmentOptions.MidlineLeft);
            var preview = NewRect("HUD preview frame", _generalContent);
            const float height = 522;
            Place(preview, PreviewLeft, 173, PreviewWidth, height);
            var border = preview.gameObject.AddComponent<Image>();
            MissionUiArt.UseSprite(border, MissionUiArt.Well, Color.white);
            border.raycastTarget = false;
            var inside = NewRect("HUD preview viewport", preview);
            Place(inside, 2, 2, PreviewWidth - 4, height - 4);
            var backing = inside.gameObject.AddComponent<Image>();
            backing.color = Insert;
            backing.raycastTarget = false;
            inside.gameObject.AddComponent<RectMask2D>();
            _view.MountHudPreview(inside);

            if (_view.Panel.Find("Audio Section") is RectTransform heading)
                heading.gameObject.SetActive(false);
        }

        private void BuildAudioLayout()
        {
            if (!_view.HasAudioControls) return;
            Section(_audioContent, "음량", Left, 114);
            const float firstRow = 181, rowGap = 117;
            PositionAudio(_view.MasterVolume, _view.MasterValue, "Master Volume Label", "전체 음량", firstRow);
            PositionAudio(_view.MusicVolume, _view.MusicValue, "Music Volume Label", "배경 음악", firstRow + rowGap);
            PositionAudio(_view.EffectsVolume, _view.EffectsValue, "Effects Volume Label", "효과음", firstRow + 2 * rowGap);
            var keys = new[] { "Master mute", "Music mute", "Effects mute" };
            for (int i = 0; i < keys.Length; i++)
            {
                int channel = i;
                _muteButtons[i] = MakeButton(keys[i], "음소거", _audioContent, 1040, firstRow + rowGap * i, 204, 48, () =>
                {
                    var state = _audio.Values;
                    _audio.SetMute(channel == 0 ? !state.MasterMuted : state.MasterMuted,
                        channel == 1 ? !state.MusicMuted : state.MusicMuted,
                        channel == 2 ? !state.EffectsMuted : state.EffectsMuted);
                    RefreshAudio();
                });
            }
            RefreshAudio();
        }

        private void PositionAudio(Slider slider, TMP_Text value, string label, string caption, float y)
        {
            MoveLabel(_audioContent, label, Left, y, 174, 48, 24, caption);
            Move(value.rectTransform, _audioContent, 893, y, 99, 48);
            value.fontSize = 25;
            PositionSlider(slider, _audioContent, 245, y + 5, 620);
            Rule(_audioContent, Left, y + 67, 1196);
        }

        internal void RefreshAudio()
        {
            if (!_view.HasAudioControls) return;
            var state = _audio.Values;
            _view.ShowAudio(state);
            SetMute(_muteButtons[0], _view.MasterValue, state.MasterMuted, state.MasterMuted);
            SetMute(_muteButtons[1], _view.MusicValue, state.MusicMuted, state.IsMusicSilent);
            SetMute(_muteButtons[2], _view.EffectsValue, state.EffectsMuted, state.AreEffectsSilent);
        }

        private void SetMute(Button button, TMP_Text value, bool muted, bool silent)
        {
            var feedback = button.GetComponent<UiButtonFeedback>();
            feedback.Label.text = muted ? "음소거 해제" : "음소거";
            SetChoiceState(button, muted);
            if (value != null) value.color = silent ? Muted : _view.ScaleValue.color;
        }

        internal void SelectPreview(bool layout)
        {
            SetChoiceState(_sizePreview, !layout);
            SetChoiceState(_layoutPreview, layout);
            _view.SetHudPreviewLayout(layout);
        }

        private Button[] MakeChoices(string caption, float y, string[] names, Action<int> select)
        {
            Label(_generalContent, caption, Left, y, 158, 47, 24, Muted);
            var choices = new Button[names.Length];
            float width = (HudWidth - 167 - (names.Length - 1) * 8) / names.Length;
            for (int i = 0; i < names.Length; i++)
            {
                int choice = i;
                choices[i] = MakeButton(caption + " " + names[i], names[i], _generalContent,
                    Left + 167 + i * (width + 8), y, width, 47, () => select(choice));
            }
            return choices;
        }

        private void SetChoiceState(Button button, bool selected)
        {
            MissionUiArt.SkinButton(button, selected ? MissionUiArt.KeyFace.Selected : MissionUiArt.KeyFace.Steel);
        }

        private void PositionSlider(Slider slider, RectTransform parent, float x, float y, float width)
        {
            Move((RectTransform)slider.transform, parent, x, y, width, 38);
            if (slider.handleRect != null && slider.handleRect.parent is RectTransform handleArea)
            {
                // Slider는 손잡이를 부모 높이까지 늘리므로 트랙의 중앙선을 기준으로 배치합니다.
                handleArea.anchorMin = new Vector2(0, .5f);
                handleArea.anchorMax = new Vector2(1, .5f);
                handleArea.anchoredPosition = Vector2.zero;
                handleArea.sizeDelta = new Vector2(-18, 0);
                slider.handleRect.sizeDelta = new Vector2(17, 27);
            }
            if (slider.transform.Find("Track") is RectTransform track)
            {
                track.anchorMin = new Vector2(0, .5f);
                track.anchorMax = new Vector2(1, .5f);
                track.pivot = Vector2.one * .5f;
                track.anchoredPosition = Vector2.zero;
                track.sizeDelta = new Vector2(0, 4);
            }

            var focusRect = NewRect("Focus indicator", (RectTransform)slider.transform);
            Place(focusRect, -2, 8, width + 4, 22);
            focusRect.SetAsFirstSibling();
            var mark = focusRect.gameObject.AddComponent<Image>();
            MissionUiArt.UseSprite(mark, MissionUiArt.Well, new Color(.67f, .9f, .9f));
            mark.raycastTarget = false;
            slider.gameObject.AddComponent<SettingsSliderFocus>().Bind(mark);
            MissionUiArt.SkinSlider(slider);
        }

        private Button DebugCommand(string name, string title, string verb, float y, Action action)
        {
            var row = NewRect(title + " row", _debugContent);
            Place(row, Left, y, ContentWidth, 61);
            var face = row.gameObject.AddComponent<Image>();
            face.color = Insert;
            face.raycastTarget = false;
            Label(row, title, 16, 0, 572, 61, 22,
                _view.Defaults.GetComponent<UiButtonFeedback>().Text);
            return MakeButton(name, verb, row, ContentWidth - 154, 7, 139, 47, action);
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

        private void Show(Page page, bool focus = true)
        {
            _page = page;
            _generalContent.gameObject.SetActive(page == Page.Display);
            _audioContent.gameObject.SetActive(page == Page.Audio);
            _debugContent.gameObject.SetActive(page == Page.Debug);
            SetChoiceState(_generalTab, page == Page.Display);
            SetChoiceState(_audioTab, page == Page.Audio);
            SetChoiceState(_debugTab, page == Page.Debug);

            if (page == Page.Debug)
            {
                var actions = FindActions();
                _reveal.button.interactable = actions != null;
                _reset.interactable = _advance.interactable = actions?.CanChangeWeather == true;
                _auto.interactable = actions != null;
                _debugAvailability.text = actions == null
                    ? "전장에 진입하면 개발 도구를 사용할 수 있습니다."
                    : actions.CanChangeWeather
                        ? ""
                        : "현재는 날씨와 시간을 변경할 수 없습니다.";
            }

            RefreshLabels();
            if (focus && EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(ActiveTab.gameObject);
        }

        private Button ActiveTab => _page == Page.Debug ? _debugTab : _page == Page.Audio ? _audioTab : _generalTab;

        public void RefreshLabels()
        {
            _minimap.value.text = _display.ShowFieldMinimap ? "표시" : "숨김";
            _overview.value.text = _display.ShowTacticalOverview ? "표시" : "숨김";
            _compact.value.text = _display.CompactMinimap ? "작게" : "기본";
            _compact.button.interactable = _display.ShowFieldMinimap;
            _compact.value.color = _compact.button.interactable ? _view.ScaleValue.color : Muted;
            _territory.value.text = _display.FieldTerritory switch
            {
                TerritoryDisplay.Changes => "변화 시",
                TerritoryDisplay.Hidden => "숨김",
                _ => "가까이"
            };
            _turretInfo.value.text = _display.ShowFieldTurretInfo ? "표시" : "숨김";
            _facilityAlerts.value.text = _display.FacilityAlerts == FacilityAlertPlacement.ScreenEdge ? "화면 가장자리" : "플레이어 주변";
            _reduceMotion.value.text = _display.ReduceHudMotion ? "최소화" : "기본";
            _reveal.value.text = _display.RevealFieldForDebug ? "켜짐" : "꺼짐";
            for (int i = 0; i < _dockChoices.Length; i++) SetChoiceState(_dockChoices[i], i == (int)_display.SkillDock);
            for (int i = 0; i < _inputChoices.Length; i++) SetChoiceState(_inputChoices[i], i == (int)_display.SkillInput);
            if (_page == Page.Audio) RefreshAudio();
            _view.ShowHudPreview(_display);
            RefreshNavigation();
        }

        private void RefreshNavigation()
        {
            var body = new List<Selectable>(9) { ActiveTab };
            if (_page == Page.Debug)
            {
                if (_reveal.button.gameObject.activeSelf && _reveal.button.interactable) body.Add(_reveal.button);
                if (_reset.interactable) body.Add(_reset);
                if (_advance.interactable) body.Add(_advance);
                if (_auto.interactable) body.Add(_auto);
            }
            else if (_page == Page.Audio)
            {
                body.AddRange(new Selectable[] { _view.MasterVolume, _muteButtons[0], _view.MusicVolume,
                    _muteButtons[1], _view.EffectsVolume, _muteButtons[2] });
            }
            else
            {
                body.Add(_view.HudScale);
                body.AddRange(_dockChoices);
                body.AddRange(_inputChoices);
                body.Add(_minimap.button);
                if (_compact.button.interactable) body.Add(_compact.button);
                body.Add(_overview.button);
                body.Add(_territory.button);
                body.Add(_turretInfo.button);
                body.Add(_facilityAlerts.button);
                body.Add(_sizePreview);
                body.Add(_layoutPreview);
                body.Add(_reduceMotion.button);
            }
            body.Add(_view.Defaults);
            body.Add(_view.Back);
            body.Add(_view.Apply);

            // 슬라이더는 좌우 입력으로 값을 바꾸고, 상하 입력으로 화면의 읽는 순서를 이동합니다.
            for (int i = 0; i < body.Count; i++)
                body[i].navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnUp = body[(i + body.Count - 1) % body.Count],
                    selectOnDown = body[(i + 1) % body.Count]
                };

            NavigateTab(_generalTab, null, _view.HasAudioControls ? _audioTab : _showDebug ? _debugTab : null);
            if (_view.HasAudioControls) NavigateTab(_audioTab, _generalTab, _showDebug ? _debugTab : null);
            if (_showDebug) NavigateTab(_debugTab, _view.HasAudioControls ? _audioTab : _generalTab, null);
            LinkHorizontal(_view.Defaults, _view.Back);
            LinkHorizontal(_view.Back, _view.Apply);
            if (_page == Page.Display)
            {
                for (int i = 1; i < _dockChoices.Length; i++) LinkHorizontal(_dockChoices[i - 1], _dockChoices[i]);
                LinkHorizontal(_inputChoices[0], _inputChoices[1]);
                LinkHorizontal(_sizePreview, _layoutPreview);
                var dock = _dockChoices[(int)_display.SkillDock];
                var input = _inputChoices[(int)_display.SkillInput];
                NavigateVertically(_view.HudScale, ActiveTab, dock);
                foreach (var position in _dockChoices) NavigateVertically(position, _view.HudScale, input);
                foreach (var method in _inputChoices) NavigateVertically(method, dock, _minimap.button);
                NavigateVertically(_minimap.button, input, _minimap.button.navigation.selectOnDown);
            }

            void NavigateTab(Button tab, Button previous, Button next)
            {
                tab.navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnUp = previous != null ? previous : _view.Apply,
                    selectOnDown = next != null ? next : _view.Defaults,
                    selectOnRight = tab == ActiveTab ? body[1] : ActiveTab
                };
            }
        }

        private static void LinkHorizontal(Selectable left, Selectable right)
        {
            var a = left.navigation;
            var b = right.navigation;
            a.selectOnRight = right;
            b.selectOnLeft = left;
            left.navigation = a;
            right.navigation = b;
        }

        private static void NavigateVertically(Selectable control, Selectable up, Selectable down)
        {
            var navigation = control.navigation;
            navigation.selectOnUp = up;
            navigation.selectOnDown = down;
            control.navigation = navigation;
        }

        private static IFieldSettingsDebugActions FindActions()
        {
            foreach (var candidate in Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
                if (candidate is IFieldSettingsDebugActions actions && actions.IsAvailable) return actions;
            return null;
        }

        private (Button button, TMP_Text value) MakeOption(string name, string caption, RectTransform parent,
            float x, float y, float width, Action action)
        {
            var button = MakeButton(name, caption, parent, x, y, width, 54, action);
            var feedback = button.GetComponent<UiButtonFeedback>();
            var label = feedback.Label;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            float valueWidth = width >= 500 ? 182 : 103;
            label.rectTransform.offsetMin = new Vector2(16, 7);
            label.rectTransform.offsetMax = new Vector2(-valueWidth - 18, -7);
            var value = Label((RectTransform)button.transform, "", width - valueWidth - 16, 0, valueWidth, 54, 23, _view.ScaleValue.color);
            value.alignment = TextAlignmentOptions.MidlineRight;
            return (button, value);
        }

        private Button MakeTab(string name, string caption, float y, Page page)
        {
            return MakeButton(name, caption, _view.Panel, 26, y, 162, 49, () => Show(page));
        }

        private Button MakeButton(string name, string caption, RectTransform parent, float x, float y, float w, float h, Action action)
        {
            // 복제한 프리팹에는 공용 hover/포커스 애니메이션과 폰트가 포함됩니다.
            var button = Object.Instantiate(_view.Defaults, parent, false);
            button.name = name;
            Place((RectTransform)button.transform, x, y, w, h);
            var label = button.GetComponent<UiButtonFeedback>().Label;
            label.text = caption;
            label.fontSize = 24;
            MissionUiArt.SkinButton(button);
            button.onClick.AddListener(() => action());
            return button;
        }

        private TMP_Text Section(RectTransform parent, string caption, float x, float y)
        {
            return Label(parent, caption, x, y, ContentWidth - (x - Left), 37, 27,
                _view.Defaults.GetComponent<UiButtonFeedback>().Text);
        }

        private static void Rule(RectTransform parent, float x, float y, float width)
        {
            var rect = NewRect("Section rule", parent);
            Place(rect, x, y, width, 1);
            var image = rect.gameObject.AddComponent<Image>();
            image.raycastTarget = false;
            image.color = Divider;
        }

        private TMP_Text Label(RectTransform parent, string caption, float x, float y, float w, float h, float size, Color color)
        {
            var rect = NewRect("Label", parent);
            Place(rect, x, y, w, h);
            var label = rect.gameObject.AddComponent<TextMeshProUGUI>();
            label.font = _view.Defaults.GetComponent<UiButtonFeedback>().Label.font;
            label.text = caption;
            label.fontSize = size;
            label.color = color;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.raycastTarget = false;
            return label;
        }

        private void MoveLabel(RectTransform parent, string name, float x, float y, float w, float h, float size, string caption = null,
            TextAlignmentOptions? alignment = null)
        {
            if (_view.Panel.Find(name) is not RectTransform rect) return;
            var text = rect.GetComponent<TMP_Text>();
            Move(rect, parent, x, y, w, h);
            text.fontSize = size;
            if (caption != null) text.text = caption;
            if (alignment.HasValue) text.alignment = alignment.Value;
        }

        private static void Move(RectTransform rect, RectTransform parent, float x, float y, float w, float h)
        {
            rect.SetParent(parent, false);
            Place(rect, x, y, w, h);
        }

        private static RectTransform NewRect(string name, RectTransform parent)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.gameObject.layer = parent.gameObject.layer;
            rect.SetParent(parent, false);
            return rect;
        }

        private static void Place(RectTransform rect, float x, float y, float w, float h)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0, 1);
            rect.anchoredPosition = new Vector2(x, -y);
            rect.sizeDelta = new Vector2(w, h);
        }

        private static void Stretch(RectTransform rect)
        {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }
    }
}
