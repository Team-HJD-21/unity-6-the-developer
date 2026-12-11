using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TeamHJD.Game.Presentation
{
    /// <summary>설정 슬라이더의 현재 포커스와 마우스 위치를 트랙 옆에 표시합니다.</summary>
    [RequireComponent(typeof(Slider))]
    public sealed class SettingsSliderFocus : MonoBehaviour,
        ISelectHandler, IDeselectHandler, IPointerEnterHandler, IPointerExitHandler
    {
        private Image _mark;
        private bool _selected, _hovered;

        public void Bind(Image mark)
        {
            _mark = mark;
            _mark.canvasRenderer.SetAlpha(0);
        }

        public void OnSelect(BaseEventData eventData) { _selected = true; Refresh(); }
        public void OnDeselect(BaseEventData eventData) { _selected = false; Refresh(); }
        public void OnPointerEnter(PointerEventData eventData) { _hovered = true; Refresh(); }
        public void OnPointerExit(PointerEventData eventData) { _hovered = false; Refresh(); }

        private void Refresh()
        {
            if (_mark != null)
                _mark.CrossFadeAlpha(_selected ? 1 : _hovered ? .6f : 0, .12f, ignoreTimeScale: true);
        }

        private void OnDisable()
        {
            _selected = _hovered = false;
            if (_mark != null) _mark.CrossFadeAlpha(0, 0, ignoreTimeScale: true);
        }
    }
}
