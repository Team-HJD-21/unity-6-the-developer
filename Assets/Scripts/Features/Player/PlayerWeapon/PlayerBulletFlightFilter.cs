using System.Collections.Generic;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>탄환의 실제 충돌 검사와 발사 전 사선 검사에 공통 레이어 규칙을 적용합니다.</summary>
internal static class PlayerBulletFlightFilter
{
    internal static int ResolveHitboxLayers(Collider2D hitbox, Rigidbody2D body)
    {
        int included = Physics2D.GetLayerCollisionMask(hitbox.gameObject.layer) |
            hitbox.includeLayers.value | body.includeLayers.value;
        return included & ~(hitbox.excludeLayers.value | body.excludeLayers.value);
    }

    internal static ContactFilter2D Create(int layers)
    {
        var filter = new ContactFilter2D { useTriggers = true };
        filter.SetLayerMask(layers);
        return filter;
    }

    internal static ContactFilter2D ReadPrefab(Rigidbody2D body)
    {
        int hitLayers = 0;
        foreach (var hitbox in body.GetComponentsInChildren<Collider2D>(true))
        {
            // 생성 전 프리팹에서는 물리 연결 대신 Transform 계층에서 콜라이더의 소유자를 확인합니다.
            if (hitbox.GetComponentInParent<Rigidbody2D>(true) == body)
                hitLayers |= ResolveHitboxLayers(hitbox, body);
        }
        return Create(hitLayers);
    }

    /// <summary>발사자의 몸에서 총구까지 충돌 후보를 조회합니다.</summary>
    internal static int RaycastToMuzzle(Transform shooter, Vector2 muzzle, ContactFilter2D filter,
        List<RaycastHit2D> hits)
    {
        Vector2 origin = shooter.position;
        Vector2 offset = muzzle - origin;
        float distance = offset.magnitude;
        if (distance <= .001f)
        {
            hits.Clear();
            return 0;
        }

        return shooter.gameObject.scene.GetPhysicsScene2D().Raycast(origin, offset / distance, distance, filter, hits);
    }
}
