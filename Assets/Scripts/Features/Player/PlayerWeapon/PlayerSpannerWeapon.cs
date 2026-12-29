// 렌치의 입력·예정 타격·수리 실행을 공용 시간과 Player 행동 조건에 연결합니다.
using TeamHJD.Game.Presentation.Scene;
using TeamHJD.Game.Enemy.Contracts;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>렌치 타격을 Match 시간으로 예약하고 명중 순간 대상을 검증해 제작된 피드백을 재생합니다.</summary>
[DisallowMultipleComponent]
public sealed partial class PlayerSpannerWeapon : MonoBehaviour
{
    [SerializeField, Min(.1f)] private float _range = 2f;
    [SerializeField, Range(1f, 180f)] private float _arc = 100f;
    [SerializeField, Min(0)] private int _damage = 20;
    [SerializeField, Min(.05f)] private float _attackInterval = .6f;
    [SerializeField, Min(.01f)] private float _swingSeconds = .22f;
    [Header("Right Hand (player local coordinates)")]
    [SerializeField] private Vector2 _downHand = new Vector2(-.6f, -.45f);
    [SerializeField] private Vector2 _upHand = new Vector2(.6f, .15f);
    [SerializeField] private Vector2 _leftHand = new Vector2(-.65f, -.35f);
    [SerializeField] private Vector2 _rightHand = new Vector2(.65f, -.35f);
    [SerializeField] private PlayerSpannerView _view;
    [SerializeField] private PlayerSpannerRepair _repair;
    [Header("Impact Feedback")]
    [SerializeField] private ParticleSystem _impactPrefab;
    [SerializeField, Range(0f, .1f)] private float _impactPauseSeconds = .045f;
    private readonly HashSet<EnemyHealth> _hit = new();
    private readonly List<Collider2D> _damageCandidates = new();
    private Transform _owner;
    private PlayerInputHandler _input;
    private PlayerWeaponRig _rig;
    private PlayerSpriteMotion _motion;
    private PlayerControlState _controls;
    private Vector2 _swingDirection;
    private float _swingRemaining;
    private double _nextAttackTime;
    private double GameSeconds => FieldSimulationTime.Seconds(this);
    private bool _applyingStrike;
    private double _impactAt;
    private bool _pendingStrike;
    private bool _repairIntent;
    private PlayerBaseStats _baseStats;
    private PlayerArmory _armory;
    private PlayerWeaponVisual _weaponVisual;
    public float AttackInterval => Mathf.Max(.05f, _attackInterval);
    public int AttackDamage => Mathf.Max(0, _damage);
    public float AttackArc => Mathf.Clamp(_arc, 1f, 180f);
    public float AttackRange { get { GetStrikeGeometry(_swingDirection, out _, out var range, out _); return range; } }
    internal Transform Owner => _owner;
    internal PlayerSpannerRepair Repair => _repair;
    internal PlayerWeaponVisual WeaponVisual => _weaponVisual;

    internal bool HasRepairCue()
    {
        if (!isActiveAndEnabled || _repair == null || _owner == null || _input == null) return false;
        var direction = _input.AimDirection;
        if (!PlayerAimUtility.IsValidDirection(direction)) return false;
        GetStrikeGeometry(direction, out var origin, out var range, out var minimumForward);
        return _repair.HasRepairStrikeTarget(_owner, direction, origin, range, AttackArc, minimumForward);
    }

    internal bool HasSortingTarget(Vector2 aimDirection)
    {
        if (!isActiveAndEnabled || _repair == null || _owner == null) return false;
        if (!TryGetSwingDirection(out var direction))
            direction = PlayerAimUtility.IsValidDirection(aimDirection) ? aimDirection :
                _input != null ? _input.AimDirection : Vector2.down;
        GetStrikeGeometry(direction, out var origin, out var range, out var minimumForward);
        return _repair.FindSortingTarget(_owner, direction, origin, range, AttackArc, minimumForward) != null;
    }

    public bool TryGetSwingDirection(out Vector2 direction)
    {
        direction = _swingDirection;
        return isActiveAndEnabled && PlayerAimUtility.IsValidDirection(direction) &&
            (_pendingStrike || _swingRemaining > 0f ||
                (_motion != null && _motion.IsPlayingToolAction && !_motion.IsHoldingRepair));
    }

    internal void GetStrikeGeometry(Vector2 direction, out Vector2 origin, out float range, out float minimumForward)
    {
        if (!PlayerAimUtility.IsValidDirection(direction)) direction = Vector2.right;
        if (_weaponVisual != null && _weaponVisual.TryGetSpannerStrikeGeometry(direction, out origin, out range, out minimumForward)) return;
        origin = _owner != null ? (Vector2)_owner.position : (Vector2)transform.position;
        range = Mathf.Max(.1f, _range);
        minimumForward = 0f;
    }

