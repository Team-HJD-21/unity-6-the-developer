using System;
using UnityEngine;

/// <summary>현재 조작권을 가진 컨트롤러의 입력을 이동·무기·스킬에 전달합니다.</summary>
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

    private PlayerInputController _controller;
    private bool _controllerActive;

    private PlayerInputController Controller => _controller ??= new LocalPlayerInputController(this);
    internal PlayerInputController ActiveController => isActiveAndEnabled ? _controller : null;

    private void Awake() => MouseWorldPosition = transform.position;

    private void OnEnable()
    {
        _controllerActive = true;
        Controller.Activate();
    }

    // 호스트의 원격 캐릭터에 네트워크 입력 조작권을 연결합니다.
    internal void UseRemoteMovement()
    {
        if (_controller is not RemotePlayerInputController)
            Possess(new RemotePlayerInputController(this));
    }

    internal void SetRemoteMovement(Vector2 direction, bool dashPressed)
    {
        if (_controller is RemotePlayerInputController remote)
            remote.SetMovement(direction, dashPressed);
    }

    private void Update()
    {
        IsAttackPressed = false;
        Controller.SampleFrame();
    }

    internal void Possess(PlayerInputController controller)
    {
        if (controller == null) throw new ArgumentNullException(nameof(controller));
        if (controller.Target != this) throw new ArgumentException("Controller belongs to a different player.", nameof(controller));
        if (ReferenceEquals(_controller, controller)) return;

        if (_controllerActive) _controller?.Deactivate();
        ClearFrame();
        _controller = controller;
        _controller.CancelAttackGesture();
        if (_controllerActive) _controller.Activate();
    }

    internal bool PublishFrame(PlayerInputController controller, in PlayerInputFrame frame)
    {
        if (!isActiveAndEnabled || !ReferenceEquals(_controller, controller)) return false;
        MoveInput = frame.Move;
        HasAimTarget = frame.HasAimTarget;
        if (HasAimTarget)
        {
            MouseWorldPosition = frame.AimPoint;
            Vector2 direction = frame.AimPoint - (Vector2)transform.position;
            if (PlayerAimUtility.IsValidDirection(direction)) AimDirection = direction.normalized;
        }
        else if (frame.FaceMovement && frame.Move.sqrMagnitude > .001f)
            AimDirection = frame.Move.normalized;
        WasBombPressed = frame.SkillE;
        WasSkillQPressed = frame.SkillQ;
        WasRecoverPressed = frame.Recover;
        WasDashPressed = frame.Dash;
        WasReloadPressed = frame.Reload;
        WasWeaponSwitchPressed = frame.SwitchWeapon;
        RequestedWeaponSlot = frame.WeaponSlot;
        WeaponScrollStep = frame.WeaponScrollStep;
        return true;
    }

    internal void InvalidateAim(PlayerInputController controller)
    {
        if (ReferenceEquals(_controller, controller)) HasAimTarget = false;
    }

    internal bool TryGetPrecisionTarget(out Vector2 target)
    {
        if (isActiveAndEnabled) return Controller.TryGetPrecisionTarget(out target);
        target = MouseWorldPosition;
        return HasAimTarget;
    }

    internal bool TryConsumePrimaryAttackPress(out Vector2 target)
    {
        target = default;
        return isActiveAndEnabled && Controller.TryConsumePrimaryAttackPress(out target);
    }

    public bool ResolvePrimaryAttack(bool canAttack) =>
        IsAttackPressed = Controller.ResolvePrimaryAttack(isActiveAndEnabled && canAttack);

    public void CancelAttackGesture()
    {
        _controller?.CancelAttackGesture();
        IsAttackPressed = false;
    }

    private void OnDisable()
    {
        _controllerActive = false;
        _controller?.Deactivate();
        ClearFrame();
    }

    private void ClearFrame()
    {
        CancelAttackGesture();
        MoveInput = Vector2.zero;
        HasAimTarget = false;
        WasBombPressed = WasSkillQPressed = WasRecoverPressed = WasDashPressed = WasReloadPressed = false;
        WasWeaponSwitchPressed = false;
        RequestedWeaponSlot = WeaponScrollStep = 0;
    }
}
