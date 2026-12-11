using UnityEngine;

/// <summary>아군 Behavior가 결정한 이동·조준·기본 공격을 캐릭터 입력으로 전달합니다.</summary>
internal sealed class AllyPlayerInputController : PlayerInputController
{
    private readonly PlayerAttack _attack;
    private readonly AllyPlayerShotPlanner _shots;
    private bool _attackHeld;

    public AllyPlayerInputController(PlayerInputHandler target, PlayerAttack attack, AllyPlayerShotPlanner shots)
        : base(target)
    {
        _attack = attack;
        _shots = shots;
    }

    public override void Activate()
    {
        if (_attack != null && _shots != null) _attack.SetPrimaryShotConstraint(_shots.AllowsPrimaryShot);
    }

    public override void Deactivate()
    {
        if (_attack != null && _shots != null) _attack.ClearPrimaryShotConstraint(_shots.AllowsPrimaryShot);
    }

    public void SetIntent(Vector2 move, Vector2 aimPoint, bool attackHeld)
    {
        var frame = new PlayerInputFrame
        {
            Move = Vector2.ClampMagnitude(move, 1f),
            AimPoint = aimPoint,
            HasAimTarget = PlayerAimUtility.IsValidDirection(aimPoint - (Vector2)Target.transform.position)
        };
        if (Target.PublishFrame(this, frame)) _attackHeld = attackHeld;
    }

    public override bool ResolvePrimaryAttack(bool canAttack) => canAttack && _attackHeld;

    public override void CancelAttackGesture() => _attackHeld = false;
}
