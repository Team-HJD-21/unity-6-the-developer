using System;
using UnityEngine;
using Progress = AllyPlayerActionIntent.Progress;

/// <summary>Decision이 선택한 사람을 추종하고 추종 거리를 관리합니다.</summary>
internal sealed class AllyPlayerFollow
{
    private const float StopDistance = 2f;
    private const float ResumeDistance = 10f;
    private const float HubFollowDistance = 1.5f;

    private readonly AllyPlayerNavigation _navigation;
    private Transform _target;
    private bool _following;

    internal AllyPlayerFollow(AllyPlayerNavigation navigation)
    {
        _navigation = navigation ?? throw new ArgumentNullException(nameof(navigation));
    }

    internal AllyPlayerActionIntent Tick(in AllyPlayerDecision.Result decision, Vector2 position, Vector2 feet,
        double now)
    {
        Transform human = decision.Target;
        if (decision.NeedsApproach || decision.Action != AllyPlayerDecision.State.Follow || human == null || !human.gameObject.activeInHierarchy ||
            !AllyPlayerActionIntent.IsFinite(position) || !AllyPlayerActionIntent.IsFinite(human.position))
        { Cancel(); return AllyPlayerActionIntent.Stop(Progress.Failed); }
        if (_target != human) { Cancel(); _target = human; }
        Vector2 target = human.position;
        float distance = Vector2.Distance(position, target);
        if (distance <= StopDistance) _following = false;
        else if (distance >= ResumeDistance) _following = true;
        if (!_following) { _navigation.Cancel(); return new(Progress.Running, aimPoint: target); }
        Vector2 destination = target + (position - target).normalized * StopDistance;
        var move = _navigation.Tick(position, feet, destination, now, true);
        // 추종은 접근점 도착으로 끝나지 않습니다. 사람이 다시 멀어지면 계속 따라갑니다.
        return new(move.Status == Progress.Completed ? Progress.Running : move.Status, move.Move, target);
    }

    internal void Cancel() { _following = false; _target = null; _navigation.Cancel(); }

    // Hub에는 필드 NavMesh가 없으므로 직선 추종 의도를 계산합니다.
    internal static AllyPlayerActionIntent TickHub(Vector2 position, Transform human, bool canMove)
    {
        Vector2 aim = human != null ? human.position : position;
        Vector2 offset = aim - position;
        Vector2 move = canMove && offset.sqrMagnitude > HubFollowDistance * HubFollowDistance
            ? offset.normalized : Vector2.zero;
        return new(Progress.Running, move, aim);
    }
}
