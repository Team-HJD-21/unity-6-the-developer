using System;
using UnityEngine;
using TeamHJD.Game.FieldTurrets.Contracts;

/// <summary>
/// 플레이어와 터렛을 <see cref="ITargetable"/>로 연결하는 타깃 상태 컴포넌트다.
/// 타깃 유형과 체력·화력 상태, 분대가 배정한 공격 인원을 제공한다.
/// </summary>
public class TargetableComponent : MonoBehaviour, ITargetable
{
    // Inspector 설정과 제작 참조

    [Header("타깃 설정")]
    [SerializeField] private TargetType targetType;

    [Header("공격 인원 제한")]
    [SerializeField, Min(0)] private int maxAttackers = 50;

    [Header("체력")]
    [SerializeField] private float maxHealth;
    [SerializeField] private float currentHealth;

    [Header("화력")]
    [SerializeField, Min(0f)] private float firepowerEfficiency;

    // 실행 중 참조와 상태
    private bool _wasTargetable;
    // 사거리 안에 도착한 수가 아니라 분대가 목표로 배정한 집계 대상의 합이다.
    private int _assignedAttackerCount;

    /// <summary>타깃 가능한 상태에서 불가능한 상태로 전환되면 발생한다.</summary>
    public event Action<ITargetable> TargetabilityLost;

    /// <summary>
    /// 플레이어 또는 터렛으로 구분하는 타깃 종류를 반환한다.
    /// </summary>
    public TargetType TargetType => targetType;

    /// <summary>이 타깃에 배정할 수 있는 최대 적 인원을 반환한다. 0이면 무제한이다.</summary>
    public int MaxAttackers => maxAttackers;

    /// <summary>이동 중인 적을 포함해 이 타깃에 배정된 전체 집계 인원을 반환한다.</summary>
    public int AssignedAttackerCount => _assignedAttackerCount;

    /// <summary>
    /// AI가 추적할 현재 오브젝트의 위치를 반환한다.
    /// </summary>
    public Transform TargetTransform => transform;

    /// <summary>
    /// 최대 체력을 기준으로 정규화한 현재 체력 비율을 반환한다.
    /// </summary>
    public float HealthRatio =>
        maxHealth <= 0f
            ? 0f
            : Mathf.Clamp01(currentHealth / maxHealth);

    // 기존 API 이름을 유지한다. 정규화 비율이 아닌 원본 전력당 화력 값이다.
    public float FirepowerRatio => firepowerEfficiency;

    /// <summary>원본 시설의 전력당 화력을 반환한다.</summary>
    public float FirepowerEfficiency => firepowerEfficiency;

    /// <summary>
    /// 오브젝트가 활성화되어 있고 체력이 남아 있는지 반환한다.
    /// </summary>
    public bool CanBeTargeted =>
        isActiveAndEnabled && maxHealth > 0f && currentHealth > 0f;

    // Unity 생명주기

    /// <summary>활성화 이후 타깃 가능 상태를 갱신한다.</summary>
    private void OnEnable()
    {
        RefreshTargetability();
    }

    /// <summary>비활성화로 타깃을 잃는 경우 구독자에게 알린다.</summary>
    private void OnDisable()
    {
        RefreshTargetability();
    }

    // 외부 호출과 상태 변경

    /// <summary>최대 공격 인원을 넘지 않으면 요청한 인원을 배정한다. 최대값 0은 무제한이다.</summary>
    /// <param name="count">새로 배정할 양수 인원.</param>
    /// <returns>요청 인원 전체를 배정했으면 true. 실패하면 현재 인원을 유지한다.</returns>
    public bool TryAssignAttackers(int count)
    {
        if (!CanBeTargeted || count <= 0)
            return false;

        // 최대값이 0이면 제한 없이 배정한다.
        if (MaxAttackers > 0)
        {
            int remaining = MaxAttackers - _assignedAttackerCount;

            if (count > remaining)
                return false;
        }

        _assignedAttackerCount += count;
        return true;
    }

    /// <summary>분대가 반환한 배정 인원을 해제한다.</summary>
    /// <param name="count">해당 분대가 이전에 배정했던 인원 중 반환할 수.</param>
    public void UnassignAttackers(int count)
    {
        if (count <= 0)
            return;

        // 타깃이 불가능해진 뒤에도 분대가 기존 배정을 반환할 수 있다.
        _assignedAttackerCount =
            Mathf.Max(0, _assignedAttackerCount - count);
    }

    /// <summary>
    /// 어댑터가 연결하는 실제 대상의 타깃 종류를 지정한다.
    /// </summary>
    /// <param name="type">설정할 타깃 종류.</param>
    public void SetTargetType(TargetType type)
    {
        targetType = type;
    }

    /// <summary>
    /// 실제 상태 시스템에서 전달받은 현재 체력과 최대 체력을 저장한다.
    /// </summary>
    /// <param name="currentHealth">현재 체력.</param>
    /// <param name="maxHealth">최대 체력.</param>
    public void SetHealth(float currentHealth, float maxHealth)
    {
        // 최대 체력을 먼저 보정한 뒤 현재 체력을 유효 범위로 제한한다.
        this.maxHealth = Mathf.Max(0f, maxHealth);
        this.currentHealth = Mathf.Clamp(currentHealth, 0f, this.maxHealth);
        RefreshTargetability();
    }

    /// <summary>전달받은 전력당 화력을 유효한 양수 또는 0으로 저장한다.</summary>
    public void SetFirepowerEfficiency(float dpsPerPower)
    {
        firepowerEfficiency = float.IsNaN(dpsPerPower) || float.IsInfinity(dpsPerPower) ? 0f : Mathf.Max(0f, dpsPerPower);
    }

    /// <summary>
    /// 연결된 피해 수신자로 피해를 전달하고 수신자가 없으면 적용하지 않는다.
    /// </summary>
    public bool TryApplyDamage(int damage) => TryApplyDamage(damage, null);

    internal bool TryApplyDamage(int damage, EnemyHealth attacker)
    {
        MonoBehaviour[] candidates = GetComponentsInParent<MonoBehaviour>(true);
        for (int i = 0; i < candidates.Length; i++)
        {
            if (candidates[i] is IDamageableTarget damageable)
            {
                return EnemyDamage.TryApply(damageable, damage, attacker);
            }
        }

        return false;
    }

    // 내부 처리

    /// <summary>타깃 불가 상태로 전환되었을 때 한 번 알린다.</summary>
    private void RefreshTargetability()
    {
        bool canBeTargeted = CanBeTargeted;
        bool lostTargetability = _wasTargetable && !canBeTargeted;

        _wasTargetable = canBeTargeted;

        if (lostTargetability)
            TargetabilityLost?.Invoke(this);
    }
}
