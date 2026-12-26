// 이벤트 정책에서 요청한 플레이어와 전장 정보를 같은 검사 안에서 공유합니다.
// 출현 위치가 필요할 때 지정 스폰 지점을 먼저 확인하고 후보가 없으면 미점유 셀의 NavMesh를 탐색합니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.AI;

namespace TeamHJD.Game.Enemies.Encounter
{
    internal sealed partial class EncounterCollector : IEncounterEventSource
    {
        /// <summary>현재 매치에 속한 플레이어와 적만 조회할 때 비교하는 ID입니다.</summary>
        private readonly MatchId _matchId;
        /// <summary>위치를 찾기 전에 요청한 분대 편성이 등록돼 있는지 확인할 카탈로그입니다.</summary>
        private readonly EnemySquadPresetCatalog _squads;
        /// <summary>이번 검사에 전장 정보가 없을 때 최신 스냅샷을 가져오는 함수입니다.</summary>
        private readonly Func<BattlefieldSpatialSnapshot> _snapshot;

        public EncounterCollector(EnemySpawnExecutor executor, MatchId matchId, EnemySquadPresetCatalog squads,
            Func<BattlefieldSpatialSnapshot> snapshot)
        {
            _executor = executor;
            _matchId = matchId;
            _squads = squads;
            _snapshot = snapshot;
        }

        /// <summary>현재 매치에서 지정한 종류의 적이 실제로 생성돼 살아 있는지 확인합니다.</summary>
        /// <param name="enemyId">생존 여부를 확인할 적의 Definition ID입니다.</param>
        /// <returns>생성기가 추적하는 생존 개체가 하나 이상이면 <see langword="true"/>입니다.</returns>
        public bool HasLivingEnemy(string enemyId) => _executor.HasLivingEnemy(_matchId, enemyId);

        /// <summary>이번 검사에서 필요한 항목만 채우고 Wave에서 전달받은 전장 스냅샷은 그대로 사용합니다.</summary>
        /// <param name="context">정책들이 공유할 관측 자료입니다.</param>
        /// <param name="requirements">검사 대상 정책들이 요청한 수집 항목입니다.</param>
        /// <param name="margin">점유 지역 경계에서 추가로 확보할 월드 거리입니다.</param>
        internal void CollectEvents(EncounterEventContext context, EncounterEventData requirements, double margin)
        {
            context.CapturedSpawnMargin = margin;
            if ((requirements & EncounterEventData.Players) != 0)
                context.Players ??= CapturePlayerLocations(context.Region);
            if ((requirements & EncounterEventData.Battlefield) != 0)
                context.Battlefield ??= ReadBattlefield();
        }

        /// <summary>현재 매치의 전장 스냅샷을 읽습니다. 매치가 바뀌었거나 조회할 수 없으면 <see langword="null"/>을 반환합니다.</summary>
        private BattlefieldSpatialSnapshot ReadBattlefield()
        {
            var snapshot = _snapshot?.Invoke();
            return snapshot != null && snapshot.MatchId == _matchId ? snapshot : null;
        }

        /// <summary>현재 씬과 매치에서 위치를 보고할 수 있는 살아 있는 필드 플레이어의 위치와 점유 상태를 수집합니다.</summary>
        /// <param name="regionSnapshot">월드 좌표를 셀로 바꾸고 점유 여부를 읽는 현재 매치의 격자입니다.</param>
        /// <returns>플레이어 ID별 캐릭터와 위치, 미점유 셀 여부입니다. 격자가 없으면 빈 목록을 반환합니다.</returns>
        private Dictionary<PlayerId, EventPlayer> CapturePlayerLocations(RegionGridSnapshot regionSnapshot)
        {
            var players = new Dictionary<PlayerId, EventPlayer>();
            if (regionSnapshot == null) return players;
            foreach (var presence in UnityEngine.Object.FindObjectsByType<PlayerMatchPresence>(FindObjectsSortMode.None))
            {
                if (!presence.isActiveAndEnabled || presence.gameObject.scene != _executor.gameObject.scene ||
                    presence.MatchId != _matchId || !presence.CanReport || presence.Location != MatchPlayerLocation.Field ||
                    !presence.TryGetComponent<TargetableComponent>(out var playerTarget) ||
                    playerTarget.TargetType != TargetType.Player || !playerTarget.CanBeTargeted ||
                    !presence.TryGetComponent<IPlayerInteractionActor>(out var actor) ||
                    !actor.TryCaptureInteraction(out var player) || !player.IsAlive)
                    continue;

                // 점유 지역에 있는 플레이어도 거리 검사에 필요하므로 대상 선정에 쓸 미점유 여부만 따로 표시합니다.
                bool isInUncapturedCell = regionSnapshot.Definition.TryGetCellIndex(player.Position, out int cellIndex) &&
                    regionSnapshot.Definition.CapturableCells[cellIndex] && !regionSnapshot.CapturedCells[cellIndex];
                players[presence.PlayerId] = new EventPlayer(presence, player.Position, isInUncapturedCell);
            }
            return players;
        }

