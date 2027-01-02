using TeamHJD.Game.Enemy.Contracts;
using UnityEngine;

/// <summary>
/// EnemyHealth가 체력을 차감하기 전에 소환수 보호와 탈진 배율을 적용합니다.
/// 스테이지 1 최종 보스는 전환을 건너뛰지 않도록 패턴 컨트롤러에서 이번에 허용할 피해량을 받습니다.
/// </summary>
public sealed class BossDamageRule : EnemyDamageRule
{
    // [피해 배율과 보스 참조]
    [SerializeField] private EnemySummonGenerator summonGenerator;

    [Header("받는 피해 배율")]
    [SerializeField, Range(0f, 1f)] private float summonDamageReduction = 0.5f;
    [SerializeField, Min(1f)] private float exposedDamageMultiplier = 1.5f;

    private Stage1BossController _stageBoss;

    public bool IsExposed { get; private set; }
    internal EnemySummonGenerator SummonGenerator => summonGenerator;
    public bool IsProtectedBySummons =>
        summonGenerator != null && summonGenerator.AliveSummonCount > 0;

    /// <summary>보호 상태를 제공하는 소환 생성기와 페이즈를 관리하는 컨트롤러를 찾습니다.</summary>
    private void Awake()
    {
        _stageBoss = GetComponent<Stage1BossController>();
        if (summonGenerator == null)
            summonGenerator = GetComponent<EnemySummonGenerator>();
    }

    /// <summary>비활성화할 때 약점 노출을 해제합니다.</summary>
    private void OnDisable() => IsExposed = false;

    /// <summary>페이즈가 바뀌는 동안에도 공격 대상은 유지하고 피해량만 제한합니다.</summary>
    public override bool CanBeAttackedBy(AttackSourceType source) => true;

    /// <summary>보호와 탈진 배율을 먼저 반올림한 뒤 페이즈 경계까지 허용되는 피해만 전달합니다.</summary>
    /// <param name="damage">배율을 적용하기 전의 피해량입니다.</param>
    /// <param name="source">공격 출처입니다. 플레이어와 포탑에 같은 제한을 적용합니다.</param>
    /// <returns>체력에서 차감할 값입니다. 0이면 피격 효과와 피해 알림도 발생하지 않습니다.</returns>
    public override int ModifyDamage(int damage, AttackSourceType source)
    {
        if (damage <= 0)
            return 0;

        double multiplier = IsProtectedBySummons ? 1d - summonDamageReduction : 1d;
        if (IsExposed)
            multiplier *= exposedDamageMultiplier;

        double scaled = System.Math.Round(damage * multiplier, System.MidpointRounding.AwayFromZero);
        int adjustedDamage = (int)System.Math.Clamp(scaled, 1d, int.MaxValue);
        return _stageBoss != null ? _stageBoss.LimitPhaseDamage(adjustedDamage) : adjustedDamage;
    }

    /// <summary>패턴 컨트롤러가 탈진 시작과 종료 시 약점 상태를 갱신합니다.</summary>
    public void SetExposed(bool exposed) => IsExposed = exposed;
}
