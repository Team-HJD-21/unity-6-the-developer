using UnityEngine;
using TeamHJD.Game.Presentation.Scene;

/// <summary>
/// 플레이어 조작 입력(WASD, 조준, 공격, 폭탄, 스킬, 무기 교체 등) 수집 전담 컴포넌트
/// 
/// [채택 이유 및 대안 비교]
/// 1. 단일 책임 입력 수집 허브:
///    - 대안: 각 스크립트에서 Input.GetKeyDown을 직접 수집.
///    - 채택 이유: 입력 창구를 한곳으로 모아 일시정지, 대화 등의 상황에서 일괄 제어가 가능하며,
///      스킬 키 바인딩 변경 시 PlayerInputHandler만 수정하면 됩니다.
/// </summary>
[DefaultExecutionOrder(-200)]
public class PlayerInputHandler : MonoBehaviour
{

    // [이동 및 조준]
    public Vector2 MoveInput { get; private set; }
    public Vector2 AimDirection { get; private set; } = Vector2.down;
    public Vector2 MouseWorldPosition { get; private set; }
    public bool HasAimTarget { get; private set; }

    // [기본 공격 (LMB): UI·설치·포탑 선택 뒤 PlayerAttack이 최종 판정]
    public bool IsAttackPressed { get; private set; }

    // [E 슬롯 입력 — 선택된 스킬은 PlayerSkillController가 결정]
    public bool WasBombPressed { get; private set; }

    // [Q 슬롯 입력 — 선택된 스킬은 PlayerSkillController가 결정]
    public bool WasSkillQPressed { get; private set; }

    public bool WasRecoverPressed { get; private set; }
    public bool WasDashPressed { get; private set; }
    public bool WasReloadPressed { get; private set; }

    // [무기 교체 (Tab)]
    public bool WasWeaponSwitchPressed { get; private set; }
    public int RequestedWeaponSlot { get; private set; }
    public int WeaponScrollStep { get; private set; }

    private Camera _mainCamera;
    private PlayerSkillController _skills;
    private readonly PlayerAttackInputState _attackGesture = new();
    private bool _allyControlled;
    private bool _allyAttackHeld;
    internal bool IsAllyControlled => _allyControlled;

    private void Awake()
    {
        _mainCamera = FindAimCamera();
        _skills = GetComponent<PlayerSkillController>();
        MouseWorldPosition = transform.position;
    }

    private void OnEnable()
    {
        CameraManager.OutputChanged += OnCameraOutputChanged;
        _mainCamera = FindAimCamera();
    }

    private static Camera FindAimCamera()
    {
        var output = CameraManager.Current != null ? CameraManager.Current.OutputCamera : null;
        return output != null && output.isActiveAndEnabled ? output : Camera.main;
    }

    private void OnCameraOutputChanged(Camera camera)
    {
        _mainCamera = camera;
        if (!_allyControlled) HasAimTarget = false;
    }

    private bool TryProjectPointer(out Vector2 target)
    {
        target = default;
        // 우주선 전환 후에도 살아 있는 이전 카메라로 커서 좌표를 투영하지 않습니다.
        if (_mainCamera == null || !_mainCamera.isActiveAndEnabled || !_mainCamera.CompareTag("MainCamera"))
            _mainCamera = FindAimCamera();
        if (_mainCamera == null || !_mainCamera.isActiveAndEnabled) return false;
        var aimPlane = new Plane(Vector3.forward, transform.position);
        Ray pointerRay = _mainCamera.ScreenPointToRay(GameInput.PointerPosition);
        if (!aimPlane.Raycast(pointerRay, out float distance)) return false;
        target = pointerRay.GetPoint(distance);
        return true;
    }

    // 정밀 조준 중에는 카메라가 이동한 프레임에도 총구와 발사가 같은 커서 투영을 사용합니다.
    internal bool TryGetPrecisionTarget(out Vector2 target)
    {
        if (isActiveAndEnabled && !_allyControlled) return TryProjectPointer(out target);
        target = MouseWorldPosition;
        return HasAimTarget;
    }

    internal void SetAllyControl(bool enabled)
    {
        _allyControlled = enabled;
        CancelAttackGesture();
        MoveInput = Vector2.zero;
        HasAimTarget = false;
        WasBombPressed = WasSkillQPressed = WasRecoverPressed = WasDashPressed = WasReloadPressed = false;
        WasWeaponSwitchPressed = false;
        RequestedWeaponSlot = WeaponScrollStep = 0;
    }