        /// <summary>거리와 점유, 이동 가능 조건을 만족하는 가장 가까운 지정 지점을 고르고 없으면 월드 영역을 찾습니다.</summary>
        /// <param name="context">이번 검사에서 확인한 점유 격자와 전장, 플레이어 위치입니다.</param>
        /// <param name="enemyId">NavMesh 탐색에 사용할 적의 Definition ID입니다.</param>
        /// <param name="presetId">출현할 분대 프리셋의 카탈로그 ID입니다.</param>
        /// <param name="playerPosition">출현 위치를 찾을 기준 플레이어의 전장 XY 좌표입니다.</param>
        /// <param name="minDistance">각 플레이어부터 스폰 영역의 가장자리까지 확보할 최소 월드 거리입니다.</param>
        /// <param name="maxDistance">기준 플레이어부터 스폰 영역의 중심까지 허용할 최대 월드 거리입니다.</param>
        /// <param name="excludedOrigin">재시도에서 제외할 이전 지점 또는 월드 영역입니다. 첫 탐색에서는 비어 있습니다.</param>
        /// <returns>조건을 만족하는 지정 지점이나 월드 영역입니다. 후보가 없으면 <see langword="null"/>입니다.</returns>
        public EncounterSpawnOrigin FindOrigin(EncounterEventContext context, string enemyId, string presetId,
            BattlefieldPoint playerPosition, double minDistance, double maxDistance, EncounterSpawnOrigin excludedOrigin)
        {
            var regionSnapshot = context.Region;
            var battlefield = context.Battlefield ??= ReadBattlefield();
            if (regionSnapshot == null || battlefield == null || _squads == null || _executor.Catalog == null ||
                !_squads.TryGetPreset(presetId, out var preset) || preset.TotalWeight <= 0 ||
                !_executor.Catalog.TryGetDefinition(enemyId, out var definition) || definition.Prefab == null)
                return null;

            // 전장만 요청한 정책도 거리 판정 전에는 이번 검사 시점의 플레이어 위치를 확보합니다.
            context.Players ??= CapturePlayerLocations(regionSnapshot);
            var movement = definition.Prefab.GetComponent<EnemyMovement>();
            var filter = movement != null ? movement.GetNavigationFilter(_executor.gameObject.scene)
                : new NavMeshQueryFilter { agentTypeID = 0, areaMask = NavMesh.AllAreas };
            var spawnPointRegistry = _executor.SpawnPointList;
            // 유예 중 새로 점유된 지점은 후보에서 빠지도록 현재 점유 상태를 반영합니다.
            spawnPointRegistry.ApplyRegionSnapshot(regionSnapshot, context.CapturedSpawnMargin);
            SpawnPoint nearestSpawnPoint = null;
            double nearestDistanceSquared = double.PositiveInfinity;
            double maximumDistanceSquared = maxDistance * maxDistance;

            foreach (var spawnPoint in spawnPointRegistry.GetAvailableSpawnPoints())
            {
                string pointId = spawnPoint.SpawnPointId;
                var spawnCenter = new BattlefieldPoint(spawnPoint.Position.x, spawnPoint.Position.y);
                // 플레이어나 터렛이 있는 셀은 제외합니다. 대체 지점을 찾을 때는 직전 요청의 지점 ID도 제외합니다.
                if (string.IsNullOrWhiteSpace(pointId) || pointId.Length > 128 || excludedOrigin?.PointId.Value == pointId ||
                    !battlefield.Grid.TryGetCellAt(spawnCenter, out var cell) || cell.PlayerCount > 0 || cell.TurretCount > 0)
                    continue;
                double distanceSquared = spawnCenter.DistanceSquaredTo(playerPosition);
                if (distanceSquared > maximumDistanceSquared || distanceSquared > nearestDistanceSquared ||
                    (nearestSpawnPoint != null && distanceSquared == nearestDistanceSquared &&
                        string.CompareOrdinal(pointId, nearestSpawnPoint.SpawnPointId) >= 0))
                    continue;

                if (!HasClearance(context.Players, spawnCenter, spawnPoint.SpawnRadius, minDistance) ||
                    !EnemySpawnPlacementPolicy.HasPointPlacement(spawnPoint, battlefield, filter))
                    continue;
                nearestSpawnPoint = spawnPoint;
                nearestDistanceSquared = distanceSquared;
            }

            return nearestSpawnPoint != null
                ? EncounterSpawnOrigin.AtPoint(new DefinitionId(nearestSpawnPoint.SpawnPointId))
                : FindWorldOrigin(context, playerPosition, maximumDistanceSquared, minDistance, filter,
                    excludedOrigin?.Area);
        }

