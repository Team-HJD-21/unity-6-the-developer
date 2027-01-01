using TeamHJD.Game.Presentation;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using UnityEngine.U2D;
using UnityEngine.UI;

/// <summary>Brain의 행동과 카메라 위치가 갱신된 뒤 선택한 대상의 중심에 Ally 표식을 표시합니다.</summary>
[DisallowMultipleComponent, RequireComponent(typeof(AllyPlayerBrain)), DefaultExecutionOrder(1100)]
public sealed class AllyPlayerCrosshair : MonoBehaviour
{
    [SerializeField] private Texture2D _combat;
    [SerializeField] private Texture2D _repair;
    [SerializeField] private Texture2D _restore;
    [SerializeField] private Color _color = new(.1f, .9f, .8f, .8f);

    private AllyPlayerBrain _brain;
    private Transform _target;
    private SpriteRenderer _body;
    private Sprite _sprite;
    private Vector3 _localCenter;
    private TacticalCommandController _tactical;
    private Canvas _canvas;
    private RawImage _icon;

    private void Awake() => _brain = GetComponent<AllyPlayerBrain>();

    private void LateUpdate()
    {
        var action = _brain.StageAction;
        var texture = action.Action switch
        {
            AllyPlayerDecision.State.Combat => _combat,
            AllyPlayerDecision.State.Repair => _repair,
            AllyPlayerDecision.State.Restore => _restore,
            _ => null
        };
        if (texture == null || !_brain.isActiveAndEnabled || action.Target == null ||
            !action.Target.gameObject.activeInHierarchy || action.Target.gameObject.scene != gameObject.scene ||
            HudPresentationVisibility.IsWorldFeedbackSuppressed || Time.timeScale == 0f)
        {
            Hide();
            return;
        }

        if (_target != action.Target)
        {
            _target = action.Target;
            // 터렛은 회전하는 포신과 사거리 표시를 제외한 고정 받침을 기준으로 합니다.
            _body = _target.Find("Base")?.GetComponent<SpriteRenderer>();
            if (_body == null) _body = _target.GetComponent<SpriteRenderer>();
        }

        var camera = CameraManager.Current != null ? CameraManager.Current.OutputCamera : Camera.main;
        if (camera == null || !camera.isActiveAndEnabled || _body == null || !_body.enabled ||
            !_body.gameObject.activeInHierarchy || _body.sprite == null || _body.forceRenderingOff || _body.color.a <= 0f)
        {
            Hide();
            return;
        }

        Vector3 center = GetVisualCenter();
        Vector3 screen = camera.WorldToScreenPoint(center);
        if (screen.z <= 0 || !camera.pixelRect.Contains((Vector2)screen))
        {
            Hide();
            return;
        }

        if (_canvas == null || _canvas.gameObject.scene != gameObject.scene) BindView();
        if (_tactical != null && !_tactical.CanPresentFieldPoint(center))
        {
            Hide();
            return;
        }

        if (_canvas.targetDisplay != camera.targetDisplay) _canvas.targetDisplay = camera.targetDisplay;
        _icon.texture = texture;
        _icon.color = _color;
        _icon.rectTransform.position = (Vector2)screen;
        _canvas.enabled = true;
    }

    private Vector3 GetVisualCenter()
    {
        // 발 피벗과 투명 여백이 있는 적은 현재 애니메이션 프레임의 메시 중심을 사용합니다.
        if (_sprite != _body.sprite)
        {
            _sprite = _body.sprite;
            var vertices = _sprite.GetVertexAttribute<Vector3>(VertexAttribute.Position);
            var bounds = vertices.Length == 0 ? _sprite.bounds : new Bounds(vertices[0], Vector3.zero);
            for (int i = 1; i < vertices.Length; i++) bounds.Encapsulate(vertices[i]);
            _localCenter = bounds.center;
        }
        Vector3 center = _localCenter;
        if (_body.flipX) center.x = -center.x;
        if (_body.flipY) center.y = -center.y;
        return _body.transform.TransformPoint(center);
    }

    private void BindView()
    {
        if (_canvas == null)
        {
            _canvas = new GameObject("Ally Crosshair", typeof(Canvas)).GetComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _icon = new GameObject("Target", typeof(RawImage)).GetComponent<RawImage>();
            _icon.rectTransform.SetParent(_canvas.transform, false);
            _icon.rectTransform.sizeDelta = new Vector2(38.4f, 38.4f);
            _icon.raycastTarget = false;
        }
        SceneManager.MoveGameObjectToScene(_canvas.gameObject, gameObject.scene);
        _tactical = null;
        foreach (var tactical in FindObjectsByType<TacticalCommandController>(FindObjectsSortMode.None))
        {
            if (tactical.gameObject.scene != gameObject.scene) continue;
            _tactical = tactical;
            break;
        }
    }

    private void Hide()
    {
        if (_canvas != null) _canvas.enabled = false;
    }

    private void OnDisable() => Hide();

    private void OnDestroy()
    {
        if (_canvas != null) Destroy(_canvas.gameObject);
    }
}
