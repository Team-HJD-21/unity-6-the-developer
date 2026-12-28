using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 보스가 공격을 시작하면 이동을 잠그고 타격 애니메이션 이벤트에서 근접 또는 지면 공격을 실행합니다.
/// 근접 공격은 휘두르는 각도와 거리를 확인하고, 지면 공격은 공통 규칙으로 발 위치와 필드 참여도 확인합니다.
/// 여러 콜라이더로 감지된 대상에는 같은 타격의 피해를 한 번만 전달합니다.
/// </summary>
public class BossCloseRangeAbility : EnemyCloseRangeAbility
{
    // Inspector 설정과 제작 참조
    [Header("지면 공격 반경 / 근접 공격 각도")]
    [SerializeField, Min(0.1f)] private float sweepRadius = 3f;
    [SerializeField, Range(1f, 360f)] private float sweepAngle = 180f;
    [SerializeField] private LayerMask damageLayers;
    [SerializeField] private BossSkillNetworkView groundAttackView;

    // 실행 중 참조와 상태
    private readonly List<Collider2D> _hits = new(32);
    private readonly HashSet<TargetableComponent> _damaged = new();
    private ContactFilter2D _filter;
    // 초기화 시 지면 타격용으로만 상체 레이어를 발 레이어로 교체합니다. 근접 공격은 기존 필터를 유지합니다.
    private ContactFilter2D _areaFilter;
    private Vector2 _attackDirection;
    private Vector2 _groundAttackCenter;
    private int _groundAttackCount;
    private int _groundAttackSeed;
    private bool _isExecuting;
    private bool _hitPending;
    private bool _hitDeferred;
    private bool _finishDeferred;

    /// <summary>근접 공격이 진행 중인지 반환한다.</summary>
    public override bool IsExecuting => _isExecuting;
    // 페이즈가 바뀌면 최종보스 컨트롤러가 현재 단계의 추가 피해를 덮어씁니다.
    internal int BonusDamage { get; set; }
    protected override int AttackDamage => base.AttackDamage + BonusDamage;
    protected BossSkillNetworkView GroundAttackView => groundAttackView;
    protected float SweepRadius => sweepRadius;
    protected virtual bool UsesGroundAttack => groundAttackView != null;

    // 파생 클래스 공통 처리
    /// <summary>파생 능력에서 공격 종료 후 필요한 상태를 정리한다.</summary>
    protected virtual void OnAttackFinished() { }

    /// <summary>기본 지면 공격은 자신의 위치를 중심으로 예고한다.</summary>
    protected virtual void BeginGroundAttack() => ShowGroundWarning(transform.position);

    /// <summary>타격에 사용할 중심과 가시 배치를 저장하고 같은 위치를 예고한다.</summary>
    protected void ShowGroundWarning(Vector2 center, int count = 1, int layout = 0)
    {
        if (!_hitPending) return;
        _groundAttackCenter = center;
        _groundAttackCount = count;
        _groundAttackSeed = layout;
        groundAttackView.ShowWarning(center, sweepRadius, count, layout);
    }

    // Unity 생명주기
    /// <summary>능력이 초기화될 때 같은 피해 레이어에서 근접 공격과 지면 공격에 사용할 필터를 각각 준비합니다.</summary>
    protected override void Awake()
    {
        base.Awake();
        _filter = new ContactFilter2D { useTriggers = true, useLayerMask = true, layerMask = damageLayers };
        _areaFilter = EnemyAreaTargetRules.CreateGroundAttackFilter(damageLayers);
    }

    /// <summary>필드 정지 중 보류한 타격과 종료를 재개 시 순서대로 처리한다.</summary>
    protected virtual void Update()
    {
        if (!CanAdvanceAbility)
            return;

        if (_hitDeferred)
            OnBossMeleeHit();
        if (_finishDeferred)
            OnBossMeleeAttackFinished();
    }

    /// <summary>사망이나 비활성화 이후 도착한 모션 이벤트가 피해를 만들지 않게 한다.</summary>
    protected virtual void OnDisable()
    {
        ResetAttack();
    }

    // 근접 타격과 범위 피해
    /// <summary>공격을 시작한 서버만 정면 범위의 유효 대상을 한 번씩 타격한다.</summary>
    public void OnBossMeleeHit()
    {
        if (!isActiveAndEnabled || !HasAbilityAuthority || !_isExecuting || !_hitPending)
            return;

        if (!CanAdvanceAbility)
        {
            _hitDeferred = true;
            return;
        }

        _hitDeferred = false;
        _hitPending = false;

        // 지면 공격은 예고한 위치를 그대로 타격한다. 휘두르기는 현재 몸통 위치에서 시작한다.
        _damaged.Clear();
        _filter.layerMask = damageLayers;
        if (UsesGroundAttack)
        {
            // 예고 전에 대상이 사라지거나 타격 이벤트가 먼저 도착하면 피해도 생략한다.
            if (_groundAttackCount == 0) return;
            groundAttackView.HideWarning();
            groundAttackView.PlayGroundRupture(_groundAttackCenter, sweepRadius, _groundAttackCount, _groundAttackSeed);
            for (int i = 0; i < _groundAttackCount && CanAdvanceAbility && _isExecuting; i++)
                ApplySweepAt(GroundStrikeLayout.GetGroundStrikeCenter(
                    _groundAttackCenter, sweepRadius, _groundAttackCount, _groundAttackSeed, i), sweepRadius);
        }
        else
            ApplySweepAt(AttackOrigin);
    }

