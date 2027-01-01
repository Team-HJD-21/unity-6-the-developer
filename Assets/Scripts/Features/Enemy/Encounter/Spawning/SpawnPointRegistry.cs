// Executor가 씬의 스폰 지점을 갱신할 때 등록 순서와 고유 ID별 조회 정보를 함께 관리합니다.
// Planner는 목록에서 후보를 추리고 Executor는 후보 ID로 지점을 찾아 실행 직전의 생성 가능 여부를 확인합니다.
using System;
using System.Collections.Generic;

namespace TeamHJD.Game.Domain
{
    /// <summary>
    /// 비활성 또는 점령된 지점도 등록 상태로 유지하고, 지역별 생성 제한을 각 지점에 적용합니다.
    /// </summary>
    public class SpawnPointRegistry
    {
        public sealed class RegionGroup
        {
            public int RegionId { get; }
            public IReadOnlyList<SpawnPoint> SpawnPoints { get; }

            internal RegionGroup(int regionId, List<SpawnPoint> spawnPoints)
            {
                RegionId = regionId;
                SpawnPoints = spawnPoints.AsReadOnly();
            }
        }

        private readonly List<SpawnPoint> spawnPoints = new();
        // 대체 지점을 시도할 때마다 목록을 순회하지 않도록 등록이 끝난 ID를 대소문자까지 구분해 보관합니다.
        private readonly Dictionary<string, SpawnPoint> spawnPointsById = new(StringComparer.Ordinal);
        private IReadOnlyList<RegionGroup> regionGroups = Array.Empty<RegionGroup>();
        private readonly Dictionary<int, bool> regionSpawnStates = new();
        private RegionGridDefinition regionDefinition;
        private RegionGridSnapshot captureSnapshot;
        private double captureMargin;

        public bool IsRegionGroupsInitialized => regionDefinition != null;

        public IReadOnlyList<SpawnPoint> GetRegisteredSpawnPoints() => spawnPoints.AsReadOnly();

        /// <summary>초기화된 Region 그룹을 반환한다. 그룹을 생성하거나 상태를 변경하지 않는다.</summary>
        public IReadOnlyList<RegionGroup> GetRegionGroups() => regionGroups;

        /// <summary>지점 등록 후 최초 Core Region Snapshot으로 정적 Region 그룹을 구성한다.</summary>
        public void InitializeRegionGroups(RegionGridSnapshot regionSnapshot)
        {
            if (regionSnapshot == null)
                throw new ArgumentNullException(nameof(regionSnapshot));

            if (ReferenceEquals(regionDefinition, regionSnapshot.Definition))
                return;

            regionDefinition = regionSnapshot.Definition;
            RebuildRegionGroups();
        }

        /// <summary>Match 종료 시 Region 제어 상태를 해제하고 개별 지점 설정은 유지한다.</summary>
        public void ResetRegionGroups()
        {
            foreach (SpawnPoint point in spawnPoints)
                if (point != null)
                {
                    point.SetRegionSpawnEnabled(true);
                    point.SetCaptureExclusion(string.Empty);
                }

            regionDefinition = null;
            regionGroups = Array.Empty<RegionGroup>();
            regionSpawnStates.Clear();
            captureSnapshot = null;
        }

        private void RebuildRegionGroups()
        {
            var groups = new SortedDictionary<int, List<SpawnPoint>>();
            foreach (SpawnPoint spawnPoint in spawnPoints)
            {
                if (spawnPoint == null)
                    continue;

                // Region 정의가 바뀌어 그룹에서 제외된 지점에 이전 제한을 남기지 않는다.
                spawnPoint.SetRegionSpawnEnabled(true);
                var position = spawnPoint.Position;
                var point = new BattlefieldPoint(position.x, position.y);
                if (!regionDefinition.TryGetCellIndex(point, out int cellIndex))
                    continue;

                int regionId = regionDefinition.RegionIds[cellIndex];
                if (regionId == 0)
                    continue;

                if (!groups.TryGetValue(regionId, out List<SpawnPoint> points))
                {
                    points = new List<SpawnPoint>();
                    groups.Add(regionId, points);
                }

                points.Add(spawnPoint);
                if (regionSpawnStates.TryGetValue(regionId, out bool enabled))
                    spawnPoint.SetRegionSpawnEnabled(enabled);
            }

            var result = new List<RegionGroup>(groups.Count);
            foreach (KeyValuePair<int, List<SpawnPoint>> group in groups)
                result.Add(new RegionGroup(group.Key, group.Value));

            regionGroups = result.AsReadOnly();
        }

        /// <summary>해당 Region에 등록된 모든 지점의 적 스폰 허용 여부를 변경한다.</summary>
        /// <returns>해당 Region 그룹이 있으면 true.</returns>
        public bool SetRegionSpawnEnabled(int regionId, bool enabled)
        {
            foreach (RegionGroup group in regionGroups)
            {
                if (group.RegionId != regionId)
                    continue;

                regionSpawnStates[regionId] = enabled;
                foreach (SpawnPoint point in group.SpawnPoints)
                {
                    if (point != null)
                        point.SetRegionSpawnEnabled(enabled);
                }

                return true;
            }

            return false;
        }

