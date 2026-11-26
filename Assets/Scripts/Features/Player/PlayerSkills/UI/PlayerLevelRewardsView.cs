using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>ScrollRect의 위치에 맞춰 제작된 보상 행을 재사용합니다. 최대 레벨까지 UI를 런타임 생성하지 않습니다.</summary>
[DefaultExecutionOrder(600)]
public sealed class PlayerLevelRewardsView : MonoBehaviour
{
    [SerializeField] private ScrollRect _scroll;
    [SerializeField] private PlayerLevelRewardRow[] _rows;
    [SerializeField] private Button _claimAllButton;
    [SerializeField] private TMP_Text _claimAllText;
    [SerializeField, Min(20)] private float _rowHeight = 40;
    private PlayerInfo _owner;
    private PlayerExperience _experience;
    private PlayerBaseStats _stats;
    public bool IsConfigured => _scroll != null && _scroll.content != null && _scroll.viewport != null &&
        _claimAllButton != null && _claimAllText != null && _rows != null && _rows.Length >= 8 &&
        System.Array.TrueForAll(_rows, row => row != null && row.IsConfigured);
    private void OnEnable()
    { if (_claimAllButton != null) _claimAllButton.onClick.AddListener(ClaimAll); }
    public void Bind(PlayerInfo owner)
    {
        if (ReferenceEquals(_owner, owner)) return;
        _owner = owner;
        _experience = owner != null ? owner.GetComponent<PlayerExperience>() : null;
        _stats = owner != null ? owner.GetComponent<PlayerBaseStats>() : null;
        if (IsConfigured) { _scroll.verticalNormalizedPosition = 1; Refresh(); }
    }
    private void LateUpdate() => Refresh();
    internal void Refresh()
    {
        if (!IsConfigured) return;
        RefreshClaimAll();
        int count = _experience != null ? _experience.MaximumLevel - 1 : 0;
        _scroll.content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
            Mathf.Max(_scroll.viewport.rect.height, count * _rowHeight));
        int first = Mathf.Clamp(Mathf.FloorToInt(_scroll.content.anchoredPosition.y / _rowHeight), 0,
            Mathf.Max(0, count - _rows.Length));
        for (int i = 0; i < _rows.Length; i++)
        {
            int index = first + i;
            _rows[i].gameObject.SetActive(index < count);
            if (index >= count) continue;
            ((RectTransform)_rows[i].transform).anchoredPosition = new Vector2(0, -(index + .5f) * _rowHeight);
            _rows[i].Refresh(_stats, index + 2, _experience.Level);
        }
    }
    private void RefreshClaimAll()
    {
        int points = _stats != null ? _stats.ClaimableRewardPoints : 0;
        _claimAllText.text = points > 0 ? $"모두 받기 · 스탯 +{points}" : "받을 보상 없음";
        if (points > 0 && _experience != null && _stats != null)
        {
            int skill = 0, weapon = 0;
            for (int level = 2; level <= _experience.Level; level++)
                if (!_stats.IsRewardClaimed(level))
                { if (PlayerLevelTokenRewards.HasSkill(level)) skill++; if (PlayerLevelTokenRewards.HasWeapon(level)) weapon++; }
            string tokens = skill > 0 ? $"스킬 토큰 +{skill}" : "";
            if (weapon > 0) tokens += (tokens.Length > 0 ? " · " : "") + $"무기 토큰 +{weapon}";
            if (tokens.Length > 0) _claimAllText.text += "\n" + tokens;
        }
        _claimAllText.enableAutoSizing = true; _claimAllText.fontSizeMin = 11; _claimAllText.fontSizeMax = 16;
        _claimAllButton.interactable = _stats != null && _stats.CanClaimAllRewards;
    }
    private void ClaimAll()
    {
        GameInput.TryConsumePrimaryPointerPress();
        if (_stats != null) _stats.TryClaimAllRewards();
        Refresh();
    }
    private void OnDisable()
    {
        if (_claimAllButton != null) _claimAllButton.onClick.RemoveListener(ClaimAll);
        Bind(null);
    }
}
