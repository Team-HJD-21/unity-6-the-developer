using System;
using TeamHJD.Game.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>시뮬레이터의 화면 위아래에 통신 상태와 화자별 자막을 표시합니다.</summary>
internal sealed class PlayerTutorialDialogueView : IDisposable
{
    private static readonly Color Paper = MissionUiArt.Paper;
    private static readonly Color32 Gold = new(242, 202, 127, 255);
    private static readonly Color32 Mint = new(136, 222, 213, 255);
    private readonly CanvasGroup _screen, _caption;
    private readonly Image _shutter, _progress;
    private readonly Image[] _signal = new Image[9];
    private readonly Texture2D _shade;
    private readonly Image _portrait;
    private readonly TMP_Text _speaker, _text, _counter;

    internal PlayerTutorialDialogueView(Transform parent, TMP_FontAsset font)
    {
        var root = new GameObject("Tutorial Transmission", typeof(RectTransform), typeof(Canvas),
            typeof(CanvasScaler), typeof(GraphicRaycaster), typeof(CanvasGroup));
        root.transform.SetParent(parent, false);
        root.SetActive(false);
        var canvas = root.GetComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = 3000;
        var scaler = root.GetComponent<CanvasScaler>();
        scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
        scaler.referenceResolution = new Vector2(1920, 1080);
        scaler.matchWidthOrHeight = 1;
        _screen = root.GetComponent<CanvasGroup>();

        // 투명해진 뒤에도 마우스 입력이 뒤쪽 포탑 버튼이나 훈련 카드에 닿지 않게 합니다.
        _shutter = Strip("Shutter", root.transform, 0, 0, 1, 1, Color.black);
        _shutter.raycastTarget = true;
        // 화면 가장자리만 짙게 눌러 밝은 지형에서도 대사를 읽고 배경을 이어 볼 수 있게 합니다.
        _shade = new Texture2D(1, 64, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (int i = 0; i < _shade.height; i++)
        {
            float t = i / 63f;
            Color tone = Color.Lerp(new Color32(10, 18, 27, 255), new Color32(37, 62, 68, 255), t);
            tone.a = Mathf.SmoothStep(.98f, 0, (t - .24f) / .76f);
            _shade.SetPixel(0, i, tone);
        }
        _shade.Apply(false, true);
        var top = Area("Channel", root.transform, 0, .91f, 1, 1);
        Texture("Upper Fade", top, 0, -1, 1, 1, _shade).uvRect = new Rect(0, 1, 1, -1);
        Strip("Day Mark", top, .042f, .31f, .046f, .66f, Gold);
        Label("Day", top, .055f, 0, .17f, 1, 27, Gold).text = PlayerTutorialText.Get("channel.day");
        Label("Location", top, .17f, 0, .48f, 1, 29, Paper).text = PlayerTutorialText.Get("channel.location");
        Label("Click", top, .5f, 0, .68f, 1, 24, Paper, TextAlignmentOptions.Right).text = PlayerTutorialText.Get("channel.click");
        Key("Enter", .69f, .755f);
        Label("Next", top, .764f, 0, .825f, 1, 25, Paper).text = PlayerTutorialText.Get("channel.next");
        Key("Esc", .83f, .875f);
        Label("Skip", top, .884f, 0, .99f, 1, 25, Paper).text = PlayerTutorialText.Get("channel.skip");

        var bottom = Area("Letterbox", root.transform, 0, 0, 1, .226f);
        Texture("Lower Fade", bottom, 0, 0, 1, 1.57f, _shade);
        _caption = bottom.gameObject.AddComponent<CanvasGroup>();
        _portrait = Strip("Radio Portrait", bottom, .036f, .13f, .152f, .85f, Color.white);
        var fit = _portrait.gameObject.AddComponent<AspectRatioFitter>();
        fit.aspectMode = AspectRatioFitter.AspectMode.HeightControlsWidth;
        fit.aspectRatio = 1;
        _speaker = Label("Speaker", bottom, .17f, .63f, .26f, .87f, 34, Mint);
        _speaker.fontStyle = FontStyles.Bold;
        for (int i = 0; i < _signal.Length; i++)
        {
            float x = .265f + .005f * i;
            _signal[i] = Strip("Radio Signal", bottom, x, .68f, x + .0025f, .82f, Mint);
        }
        _counter = Label("Line", bottom, .75f, .63f, .953f, .87f, 26, Paper,
            TextAlignmentOptions.Right);
        var track = Strip("Line Track", bottom, .17f, .595f, .953f, .607f, new Color32(140, 180, 190, 110));
        _progress = Strip("Progress", track.transform, 0, 0, 1, 1, Mint);
        _text = Label("Dialogue", bottom, .17f, .015f, .953f, .54f, 39, Paper, TextAlignmentOptions.TopLeft);
        _text.textWrappingMode = TextWrappingModes.Normal;
        _text.enableAutoSizing = true;
        _text.fontSizeMin = 30;
        _text.fontSizeMax = 39;

        void Key(string key, float x, float right)
        {
            var face = Strip(key, top, x, .265f, right, .715f, Color.white);
            MissionUiArt.SkinKey(face);
            Label("Key", face.transform, 0, 0, 1, 1, 23, Paper, TextAlignmentOptions.Center).text = key;
        }

        TMP_Text Label(string name, Transform owner, float x, float y, float right, float topEdge,
            float size, Color color, TextAlignmentOptions alignment = TextAlignmentOptions.Left)
        {
            var label = Area(name, owner, x, y, right, topEdge).gameObject.AddComponent<TextMeshProUGUI>();
            label.font = font;
            label.fontSize = size;
            label.color = color;
            label.alignment = alignment;
            label.raycastTarget = false;
            return label;
        }
    }

    private static RectTransform Area(string name, Transform parent, float x, float y, float right, float top)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = new Vector2(x, y);
        rect.anchorMax = new Vector2(right, top);
        rect.offsetMin = rect.offsetMax = Vector2.zero;
        return rect;
    }

