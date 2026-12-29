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

    internal float BandLimit { get; }
    internal bool FacesLocked { get; }

    public RegionBoundarySegment(Vector2 start, Vector2 end) : this(start, end, float.PositiveInfinity) { }

    internal RegionBoundarySegment(Vector2 start, Vector2 end, float bandLimit, bool facesLocked = false)
    {
        BandLimit = bandLimit;
        FacesLocked = facesLocked;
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
            AddSide(left, new RegionBoundarySegment(worldStart, worldEnd, float.PositiveInfinity, right == TacticalPresentationRules.CellState.Locked));
            AddSide(right, new RegionBoundarySegment(worldEnd, worldStart, float.PositiveInfinity, left == TacticalPresentationRules.CellState.Locked));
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

        return TraceCapture(edges, point => ToWorld(grid, point));
    }

    private static IReadOnlyList<RegionBoundarySegment> TraceCapture(List<GridEdge> edges, Func<Vector2Int, Vector2> toWorld)
    {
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
                result.Add(new RegionBoundarySegment(toWorld(edge.Start), toWorld(edge.End)));
                if (edge.End == edges[first].Start) break;
                int chosen = -1, bestTurn = int.MinValue;
                var direction = edge.End - edge.Start;
                foreach (int candidate in outgoing[edge.End])
                {
                    if (used[candidate]) continue;
                    var next = edges[candidate].End - edges[candidate].Start;
                    int turn = Math.Sign(direction.x) * Math.Sign(next.y) - Math.Sign(direction.y) * Math.Sign(next.x);
                    // 대각선으로만 닿은 점유 셀은 왼쪽 회전을 우선해 별도 경계로 유지합니다.
                    if (turn > bestTurn) { bestTurn = turn; chosen = candidate; }
                }
                if (chosen < 0) throw new InvalidOperationException("The captured-cell boundary must be closed.");
                index = chosen;
            } while (true);
        }
        return result.AsReadOnly();
    }

    internal const int CompletionSteps = 1024;

    internal static (IReadOnlyList<RegionBoundarySegment> Captured, IReadOnlyList<RegionBoundarySegment> Available,
        IReadOnlyList<RegionBoundarySegment> Locked) BuildCompletion(
        RegionGridSnapshot before, RegionGridSnapshot after, int progress)
    {
        const int unit = CompletionSteps;
        var grid = after.Definition.Geometry;
        var lines = new Dictionary<(bool Horizontal, int Axis), List<(int At, int Left, int Right, int LeftWidth, int RightWidth)>>();
        for (int y = 0; y < grid.CellsY; y++)
        for (int x = 0; x < grid.CellsX; x++)
        {
            int cell = y * grid.CellsX + x;
            if (!after.Definition.CapturableCells[cell]) continue;
            int left = x * unit, bottom = y * unit, right = left + unit, top = bottom + unit;
            int capture = (int)TacticalPresentationRules.CellState.Captured;
            int remainder = (int)(after.IsRegionUnlocked(after.Definition.RegionIds[cell]) || after.Mode == RegionPolicyMode.Dynamic
                ? TacticalPresentationRules.CellState.Available : TacticalPresentationRules.CellState.Locked);
            if (!after.CapturedCells[cell] || before.CapturedCells[cell] || progress == 0 || progress == unit)
            {
                AddRect(left, bottom, right, top, after.CapturedCells[cell] && (before.CapturedCells[cell] || progress == unit)
                    ? capture : remainder);
                continue;
            }

            bool west = WasCaptured(x - 1, y), east = WasCaptured(x + 1, y);
            bool south = WasCaptured(x, y - 1), north = WasCaptured(x, y + 1);
            if (!west && !east && !south && !north)
            {
                // 한꺼번에 확보된 셀 중 기존 전선과 닿지 않은 셀은 중앙에서 열립니다.
                int margin = (unit - progress) / 2;
                AddFrame(left + margin, bottom + margin, right - margin, top - margin, remainder, capture);
            }
            else
            {
                int horizontal = west && east ? progress / 2 : progress;
                int vertical = south && north ? progress / 2 : progress;
                AddFrame(left + (west ? horizontal : 0), bottom + (south ? vertical : 0),
                    right - (east ? horizontal : 0), top - (north ? vertical : 0), capture, remainder);
            }

            void AddFrame(int innerLeft, int innerBottom, int innerRight, int innerTop, int frame, int center)
            {
                AddRect(left, bottom, innerLeft, top, frame);
                AddRect(innerRight, bottom, right, top, frame);
                AddRect(innerLeft, bottom, innerRight, innerBottom, frame);
                AddRect(innerLeft, innerTop, innerRight, top, frame);
                AddRect(innerLeft, innerBottom, innerRight, innerTop, center);
            }
        }

        var capturedEdges = new List<GridEdge>();
        var available = new List<RegionBoundarySegment>();
        var locked = new List<RegionBoundarySegment>();
        foreach (var (line, marks) in lines)
        {
            marks.Sort((a, b) => a.At.CompareTo(b.At));
            int left = 0, right = 0, leftWidth = 0, rightWidth = 0, last = marks[0].At;
            foreach (var mark in marks)
            {
                if (mark.At > last && left != right)
                {
                    var a = line.Horizontal ? new Vector2Int(last, line.Axis) : new Vector2Int(line.Axis, last);
                    var b = line.Horizontal ? new Vector2Int(mark.At, line.Axis) : new Vector2Int(line.Axis, mark.At);
                    float widthScale = (float)(line.Horizontal ? grid.CellHeight : grid.CellWidth) / unit;
                    AddSide(left, right, a, b, leftWidth * widthScale * .45f);
                    AddSide(right, left, b, a, rightWidth * widthScale * .45f);
                }
                left += mark.Left;
                right += mark.Right;
                leftWidth += mark.LeftWidth;
                rightWidth += mark.RightWidth;
                last = mark.At;
            }
        }
        return (TraceCapture(capturedEdges, World), available, locked);

        Vector2 World(Vector2Int p) => new((float)(grid.MinimumX + p.x * grid.CellWidth / unit),
            (float)(grid.MinimumY + p.y * grid.CellHeight / unit));
        bool WasCaptured(int x, int y) => x >= 0 && x < grid.CellsX && y >= 0 && y < grid.CellsY &&
            before.IsCaptured(x, y) && after.IsCaptured(x, y);

        void AddSide(int state, int opposite, Vector2Int a, Vector2Int b, float bandLimit)
        {
            if (state == (int)TacticalPresentationRules.CellState.Captured)
            {
                capturedEdges.Add(new GridEdge(a, b));
                return;
            }
            if (opposite == 0) return;
            if (state == (int)TacticalPresentationRules.CellState.Available) available.Add(new RegionBoundarySegment(World(a), World(b), bandLimit, opposite == (int)TacticalPresentationRules.CellState.Locked));
            else if (state == (int)TacticalPresentationRules.CellState.Locked) locked.Add(new RegionBoundarySegment(World(a), World(b), bandLimit));
        }

        void AddRect(int left, int bottom, int right, int top, int state)
        {
            if (right <= left || top <= bottom) return;
            AddLine(true, bottom, left, right, state, 0, top - bottom, 0);
            AddLine(false, right, bottom, top, state, 0, right - left, 0);
            AddLine(true, top, left, right, 0, state, 0, top - bottom);
            AddLine(false, left, bottom, top, 0, state, 0, right - left);
        }

        void AddLine(bool horizontal, int axis, int start, int end, int left, int right, int leftWidth, int rightWidth)
        {
            var key = (horizontal, axis);
            if (!lines.TryGetValue(key, out var marks)) lines.Add(key, marks = new());
            marks.Add((start, left, right, leftWidth, rightWidth));
            marks.Add((end, -left, -right, -leftWidth, -rightWidth));
        }
    }

    internal static (Rect Cell, Vector2 Start, Vector2 End, Vector2 Offset)? FindSingleCellSlide(
        RegionGridSnapshot previous, RegionGridSnapshot current)
    {
        if (previous == null || current.CapturedCellCount != previous.CapturedCellCount + 1 ||
            !ReferenceEquals(previous.Definition, current.Definition) ||
            current.UnlockedRegionIds.Count != previous.UnlockedRegionIds.Count) return null;
        for (int i = 0; i < current.UnlockedRegionIds.Count; i++)
            if (current.UnlockedRegionIds[i] != previous.UnlockedRegionIds[i]) return null;

        int added = -1;
        for (int i = 0; i < current.CapturedCells.Count; i++)
        {
            if (current.CapturedCells[i] == previous.CapturedCells[i]) continue;
            if (!current.CapturedCells[i] || added >= 0) return null;
            added = i;
        }
        if (added < 0) return null;

        var grid = current.Definition.Geometry;
        int x = added % grid.CellsX, y = added / grid.CellsX;
        Vector2Int source = default;
        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            if (Math.Abs(dx) + Math.Abs(dy) != 1 || !TryCell(dx, dy, out int cell) ||
                !previous.CapturedCells[cell]) continue;
            if (source != Vector2Int.zero) return null; // 안쪽이 닫히거나 두 전선이 합쳐지면 새 외곽을 한 번에 표시합니다.
            source = new Vector2Int(dx, dy);
        }
        if (source == Vector2Int.zero) return null;

        for (int dy = -1; dy <= 1; dy++)
        for (int dx = -1; dx <= 1; dx++)
        {
            if ((dx == 0 && dy == 0) || !TryCell(dx, dy, out int cell)) continue;
            var state = TacticalPresentationRules.Cell(current, cell, null);
            if (state == TacticalPresentationRules.CellState.Locked ||
                state == TacticalPresentationRules.CellState.Captured && dx * source.x + dy * source.y <= 0)
                return null; // 이동하는 끝이 다른 경계와 만날 수 있는 경우입니다.
        }

        Vector2 min = ToWorld(grid, new Vector2Int(x, y));
        Vector2 max = ToWorld(grid, new Vector2Int(x + 1, y + 1));
        Vector2 a, b;
        if (source.x != 0)
        {
            float far = source.x < 0 ? max.x : min.x;
            a = new Vector2(far, min.y);
            b = new Vector2(far, max.y);
        }
        else
        {
            float far = source.y < 0 ? max.y : min.y;
            a = new Vector2(min.x, far);
            b = new Vector2(max.x, far);
        }
        Vector2 size = max - min;
        return (Rect.MinMaxRect(min.x, min.y, max.x, max.y), a, b, new Vector2(source.x * size.x, source.y * size.y));

        bool TryCell(int dx, int dy, out int cell)
        {
            int nx = x + dx, ny = y + dy;
            cell = ny * grid.CellsX + nx;
            return nx >= 0 && nx < grid.CellsX && ny >= 0 && ny < grid.CellsY;
        }
    }

    internal static IEnumerable<(RegionBoundarySegment Edge, Vector2 Start, Vector2 End, bool OpenStart, bool OpenEnd, bool MixedStart, bool MixedEnd)> JoinAccessEdges(
        IReadOnlyList<RegionBoundarySegment> edges, float fieldWidth = 0)
    {
        var starts = new Dictionary<Vector2, List<RegionBoundarySegment>>();
        var ends = new Dictionary<Vector2, List<RegionBoundarySegment>>();
        foreach (var edge in edges)
        {
            Add(starts, edge.Start, edge);
            Add(ends, edge.End, edge);
        }
        foreach (var edge in edges)
        {
            var start = Join(ends, edge.Start, edge, true, out bool openStart, out bool mixedStart);
            var end = Join(starts, edge.End, edge, false, out bool openEnd, out bool mixedEnd);
            yield return (edge, start, end, openStart, openEnd, mixedStart, mixedEnd);
        }

        static void Add(Dictionary<Vector2, List<RegionBoundarySegment>> lookup, Vector2 point, RegionBoundarySegment edge)
        {
            if (!lookup.TryGetValue(point, out var list)) lookup[point] = list = new(2);
            list.Add(edge);
        }

        Vector2 Join(Dictionary<Vector2, List<RegionBoundarySegment>> lookup, Vector2 point,
            RegionBoundarySegment edge, bool atStart, out bool open, out bool mixed)
        {
            mixed = false;
            open = true;
            var normal = edge.Inward;
            if (!lookup.TryGetValue(point, out var candidates)) return normal;
            Vector2 corner = normal;
            foreach (var other in candidates)
            {
                var adjacent = other.Inward;
                if (Vector2.Dot(normal, adjacent) > .999f)
                {
                    open = false;
                    return normal;
                }
                // 진행 방향의 왼쪽으로 꺾일 때만 안쪽 띠의 양 끝을 같은 대각선에 맞춥니다.
                float turn = normal.x * adjacent.y - normal.y * adjacent.x;
                if (fieldWidth <= 0 || (atStart ? -turn : turn) < .999f) continue;
                float width = Mathf.Min(fieldWidth, edge.BandLimit);
                if (width <= 0) continue;
                mixed = edge.FacesLocked != other.FacesLocked;
                corner = normal + adjacent * (Mathf.Min(fieldWidth, other.BandLimit) / width);
                open = false;
            }
            return corner;
        }
    }

    private static Vector2 ToWorld(BattlefieldGridConfiguration grid, Vector2Int point) =>
        new((float)(grid.MinimumX + point.x * grid.CellWidth), (float)(grid.MinimumY + point.y * grid.CellHeight));
}