    public void Bind(Transform owner, PlayerInputHandler input)
    {
        _owner = owner;
        _input = input;
        _rig = owner != null ? owner.GetComponentInChildren<PlayerWeaponRig>(true) : null;
        _motion = owner != null ? owner.GetComponent<PlayerSpriteMotion>() : null;
        _controls = owner != null ? owner.GetComponent<PlayerControlState>() : null;
        _baseStats = owner != null ? owner.GetComponent<PlayerBaseStats>() : null;
        _armory = owner != null ? owner.GetComponent<PlayerArmory>() : null;
        _weaponVisual = owner != null ? owner.GetComponent<PlayerWeaponVisual>() : null;
        if (_view == null) _view = GetComponentInChildren<PlayerSpannerView>(true);
        if (_repair == null) _repair = GetComponent<PlayerSpannerRepair>();
    }

    public bool TryAttack(Vector2 direction)
    {
        if (!isActiveAndEnabled || _owner == null || (_controls != null && !_controls.CanOperateCombat) ||
            !PlayerAimUtility.IsValidDirection(direction) || _pendingStrike || GameSeconds < _nextAttackTime)
            return false;
        _nextAttackTime = GameSeconds + AttackInterval;
        _swingRemaining = Mathf.Max(.01f, _swingSeconds);
        _swingDirection = direction.normalized;
        // 기본 휘두르기 하나로 실제 적중 시점에 적 피해와 터렛 수리를 함께 판정합니다.
        _repairIntent = false;
        bool animated = _motion != null && _motion.PlayToolAction(_repairIntent);
        float delay = animated ? _motion.ToolImpactDelay(_repairIntent) : _swingSeconds * .5f;
        _impactAt = GameSeconds + Mathf.Max(0f, delay);
        _nextAttackTime = System.Math.Max(_nextAttackTime, _impactAt);
        _pendingStrike = true;
        return true;
    }

    private void Update()
    {
        if (!_pendingStrike || !FieldSimulationTime.CanAdvance(this)) return;
        if (_owner == null || (_controls != null && !_controls.CanOperateCombat))
        {
            _pendingStrike = false;
            return;
        }
        if (GameSeconds < _impactAt) return;
        _pendingStrike = false;
        _applyingStrike = true;
        try
        {
            GetStrikeGeometry(_swingDirection, out var origin, out var range, out var minimumForward);
            if (_repair != null && _repair.TryRepairStrike(_owner, _swingDirection, origin, range,
                AttackArc, minimumForward, AttackInterval, out var point, out var target, out bool completedRestoration))
            {
                _owner.GetComponent<PlayerInstallationHealthHud>()?.ShowRepairTarget(target, completedRestoration);
                ShowImpact(point, true);
            }
            // 과거 저장의 수리 전용 예약은 새 공격 피해로 변환하지 않습니다.
            if (!_repairIntent) ApplyMeleeDamage();
            if (_owner.TryGetComponent<PlayerHologramSkill>(out var echo) && echo.Active && _repair != null)
            {
                var direction = echo.DirectionFrom(echo.Position, _swingDirection);
                GetStrikeGeometry(direction, out origin, out range, out minimumForward);
                if (_repair.TryRepairStrike(_owner, direction, echo.Translate(origin), range, AttackArc,
                    minimumForward, AttackInterval * echo.Power, out var contact, out var repaired, out var restored))
                {
                    _owner.GetComponent<PlayerInstallationHealthHud>()?.ShowRepairTarget(repaired, restored);
                    ShowImpact(contact, true);
                }
            }
        }
        finally { _applyingStrike = false; }
    }

    private void ApplyMeleeDamage()
    {
        float upgraded = _damage * (_armory != null ? _armory.DamageMultiplier(WeaponType.Spanner) : 1f);
        int damage = _baseStats != null ? Mathf.RoundToInt(_baseStats.ResolveWeaponDamage(upgraded)) : Mathf.RoundToInt(Mathf.Max(0, upgraded));
        GetStrikeGeometry(_swingDirection, out var origin, out var range, out var minimumForward);
        StrikeAt(origin, _swingDirection, range, minimumForward, damage, false);
        if (_owner.TryGetComponent<PlayerHologramSkill>(out var echo) && echo.Active)
        {
            var direction = echo.DirectionFrom(echo.Position, _swingDirection);
            GetStrikeGeometry(direction, out origin, out range, out minimumForward);
            StrikeAt(echo.Translate(origin), direction, range, minimumForward, echo.Scale(damage), true);
        }
    }

