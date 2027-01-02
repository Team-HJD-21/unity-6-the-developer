using Unity.Netcode;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// 1. 서버의 BossStompAbility가 마지막 T자 가시를 처리한 직후 전장 범위와 첫 균열 시각을 고정합니다.
/// 2. BossSkillNetworkView가 시전 정보를 동기화하면 서버는 같은 격자로 발 위치를 판정하고
///    각 화면의 BossRootInvasionVisual은 해당 칸에 균열과 뿌리를 표시합니다.
/// </summary>
internal struct BossRootInvasion : INetworkSerializeByMemcpy
{
    // [격자와 파동]
    internal const int Side = 7;
    // 균열 원본 한 장의 월드 폭입니다. 전용 보스룸이 없는 시험 씬의 한 칸에도 이 값을 사용합니다.
    internal const float BaseCellSize = 6f;
    internal const int WaveCount = 3;
    internal const double PreparationDuration = .45d;
    internal const double FadeDuration = .72d;

    // [시전 상태]
    // 서버가 첫 예고 전에 한 번 정한 월드 중심과 크기입니다. 클라이언트는 씬을 다시 탐색하지 않습니다.
    public Vector2 Center;
    private Vector2 _size;
    // 준비를 마치고 첫 균열이 나타나는 필드 시각입니다. 단위는 초입니다.
    public double StartedAt;
    public bool Active;

    /// <summary>실제 전장의 가로와 세로 길이입니다. 크기를 지정하지 않으면 기본 42×42유닛을 사용합니다.</summary>
    internal Vector2 Size => _size.x > 0f && _size.y > 0f ? _size : Vector2.one * (Side * BaseCellSize);
    internal Vector2 CellSize => Size / Side;

    /// <summary>서버가 대침식 준비를 시작할 때 보스가 속한 씬의 바닥 안쪽을 7×7칸으로 나눕니다.</summary>
    /// <param name="scene">다른 씬의 지형을 사용하지 않도록 보스의 현재 씬을 전달합니다.</param>
    /// <param name="lastTarget">전용 바닥이 없는 EnemyTest 등에서 중심으로 사용할 마지막 가시의 월드 조준점입니다.</param>
    /// <param name="now">마지막 가시가 타격한 필드 시각입니다. 단위는 초입니다.</param>
    /// <returns>전장 범위와 준비 시간을 반영한 시전 정보입니다. 경계를 읽지 못해도 마지막 조준점에서 시전을 계속합니다.</returns>
    internal static BossRootInvasion Create(Scene scene, Vector2 lastTarget, double now)
    {
        var cast = new BossRootInvasion { Active = true, Center = lastTarget, StartedAt = now + PreparationDuration };
        if (TryGetRoomBounds(scene, out var bounds))
        {
            cast.Center = bounds.center;
            cast._size = bounds.size;
        }
        return cast;
    }

    /// <summary>대침식 격자와 일반 가시, 직선 파열이 공통으로 사용하는 보스방 내벽을 찾습니다.</summary>
    /// <param name="scene">보스가 전투 중인 씬입니다.</param>
    /// <param name="bounds">안쪽 벽을 기준으로 계산한 월드 범위입니다.</param>
    /// <returns>전용 바닥이 없는 테스트 씬에서는 false를 반환합니다.</returns>
    internal static bool TryGetRoomBounds(Scene scene, out Bounds bounds)
    {
        bounds = default;
        foreach (var root in scene.GetRootGameObjects())
        {
            // LeftTop과 RightBottom은 카메라 경계여서 플레이어가 서는 입구가 빠집니다.
            // BossRoom_Base의 사각 벽을 이루는 두 윤곽 중 안쪽이 실제 이동 범위입니다.
            var floor = root.transform.Find("BossRoom_Base");
            if (floor == null || !floor.TryGetComponent(out CompositeCollider2D wall) ||
                !wall.isActiveAndEnabled || wall.pathCount != 2) continue;

            // 물리 엔진이 반환하는 윤곽 순서에 의존하지 않고 더 작은 사각형을 선택합니다.
            Bounds first = GetWorldBounds(wall, 0);
            Bounds second = GetWorldBounds(wall, 1);
            Bounds inner = first.size.x < second.size.x ? first : second;
            if (inner.size.x <= 0f || inner.size.y <= 0f) continue;
            bounds = inner;
            return true;
        }
        return false;
    }

