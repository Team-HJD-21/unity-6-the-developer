// EnemySpawnExecutor가 적을 생성하기 직전에 요청한 지점 또는 월드 영역에서 NavMesh 좌표를 찾습니다.
// 일반 자동 편성은 보정된 좌표가 화면 밖에 있을 때만 생성기에 반환합니다.
// 전원 생성 명령에서는 같은 분대가 먼저 확보한 자리와 겹치는 좌표도 같은 탐색 횟수 안에서 다시 뽑습니다.
// 적마다 최대 16회만 탐색하며 실패를 보고하고 다른 위치/전달 방식으로 대체하지 않습니다.
using System;
using TeamHJD.Game.Application;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Contracts;
using UnityEngine;
using UnityEngine.AI;
/// <summary>
/// 요청 영역 안에서 전장과 NavMesh 조건을 만족하는 생성 위치를 찾습니다.
/// </summary>
public static class EnemySpawnPlacementPolicy
{
    /// <summary>스폰 반경 안에서 NavMesh에 보정한 위치가 시야 제한을 통과할 때까지 최대 16회 추첨합니다.</summary>
    /// <param name="point">이번 적을 배치할 스폰 지점입니다.</param>
    /// <param name="random">위치 추첨에 사용할 매치 난수원입니다. 독립 테스트에서는 생략할 수 있습니다.</param>
    /// <param name="battlefield">보정된 위치가 전장 안에 있는지 검사할 자료입니다.</param>
    /// <param name="position">생성할 월드 좌표입니다. 실패하면 기본값입니다.</param>
    /// <param name="reason">허용된 위치를 찾지 못한 이유입니다. 성공하면 빈 문자열입니다.</param>
    /// <param name="agentTypeId">생성할 적의 NavMesh 에이전트 유형입니다.</param>
    /// <param name="areaMask">이동 가능한 NavMesh 영역의 비트 마스크입니다.</param>
    /// <param name="visibility">요청 시점의 시야 제한입니다. 기본값이면 위치를 제한하지 않습니다.</param>
    /// <param name="isPositionAvailable">보정된 좌표에 다른 분대원이 예약한 자리가 없는지 확인합니다. 부분 생성에서는 생략합니다.</param>
    /// <returns>생성 가능한 위치를 찾으면 true입니다. 횟수를 소진해도 시야 안에는 생성하지 않습니다.</returns>
    public static bool TryResolvePoint(SpawnPoint point, IRandomSource random, BattlefieldSpatialSnapshot battlefield,
        out Vector3 position, out string reason, int agentTypeId = 0, int areaMask = NavMesh.AllAreas,
        SpawnVisibilityPolicy visibility = default, Func<Vector3, bool> isPositionAvailable = null)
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
            if (!TryResolvePointCandidate(point, battlefield, candidate, filter, out Vector3 resolvedPosition)) continue;
            // 화면 밖에서 뽑은 점도 NavMesh 보정으로 안쪽에 들어올 수 있어 실제 생성 좌표를 검사합니다.
            if (visibility.IsPositionVisible(resolvedPosition))
            {
                reason = "InsidePlayerView: no offscreen NavMesh location found after 16 attempts.";
                continue;
            }
            if (isPositionAvailable != null && !isPositionAvailable(resolvedPosition))
            {
                reason = "No free squad position inside the SpawnPoint radius after 16 attempts.";
                continue;
            }
            position = resolvedPosition;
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
    /// 지정한 월드 영역 안에서 전장과 NavMesh 조건을 만족하고 다른 분대원이 예약하지 않은 위치를 찾습니다.
    /// </summary>
    /// <param name="area">호스트가 확정한 월드 영역입니다.</param>
    /// <param name="battlefield">플레이어와 시설이 있는 셀을 제외할 전장 정보입니다.</param>
    /// <param name="random">월드 좌표 추첨에 사용할 매치 난수원입니다.</param>
    /// <param name="position">보정된 생성 좌표입니다. 실패하면 기본값입니다.</param>
    /// <param name="reason">배치하지 못한 사유입니다. 성공하면 빈 문자열입니다.</param>
    /// <param name="agentTypeId">생성할 적의 NavMesh 에이전트 유형입니다.</param>
    /// <param name="areaMask">이동 가능한 영역의 비트 마스크입니다.</param>
    /// <param name="isPositionAvailable">같은 명령에서 먼저 확보한 자리와 겹치지 않으면 true를 반환하는 검사입니다.</param>
    /// <returns>최대 16회 안에 유효한 위치를 찾으면 true입니다.</returns>
    public static bool TryResolve(SpawnArea area, BattlefieldSpatialSnapshot battlefield, IRandomSource random,
        out Vector3 position, out string reason, int agentTypeId = 0, int areaMask = NavMesh.AllAreas,
        Func<Vector3, bool> isPositionAvailable = null)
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
            var resolvedPosition = new Vector3(hit.position.x, hit.position.y, (float)area.VisualZ);
            if (isPositionAvailable != null && !isPositionAvailable(resolvedPosition))
            {
                reason = "No free squad position inside the requested area after 16 attempts.";
                continue;
            }
            position = resolvedPosition;
            reason = "";
            return true;
        }
        return false;
    }
}
