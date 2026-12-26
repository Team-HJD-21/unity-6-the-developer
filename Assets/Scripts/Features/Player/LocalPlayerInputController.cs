using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>키보드·마우스와 로컬 카메라를 캐릭터의 조작 입력으로 변환합니다.</summary>
internal sealed class LocalPlayerInputController : PlayerInputController
{
    private readonly PlayerSkillController _skills;
    private readonly PlayerAttackInputState _attackGesture = new();
    private Camera _mainCamera;

    public LocalPlayerInputController(PlayerInputHandler target) : base(target) =>
        _skills = target.GetComponent<PlayerSkillController>();

    public override void Activate()
    {
        CameraManager.OutputChanged += OnCameraOutputChanged;
        _mainCamera = FindAimCamera();
    }

    public override void Deactivate()
    {
        CameraManager.OutputChanged -= OnCameraOutputChanged;
        _mainCamera = null;
    }

    public override void SampleFrame()
    {
        // 메뉴가 닫히거나 설치가 취소되기 전의 클릭 문맥을 기록합니다.
        if (GameInput.PrimaryPointerWasPressedThisFrame && GameInput.IsPointerOverUi())
            GameInput.TryConsumePrimaryPointerPress();
        if (_skills != null && (_skills.IsPlacingSkill || _skills.IsPrecisionAiming))
            GameInput.ReservePrimaryPointerForPlacement();

        bool hasAim = TryGetPrecisionTarget(out var aimPoint);
        var frame = new PlayerInputFrame
        {
            Move = GameInput.Move,
            HasAimTarget = hasAim,
            AimPoint = aimPoint,
            SkillE = GameInput.WasPressedThisFrame(GameKey.E),
            SkillQ = GameInput.WasPressedThisFrame(GameKey.Q),
            Recover = GameInput.WasPressedThisFrame(GameKey.F),
            Dash = GameInput.WasPressedThisFrame(GameKey.Space),
            Reload = GameInput.WasPressedThisFrame(GameKey.R),
            SwitchWeapon = GameInput.WasPressedThisFrame(GameKey.Tab),
            WeaponSlot = ReadWeaponSlot(),
            WeaponScrollStep = ReadWeaponScroll()
        };
        Target.PublishFrame(this, frame);
    }

    // 차단·무기 변경에 의한 제스처 취소를 충전 사격의 버튼 해제와 구분합니다.
    internal bool ReleasedPrimary => UnityEngine.InputSystem.Mouse.current?.leftButton.wasReleasedThisFrame == true &&
        !GameInput.PrimaryPointerWasConsumed && !GameInput.PrimaryPointerReservedForPlacement && !GameInput.IsPointerOverUi();

    internal bool TappedPrimary => GameInput.PrimaryPointerWasPressedThisFrame && !GameInput.PrimaryPointerIsPressed &&
        ReleasedPrimary;

    public override bool ResolvePrimaryAttack(bool canAttack)
    {
        bool blocked = !canAttack || GameInput.PrimaryPointerWasConsumed ||
            GameInput.PrimaryPointerReservedForPlacement ||
            (GameInput.PrimaryPointerIsPressed && GameInput.IsPointerOverUi());
        return _attackGesture.Read(GameInput.PrimaryPointerIsPressed, GameInput.PrimaryPointerWasPressedThisFrame, blocked);
    }

    public override void CancelAttackGesture() => _attackGesture.Reset();

    public override bool IsSkillHeld(int slot) => GameInput.IsPressed(slot == 0 ? GameKey.Q : GameKey.E);

    public override bool TryConsumePrimaryAttackPress(out Vector2 target)
    {
        target = default;
        return GameInput.PrimaryPointerWasPressedThisFrame && !GameInput.IsPointerOverUi() &&
            TryGetPrecisionTarget(out target) && GameInput.TryConsumePrimaryPointerPress();
    }

    public override bool TryGetPrecisionTarget(out Vector2 target)
    {
        target = default;
        // 카메라가 바뀐 프레임의 정밀 조준에도 최신 커서 투영을 사용합니다.
        if (_mainCamera == null || !_mainCamera.isActiveAndEnabled || !_mainCamera.CompareTag("MainCamera"))
            _mainCamera = FindAimCamera();
        if (_mainCamera == null || !_mainCamera.isActiveAndEnabled) return false;
        var plane = new Plane(Vector3.forward, Target.transform.position);
        Ray ray = _mainCamera.ScreenPointToRay(GameInput.PointerPosition);
        if (!plane.Raycast(ray, out float distance)) return false;
        target = ray.GetPoint(distance);
        return true;
    }

    private void OnCameraOutputChanged(Camera camera)
    {
        _mainCamera = camera;
        Target.InvalidateAim(this);
    }

    private static Camera FindAimCamera()
    {
        var output = CameraManager.Current != null ? CameraManager.Current.OutputCamera : null;
        return output != null && output.isActiveAndEnabled ? output : Camera.main;
    }

    private static int ReadWeaponSlot()
    {
        if (GameInput.WasPressedThisFrame(GameKey.Digit1) || GameInput.WasPressedThisFrame(GameKey.Numpad1)) return 1;
        if (GameInput.WasPressedThisFrame(GameKey.Digit2) || GameInput.WasPressedThisFrame(GameKey.Numpad2)) return 2;
        if (GameInput.WasPressedThisFrame(GameKey.Digit3) || GameInput.WasPressedThisFrame(GameKey.Numpad3)) return 3;
        if (GameInput.WasPressedThisFrame(GameKey.Digit4) || GameInput.WasPressedThisFrame(GameKey.Numpad4)) return 4;
        return 0;
    }

    private static int ReadWeaponScroll()
    {
        bool usesDebugCamera = GameInput.IsPressed(GameKey.LeftShift) || GameInput.IsPressed(GameKey.RightShift);
        bool overUi = GameInput.ScrollY != 0 && GameInput.IsPointerOverUi();
        return usesDebugCamera || overUi ? 0 : -(int)GameInput.ScrollY;
    }
}
