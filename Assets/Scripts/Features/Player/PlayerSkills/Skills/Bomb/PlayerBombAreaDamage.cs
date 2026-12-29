using System;
using System.Collections.Generic;
using TeamHJD.Game.Enemy.Contracts;
using UnityEngine;
using UnityEngine.Pool;

/// <summary>폭발 범위의 적에게 대상당 한 번만 피해를 적용합니다.</summary>
public sealed class PlayerBombAreaDamage
{
    private readonly HashSet<EnemyHealth> _hitEnemies = new();
    public void Reset() { _hitEnemies.Clear(); }
    public void Apply(Vector3 position, float radius, float damage) => Apply(null, position, radius, damage, null);

    internal int Apply(Component source, Vector3 position, float radius, float damage, Action<EnemyHealth> enemyDefeated)
    {
        // 감지 센서가 폭발에 닿아도 실제 피격 부위가 범위 밖이면 연쇄 폭파 횟수에도 포함하지 않습니다.
        var physics = source != null ? source.gameObject.scene.GetPhysicsScene2D() : Physics2D.defaultPhysicsScene;
        var filter = new ContactFilter2D { useTriggers = true };
        filter.SetLayerMask(LayerMask.GetMask("EnemyHurtbox"));
        using var lease = ListPool<Collider2D>.Get(out var hits);
        physics.OverlapCircle(position, Mathf.Max(.01f, radius), filter, hits);
        int amount = Mathf.RoundToInt(Mathf.Max(0f, damage));
        int damaged = 0;
        foreach (var hit in hits)
        {
            if (hit == null) continue;
            var health = hit.GetComponentInParent<EnemyHealth>();
            if (health == null || health.IsDead || !_hitEnemies.Add(health)) continue;
            if (source != null && !PlayerSupportTargets.Valid(source, health)) continue;
            if (!health.TryTakeDamage(amount, AttackSourceType.Player)) continue;
            damaged++;
            if (health.IsDead) enemyDefeated?.Invoke(health);
        }
        return damaged;
    }
}
