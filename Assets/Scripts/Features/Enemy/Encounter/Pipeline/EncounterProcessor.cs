// EncounterPipeline이 수집한 지점에서 점유 상태와 요청별 시야 제한을 확인합니다.
// Planner에 자동 위치 이벤트 후보와 일반 편성의 예산 배분에 필요한 기준 시설 정보를 함께 전달합니다.
// 목표 시설의 체력과 사거리 내 지원 화력은 같은 요청에서 시설마다 한 번만 계산합니다.
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.Domain;
using UnityEngine;
using RuntimeTargetSelector = TeamHJD.Game.Enemies.Targeting.EnemyTargetSelector;

namespace TeamHJD.Game.Enemies.Encounter
{
    internal sealed class EncounterProcessor
    {
        /// <summary>편성 전에 스폰 가능한 지점마다 공격 기준을 찾고, 제외한 지점의 사유도 함께 기록합니다.</summary>
        /// <param name="collection">현재 요청의 전장, 타깃, 스폰 지점과 플레이어별 시야입니다.</param>
        /// <returns>자동 위치 이벤트와 일반 편성에 사용할 후보, 지점별 타깃과 제외 사유입니다.</returns>
        public EncounterSituation Process(EncounterCollection collection)
        {
            var situation = new EncounterSituation(collection);
            foreach (TargetableComponent target in collection.Targets)
                if (target.TargetType == TargetType.Player && target.CanBeTargeted && target.TargetTransform != null)
                {
                    Vector3 position = target.TargetTransform.position;
                    situation.PlayerPositions.Add(new BattlefieldPoint(position.x, position.y));
                }

            var defenses = new Dictionary<ITargetable, SpawnTargetDefense>();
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

                // 이벤트는 분대와 수량이 정해져 있어 타깃 셀 예산이 필요 없습니다. 시설이 있으면 첫 공격 대상으로는 계속 사용합니다.
                var candidate = new SpatialSpawnCandidate(point.SpawnPointId, xy);
                situation.EventCandidates.Add(candidate);
                if (!RuntimeTargetSelector.TryFindNearest(position, collection.Targets, TargetType.Turret, out ITargetable target)) continue;
                Vector3 targetPosition = target.TargetTransform.position;
                var targetXY = new BattlefieldPoint(targetPosition.x, targetPosition.y);
                if (!collection.Battlefield.Grid.TryGetCellAt(targetXY, out _)) continue;

                if (!defenses.TryGetValue(target, out var defense))
                {
                    defense = MeasureDefense(targetPosition, target.HealthRatio, collection.Turrets);
                    defenses.Add(target, defense);
                }
                situation.TargetDefenses.Add(point.SpawnPointId, defense);
                situation.Candidates.Add(candidate);
                situation.TargetPositions.Add(point.SpawnPointId, targetXY);
                situation.Targets.Add(point.SpawnPointId, target);
                situation.TargetNames.Add(point.SpawnPointId, target.TargetTransform.name);
                DamageableTargetAdapter adapter = target.TargetTransform.GetComponent<DamageableTargetAdapter>();
                situation.TargetAttackTypes.Add(point.SpawnPointId, adapter != null ? adapter.AttackType : TargetAttackType.Unknown);
            }
            return situation;
        }

        /// <summary>현재 목표의 월드 위치를 사거리 안에 두는 모든 가동 터렛의 이론 화력을 합산합니다.</summary>
        /// <param name="position">시설의 월드 XY 위치입니다. 터렛의 최소 및 최대 사거리 경계를 포함합니다.</param>
        /// <param name="healthRatio">현재 목표의 남은 체력 비율입니다.</param>
        /// <param name="turrets">이번 요청에서 수집한 같은 전장의 가동 터렛입니다.</param>
        /// <returns>목표의 체력과 지원 화력입니다. 총 화력이 0이면 None, 단일과 광역이 동률이거나 모두 미분류이면 Unknown입니다.</returns>
        internal static SpawnTargetDefense MeasureDefense(Vector2 position, float healthRatio, IReadOnlyList<TurretCoverage> turrets)
        {
            double total = 0, single = 0, area = 0;
            foreach (var turret in turrets)
            {
                if (turret.Dps <= 0 || !FieldTurretTargetingUtility.IsInAttackRange(
                        turret.Origin, position, turret.MinimumRange, turret.MaximumRange))
                    continue;

                total += turret.Dps;
                if (turret.AttackType == TargetAttackType.SingleTarget) single += turret.Dps;
                else if (turret.AttackType == TargetAttackType.Area) area += turret.Dps;
            }

            var dominant = total == 0 ? TargetAttackType.None
                : single == area ? TargetAttackType.Unknown
                : single > area ? TargetAttackType.SingleTarget : TargetAttackType.Area;
            return new SpawnTargetDefense(healthRatio, total, dominant);
        }
    }
}
