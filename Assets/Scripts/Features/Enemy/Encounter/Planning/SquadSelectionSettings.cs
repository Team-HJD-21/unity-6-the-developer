// 자동 편성에서 지역 전략을 정한 뒤 SpawnBudgetPolicy가 지역별 예산을 나눕니다.
// SquadSelectionPolicy는 같은 전략의 역할 비중을 읽고, 배치 가능한 역할과 해당 역할의 분대를 차례로 추첨합니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using UnityEngine;

/// <summary>자동 편성에서 스폰 시야 제한, 기준 타깃 주변 조사, 분대 선택과 지역 예산 배분에 사용하는 설정입니다.</summary>
[Serializable]
public sealed class SquadSelectionSettings
{
    /// <summary>목표 셀 하나가 먼저 확보할 예산과 나머지 예산의 배분 비중, 일반 분대 다섯 역할의 상대 비중입니다.</summary>
    [Serializable]
    public sealed class StrategyWeights
    {
        [Tooltip("지역별로 먼저 확보할 비용입니다. 실제 최소 편성 비용과 남은 전체 예산을 고려합니다.")]
        [Min(1)] public int minimumBudget;
        [Tooltip("각 지역의 최소 비용을 배정한 뒤 남은 예산을 나눌 때 사용하는 상대 비중입니다.")]
        [Min(1)] public int budgetWeight;
        [Header("역할별 추첨 비중")]
        [Min(1)] public int patrol;
        [Min(1)] public int assault;
        [Min(1)] public int backline;
        [Min(1)] public int summon;
        [Min(1)] public int sustain;

        internal bool IsValid => minimumBudget > 0 && budgetWeight > 0 &&
            patrol > 0 && assault > 0 && backline > 0 && summon > 0 && sustain > 0;
    }

    [Header("전략별 지역 예산과 역할 가중치")]
    public StrategyWeights pressure = new()
    {
        minimumBudget = 5, budgetWeight = 1, patrol = 35, assault = 25, backline = 20, summon = 5, sustain = 15
    };
    public StrategyWeights breakthrough = new()
    {
        minimumBudget = 10, budgetWeight = 3, patrol = 50, assault = 30, backline = 10, summon = 5, sustain = 5
    };
    public StrategyWeights holdLine = new()
    {
        minimumBudget = 5, budgetWeight = 2, patrol = 10, assault = 10, backline = 25, summon = 10, sustain = 45
    };

    [Header("주변 조사")]
    [Min(0)] public int nearbyCellRadius = 1;

    [Header("상황 판단")]
    [InspectorName("병력 적음 기준 (%)")]
    [Tooltip("전체 등록 몬스터 중 주변 몬스터의 비율이 이 값 이하면 적음으로 판단합니다.")]
    [Range(0f, 100f)] public float sparseEnemyPercentage = 20f;

    [Header("전장 전략 판단")]
    [Tooltip("자동 편성의 목표 셀별 전략과 유지 시간을 설정합니다.")]
    public EncounterStrategySettings strategy = new();

    [Header("선택과 배치")]
    [Min(1)] public int maxEnemiesPerCell = 20;

    [Header("스폰 시야 제한")]
    [InspectorName("시야 추가 제한 거리")]
    [Tooltip("자동 편성에서 플레이어 화면의 각 변 바깥으로 추가 확보할 월드 거리입니다. 시야 정보가 없으면 적용하지 않습니다.")]
    [Min(0f)] public float visibilityMargin = 2f;

    [Header("진단")]
    public bool logSelectionDecisions;

    public bool IsValid => nearbyCellRadius >= 0 && sparseEnemyPercentage >= 0f &&
        sparseEnemyPercentage <= 100f && maxEnemiesPerCell > 0 &&
        float.IsFinite(visibilityMargin) && visibilityMargin >= 0f &&
        pressure?.IsValid == true && breakthrough?.IsValid == true && holdLine?.IsValid == true;

    /// <summary>예산 배분과 분대 추첨이 같은 지역의 설정을 공유하도록 합니다.</summary>
    /// <param name="selectedStrategy">목표 셀의 이번 요청에 적용할 전략입니다.</param>
    /// <returns>해당 전략의 예산과 역할별 가중치입니다.</returns>
    internal StrategyWeights GetWeights(EncounterStrategy selectedStrategy) => selectedStrategy switch
    {
        EncounterStrategy.Breakthrough => breakthrough,
        EncounterStrategy.HoldLine => holdLine,
        _ => pressure
    };

    /// <summary>해금된 후보의 역할 비중을 조회합니다. 전략이 정해지기 전에는 기본 압박을 기준으로 지원 역할을 확인합니다.</summary>
    /// <param name="role">후보 분대의 역할입니다.</param>
    /// <param name="selectedStrategy">해당 목표 셀에 선택된 전략입니다.</param>
    /// <returns>추첨에 사용할 상대 비중입니다. 지원하지 않는 역할이면 0입니다.</returns>
    public int GetRoleWeight(EnemySquadRole role, EncounterStrategy selectedStrategy = EncounterStrategy.Pressure)
    {
        var weights = GetWeights(selectedStrategy);
        return role switch
        {
            EnemySquadRole.Patrol => weights.patrol,
            EnemySquadRole.Assault => weights.assault,
            EnemySquadRole.Backline => weights.backline,
            EnemySquadRole.Summon => weights.summon,
            EnemySquadRole.Sustain => weights.sustain,
            // 별도 카탈로그에서 기습을 허용한 경우만 사용합니다. 야간 지정 요청은 이 추첨을 거치지 않습니다.
            EnemySquadRole.Ambush => 1,
            _ => 0
        };
    }
}

