// SpawnCompositionPlanner가 자동 편성에서 한 세트 이상 배치 가능한 지역을 모은 후 요청당 한 번 호출합니다.
// 1. 현재 목표 셀들의 평균 지원 화력을 계산하고 집중 돌파 한 곳을 먼저 고릅니다.
// 2. 나머지 지역에서 교전 중인 전선을 고르고, 선정되지 않은 지역은 기본 압박으로 둡니다.
// 3. 지역별 전략을 예산 배분에 전달합니다. 다음 요청에는 직전 플레이어 유무와 전략 타이머만 남깁니다.
using System;
using System.Collections.Generic;
using System.Linq;
using TeamHJD.Game.Domain;
using UnityEngine;
using Area = SpawnBudgetPolicy.Area;

/// <summary>한 매치의 자동 편성에서 지역별 전략을 결정합니다. 추첨 난수나 실제 예산은 사용하지 않습니다.</summary>
internal sealed class EncounterStrategyPolicy
{
    private MatchId _match;
    private Guid _epoch;
    private double _lastSeconds;
    private string _breakthrough;
    private double _breakthroughEnd;

    // 매치의 목표 셀 ID를 사용하므로 같은 전선에 스폰 지점이 여러 개 있어도 시간과 이력을 공유합니다.
    private readonly Dictionary<string, double> _nextBreakthrough = new(StringComparer.Ordinal);
    private Dictionary<string, double> _holdUntil = new(StringComparer.Ordinal);
    private readonly HashSet<string> _previouslyOccupied = new(StringComparer.Ordinal);

    /// <summary>체크포인트 복원이나 시간축 변경 시 미래 시점의 전략과 플레이어 이탈 기록을 제거합니다.</summary>
    internal void Reset()
    {
        _breakthrough = null;
        _breakthroughEnd = 0;
        _holdUntil.Clear();
        _nextBreakthrough.Clear();
        _previouslyOccupied.Clear();
    }

    /// <summary>지역별 상황에 전략을 기록합니다. 필드 시계가 없는 독립 요청은 매번 현재 상황만 판정합니다.</summary>
    /// <param name="areas">셀마다 하나씩 생성한 배치 가능 지역입니다. 입력 순서에 관계없이 같은 후보를 선택합니다.</param>
    /// <param name="settings">전략 설정과 기존 병력 적음 기준 및 진단 로그 설정입니다.</param>
    /// <param name="match">현재 전장 매치의 식별자입니다.</param>
    /// <param name="trend">필드 시계의 시간축 식별자와 경과 게임 초를 제공합니다.</param>
    internal void Evaluate(IReadOnlyList<Area> areas, SquadSelectionSettings settings, MatchId match, RegionCaptureTrend trend)
    {
        double now = trend.GameSeconds;
        if (_match != match || trend.Epoch == Guid.Empty || _epoch != trend.Epoch || now < _lastSeconds)
            Reset();
        _match = match;
        _epoch = trend.Epoch;
        _lastSeconds = now;

        var rules = settings.strategy ?? new EncounterStrategySettings();
        // 타깃 정보가 없는 시험 요청의 기본 체력 0을 파괴 직전으로 오인하지 않습니다.
        var valid = areas.Where(a => a.Situation.Defense.HealthRatio > 0f).ToArray();
        double average = valid.Length == 0 ? 0 : valid.Average(a => a.Situation.Defense.CoveringTurretDps);
        bool keepBreakthrough = _breakthrough != null && now < _breakthroughEnd &&
            valid.Any(a => a.Id == _breakthrough);
        if (!keepBreakthrough)
        {
            // 사라진 목표는 즉시 해제합니다. 검사 간격이 길어져도 대기 시간은 실제 종료 시각부터 계산합니다.
            if (_breakthrough != null)
                _nextBreakthrough[_breakthrough] = Math.Min(now, _breakthroughEnd) + rules.breakthroughCooldownSeconds;
            _breakthrough = SelectBreakthrough(valid, rules, settings.sparseEnemyPercentage, average, now);
            _breakthroughEnd = now + rules.breakthroughSeconds;
        }

        var previousHolds = _holdUntil;
        bool IsHolding(Area a) => previousHolds.TryGetValue(a.Id, out double end) && now < end;
        bool CanHold(SpawnAreaContext area) =>
            area.NearbyEnemyCount >= rules.minimumEnemies && area.NearbyEnemyPercentage > settings.sparseEnemyPercentage &&
            (area.HasNearbyPlayer ||
             (average > 0 && area.Defense.CoveringTurretDps >= average * rules.strongFirepowerPercent / 100d) ||
             (_breakthrough != null && area.NearbyEnemyPercentage >= rules.crowdedEnemyPercent));

        // 돌파와 전선 유지가 겹치면 돌파가 우선입니다. 기존 유지 시간이 끝난 자리만 새 후보로 채웁니다.
        _holdUntil = valid.Where(a => a.Id != _breakthrough && (IsHolding(a) || CanHold(a.Situation)))
            .OrderByDescending(IsHolding)
            .ThenByDescending(a => a.Situation.NearbyPlayerCount >= rules.groupedPlayerCount)
            .ThenByDescending(a => a.Situation.NearbyEnemyPercentage)
            .ThenByDescending(a => a.Situation.Defense.CoveringTurretDps)
            .ThenBy(a => a.Id, StringComparer.Ordinal)
            .Take(rules.maxHoldAreas)
            .ToDictionary(a => a.Id, a => IsHolding(a) ? previousHolds[a.Id] : now + rules.holdSeconds, StringComparer.Ordinal);

        _previouslyOccupied.Clear();
        foreach (var area in areas)
        {
            var state = area.Situation;
            bool holding = _holdUntil.ContainsKey(area.Id);

            var strategy = area.Id == _breakthrough ? EncounterStrategy.Breakthrough
                : holding ? EncounterStrategy.HoldLine : EncounterStrategy.Pressure;
            area.Situation = state.WithStrategy(strategy);
            if (state.HasNearbyPlayer) _previouslyOccupied.Add(area.Id);

            if (settings.logSelectionDecisions)
            {
                bool retained = strategy == EncounterStrategy.Breakthrough ? keepBreakthrough : holding && IsHolding(area);
                Debug.Log($"[EncounterStrategy] {area.Id} {strategy} 유지 중={retained}, " +
                    $"목표 체력={state.Defense.HealthRatio:P1}, 지원 DPS={state.Defense.CoveringTurretDps:0.##}, 평균={average:0.##}, " +
                    $"플레이어={state.NearbyPlayerCount}, 주변 병력={state.NearbyEnemyCount}({state.NearbyEnemyPercentage:0.##}%)");
            }
        }
    }