    /// <summary>후속 가시가 솟는 위치에 파열 연출과 피해를 함께 적용한다.</summary>
    protected void ApplyFollowUpStrike(Vector2 center)
    {
        groundAttackView.PlayGroundRupture(center, sweepRadius);
        ApplyAreaDamage(center, sweepRadius);
    }

    /// <summary>새 범위 공격의 피격 목록을 비우고 원 안의 대상을 판정한다.</summary>
    protected void ApplyAreaDamage(Vector2 center, float radius)
    {
        _damaged.Clear();
        ApplySweepAt(center, radius);
    }

    /// <summary>추가 타격 대상이 이번 공격에서 처음 맞았는지 반환한다.</summary>
    protected bool MarkAdditionalHit(TargetableComponent target) => _damaged.Add(target);

    /// <summary>공격을 시작할 때와 같은 몸체 표면 거리로 근접 타격 후보를 수집합니다.</summary>
    protected virtual void CollectMeleeHits(Vector2 origin, ContactFilter2D filter, List<Collider2D> hits) =>
        CollectBodyHits(activationRange, filter, hits);

    /// <summary>타격 시 공격 범위와 각도에 들어온 대상 중 이번 공격에서 아직 맞지 않은 대상에게 피해를 전달합니다.</summary>
    /// <param name="origin">근접 공격의 기준점 또는 지면 공격 중심의 월드 좌표입니다.</param>
    /// <param name="areaRadius">월드 유닛 단위의 지면 공격 반경입니다. 0이면 근접 공격으로 판정합니다.</param>
    private void ApplySweepAt(Vector2 origin, float areaRadius = 0f)
    {
        _hits.Clear();
        float radiusSquared = areaRadius * areaRadius;
        if (areaRadius > 0f)
            gameObject.scene.GetPhysicsScene2D().OverlapCircle(origin, areaRadius, _areaFilter, _hits);
        else
            CollectMeleeHits(origin, _filter, _hits);
        float minimumDot = Mathf.Cos(sweepAngle * .5f * Mathf.Deg2Rad);
        foreach (var hit in _hits)
        {
            if (!CanAdvanceAbility || !IsExecuting) break;
            if (hit == null) continue;
            var target = hit.GetComponentInParent<TargetableComponent>();
            if (target == null || !target.CanBeTargeted || _damaged.Contains(target)) continue;
            if (areaRadius > 0f &&
                (!EnemyAreaTargetRules.IsHitByGroundCircle(target, hit, origin, radiusSquared) ||
                 !IsEligibleFieldTarget(target))) continue;
            Vector2 offset = hit.ClosestPoint(origin) - origin;
            if (offset.sqrMagnitude > .0001f && Vector2.Dot(offset.normalized, _attackDirection) < minimumDot) continue;
            _damaged.Add(target);
            ApplyDamage(target);
        }
    }

    // 공격 종료와 초기화
    /// <summary>공격 모션 종료 시 잠금을 해제하고 다음 이동과 능력 선택을 허용한다.</summary>
    public void OnBossMeleeAttackFinished()
    {
        if (!isActiveAndEnabled || !HasAbilityAuthority || !_isExecuting)
            return;

        if (!CanAdvanceAbility)
        {
            _finishDeferred = true;
            return;
        }

        // 정지 중 두 이벤트를 모두 받았다면 타격을 먼저 처리한다.
        if (_hitDeferred)
            OnBossMeleeHit();

        ResetAttack();
        OnAttackFinished();
    }

    /// <summary>피해를 즉시 주지 않고 현재 대상을 향한 공격 방향을 고정해 모션 이벤트를 기다린다.</summary>
    protected override bool Activate()
    {
        if (!TryGetTarget(out TargetableComponent target) || !target.CanBeTargeted)
            return false;

        Vector2 origin = AttackOrigin;
        _attackDirection = ((Vector2)target.transform.position - origin).normalized;
        if (_attackDirection.sqrMagnitude < .0001f) _attackDirection = Vector2.down;
        _isExecuting = true;
        _hitPending = true;
        _hitDeferred = false;
        _finishDeferred = false;
        if (UsesGroundAttack)
        {
            _groundAttackCount = 0;
            BeginGroundAttack();
        }
        return true;
    }

    /// <summary>몸통 콜라이더가 없으면 루트 위치를 휘두르기의 기준점으로 사용한다.</summary>
    private Vector2 AttackOrigin =>
        _bodyCollider != null ? (Vector2)_bodyCollider.bounds.center : (Vector2)transform.position;

    /// <summary>현재 공격과 미처리 이벤트 상태를 비운다.</summary>
    internal void ResetAttack()
    {
        if (_isExecuting && UsesGroundAttack)
            groundAttackView.HideWarning();
        _isExecuting = false;
        _hitPending = false;
        _hitDeferred = false;
        _finishDeferred = false;
    }
}
