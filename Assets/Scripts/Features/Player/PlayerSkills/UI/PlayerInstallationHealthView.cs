using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>설치물의 호버, 수리 및 복구에 공통 체력 카드를 표시하는 비상호작용 HUD입니다.</summary>
[DisallowMultipleComponent]
public sealed class PlayerInstallationHealthView : MonoBehaviour
{
    private const float RepairScale = 1.35f;
    [SerializeField] private Canvas _canvas;
    [SerializeField] private RectTransform _panel;
    [SerializeField] private Image _fill;
    [SerializeField] private TMP_Text _health;
    private Vector3 _hoverScale;
    public bool IsConfigured => _canvas != null && _panel != null && _fill != null && _health != null;
    public bool IsVisible => IsConfigured && _panel.gameObject.activeSelf;
    public string HealthText => _health != null ? _health.text : "";
    public float HealthRatio => _fill != null ? _fill.fillAmount : 0;
    private void Awake()
    {
        if (_panel != null) _hoverScale = _panel.localScale;
        Hide();
    }
    public void Hide() { if (_panel != null) _panel.gameObject.SetActive(false); }

    public void Show(Camera camera, Vector3 anchor, float health, float maximum)
        => Show(camera, anchor, health, maximum, repairing: false, label: null);

    public void ShowRepair(Camera camera, Vector3 anchor, float health, float maximum)
        => Show(camera, anchor, health, maximum, repairing: true, label: null);

    public void ShowRestoration(Camera camera, Vector3 anchor, float progress, bool completed)
    {
        int percent = completed ? 100 : Mathf.Min(99, Mathf.RoundToInt(progress * 100f));
        Show(camera, anchor, progress, 1f, repairing: true, label: $"복구 {percent}%");
    }

    private void Show(Camera camera, Vector3 anchor, float health, float maximum, bool repairing, string label)
    {
        if (!IsConfigured || camera == null || health <= 0 || maximum <= 0) { Hide(); return; }
        Vector3 screen = camera.WorldToScreenPoint(anchor);
        if (screen.z <= 0 || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
            (RectTransform)_canvas.transform, screen, null, out var point)) { Hide(); return; }
        _panel.localScale = _hoverScale * (repairing ? RepairScale : 1f);
        if (repairing)
            point -= Vector2.Scale(_panel.rect.center, _panel.localScale);
        _panel.anchoredPosition = point;
        _fill.fillAmount = Mathf.Clamp01(health / maximum);
        _health.text = label ?? $"{Mathf.CeilToInt(health - .0001f)} / {Mathf.CeilToInt(maximum)}";
        _panel.gameObject.SetActive(true);
    }
}
