using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TeamHJD.Game.Presentation
{
    /// <summary>공용 화면과 전장 HUD가 사용하는 금속 면, 키캡, 게이지 팔레트입니다.</summary>
    public static class MissionUiArt
    {
        public enum KeyFace { Steel, Selected, Brass }

        public static readonly Color Paper = new Color32(252, 240, 208, 255);
        public static readonly Color Ink = new Color32(19, 28, 34, 255);
        public static readonly Color Health = new Color32(224, 117, 98, 255);
        public static readonly Color Power = new Color32(226, 186, 109, 255);
        public static readonly Color Return = new Color32(235, 195, 106, 255);

        private static Sprite _steel, _selected, _brass, _shell, _well, _handle, _cuMark, _turretMark, _turretSelection, _returnShade;
        private static Sprite _emptySkill, _mapShortcut, _playerLocator;
        public static Sprite Shell => _shell ??= Load("panel-shell");
        public static Sprite Well => _well ??= Load("meter-well");
        public static Sprite ControlUnitMark => _cuMark ??= Load("control-unit-mark");
        public static Sprite TurretMark => _turretMark ??= Load("turret-mark");
        public static Sprite TurretSelection => _turretSelection ??= Load("turret-selection");
        public static Sprite ReturnShade => _returnShade ??= Load("return-shade");
        public static Sprite EmptySkill => _emptySkill ??= Load("empty-skill");
        public static Sprite MapShortcut => _mapShortcut ??= Load("map-shortcut");
        public static Sprite PlayerLocator => _playerLocator ??= Load("player-locator");
        private static Sprite Handle => _handle ??= Load("slider-handle");
        private static Sprite Load(string name) => Resources.Load<Sprite>("Core/MissionUi/" + name);

        private static Sprite Key(KeyFace face) => face switch
        {
            KeyFace.Brass => _brass ??= Load("brass-key"),
            KeyFace.Selected => _selected ??= Load("selected-key"),
            _ => _steel ??= Load("steel-key")
        };

        public static void UseSprite(Image image, Sprite sprite, Color tint)
        {
            if (image == null) return;
            if (sprite != null) image.sprite = sprite;
            image.type = image.sprite != null && image.sprite.border != Vector4.zero ? Image.Type.Sliced : Image.Type.Simple;
            image.color = tint;
        }

        public static void SkinKey(Image image, KeyFace face = KeyFace.Steel) =>
            UseSprite(image, Key(face), Color.white);

        /// <summary>장비와 미리보기에서 같은 금속 면을 사용합니다. 클릭 여부는 각 화면이 소유합니다.</summary>
        public static Image SkinEquipmentPanel(Transform panel, string surfaceName, string edgeName, Sprite surface = null)
        {
            if (panel == null || panel.Find(surfaceName) is not Transform face || !face.TryGetComponent<Image>(out var image))
                return null;
            UseSprite(image, surface != null ? surface : Shell, new Color(1, 1, 1, .94f));
            if (panel.Find(edgeName) is Transform edge) edge.gameObject.SetActive(false);
            return image;
        }

        /// <summary>기존 빈 슬롯 표시 위치에 텍스트 대신 투명 픽토그램을 넣습니다.</summary>
        public static Image UseEmptySkillMark(RectTransform placeholder)
        {
            if (placeholder.TryGetComponent<Graphic>(out var oldLabel))
            {
                oldLabel.enabled = false;
                oldLabel.raycastTarget = false;
            }
            var mark = placeholder.Find("Empty skill mark") as RectTransform;
            if (mark == null)
            {
                mark = (RectTransform)new GameObject("Empty skill mark", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)).transform;
                mark.SetParent(placeholder, false);
                mark.anchorMin = Vector2.zero;
                mark.anchorMax = Vector2.one;
                mark.offsetMin = mark.offsetMax = Vector2.zero;
            }
            var image = mark.GetComponent<Image>();
            image.sprite = EmptySkill;
            image.preserveAspect = true;
            image.raycastTarget = false;
            return image;
        }

        /// <summary>남은 횟수는 조작 키와 떨어진 작은 홈에 상태 숫자로 표시합니다.</summary>
        public static Image SkinSkillCount(TMP_Text count, TMP_FontAsset font)
        {
            if (count == null) return null;
            if (font != null)
            {
                count.font = font;
                count.fontSharedMaterial = font.material;
            }
            count.fontStyle = FontStyles.Normal;
            count.fontSize = count.fontSizeMax = 16;
            count.fontSizeMin = 11;
            count.enableAutoSizing = true;
            count.alignment = TextAlignmentOptions.Center;
            count.color = new Color32(214, 228, 224, 255);

            var parent = count.rectTransform.parent;
            var backing = parent.Find("V6 Count Well") as RectTransform;
            if (backing == null)
            {
                backing = (RectTransform)new GameObject("V6 Count Well", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)).transform;
                backing.SetParent(parent, false);
                backing.anchorMin = backing.anchorMax = backing.pivot = Vector2.one * .5f;
                backing.SetSiblingIndex(count.transform.GetSiblingIndex());
            }
            var image = backing.GetComponent<Image>();
            UseSprite(image, Well, new Color(.84f, .9f, .9f, .98f));
            image.raycastTarget = false;
            return image;
        }

        public static void SkinMapShortcut(RectTransform button)
        {
            if (button.TryGetComponent<Image>(out var face)) SkinKey(face);
            if (button.Find("Label") is Transform label) label.gameObject.SetActive(false);
            if (button.Find("Map symbol") is Transform legacyIcon) legacyIcon.gameObject.SetActive(false);
            var glyph = button.Find("Map shortcut icon") as RectTransform;
            if (glyph == null)
            {
                glyph = (RectTransform)new GameObject("Map shortcut icon", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image)).transform;
                glyph.SetParent(button, false);
                glyph.anchorMin = glyph.anchorMax = glyph.pivot = Vector2.one * .5f;
                glyph.anchoredPosition = Vector2.zero;
                glyph.sizeDelta = Vector2.one * 28;
            }
            var icon = glyph.GetComponent<Image>();
            icon.sprite = MapShortcut;
            icon.color = Paper;
            icon.preserveAspect = true;
            icon.raycastTarget = false;
            if (button.TryGetComponent<UiButtonFeedback>(out var feedback)) feedback.Icon = icon;
        }

        public static void SkinButton(Button button, KeyFace face = KeyFace.Steel)
        {
            if (button == null) return;
            SkinKey(button.image, face);
            if (button.transform.Find("Surface") is Transform surface) surface.gameObject.SetActive(false);
            if (button.TryGetComponent<UiButtonFeedback>(out var feedback))
            {
                if (feedback.Edge != null) feedback.Edge.enabled = false;
                feedback.Text = face == KeyFace.Steel ? Paper : Ink;
                feedback.Accent = feedback.Text;
                feedback.Disabled = new Color32(157, 166, 167, 255);
                if (feedback.Label != null && !feedback.PreserveLabelColor) feedback.Label.color = feedback.Text;
            }
            var palette = button.colors;
            palette.normalColor = new Color(.94f, .94f, .94f);
            palette.highlightedColor = Color.white;
            palette.selectedColor = new Color(1f, 1f, .91f);
            palette.pressedColor = new Color(.7f, .74f, .74f);
            palette.disabledColor = new Color(.46f, .5f, .5f, .86f);
            palette.colorMultiplier = 1.1f;
            palette.fadeDuration = .1f;
            button.colors = palette;
            button.transition = Selectable.Transition.ColorTint;
        }

        internal static void SkinSlider(Slider slider)
        {
            if (slider.handleRect != null && slider.handleRect.TryGetComponent<Image>(out var knob))
                UseSprite(knob, Handle, Color.white);
            if (slider.transform.Find("Track") is RectTransform track)
            {
                if (track.TryGetComponent<Image>(out var backing)) backing.enabled = false;
                track.sizeDelta = new Vector2(track.sizeDelta.x, 12);
                var meter = MissionMeter.Mount(track);
                meter.Set(slider.normalizedValue, Power);
                var driver = meter.gameObject.AddComponent<SettingsMeterValue>();
                driver.Bind(slider, meter);
            }
            if (slider.fillRect != null && slider.fillRect.TryGetComponent<Image>(out var oldFill)) oldFill.enabled = false;
        }
    }

    /// <summary>슬라이더의 조용한 값 복원도 화면의 미터에 반영합니다.</summary>
    internal sealed class SettingsMeterValue : MonoBehaviour
    {
        private Slider _slider;
        private MissionMeter _meter;
        internal void Bind(Slider slider, MissionMeter meter) { _slider = slider; _meter = meter; }
        private void LateUpdate() => _meter.Set(_slider.normalizedValue, MissionUiArt.Power);
    }
}
