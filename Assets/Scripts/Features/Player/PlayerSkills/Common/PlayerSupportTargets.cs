using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>냉기 폭발, 위성 폭격과 드론이 같은 씬과 같은 판에서 공격 가능한 적을 판별합니다.</summary>
internal sealed class PlayerSupportTargets
{
    private readonly List<Collider2D> _hits = new();
    private readonly HashSet<EnemyHealth> _targets = new();

    private static IMatchTime TimeOf(Component owner) =>
        owner.GetComponent<PlayerMatchPresence>()?.TimeSource ?? owner.GetComponent<FieldSimulationActor>()?.TimeSource;

    internal static bool Valid(Component owner, EnemyHealth target) => Valid(owner, target, TimeOf(owner));

    private static bool Valid(Component owner, EnemyHealth target, IMatchTime time)
    {
        if (target == null || target.gameObject.scene != owner.gameObject.scene || target.IsDead ||
            !target.CanBeAttackedBy(AttackSourceType.Player) || !FieldSimulationTime.CanAdvance(target)) return false;
        return PlayerSpannerTargeting.SharesMatchExecution(time, target.GetComponentInParent<FieldSimulationActor>()?.TimeSource);
    }

    internal HashSet<EnemyHealth> Within(Component owner, Vector2 center, float radius)
    {
        _targets.Clear();
        var time = TimeOf(owner);
        var filter = new ContactFilter2D { useTriggers = true };
        filter.SetLayerMask(LayerMask.GetMask("EnemyHurtbox"));
        owner.gameObject.scene.GetPhysicsScene2D().OverlapCircle(center, radius, filter, _hits);
        foreach (var hit in _hits)
        {
            if (hit == null || hit.gameObject.scene != owner.gameObject.scene) continue;
            var enemy = hit.GetComponentInParent<EnemyHealth>();
            if (Valid(owner, enemy, time)) _targets.Add(enemy);
        }
        _hits.Clear();
        return _targets;
    }
}
