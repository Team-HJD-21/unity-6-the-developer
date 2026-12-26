// 지도와 Field가 함께 사용하는 점유·해금·잠금의 월드 XY 경계입니다.
// 맞닿은 셀의 공유 변은 제거하며, 구멍과 분리된 점유지도 각각 닫힌 경계로 반환합니다.
// 점유 판단이나 터렛 전선은 변경하지 않고 RegionGridSnapshot만 읽습니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.Domain;
using UnityEngine;

public readonly struct RegionBoundarySegment
{
    public Vector2 Start { get; }
    public Vector2 End { get; }
    /// <summary>선을 Start→End로 따라갈 때 이 표시가 속한 쪽인 왼쪽을 가리킵니다.</summary>
    public Vector2 Inward { get; }

    public RegionBoundarySegment(Vector2 start, Vector2 end)
    {
        Start = start;
        End = end;
        var direction = (end - start).normalized;
        Inward = new Vector2(-direction.y, direction.x);
    }
}

public static class RegionBoundaryGeometry
{
    private readonly struct GridEdge
    {
        public readonly Vector2Int Start, End;
        public GridEdge(Vector2Int start, Vector2Int end) { Start = start; End = end; }
    }

    /// <summary>서로 다른 상태의 유효 지형이 맞닿은 변에서 표시할 쪽을 각각 구합니다.</summary>
    public static (IReadOnlyList<RegionBoundarySegment> Available, IReadOnlyList<RegionBoundarySegment> Locked)
        BuildAccessBoundaries(RegionGridSnapshot snapshot)
    {
        if (snapshot == null || snapshot.Mode != RegionPolicyMode.Static)
            return (Array.Empty<RegionBoundarySegment>(), Array.Empty<RegionBoundarySegment>());
        var definition = snapshot.Definition;
        var grid = definition.Geometry;
        var available = new List<RegionBoundarySegment>();
        var locked = new List<RegionBoundarySegment>();
        var states = new TacticalPresentationRules.CellState[grid.TotalCellCount];
        for (int i = 0; i < states.Length; i++)
            states[i] = TacticalPresentationRules.Cell(snapshot, i, null);

        for (int y = 0; y < grid.CellsY; y++)
        for (int x = 0; x < grid.CellsX; x++)
        {
            int index = definition.GetCellIndex(x, y);
            if (x + 1 < grid.CellsX)
                AddSeam(states[index], states[index + 1], new(x + 1, y), new(x + 1, y + 1));
            if (y + 1 < grid.CellsY)
                AddSeam(states[index], states[index + grid.CellsX], new(x + 1, y + 1), new(x, y + 1));
        }
        return (available.AsReadOnly(), locked.AsReadOnly());

        void AddSeam(TacticalPresentationRules.CellState left, TacticalPresentationRules.CellState right,
            Vector2Int start, Vector2Int end)
        {
            // 양쪽 플레이 가능 셀에서만 접근 표시를 냅니다. 바다·유효하지 않은 셀은 잠금 구역이 아닙니다.
            if (left == right || left == TacticalPresentationRules.CellState.Unoccupied ||
                right == TacticalPresentationRules.CellState.Unoccupied) return;

            Vector2 worldStart = ToWorld(grid, start);
            Vector2 worldEnd = ToWorld(grid, end);
            AddSide(left, new RegionBoundarySegment(worldStart, worldEnd));
            AddSide(right, new RegionBoundarySegment(worldEnd, worldStart));
        }

        void AddSide(TacticalPresentationRules.CellState state, RegionBoundarySegment segment)
        {
            if (state == TacticalPresentationRules.CellState.Available) available.Add(segment);
            else if (state == TacticalPresentationRules.CellState.Locked) locked.Add(segment);
        }
    }

