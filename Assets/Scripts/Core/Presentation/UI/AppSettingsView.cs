using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.EventSystems;

namespace TeamHJD.Game.Presentation
{
    public interface IFieldSettingsDebugActions
    {
        bool IsAvailable { get; }
        bool CanChangeWeather { get; }
        void ResetWeather();
        void AdvanceWeather();
        void RequestAutoActivation();
    }

    public sealed class AppSettingsView : AppPanelView
    {
        public Slider HudScale;
        public TMP_Text ScaleValue;
        public RectTransform Preview;
        public float PreviewMinimapSize = 215;
        public Button Defaults, Back, Apply;
        public Slider MasterVolume, MusicVolume, EffectsVolume;
        public TMP_Text MasterValue, MusicValue, EffectsValue;
        private RectTransform _previewViewport;
        private UiDisplaySettings _previewSettings;
        private float _actualSizeFactor = 1;
        private bool _previewLayout;
        private MissionHealthRing _controlAlert, _turretAlert;
        public bool HasAudioControls => MasterVolume != null && MusicVolume != null && EffectsVolume != null;
        public void ShowAudio(AudioVolumeState values)
        {
            if (!HasAudioControls) return;
            ShowVolume(MasterVolume, MasterValue, values.Master);
            ShowVolume(MusicVolume, MusicValue, values.Music);
            ShowVolume(EffectsVolume, EffectsValue, values.Effects);
        }
        private static void ShowVolume(Slider slider, TMP_Text label, float value)
        { slider.SetValueWithoutNotify(Mathf.RoundToInt(value * 100)); if (label != null) label.text = $"{Mathf.RoundToInt(value * 100)}%"; }
        internal void MountHudPreview(RectTransform viewport)
        {
            _previewViewport = viewport;
            Preview.SetParent(viewport, false);
            Preview.anchorMin = Preview.anchorMax = Preview.pivot = Vector2.one * .5f;
            Preview.anchoredPosition = Vector2.zero;
            _controlAlert ??= CreateAlert(MissionUiArt.ControlUnitMark, .24f, MissionUiArt.Health);
            _turretAlert ??= CreateAlert(MissionUiArt.TurretMark, .71f, MissionUiArt.Power);
            var style = Resources.Load<AppScreenStyle>("Core/AppScreenStyle");
            MountVitalsPreview("Player Health", false, 312, 400, style);
            MountVitalsPreview("Control Unit", true, 1236, 1500, style);
            if (Preview.Find("Map shortcut") is RectTransform shortcut)
            {
                shortcut.sizeDelta = Vector2.one * FieldHudLayout.MapButtonSize;
                MissionUiArt.SkinMapShortcut(shortcut);
            }
            MissionUiArt.SkinEquipmentPanel(Preview.Find("Weapon/Magazine"), "Surface", "Edge");
            var countFont = Defaults.GetComponent<UiButtonFeedback>()?.Label?.font;
            for (int slot = 0; slot < 2; slot++)
            {
                if (Preview.Find($"Skill {slot}/Skill Card Face") is not RectTransform face) continue;
                face.sizeDelta = SkillDockLayout.SlotSize;
                face.localScale = Vector3.one;
                MissionUiArt.SkinEquipmentPanel(face, "V6 Surface", "V6 Panel Edge");
                MissionUiArt.SkinSkillCount(face.Find("V6 Count")?.GetComponent<TMP_Text>(), countFont);
                if (face.Find("V6 Edge") is Transform border) border.gameObject.SetActive(false);
            }
        }

