using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace TeamHJD.Game.Presentation
{
    /// <summary>Field와 설정 미리보기에서 같은 체력·전력판과 숫자 위치를 사용합니다.</summary>
    public sealed class FieldVitalsFace
    {
        public static readonly Color PowerSpent = new Color32(255, 158, 131, 255);
        public static readonly Color PowerReturn = new Color32(156, 228, 209, 255);
        private static readonly Color Danger = new Color32(255, 154, 117, 255);
        private static readonly Color Recovery = new Color32(155, 213, 181, 255);

        public Image Backing { get; }
        public MissionMeter Health { get; }
        public MissionMeter Power { get; }

        private readonly Image _status;
        private readonly Readout _healthValue, _powerValue;

        public FieldVitalsFace(RectTransform parent, bool control, Sprite owner, Sprite health, Sprite power, TMP_FontAsset font)
        {
            float width = control ? FieldHudLayout.ControlWidth : FieldHudLayout.PlayerVitalsWidth;
            float height = control ? FieldHudLayout.ControlHeight : FieldHudLayout.VitalsHeight;
            Backing = Add<Image>(parent, "Vitals backing", new(width / 2, -height / 2), new(width, height));
            MissionUiArt.UseSprite(Backing, MissionUiArt.Shell, Color.white);
            AddIcon(parent, "Vitals emblem", owner, new(33, -height / 2), control ? 32 : 30);
            _status = Add<Image>(parent, "Vitals danger", new(49, -12), new(7, 7));
            _status.rectTransform.localRotation = Quaternion.Euler(0, 0, 45);
            _status.color = Danger;
            _status.enabled = false;

            Health = AddMeter(parent, control ? "CU health cells" : "Player health cells",
                width, control ? -23 : -height / 2, health);
            float tagWidth = control ? 270 : Mathf.Min(width - 12, 252);
            // 왼쪽 Q/E 프리셋의 아래쪽 카드보다 안쪽에 수치를 띄웁니다.
            float healthRight = control ? width - tagWidth - 12 : width + 42;
            _healthValue = new Readout(parent, control ? "CU health value" : "Player health value",
                healthRight, tagWidth, health, font, MissionUiArt.Paper);
            if (!control) return;
            Power = AddMeter(parent, "CU power cells", width, -51, power);
            _powerValue = new Readout(parent, "CU power value", width - 5, tagWidth, power, font, MissionUiArt.Power);
        }

        public void ShowHealth(int current, int maximum, bool visible, int delta = 0, bool critical = false,
            bool animate = false)
        {
            _status.enabled = critical;
            _healthValue.Set(current, maximum, visible, delta, delta < 0 ? Danger : Recovery, animate: animate);
        }

        public void ShowPower(int current, int maximum, bool visible, int delta = 0, int pending = 0,
            bool animate = false)
        {
            _powerValue.Set(current, maximum, visible, delta, delta < 0 ? PowerSpent : PowerReturn, pending, animate);
        }

        private static MissionMeter AddMeter(RectTransform parent, string name, float width, float y, Sprite icon)
        {
            AddIcon(parent, name + " icon", icon, new(75, y), 17);
            const float left = 94, right = 16;
            return Add<MissionMeter>(parent, name, new(left + (width - left - right) / 2, y),
                new(width - left - right, 13));
        }

        private static void AddIcon(RectTransform parent, string name, Sprite sprite, Vector2 position, float size)
        {
            if (sprite == null) return;
            var image = Add<Image>(parent, name, position, Vector2.one * size);
            image.sprite = sprite;
            image.preserveAspect = true;
        }

        public static void Place(RectTransform rect, Vector2 position, Vector2 size)
        {
            rect.anchorMin = rect.anchorMax = Vector2.up;
            rect.pivot = Vector2.one * .5f;
            rect.anchoredPosition = position;
            rect.sizeDelta = size;
            rect.localRotation = Quaternion.identity;
        }

        private static T Add<T>(RectTransform parent, string name, Vector2 position, Vector2 size) where T : Graphic
        {
            var child = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
            var rect = (RectTransform)child.transform;
            rect.SetParent(parent, false);
            Place(rect, position, size);
            var graphic = child.AddComponent<T>();
            graphic.raycastTarget = false;
            return graphic;
        }

        private sealed class Readout
        {
            private const int FontSize = 36;
            private readonly Image _shell;
            private readonly CanvasGroup _visibility;
            private readonly TMP_Text _label;
            private int _current = -1, _maximum = -1, _delta, _pending;
            private Color _tint;

            public Readout(RectTransform parent, string name, float right, float width, Sprite icon,
                TMP_FontAsset font, Color tint)
            {
                _shell = Add<Image>(parent, name + " plate", new(right - width / 2, 28), new(width, 42));
                MissionUiArt.UseSprite(_shell, MissionUiArt.Well, Color.white);
                _visibility = _shell.gameObject.AddComponent<CanvasGroup>();
                _visibility.blocksRaycasts = false;
                _visibility.alpha = 0;
                AddIcon(_shell.rectTransform, name + " icon", icon, new(17, -21), 16);
                _label = Add<TextMeshProUGUI>(_shell.rectTransform, name, new(width - 9, -20), new(width - 34, 40));
                _label.rectTransform.pivot = new Vector2(1, .5f);
                if (font != null)
                {
                    _label.font = font;
                    _label.fontSharedMaterial = font.material;
                }
                // 긴 수치도 글자의 가로세로 비율을 유지하며 크기를 맞춥니다.
                _label.fontSize = _label.fontSizeMax = FontSize;
                _label.fontSizeMin = 16;
                _label.enableAutoSizing = true;
                _label.alignment = TextAlignmentOptions.MidlineRight;
                _label.textWrappingMode = TextWrappingModes.NoWrap;
                _label.color = tint;
                _shell.gameObject.SetActive(false);
            }

            public void Set(int current, int maximum, bool visible, int delta, Color tint, int pending = 0,
                bool animate = false)
            {
                bool show = visible && maximum > 0;
                // Fade the last displayed sample, including its change amount, as one card.
                _visibility.alpha = show ? 1 : animate && maximum > 0
                    ? Mathf.MoveTowards(_visibility.alpha, 0, Time.unscaledDeltaTime / .32f) : 0;
                bool active = _visibility.alpha > 0;
                if (_shell.gameObject.activeSelf != active) _shell.gameObject.SetActive(active);
                if (!show || (_current == current && _maximum == maximum && _delta == delta && _pending == pending && _tint == tint)) return;
                _current = current;
                _maximum = maximum;
                _delta = delta;
                _pending = pending;
                _tint = tint;
                string change = delta == 0 ? "" : $" <color=#{ColorUtility.ToHtmlStringRGB(tint)}>{delta:+0;-0}</color>";
                string remaining = pending <= 0 ? "" : $" <color=#{ColorUtility.ToHtmlStringRGB(PowerReturn)}>+{pending}</color>";
                _label.text = $"{current}<size=76%><color=#D6DDD3> / {maximum}</color></size><size=82%>{change}{remaining}</size>";
            }
        }
    }
}