    // 이동, 자세, 무기 조준에서 함께 읽는 캐릭터별 행동 값을 갱신합니다.
    internal void ApplyAllyIntent(Vector2 move, Vector2 aimPoint, bool attackHeld)
    {
        if (!_allyControlled || !isActiveAndEnabled) return;
        MoveInput = Vector2.ClampMagnitude(move, 1f);
        _allyAttackHeld = attackHeld;
        Vector2 direction = aimPoint - (Vector2)transform.position;
        HasAimTarget = PlayerAimUtility.IsValidDirection(direction);
        if (!HasAimTarget) return;
        MouseWorldPosition = aimPoint;
        AimDirection = direction.normalized;
    }

    private void Update()
    {
        if (_allyControlled) return;
        // 1. 이동 방향 (WASD 및 화살표)
        MoveInput = GameInput.Move;

        // 2. 마우스 조준 방향 및 월드 좌표
        HasAimTarget = TryProjectPointer(out var target);
        if (HasAimTarget)
        {
            MouseWorldPosition = target;
            Vector2 direction = target - (Vector2)transform.position;
            if (PlayerAimUtility.IsValidDirection(direction)) AimDirection = direction.normalized;
        }

        // UI가 클릭으로 닫히거나 설치가 취소되기 전의 입력 문맥을 보존합니다.
        IsAttackPressed = false;
        if (GameInput.PrimaryPointerWasPressedThisFrame && GameInput.IsPointerOverUi())
            GameInput.TryConsumePrimaryPointerPress();
        if (_skills != null && (_skills.IsPlacingSkill || _skills.IsPrecisionAiming))
            GameInput.ReservePrimaryPointerForPlacement();

        // 4. E 슬롯 입력 (단발)
        WasBombPressed = GameInput.WasPressedThisFrame(GameKey.E);

        // 5. Q 슬롯 입력 (단발)
        WasSkillQPressed = GameInput.WasPressedThisFrame(GameKey.Q);
        WasRecoverPressed = GameInput.WasPressedThisFrame(GameKey.F);
        WasDashPressed = GameInput.WasPressedThisFrame(GameKey.Space);
        WasReloadPressed = GameInput.WasPressedThisFrame(GameKey.R);

        // 6. 무기 교체 입력 (Tab 키 감지)
        WasWeaponSwitchPressed = GameInput.WasPressedThisFrame(GameKey.Tab);
        ReadWeaponSelection();
    }

    private void ReadWeaponSelection()
    {
        RequestedWeaponSlot = 0;
        if (GameInput.WasPressedThisFrame(GameKey.Digit1) || GameInput.WasPressedThisFrame(GameKey.Numpad1)) RequestedWeaponSlot = 1;
        else if (GameInput.WasPressedThisFrame(GameKey.Digit2) || GameInput.WasPressedThisFrame(GameKey.Numpad2)) RequestedWeaponSlot = 2;
        else if (GameInput.WasPressedThisFrame(GameKey.Digit3) || GameInput.WasPressedThisFrame(GameKey.Numpad3)) RequestedWeaponSlot = 3;
        else if (GameInput.WasPressedThisFrame(GameKey.Digit4) || GameInput.WasPressedThisFrame(GameKey.Numpad4)) RequestedWeaponSlot = 4;

        bool usesDebugCamera = GameInput.IsPressed(GameKey.LeftShift) || GameInput.IsPressed(GameKey.RightShift);
        bool overUi = GameInput.ScrollY != 0 && GameInput.IsPointerOverUi();
        WeaponScrollStep = usesDebugCamera || overUi ? 0 : -(int)GameInput.ScrollY;
    }

    public bool ResolvePrimaryAttack(bool canAttack)
    {
        if (_allyControlled) return IsAttackPressed = isActiveAndEnabled && canAttack && _allyAttackHeld;
        bool blocked = !isActiveAndEnabled || !canAttack || GameInput.PrimaryPointerWasConsumed ||
            GameInput.PrimaryPointerReservedForPlacement ||
            (GameInput.PrimaryPointerIsPressed && GameInput.IsPointerOverUi());
        IsAttackPressed = _attackGesture.Read(GameInput.PrimaryPointerIsPressed,
            GameInput.PrimaryPointerWasPressedThisFrame, blocked);
        return IsAttackPressed;
    }

    public void CancelAttackGesture()
    {
        _attackGesture.Reset();
        _allyAttackHeld = false;
        IsAttackPressed = false;
    }

    private void OnDisable()
    {
        CameraManager.OutputChanged -= OnCameraOutputChanged;
        _mainCamera = null;
        HasAimTarget = false;
        CancelAttackGesture();
        WasReloadPressed = false;
    }
}
