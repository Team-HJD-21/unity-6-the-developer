using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>아군 Behavior가 결정한 이동·조준·기본 공격을 캐릭터 입력으로 전달합니다.</summary>
internal sealed class AllyPlayerInputController : PlayerInputController
{
    private const float MoveEaseSeconds = .15f;
    private const float TurnDirectionDot = .995f;
    private readonly PlayerAttack _attack;
    private readonly AllyPlayerShotPlanner _shots;
    private bool _attackHeld;
    private Vector2 _moveStart, _moveDirection, _appliedMove;
    private float _moveElapsed;

    internal AllyPlayerShotPlanner Shots => _shots;

    public AllyPlayerInputController(PlayerInputHandler target)
        : base(target)
    {
        _attack = target.GetComponent<PlayerAttack>();
        var weapons = target.GetComponent<PlayerWeaponSelection>();
        if (_attack != null && weapons != null) _shots = new AllyPlayerShotPlanner(_attack, weapons, target);
    }

    public override void Activate()
    {
        if (_attack != null && _shots != null) _attack.SetPrimaryShotConstraint(_shots.AllowsPrimaryShot);
    }

    public override void Deactivate()
    {
        ResetMoveEase();
        if (_attack != null && _shots != null) _attack.ClearPrimaryShotConstraint(_shots.AllowsPrimaryShot);
    }

    public void SetIntent(Vector2 move, Vector2 aimPoint, bool attackHeld)
        => SetIntent(new AllyPlayerActionIntent(AllyPlayerActionIntent.Progress.Running,
            move, aimPoint, attack: attackHeld));

    internal void SetIntent(in AllyPlayerActionIntent intent, bool easeMovement = false)
    {
        Vector2 position = Target.transform.position;
        Vector2 move = intent.DashDestination.HasValue
            ? (intent.DashDestination.Value - position).normalized : intent.Move;
        if (easeMovement && !intent.DashDestination.HasValue && move != Vector2.zero)
            move = EaseMove(move);
        else
            ResetMoveEase();
        var frame = new PlayerInputFrame
        {
            Move = Vector2.ClampMagnitude(move, 1f),
            AimPoint = intent.AimPoint,
            HasAimTarget = intent.HasAimTarget && PlayerAimUtility.IsValidDirection(intent.AimPoint - position),
            WeaponSlot = intent.Weapon.HasValue ? PlayerWeaponSlotMapping.GetSlot(intent.Weapon.Value) : 0,
            Reload = intent.Reload,
            Dash = intent.DashDestination.HasValue
        };
        if (Target.PublishFrame(this, frame)) _attackHeld = intent.Attack;
    }

    private Vector2 EaseMove(Vector2 move)
    {
        Vector2 direction = move.normalized;
        if (_moveDirection == Vector2.zero || Vector2.Dot(_moveDirection, direction) < TurnDirectionDot)
        {
            _moveStart = _appliedMove;
            _moveDirection = direction;
            _moveElapsed = 0f;
        }

        _moveElapsed = Mathf.Min(MoveEaseSeconds, _moveElapsed + FieldSimulationTime.DeltaTime(Target));
        float progress = _moveElapsed / MoveEaseSeconds;
        _appliedMove = Vector2.Lerp(_moveStart, move, progress * progress);
        return _appliedMove;
    }

    private void ResetMoveEase()
    {
        _moveStart = _moveDirection = _appliedMove = Vector2.zero;
        _moveElapsed = 0f;
    }

    public override bool ResolvePrimaryAttack(bool canAttack) => canAttack && _attackHeld;

    public override void CancelAttackGesture() => _attackHeld = false;
}
