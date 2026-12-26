using System.Collections.Generic;
using TeamHJD.Game.Enemy.Contracts;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 한 틱 동안 같은 출처의 감속 영역에 들어온 플레이어를 모읍니다.
/// 영역이 겹쳐도 진입과 이탈을 한 번씩만 전달하며 능력이 중단되면 감속을 해제합니다.
/// </summary>
internal sealed class AreaSlowTracker
{
    // 실행 중 참조와 상태
    private readonly EnemyAbility _owner;
    private readonly int _sourceId;
    private readonly List<Collider2D> _hits;
    // _active는 직전 틱에 감속한 대상, _inside는 이번 틱에 같은 출처의 영역을 하나라도 밟은 대상이다.
    private HashSet<IMovementEffectReceiver> _active = new();
    private HashSet<IMovementEffectReceiver> _inside = new();

    // 생성자
    /// <summary>감속을 적용할 능력과 출처를 지정하고 범위 조회 목록을 준비한다.</summary>
    internal AreaSlowTracker(EnemyAbility owner, int sourceId, List<Collider2D> hits = null)
    {
        _owner = owner;
        _sourceId = sourceId;
        _hits = hits ?? new List<Collider2D>();
    }

    // 외부 호출과 상태 변경
    /// <summary>각 영역에서 상체와 발을 탐색하고 발 피벗이 반경 안에 새로 들어온 플레이어에게 감속을 적용합니다.</summary>
    /// <param name="center">감속 영역 중심의 월드 좌표입니다.</param>
    /// <param name="radius">월드 유닛으로 지정한 감속 반경입니다.</param>
    /// <param name="speedMultiplier">진입 시 적용할 이동 속도 배율입니다.</param>
    internal void Collect(Vector2 center, float radius, float speedMultiplier)
    {
        float radiusSquared = radius * radius;
        _owner.gameObject.scene.GetPhysicsScene2D().OverlapCircle(
            center, radius, EnemyAreaTargetRules.PlayerDetectionFilter, _hits);
        foreach (var hit in _hits)
        {
            if (!_owner.TryGetFieldPlayer(hit, out var player) ||
                ((Vector2)player.transform.position - center).sqrMagnitude > radiusSquared) continue;

            var receiver = player.GetComponentInParent<IMovementEffectReceiver>();
            if (receiver != null && _inside.Add(receiver) && !_active.Contains(receiver))
                receiver.SetAreaSlow(_sourceId, speedMultiplier);
        }
    }

    /// <summary>모든 감속 영역을 벗어난 대상의 효과를 해제하고 다음 틱에 비교할 목록을 준비한다.</summary>
    internal void FinishStep()
    {
        // 마지막 원이 만료되어 이번 틱에 Collect가 한 번도 호출되지 않아도 이탈을 반영한다.
        foreach (var receiver in _active)
            if (!_inside.Contains(receiver) && receiver is Component component && component != null)
                receiver.ClearAreaSlow(_sourceId);

        (_active, _inside) = (_inside, _active);
        _inside.Clear();
    }

    /// <summary>이 출처가 적용한 감속을 모두 해제한다.</summary>
    internal void Clear()
    {
        // FinishStep 전에 중단되면 이번 틱에 처음 감속된 대상은 _inside에만 있다.
        _active.UnionWith(_inside);
        _inside.Clear();
        FinishStep();
    }
}
