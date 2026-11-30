using System;
using System.Collections.Generic;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>
/// 정밀 저격 스킬입니다. 발동 중 전용 스나이퍼를 들고 조준하며 좌클릭으로 최대 세 발을 발사합니다.
/// </summary>
/// <remarks>조준이 끝나면 직전에 장착한 무기로 돌아갑니다.</remarks>
[DisallowMultipleComponent, DefaultExecutionOrder(250)]
public sealed partial class PlayerPrecisionShotSkill : PlayerSkillBase
{
    public const int ShotLimit = 3;
    public const float AimDuration = 4f;
    public const float RechargeSeconds = 25f;
    public const float TargetRadius = .65f;
    private const float ShotInterval = .35f;
    private const float BaseFinisherBonus = .3f;

    [SerializeField] private Sprite _icon, _muzzleFlashSprite;
    private PlayerWeaponSelection _selection;
    private PlayerAttack _attack;
    private PlayerInfo _health;
    private PlayerMovement _movement;
    private PlayerMatchPresence _presence;
    private double _aimUntil, _readyAt, _nextShot;
    private int _rounds, _aimScene;
    private ContactFilter2D _enemies, _solids;
    private readonly List<Collider2D> _hurtboxes = new(8);
    private readonly Dictionary<EnemyHealth, (Collider2D Hurtbox, Vector2 Point)> _shotTargets = new();
    private readonly List<RaycastHit2D> _obstacles = new(8);
    private IDisposable _viewLease;
    private CameraManager _viewCamera;

    public override PlayerSkillId Id => PlayerSkillId.PrecisionShot;
    public Sprite Icon => _icon;
    public override bool HasPrefab => _attack != null && _selection != null && _selection.IsWeaponAuthored(WeaponType.Sniper);
    public override int AvailableCount => IsAiming ? _rounds : RemainingCooldown <= 0 ? 1 : 0;
    public override float CooldownDuration => RechargeSeconds;
    public override float RemainingCooldown => (float)Math.Max(0, _readyAt - Now);
    public override bool IsReady => base.IsReady && IsAlive && !IsAiming;
    public bool IsAiming => isActiveAndEnabled && _rounds > 0 && Now < _aimUntil && _aimScene == gameObject.scene.handle &&
        HasPrefab && IsAlive;
    public int RoundsRemaining => IsAiming ? _rounds : 0;
    public float FinisherBonus => BaseFinisherBonus * UpgradeMultiplier;
    internal event Action<Vector2> ShotRecoil;
    private double Now => FieldSimulationTime.Seconds(this);
    private bool IsAlive => _health != null && !_health.IsDestroyed && _health.curHp > 0;

    protected override void Awake()
    {
        base.Awake();
        _selection = GetComponent<PlayerWeaponSelection>();
        _attack = GetComponent<PlayerAttack>();
        _health = GetComponent<PlayerInfo>();
        _movement = GetComponent<PlayerMovement>();
        _enemies = new ContactFilter2D { useTriggers = true };
        _enemies.SetLayerMask(LayerMask.GetMask("EnemyHurtbox"));
        _solids = new ContactFilter2D { useTriggers = false };
    }

    protected override bool TryActivate()
    {
        if (!HasAuthority() || !HasPrefab) return false;
        double now = Now;
        _readyAt = now + RechargeSeconds;
        _aimUntil = now + AimDuration;
        _nextShot = now;
        _rounds = ShotLimit;
        _aimScene = gameObject.scene.handle;
        _selection.SetPrecisionStance(true);
        _movement?.StopImmediately();
        GetComponent<PlayerSkillCastPresentation>()?.Cancel();
        GetComponent<PlayerSpriteMotion>()?.CancelToolAction();
        GameInput.ReservePrimaryPointerForPlacement();
        UpdateView();
        return true;
    }

    private bool HasAuthority()
    {
        if (_presence == null) _presence = GetComponent<PlayerMatchPresence>();
        var network = Unity.Netcode.NetworkManager.Singleton;
        return (network == null || !network.IsListening || network.IsServer) &&
            (_presence == null || _presence.TimeSource == null || _presence.CanReport);
    }

    private void Update()
    {
        if (_rounds == 0) return;
        if (!IsAiming || !HasAuthority() || (Controller != null && !Controller.Loadout.Contains(Id)))
        {
            Cancel();
            return;
        }
        if (Controller != null && !Controller.CanUse)
        {
            if (ControlState == null || !ControlState.IsFieldPaused || ControlState.IsBlocked) Cancel();
            return;
        }
        UpdateView();
    }

    private void LateUpdate() => UpdateShotEffects();

