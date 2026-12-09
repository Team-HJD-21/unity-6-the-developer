using UnityEngine;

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
}
