using UnityEngine;

public sealed partial class PlayerControlState
{
    private bool _remoteFieldAuthority;
    private PlayerInputHandler _fieldInput;
    private PlayerMovement _fieldMovement;
    private PlayerInfo _fieldHealth;

    public void BindRemoteAuthority()
    {
        _fieldInput = GetComponent<PlayerInputHandler>();
        _remoteFieldAuthority = true;
        _fieldInput.UseRemoteMovement();
    }

    public void BindLocalReplica()
    {
        _fieldInput = GetComponent<PlayerInputHandler>();
        _fieldMovement = GetComponent<PlayerMovement>();
        _fieldHealth = GetComponent<PlayerInfo>();
        _fieldMovement.FollowAuthorityPosition();
    }

    public Vector2 ReadLocalMovement(out bool dashPressed)
    {
        bool canMove = _fieldMovement.CanAcceptInput;
        dashPressed = canMove && _fieldInput.WasDashPressed;
        return canMove ? _fieldMovement.RequestedMovement : Vector2.zero;
    }

    public void ApplyRemoteMovement(Vector2 direction, bool dashPressed) =>
        _fieldInput.SetRemoteMovement(direction, dashPressed);

    public void ApplyAuthorityState(Vector2 position, int health, int maximumHealth)
    {
        _fieldMovement.ApplyAuthorityPosition(position);
        _fieldHealth.ApplyAuthorityHealth(health, maximumHealth);
    }
}
