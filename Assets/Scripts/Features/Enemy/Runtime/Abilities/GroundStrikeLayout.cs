using UnityEngine;

/// <summary>
/// 서버가 확정한 배치와 순번을 월드 좌표로 변환합니다. 예고, 피해 판정과 파열 연출은
/// 같은 값을 사용하므로 원격 화면에서도 플레이어 속도를 다시 읽을 필요가 없습니다.
/// </summary>
internal static class GroundStrikeLayout
{
    // [배치 식별자]
    // 1~65535는 방사형 시드입니다. 이후 360개씩 부채꼴, 벽, 트렌트 가시의 진행 각도를 저장합니다.
    private const int DegreesPerTurn = 360;
    private const int DistanceUnitsPerWorldUnit = 100;
    internal const int FirstDirectionalSeed = 65536;
    private const int SpikeWallStart = FirstDirectionalSeed + 360;
    private const int TreantSpikeStart = SpikeWallStart + 360;
    private const float OuterStrikePadding = 0.65f;
    private const float GroundStrikeEdgeGap = 0.25f;

    // 방향별 가시 배치
    /// <summary>진행 방향을 가로막는 가시 배치에 각도를 기록한다.</summary>
    internal static int SpikeWallLayout(Vector2 velocity) => SpikeFanLayout(velocity) + 360;

    /// <summary>트렌트 가시 배치에 진행 각도를 기록한다.</summary>
    internal static int TreantSpikeLayout(Vector2 direction) => SpikeWallLayout(direction) + 360;

    /// <summary>
    /// 발밑에서 전방 가시까지의 거리를 0.01유닛 단위로 기록합니다. 트렌트 배치에서 360으로 나눈 나머지는
    /// 기존 진행 각도이며 몫이 0이면 기본 간격입니다. 최대 28유닛까지는 BossSkillNetworkView가
    /// 시드에 8을 곱하고 개수를 더해도 float로 손실 없이 전송됩니다.
    /// </summary>
    /// <param name="layout">서버가 방향만 지정한 트렌트 가시 배치입니다.</param>
    /// <param name="radius">가시 한 곳의 월드 반경입니다.</param>
    /// <param name="distance">시전 시 발 위치부터 예상 도착점까지의 월드 거리입니다.</param>
    /// <returns>기본 간격을 넘으면 거리를 포함한 배치, 그렇지 않으면 원래 배치를 반환합니다.</returns>
    internal static int WithForwardSpikeDistance(int layout, float radius, float distance)
    {
        if (distance <= TreantSpikeSpacing(radius)) return layout;
        return layout + Mathf.RoundToInt(distance * DistanceUnitsPerWorldUnit) * DegreesPerTurn;
    }

    /// <summary>두 원이 서로 겹치지 않도록 지름에 여백을 더한 기본 간격을 구합니다.</summary>
    internal static float TreantSpikeSpacing(float radius) => radius * 2f + GroundStrikeEdgeGap;

    /// <summary>부채꼴 가시의 기준 방향을 배치 값으로 변환한다.</summary>
    internal static int SpikeFanLayout(Vector2 velocity)
    {
        float degrees = Mathf.Atan2(velocity.y, velocity.x) * Mathf.Rad2Deg;
        return FirstDirectionalSeed + (Mathf.RoundToInt(degrees) + 360) % 360;
    }

    // 타격 위치 계산
    /// <summary>서버와 화면에서 같은 순번의 가시가 놓일 월드 좌표를 구합니다.</summary>
    internal static Vector2 GetGroundStrikeCenter(Vector2 center, float radius, int count, int seed, int index)
    {
        if (seed >= TreantSpikeStart)
        {
            // 두 곳은 발밑과 전방, 세 곳은 조준점 위의 가로줄, 네 곳은 발밑과 전방 가로줄입니다.
            if (index == 0) return center;
            int layout = seed - TreantSpikeStart;
            float angle = (layout % DegreesPerTurn) * Mathf.Deg2Rad;
            Vector2 forward = new(Mathf.Cos(angle), Mathf.Sin(angle));
            float spacing = TreantSpikeSpacing(radius);
            if (count != 3)
            {
                // 두 곳과 T자 모두 첫 가시는 발밑에 고정합니다. 전방 거리만 늘리고 양옆은 기본 간격을 유지합니다.
                float lead = (layout / DegreesPerTurn) / (float)DistanceUnitsPerWorldUnit;
                center += forward * Mathf.Max(spacing, lead);
                if (index == 1) return center;
                index--;
            }
            return center + Vector2.Perpendicular(forward) * (index == 1 ? spacing : -spacing);
        }
        if (seed >= SpikeWallStart)
        {
            float angle = (seed - SpikeWallStart) * Mathf.Deg2Rad;
            Vector2 forward = new(Mathf.Cos(angle), Mathf.Sin(angle));
            int lateral = (index + 1) / 2 * (index % 2 == 0 ? 1 : -1);
            return center + forward * 5.2f + Vector2.Perpendicular(forward) * (lateral * 5.5f);
        }
        if (seed < FirstDirectionalSeed)
            return GetRadialStrikeCenter(center, radius, count, seed, index);

        // 발밑, 진행 방향, 좌우 60도 순으로 동일한 거리 안에 배치한다.
        if (index == 0) return center;
        int slot = index / 2 * (index % 2 == 0 ? 1 : -1);
        float radians = (seed - FirstDirectionalSeed + slot * 60f) * Mathf.Deg2Rad;
        Vector2 axis = new(Mathf.Cos(radians), Mathf.Sin(radians));
        const float forwardDistance = 5.2f;
        return center + axis * Mathf.Max(forwardDistance, radius * 2f + GroundStrikeEdgeGap);
    }

    /// <summary>같은 시드에서 방사형 배치의 지정한 가시 위치를 재현한다.</summary>
    internal static Vector2 GetRadialStrikeCenter(Vector2 center, float radius, int count, int seed, int index)
    {
        if (seed == 0 || index == 0) return center;
        // 구버전 마법진 복원도 사용하므로 앞선 가시가 소비한 난수 순서를 유지한다.
        var random = new System.Random(seed);
        float angle = (float)random.NextDouble() * Mathf.PI * 2f;

        for (int sample = 1; sample < index; sample++)
        {
            random.NextDouble();
            random.NextDouble();
        }
        // 원 전체의 방향은 무작위로 고르고, 바깥 가시는 각자 맡은 구간 안에서 움직인다.
        float sectorAngle = Mathf.PI * 2f / (count - 1);
        angle += sectorAngle * ((index - 1) + Mathf.Lerp(-0.1f, 0.1f, (float)random.NextDouble()));
        float minimumDistance = radius * 2f + OuterStrikePadding + GroundStrikeEdgeGap;
        float distance = minimumDistance + Mathf.Lerp(0f, 0.7f, (float)random.NextDouble());
        return center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * distance;
    }
}
