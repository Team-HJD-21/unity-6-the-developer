using UnityEngine;

public sealed partial class PlayerControlState
{
    private bool _remoteFieldAuthority;
    private PlayerInputHandler _fieldInput;
    private PlayerMovement _fieldMovement;
    private PlayerInfo _fieldHealth;
    private PlayerSlowEffects _fieldEffects;

    public float FieldSpeedMultiplier => _fieldEffects != null ? _fieldEffects.SpeedMultiplier : 1f;
    public bool IsFieldMovementRooted => _fieldEffects != null && _fieldEffects.IsRooted;

    public void BindRemoteAuthority()
    {
        _fieldInput = GetComponent<PlayerInputHandler>();
        _fieldEffects = GetComponent<PlayerSlowEffects>();
        _remoteFieldAuthority = true;
        _fieldInput.UseRemoteMovement();
    }

    public void BindLocalReplica()
    {
        _fieldInput = GetComponent<PlayerInputHandler>();
        _fieldMovement = GetComponent<PlayerMovement>();
        _fieldHealth = GetComponent<PlayerInfo>();
        _fieldEffects = GetComponent<PlayerSlowEffects>();
        _fieldEffects?.BindReplica();
        _fieldMovement.FollowAuthorityPosition();
    }

    public Vector2 ReadLocalMovement(out bool dashPressed)
    {
        bool canMove = _fieldMovement.CanDriveMovement;
        dashPressed = canMove && _fieldInput.WasDashPressed;
        return canMove ? _fieldMovement.RequestedMovement : Vector2.zero;
    }

    public void ApplyRemoteMovement(Vector2 direction, bool dashPressed) =>
        _fieldInput.SetRemoteMovement(direction, dashPressed);

    public void ApplyAuthorityState(Vector2 position, int health, int maximumHealth, float speedMultiplier, bool rooted)
    {
        _fieldMovement.ApplyAuthorityPosition(position);
        _fieldHealth.ApplyAuthorityHealth(health, maximumHealth);
        _fieldEffects?.ApplyReplicaEffects(speedMultiplier, rooted);
    }
}
