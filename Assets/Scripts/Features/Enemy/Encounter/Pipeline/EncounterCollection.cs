// Collector가 요청당 한 번 읽은 실제 전장·지역·Scene 대상을 보관합니다.
// 후보를 거르는 Processor와 최종 좌표를 정하는 Executor가 같은 시야 경계를 사용합니다.
using TeamHJD.Game.Contracts;
using System;
using System.Collections.Generic;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Enemies.Encounter
{
    internal sealed class EncounterCollection
    {
        public BattlefieldSpatialSnapshot Battlefield { get; }
        public RegionGridSnapshot Region { get; }
        public SpawnPointRegistry Points { get; }
        public TargetableComponent[] Targets { get; }
        public int EnemyCount { get; }
        public IReadOnlyList<SpawnArea> InternalAreas { get; }

        /// <summary>수집 시점의 플레이어별 제한 영역입니다. 시야를 제공하지 않는 요청에는 기본값을 사용합니다.</summary>
        public SpawnVisibilityPolicy Visibility { get; }

        public EncounterCollection(BattlefieldSpatialSnapshot battlefield, RegionGridSnapshot region,
            SpawnPointRegistry points, TargetableComponent[] targets, int enemyCount, IReadOnlyList<SpawnArea> internalAreas = null)
            : this(battlefield, region, points, targets, enemyCount, internalAreas, default) { }

        internal EncounterCollection(BattlefieldSpatialSnapshot battlefield, RegionGridSnapshot region,
            SpawnPointRegistry points, TargetableComponent[] targets, int enemyCount, IReadOnlyList<SpawnArea> internalAreas,
            SpawnVisibilityPolicy visibility)
        {
            Battlefield = battlefield;
            Region = region;
            Points = points;
            Targets = targets;
            EnemyCount = enemyCount;
            InternalAreas = internalAreas ?? Array.Empty<SpawnArea>();
            Visibility = visibility;
        }
    }
}