/// <summary>지역 전략과 남은 수용량에 따라 Core 난수로 역할과 분대를 추첨합니다.</summary>
public static class SquadSelectionPolicy
{
    private static readonly EnemySquadRole[] SelectableRoles =
    {
        EnemySquadRole.Patrol,
        EnemySquadRole.Assault,
        EnemySquadRole.Backline,
        EnemySquadRole.Summon,
        EnemySquadRole.Sustain,
        EnemySquadRole.Ambush
    };

    /// <summary>선택 로그에서 실제 추첨과 동일한 전략별 비중을 표시합니다.</summary>
    /// <param name="role">확인할 분대 역할입니다.</param>
    /// <param name="area">지역의 전략과 전장 상태입니다.</param>
    /// <param name="settings">자동 편성에 적용한 설정입니다.</param>
    /// <returns>역할의 상대 비중입니다. 설정이나 역할이 유효하지 않으면 0입니다.</returns>
    public static double CalculateRoleWeight(EnemySquadRole role, SpawnAreaContext area,
        SquadSelectionSettings settings) =>
        settings?.IsValid == true ? settings.GetRoleWeight(role, area.Strategy) : 0d;

    /// <summary>실제로 배치할 수 있는 역할의 비중만 합산하고 선택된 역할 안에서 분대를 추첨합니다.</summary>
    /// <param name="candidates">해금 조건과 잔여 예산, 마릿수 한도를 통과한 분대입니다.</param>
    /// <param name="area">지역 전략과 출현 셀의 현재 병력입니다.</param>
    /// <param name="settings">전략별 역할 비중과 셀 상한입니다.</param>
    /// <param name="random">역할과 분대를 순서대로 추첨할 난수원입니다.</param>
    /// <param name="selected">추첨에 성공한 분대입니다. 실패하면 null입니다.</param>
    /// <returns>유효한 설정과 난수원으로 한 분대를 선택하면 true입니다.</returns>
    public static bool TrySelect(IReadOnlyList<EnemySquadPreset> candidates, SpawnAreaContext area,
        SquadSelectionSettings settings, IRandomSource random, out EnemySquadPreset selected)
    {
        selected = null;
        if (candidates == null || settings == null || !settings.IsValid || random == null || !random.IsAvailable)
            return false;

        int capacity = settings.maxEnemiesPerCell - area.CellEnemyCount;
        if (capacity <= 0) return false;
        double totalRoleWeight = 0d;
        foreach (EnemySquadRole role in SelectableRoles)
        {
            if (!HasCandidate(candidates, role, capacity)) continue;
            totalRoleWeight += settings.GetRoleWeight(role, area.Strategy);
        }
        if (totalRoleWeight <= 0d) return false;

        double roleRoll = random.NextDouble(0d, totalRoleWeight);
        EnemySquadRole selectedRole = default;
        bool hasSelectedRole = false;
        foreach (EnemySquadRole role in SelectableRoles)
        {
            if (!HasCandidate(candidates, role, capacity)) continue;
            double roleWeight = settings.GetRoleWeight(role, area.Strategy);
            if (roleWeight <= 0d) continue;
            selectedRole = role;
            hasSelectedRole = true;
            if (roleRoll < roleWeight) break;
            roleRoll -= roleWeight;
        }
        if (!hasSelectedRole) return false;

        double totalPresetWeight = 0d;
        foreach (EnemySquadPreset preset in candidates)
            if (IsCandidateForRole(preset, selectedRole, capacity))
                totalPresetWeight += preset.SelectionWeight;
        if (totalPresetWeight <= 0) return false;

        double presetRoll = random.NextDouble(0d, totalPresetWeight);
        foreach (EnemySquadPreset preset in candidates)
        {
            if (!IsCandidateForRole(preset, selectedRole, capacity)) continue;
            if (presetRoll < preset.SelectionWeight)
            {
                selected = preset;
                return true;
            }
            presetRoll -= preset.SelectionWeight;
        }
        return false;
    }

    private static bool HasCandidate(IReadOnlyList<EnemySquadPreset> candidates,
        EnemySquadRole role, int capacity)
    {
        foreach (EnemySquadPreset preset in candidates)
            if (IsCandidateForRole(preset, role, capacity)) return true;
        return false;
    }

    private static bool IsCandidateForRole(EnemySquadPreset preset, EnemySquadRole role, int capacity)
        => preset != null && preset.Role == role && preset.SelectionWeight > 0 &&
           preset.TotalWeight > 0 && preset.TotalWeight <= capacity;
}