        private void MountVitalsPreview(string name, bool control, int health, int maximum, AppScreenStyle style)
        {
            if (Preview.Find(name) is not RectTransform root || root.Find("Slide") is not RectTransform slide ||
                slide.Find("Vitals preview face") != null) return;

            Sprite emblem = slide.Find("Owner")?.GetComponent<Image>()?.sprite;
            // 회전된 레거시 막대를 끄고 실제 HUD와 같은 가로 계기판을 만듭니다.
            foreach (Transform legacy in slide) legacy.gameObject.SetActive(false);
            Vector2 size = control ? new(FieldHudLayout.ControlWidth, FieldHudLayout.ControlHeight) :
                new(FieldHudLayout.PlayerVitalsWidth, FieldHudLayout.VitalsHeight);
            root.sizeDelta = slide.sizeDelta = size;
            slide.anchorMin = slide.anchorMax = slide.pivot = Vector2.up;
            slide.anchoredPosition = Vector2.zero;
            var holder = (RectTransform)new GameObject("Vitals preview face", typeof(RectTransform)).transform;
            holder.SetParent(slide, false);
            holder.anchorMin = holder.anchorMax = holder.pivot = Vector2.up;
            holder.anchoredPosition = Vector2.zero;
            holder.sizeDelta = size;

            var face = new FieldVitalsFace(holder, control, emblem, style?.VitalsHealthIcon, style?.VitalsPowerIcon,
                style?.VitalsNumberFont != null ? style.VitalsNumberFont : ScaleValue.font);
            face.Health.Set(health / (float)maximum, MissionUiArt.Health);
            face.Power?.SetPower(.72f, .72f, .72f);
            face.Backing.raycastTarget = true;
            var hover = face.Backing.gameObject.AddComponent<EventTrigger>();
            Bind(EventTriggerType.PointerEnter, true);
            Bind(EventTriggerType.PointerExit, false);

            void Bind(EventTriggerType kind, bool visible)
            {
                var entry = new EventTrigger.Entry { eventID = kind };
                entry.callback.AddListener(_ =>
                {
                    face.ShowHealth(health, maximum, visible);
                    if (control) face.ShowPower(360, 500, visible);
                });
                hover.triggers.Add(entry);
            }
        }

        internal void SetHudPreviewLayout(bool showLayout)
        {
            _previewLayout = showLayout;
            RefreshPreview();
        }

        public void ShowHudPreview(UiDisplaySettings settings)
        {
            _previewSettings = settings;
            int percent = Mathf.RoundToInt(settings.HudScale * 100);
            HudScale.SetValueWithoutNotify(percent);
            ScaleValue.text = $"{percent}%";
            RefreshPreview();
        }

        private void LateUpdate()
        {
            if (_previewViewport == null || !_previewViewport.gameObject.activeInHierarchy || _previewLayout) return;
            float actual = ActualSizeFactor();
            if (!Mathf.Approximately(actual, _actualSizeFactor)) RefreshPreview();
        }

        private float ActualSizeFactor()
        {
            float worldPixels = RectTransformUtility.WorldToScreenPoint(null,
                _previewViewport.TransformPoint(Vector2.right)).x -
                RectTransformUtility.WorldToScreenPoint(null, _previewViewport.position).x;
            float fieldPixels = Mathf.Min(Screen.width / 1920f, Screen.height / 1080f);
            return fieldPixels / Mathf.Max(.001f, worldPixels);
        }

