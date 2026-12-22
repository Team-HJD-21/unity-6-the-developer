using TeamHJD.Game.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>보스 전투와 훈련장에서 로컬 플레이어 대시의 준비와 충전 상태를 표시합니다.</summary>
[DisallowMultipleComponent]
public sealed class PlayerDashHud : MonoBehaviour
{
    private static readonly Vector2 ReadoutSize = new(152, 62);
    [SerializeField] private PlayerSkillHud _skillHud;
    [SerializeField] private CanvasGroup _group;
    [SerializeField] private Image _cooldownFill;
    [SerializeField] private TMP_Text _status;
    [SerializeField] private CombatSkillSlotFeedback _inputFeedback;
    [SerializeField] private Color _readyColor = new(.35f, .95f, 1f);
    [SerializeField] private Color _blockedColor = new(.55f, .63f, .66f);
    private PlayerSkillController _boundPlayer;
    private PlayerDash _dash;
    private MissionMeter _meter;
    private Graphic _icon;
    public PlayerDash Owner => _dash;
    internal bool ShowInTutorial { get; set; }
    public bool IsConfigured => _skillHud != null && _group != null && _cooldownFill != null && _status != null;

    private void Awake()
    {
        if (!IsConfigured) Debug.LogError("[PlayerDashHud] Connect the authored Skill HUD, CanvasGroup, fill and status label.", this);
        else ConfigureReadout();
    }

    private void ConfigureReadout()
    {
        if (_status.transform.parent is not RectTransform face || face.name != "Dash Card Face") return;
        var root = (RectTransform)transform;
        root.anchorMin = root.anchorMax = Vector2.zero;
        root.pivot = Vector2.one * .5f;
        root.sizeDelta = ReadoutSize;
        var weaponPanel = GetComponentInParent<CombatWeaponStack>()?.PanelRect;
        if (weaponPanel != null)
        {
            // 같은 하단 기준으로 총기판 오른쪽 여백에 대시 상태를 붙입니다.
            root.anchoredPosition = weaponPanel.anchoredPosition +
                new Vector2(weaponPanel.rect.width + 12 + ReadoutSize.x * .5f, ReadoutSize.y * .5f);
        }
        face.sizeDelta = root.sizeDelta;
        face.localScale = Vector3.one;
        foreach (var graphic in face.GetComponentsInChildren<Graphic>(true))
        {
            graphic.enabled = false;
            graphic.raycastTarget = false;
        }
        var surface = MissionUiArt.SkinEquipmentPanel(face, "V6 Surface", "V6 Panel Edge", MissionUiArt.Well);
        if (surface != null) surface.enabled = true;
        _status.text = "SPACE";
        _status.fontSize = 15;
        _status.enabled = true;
        Place(_status.rectTransform, new Vector2(30, 11), new Vector2(72, 20));
        if (face.Find("Dash")?.GetComponent<Image>() is Image art)
        {
            _icon = art;
            art.preserveAspect = true;
            art.enabled = true;
            Place(art.rectTransform, new Vector2(-42, 0), new Vector2(53, 34));
        }
        _meter = MissionMeter.Mount(face);
        Place(_meter.rectTransform, new Vector2(28, -12), new Vector2(76, 8));
        if (_inputFeedback?.Overlay != null)
        {
            var overlay = _inputFeedback.Overlay;
            MissionUiArt.UseSprite(overlay, MissionUiArt.Well, Color.clear);
            overlay.enabled = true;
            overlay.raycastTarget = false;
            Place(overlay.rectTransform, Vector2.zero, root.sizeDelta);
        }
        _group.alpha = 0;
    }

    private static void Place(RectTransform part, Vector2 position, Vector2 size)
    {
        part.anchorMin = part.anchorMax = part.pivot = Vector2.one * .5f;
        part.anchoredPosition = position;
        part.sizeDelta = size;
    }

    private void LateUpdate()
    {
        if (!IsConfigured) return;
        if (_boundPlayer != _skillHud.Owner)
        {
            if (_dash != null) _dash.DashInputAttempted -= OnDashInput;
            _boundPlayer = _skillHud.Owner;
            _dash = _boundPlayer != null ? _boundPlayer.GetComponent<PlayerDash>() : null;
            if (_dash != null) _dash.DashInputAttempted += OnDashInput;
        }
        bool visible = (_skillHud.IsBattleLayout || ShowInTutorial) && _skillHud.AreCombatControlsVisible &&
            _dash != null && _dash.isActiveAndEnabled;
        _group.alpha = visible ? 1 : 0;
        if (!visible) return;
        float charge = 1 - _dash.CooldownProgress;
        if (_meter != null) _meter.Set(charge, _dash.IsReady ? MissionUiArt.Power : _blockedColor, 6);
        _status.color = _dash.IsReady ? _readyColor : _blockedColor;
        if (_icon != null) _icon.color = _status.color;
    }

    private void OnDisable()
    {
        if (_dash != null) _dash.DashInputAttempted -= OnDashInput;
        _boundPlayer = null;
        _dash = null;
        if (_group != null) _group.alpha = 0;
    }
    private void OnDashInput(bool accepted) { if (_inputFeedback != null) _inputFeedback.Press(accepted); }
}
