using UnityEngine;
using UnityEngine.UI;
using TMPro;
using TeamHJD.Game.Presentation;

/// <summary>HUD와 독립된 제작 Canvas입니다. 입력과 게임 시간을 소유하지 않습니다.</summary>
public sealed class FieldEntryAnnouncement : MonoBehaviour
{
    public CanvasGroup Group;
    public Image Backdrop, MaskGraphic, ScanGraphic;
    public Material RevealMaterial;
    [Range(.001f, .05f)] public float ScanWidth = .014f;
    private Material _mask, _scan;
    private TMP_Text _message;
    private float _messageSize;
    private MissionMeter _returnMeter;
    private TMP_Text _returnLabel;
    /// <summary>기존 스캔 문구의 내용만 바꿉니다. 폰트·재질·Canvas는 재사용합니다.</summary>
    public void SetMessage(string message)
    {
        if (_message == null)
        {
            _message = GetComponentInChildren<TMP_Text>(true);
            if (_message == null) throw new System.InvalidOperationException("Field announcement requires its authored message.");
            _messageSize = _message.fontSize;
        }
        _message.text = message;
        _message.textWrappingMode = TextWrappingModes.NoWrap;
        _message.enableAutoSizing = true; _message.fontSizeMax = _messageSize; _message.fontSizeMin = Mathf.Min(32, _messageSize);
    }
    public void SetVictoryMessage(string message)
    {
        SetMessage(message);
        _message.fontSizeMax = 86;
        if (_returnMeter != null) return;

        // 진입용 스캔 마스크는 한 줄 높이입니다. 귀환 안내는 전체 Canvas에서 표시합니다.
        if (!TryGetComponent<CanvasGroup>(out var fullCanvas))
            fullCanvas = gameObject.AddComponent<CanvasGroup>();
        Group = fullCanvas;
        Group.blocksRaycasts = Group.interactable = false;
        var content = new GameObject("Victory content", typeof(RectTransform));
        var surface = (RectTransform)content.transform;
        surface.SetParent(transform, false);
        surface.anchorMin = Vector2.zero;
        surface.anchorMax = Vector2.one;
        surface.offsetMin = surface.offsetMax = Vector2.zero;
        MaskGraphic.gameObject.SetActive(false);
        ScanGraphic.gameObject.SetActive(false);

        var shade = new GameObject("Victory lower shade", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        var shadeRect = (RectTransform)shade.transform;
        shadeRect.SetParent(surface, false);
        shadeRect.anchorMin = Vector2.zero;
        shadeRect.anchorMax = new Vector2(1, .57f);
        shadeRect.offsetMin = shadeRect.offsetMax = Vector2.zero;
        var shadeImage = shade.GetComponent<Image>();
        MissionUiArt.UseSprite(shadeImage, MissionUiArt.ReturnShade, Color.white);
        shadeImage.raycastTarget = false;
        MissionFocusGradient.Mount(surface, new Color(.71f, .62f, .36f, .20f));

        var title = _message.rectTransform;
        title.SetParent(surface, false);
        title.anchorMin = title.anchorMax = new Vector2(.08f, .28f);
        title.pivot = new Vector2(0, .5f);
        title.anchoredPosition = Vector2.zero;
        title.sizeDelta = new Vector2(990, 98);
        _message.alignment = TextAlignmentOptions.MidlineLeft;
        _message.color = MissionUiArt.Paper;

        _returnLabel = Instantiate(_message, title.parent);
        _returnLabel.name = "Return to spaceship";
        _returnLabel.enableAutoSizing = false;
        _returnLabel.fontSize = 25;
        _returnLabel.raycastTarget = false;
        _returnLabel.rectTransform.anchoredPosition = new Vector2(0, -71);
        _returnLabel.rectTransform.sizeDelta = new Vector2(355, 35);
        var meter = new GameObject("Return guide lights", typeof(RectTransform));
        var rect = (RectTransform)meter.transform;
        rect.SetParent(title.parent, false);
        rect.anchorMin = rect.anchorMax = title.anchorMin;
        rect.pivot = title.pivot;
        rect.anchoredPosition = new Vector2(0, -103);
        rect.sizeDelta = new Vector2(325, 12);
        _returnMeter = MissionMeter.Mount(rect);
    }

    public void ShowReturnTime(float remaining, float duration)
    {
        if (_returnMeter == null) return;
        _returnMeter.Set(duration > 0 ? remaining / duration : 0, MissionUiArt.Return, 5);
        _returnLabel.SetText("우주선으로 귀환   {0:0}초", Mathf.CeilToInt(remaining));
    }
    private void Awake()
    {
        _mask = new Material(RevealMaterial); _scan = new Material(RevealMaterial);
        _mask.SetFloat("_ScanOnly", 0); _scan.SetFloat("_ScanOnly", 1);
        _scan.SetFloat("_ScanWidth", ScanWidth);
        MaskGraphic.material = _mask; ScanGraphic.material = _scan;
        Group.alpha = 0; Group.blocksRaycasts = Group.interactable = false;
        SetBackdropOpacity(0);
        Apply(1); ScanGraphic.enabled = false;
    }
    public void SetBackdropOpacity(float alpha)
    {
        if (Backdrop == null) return;
        Backdrop.color = new Color(0, 0, 0, Mathf.Clamp01(alpha));
        Backdrop.enabled = alpha > .001f;
    }

    // HUD가 비활성화되면 Render를 다시 호출하지 않아도 글자와 스캔이 함께 사라져야 한다.
    public void HideMessage()
    {
        if (Group != null) Group.alpha = 0;
        if (ScanGraphic != null) ScanGraphic.enabled = false;
    }

    public void Render(float elapsed, float fade, float hold, float erase)
    {
        bool erasing = elapsed >= fade + hold;
        float reveal = erasing ? 1 - Mathf.Clamp01((elapsed - fade - hold) / Mathf.Max(.001f, erase)) : 1;
        Group.alpha = reveal <= 0 ? 0 : Mathf.SmoothStep(0, 1, elapsed / Mathf.Max(.001f, fade));
        if (_returnMeter != null) return;
        ScanGraphic.enabled = erasing && reveal > 0;
        Apply(reveal);
    }
    private void Apply(float reveal)
    {
        _mask.SetFloat("_Reveal", reveal); _scan.SetFloat("_Reveal", reveal);
        MaskGraphic.materialForRendering.SetFloat("_Reveal", reveal);
        ScanGraphic.materialForRendering.SetFloat("_Reveal", reveal);
        ScanGraphic.materialForRendering.SetFloat("_ScanOnly", 1);
    }
    private void OnDestroy()
    { if (_mask != null) Destroy(_mask); if (_scan != null) Destroy(_scan); }
}
