// Collector가 요청당 한 번 읽은 실제 전장·지역·Scene 대상을 보관합니다.
// 후보를 거르는 Processor와 최종 좌표를 정하는 Executor가 같은 시야 경계를 사용합니다.
using TeamHJD.Game.Contracts;
using System;
using System.Collections.Generic;
using TeamHJD.Game.Domain;
using UnityEngine;

namespace TeamHJD.Game.Enemies.Encounter
{
    /// <summary>자동 요청에서 한 번 읽은 터렛의 사거리와 이론 화력입니다. 목표마다 컴포넌트를 다시 조회하지 않습니다.</summary>
    internal readonly struct TurretCoverage
    {
        public readonly Vector2 Origin;
        public readonly float MinimumRange;
        public readonly float MaximumRange;
        public readonly float Dps;
        public readonly TargetAttackType AttackType;

        /// <summary>수집 시점의 가동 터렛 한 대를 기록합니다.</summary>
        /// <param name="origin">거리를 측정할 월드 XY 위치입니다.</param>
        /// <param name="minimumRange">공격할 수 있는 최소 월드 거리입니다.</param>
        /// <param name="maximumRange">강화 효과를 반영한 최대 월드 거리입니다.</param>
        /// <param name="dps">터렛의 이론상 초당 피해량입니다.</param>
        /// <param name="attackType">단일 및 광역 화력 비교에 사용할 공격 유형입니다.</param>
        public TurretCoverage(Vector2 origin, float minimumRange, float maximumRange, float dps, TargetAttackType attackType)
        {
            Origin = origin;
            MinimumRange = minimumRange;
            MaximumRange = maximumRange;
            Dps = dps;
            AttackType = attackType;
        }
    }

    /// <summary>현재 스폰 요청의 공간 정보와 대상, 가동 터렛 정보를 Processor에 전달합니다.</summary>
    internal sealed class EncounterCollection
    {
        public BattlefieldSpatialSnapshot Battlefield { get; }
        public RegionGridSnapshot Region { get; }
        public SpawnPointRegistry Points { get; }
        public TargetableComponent[] Targets { get; }
        public int EnemyCount { get; }
        public IReadOnlyList<TurretCoverage> Turrets { get; }
        public IReadOnlyList<SpawnArea> InternalAreas { get; }

        /// <summary>수집 시점의 플레이어별 제한 영역입니다. 시야를 제공하지 않는 요청에는 기본값을 사용합니다.</summary>
        public SpawnVisibilityPolicy Visibility { get; }

        public EncounterCollection(BattlefieldSpatialSnapshot battlefield, RegionGridSnapshot region,
            SpawnPointRegistry points, TargetableComponent[] targets, int enemyCount, IReadOnlyList<SpawnArea> internalAreas = null)
            : this(battlefield, region, points, targets, enemyCount, internalAreas, default) { }

        internal EncounterCollection(BattlefieldSpatialSnapshot battlefield, RegionGridSnapshot region,
            SpawnPointRegistry points, TargetableComponent[] targets, int enemyCount, IReadOnlyList<SpawnArea> internalAreas,
            SpawnVisibilityPolicy visibility, IReadOnlyList<TurretCoverage> turrets = null)
        {
            Battlefield = battlefield;
            Region = region;
            Points = points;
            Targets = targets;
            EnemyCount = enemyCount;
            InternalAreas = internalAreas ?? Array.Empty<SpawnArea>();
            Visibility = visibility;
            Turrets = turrets ?? Array.Empty<TurretCoverage>();
        }
    }
}