    private void StrikeAt(Vector2 origin, Vector2 direction, float range, float minimumForward, int damage, bool replica)
    {
        _hit.Clear();
        bool feedbackShown = false;
        var drone = _owner.GetComponent<PlayerAttackDroneSkill>();
        // Query again at the strike: moving away or stepping behind a wall must avoid the hit.
        // EnemyHurtbox is a Trigger; sensor and foot colliders are not damage shapes.
        var filter = new ContactFilter2D { useTriggers = true };
        filter.SetLayerMask(LayerMask.GetMask("EnemyHurtbox"));
        _damageCandidates.Clear();
        Physics2D.OverlapCircle(origin, range, filter, _damageCandidates);
        foreach (Collider2D collider in _damageCandidates)
        {
            EnemyHealth enemy = collider.GetComponentInParent<EnemyHealth>();
            if (enemy == null || enemy.gameObject.scene != _owner.gameObject.scene ||
                enemy.CurrentHealth <= 0 || _hit.Contains(enemy)) continue;
            Vector2 point = collider.ClosestPoint(origin + direction * minimumForward);
            // The crescent and its damage start outside the body, rather than
            // expanding a filled cone through the character as the effect grows.
            if (Vector2.Dot(point - origin, direction) < minimumForward) continue;
            if (!PlayerSpannerTargeting.CanReach(_owner, enemy.transform, point, direction, range, AttackArc, origin)) continue;
            _hit.Add(enemy);
            int previousHealth = enemy.CurrentHealth;
            if (enemy.TryTakeDamage(damage, AttackSourceType.Player) && damage > 0 && drone != null)
                drone.OnHit(enemy, replica);
            // A client-side rejected request must not appear to be a confirmed hit.
            if (!feedbackShown && enemy.CurrentHealth < previousHealth)
            {
                ShowImpact(point, false);
                feedbackShown = true;
            }
        }
    }

    private void ShowImpact(Vector3 position, bool repairing)
    {
        if (_motion != null) _motion.PauseAtImpact(_impactPauseSeconds);
        if (repairing && _weaponVisual != null)
        {
            _weaponVisual.PlayRepairStrikeImpact(position);
            return;
        }
        if (!repairing || _impactPrefab == null) return;
        position.z = _owner.position.z;
        ParticleSystem effect = Instantiate(_impactPrefab, position, Quaternion.identity);
        SceneManager.MoveGameObjectToScene(effect.gameObject, _owner.gameObject.scene);
        var main = effect.main;
        main.startColor = repairing ? new Color(.35f, 1f, .65f) : new Color(1f, .85f, .35f);
        effect.Play();
        Destroy(effect.gameObject, main.duration + main.startLifetime.constantMax + .1f);
    }

    private void LateUpdate()
    {
        if (_owner == null) return;
        Vector2 direction = _swingRemaining > 0f ? _swingDirection : (_input != null ? _input.AimDirection : Vector2.down);
        if (!PlayerAimUtility.IsValidDirection(direction)) direction = Vector2.down;
        direction.Normalize();
        float duration = Mathf.Max(.01f, _swingSeconds);
        float progress = 1f - _swingRemaining / duration;
        float swing = _swingRemaining > 0f ? Mathf.Lerp(-_arc * .5f, _arc * .5f, progress) : 0f;
        transform.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg + swing);
        PlayerAimFacing facing = _rig != null ? _rig.Facing : PlayerAimUtility.GetFacing(direction);
        // The authored body sprite owns the diagonal tool. The separate legacy
        // wrench uses its existing four hand anchors whenever it is displayed.
        if (PlayerAimUtility.IsDiagonal(facing)) facing = PlayerAimUtility.GetFacing(direction);
        transform.localPosition = RightHandPosition(facing);
        if (_view != null)
        {
            _view.SetBehindPlayer(facing == PlayerAimFacing.Up);
            _view.SetVisible(_motion == null || !_motion.OwnsDisplay);
        }
        _swingRemaining = Mathf.Max(0f, _swingRemaining - FieldSimulationTime.DeltaTime(this));
    }

    private Vector2 RightHandPosition(PlayerAimFacing facing)
    {
        switch (facing)
        {
            case PlayerAimFacing.Up: return _upHand;
            case PlayerAimFacing.Left: return _leftHand;
            case PlayerAimFacing.Right: return _rightHand;
            default: return _downHand;
        }
    }

    public void CancelPendingAttack()
    {
        _pendingStrike = false;
        _swingRemaining = 0f;
        if (_motion != null) _motion.CancelToolAction();
    }

    private void OnDisable()
    {
        CancelPendingAttack();
        if (_view != null) _view.SetVisible(true);
    }
}
