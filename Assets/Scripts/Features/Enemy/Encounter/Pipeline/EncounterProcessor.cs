// 수집된 자료를 일반 스폰 후보와 지점별 전투 상황으로 가공합니다.
// 점유 상태 또는 시야 때문에 배치할 수 없는 지점을 예산 배분 전에 제외하고 기준 시설을 첫 타깃 후보로 전달합니다.
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEngine;
using RuntimeTargetSelector = TeamHJD.Game.Enemies.Targeting.EnemyTargetSelector;

namespace TeamHJD.Game.Enemies.Encounter
{
    internal sealed class EncounterProcessor
    {
        /// <summary>편성 전에 스폰 가능한 지점마다 공격 기준을 찾고, 제외한 지점의 사유도 함께 기록합니다.</summary>
        /// <param name="collection">현재 요청의 전장, 타깃, 스폰 지점과 플레이어별 시야입니다.</param>
        /// <returns>Planner에서 지점별 예산 배분과 진단 기록에 사용할 후보와 제외 목록입니다.</returns>
        public EncounterSituation Process(EncounterCollection collection)
        {
            var situation = new EncounterSituation(collection);
            foreach (TargetableComponent target in collection.Targets)
                if (target.TargetType == TargetType.Player && target.CanBeTargeted && target.TargetTransform != null)
                {
                    Vector3 position = target.TargetTransform.position;
                    situation.PlayerPositions.Add(new BattlefieldPoint(position.x, position.y));
                }

            foreach (SpawnPoint point in collection.Points.GetRegisteredSpawnPoints())
            {
                if (point == null) continue;
                Vector3 position = point.Position;
                var xy = new BattlefieldPoint(position.x, position.y);
                if (!point.CanSpawnEnemies)
                {
                    situation.ExcludedPoints.Add(new SpawnDecisionSnapshot.Candidate(point.SpawnPointId, xy,
                        -1, -1, 0, 0, 0, false, point.SpawnExclusionReason));
                    continue;
                }
                // 여러 화면의 시야를 합쳐 스폰 반경 전체를 덮으면 해당 지점에 예산을 배분하지 않습니다.
                // 일부만 겹치면 후보를 유지하고 실행기가 화면 밖의 유효한 NavMesh 좌표를 찾습니다.
                if (collection.Visibility.IsSpawnAreaFullyVisible(position, point.SpawnRadius))
                {
                    situation.ExcludedPoints.Add(new SpawnDecisionSnapshot.Candidate(point.SpawnPointId, xy,
                        -1, -1, 0, 0, 0, false, "InsidePlayerView"));
                    continue;
                }
                if (string.IsNullOrWhiteSpace(point.SpawnPointId) || situation.TargetPositions.ContainsKey(point.SpawnPointId)) continue;
                if (!RuntimeTargetSelector.TryFindNearest(position, collection.Targets, TargetType.Turret, out ITargetable target)) continue;
                Vector3 targetPosition = target.TargetTransform.position;
                var targetXY = new BattlefieldPoint(targetPosition.x, targetPosition.y);
                if (!collection.Battlefield.Grid.TryGetCellAt(targetXY, out _)) continue;

                situation.Candidates.Add(new SpatialSpawnCandidate(point.SpawnPointId, xy));
                situation.TargetPositions.Add(point.SpawnPointId, targetXY);
                situation.Targets.Add(point.SpawnPointId, target);
                situation.TargetNames.Add(point.SpawnPointId, target.TargetTransform.name);
                DamageableTargetAdapter adapter = target.TargetTransform.GetComponent<DamageableTargetAdapter>();
                situation.TargetAttackTypes.Add(point.SpawnPointId, adapter != null ? adapter.AttackType : TargetAttackType.Unknown);
            }
            return situation;
        }
    }
}
