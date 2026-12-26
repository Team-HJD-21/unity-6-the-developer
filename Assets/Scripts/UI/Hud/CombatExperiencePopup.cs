// 실제 경험치 획득 이벤트가 재사용하는 World Space UI입니다. 게임 수치나 별도 XP 원본을 소유하지 않습니다.
using TMPro;
using TeamHJD.Game.Presentation;
using UnityEngine;

[DefaultExecutionOrder(1100)]
public sealed class CombatExperiencePopup : MonoBehaviour
{
    public TMP_Text Label;
    public CanvasGroup Group;
    private Transform _target;
    private Camera _camera;
    private TacticalCommandController _tactical;
    private float _started;
    private float _pixelScale = 1;
    public void Show(Transform target, Camera camera, int amount, float pixelScale = 1,
        TacticalCommandController tactical = null)
    {
        _target = target; _camera = camera; _started = Time.unscaledTime;
        _tactical = tactical;
        _pixelScale = Mathf.Max(.1f, pixelScale);
        Label.text = $"+{amount} XP";
        Group.alpha = 0;
        gameObject.SetActive(true);
    }

    private void LateUpdate()
    {
        if (_target == null || _camera == null) { gameObject.SetActive(false); return; }
        float t = Time.unscaledTime - _started;
        if (t >= 1.1f) { gameObject.SetActive(false); return; }
        Vector3 target = _camera.WorldToScreenPoint(_target.position);
        if (HudPresentationVisibility.IsSuppressed || target.z <= 0)
        {
            Group.alpha = 0;
            return;
        }

        Vector2 center = (Vector2)target + new Vector2(-65, 85 + 30 * CombatHudMotion.Sigmoid(t / 1.1f)) * _pixelScale;
        Vector2 size = Label.rectTransform.rect.size * _pixelScale;
        if (_tactical != null && !_tactical.TryPlaceFieldExperience(new Rect(center - size * .5f, size),
                _camera.pixelRect, out center))
        {
            Group.alpha = 0;
            return;
        }

        float halfHeight = _camera.orthographic ? _camera.orthographicSize :
            target.z * Mathf.Tan(_camera.fieldOfView * .5f * Mathf.Deg2Rad);
        float units = 2 * halfHeight * _pixelScale / Mathf.Max(1, _camera.pixelHeight);
        transform.localScale = Vector3.one * units;
        transform.rotation = _camera.transform.rotation;
        transform.position = _camera.ScreenToWorldPoint(new Vector3(center.x, center.y, target.z));
        Group.alpha = t < .12f ? CombatHudMotion.Sigmoid(t / .12f) : t < .65f ? 1 : 1 - CombatHudMotion.Sigmoid((t - .65f) / .45f);
    }
}
