using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>설치물 호버 정보와 스패너 타격 수리의 가로 체력바를 표시하는 비상호작용 HUD입니다.</summary>
[DisallowMultipleComponent]
public sealed class PlayerInstallationHealthView : MonoBehaviour
{
    [SerializeField] private Canvas _canvas;
    [SerializeField] private RectTransform _panel;
    [SerializeField] private Image _fill;
    [SerializeField] private TMP_Text _health;
    [SerializeField] private Image _repairLeftCap, _repairRightCap;
    private Image _background, _track;
    private Color _hoverFillColor, _hoverTrackColor;
    private Vector2 _hoverTrackSize;
    private bool _styleCached, _hoverBackgroundEnabled, _hoverNumbersVisible;
    public bool IsConfigured => _canvas != null && _panel != null && _fill != null && _health != null;
    public bool IsVisible => IsConfigured && _panel.gameObject.activeSelf;
    public string HealthText => _health != null ? _health.text : "";
    public float HealthRatio => _fill != null ? _fill.fillAmount : 0;
    private void Awake() => Hide();
    public void Hide() { if (_panel != null) _panel.gameObject.SetActive(false); }
    public void Show(Camera camera, Vector3 anchor, float health, float maximum)
        => Show(camera, anchor, health, maximum, repairing: false);

    /// <summary>포탑 중앙에 숫자 없는 흰색 가로 체력바를 표시합니다. 수리 입력을 처리하지 않습니다.</summary>
    public void ShowRepair(Camera camera, Vector3 anchor, float health, float maximum)
        => Show(camera, anchor, health, maximum, repairing: true);

    private void Show(Camera camera, Vector3 anchor, float health, float maximum, bool repairing)
    {
        if (!IsConfigured || camera == null || health <= 0 || maximum <= 0) { Hide(); return; }
        Vector3 screen = camera.WorldToScreenPoint(anchor);
        if (screen.z <= 0 || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
            (RectTransform)_canvas.transform, screen, null, out var point)) { Hide(); return; }
        SetRepairStyle(repairing);
        _panel.anchoredPosition = point;
        if (repairing && _track != null)
        {
            // 호버 카드 하단에 있던 바 자체의 중심을 포탑 중심에 맞춥니다.
            Vector2 offset = _panel.InverseTransformPoint(_track.rectTransform.TransformPoint(_track.rectTransform.rect.center));
            _panel.anchoredPosition -= offset;
        }
        _fill.fillAmount = Mathf.Clamp01(health / maximum);
        _health.text = $"{Mathf.CeilToInt(health - .0001f)} / {Mathf.CeilToInt(maximum)}";
        _panel.gameObject.SetActive(true);
    }

    private void SetRepairStyle(bool repairing)
    {
        if (!_styleCached)
        {
            _background = _panel.GetComponent<Image>();
            _track = _fill.transform.parent.GetComponent<Image>();
            _hoverFillColor = _fill.color;
            _hoverNumbersVisible = _health.gameObject.activeSelf;
            _hoverBackgroundEnabled = _background != null && _background.enabled;
            if (_track != null) { _hoverTrackColor = _track.color; _hoverTrackSize = _track.rectTransform.sizeDelta; }
            _styleCached = true;
        }
        _fill.color = repairing ? Color.white : _hoverFillColor;
        if (_repairLeftCap != null) _repairLeftCap.gameObject.SetActive(repairing);
        if (_repairRightCap != null) _repairRightCap.gameObject.SetActive(repairing);
        _health.gameObject.SetActive(!repairing && _hoverNumbersVisible);
        if (_background != null) _background.enabled = !repairing && _hoverBackgroundEnabled;
        if (_track != null)
        {
            _track.color = repairing ? new Color(.15f, .18f, .2f, .9f) : _hoverTrackColor;
            _track.rectTransform.sizeDelta = repairing ? new Vector2(144, 8) : _hoverTrackSize;
        }
    }
}
