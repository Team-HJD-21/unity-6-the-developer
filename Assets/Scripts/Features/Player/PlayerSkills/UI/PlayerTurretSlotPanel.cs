using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>스킬 사용 시 세 포탑의 상태·체력을 표시하고 선택한 슬롯의 설치 프리뷰를 엽니다.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(PlayerSkillHud))]
public sealed class PlayerTurretSlotPanel : MonoBehaviour
{
    [SerializeField] private GameObject _panel;
    [SerializeField] private Button[] _buttons;
    [SerializeField] private TMP_Text[] _statuses;
    [SerializeField] private Image[] _healthFills;
    [SerializeField] private Button _close;
    private PlayerSkillHud _hud;
    private PlayerSkillController _owner;
    private PlayerTurretSkill _skill;
    private CombatHudStyle _style;
    public bool IsConfigured => _panel != null && _close != null && _buttons != null && _buttons.Length == 3 &&
        _statuses != null && _statuses.Length == 3 && _healthFills != null && _healthFills.Length == 3 &&
        System.Array.TrueForAll(_buttons, b => b != null) && System.Array.TrueForAll(_statuses, t => t != null) &&
        System.Array.TrueForAll(_healthFills, i => i != null);

    private void Awake()
    {
        _hud = GetComponent<PlayerSkillHud>();
        if (!IsConfigured) { enabled = false; return; }
        _style = _hud.CombatPicker != null ? _hud.CombatPicker.Style : null;
        ApplyCombatStyle();
        for (int i = 0; i < _buttons.Length; i++)
        { int slot = i; _buttons[i].onClick.AddListener(() => Select(slot)); }
        _close.onClick.AddListener(Close);
        _panel.SetActive(false);
    }
    public bool Select(int slot)
    {
        bool selected = _skill != null && _skill.TrySelectSlot(slot);
        Refresh();
        return selected;
    }
    public void Close()
    {
        if (_skill != null && _skill.IsSelecting) _skill.CancelPlacement();
        if (_panel != null) _panel.SetActive(false);
    }
    private void LateUpdate() => Refresh();
    public void Refresh()
    {
        if (!IsConfigured) return;
        var owner = _hud != null ? _hud.Owner : null;
        if (_owner != owner)
        {
            Close(); _owner = owner;
            _skill = owner != null ? owner.GetComponent<PlayerTurretSkill>() : null;
        }
        bool visible = _skill != null && _skill.isActiveAndEnabled && _skill.IsSelecting && _hud.AreCombatControlsVisible && !_hud.IsOpen;
        _panel.SetActive(visible);
        if (!visible) return;
        for (int i = 0; i < _buttons.Length; i++)
        {
            bool exists = i < _skill.MaxTurretCount;
            _buttons[i].gameObject.SetActive(exists);
            if (!exists) continue;
            var slot = _skill.GetSlot(i);
            _buttons[i].interactable = _skill.CanSelectSlot(i);
            bool rebuilding = slot.Status == PlayerTurretInventory.SlotStatus.Rebuilding;
            string state = slot.Status == PlayerTurretInventory.SlotStatus.Deployed ? "설치됨"
                : rebuilding ? $"복구 중 {Mathf.CeilToInt(slot.Remaining)}초"
                : _skill.IsCooldown ? $"대기 중 {Mathf.CeilToInt(_skill.CurrentCooldownTimer)}초" : "설치 가능";
            // 비율의 float 오차로 60%가 61%로 표시되지 않게 경계만 보정합니다.
            int percent = slot.HealthRatio > 0 ? Mathf.Clamp(Mathf.CeilToInt(slot.HealthRatio * 100 - .0001f), 1, 100) : 0;
            _statuses[i].text = rebuilding ? state : $"{state}  {percent}%";
            _healthFills[i].rectTransform.anchorMax = new Vector2(slot.HealthRatio, 1);
            if (_style != null)
            {
                _statuses[i].color = rebuilding ? _style.Power : _buttons[i].interactable ? _style.Accent : _style.Text;
                _healthFills[i].color = _style.Health;
            }
        }
    }

    private void ApplyCombatStyle()
    {
        // 기능과 히트 영역이 연결된 기존 프리팹 요소에 전투 HUD 에셋을 적용합니다.
        if (_style == null) return;
        SetSurface(_panel.GetComponent<Image>(), "panel_surface");
        if (_panel.TryGetComponent<Outline>(out var outline))
        {
            outline.effectColor = new Color(.36f, .39f, .36f, .8f);
            outline.effectDistance = new Vector2(1, -1);
        }
        StyleText(_panel.transform.Find("Title")?.GetComponent<TMP_Text>(), "설치할 포탑 선택", 27);
        SetSurface(_close.image, "effect_surface");
        if (_close.GetComponentInChildren<TMP_Text>(true) is TMP_Text closeLabel)
            closeLabel.color = _style.Cancel;
        for (int i = 0; i < _buttons.Length; i++)
        {
            Button button = _buttons[i];
            SetSurface(button.image, "effect_surface");
            var colors = button.colors;
            colors.highlightedColor = _style.Accent;
            colors.selectedColor = _style.Accent;
            button.colors = colors;
            StyleText(button.transform.Find("Number")?.GetComponent<TMP_Text>(), $"포탑 {i + 1}", 22);
            StyleText(_statuses[i], "", 19);
            var statusRect = _statuses[i].rectTransform;
            statusRect.anchoredPosition = new Vector2(0, -21);
            statusRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, 40);
            if (_healthFills[i].transform.parent.TryGetComponent<Image>(out var track))
                track.color = new Color(.24f, .27f, .26f);
        }
    }

    private void SetSurface(Image image, string id)
    {
        var sprite = _style.Get(id);
        if (image == null || sprite == null) return;
        image.sprite = sprite;
        image.type = Image.Type.Sliced;
        image.color = Color.white;
    }

    private void StyleText(TMP_Text label, string caption, float size)
    {
        if (label == null) return;
        label.font = _style.BodyFont;
        label.enableAutoSizing = false;
        label.fontSize = size;
        label.color = _style.Text;
        label.lineSpacing = -3;
        label.textWrappingMode = TextWrappingModes.NoWrap;
        label.text = caption;
    }

    private void OnDisable() { Close(); _owner = null; _skill = null; }
}
