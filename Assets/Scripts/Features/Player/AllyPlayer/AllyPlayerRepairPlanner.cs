using UnityEngine;

/// <summary>아군이 접근할 위치에서 스패너 타격으로 포탑을 수리할 수 있는지 조회합니다.</summary>
internal static class AllyPlayerRepairPlanner
{
    internal static bool CanRepairWithNextSwing(PlayerSpannerWeapon spanner, Transform target, Vector2 aimPoint,
        Vector2? ownerPosition = null)
    {
        if (spanner == null || !spanner.enabled || target == null ||
            spanner.Repair == null || spanner.Owner == null) return false;

        Transform owner = spanner.Owner;
        Vector2 position = owner.position;
        Vector2 offset = ownerPosition.GetValueOrDefault(position) - position;
        var visual = spanner.WeaponVisual;
        Vector2 aimOrigin = visual != null && visual.UsesContinuousAim &&
            visual.isActiveAndEnabled && visual.IsConfigured ? visual.ContinuousAimOrigin : position;
        Vector2 direction = aimPoint - (aimOrigin + offset);
        if (!PlayerAimUtility.IsValidDirection(direction)) return false;
        direction.Normalize();
        spanner.GetStrikeGeometry(direction, out var origin, out var range, out var minimumForward);

        // 아직 스패너를 장착하기 전에도 후보 위치를 평가합니다. 실제 타격 판정은 기존 무기에서 수행합니다.
        return spanner.Repair.FindStrikeTarget(owner, direction, origin + offset, range, spanner.AttackArc,
            minimumForward, out _, requireActiveObject: false).Transform == target;
    }
}
