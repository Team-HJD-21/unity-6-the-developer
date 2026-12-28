using TeamHJD.Game.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;

/// <summary>우주선 강화 테이블에 접근한 로컬 플레이어가 F로 기존 스킬 화면을 바로 열 수 있게 합니다.</summary>
[DisallowMultipleComponent]
[DefaultExecutionOrder(-305)]
public sealed class PlayerSkillUpgradeStation : MonoBehaviour
{
    [SerializeField] private GameObject _prompt;
    [SerializeField, Min(.1f)] private float _interactionRange = 3f;

    private PlayerStatusPanel _panel;
    private GameObject _ownedEvents;

    internal bool IsInRange(Vector2 position) => isActiveAndEnabled &&
        (position - (Vector2)transform.position).sqrMagnitude <= _interactionRange * _interactionRange;

    private void Update()
    {
        if (_panel != null && _panel.IsOpenAtSkillStation(this))
        {
            if (!_panel.CanUseSkillStation || !IsInRange(_panel.Owner.transform.position) ||
                GameInput.WasPressedThisFrame(GameKey.F)) Close();
            else EnsureUiInput();
            return;
        }

        ReleaseUiInput();
        _panel = null;
        PlayerStatusPanel visitor = FindVisitor();
        if (visitor != null && GameInput.WasPressedThisFrame(GameKey.F) && !IsEditingText() &&
            visitor.TryOpenAtSkillStation(this))
        {
            _panel = visitor;
            ShowPrompt(false);
            EnsureUiInput();
            return;
        }
        ShowPrompt(visitor != null);
    }

    private PlayerStatusPanel FindVisitor()
    {
        PlayerStatusPanel closest = null;
        float bestDistance = _interactionRange * _interactionRange;
        foreach (var panel in PlayerStatusPanel.ActivePanels)
        {
            if (panel == null || !panel.CanUseSkillStation || panel.IsSkillTreeOpen) continue;
            float distance = ((Vector2)(panel.Owner.transform.position - transform.position)).sqrMagnitude;
            if (distance > bestDistance) continue;
            closest = panel;
            bestDistance = distance;
        }
        return closest;
    }

    private static bool IsEditingText()
    {
        var selected = EventSystem.current?.currentSelectedGameObject;
        return selected != null && selected.TryGetComponent<TMP_InputField>(out var field) && field.isFocused;
    }

    private void ShowPrompt(bool visible)
    {
        if (_prompt != null && _prompt.activeSelf != visible) _prompt.SetActive(visible);
    }

    private void EnsureUiInput()
    {
        if (EventSystem.current != null || _ownedEvents != null) return;
        _ownedEvents = new GameObject("Skill Upgrade EventSystem", typeof(EventSystem), typeof(InputSystemUIInputModule));
        _ownedEvents.transform.SetParent(transform, false);
    }

    private void ReleaseUiInput()
    {
        if (_ownedEvents == null) return;
        _ownedEvents.SetActive(false);
        Destroy(_ownedEvents);
        _ownedEvents = null;
    }

    private void Close()
    {
        if (_panel != null && _panel.IsOpenAtSkillStation(this)) _panel.Close();
        _panel = null;
        ShowPrompt(false);
        ReleaseUiInput();
    }

    private void OnDisable() => Close();
}
