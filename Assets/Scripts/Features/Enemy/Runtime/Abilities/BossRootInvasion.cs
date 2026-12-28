using Unity.Netcode;
using UnityEngine;

/// <summary>뿌리 대침식의 격자와 파동 시각을 서버 판정과 화면 표시에서 함께 사용한다.</summary>
internal struct BossRootInvasion : INetworkSerializeByMemcpy
{
    // 상수와 공통 식별자
    internal const int Side = 7;
    internal const float CellSize = 6f;
    internal const float Width = Side * CellSize;
    internal const int WaveCount = 3;
    internal const double PreparationDuration = .45d;
    internal const double FadeDuration = .72d;

    // 시전 상태
    public Vector2 Center;
    public double StartedAt;
    public bool Active;

    // 파동별 예고와 타격 시각
    /// <summary>파동 순서에 따라 뿌리가 솟는 필드 시각을 구한다.</summary>
    internal double ImpactAt(int wave) => StartedAt + (wave switch
    {
        0 => 1.4d,
        1 => 2.5d,
        _ => 3.9d
    });

    /// <summary>첫 파동은 시전과 함께, 이후 파동은 직전 타격과 함께 예고한다.</summary>
    internal double WarningAt(int wave) => wave == 0 ? StartedAt : ImpactAt(wave - 1);
    internal double EndsAt => ImpactAt(WaveCount - 1) + FadeDuration;

    // 격자 배치와 피해 판정
    /// <summary>안전한 칸과 뿌리가 솟는 방향을 구분한다.</summary>
    internal enum Tile { Safe, Horizontal, Vertical, Cross }

    /// <summary>왼쪽 위부터 칸을 세고 마지막 파동에서는 앞선 두 파동의 교차점만 비운다.</summary>
    internal static Tile GetTile(int wave, int column, int row)
    {
        bool vertical = (column & 1) != 0;
        bool horizontal = (row & 1) != 0;
        if (wave == 0) return vertical ? Tile.Vertical : Tile.Safe;
        if (wave == 1) return horizontal ? Tile.Horizontal : Tile.Safe;
        if (vertical) return horizontal ? Tile.Safe : Tile.Horizontal;
        return horizontal ? Tile.Vertical : Tile.Cross;
    }

    /// <summary>격자의 왼쪽 위를 기준으로 지정한 칸의 월드 중심을 구한다.</summary>
    internal Vector2 CellCenter(int column, int row) =>
        Center + new Vector2(column - Side / 2, Side / 2 - row) * CellSize;

    /// <summary>플레이어의 발이 이번 파동의 위험 칸에 있는지 확인한다.</summary>
    internal bool Hits(int wave, Vector2 feet)
    {
        Vector2 offset = feet - Center;
        if (Mathf.Abs(offset.x) > Width / 2 || Mathf.Abs(offset.y) > Width / 2) return false;
        int column = Mathf.Min(Side - 1, Mathf.FloorToInt((Width / 2 + offset.x) / CellSize));
        int row = Mathf.Min(Side - 1, Mathf.FloorToInt((Width / 2 - offset.y) / CellSize));
        return GetTile(wave, column, row) != Tile.Safe;
    }
}
