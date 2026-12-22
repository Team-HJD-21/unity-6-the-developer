using System;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>Q/E를 누른 동안 냉기를 모으고 놓을 때 현재 원 안의 적에게 냉각 피해를 줍니다.</summary>
// 냉각총 외형이 현재 프레임의 총구를 갱신한 뒤 분사 위치를 읽습니다.
[DefaultExecutionOrder(210)]
[DisallowMultipleComponent]
public sealed partial class PlayerCryoBurstSkill : PlayerSkillBase
{
    public const float MaximumChargeSeconds = 5f;
    internal const float FullFreezeSeconds = 2f;
    public const float RechargeSeconds = 35f;
    private const float MinimumRadius = 1.5f;
    [SerializeField, Min(MinimumRadius)] private float _maximumRadius = 16f;
    [SerializeField, Min(1f)] private float _maximumDamage = 90f;
    [SerializeField, Range(0f, .95f)] private float _maximumSlow = .6f;
    [SerializeField, Min(.1f)] private float _slowDuration = 3f;

    private readonly PlayerSupportTargets _targets = new();
    private PlayerWeaponSelection _selection;
    private PlayerWeaponVisual _weaponVisual;
    private PlayerCryoSpray _spray;
    private PlayerInputHandler _input;
    private PlayerInputController _chargeOwner;
    private PlayerInfo _health;
    private PlayerDash _dash;
    private PlayerDirectionalColliders _feet;
    private PlayerMatchPresence _presence;
    private double _startedAt, _readyAt;
    private int _slot, _castScene;

    public override PlayerSkillId Id => PlayerSkillId.CryoBurst;
    public override bool HasPrefab => _selection != null && _selection.IsWeaponAuthored(WeaponType.CryoBlaster);
    public override float CooldownDuration => RechargeSeconds;
    public override float RemainingCooldown => (float)Math.Max(0, _readyAt - Now);
    public override int AvailableCount => IsCharging || RemainingCooldown > 0 ? 0 : 1;
    public override bool IsReady => base.IsReady && CanContinue;
    internal float SlowDuration => _slowDuration;
    internal bool IsCharging => _chargeOwner != null;
    internal float EffectDamage => _maximumDamage * UpgradeMultiplier;
    private double Now => FieldSimulationTime.Seconds(this);
    private Vector2 Center => _feet != null && _feet.isActiveAndEnabled ? _feet.GroundPosition : (Vector2)transform.position;
    private bool CanContinue => _health != null && !_health.IsDestroyed && _health.curHp > 0 &&
        (_dash == null || !_dash.IsDashing);
    private float Charge => Mathf.Clamp01((float)(Now - _startedAt) / MaximumChargeSeconds);
    private float Radius(float charge) => Mathf.Lerp(MinimumRadius, _maximumRadius, charge);

    protected override void Awake()
    {
        base.Awake();
        _selection = GetComponent<PlayerWeaponSelection>();
        _weaponVisual = GetComponent<PlayerWeaponVisual>();
        _spray = GetComponent<PlayerCryoSpray>();
        _input = GetComponent<PlayerInputHandler>();
        _health = GetComponent<PlayerInfo>();
        _dash = GetComponent<PlayerDash>();
        _feet = GetComponent<PlayerDirectionalColliders>();
    }

    protected override bool TryActivate()
    {
        if (Controller == null || Controller.IsPrecisionAiming || !HasAuthority()) return false;
        int slot = Controller.Loadout.Q == Id ? 0 : 1;
        var owner = _input?.ActiveController;
        if (owner == null || !(owner.IsSkillHeld(slot) || (slot == 0 ? _input.WasSkillQPressed : _input.WasBombPressed)))
            return false;
        HideBurstVisual();
        _chargeOwner = owner;
        _slot = slot;
        _castScene = gameObject.scene.handle;
        _startedAt = Now;
        _selection.SetCryoStance(true);
        _input.CancelAttackGesture();
        GetComponent<PlayerMovement>()?.StopImmediately();
        GetComponent<PlayerSkillCastPresentation>()?.Cancel();
        GetComponent<PlayerSpriteMotion>()?.CancelToolAction();
        return true;
    }

