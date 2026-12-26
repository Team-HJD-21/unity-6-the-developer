// [분대 프리셋]
// SpawnCompositionPlanner가 스폰 요청을 받을 때 읽는 분대 한 세트의 구성과 타깃 규칙입니다.
// 자동 편성에서는 분대별 최소 점유율을 먼저 검사합니다. 추첨된 분대는 구성에 적힌 마릿수 그대로 생성 명령에 들어갑니다.
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 분대가 스스로 찾을 수 있는 타깃과 플레이어 감지 시 타깃 전환 여부를 지정합니다.
/// </summary>
public enum EnemyTargetRule
{
    /// <summary>시설을 자동으로 검색하며, 플레이어를 감지하면 타깃을 전환할 수 있습니다.</summary>
    PlayerOrTurret = 0,

    /// <summary>플레이어만 검색하고 타깃으로 배정합니다.</summary>
    PlayerOnly = 1,

    /// <summary>시설만 검색하고 타깃으로 배정합니다.</summary>
    TurretOnly = 2
}

/// <summary>
/// 자동 편성에서 타깃 주변 상황에 따라 추첨 가중치를 조정할 전투 역할입니다.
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
/// 한 세트에 넣을 적 종류와 마릿수를 정의합니다. 분대가 선택되면 모든 구성 항목을 함께 사용합니다.
/// </summary>
[Serializable]
public sealed class EnemySquadCompositionEntry
{
    [SerializeField] private string _enemyId;
    [SerializeField, Min(1)] private int _weight = 1;

    /// <summary><see cref="EnemyCatalog"/>에서 생성 비용과 프리팹을 조회할 적의 ID입니다.</summary>
    public string EnemyId => _enemyId;

    /// <summary>
    /// 한 세트에 들어갈 해당 적의 마릿수입니다. 여러 세트를 생성할 때는 세트 수만큼 곱합니다.
    /// </summary>
    public int Weight => _weight;
}

/// <summary>
/// 분대 명령에 대응하는 구성과 자동 편성 조건을 Inspector에서 설정합니다.
/// Planner가 이번 요청에 사용할 수 있는 분대를 선별하고 예산과 마릿수에 맞춰 생성할 세트 수를 결정합니다.
/// </summary>
[CreateAssetMenu(
    fileName = "EnemySquadPreset",
    menuName = "The Developer/Enemy/Squad Preset")]
public sealed class EnemySquadPreset : ScriptableObject
{
    // Inspector에는 Squad ID로 표시합니다. 기존 에셋과 편성 도구의 직렬화 경로를 유지합니다.
    [Tooltip("카탈로그에서 이 분대를 식별하는 고유 ID입니다. ID가 중복되거나 앞뒤에 공백이 있으면 재생과 플레이어 빌드를 시작할 수 없습니다.")]
    [SerializeField] private string _squadOrder;
    [SerializeField] private List<EnemySquadCompositionEntry> _composition = new();

    [Header("타깃 규칙")]
    [SerializeField] private EnemyTargetRule _targetRule = EnemyTargetRule.PlayerOrTurret;

    [Header("자동 편성")]
    [Tooltip("일반 자동 추첨 및 환경 규칙의 편성 지정에서 제외합니다. 직접 지정 요청은 사용할 수 있습니다.")]
    [SerializeField] private bool excludeFromProduction;
    [SerializeField] private EnemySquadRole role;
    [Tooltip("같은 역할 안에서 이 분대를 뽑을 때 사용하는 가중치입니다. 0이면 자동 편성에서 제외됩니다.")]
    [SerializeField, Min(0)] private int selectionWeight = 1;
    [Tooltip("현재 점유율이 이 값 이상이면 자동 편성 후보가 됩니다. 0%이면 처음부터 허용합니다. 고정 편성과 이벤트는 이 조건을 적용하지 않습니다.")]
    [SerializeField, Range(0, 100)] private int minimumCapturePercent;

    /// <summary>타깃 주변 상황을 반영해 먼저 추첨할 역할입니다.</summary>
    public EnemySquadRole Role => role;
    /// <summary>역할이 선택된 뒤 같은 역할의 분대끼리 추첨할 때 사용하는 가중치입니다.</summary>
    public int SelectionWeight => selectionWeight;
    /// <summary>자동 편성에 필요한 최소 점유율(0~100%)입니다. 기준 아래로 내려가면 다음 요청부터 다시 잠깁니다.</summary>
    public int MinimumCapturePercent => minimumCapturePercent;
    /// <summary>일반 자동 추첨과 환경 규칙의 편성 지정에서 제외할지 반환합니다.</summary>
    public bool ExcludeFromProduction => excludeFromProduction;

    /// <summary>카탈로그에서 이 분대를 찾을 때 사용하는 대소문자를 구분하는 Squad ID입니다.</summary>
    public string SquadOrder => _squadOrder;

#if UNITY_EDITOR
    /// <summary>개별 분대의 ID를 편집하면 카탈로그의 등록 목록은 그대로이므로 직접 재검사를 요청합니다.</summary>
    private void OnValidate() => EnemySquadPresetCatalog.ScheduleIdValidation();
#endif

    /// <summary>생성 명령을 통해 분대에 전달할 타깃 검색·배정 규칙입니다.</summary>
    public EnemyTargetRule TargetRule => _targetRule;

    /// <summary>한 세트에 포함할 적 종류와 마릿수입니다. 생성 명령에도 이 순서가 유지됩니다.</summary>
    public IReadOnlyList<EnemySquadCompositionEntry> Composition => _composition;

    /// <summary>적 종류별 생성 비용에 마릿수를 곱해 한 세트의 총비용을 계산합니다.</summary>
    /// <param name="catalog">적 ID별 생성 비용을 제공하는 카탈로그입니다.</param>
    /// <returns>한 세트의 비용입니다. 구성이나 비용이 유효하지 않으면 0입니다.</returns>
    public int CalculateCost(EnemyCatalog catalog)
        => TryReadComposition(catalog, out _, out int costPerSet) ? costPerSet : 0;

    /// <summary>한 세트를 검사하면서 총 마릿수와 비용을 함께 계산합니다.</summary>
    /// <param name="catalog">구성에 등록한 적 ID와 마리당 생성 비용을 조회할 카탈로그입니다.</param>
    /// <param name="countPerSet">한 세트의 총 마릿수입니다. 구성이 유효하지 않으면 0입니다.</param>
    /// <param name="costPerSet">한 세트의 총비용입니다. 비용을 계산할 수 없으면 0으로 두어 일반 생산에서 제외합니다.</param>
    /// <returns>적 ID와 마릿수가 유효하면 true입니다. 예산을 쓰지 않는 이벤트는 비용이 0이어도 이 구성을 사용할 수 있습니다.</returns>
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
    /// 한 세트를 배치할 때 필요한 총 마릿수입니다. 구성이 비어 있거나 유효하지 않은 수량이 있으면 0입니다.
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