        private void RefreshPreview()
        {
            if (_previewSettings == null || Preview == null) return;
            var settings = _previewSettings;
            float scale = settings.HudScale;
            bool layout = _previewLayout || _previewViewport == null;
            var viewportSize = _previewViewport != null ? _previewViewport.rect.size : new Vector2(1920, 1080);
            _actualSizeFactor = layout ? 1 : ActualSizeFactor();
            Preview.sizeDelta = layout ? new Vector2(1920, 1080) : viewportSize / _actualSizeFactor;
            float fit = layout ? Mathf.Min(viewportSize.x / 1920f, viewportSize.y / 1080f) : _actualSizeFactor;
            Preview.localScale = Vector3.one * fit;
            SetVisible("Stage terrain", layout);
            SetVisible("Clock", layout);
            SetVisible("Minimap", layout && settings.ShowFieldMinimap);
            SetVisible("Map shortcut", false);
            SetVisible("Skill 2", false);
            bool orbit = settings.FacilityAlerts == FacilityAlertPlacement.AroundPlayer;
            PositionAlert(_controlAlert, layout, orbit ? new Vector2(.41f, .65f) : new Vector2(.07f, .68f), scale);
            PositionAlert(_turretAlert, layout, orbit ? new Vector2(.64f, .51f) : new Vector2(.93f, .27f), scale);
            var anchor = SkillDockLayout.Anchor(settings.SkillDock);
            float center = SkillDockLayout.Offset(settings.SkillDock, scale);
            for (int slot = 0; slot < 2; slot++)
            {
                var card = Place("Skill " + slot, anchor, Vector2.one * .5f,
                    new Vector2(center, 0) + SkillDockLayout.SlotOffset(settings.SkillDock, slot) * scale, scale);
                if (card != null)
                    SkillDockLayout.PlaceCardContents(card.Find("Skill Card Face") as RectTransform, settings.SkillDock);
            }

            if (layout)
            {
                float mapSize = PreviewMinimapSize * (settings.CompactMinimap ? .8f : 1);
                Place("Minimap", Vector2.one, Vector2.one * .5f, FieldHudLayout.MinimapCenter(mapSize) * scale,
                    scale * (settings.CompactMinimap ? .8f : 1));
                Place("Map shortcut", Vector2.one, Vector2.one * .5f,
                    FieldHudLayout.MapButtonCenter(settings.ShowFieldMinimap ? mapSize : 0) * scale, scale);
                Place("Player Health", Vector2.zero, Vector2.up, FieldHudLayout.PlayerVitals * scale, scale);
                Place("Weapon", Vector2.zero, Vector2.zero, new Vector2(10, FieldHudLayout.WeaponBottom) * scale, scale);
                Place("Control Unit", Vector2.right, Vector2.one, FieldHudLayout.ControlUnit * scale, scale);
                Place("Clock", new Vector2(.5f, 1), new Vector2(.5f, 1), Vector2.zero, scale);
                return;
            }

            // 크기 탭에는 실제 파츠를 펼치고, 화면 내 위치는 배치 탭에서 확인합니다.
            const float left = 60, top = -38;
            float height = FieldHudLayout.VitalsHeight * scale;
            Place("Player Health", Vector2.up, Vector2.up, new Vector2(left, top), scale);
            Place("Weapon", Vector2.up, Vector2.up, new Vector2(left - 40 * scale, top - height - 12 * scale), scale);
            Place("Control Unit", Vector2.up, Vector2.up, new Vector2(left, top - height - 135 * scale), scale);
            float skillX = Preview.rect.width - 10 - SkillDockLayout.SlotSize.x * .5f * scale;
            for (int slot = 0; slot < 2; slot++)
            {
                bool horizontal = settings.SkillDock == SkillDockPosition.Center;
                float x = skillX - (horizontal && slot == 0 ? 108 * scale : 0);
                float y = top - (horizontal ? 44 : 51 + 109 * slot) * scale;
                Place("Skill " + slot, Vector2.up, Vector2.one * .5f, new Vector2(x, y), scale);
            }
        }

        private MissionHealthRing CreateAlert(Sprite sprite, float fraction, Color tone)
        {
            var ring = MissionHealthRing.Mount(Preview, 56);
            ring.Set(fraction, tone);
            var go = new GameObject("Facility icon", typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(ring.rectTransform, false);
            rect.sizeDelta = Vector2.one * 40;
            var icon = go.GetComponent<Image>();
            icon.sprite = sprite;
            icon.raycastTarget = false;
            return ring;
        }

        private static void PositionAlert(MissionHealthRing ring, bool visible, Vector2 anchor, float scale)
        {
            if (ring == null) return;
            ring.gameObject.SetActive(visible);
            ring.rectTransform.anchorMin = ring.rectTransform.anchorMax = anchor;
            ring.rectTransform.anchoredPosition = Vector2.zero;
            ring.rectTransform.localScale = Vector3.one * scale;
        }

        private void SetVisible(string name, bool visible)
        {
            if (Preview.Find(name) is Transform widget) widget.gameObject.SetActive(visible);
        }

        private RectTransform Place(string name, Vector2 anchor, Vector2 pivot, Vector2 offset, float scale)
        {
            if (Preview.Find(name) is not RectTransform rect) return null;
            rect.anchorMin = rect.anchorMax = anchor;
            rect.pivot = pivot;
            rect.anchoredPosition = offset;
            rect.localScale = Vector3.one * scale;
            return rect;
        }
    }
}
