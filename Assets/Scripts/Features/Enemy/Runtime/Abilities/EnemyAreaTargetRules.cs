using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 적의 범위 공격과 감속 효과에 사용할 탐색 필터와 대상 판정 규칙을 제공합니다.
/// 각 능력이 효과 중심과 반경으로 물리 조회를 수행한 뒤 후보의 필드 참여 상태를 확인합니다.
/// 원형 지면 공격은 플레이어의 발 피벗을 추가로 검사하고 시설은 콜라이더가 겹친 결과를 유지합니다.
/// </summary>
internal static class EnemyAreaTargetRules
{
    // 범위 조회 필터
    private static readonly int FeetLayer = LayerMask.NameToLayer("PlayerFeetBox");
    private static readonly int HurtboxMask = LayerMask.GetMask("PlayerHurtbox");

    /// <summary>공격 예고 위치나 감속 대상을 찾을 때 상체 트리거와 발 콜라이더를 모두 수집합니다.</summary>
    internal static readonly ContactFilter2D PlayerDetectionFilter = new()
    {
        useTriggers = true, useLayerMask = true, layerMask = LayerMask.GetMask("PlayerHurtbox", "PlayerFeetBox")
    };

    /// <summary>플레이어 전용 지면 공격에서 트리거가 아닌 발 콜라이더만 수집합니다.</summary>
    internal static readonly ContactFilter2D PlayerFeetFilter = CreateGroundAttackFilter(1 << FeetLayer);

    /// <summary>폭발 시 플레이어 상체를 제외한 모든 레이어에서 발과 시설 등의 후보를 수집합니다.</summary>
    internal static readonly ContactFilter2D ExplosionFilter = CreateGroundAttackFilter(Physics2D.AllLayers);

    /// <summary>프리팹의 피해 설정을 유지하면서 지면 공격을 조회할 때만 플레이어의 상체 레이어를 발로 교체합니다.</summary>
    /// <param name="damageLayers">능력에 설정한 피해 대상 레이어 마스크입니다.</param>
    /// <returns>발만 조회할 때는 트리거를 제외하고, 시설 등 다른 레이어도 조회할 때는 트리거를 허용하는 필터입니다.</returns>
    internal static ContactFilter2D CreateGroundAttackFilter(int damageLayers)
    {
        int feetMask = 1 << FeetLayer;
        if ((damageLayers & HurtboxMask) != 0)
            damageLayers = (damageLayers & ~HurtboxMask) | feetMask;

        var filter = new ContactFilter2D { useTriggers = (damageLayers & ~feetMask) != 0 };
        filter.SetLayerMask(damageLayers);
        return filter;
    }

    // 대상 검증과 거리 판정
    /// <summary>물리 조회에서 찾은 후보가 효과를 적용할 씬과 매치에 속하는지 확인합니다.</summary>
    /// <param name="target">콜라이더에서 찾은 대상입니다. 공격 가능 여부는 호출부에서 별도로 확인합니다.</param>
    /// <param name="scene">범위 효과가 발생한 씬입니다.</param>
    /// <param name="matchId">효과를 발생시킨 매치의 ID입니다. 독립 시험에서는 비워 둘 수 있습니다.</param>
    /// <returns>같은 씬에 있고 연결된 매치 및 필드 참여 조건을 충족하면 true를 반환합니다.</returns>
    internal static bool IsEligibleFieldTarget(ITargetable target, Scene scene, string matchId)
    {
        // 추가로 로드한 씬은 물리 월드를 공유할 수 있으므로 다른 씬의 콜라이더를 먼저 제외합니다.
        var root = target.TargetTransform;
        if (root == null || root.gameObject.scene != scene) return false;
        if (target.TargetType != TargetType.Player)
        {
            if (string.IsNullOrEmpty(matchId)) return true;
            // 별도 필드 시계가 없는 시설은 씬 기준을 유지하고, 시계가 있으면 매치 일치 여부까지 확인합니다.
            var time = root.GetComponentInParent<FieldSimulationActor>()?.TimeSource;
            return time == null || (time.IsAvailable && time.Snapshot.MatchId.Value == matchId);
        }

        var presence = root.GetComponentInParent<PlayerMatchPresence>();
        // 복제본에서도 필드 시간이 흐를 수 있으므로 위치 보고 권한과 필드 진행 상태를 함께 확인합니다.
        if (presence?.TimeSource != null && (!presence.CanReport || !presence.CanSimulateField))
            return false;
        return string.IsNullOrEmpty(matchId) || (presence != null && presence.MatchId.Value == matchId);
    }

    /// <summary>회전된 지면 사각형에 플레이어의 발 피벗이 들어오는지 검사합니다.</summary>
    /// <param name="pivot">타격 시점의 발 월드 좌표입니다.</param>
    /// <param name="center">예고한 사각형의 월드 중심입니다.</param>
    /// <param name="direction">시전 시 고정한 진행 방향의 단위 벡터입니다.</param>
    /// <param name="size">진행 방향의 길이와 좌우 폭입니다. 단위는 월드 유닛입니다.</param>
    /// <returns>경계를 포함해 발이 안에 있으면 true이며 콜라이더만 걸치면 false입니다.</returns>
    internal static bool IsInsideGroundBox(Vector2 pivot, Vector2 center, Vector2 direction, Vector2 size)
    {
        Vector2 offset = pivot - center;
        return Mathf.Abs(Vector2.Dot(offset, direction)) <= size.x * .5f &&
               Mathf.Abs(Vector2.Dot(offset, Vector2.Perpendicular(direction))) <= size.y * .5f;
    }

    /// <summary>타격 시점에 원과 겹친 후보 중 플레이어는 발 피벗까지 원 안에 있는지 확인합니다.</summary>
    /// <param name="target">조회된 콜라이더의 대상입니다.</param>
    /// <param name="hit">같은 중심과 반경으로 실행한 OverlapCircle에서 반환한 콜라이더입니다.</param>
    /// <param name="center">지면 공격 중심의 월드 좌표입니다.</param>
    /// <param name="radiusSquared">월드 유닛으로 지정한 공격 반경의 제곱입니다.</param>
    /// <returns>플레이어는 트리거가 아닌 발 콜라이더와 발 피벗이 모두 범위에 들어오면 경계를 포함해 true를 반환합니다. 다른 대상은 겹침만으로 true를 반환합니다.</returns>
    internal static bool IsHitByGroundCircle(ITargetable target, Collider2D hit, Vector2 center, float radiusSquared)
    {
        // 시설의 트리거는 적중을 허용하지만 플레이어의 감지용 트리거는 피해를 유발하지 않습니다.
        if (target.TargetType != TargetType.Player) return true;
        if (hit.isTrigger || hit.gameObject.layer != FeetLayer) return false;
        var pivot = target.TargetTransform;
        return pivot != null && ((Vector2)pivot.position - center).sqrMagnitude <= radiusSquared;
    }
}
