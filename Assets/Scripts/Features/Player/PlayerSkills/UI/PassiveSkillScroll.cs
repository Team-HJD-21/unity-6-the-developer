using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

[RequireComponent(typeof(ScrollRect))]
public sealed class PassiveSkillScroll : MonoBehaviour, IScrollHandler, IInitializePotentialDragHandler
{
    private ScrollRect _scroll;
    private float _target, _velocity, _last;
    private bool _moving;

    private void Awake() => _scroll = GetComponent<ScrollRect>();

    public void OnScroll(PointerEventData data)
    {
        if (data.scrollDelta.y == 0) return;
        float range = _scroll.content.rect.height * _scroll.content.localScale.y - _scroll.viewport.rect.height;
        if (range <= 0) return;
        _scroll.StopMovement();
        _last = _scroll.verticalNormalizedPosition;
        _target = Mathf.Clamp01((_moving ? _target : _last) + data.scrollDelta.y * 78f / range); // 연속 휠 입력은 이동 중인 위치 대신 목적지에 누적
        _moving = true;
    }

    private void Update()
    {
        if (!_moving) return;
        if (Mathf.Abs(_scroll.verticalNormalizedPosition - _last) > .001f)
        {
            CancelMotion();
            return;
        }
        _last = Mathf.SmoothDamp(_last, _target, ref _velocity, .11f, Mathf.Infinity, Time.unscaledDeltaTime);
        if (Mathf.Abs(_target - _last) < .0001f)
        {
            _last = _target;
            CancelMotion();
        }
        _scroll.verticalNormalizedPosition = _last;
    }

    public void OnInitializePotentialDrag(PointerEventData data) => CancelMotion();
    private void OnDisable() => CancelMotion();

    private void CancelMotion()
    {
        _moving = false;
        _velocity = 0;
    }
}
