using TMPro;
using TeamHJD.Game.Presentation;
using UnityEngine;
using UnityEngine.UI;

/// <summary>설치물의 호버, 수리 및 복구에 공통 체력 카드를 표시하는 비상호작용 HUD입니다.</summary>
[DisallowMultipleComponent]
public sealed class PlayerInstallationHealthView : MonoBehaviour
{
    private const float RepairVerticalGap = 12f;
    [SerializeField] private Canvas _canvas;
    [SerializeField] private RectTransform _panel;
    [SerializeField] private Image _fill;
    [SerializeField] private TMP_Text _health;
    private MissionMeter _meter;
    public bool IsConfigured => _canvas != null && _panel != null && _fill != null && _health != null;
    public bool IsVisible => IsConfigured && _panel.gameObject.activeSelf;
    public string HealthText => _health != null ? _health.text : "";
    public float HealthRatio => _fill != null ? _fill.fillAmount : 0;
    private void Awake()
    {
        if (IsConfigured)
        {
            foreach (Image image in _panel.GetComponentsInChildren<Image>(true)) image.enabled = false;
            _meter = MissionMeter.Mount(_fill.rectTransform);
        }
        Hide();
    }
    public void Hide() { if (_panel != null) _panel.gameObject.SetActive(false); }

    public void Show(Camera camera, Vector3 anchor, float health, float maximum)
        => Show(camera, anchor, health, maximum, repairing: false, restoration: null);

    public void ShowRepair(Camera camera, Vector3 anchor, float health, float maximum)
        => Show(camera, anchor, health, maximum, repairing: true, restoration: null);

    public void ShowRestoration(Camera camera, Vector3 anchor, float progress, bool completed)
        => Show(camera, anchor, progress, 1f, repairing: true, restoration: completed ? 1f : Mathf.Min(progress, .999f));

    private void Show(Camera camera, Vector3 anchor, float health, float maximum, bool repairing, float? restoration)
    {
        if (!IsConfigured || camera == null || health <= 0 || maximum <= 0) { Hide(); return; }
        Vector3 screen = camera.WorldToScreenPoint(anchor);
        if (screen.z <= 0 || !RectTransformUtility.ScreenPointToLocalPointInRectangle(
            (RectTransform)_canvas.transform, screen, null, out var point)) { Hide(); return; }
        if (repairing)
        {
            point.x -= _panel.rect.center.x * _panel.localScale.x;
            point.y += RepairVerticalGap - _panel.rect.yMin * _panel.localScale.y;
        }
        _panel.anchoredPosition = point;
        _fill.fillAmount = Mathf.Clamp01(health / maximum);
        PresentMeter(_meter, _health, health, maximum, restoration);
        _panel.gameObject.SetActive(true);
    }

    /// <summary>포대 호버와 설치물 수리에서 같은 체력 눈금과 숫자를 그립니다.</summary>
    internal static void PresentMeter(MissionMeter meter, TMP_Text text, float health, float maximum, float? restoration = null)
    {
        float ratio = restoration ?? (maximum > 0 ? health / maximum : 0);
        meter?.Set(ratio, restoration.HasValue ? MissionUiArt.Power : MissionUiArt.Health, restoration.HasValue ? 5 : 8);
        if (text == null) return;
        if (restoration is float progress)
        {
            int percent = progress >= 1 ? 100 : Mathf.Min(99, Mathf.RoundToInt(progress * 100));
            text.text = $"복구 {percent}%";
        }
        else text.text = $"{Mathf.CeilToInt(health - .0001f)} / {Mathf.CeilToInt(maximum)}";
    }
}
