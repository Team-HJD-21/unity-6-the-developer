using TeamHJD.Game.Enemy.Contracts;
using UnityEngine;

/// <summary>직접 소환한 병력의 생존 여부와 탈진 상태에 따라 보스 피해량을 조절한다.</summary>
public sealed class BossDamageRule : EnemyDamageRule
{
    // Inspector 설정과 제작 참조
    [SerializeField] private EnemySummonGenerator summonGenerator;

    [Header("받는 피해 배율")]
    [SerializeField, Range(0f, 1f)] private float summonDamageReduction = 0.5f;
    [SerializeField, Min(1f)] private float exposedDamageMultiplier = 1.5f;

    public bool IsExposed { get; private set; }
    internal EnemySummonGenerator SummonGenerator => summonGenerator;
    public bool IsProtectedBySummons =>
        summonGenerator != null && summonGenerator.AliveSummonCount > 0;

    /// <summary>보호막을 유지하는 소환수를 확인할 생성기를 찾는다.</summary>
    private void Awake()
    {
        // Unity 생명주기
        if (summonGenerator == null)
            summonGenerator = GetComponent<EnemySummonGenerator>();
    }

    /// <summary>비활성화할 때 약점 노출을 해제한다.</summary>
    private void OnDisable() => IsExposed = false;

    // 외부 호출과 상태 변경
    /// <summary>공격 출처와 관계없이 피해를 허용하고 실제 피해량은 보스 상태에 따라 조절한다.</summary>
    public override bool CanBeAttackedBy(AttackSourceType source) => true;

    /// <summary>보호와 약점 배율을 곱한다. 완전 무적 대신 양수 공격에 최소 1 피해를 보장한다.</summary>
    public override int ModifyDamage(int damage, AttackSourceType source)
    {
        if (damage <= 0)
            return 0;

        double multiplier = IsProtectedBySummons ? 1d - summonDamageReduction : 1d;
        if (IsExposed)
            multiplier *= exposedDamageMultiplier;

        double scaled = System.Math.Round(damage * multiplier, System.MidpointRounding.AwayFromZero);
        return (int)System.Math.Clamp(scaled, 1d, int.MaxValue);
    }

    /// <summary>패턴 컨트롤러가 탈진 시작과 종료 시 약점 상태를 갱신한다.</summary>
    public void SetExposed(bool exposed) => IsExposed = exposed;
}
