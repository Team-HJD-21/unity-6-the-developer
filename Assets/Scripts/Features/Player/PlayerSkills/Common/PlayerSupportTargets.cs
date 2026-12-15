using System.Collections.Generic;
using TeamHJD.Game.Enemy.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>폭격과 드론은 시전자가 속한 장면과 현재 실행 세대의 살아 있는 적만 공격합니다.</summary>
internal sealed class PlayerSupportTargets
{
    private readonly List<Collider2D> _hits = new();
    private readonly HashSet<EnemyHealth> _targets = new();

    internal static bool Valid(Component owner, EnemyHealth target)
    {
        if (target == null || target.gameObject.scene != owner.gameObject.scene || target.IsDead ||
            !target.CanBeAttackedBy(AttackSourceType.Player) || !FieldSimulationTime.CanAdvance(target)) return false;
        var time = owner.GetComponent<PlayerMatchPresence>()?.TimeSource ?? owner.GetComponent<FieldSimulationActor>()?.TimeSource;
        return PlayerSpannerTargeting.SharesMatchExecution(time, target.GetComponentInParent<FieldSimulationActor>()?.TimeSource);
    }

    internal HashSet<EnemyHealth> Within(Component owner, Vector2 center, float radius)
    {
        _targets.Clear();
        var filter = new ContactFilter2D { useTriggers = true };
        filter.SetLayerMask(LayerMask.GetMask("EnemyHurtbox"));
        owner.gameObject.scene.GetPhysicsScene2D().OverlapCircle(center, radius, filter, _hits);
        foreach (var hit in _hits)
        {
            if (hit == null) continue;
            var enemy = hit.GetComponentInParent<EnemyHealth>();
            if (Valid(owner, enemy)) _targets.Add(enemy);
        }
        return _targets;
    }
}