        /// <summary>가까운 미점유 셀의 NavMesh에서 이미 시도한 위치를 제외하고 스폰 영역을 찾습니다.</summary>
        /// <param name="context">이번 검사에서 확보한 점유 격자·전장·플레이어 위치입니다.</param>
        /// <param name="playerPosition">스폰 영역을 찾는 기준인 기습 대상의 전장 좌표입니다.</param>
        /// <param name="maxDistanceSquared">스폰 영역 중심까지 허용하는 최대 거리의 제곱입니다.</param>
        /// <param name="minDistance">각 플레이어로부터 확보할 최소 거리입니다.</param>
        /// <param name="filter">출현할 적의 NavMesh 에이전트 및 영역 설정입니다.</param>
        /// <param name="excludedArea">이미 시도한 월드 스폰 영역입니다. 첫 탐색에서는 비어 있습니다.</param>
        /// <returns>유효한 월드 스폰 영역이 있으면 이를 나타내는 origin, 없으면 <see langword="null"/>입니다.</returns>
        private static EncounterSpawnOrigin FindWorldOrigin(EncounterEventContext context,
            BattlefieldPoint playerPosition, double maxDistanceSquared, double minDistance, NavMeshQueryFilter filter, SpawnArea excludedArea)
        {
            var regionSnapshot = context.Region;
            var battlefield = context.Battlefield;
            var geometry = regionSnapshot.Definition.Geometry;
            var regionPolicy = new RegionSpawnPolicy(regionSnapshot, context.CapturedSpawnMargin);
            const double halfAreaSize = 0.4;
            const double areaRadius = 0.57; // 정사각형 반대각선과 기존 배치 허용 오차를 포함합니다.
            double nearestDistanceSquared = maxDistanceSquared;
            SpawnArea nearestArea = null;
            int excludedCellIndex = -1;
            // 월드 영역은 고정 ID가 없으므로 재시도 시 직전 영역의 중심이 속했던 점유 격자 셀 전체를 제외합니다.
            if (excludedArea != null && regionSnapshot.Definition.TryGetCellIndex(excludedArea.Center, out int previousCellIndex))
                excludedCellIndex = previousCellIndex;
            for (int cellIndex = 0; cellIndex < geometry.TotalCellCount; cellIndex++)
            {
                if (cellIndex == excludedCellIndex || !regionSnapshot.Definition.CapturableCells[cellIndex] || regionSnapshot.CapturedCells[cellIndex])
                    continue;

                int cellX = cellIndex % geometry.CellsX;
                int cellY = cellIndex / geometry.CellsX;
                double left = geometry.MinimumX + cellX * geometry.CellWidth;
                double bottom = geometry.MinimumY + cellY * geometry.CellHeight;
                var cellCenter = new Vector3((float)(left + geometry.CellWidth / 2), (float)(bottom + geometry.CellHeight / 2), 0);
                const float navMeshSearchRadius = 3;
                var center = new BattlefieldPoint(cellCenter.x, cellCenter.y);
                double searchRange = Math.Sqrt(nearestDistanceSquared) + navMeshSearchRadius;
                if (center.DistanceSquaredTo(playerPosition) > searchRange * searchRange ||
                    !NavMesh.SamplePosition(cellCenter, out var hit, navMeshSearchRadius, filter))
                    continue;

                var spawnCenter = new BattlefieldPoint(hit.position.x, hit.position.y);
                double distanceSquared = spawnCenter.DistanceSquaredTo(playerPosition);
                // 점령 격자와 전장 격자의 크기가 다를 수 있어 같은 월드 좌표로 점유를 조회합니다.
                if (distanceSquared > nearestDistanceSquared ||
                    spawnCenter.X - areaRadius <= left || spawnCenter.X + areaRadius >= left + geometry.CellWidth ||
                    spawnCenter.Y - areaRadius <= bottom || spawnCenter.Y + areaRadius >= bottom + geometry.CellHeight ||
                    !battlefield.Grid.TryGetCellAt(spawnCenter, out var battlefieldCell) ||
                    battlefieldCell.PlayerCount > 0 || battlefieldCell.TurretCount > 0 ||
                    !HasClearance(context.Players, spawnCenter, areaRadius, minDistance) ||
                    regionPolicy.GetExclusionReason(spawnCenter, areaRadius).Length != 0)
                    continue;

                nearestDistanceSquared = distanceSquared;
                nearestArea = new SpawnArea(spawnCenter, halfAreaSize * 2, halfAreaSize * 2, geometry.OriginZ);
            }

            return nearestArea != null ? EncounterSpawnOrigin.AtWorld(nearestArea) : null;
        }

        /// <summary>스폰 영역의 가장자리부터 모든 관측 플레이어까지 최소 거리가 확보되는지 검사합니다.</summary>
        /// <param name="players">현재 검사에서 관측한 플레이어입니다.</param>
        /// <param name="center">스폰 영역의 중심 좌표입니다.</param>
        /// <param name="radius">중심에서 가장 먼 생성 가능 지점까지의 거리입니다.</param>
        /// <param name="minDistance">스폰 영역 가장자리부터의 최소 거리입니다.</param>
        /// <returns>스폰 영역이 모든 관측 플레이어로부터 안전 거리를 확보하면 <see langword="true"/>입니다.</returns>
        private static bool HasClearance(IReadOnlyDictionary<PlayerId, EventPlayer> players,
            BattlefieldPoint center, double radius, double minDistance)
        {
            double minimumDistance = minDistance + radius;
            foreach (var playerLocation in players.Values)
                if (center.DistanceSquaredTo(playerLocation.Position) < minimumDistance * minimumDistance)
                    return false;
            return true;
        }
    }
}
