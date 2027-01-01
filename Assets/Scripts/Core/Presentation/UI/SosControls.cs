using System;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using static TeamHJD.Game.Presentation.MissionUiArt;

namespace TeamHJD.Game.Presentation
{
    /// <summary>공용 메뉴의 버튼과 폰트 참조를 그대로 사용합니다. 좌표는 Canvas 기준 좌상단입니다.</summary>
    internal sealed class SosControls
    {
        private readonly AppPanelView _menu;
        private readonly UiDisplaySettings _settings;
        public bool Motion => !_settings.ReduceHudMotion;

        public SosControls(AppPanelView menu, UiDisplaySettings settings)
        {
            _menu = menu;
            _settings = settings;
        }

        public static RectTransform Box(Transform parent, string name, float x, float y, float width, float height)
        {
            var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
            rect.SetParent(parent, false);
            Place(rect, x, y, width, height);
            return rect;
        }

        public static void Place(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchorMin = rect.anchorMax = rect.pivot = Vector2.up;
            rect.sizeDelta = new Vector2(width, height);
            rect.anchoredPosition = new Vector2(x, -y);
        }

        public static void Remove(RectTransform root)
        {
            if (root == null) return;
            root.gameObject.SetActive(false);
            UnityEngine.Object.Destroy(root.gameObject);
        }

        public TMP_Text Text(Transform parent, string value, float x, float y, float width, float height,
            int size, Color tint, bool title = false)
        {
            var label = Box(parent, "Text", x, y, width, height).gameObject.AddComponent<TextMeshProUGUI>();
            label.font = title ? _menu.Title.font : _menu.Status.font;
            label.alignment = TextAlignmentOptions.MidlineLeft;
            label.fontSize = size;
            label.enableAutoSizing = true;
            label.fontSizeMin = size * .8f;
            label.fontSizeMax = size;
            label.richText = false;
            label.color = tint;
            label.textWrappingMode = TextWrappingModes.NoWrap;
            label.overflowMode = TextOverflowModes.Ellipsis;
            label.raycastTarget = false;
            label.text = value?.Replace('\r', ' ').Replace('\n', ' ');
            return label;
        }

        public void Icon(Transform parent, SosGlyph.Shape symbol, float x, float y, float size)
        {
            var glyph = Box(parent, symbol.ToString(), x, y, size, size).gameObject.AddComponent<SosGlyph>();
            glyph.raycastTarget = false;
            glyph.Symbol = symbol;
            glyph.color = symbol == SosGlyph.Shape.Arrow ? Power : Paper;
            glyph.Animate = Motion;
        }

        public Button Key(RectTransform parent, string name, string label, float x, float y, float width,
            Action click, bool brass = false, float height = 66)
        {
            var b = UnityEngine.Object.Instantiate(_menu.Primary, parent, false);
            b.name = name;
            b.gameObject.SetActive(true);
            b.interactable = true;
            b.navigation = new Navigation { mode = Navigation.Mode.Automatic };
            Place((RectTransform)b.transform, x, y, width, height);
            SkinButton(b, brass ? KeyFace.Brass : KeyFace.Steel);
            var caption = b.GetComponentInChildren<TMP_Text>(true);
            caption.richText = false;
            caption.text = label;
            caption.fontSize = caption.fontSizeMax = 26;
            caption.fontSizeMin = 19;
            caption.enableAutoSizing = true;
            caption.color = brass ? Ink : Paper;
            b.onClick.AddListener(() => click());
            return b;
        }

        public Button Row(RectTransform parent, string name, float y, SosGlyph.Shape glyph, string text,
            string hint, string action, Action click, Action dismiss = null)
        {
            var row = Key(parent, name, "", 0, y, 538, click, height: 92);
            UseSprite(row.image, Shell, Color.white);
            Icon(row.transform, glyph, 18, 18, 54);
            float inset = dismiss == null ? 0 : 66;
            Text(row.transform, text, 90, hint.Length == 0 ? 21 : 7, 319 - inset, 44, 30, Paper);
            if (hint.Length > 0) Text(row.transform, hint, 90, 49, 329 - inset, 31, 22, new Color32(181, 218, 215, 255));
            if (action.Length > 0) Text(row.transform, action, 428 - inset, 23, 65, 41, 23, Power);
            Icon(row.transform, SosGlyph.Shape.Arrow, 491 - inset, 31, 25);
            if (dismiss != null)
            {
                var close = Key(parent, "DismissSos", "", 472, y + 21, 50, dismiss, height: 50);
                Icon(close.transform, SosGlyph.Shape.Close, 12, 12, 26);
            }
            return row;
        }
    }
}
