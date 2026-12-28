// [환경별 편성 규칙]
// SpawnCompositionPlanner가 일반 스폰 후보를 고르기 전에 호출합니다.
// 1. 현재 날씨와 시간대에 가장 구체적으로 일치하는 규칙을 선택합니다.
// 2. 분대 지정과 마릿수 상한만 조정하고, 비용 예산과 자동 편성의 해금 판정에 쓸 점유율은 그대로 돌려줍니다.
using System;
using TeamHJD.Game.Domain;
using UnityEngine;

/// <summary>
/// 날씨와 시간 조건에 따라 편성과 요청 마릿수를 조정합니다. 자동 편성의 점유율 조건은 그대로 유지합니다.
/// </summary>
[CreateAssetMenu(fileName = "EncounterEnvironmentProfile", menuName = "The Developer/Enemy/Encounter Environment Profile")]
public sealed class EncounterEnvironmentProfile : ScriptableObject
{
    /// <summary>날씨와 시간대 중 비워 둔 조건은 항상 일치합니다. 두 조건을 모두 비우면 기본 규칙으로 사용합니다.</summary>
    [Serializable]
    private sealed class Rule
    {
        public string ruleId = "environment-rule";
        public string weatherId = "";
        public string timeOfDayId = "";
        public string presetOverride = "";
        [Tooltip("요청의 최대 마릿수에 곱하는 비율입니다. 소수점 이하는 버리고 생성 비용 예산은 유지합니다.")]
        [Range(0, 1)] public float budgetScale = 1;
    }

    // 일치하는 조건 수가 같으면 Inspector에 먼저 등록한 규칙을 적용합니다.
    [SerializeField] private Rule[] rules = Array.Empty<Rule>();

    /// <summary>고정 편성 요청에 환경 규칙을 적용합니다. 분대를 바꿔도 고정 편성이므로 최소 점유율은 검사하지 않습니다.</summary>
    /// <param name="original">요청자가 지정한 분대와 생산 한도입니다.</param>
    /// <param name="environment">요청 시점의 날씨와 시간대입니다.</param>
    /// <param name="presetOverride">환경이 지정한 분대 ID입니다. 비어 있으면 원래 분대를 유지합니다.</param>
    /// <param name="ruleId">적용한 규칙의 ID입니다. 조건이 일치하지 않으면 neutral입니다.</param>
    /// <returns>분대와 마릿수 상한을 조정한 요청입니다. 적용할 규칙이 없으면 원래 요청을 반환합니다.</returns>
    /// <exception cref="InvalidOperationException">환경 규칙 수나 설정값이 허용 범위를 벗어났습니다.</exception>
    internal FixedPresetSpawnRequest Select(FixedPresetSpawnRequest original, MatchEnvironmentSnapshot environment,
        out string presetOverride, out string ruleId)
    {
        var selectedRule = SelectRule(environment, out ruleId);
        presetOverride = selectedRule?.presetOverride?.Trim();
        if (selectedRule == null) return original;
        string squadOrder = string.IsNullOrEmpty(presetOverride) ? original.SquadOrder : presetOverride;
        return new FixedPresetSpawnRequest(squadOrder, ScaleMaxCount(original.MaxCount, selectedRule.budgetScale), original.SpawnBudget);
    }

    /// <summary>자동 편성의 마릿수 상한을 조정합니다. 환경이 분대를 지정해도 Planner는 원래 요청의 점유율로 해금 여부를 검사합니다.</summary>
    /// <param name="original">현재 점유율과 예산을 담은 자동 편성 요청입니다.</param>
    /// <param name="environment">이번 요청에 적용할 날씨와 시간대입니다.</param>
    /// <param name="presetOverride">후보를 제한할 분대 ID입니다. 비어 있으면 해금된 모든 분대에서 추첨합니다.</param>
    /// <param name="ruleId">적용한 환경 규칙의 식별자입니다. 일치하는 규칙이 없으면 neutral입니다.</param>
    /// <returns>선택한 규칙을 적용한 요청입니다. 일치하는 규칙이 없으면 원래 요청을 반환합니다.</returns>
    /// <exception cref="InvalidOperationException">환경 규칙 수나 설정값이 허용 범위를 벗어났습니다.</exception>
    internal AreaSpawnPlanRequest Select(AreaSpawnPlanRequest original, MatchEnvironmentSnapshot environment,
        out string presetOverride, out string ruleId)
    {
        var selectedRule = SelectRule(environment, out ruleId);
        presetOverride = selectedRule?.presetOverride?.Trim();
        // 요청을 다시 만들 때 점유율을 생략하면 기본값 0이 적용되어 이미 해금된 분대까지 제외됩니다.
        return selectedRule == null ? original : new AreaSpawnPlanRequest(original.SpawnBudget,
            ScaleMaxCount(original.MaxCount, selectedRule.budgetScale), original.BudgetAllocations, original.CaptureRatio);
    }

    private static int ScaleMaxCount(int maxCount, float scale) => Math.Min(maxCount, (int)Math.Floor(maxCount * (double)scale));

    /// <summary>환경이 주어지면 일치하는 규칙 중 날씨와 시간대 조건을 가장 많이 지정한 규칙을 고릅니다.</summary>
    /// <param name="environment">현재 환경입니다. null이면 규칙을 적용하지 않습니다.</param>
    /// <param name="ruleId">진단에 기록할 규칙 ID입니다. 선택된 규칙이 없으면 neutral입니다.</param>
    /// <returns>선택한 규칙입니다. 일치하는 규칙이 없으면 null입니다.</returns>
    /// <exception cref="InvalidOperationException">규칙이 64개를 넘거나 규칙의 ID, 분대 지정 또는 마릿수 배율이 유효하지 않습니다.</exception>
    private Rule SelectRule(MatchEnvironmentSnapshot environment, out string ruleId)
    {
        Rule selectedRule = null;
        ruleId = "neutral";
        if (environment == null) return null;
        int bestMatchCount = -1;
        if (rules.Length > 64) throw new InvalidOperationException("Too many Encounter environment rules.");
        foreach (Rule rule in rules)
        {
            if (rule == null || string.IsNullOrWhiteSpace(rule.ruleId) || rule.ruleId.Length > 128 ||
                float.IsNaN(rule.budgetScale) || float.IsInfinity(rule.budgetScale) || rule.budgetScale < 0 || rule.budgetScale > 1 ||
                (rule.presetOverride ?? "").Length > 128)
                throw new InvalidOperationException("Invalid Encounter environment rule.");
            bool requiresWeather = !string.IsNullOrWhiteSpace(rule.weatherId);
            bool requiresTimeOfDay = !string.IsNullOrWhiteSpace(rule.timeOfDayId);
            if (requiresWeather && (!environment.HasWeather || rule.weatherId != environment.WeatherId.Value)) continue;
            if (requiresTimeOfDay && (!environment.HasTimeOfDay || rule.timeOfDayId != environment.TimeOfDayId.Value)) continue;
            int matchedConditionCount = (requiresWeather ? 1 : 0) + (requiresTimeOfDay ? 1 : 0);
            if (matchedConditionCount > bestMatchCount)
            {
                selectedRule = rule;
                bestMatchCount = matchedConditionCount;
            }
        }
        if (selectedRule != null) ruleId = selectedRule.ruleId;
        return selectedRule;
    }
}
