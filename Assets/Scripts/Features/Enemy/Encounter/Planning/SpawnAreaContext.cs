// EncounterProcessor가 목표 시설별 방어 정보를 계산합니다.
// SpawnPointPlanningSession이 목표 셀 주변의 병력과 플레이어 수를 합쳐 지역 예산 배분과 분대 추첨에 전달합니다.

/// <summary>같은 셀에 있는 시설도 체력과 사거리 내 지원 터렛이 다를 수 있어 시설별로 보관합니다.</summary>
public readonly struct SpawnTargetDefense
{
    public float HealthRatio { get; }
    public double CoveringTurretDps { get; }
    public TargetAttackType DominantAttackType { get; }

    /// <summary>일반 스폰을 계획할 때 한 시설의 방어 상태를 기록합니다.</summary>
    /// <param name="healthRatio">목표 시설의 남은 체력 비율입니다. 범위는 0~1입니다.</param>
    /// <param name="coveringTurretDps">목표 위치를 사거리 안에 두는 가동 터렛의 이론상 초당 피해량 합계입니다.</param>
    /// <param name="dominantAttackType">단일과 광역 중 화력이 더 높은 공격 유형입니다.</param>
    public SpawnTargetDefense(float healthRatio, double coveringTurretDps, TargetAttackType dominantAttackType)
    {
        HealthRatio = healthRatio;
        CoveringTurretDps = coveringTurretDps;
        DominantAttackType = dominantAttackType;
    }
}

/// <summary>목표 시설의 방어 상태와 주변 병력, 출현 셀의 현재 및 예정 병력을 나타냅니다.</summary>
public readonly struct SpawnAreaContext
{
    public int CellEnemyCount { get; }
    public int NearbyEnemyCount { get; }
    public int TotalEnemyCount { get; }
    /// <summary>현재 전체 등록 몬스터 중 주변 몬스터의 비율입니다. 전체가 0이면 0%입니다.</summary>
    public double NearbyEnemyPercentage =>
        TotalEnemyCount <= 0 ? 0d : (double)NearbyEnemyCount / TotalEnemyCount * 100d;
    public int NearbyPlayerCount { get; }
    public bool HasNearbyPlayer => NearbyPlayerCount > 0;
    /// <summary>선택 로그에서 주변 터렛의 주력 공격 유형과 구분해 표시하는 목표 시설 자체의 공격 유형입니다.</summary>
    public TargetAttackType AttackType { get; }
    /// <summary>목표 셀의 전략을 정할 때 사용하는 주변 화력과 시설 체력입니다.</summary>
    public SpawnTargetDefense Defense { get; }

    /// <summary>같은 목표 셀을 향하는 지점이 공유하는 이번 자동 요청의 전략입니다.</summary>
    public EncounterStrategy Strategy { get; }

    /// <summary>지역의 전략을 지점별 상황에 반영하면서 시설별 체력과 실제 출현 셀 병력은 유지합니다.</summary>
    /// <param name="strategy">현재 목표 셀에 선정한 전략입니다.</param>
    /// <returns>전략만 교체한 상황입니다.</returns>
    internal SpawnAreaContext WithStrategy(EncounterStrategy strategy) =>
        new(CellEnemyCount, NearbyEnemyCount, TotalEnemyCount, NearbyPlayerCount, AttackType, Defense, strategy);

    /// <summary>인원수 없이 플레이어 존재 여부만 제공하는 호출에서는 한 명의 존재로 표현합니다.</summary>
    public SpawnAreaContext(int cellEnemyCount, int nearbyEnemyCount, int totalEnemyCount, bool hasNearbyPlayer,
        TargetAttackType attackType = TargetAttackType.Unknown)
        : this(cellEnemyCount, nearbyEnemyCount, totalEnemyCount, hasNearbyPlayer ? 1 : 0, attackType, default) { }

    /// <summary>주변 병력과 플레이어 수는 요청 단위로 유지하고 출현 셀의 예정 병력만 배치할 때마다 갱신합니다.</summary>
    /// <param name="cellEnemyCount">출현 셀의 기존 병력과 배치 예정 병력의 합입니다.</param>
    /// <param name="nearbyEnemyCount">목표 주변의 기존 몬스터 수입니다.</param>
    /// <param name="totalEnemyCount">현재 매치에 등록된 전체 몬스터 수입니다.</param>
    /// <param name="nearbyPlayerCount">목표 주변에서 타깃이 될 수 있는 플레이어 수입니다.</param>
    /// <param name="attackType">목표 시설 자체의 공격 유형입니다.</param>
    /// <param name="defense">목표 시설의 체력과 주변 터렛의 지원 화력 정보입니다.</param>
    /// <param name="strategy">지역 판단 전에는 기본 압박을 사용합니다.</param>
    public SpawnAreaContext(int cellEnemyCount, int nearbyEnemyCount, int totalEnemyCount, int nearbyPlayerCount,
        TargetAttackType attackType, SpawnTargetDefense defense, EncounterStrategy strategy = EncounterStrategy.Pressure)
    {
        CellEnemyCount = cellEnemyCount;
        NearbyEnemyCount = nearbyEnemyCount;
        TotalEnemyCount = totalEnemyCount;
        NearbyPlayerCount = nearbyPlayerCount;
        AttackType = attackType;
        Defense = defense;
        Strategy = strategy;
    }
}