    /// <summary>벽의 로컬 윤곽을 월드 좌표로 변환해 Grid와 바닥에 각각 적용된 위치를 반영합니다.</summary>
    /// <param name="wall">보스룸 바닥의 외벽을 구성하는 충돌체입니다.</param>
    /// <param name="path">충돌체가 보관한 윤곽의 순서입니다.</param>
    /// <returns>해당 윤곽을 감싸는 월드 사각형입니다. 닫힌 면을 만들 수 없으면 빈 범위를 반환합니다.</returns>
    private static Bounds GetWorldBounds(CompositeCollider2D wall, int path)
    {
        var points = new Vector2[wall.GetPathPointCount(path)];
        if (wall.GetPath(path, points) < 3) return default;
        var transform = wall.transform;
        var bounds = new Bounds(transform.TransformPoint(points[0] + wall.offset), Vector3.zero);
        for (int i = 1; i < points.Length; i++)
            bounds.Encapsulate(transform.TransformPoint(points[i] + wall.offset));
        return bounds;
    }

    // [파동별 예고와 타격 시각]
    /// <summary>서버의 피해 판정과 각 화면의 뿌리 연출이 같은 시점에 시작되도록 합니다.</summary>
    /// <param name="wave">첫 파동을 0으로 세는 순서입니다.</param>
    /// <returns>해당 파동이 타격하는 필드 시각입니다. 단위는 초입니다.</returns>
    internal double ImpactAt(int wave) => StartedAt + (wave switch
    {
        0 => 1.4d,
        1 => 2.5d,
        _ => 3.9d
    });

    /// <summary>첫 파동은 준비가 끝나면, 이후 파동은 직전 타격과 동시에 예고합니다.</summary>
    internal double WarningAt(int wave) => wave == 0 ? StartedAt : ImpactAt(wave - 1);
    internal double EndsAt => ImpactAt(WaveCount - 1) + FadeDuration;

    // [격자 배치와 피해 판정]
    /// <summary>안전한 칸과 뿌리가 솟는 방향을 구분합니다.</summary>
    internal enum Tile { Safe, Horizontal, Vertical, Cross }

    /// <summary>마지막 파동에서는 앞선 세로줄과 가로줄의 교차점만 비웁니다.</summary>
    /// <param name="wave">첫 파동을 0으로 세는 순서입니다.</param>
    /// <param name="column">왼쪽부터 0으로 시작하는 열 번호입니다.</param>
    /// <param name="row">위쪽부터 0으로 시작하는 행 번호입니다.</param>
    /// <returns>안전한 칸이면 Safe, 위험한 칸이면 표시할 뿌리의 방향을 반환합니다.</returns>
    internal static Tile GetTile(int wave, int column, int row)
    {
        bool vertical = (column & 1) != 0;
        bool horizontal = (row & 1) != 0;
        if (wave == 0) return vertical ? Tile.Vertical : Tile.Safe;
        if (wave == 1) return horizontal ? Tile.Horizontal : Tile.Safe;
        if (vertical) return horizontal ? Tile.Safe : Tile.Horizontal;
        return horizontal ? Tile.Vertical : Tile.Cross;
    }

    /// <summary>시전 때 정한 전장 크기에 맞춰 균열과 뿌리를 표시할 위치를 구합니다.</summary>
    /// <param name="column">왼쪽부터 0으로 시작하는 열 번호입니다.</param>
    /// <param name="row">위쪽부터 0으로 시작하는 행 번호입니다.</param>
    /// <returns>해당 칸의 월드 중심 좌표입니다.</returns>
    internal Vector2 CellCenter(int column, int row) =>
        Center + Vector2.Scale(new Vector2(column - Side / 2, Side / 2 - row), CellSize);

    /// <summary>서버가 파동마다 타격 시점의 발 위치를 예고와 같은 격자에 대입합니다.</summary>
    /// <param name="wave">첫 파동을 0으로 세는 순서입니다.</param>
    /// <param name="feet">플레이어 발 피벗의 월드 좌표입니다.</param>
    /// <returns>위험 칸이면 true, 안전 칸이거나 전장 밖이면 false를 반환합니다.</returns>
    internal bool Hits(int wave, Vector2 feet)
    {
        Vector2 offset = feet - Center;
        Vector2 half = Size * .5f;
        if (Mathf.Abs(offset.x) > half.x || Mathf.Abs(offset.y) > half.y) return false;
        // 오른쪽과 아래쪽 외곽선 위의 발도 마지막 칸 안으로 판정합니다.
        Vector2 cell = CellSize;
        int column = Mathf.Min(Side - 1, Mathf.FloorToInt((half.x + offset.x) / cell.x));
        int row = Mathf.Min(Side - 1, Mathf.FloorToInt((half.y - offset.y) / cell.y));
        return GetTile(wave, column, row) != Tile.Safe;
    }
}