    /// <summary>지도/바닥 표시가 같은 Snapshot에서 호출합니다. 각 닫힌 경계는 연속된 선분으로 반환됩니다.</summary>
    public static IReadOnlyList<RegionBoundarySegment> Build(RegionGridSnapshot snapshot)
    {
        if (snapshot == null) return Array.Empty<RegionBoundarySegment>();
        var grid = snapshot.Definition.Geometry;
        var edges = new List<GridEdge>();
        for (int y = 0; y < grid.CellsY; y++)
        for (int x = 0; x < grid.CellsX; x++)
        {
            if (!snapshot.IsCaptured(x, y)) continue;
            if (y == 0 || !snapshot.IsCaptured(x, y - 1)) edges.Add(new GridEdge(new(x, y), new(x + 1, y)));
            if (x == grid.CellsX - 1 || !snapshot.IsCaptured(x + 1, y)) edges.Add(new GridEdge(new(x + 1, y), new(x + 1, y + 1)));
            if (y == grid.CellsY - 1 || !snapshot.IsCaptured(x, y + 1)) edges.Add(new GridEdge(new(x + 1, y + 1), new(x, y + 1)));
            if (x == 0 || !snapshot.IsCaptured(x - 1, y)) edges.Add(new GridEdge(new(x, y + 1), new(x, y)));
        }

        var outgoing = new Dictionary<Vector2Int, List<int>>();
        for (int i = 0; i < edges.Count; i++)
        {
            if (!outgoing.TryGetValue(edges[i].Start, out var next)) outgoing[edges[i].Start] = next = new List<int>(2);
            next.Add(i);
        }
        var used = new bool[edges.Count];
        var result = new List<RegionBoundarySegment>(edges.Count);
        for (int first = 0; first < edges.Count; first++)
        {
            if (used[first]) continue;
            int index = first;
            do
            {
                var edge = edges[index];
                used[index] = true;
                result.Add(new RegionBoundarySegment(ToWorld(grid, edge.Start), ToWorld(grid, edge.End)));
                if (edge.End == edges[first].Start) break;
                int chosen = -1, bestTurn = int.MinValue;
                var direction = edge.End - edge.Start;
                foreach (int candidate in outgoing[edge.End])
                {
                    if (used[candidate]) continue;
                    var next = edges[candidate].End - edges[candidate].Start;
                    int turn = direction.x * next.y - direction.y * next.x;
                    // 대각선으로만 닿은 점유 셀은 왼쪽 회전을 우선해 별도 경계로 유지합니다.
                    if (turn > bestTurn) { bestTurn = turn; chosen = candidate; }
                }
                if (chosen < 0) throw new InvalidOperationException("The captured-cell boundary must be closed.");
                index = chosen;
            } while (true);
        }
        return result.AsReadOnly();
    }

    internal static IEnumerable<(RegionBoundarySegment Edge, Vector2 Start, Vector2 End, bool OpenStart, bool OpenEnd)> JoinAccessEdges(
        IReadOnlyList<RegionBoundarySegment> edges)
    {
        var starts = new Dictionary<Vector2, List<Vector2>>();
        var ends = new Dictionary<Vector2, List<Vector2>>();
        foreach (var edge in edges)
        {
            Add(starts, edge.Start, edge.Inward);
            Add(ends, edge.End, edge.Inward);
        }
        foreach (var edge in edges)
        {
            var start = Join(ends, edge.Start, edge.Inward, out bool openStart);
            var end = Join(starts, edge.End, edge.Inward, out bool openEnd);
            yield return (edge, start, end, openStart, openEnd);
        }

        static void Add(Dictionary<Vector2, List<Vector2>> lookup, Vector2 point, Vector2 normal)
        {
            if (!lookup.TryGetValue(point, out var normals)) lookup[point] = normals = new List<Vector2>(2);
            normals.Add(normal);
        }

        static Vector2 Join(Dictionary<Vector2, List<Vector2>> lookup, Vector2 point, Vector2 normal, out bool open)
        {
            open = true;
            if (lookup.TryGetValue(point, out var candidates))
            foreach (Vector2 candidate in candidates)
            {
                if (Vector2.Dot(normal, candidate) < .999f) continue;
                open = false;
                break;
            }
            return normal;
        }
    }

    private static Vector2 ToWorld(BattlefieldGridConfiguration grid, Vector2Int point) =>
        new((float)(grid.MinimumX + point.x * grid.CellWidth), (float)(grid.MinimumY + point.y * grid.CellHeight));
}
