using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using UnityEngine;

/// <summary>호스트의 원격 캐릭터에 이동과 순서가 보장된 전투 입력을 전달합니다.</summary>
internal sealed class RemotePlayerInputController : PlayerInputController
{
    private Vector2 _move;
    private bool _dashPressed;
    private readonly Queue<FieldCombatAction> _commands = new();
    private readonly PlayerControlState _controls;
    private Vector2 _aim;
    private bool _fire, _precisionPressed, _holdQ, _holdE;
    internal FieldCombatAction Command { get; private set; }
    internal bool ReleasedPrimary => Command.Kind == FieldCombatKind.ReleaseFire;

    public RemotePlayerInputController(PlayerInputHandler target) : base(target) =>
        _controls = target.GetComponent<PlayerControlState>();

    internal void SetAim(Vector2 direction)
    {
        if (PlayerAimUtility.IsValidDirection(direction)) _aim = direction.normalized;
    }

    internal void Enqueue(FieldCombatAction action)
    {
        if (!action.IsRequest) return;
        // 밀린 입력을 무한히 재생하거나 버튼 해제만 잃어버리지 않습니다.
        if (_commands.Count >= 32) CancelActions();
        _commands.Enqueue(action);
    }

    internal void CancelActions()
    {
        _commands.Clear();
        _fire = _precisionPressed = _holdQ = _holdE = false;
        Command = default;
    }

    public override void Deactivate() => CancelActions();

    public void SetMovement(Vector2 direction, bool dashPressed)
    {
        _move = direction;
        // 같은 프레임에 뒤따른 이동 패킷이 대시 요청을 덮어쓰지 않게 합니다.
        _dashPressed |= dashPressed;
    }

    public override void SampleFrame()
    {
        if (_controls != null && !_controls.CanOperateCombat) CancelActions();
        // 교체와 발사가 같은 네트워크 틱에 도착해도 각 프레임의 선택·스킬·사격 순서를 지킵니다.
        Command = _commands.Count > 0 ? _commands.Dequeue() : default;
        _precisionPressed = false;
        bool aimed = false;
        switch (Command.Kind)
        {
            case FieldCombatKind.Fire: _fire = true; aimed = true; break;
            case FieldCombatKind.PrecisionFire:
                // 정밀 저격은 한 프레임만 소비합니다. 조준이 끝난 뒤 도착한 클릭은 일반 사격으로 넘기지 않습니다.
                _precisionPressed = Target.TryGetComponent(out PlayerPrecisionShotSkill precision) && precision.IsAiming;
                aimed = _precisionPressed;
                break;
            case FieldCombatKind.ReleaseFire: _fire = false; aimed = true; break;
            case FieldCombatKind.CancelFire: _fire = false; break;
            case FieldCombatKind.SkillQ: _holdQ |= Command.Slot == (byte)PlayerSkillId.CryoBurst; aimed = true; break;
            case FieldCombatKind.SkillE: _holdE |= Command.Slot == (byte)PlayerSkillId.CryoBurst; aimed = true; break;
            case FieldCombatKind.ReleaseQ: _holdQ = false; break;
            case FieldCombatKind.ReleaseE: _holdE = false; break;
            case FieldCombatKind.AnchorQ:
            case FieldCombatKind.AnchorE:
            case FieldCombatKind.PlaceSkillQ:
            case FieldCombatKind.PlaceSkillE:
            case FieldCombatKind.DeployTurretQ:
            case FieldCombatKind.DeployTurretE: aimed = true; break;
        }
        Vector2 target = new(Command.TargetX, Command.TargetY);
        if (aimed) SetAim(target - (Vector2)Target.transform.position);
        var frame = new PlayerInputFrame
        {
            Move = _move,
            Dash = _dashPressed,
            HasAimTarget = aimed || _aim != Vector2.zero,
            FaceMovement = true,
            AimPoint = aimed ? target : (Vector2)Target.transform.position + _aim * 20f,
            WeaponSlot = Command.Kind == FieldCombatKind.Equip ? Command.Slot : 0,
            WeaponScrollStep = Command.Kind == FieldCombatKind.NextWeapon ? 1 : Command.Kind == FieldCombatKind.PreviousWeapon ? -1 : 0,
            Reload = Command.Kind == FieldCombatKind.Reload,
            SkillQ = Command.Kind == FieldCombatKind.SkillQ,
            SkillE = Command.Kind == FieldCombatKind.SkillE
        };
        if (Target.PublishFrame(this, frame)) _dashPressed = false;
    }

    public override bool ResolvePrimaryAttack(bool canAttack)
    {
        if (!canAttack) _fire = false;
        return _fire;
    }
    public override bool IsSkillHeld(int slot) => slot == 0 ? _holdQ : _holdE;
    public override bool TryConsumePrimaryAttackPress(out Vector2 target)
    {
        target = Target.MouseWorldPosition;
        if (!_precisionPressed) return false;
        _precisionPressed = false;
        return true;
    }
    public override void CancelAttackGesture() => _fire = _precisionPressed = false;
}
