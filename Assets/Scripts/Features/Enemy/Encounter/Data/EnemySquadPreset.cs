using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 분대의 자동 검색 대상과 플레이어 감지 시 전환 허용 여부를 지정한다.
/// </summary>
public enum EnemyTargetRule
{
    /// <summary>자동 검색은 시설만 대상으로 하며 감지한 플레이어로 전환할 수 있다.</summary>
    PlayerOrTurret = 0,

    /// <summary>검색과 타깃 배정 모두 플레이어만 허용한다.</summary>
    PlayerOnly = 1,

    /// <summary>검색과 타깃 배정 모두 시설만 허용한다.</summary>
    TurretOnly = 2
}

/// <summary>
/// 주변 상황에 따라 선택 비중을 높일 분대의 전투 역할을 구분한다.
/// </summary>
public enum EnemySquadRole
{
    Patrol = 0,
    Assault = 1,
    Backline = 2,
    Summon = 3,
    Sustain = 4,
    Ambush = 7
}

/// <summary>
/// 한 구성 세트에 포함할 적 종류와 상대적인 생성 수량을 정의한다.
/// 예를 들어 가중치 1과 2는 한 세트마다 두 적을 각각 1마리와 2마리 생성한다는 뜻이다.
/// </summary>
[Serializable]
public sealed class EnemySquadCompositionEntry
{
    [SerializeField] private string _enemyId;
    [SerializeField, Min(1)] private int _weight = 1;

    /// <summary>
    /// <see cref="EnemyCatalog"/>에서 생성 프리팹을 찾을 적 정의의 식별 값을 반환한다.
    /// </summary>
    public string EnemyId => _enemyId;

    /// <summary>
    /// 한 구성 세트에 포함할 해당 적의 수를 반환한다.
    /// 전체 생성 수가 늘어나면 Planner가 세트 수만큼 이 값을 곱한다.
    /// </summary>
    public int Weight => _weight;
}

/// <summary>
/// 분대 명령에 대응하는 몬스터 구성 세트를 Inspector에서 설정하는 프리셋이다.
/// 적 프리팹과 스폰 위치는 직접 보유하지 않으며, 요청의 최대 수에 맞춘 실제 생성 수는 Planner가 결정한다.
/// </summary>
[CreateAssetMenu(
    fileName = "EnemySquadPreset",
    menuName = "The Developer/Enemy/Squad Preset")]
public sealed class EnemySquadPreset : ScriptableObject
{
    [SerializeField] private string _squadOrder;
    [SerializeField] private List<EnemySquadCompositionEntry> _composition = new();

    [Header("타깃 규칙")]
    [SerializeField] private EnemyTargetRule _targetRule = EnemyTargetRule.PlayerOrTurret;

    [Header("자동 편성")]
    [Tooltip("일반 자동 추첨 및 환경 규칙의 편성 지정에서 제외합니다. 직접 지정 요청은 사용할 수 있습니다.")]
    [SerializeField] private bool excludeFromProduction;
    [SerializeField] private EnemySquadRole role;
    [Tooltip("자동 선택의 기본 가중치입니다. 0이면 자동 선택에서 제외됩니다.")]
    [SerializeField, Min(0)] private int selectionWeight = 1;

    public EnemySquadRole Role => role;
    public int SelectionWeight => selectionWeight;
    /// <summary>일반 자동 추첨과 환경 규칙의 편성 지정에서 제외할지 반환합니다.</summary>
    public bool ExcludeFromProduction => excludeFromProduction;

    /// <summary>
    /// <see cref="FixedPresetSpawnRequest.SquadOrder"/>와 비교해 이 프리셋을 선택할 명령 값을 반환한다.
    /// </summary>
    public string SquadOrder => _squadOrder;

    /// <summary>이 편성의 분대에 적용할 타깃 검색·배정 규칙을 반환한다.</summary>
    public EnemyTargetRule TargetRule => _targetRule;

    /// <summary>
    /// 한 구성 세트에 포함할 적 종류와 종류별 가중치 목록을 반환한다.
    /// 목록의 순서는 생성 명령에도 유지된다.
    /// </summary>
    public IReadOnlyList<EnemySquadCompositionEntry> Composition => _composition;

    /// <summary>
    /// 한 구성 세트의 몬스터별 생성 비용과 마릿수를 곱해 합산한다.
    /// 카탈로그나 구성, 적 정의 또는 비용이 유효하지 않으면 0을 반환한다.
    /// </summary>
    public int CalculateCost(EnemyCatalog catalog)
        => TryReadComposition(catalog, out _, out int costPerSet) ? costPerSet : 0;

    /// <summary>편성 구성을 검사한다. 유효한 구성이지만 생산 비용을 사용할 수 없으면 비용만 0으로 반환한다.</summary>
    internal bool TryReadComposition(EnemyCatalog catalog, out int countPerSet, out int costPerSet)
    {
        countPerSet = 0;
        costPerSet = 0;
        if (catalog == null || _composition == null || _composition.Count == 0)
            return false;

        int totalCount = 0;
        long totalCost = 0;
        bool hasValidCost = true;
        foreach (EnemySquadCompositionEntry entry in _composition)
        {
            if (entry == null || entry.Weight <= 0 ||
                string.IsNullOrWhiteSpace(entry.EnemyId) ||
                !catalog.TryGetDefinition(entry.EnemyId, out EnemyDefinition definition) ||
                entry.Weight > int.MaxValue - totalCount)
            {
                return false;
            }

            totalCount += entry.Weight;
            if (hasValidCost)
            {
                totalCost += (long)definition.SpawnCost * entry.Weight;
                hasValidCost = definition.SpawnCost > 0 && totalCost <= int.MaxValue;
            }
        }

        countPerSet = totalCount;
        costPerSet = hasValidCost ? (int)totalCost : 0;
        return true;
    }

    /// <summary>
    /// 한 구성 세트를 완성하는 데 필요한 최소 적 수를 반환한다.
    /// 구성 항목이 비어 있거나 가중치가 0 이하이면 계획을 중단할 수 있도록 0을 반환한다.
    /// </summary>
    public int TotalWeight
    {
        get
        {
            int total = 0;
            foreach (var entry in _composition)
            {
                if (entry == null || entry.Weight <= 0)
                    return 0;

                total += entry.Weight;
            }

            return total;
        }
    }
}