    private bool HasAuthority()
    {
        if (_presence == null) _presence = GetComponent<PlayerMatchPresence>();
        var network = Unity.Netcode.NetworkManager.Singleton;
        return (network == null || !network.IsListening || network.IsServer) &&
            (_presence == null || _presence.TimeSource == null || _presence.CanReport);
    }

    // 입력 주체가 바뀌거나 전투에서 이탈하면 취소합니다. 실제 키 해제만 방출로 이어집니다.
    internal void TickCharge()
    {
        if (!IsCharging) return;
        PlayerSkillId equipped = _slot == 0 ? Controller.Loadout.Q : Controller.Loadout.E;
        if (_input.ActiveController != _chargeOwner || equipped != Id || !CanContinue || !HasAuthority() ||
            _castScene != gameObject.scene.handle || !Controller.IsCandidate(Id))
        {
            CancelCharge();
            return;
        }
        if (!Controller.CanUse)
        {
            if (ControlState == null || !ControlState.IsFieldPaused || ControlState.IsBlocked) CancelCharge();
            return;
        }
        if (!FieldSimulationTime.CanAdvance(this) || _chargeOwner.IsSkillHeld(_slot)) return;
        float charge = Charge;
        Vector2 center = Center;
        float radius = Radius(charge);
        CancelCharge();
        _readyAt = Now + RechargeSeconds;
        ApplyBurst(center, radius, charge, null);
        Vector2? projectedCenter = null;
        if (TryGetComponent<PlayerHologramSkill>(out var echo) && echo.Active)
        {
            projectedCenter = echo.Translate(center);
            ApplyBurst(projectedCenter.Value, radius, charge, echo);
        }
        StartBurstVisual(center, radius, projectedCenter);
    }

    private void ApplyBurst(Vector2 center, float radius, float charge, PlayerHologramSkill echo)
    {
        if (charge <= 0f) return;
        int damage = Mathf.RoundToInt(EffectDamage * charge * (echo != null ? echo.Power : 1));
        var drone = GetComponent<PlayerAttackDroneSkill>();
        float speedMultiplier = 1f - _maximumSlow * charge;
        Physics2D.SyncTransforms();
        foreach (var target in _targets.Within(this, center, radius))
        {
            if (target == null || (damage > 0 && !target.TryTakeDamage(damage, AttackSourceType.Player))) continue;
            if (target != null && !target.IsDead && target.TryGetComponent<IAttackSlowEffectReceiver>(out var receiver))
            {
                // 적은 가장 강한 감속만 사용합니다. 빙결이 끝나면 남은 3초 동안 일반 감속이 이어집니다.
                bool frozen = charge >= 1f && _spray != null && _spray.isActiveAndEnabled &&
                    _spray.TryFreezeFromBurst(target, receiver, FullFreezeSeconds);
                receiver.TryApplySlow(speedMultiplier, _slowDuration + (frozen ? FullFreezeSeconds : 0f), AttackSourceType.Player);
            }
            if (damage > 0 && drone != null) drone.OnHit(target, echo != null);
        }
    }

    internal void CancelCharge()
    {
        if (!IsCharging) return;
        _chargeOwner = null;
        _selection.SetCryoStance(false);
        HideChargeVisual();
    }

    internal override void ResetPracticeCooldown() => RestoreCooldown(0f);

    internal void RestoreCooldown(float cooldown)
    {
        CancelCharge();
        HideBurstVisual();
        _readyAt = Now + cooldown;
    }

    internal Action PrepareRollback()
    {
        var chargeOwner = _chargeOwner;
        double ready = _readyAt;
        return () =>
        {
            _readyAt = ready;
            _chargeOwner = chargeOwner;
            if (_selection != null) _selection.SetCryoStance(IsCharging);
        };
    }

    private void OnApplicationFocus(bool focused) { if (!focused) CancelCharge(); }
    private void OnDisable() { CancelCharge(); HideBurstVisual(); }
}
