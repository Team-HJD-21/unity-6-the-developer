using System;
using UnityEngine;
using Progress = AllyPlayerActionIntent.Progress;

/// <summary>선택한 목표의 행동 가능 위치로 접근합니다. 도착 후 행동 가능 여부는 다시 판단합니다.</summary>
internal sealed class AllyPlayerMoveToTarget
{
    private readonly AllyPlayerNavigation _navigation;
    internal Vector2? CurrentWaypoint => _navigation.CurrentWaypoint;
    internal AllyPlayerMoveToTarget(AllyPlayerNavigation navigation) =>
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));

    internal AllyPlayerActionIntent Tick(in AllyPlayerDecision.Result decision, Vector2 position, Vector2 feet,
        double now)
    {
        if (decision.IsPointMove && decision.ApproachPosition is Vector2 point)
            return _navigation.Tick(position, feet, point, now, true, allowSampledEnd: true);

        // 기존 행동의 ApproachPosition은 사선·타격 범위를 확인한 Planner의 결과입니다.
        bool supported = decision.Action == AllyPlayerDecision.State.Combat || decision.Action == AllyPlayerDecision.State.Repair ||
            decision.Action == AllyPlayerDecision.State.Restore || decision.Action == AllyPlayerDecision.State.UseEquippedSkill;
        if (!supported || !decision.NeedsApproach || !decision.ApproachPosition.HasValue ||
            decision.Target == null || !decision.Target.gameObject.activeInHierarchy ||
            !AllyPlayerMath.IsFinite(decision.Target.position))
        { Cancel(); return AllyPlayerActionIntent.Stop(Progress.Failed); }
        var move = _navigation.Tick(position, feet, decision.ApproachPosition.Value, now, true);
        return new(move.Status, move.Move, decision.Target.position);
    }
    internal void Cancel() => _navigation.Cancel();
}
