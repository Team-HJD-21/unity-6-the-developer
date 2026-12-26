// EncounterPipeline이 요청을 검증한 뒤 Scene 대상·현재 지역·실제 Enemy 수를 한 번 수집합니다.
// 일반 자동 편성에는 매치별 시야 정보도 함께 담아 EncounterCollection으로 반환합니다.
// 외부 조회는 이 Step에 모으며 다음 Step을 직접 호출하지 않습니다.
using System;
using System.Collections.Generic;
using System.Linq;
using TeamHJD.Game.Domain;
using UnityEngine;

namespace TeamHJD.Game.Enemies.Encounter
{
    internal sealed class EncounterCollector
    {
        private readonly EnemySpawnExecutor _executor;

        // 매치에 연결된 조회 함수입니다. Core 연동 전에는 비워 두며 로컬 카메라로 다른 참가자의 시야를 추정하지 않습니다.
        private readonly Func<MatchId, IReadOnlyList<Rect>> _getPlayerViewBounds;

        public EncounterCollector(EnemySpawnExecutor executor, Func<MatchId, IReadOnlyList<Rect>> getPlayerViewBounds = null)
        {
            _executor = executor;
            _getPlayerViewBounds = getPlayerViewBounds;
        }

        /// <summary>스폰 후보를 가공하기 전에 이번 요청에서 사용할 전장 상태와 시야 영역을 확정합니다.</summary>
        /// <param name="battlefield">요청이 속한 매치의 전장 정보입니다.</param>
        /// <param name="region">스폰 지점의 점유 상태를 판정할 지역 정보입니다.</param>
        /// <param name="margin">점유 영역 주변에 추가로 확보할 월드 거리입니다.</param>
        /// <param name="collectInternalAreas">예고형 내부 출현 후보도 조사할지 결정합니다.</param>
        /// <param name="playerDistance">내부 출현 영역과 플레이어 사이에 유지할 최소 월드 거리입니다.</param>
        /// <param name="visibilityMargin">화면 밖에 확보할 월드 거리입니다. null이면 시야를 조회하지 않습니다.</param>
        /// <returns>후보 선정과 실제 배치에서 공유할 요청 단위 자료입니다.</returns>
        /// <exception cref="ArgumentException">지역 정보가 없거나 전장과 다른 매치에 속합니다.</exception>
        public EncounterCollection Collect(BattlefieldSpatialSnapshot battlefield, RegionGridSnapshot region, double margin,
            bool collectInternalAreas = false, double playerDistance = 8, float? visibilityMargin = null)
        {
            if (region == null || region.MatchId != battlefield.MatchId)
                throw new ArgumentException("Collect the current Match's region snapshot.", nameof(region));
            var points = _executor.SpawnPointList;
            points.ApplyRegionSnapshot(region, margin);
            // 다른 additive 전장/테스트 Scene의 Player·CU를 편성 판단에 섞지 않습니다.
            var scene = _executor.gameObject.scene;
            TargetableComponent[] targets = UnityEngine.Object.FindObjectsByType<TargetableComponent>(FindObjectsSortMode.None)
                .Where(target => target != null && target.gameObject.scene == scene).ToArray();
            var visibility = visibilityMargin.HasValue && _getPlayerViewBounds != null
                ? new SpawnVisibilityPolicy(_getPlayerViewBounds(battlefield.MatchId), visibilityMargin.Value)
                : default;
            return new EncounterCollection(battlefield, region, points, targets,
                _executor.CountForMatch(battlefield.MatchId), collectInternalAreas
                    ? EncounterInternalAreaCollector.Collect(battlefield, region, targets, playerDistance) : null, visibility);
        }
    }
}
