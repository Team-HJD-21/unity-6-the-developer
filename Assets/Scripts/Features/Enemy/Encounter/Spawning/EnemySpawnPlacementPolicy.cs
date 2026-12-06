// World origin의 XY 후보를 요청 영역·현재 Grid·NavMesh 표면과 대조합니다.
// 적마다 최대 16회만 탐색하며 실패를 보고하고 다른 위치/전달 방식으로 대체하지 않습니다.
using System;
using TeamHJD.Game.Application;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Contracts;
using UnityEngine;
using UnityEngine.AI;
/// <summary>
/// 요청 영역 안에서 Grid 점유와 NavMesh 조건을 만족하는 생성 위치를 찾는다.
/// </summary>
public static class EnemySpawnPlacementPolicy
{
    /// <summary>일반 SpawnPoint도 반경 안의 NavMesh 위치만 사용합니다. 물·장애물 쪽 추첨은 최대 16회 안에서 재시도합니다.</summary>
    public static bool TryResolvePoint(SpawnPoint point, IRandomSource random, BattlefieldSpatialSnapshot battlefield,
        out Vector3 position, out string reason, int agentTypeId = 0, int areaMask = NavMesh.AllAreas)
    {
        position = default;
        reason = "No valid NavMesh location inside the SpawnPoint radius after 16 attempts.";
        if (point == null || !point.CanSpawnEnemies || (random != null && !random.IsAvailable)) return false;
        var filter = new NavMeshQueryFilter { agentTypeID = agentTypeId, areaMask = areaMask };
        for (int attempt = 0; attempt < 16; attempt++)
        {
            var sample = random?.InsideUnitCircle();
            // Match 밖의 기존 독립 Scene 시험만 Unity 난수를 허용합니다.
            Vector2 offset = sample.HasValue ? new Vector2((float)sample.Value.X, (float)sample.Value.Y)
                : UnityEngine.Random.insideUnitCircle;
            Vector3 candidate = point.Position + (Vector3)(offset * point.SpawnRadius);
            if (!TryResolvePointCandidate(point, battlefield, candidate, filter, out position)) continue;
            reason = "";
            return true;
        }
        return false;
    }

    /// <summary>경고 전에 중앙과 주변의 NavMesh를 확인합니다. 매치의 배치 난수는 소비하지 않습니다.</summary>
    internal static bool HasPointPlacement(SpawnPoint point, BattlefieldSpatialSnapshot battlefield, NavMeshQueryFilter filter)
    {
        if (!point.CanSpawnEnemies) return false;
        if (TryResolvePointCandidate(point, battlefield, point.Position, filter, out _)) return true;
        if (point.SpawnRadius <= 0f) return false;

        for (int index = 0; index < 8; index++)
        {
            float angle = index * (Mathf.PI / 4f);
            var direction = new Vector3(Mathf.Cos(angle), Mathf.Sin(angle));
            if (TryResolvePointCandidate(point, battlefield, point.Position + direction * (point.SpawnRadius * .5f), filter, out _) ||
                TryResolvePointCandidate(point, battlefield, point.Position + direction * point.SpawnRadius, filter, out _))
                return true;
        }
        return false;
    }

    /// <summary>지정 지점의 배치 후보가 NavMesh와 해당 지점의 반경, 전장 범위를 만족하는지 확인합니다.</summary>
    private static bool TryResolvePointCandidate(SpawnPoint point, BattlefieldSpatialSnapshot battlefield,
        Vector3 candidate, NavMeshQueryFilter filter, out Vector3 position)
    {
        position = default;
        if (!NavMesh.SamplePosition(new Vector3(candidate.x, candidate.y, 0), out var hit, .5f, filter) ||
            Vector2.Distance(hit.position, point.Position) > point.SpawnRadius + .001f)
            return false;

        var xy = new BattlefieldPoint(hit.position.x, hit.position.y);
        if (battlefield != null && !battlefield.Grid.Configuration.TryMapPoint(xy, out _, out _)) return false;
        position = new Vector3(hit.position.x, hit.position.y, point.Position.z);
        return true;
    }

    /// <summary>
    /// 요청 영역 안에서 제한된 횟수만 시도해 점유와 NavMesh 조건을 만족하는 위치를 찾는다.
    /// </summary>
    public static bool TryResolve(SpawnArea area, BattlefieldSpatialSnapshot battlefield, IRandomSource random,
        out Vector3 position, out string reason, int agentTypeId = 0, int areaMask = NavMesh.AllAreas)
    {
        position = default; reason = "No valid location inside the requested area/grid/NavMesh after 16 attempts.";
        if (area == null || battlefield == null || random == null || Math.Abs(area.VisualZ) > float.MaxValue) return false;
        var filter = new NavMeshQueryFilter { agentTypeID = agentTypeId, areaMask = areaMask };
        for (int attempt = 0; attempt < 16; attempt++)
        {
            double x = area.Center.X + (random.NextDouble() - .5) * area.Width;
            double y = area.Center.Y + (random.NextDouble() - .5) * area.Height;
            if (Math.Abs(x) > float.MaxValue || Math.Abs(y) > float.MaxValue) continue;
            // 기존 Enemy 길찾기와 동일한 Unity 2D XY NavMesh 표현을 사용합니다.
            if (!NavMesh.SamplePosition(new Vector3((float)x, (float)y, 0), out var hit, .5f, filter)) continue;
            if (Math.Abs(hit.position.x - area.Center.X) > area.Width / 2 + .001 ||
                Math.Abs(hit.position.y - area.Center.Y) > area.Height / 2 + .001) continue;
            var xy = new BattlefieldPoint(hit.position.x, hit.position.y);
            if (!battlefield.Grid.TryGetCellAt(xy, out var cell) || cell.PlayerCount > 0 || cell.TurretCount > 0) continue;
            position = new Vector3(hit.position.x, hit.position.y, (float)area.VisualZ); reason = ""; return true;
        }
        return false;
    }
}
