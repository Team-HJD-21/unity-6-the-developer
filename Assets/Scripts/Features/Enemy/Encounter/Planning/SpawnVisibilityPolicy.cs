// [일반 자동 스폰 시야 제한]
// 1. EncounterCollector가 요청 시점의 플레이어별 시야를 한 번 복사해 후보 선정과 실제 배치에 함께 전달합니다.
// 2. EncounterProcessor는 여러 화면이 함께 스폰 원 전체를 덮는 지점도 예산 배분 전에 제외합니다.
// 3. EnemySpawnPlacementPolicy는 NavMesh 보정이 끝난 좌표가 한 명의 화면에라도 걸리면 다시 추첨합니다.
// 시야가 제공되지 않으면 두 검사 모두 생성을 허용합니다.
using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 한 요청에서 공통으로 사용하는 월드 XY 시야 판정입니다. 카메라와 네트워크 상태는 직접 조회하지 않습니다.
/// 기본값은 시야 제한이 없는 고정 편성, 이벤트, 예고형 출현에도 사용할 수 있습니다.
/// </summary>
public readonly struct SpawnVisibilityPolicy
{
    // 가로 구간별로 끊김 없이 덮인 높이를 계산할 수 있도록 요청당 한 번 아래쪽 경계순으로 정렬합니다.
    private readonly List<(Vector2 Min, Vector2 Max)> _blockedBounds;

    /// <summary>플레이어별 화면의 네 변에 같은 여유 거리를 더해 이번 요청의 생성 금지 영역을 확정합니다.</summary>
    /// <param name="viewBounds">현재 매치의 필드 화면을 나타내는 월드 XY 사각형입니다. 유효한 화면이 없으면 제한하지 않습니다.</param>
    /// <param name="visibilityMargin">화면 바깥으로 추가 확보할 월드 거리입니다.</param>
    /// <exception cref="ArgumentOutOfRangeException">여유 거리가 음수이거나 유한한 값이 아닙니다.</exception>
    public SpawnVisibilityPolicy(IReadOnlyList<Rect> viewBounds, float visibilityMargin)
    {
        if (!float.IsFinite(visibilityMargin) || visibilityMargin < 0f)
            throw new ArgumentOutOfRangeException(nameof(visibilityMargin));

        _blockedBounds = null;
        if (viewBounds == null || viewBounds.Count == 0) return;

        // 원본 목록이 다음 프레임에 갱신돼도 이번 편성과 배치가 같은 화면 경계를 사용하도록 복사합니다.
        _blockedBounds = new List<(Vector2 Min, Vector2 Max)>(viewBounds.Count);
        for (int index = 0; index < viewBounds.Count; index++)
        {
            Rect view = viewBounds[index];
            // 초기화 전의 빈 화면이 여유 거리만큼 원점을 가리지 않도록 잘못된 항목만 건너뜁니다.
            if (view.width <= 0f || view.height <= 0f ||
                !float.IsFinite(view.xMin) || !float.IsFinite(view.xMax) ||
                !float.IsFinite(view.yMin) || !float.IsFinite(view.yMax)) continue;

            // 폭과 높이로 변환했다가 다시 더하면 소수점 오차로 오른쪽과 위쪽 경계가 안쪽으로 밀릴 수 있습니다.
            var min = new Vector2(view.xMin - visibilityMargin, view.yMin - visibilityMargin);
            var max = new Vector2(view.xMax + visibilityMargin, view.yMax + visibilityMargin);
            _blockedBounds.Add((min, max));
        }
        _blockedBounds.Sort((left, right) => left.Min.y.CompareTo(right.Min.y));
    }

    /// <summary>생성 직전에는 화면의 오른쪽과 위쪽 경계도 포함해 네 변을 동일하게 차단합니다.</summary>
    /// <param name="position">NavMesh에 보정된 적의 월드 XY 위치입니다.</param>
    /// <returns>한 명이라도 여유 거리를 포함한 화면 안에 이 위치가 있으면 true입니다.</returns>
    public bool IsPositionVisible(Vector2 position)
    {
        if (_blockedBounds == null) return false;
        foreach (var bounds in _blockedBounds)
        {
            if (bounds.Min.y > position.y) break;
            if (position.y <= bounds.Max.y && position.x >= bounds.Min.x && position.x <= bounds.Max.x)
                return true;
        }
        return false;
    }

    /// <summary>
    /// 편성 전에 모든 플레이어의 시야를 합쳐 스폰 원 전체를 덮는지 검사합니다.
    /// 화면 경계 사이에 생성 가능한 틈이 남아 있으면 후보를 유지하고 최종 위치 검사를 실행기에 맡깁니다.
    /// </summary>
    /// <param name="center">스폰 지점의 월드 XY 중심입니다.</param>
    /// <param name="spawnRadius">중심에서 생성 가능한 최대 월드 거리입니다. 0이면 한 점만 검사합니다.</param>
    /// <returns>화면 하나 또는 여러 화면이 원 전체를 덮으면 true입니다. 시야 정보가 없으면 false입니다.</returns>
    public bool IsSpawnAreaFullyVisible(Vector2 center, float spawnRadius)
    {
        if (!float.IsFinite(spawnRadius) || spawnRadius < 0f || !IsPositionVisible(center)) return false;
        if (spawnRadius == 0f) return true;

        // 각 화면의 왼쪽과 오른쪽 경계에서만 해당 구간을 덮는 화면 구성이 달라집니다.
        // 원의 왼쪽 끝부터 다음 경계까지 검사하면 지점마다 별도의 정렬 목록을 만들 필요가 없습니다.
        double radius = spawnRadius;
        double left = center.x - radius;
        double rightEdge = center.x + radius;
        while (left < rightEdge)
        {
            double right = rightEdge;
            foreach (var bounds in _blockedBounds)
            {
                if (bounds.Min.x > left && bounds.Min.x < right) right = bounds.Min.x;
                if (bounds.Max.x > left && bounds.Max.x < right) right = bounds.Max.x;
            }

            // 구간에서 중심에 가장 가까운 x의 세로 단면이 가장 깁니다.
            // 그 단면만 덮으면 원 밖에 있는 사각형 모서리가 비어 있어도 이 구간 전체가 가려집니다.
            double distanceX = Math.Max(0d, Math.Max(left - center.x, center.x - right));
            double halfHeight = Math.Sqrt(Math.Max(0d, radius * radius - distanceX * distanceX));
            if (!CoversVerticalSpan(left, right, center.y - halfHeight, center.y + halfHeight)) return false;
            left = right;
        }
        return true;
    }

    /// <summary>가로 구간 전체를 덮는 화면들의 세로 범위를 아래에서 위로 이어 붙여 빈틈을 찾습니다.</summary>
    /// <param name="left">검사 구간의 왼쪽 월드 X 좌표입니다.</param>
    /// <param name="right">검사 구간의 오른쪽 월드 X 좌표입니다.</param>
    /// <param name="bottom">원 단면의 가장 낮은 월드 Y 좌표입니다.</param>
    /// <param name="top">원 단면의 가장 높은 월드 Y 좌표입니다.</param>
    /// <returns>아래부터 위까지 서로 닿거나 겹치는 화면이 이어지면 true입니다.</returns>
    private bool CoversVerticalSpan(double left, double right, double bottom, double top)
    {
        double coveredTop = bottom;
        foreach (var bounds in _blockedBounds)
        {
            if (bounds.Min.x > left || bounds.Max.x < right) continue;
            // 아래쪽 경계순이므로 여기서 생긴 틈은 뒤에 오는 화면으로도 덮을 수 없습니다.
            if (bounds.Min.y > coveredTop) return false;
            coveredTop = Math.Max(coveredTop, bounds.Max.y);
            if (coveredTop >= top) return true;
        }
        return false;
    }
}
