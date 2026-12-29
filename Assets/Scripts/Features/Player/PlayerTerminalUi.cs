using TMPro;
using UnityEngine;
using UnityEngine.UI;
using TeamHJD.Game.Presentation;

/// <summary>스킬 강화와 무기고가 같은 창 크기, 색상, 글꼴 설정과 여백을 사용하도록 맞춥니다.</summary>
internal static class PlayerTerminalUi
{
    internal const float PanelWidth = 1640, PanelHeight = 948;
    internal static readonly Color Surface = new Color32(16, 25, 37, 255);
    internal static readonly Color RowColor = new Color32(25, 37, 53, 255);
    internal static readonly Color Line = new Color32(64, 85, 107, 255);
    internal static readonly Color Quiet = new Color32(167, 187, 205, 255);
    internal static readonly Color Ready = new Color32(98, 212, 243, 255);
    internal static readonly Color Learned = new Color32(111, 232, 181, 255);
    internal static readonly Color Gold = MissionUiArt.Return;
    internal static readonly Color Paper = new Color32(237, 243, 243, 255);

    // 좌측 상단 원점으로 배치해 서로 다른 프리팹의 기존 앵커에 영향을 받지 않습니다.
    internal static void Box(Transform target, float x, float y, float width, float height)
    {
        var rect = (RectTransform)target;
        rect.anchorMin = rect.anchorMax = new Vector2(0, 1);
        rect.pivot = Vector2.one * .5f;
        rect.sizeDelta = new Vector2(width, height);
        rect.anchoredPosition = new Vector2(x + width * .5f, -y - height * .5f);
    }

    internal static Image SurfaceAt(Transform parent, string name, float x, float y, float w, float h, Color color)
    {
        var image = new GameObject(name, typeof(RectTransform), typeof(Image)).GetComponent<Image>();
        image.transform.SetParent(parent, false);
        Box(image.transform, x, y, w, h);
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    internal static RectTransform Frame(Transform parent, string name, float x, float y, float w, float h)
    {
        var outer = SurfaceAt(parent, name, x, y, w, h, Line).rectTransform;
        SurfaceAt(outer, "Inset", 2, 2, w - 4, h - 4, RowColor);
        return outer;
    }

    internal static void FormatText(TMP_FontAsset font, TMP_Text text, float x, float y, float w, float h, float size, Color tint,
        TextAlignmentOptions align = TextAlignmentOptions.Left)
    {
        Box(text.transform, x, y, w, h);
        if (font != null)
        {
            text.font = font;
            text.fontSharedMaterial = text.font.material;
        }
        text.enableAutoSizing = false;
        text.richText = true;
        text.margin = Vector4.zero;
        text.fontSize = size;
        text.fontStyle = FontStyles.Normal;
        text.characterSpacing = 0;
        text.textWrappingMode = TextWrappingModes.NoWrap;
        text.overflowMode = TextOverflowModes.Ellipsis;
        text.alignment = align;
        text.color = tint;
        text.raycastTarget = false;
    }

    internal static void FitTerminal(RectTransform window)
    {
        var area = ((RectTransform)window.parent).rect.size;
        if (area.x <= 0 || area.y <= 0) return;
        float extra = PlayerProgressionDebugPanel.IsAvailable ? 238 : 0;
        float scale = Mathf.Min(1, Mathf.Min((area.x - 24) / (PanelWidth + extra), (area.y - 24) / PanelHeight));
        window.localScale = Vector3.one * Mathf.Max(.01f, scale);
        window.anchoredPosition = new Vector2(-extra * scale * .5f, 0);
    }
}