    private static Image Strip(string name, Transform parent, float x, float y, float right, float top, Color color)
    {
        var image = Area(name, parent, x, y, right, top).gameObject.AddComponent<Image>();
        image.color = color;
        image.raycastTarget = false;
        return image;
    }

    private static RawImage Texture(string name, Transform parent, float x, float y, float right, float top, Texture2D texture)
    {
        var image = Area(name, parent, x, y, right, top).gameObject.AddComponent<RawImage>();
        image.texture = texture;
        image.raycastTarget = false;
        return image;
    }

    internal void Show(string speaker, string text, int index, int count)
    {
        _screen.gameObject.SetActive(true);
        _screen.alpha = 1;
        _speaker.text = PlayerTutorialText.Get("speaker." + speaker);
        _speaker.color = _progress.color = speaker switch
        {
            "Developer" => Gold,
            "Guard" => new Color32(171, 201, 255, 255),
            _ => Mint
        };
        foreach (var bar in _signal) bar.color = _speaker.color;
        _progress.rectTransform.anchorMax = new Vector2((index + 1f) / count, 1);
        _portrait.sprite = Resources.Load<Sprite>("PlayerArt/" + speaker);
        _counter.text = $"{index + 1:00}   /   {count:00}";
        _text.text = text;
        Reveal(0, index == 0);
    }

    internal void Reveal(float elapsed, bool first)
    {
        _shutter.color = new Color(0, 0, 0, first ? Mathf.SmoothStep(1, .04f, elapsed / .55f) : .04f);
        _caption.alpha = Mathf.SmoothStep(0, 1, elapsed / .18f);
        for (int i = 0; i < _signal.Length; i++)
        {
            float pulse = Mathf.Abs(Mathf.Sin(elapsed * 9 + i * 2.3f) * Mathf.Cos(elapsed * 6 - i * .5f));
            _signal[i].rectTransform.localScale = new Vector3(1, .2f + pulse * .8f, 1);
        }
    }

    internal void FadeOut(float elapsed) => _screen.alpha = Mathf.SmoothStep(1, 0, elapsed / .38f);

    internal void Hide()
    {
        if (_screen != null) _screen.gameObject.SetActive(false);
    }

    public void Dispose()
    {
        if (_screen != null) UnityEngine.Object.Destroy(_screen.gameObject);
        UnityEngine.Object.Destroy(_shade);
    }
}
