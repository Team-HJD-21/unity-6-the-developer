using TeamHJD.Game.Contracts;
using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>명시적으로 바인딩한 로컬 플레이어와 같은 Scene의 설치물에만 체력 HUD를 띄웁니다.</summary>
[DisallowMultipleComponent]
public sealed class PlayerInstallationHealthHud : MonoBehaviour, ILocalInputConsumer
{
    [SerializeField] private PlayerInstallationHealthView _viewPrefab;
    private PlayerInstallationHealthView _view;
    private PlayerControlState _controls;
    private PlayerInfo _health;
    private IInputBlocker _input;
    private Transform _repairTarget;
    private SpriteRenderer _repairBase;
    private double _repairVisibleUntil;
    private bool _completedRestoration;
    public PlayerInstallationHealthView View => _view;
    internal bool UsesUnifiedFieldCard { get; set; }

    internal bool TryGetFieldRepair(out FieldTurretBase turret, out float? restoration)
    {
        turret = null;
        restoration = null;
        if (!HasRepairTarget() || !_repairTarget.TryGetComponent(out turret)) return false;
        if (_completedRestoration) restoration = 1;
        else if (turret.IsDestroyed) restoration = Mathf.Min(PlayerTurretRestoreProgress.GetProgress(turret), .999f);
        return !restoration.HasValue || restoration.Value > 0;
    }
    private void Awake() { _controls = GetComponent<PlayerControlState>(); _health = GetComponent<PlayerInfo>(); }
    public void BindInputBlocker(IInputBlocker input) { _input = input; EnsureView(); }
    private void EnsureView()
    {
        if (_input == null || !isActiveAndEnabled || _view != null || _viewPrefab == null) return;
        _view = Instantiate(_viewPrefab);
        SceneManager.MoveGameObjectToScene(_view.gameObject, gameObject.scene);
    }
    private void OnEnable() => EnsureView();
    private void OnDisable() => RemoveView();
    private void OnDestroy() => RemoveView();
    private void RemoveView()
    {
        _repairTarget = null;
        _repairBase = null;
        if (_view == null) return;
        _view.Hide(); Destroy(_view.gameObject); _view = null;
    }
    private void LateUpdate()
    {
        if (_view == null) return;
        var output = CameraManager.Current != null ? CameraManager.Current.OutputCamera : null;
        var camera = output != null && output.isActiveAndEnabled ? output : Camera.main;
        if (camera == null) { _view?.Hide(); return; }
        var plane = new Plane(Vector3.forward, transform.position);
        var ray = camera.ScreenPointToRay(GameInput.PointerPosition);
        if (!plane.Raycast(ray, out float distance)) { _view?.Hide(); return; }
        Refresh(camera, ray.GetPoint(distance), GameInput.IsPointerOverUi());
    }
    public void Refresh(Camera camera, Vector2 pointer, bool overUi)
    {
        if (_view == null) return;
        if (!isActiveAndEnabled || _input == null || _input.IsBlocked || camera == null ||
            !camera.isActiveAndEnabled || _health == null || _health.IsDestroyed ||
            (_controls != null && (_controls.IsBlocked || _controls.IsInSpaceship)))
        { _view.Hide(); return; }
        if (TryShowRepair(camera)) return;
        if (overUi) { _view.Hide(); return; }
        PlayerInstallationHealthTarget selected = null;
        Vector3 anchor = default;
        float nearest = float.PositiveInfinity;
        foreach (var target in PlayerInstallationHealthTarget.ActiveInstances)
        {
            if (target == null || target.gameObject.scene != gameObject.scene || !target.TryHover(pointer, out var candidate)) continue;
            float distance = ((Vector2)candidate - pointer).sqrMagnitude;
            if (distance >= nearest) continue;
            nearest = distance; selected = target; anchor = candidate;
        }
        if (selected == null) _view.Hide();
        else _view.Show(camera, anchor, selected.Health, selected.MaxHealth);
    }
    public void ShowRepairTarget(Transform target, bool completedRestoration = false)
    {
        if (target == null || target.gameObject.scene != gameObject.scene) return;
        EnsureView();
        if (_repairTarget != target)
        {
            _repairTarget = target;
            _repairBase = target.Find("Base")?.GetComponent<SpriteRenderer>();
            if (_repairBase == null) _repairBase = target.GetComponent<SpriteRenderer>();
        }
        _completedRestoration = completedRestoration;
        _repairVisibleUntil = FieldSimulationTime.Seconds(this) + 1.5;
    }
    private bool TryShowRepair(Camera camera)
    {
        if (!HasRepairTarget()) return false;
        var field = _repairTarget.GetComponent<FieldTurretBase>();
        if (field != null && UsesUnifiedFieldCard) { _view.Hide(); return true; }
        // 포신이 돌아도 카드가 움직이지 않도록 고정 본체의 윗변을 기준으로 삼습니다.
        Vector3 anchor = _repairTarget.position;
        if (_repairBase != null && _repairBase.sprite != null)
        {
            Bounds bounds = _repairBase.bounds;
            anchor = new Vector3(bounds.center.x, bounds.max.y, bounds.center.z);
        }
        if (field != null && (field.IsDestroyed || _completedRestoration))
        {
            float progress = field.IsDestroyed ? PlayerTurretRestoreProgress.GetProgress(field) : 1f;
            if (progress <= 0f) return false;
            _view.ShowRestoration(camera, anchor, progress, completed: !field.IsDestroyed);
            return true;
        }
        var player = _repairTarget.GetComponent<PlayerTurretHealth>();
        float health = field != null ? field.CurrentHealth : player != null ? player.Health : 0;
        float maximum = field != null ? field.MaxHealth : player != null ? player.MaxHealth : 0;
        if (health <= 0 || maximum <= 0) return false;
        _view.ShowRepair(camera, anchor, health, maximum);
        return true;
    }

    private bool HasRepairTarget() => _repairTarget != null && _repairTarget.gameObject.activeInHierarchy &&
        _repairTarget.gameObject.scene == gameObject.scene && FieldSimulationTime.Seconds(this) < _repairVisibleUntil;
}
