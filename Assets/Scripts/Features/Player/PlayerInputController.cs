using UnityEngine;

/// <summary>한 캐릭터의 조작권을 가진 컨트롤러가 전달하는 입력입니다.</summary>
internal struct PlayerInputFrame
{
    public Vector2 Move, AimPoint;
    public bool HasAimTarget, SkillE, SkillQ, Recover, Dash, Reload, SwitchWeapon;
    public bool FaceMovement;
    public int WeaponSlot, WeaponScrollStep;
}

/// <summary>캐릭터의 조작권과 입력 수집 수명을 연결하는 공통 계약입니다.</summary>
internal abstract class PlayerInputController
{
    public PlayerInputHandler Target { get; }

    protected PlayerInputController(PlayerInputHandler target) => Target = target;

    public virtual void Activate() { }
    public virtual void Deactivate() { }
    public virtual void SampleFrame() { }
    public virtual bool IsSkillHeld(int slot) => false;
    public abstract bool ResolvePrimaryAttack(bool canAttack);
    public abstract void CancelAttackGesture();

    public virtual bool TryGetPrecisionTarget(out Vector2 target)
    {
        target = Target.MouseWorldPosition;
        return Target.HasAimTarget;
    }

    public virtual bool TryConsumePrimaryAttackPress(out Vector2 target)
    {
        target = default;
        return false;
    }
}