    /// <summary>같은 목표 셀에서 전략 판단과 돌파 배치에 사용할 대표 시설을 선택합니다.</summary>
    /// <param name="pointIds">최소 한 세트를 배치할 수 있는 지점들의 ID입니다.</param>
    /// <param name="defenses">각 지점이 공격할 시설의 현재 체력 비율과 지원 화력입니다.</param>
    /// <param name="rules">지역 간 돌파 판정과 공유하는 체력 기준입니다.</param>
    /// <returns>대표 시설로 향하는 지점 ID입니다. 살아 있는 시설 정보가 없으면 null입니다.</returns>
    internal static string SelectRepresentativePoint(IReadOnlyList<string> pointIds,
        IReadOnlyDictionary<string, SpawnTargetDefense> defenses, EncounterStrategySettings rules)
    {
        if (defenses == null) return null;
        float criticalRatio = (rules ?? new EncounterStrategySettings()).CriticalHealthRatio;
        string bestId = null;
        SpawnTargetDefense best = default;
        foreach (string id in pointIds)
        {
            if (!defenses.TryGetValue(id, out var candidate) || candidate.HealthRatio <= 0f) continue;
            // 체력이 임계치 이하인 시설을 먼저 고르고 같은 등급 안에서만 지원 화력과 체력을 비교합니다.
            if (bestId != null)
            {
                int order = (best.HealthRatio <= criticalRatio).CompareTo(candidate.HealthRatio <= criticalRatio);
                if (order == 0) order = candidate.CoveringTurretDps.CompareTo(best.CoveringTurretDps);
                if (order == 0) order = candidate.HealthRatio.CompareTo(best.HealthRatio);
                if (order == 0) order = string.CompareOrdinal(id, bestId);
                if (order >= 0) continue;
            }
            bestId = id;
            best = candidate;
        }
        return bestId;
    }

    /// <summary>파괴 직전인 목표를 우선하고, 같은 우선순위에서는 병력이 적거나 플레이어가 방금 떠난 전선을 고릅니다.</summary>
    /// <param name="areas">목표가 살아 있는 지역입니다.</param>
    /// <param name="rules">체력과 화력 기준 및 과밀 기준입니다.</param>
    /// <param name="sparsePercent">병력이 적다고 판단하는 최대 비율입니다. 단위는 퍼센트입니다.</param>
    /// <param name="average">후보 지역의 평균 지원 DPS입니다. 0이면 화력 비교를 생략합니다.</param>
    /// <param name="now">동일 지역의 재선정 제한을 확인할 필드 게임 초입니다.</param>
    /// <returns>선정한 목표 셀의 ID입니다. 조건을 충족하는 지역이 없으면 null입니다.</returns>
    private string SelectBreakthrough(Area[] areas, EncounterStrategySettings rules, float sparsePercent, double average, double now)
    {
        // 대표 시설을 고를 때와 동일한 정밀도로 체력 경계를 비교합니다.
        float criticalRatio = rules.CriticalHealthRatio;
        float weakRatio = (float)(rules.weakHealthPercent / 100d);
        bool Critical(Area a) => a.Situation.Defense.HealthRatio <= criticalRatio;
        bool Vulnerable(Area a) => !a.Situation.HasNearbyPlayer &&
            (a.Situation.Defense.HealthRatio <= weakRatio ||
             (average > 0 && a.Situation.Defense.CoveringTurretDps <= average * rules.weakFirepowerPercent / 100d));

        return areas.Where(a => (!_nextBreakthrough.TryGetValue(a.Id, out double ready) || now >= ready) &&
                                (Critical(a) || Vulnerable(a)))
            .OrderByDescending(Critical)
            .ThenBy(a => a.Situation.NearbyEnemyPercentage >= rules.crowdedEnemyPercent)
            .ThenByDescending(a => a.Situation.NearbyEnemyPercentage <= sparsePercent)
            .ThenByDescending(a => !a.Situation.HasNearbyPlayer && _previouslyOccupied.Contains(a.Id))
            .ThenBy(a => a.Situation.Defense.CoveringTurretDps)
            .ThenBy(a => a.Situation.Defense.HealthRatio)
            .ThenBy(a => a.Id, StringComparer.Ordinal)
            .Select(a => a.Id).FirstOrDefault();
    }
}
