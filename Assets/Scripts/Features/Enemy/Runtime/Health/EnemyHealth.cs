// 전투와 체크포인트 복원에서 적의 체력이 바뀌면 회복 가능 여부를 갱신합니다.
// 회복 버섯은 부상자가 전혀 없을 때만 물리 탐색을 생략하고 대상 선택은 직접 수행합니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.Enemy.Contracts;
using UnityEngine;

/// <summary>
/// 적의 체력과 회복 가능 상태를 관리하고 사망 시 구독자에게 알립니다.
/// </summary>
public partial class EnemyHealth : MonoBehaviour, IAttackableEnemy
{
    // [회복 대상 유무]
    // 등록 순서나 소속으로 대상을 고르지 않습니다. 다른 씬의 부상자가 있어도 기존 물리 판정을 거칩니다.
    private static readonly HashSet<EnemyHealth> HealableEnemies = new();
    // 여러 회복 버섯이 같은 피격체를 검사하므로 직계 자식의 소유자를 공유합니다.
    private static readonly Dictionary<Collider2D, EnemyHealth> HitOwners = new();
    private List<Collider2D> _cachedHits;

    /// <summary>회복 버섯이 중복을 제거한 뒤 검색 종료 여부를 판단할 때 사용하는 전체 부상자 수입니다.</summary>
    internal static int HealableEnemyCount => HealableEnemies.Count;

    /// <summary>활성 상태로 회복 가능한 적이 하나라도 있으면 true를 반환합니다.</summary>
    internal static bool HasHealableEnemies => HealableEnemies.Count != 0;

    /// <summary>도메인을 다시 로드하지 않는 에디터에서도 이전 플레이의 참조를 비웁니다.</summary>
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetHealableEnemies()
    {
        HealableEnemies.Clear();
        HitOwners.Clear();
    }

    /// <summary>회복 버섯의 물리 검색 결과에서 가장 가까운 상위 체력 컴포넌트를 찾습니다.</summary>
    /// <param name="hit">물리 검색에서 반환한 유효한 피격 콜라이더입니다.</param>
    /// <returns>소속 적의 체력 참조이며, 소속 적이 없으면 null입니다.</returns>
    internal static EnemyHealth ResolveHitOwner(Collider2D hit)
    {
        if (HitOwners.TryGetValue(hit, out EnemyHealth owner))
            return owner;

        owner = hit.GetComponentInParent<EnemyHealth>();
        // 중첩된 자식은 중간 부모가 바뀌어도 루트에 알림이 오지 않으므로 매번 계층을 확인합니다.
        if (owner != null && owner.isActiveAndEnabled && hit.transform.parent == owner.transform)
        {
            HitOwners.Add(hit, owner);
            (owner._cachedHits ??= new List<Collider2D>(2)).Add(hit);
        }
        return owner;
    }

    // Inspector 설정과 제작 참조
    [SerializeField] private int currentHealth;
    [SerializeField, Min(1)] private int maxHealth = 20;

    // 실행 중 참조와 상태
    private bool _isDead;
    private bool _isActive;
    private EnemyDamageRule _damageRule;

    /// <summary>활성 상태로 살아 있고 최대 체력보다 낮아 회복할 수 있는지 반환합니다.</summary>
    public bool CanBeHealed =>
        _isActive &&
        !_isDead &&
        currentHealth < maxHealth &&
        isActiveAndEnabled;

    /// <summary>
    /// 체력이 0이 되었을 때 한 번 발생한다.
    /// </summary>
    public event Action<EnemyHealth> Died;

    /// <summary>권한·공격 규칙을 통과해 실제 줄어든 HP입니다. 사망/Despawn보다 먼저 전달합니다.</summary>
    public event Action<EnemyHealth, int, AttackSourceType> DamageApplied;

    /// <summary>현재 남은 체력을 반환한다.</summary>
    public int CurrentHealth => currentHealth;

    /// <summary>최대 체력을 반환한다.</summary>
    public int MaxHealth => maxHealth;

    /// <summary>사망 처리가 시작되어 추가 전투에서 제외되었는지 반환한다.</summary>
    public bool IsDead => _isDead;

    /// <summary>비활성 상태에서 부상한 채로 복원된 적도 활성화 직후부터 탐색할 수 있게 합니다.</summary>
    private void OnEnable()
    {
        // 기존 피격체에 별도 체력 컴포넌트가 추가되면 부모의 이전 연결을 무효화합니다.
        if (HitOwners.Count != 0 && transform.parent != null && transform.parent.TryGetComponent(out EnemyHealth parent))
            parent.ClearHitOwners();
        RefreshHealingEligibility();
    }

    /// <summary>오브젝트나 체력 컴포넌트가 비활성화되면 회복 후보에서 제외합니다.</summary>
    private void OnDisable()
    {
        HealableEnemies.Remove(this);
        ClearHitOwners();
    }

    /// <summary>직계 피격체가 이동하거나 교체되면 다음 검색에서 소속을 다시 확인합니다.</summary>
    private void OnTransformChildrenChanged() => ClearHitOwners();