    /// <summary><see cref="PlayerAttack"/>에서 전달한 조준점으로 한 발을 쏩니다.</summary>
    internal bool TryShoot(Vector2 target)
    {
        if (!IsAiming || !HasAuthority() || !FieldSimulationTime.CanAdvance(this) ||
            (Controller != null && !Controller.CanUse) || Now < _nextShot ||
            !_attack.TryGetPrecisionAim(out var origin, out float range) ||
            !float.IsFinite(target.x) || !float.IsFinite(target.y)) return false;

        Vector2 delta = target - origin;
        float distance = delta.magnitude;
        if (distance > range || distance <= .001f) return false;
        Vector2 direction = delta / distance;

        var physics = gameObject.scene.GetPhysicsScene2D();
        _shotTargets.Clear();
        // 조준점이 장애물에 가려지면 적 범위를 검사하기 전에 장애물에 명중한 것으로 처리합니다.
        if (TryFindObstacle(physics, origin, target, out var impact))
        {
            SpendShot(origin, impact, direction, terrainImpact: true);
            return true;
        }

        // 적마다 조준점에 가장 가까우면서 총구에서 사선이 열린 피격점을 고릅니다.
        physics.OverlapCircle(target, TargetRadius, _enemies, _hurtboxes);
        var playerTime = _presence?.TimeSource ?? GetComponent<FieldSimulationActor>()?.TimeSource;
        foreach (var hurtbox in _hurtboxes)
        {
            var enemy = hurtbox.GetComponentInParent<EnemyHealth>();
            if (enemy == null || enemy.gameObject.scene != gameObject.scene || enemy.IsDead ||
                !enemy.CanBeAttackedBy(AttackSourceType.Player) || !FieldSimulationTime.CanAdvance(enemy) ||
                !PlayerSpannerTargeting.SharesMatchExecution(playerTime, enemy.GetComponentInParent<FieldSimulationActor>()?.TimeSource)) continue;
            Vector2 contact = hurtbox.ClosestPoint(target);
            if (_shotTargets.TryGetValue(enemy, out var previous) &&
                (previous.Point - target).sqrMagnitude <= (contact - target).sqrMagnitude) continue;
            if (Vector2.Distance(origin, contact) <= range && !TryFindObstacle(physics, origin, contact, out _))
                _shotTargets[enemy] = (hurtbox, contact);
        }

        SpendShot(origin, target, direction, terrainImpact: _hurtboxes.Count == 0 && HasGroundAt(target));
        return true;
    }

    private bool TryFindObstacle(PhysicsScene2D physics, Vector2 origin, Vector2 point, out Vector2 impact)
    {
        impact = point;
        Vector2 delta = point - origin;
        float distance = delta.magnitude;
        if (distance <= .001f) return false;
        physics.Raycast(origin, delta / distance, distance, _solids, _obstacles);
        foreach (var hit in _obstacles)
        {
            if (!PlayerBullet.IsWorldObstacle(hit.collider, gameObject)) continue;
            impact = hit.point;
            return true;
        }
        return false;
    }

    private void SpendShot(Vector2 origin, Vector2 point, Vector2 direction, bool terrainImpact)
    {
        _nextShot = Now + ShotInterval;
        // 마지막 발은 이전 명중 기록과 관계없이 피해를 높입니다.
        // 치명타는 발사당 한 번 판정하고, 같은 탄에 맞은 적은 계산된 피해를 공유합니다.
        bool finalRound = _rounds == 1;
        float multiplier = finalRound ? 1f + FinisherBonus : 1f;
        int damage = _attack.ResolvePrecisionDamage(multiplier);
        BeginShotEffects(origin, direction, finalRound);
        foreach (var target in _shotTargets)
        {
            if (target.Key == null || !target.Key.TryTakeDamage(damage, AttackSourceType.Player)) continue;
            Transform anchor = target.Value.Hurtbox != null ? target.Value.Hurtbox.transform : null;
            ShowImpactBurst(target.Value.Point, direction, anchor, finalRound);
        }
        _shotTargets.Clear();
        if (terrainImpact)
            ShowImpactBurst(point, direction, null, finalRound, terrain: true);

        ShotRecoil?.Invoke(direction);
        _attack.PlayPrecisionShot();
        if (_rounds > 0 && --_rounds == 0) Cancel();
    }

    internal void Cancel()
    {
        _rounds = 0;
        if (_selection != null) _selection.SetPrecisionStance(false);
        _viewLease?.Dispose();
        _viewLease = null;
        _viewCamera = null;
    }

    private void UpdateView()
    {
        var camera = CameraManager.Current;
        if (_viewCamera != camera)
        {
            _viewLease?.Dispose();
            _viewLease = null;
            _viewCamera = camera;
        }
        if (_viewLease == null && camera != null && camera.isActiveAndEnabled &&
            !camera.HasOverride && camera.ActiveTarget == transform && camera.OutputCamera.orthographic)
            _viewLease = camera.PushView(transform, .2f, camera.OutputCamera.orthographicSize * 1.12f);
    }

    internal void RestoreCooldown(float cooldown)
    {
        Cancel();
        HideShotEffects();
        _readyAt = Now + cooldown;
    }

    internal Action PrepareRollback()
    {
        double ready = _readyAt, until = _aimUntil, next = _nextShot;
        int rounds = _rounds, scene = _aimScene;
        return () =>
        {
            _readyAt = ready;
            _aimUntil = until;
            _nextShot = next;
            _rounds = rounds;
            _aimScene = scene;
            if (_selection != null) _selection.SetPrecisionStance(IsAiming);
        };
    }

    private void OnDisable()
    {
        Cancel();
        HideShotEffects();
    }
}