        /// <summary>
        /// Executor가 씬을 다시 탐색하면 중복되거나 비어 있는 ID를 보정한 뒤 조회 정보를 갱신합니다.
        /// 지점의 구성이나 순서가 바뀐 경우에만 지역 그룹과 생성 제한을 다시 적용합니다.
        /// </summary>
        /// <param name="points">비활성 지점을 포함한 현재 씬의 지점입니다. null이면 모든 등록을 해제합니다.</param>
        public void Initialize(IEnumerable<SpawnPoint> points)
        {
            var nextSpawnPoints = new List<SpawnPoint>();
            var ids = new HashSet<string>(StringComparer.Ordinal);
            var seen = new HashSet<SpawnPoint>();
            if (points != null)
            {
                foreach (SpawnPoint point in points)
                {
                    if (point == null || !seen.Add(point)) continue;
                    point.EnsureUniqueRegistrationId(ids);
                    nextSpawnPoints.Add(point);
                }
            }

            // 같은 객체도 편집기에서 ID만 바뀔 수 있습니다. 목록이 같아도 이전 키와 제거된 지점은 남기지 않습니다.
            spawnPointsById.Clear();
            foreach (SpawnPoint point in nextSpawnPoints)
                spawnPointsById.Add(point.SpawnPointId, point);

            if (HasSameSpawnPoints(nextSpawnPoints))
                return;

            foreach (SpawnPoint point in spawnPoints)
                if (point != null)
                {
                    point.SetRegionSpawnEnabled(true);
                    point.SetCaptureExclusion(string.Empty);
                }

            spawnPoints.Clear();
            spawnPoints.AddRange(nextSpawnPoints);
            if (IsRegionGroupsInitialized)
                RebuildRegionGroups();
            if (captureSnapshot != null)
                RefreshCaptureRestrictions();
        }

        /// <summary>Collector/Executor가 확정한 지역으로 일반 스폰 후보를 갱신합니다. 수동 설정은 보존합니다.</summary>
        public void ApplyRegionSnapshot(RegionGridSnapshot snapshot, double margin = 0)
        {
            if (snapshot == null) throw new ArgumentNullException(nameof(snapshot));
            if (double.IsNaN(margin) || double.IsInfinity(margin) || margin < 0)
                throw new ArgumentOutOfRangeException(nameof(margin));
            if (snapshot.Mode == RegionPolicyMode.Static) InitializeRegionGroups(snapshot);
            else if (IsRegionGroupsInitialized) ResetRegionGroups();
            captureSnapshot = snapshot;
            captureMargin = margin;
            RefreshCaptureRestrictions();
        }

        private void RefreshCaptureRestrictions()
        {
            var policy = new RegionSpawnPolicy(captureSnapshot, captureMargin);
            foreach (RegionGroup group in regionGroups)
                SetRegionSpawnEnabled(group.RegionId, !policy.IsRegionCaptured(group.RegionId));
            foreach (SpawnPoint point in spawnPoints)
                if (point != null)
                {
                    var position = point.Position;
                    point.SetCaptureExclusion(policy.GetExclusionReason(
                        new BattlefieldPoint(position.x, position.y), point.SpawnRadius));
                }
        }

        private bool HasSameSpawnPoints(IReadOnlyList<SpawnPoint> other)
        {
            if (spawnPoints.Count != other.Count)
                return false;

            for (int i = 0; i < spawnPoints.Count; i++)
                if (spawnPoints[i] != other[i])
                    return false;

            return true;
        }

        /// <summary>
        /// 등록된 지점은 유지하면서 현재 적을 생성할 수 있는 지점만 조회한다.
        /// 점령 및 재점령 이후에도 매번 최신 상태를 반영한다.
        /// </summary>
        /// <returns>활성화되어 있고 적 스폰이 허용된 지점 목록.</returns>
        public IReadOnlyList<SpawnPoint> GetAvailableSpawnPoints()
        {
            List<SpawnPoint> availablePoints = new();
            foreach (SpawnPoint point in spawnPoints)
            {
                if (point != null && point.CanSpawnEnemies &&
                    !string.IsNullOrWhiteSpace(point.SpawnPointId))
                    availablePoints.Add(point);
            }

            return availablePoints;
        }

        /// <summary>
        /// 등록된 고유 ID로 지점을 찾습니다. 등록 이후 파괴되었거나 ID가 변경된 지점은 이전 ID로 반환하지 않습니다.
        /// </summary>
        /// <param name="spawnPointId">대소문자를 구분하는 등록 ID입니다.</param>
        /// <param name="spawnPoint">등록된 지점입니다. 조회에 실패하면 null입니다.</param>
        /// <returns>현재 ID가 일치하는 지점이 있으면 true입니다. 생성 가능 여부는 호출자가 별도로 확인합니다.</returns>
        public bool TryGetSpawnPoint(string spawnPointId, out SpawnPoint spawnPoint)
        {
            if (spawnPointId != null && spawnPointsById.TryGetValue(spawnPointId, out spawnPoint) &&
                spawnPoint != null && spawnPoint.SpawnPointId == spawnPointId)
                return true;

            spawnPoint = null;
            return false;
        }
    }
}
