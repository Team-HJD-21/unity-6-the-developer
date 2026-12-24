using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>원형 공격은 플레이어의 발 피벗과 시설의 실제 콜라이더를 기준으로 판정한다.</summary>
internal static class EnemyAreaQuery
{
    // 범위 조회 필터
    private static readonly int FeetLayer = LayerMask.NameToLayer("PlayerFeetBox");
    private static readonly int HurtboxMask = LayerMask.GetMask("PlayerHurtbox");
    // 탐색은 상체 트리거와 발을 모두 포함한다. 지면 피해는 발만 조회한다.
    internal static readonly ContactFilter2D PlayerDetection = new()
    {
        useTriggers = true, useLayerMask = true, layerMask = LayerMask.GetMask("PlayerHurtbox", "PlayerFeetBox")
    };
    internal static readonly ContactFilter2D Players = CreateFilter(1 << FeetLayer);
    internal static readonly ContactFilter2D Explosions = CreateFilter(Physics2D.AllLayers);

    /// <summary>지면 공격의 피해 레이어에서 플레이어의 상체를 발로 교체한다.</summary>
    internal static ContactFilter2D CreateFilter(int damageLayers)
    {
        // 기존 프리팹의 근접 공격 레이어는 유지하고 범위 조회에서만 상체를 발로 교체한다.
        int feetMask = 1 << FeetLayer;
        if ((damageLayers & HurtboxMask) != 0)
            damageLayers = (damageLayers & ~HurtboxMask) | feetMask;

        var filter = new ContactFilter2D { useTriggers = (damageLayers & ~feetMask) != 0 };
        filter.SetLayerMask(damageLayers);
        return filter;
    }

    // 대상 검증과 거리 판정
    /// <summary>대상이 같은 씬에 있고 해당 매치의 필드에서 공격받을 수 있는지 확인한다.</summary>
    internal static bool IsFieldTarget(ITargetable target, Scene scene, string matchId)
    {
        // Additive 씬은 물리 월드를 공유할 수 있다. 매치에 연결되지 않은 독립 시험도 지원한다.
        var root = target.TargetTransform;
        if (root == null || root.gameObject.scene != scene) return false;
        if (target.TargetType != TargetType.Player)
        {
            if (string.IsNullOrEmpty(matchId)) return true;
            var time = root.GetComponentInParent<FieldSimulationActor>()?.TimeSource;
            return time == null || (time.IsAvailable && time.Snapshot.MatchId.Value == matchId);
        }

        var presence = root.GetComponentInParent<PlayerMatchPresence>();
        // 복제본도 필드 시계가 돌아갈 수 있으므로 위치 보고 권한과 필드 진행 상태를 함께 확인한다.
        if (presence?.TimeSource != null && (!presence.CanReport || !presence.CanSimulateField))
            return false;
        return string.IsNullOrEmpty(matchId) || (presence != null && presence.MatchId.Value == matchId);
    }

    /// <summary>플레이어는 발 피벗으로, 시설은 범위 조회에 걸린 콜라이더로 판정한다.</summary>
    internal static bool Contains(ITargetable target, Collider2D hit, Vector2 center, float radiusSquared)
    {
        // 시설은 OverlapCircle 결과를 유지한다. 시설 트리거를 허용해도 플레이어 감지 트리거는 제외한다.
        if (target.TargetType != TargetType.Player) return true;
        if (hit.isTrigger || hit.gameObject.layer != FeetLayer) return false;
        var pivot = target.TargetTransform;
        return pivot != null && ((Vector2)pivot.position - center).sqrMagnitude <= radiusSquared;
    }
}