    /// <summary>비활성화되거나 자식 구성이 바뀐 적의 연결만 해제합니다.</summary>
    private void ClearHitOwners()
    {
        if (_cachedHits == null)
            return;

        foreach (Collider2D hit in _cachedHits)
            HitOwners.Remove(hit);
        _cachedHits.Clear();
    }

    /// <summary>체력 또는 활성 상태가 바뀌면 실제 회복 조건을 기준으로 중복 없이 등록하거나 제거합니다.</summary>
    private void RefreshHealingEligibility()
    {
        if (!Application.isPlaying)
            return;

        if (CanBeHealed)
            HealableEnemies.Add(this);
        else
            HealableEnemies.Remove(this);
    }

    // 외부 호출과 상태 변경

    /// <summary>
    /// 현재 체력을 최대값으로 초기화한다.
    /// </summary>
    public void Initialize()
    {
        _damageRule = GetComponent<EnemyDamageRule>();
        currentHealth = Mathf.Max(1, maxHealth);
        _isDead = false;
        _isActive = true;
        RefreshHealingEligibility();
    }

    /// <summary>
    /// 체력 변경 대상에서 제외해 제거·복원 중 추가 피격과 회복을 막는다.
    /// </summary>
    public void Deactivate()
    {
        _isActive = false;
        RefreshHealingEligibility();
    }

    /// <summary>
    /// 공격자 정보가 없는 기존 호출을 공통 피해 판정으로 전달한다.
    /// </summary>
    /// <param name="damage">적용할 피해량.</param>
    public void TakeDamage(int damage)
    {
        TryTakeDamage(damage, AttackSourceType.Unknown);
    }

    /// <summary>현재 상태와 공격자 종류에 따라 공격 가능 여부를 반환한다.</summary>
    public bool CanBeAttackedBy(AttackSourceType source)
    {
        if (!isActiveAndEnabled || !_isActive || _isDead)
            return false;

        return _damageRule == null || _damageRule.CanBeAttackedBy(source);
    }

    /// <summary>허용된 공격의 양수 피해를 적용하고, 사망 시 한 번 알린다.</summary>
    public bool TryTakeDamage(int damage, AttackSourceType source) => TryTakeDamage(damage, source, Vector2.zero);

    internal bool TryTakeCryoDamage(int damage) =>
        TryTakeDamage(damage, AttackSourceType.Player, Vector2.zero, isCryoDamage: true);

    internal bool TryTakeDamage(int damage, AttackSourceType source, Vector2 impactDirection) =>
        TryTakeDamage(damage, source, impactDirection, isCryoDamage: false);

    private bool TryTakeDamage(int damage, AttackSourceType source, Vector2 impactDirection, bool isCryoDamage)
    {
        var network = GetComponent<EnemyNetworkController>();
        if (network != null && network.IsSpawned && !network.IsServer) return false;
        if (!TeamHJD.Game.Presentation.Scene.FieldSimulationTime.CanAdvance(this)) return false;
        if (damage <= 0 || !CanBeAttackedBy(source))
            return false;

        if (_damageRule != null)
            damage = _damageRule.ModifyDamage(damage, source);
        if (damage <= 0)
            return false;

        int actual = Math.Min(damage, currentHealth);
        currentHealth -= actual;
        bool died = currentHealth == 0;
        // 피해 관측자가 재진입해도 HP0 대상은 다시 공격/회복되지 않습니다.
        if (died) _isDead = true;
        // 피해와 사망 콜백에서 바로 치료 대상을 확인할 수 있으므로 통지 전에 반영합니다.
        RefreshHealingEligibility();
        if (!died && source == AttackSourceType.Player && impactDirection != Vector2.zero &&
            TryGetComponent(out EnemyMovement movement))
            movement.TryStartKnockback(impactDirection);
        if (network != null)
        {
            try { network.ShowDamageFeedback(actual, died, isCryoDamage); }
            catch (Exception error) { Debug.LogException(error, this); }
        }
        if (DamageApplied != null)
            foreach (Action<EnemyHealth, int, AttackSourceType> observer in DamageApplied.GetInvocationList())
                try { observer(this, actual, source); }
                catch (Exception error) { Debug.LogException(error, this); }
        if (died) Die();

        return true;
    }

    /// <summary>
    /// 회복 가능한 상태에서 양수 회복량을 적용하고 최대 체력을 넘지 않게 한다.
    /// </summary>
    public void Heal(int healAmount)
    {
        if (!CanBeHealed || healAmount <= 0)
            return;

        currentHealth = Mathf.Clamp(currentHealth + healAmount, 0, maxHealth);
        RefreshHealingEligibility();
    }

    // 내부 처리

    /// <summary>
    /// 사망 상태를 확정하고 구독자별 예외를 분리해 사망 알림을 전달한다.
    /// </summary>
    private void Die()
    {
        currentHealth = 0;
        _isDead = true;
        // 구독자 하나의 오류가 다른 사망 처리를 막지 않도록 각각 호출한다.
        if (Died != null)
            foreach (Action<EnemyHealth> observer in Died.GetInvocationList())
                try
                {
                    observer(this);
                }
                catch (Exception exception)
                {
                    Debug.LogException(exception, this);
                }
    }
}
