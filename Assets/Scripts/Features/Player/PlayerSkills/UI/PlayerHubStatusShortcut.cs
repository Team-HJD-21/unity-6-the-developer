using UnityEngine;
using UnityEngine.UI;
using TeamHJD.Game.Presentation;

/// <summary>우주선의 로컬 상태창을 열 수 있을 때만 기존 I 입력과 같은 동작을 제공합니다.</summary>
[RequireComponent(typeof(Button), typeof(CanvasGroup))]
public sealed class PlayerHubStatusShortcut : MonoBehaviour
{
    public PlayerStatusPanel Panel;
    private Button _button;
    private CanvasGroup _group;
    private PlayerInfo _actor;
    private PlayerControlState _controls;

    private void Awake()
    {
        _button = GetComponent<Button>();
        MissionUiArt.SkinButton(_button);
        _group = GetComponent<CanvasGroup>();
        SetAvailable(false);
    }

    private void OnEnable() => _button.onClick.AddListener(Open);
    private void OnDisable() => _button.onClick.RemoveListener(Open);

    private void LateUpdate()
    {
        if (Panel == null) { SetAvailable(false); return; }
        if (_actor != Panel.Owner)
        {
            _actor = Panel.Owner;
            _controls = _actor != null ? _actor.GetComponent<PlayerControlState>() : null;
        }
        SetAvailable(_actor != null && !Panel.IsOpen && (_controls == null || !_controls.IsBlocked));
    }

    private void Open() => Panel.TryOpen();

    private void SetAvailable(bool available)
    {
        _group.alpha = Mathf.MoveTowards(_group.alpha, available ? 1 : 0, Time.unscaledDeltaTime / .13f);
        _group.blocksRaycasts = _group.interactable = available;
    }
}
