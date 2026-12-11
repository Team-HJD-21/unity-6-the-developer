using UnityEngine;

/// <summary>호스트의 원격 플레이어에게 클라이언트가 보낸 이동과 대시를 전달합니다.</summary>
internal sealed class RemotePlayerInputController : PlayerInputController
{
    private Vector2 _move;
    private bool _dashPressed;

    public RemotePlayerInputController(PlayerInputHandler target) : base(target) { }

    public void SetMovement(Vector2 direction, bool dashPressed)
    {
        _move = direction;
        // 같은 프레임에 뒤따른 이동 패킷이 대시 요청을 덮어쓰지 않게 합니다.
        _dashPressed |= dashPressed;
    }

    public override void SampleFrame()
    {
        var frame = new PlayerInputFrame
        {
            Move = _move,
            Dash = _dashPressed,
            FaceMovement = true
        };
        if (Target.PublishFrame(this, frame)) _dashPressed = false;
    }

    public override bool ResolvePrimaryAttack(bool canAttack) => false;
    public override void CancelAttackGesture() { }
}
