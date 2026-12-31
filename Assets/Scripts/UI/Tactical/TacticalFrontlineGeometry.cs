using System;
using System.Collections.Generic;
using TeamHJD.Game.Domain;
using UnityEngine;

/// <summary>CU와 연결된 확보 지역의 변을 전술지도용 곡선으로 만듭니다.</summary>
internal sealed class TacticalFrontlineGeometry
{
    private const int CornerSteps = 6;
    internal const int MaximumStrokesPerEdge = CornerSteps + 1;

    internal readonly struct Stroke
    {
        public readonly Vector2 Start;
        public readonly Vector2 End;
        public readonly int NeighborCell;
        public readonly int OwnedCell;
        private readonly Vector2 _exactStart;
        private readonly Vector2 _exactEnd;

        public Stroke(Vector2 start, Vector2 end, Vector2 exactStart, Vector2 exactEnd, int neighborCell, int ownedCell)
        {
            Start = start;
            End = end;
            _exactStart = exactStart;
            _exactEnd = exactEnd;
            NeighborCell = neighborCell;
            OwnedCell = ownedCell;
        }

        public Vector2 StartAt(float smoothing) => Vector2.Lerp(_exactStart, Start, smoothing);
        public Vector2 EndAt(float smoothing) => Vector2.Lerp(_exactEnd, End, smoothing);
    }

    internal readonly struct PressureArrow
    {
        public readonly Vector2 Tail, Tip, Left, Right;

        public PressureArrow(Vector2 tail, Vector2 tip, Vector2 left, Vector2 right)
        { Tail = tail; Tip = tip; Left = left; Right = right; }
    }

    internal static int PlacePressureArrows(Vector2 start, Vector2 end, Vector2 ownedCenter, Rect viewport,
        float scale, float phase, bool reduceMotion, ReadOnlySpan<(Vector2 Start, Vector2 End)> outline,
        Span<PressureArrow> arrows)
    {
        Vector2 line = end - start;
        float width = line.magnitude;
        if (width < 20 * scale) return 0;

        Vector2 midpoint = (start + end) * .5f;
        Vector2 tangent = line / width;
        Vector2 inward = new(-tangent.y, tangent.x);
        float depth = Vector2.Dot(ownedCenter - midpoint, inward);
        if (depth < 0) inward = -inward;
        int count = width >= 32 * scale ? 3 : 2;
        float spacing = 12 * scale;
        float first = (width - spacing * (count - 1)) * .5f;
        Span<Vector2> anchors = stackalloc Vector2[3];
        float maxReach = 16 * scale;

        for (int i = 0; i < count; i++)
        {
            float offset = first + spacing * i;
            if (!TryFindOutlinePoint(start, tangent, offset, outline, out Vector2 anchor) || !viewport.Contains(anchor)) return 0;
            anchors[i] = anchor;
            maxReach = Mathf.Min(maxReach, Vector2.Dot(ownedCenter - anchor, inward) * .76f);
        }
        if (maxReach < 9 * scale) return 0;

        // 곡선 위 시작점은 고정하고, 모든 화살표의 길이를 같은 박자로 바꿉니다.
        float growth = reduceMotion ? .84f : .82f + .18f * Mathf.Sin(phase * (2 * Mathf.PI));
        float reach = maxReach * growth;
        float tailOffset = 2.7f * scale;
        float headDepth = Mathf.Min(4.8f * scale, (reach - tailOffset) * .74f);
        Vector2 wings = tangent * (headDepth * .46f);
        for (int i = 0; i < count; i++)
        {
            Vector2 tail = anchors[i] + inward * tailOffset;
            Vector2 tip = anchors[i] + inward * reach;
            Vector2 basePoint = tip - inward * headDepth;
            arrows[i] = new PressureArrow(tail, tip, basePoint + wings, basePoint - wings);
        }
        return count;
    }

    private static bool TryFindOutlinePoint(Vector2 start, Vector2 tangent, float offset,
        ReadOnlySpan<(Vector2 Start, Vector2 End)> outline, out Vector2 point)
    {
        // 셀 변 방향의 간격을 유지하면서 실제 곡선 위의 점을 찾습니다.
        foreach (var stroke in outline)
        {
            float from = Vector2.Dot(stroke.Start - start, tangent);
            float to = Vector2.Dot(stroke.End - start, tangent);
            if (to - from < .001f || offset < from || offset > to) continue;
            point = Vector2.Lerp(stroke.Start, stroke.End, (offset - from) / (to - from));
            return true;
        }
        point = default;
        return false;
    }

    public int[] NeighborCells { get; }
    public int[] OwnedCells { get; }
    public IReadOnlyList<Stroke> Strokes { get; }

    private TacticalFrontlineGeometry(int[] neighborCells, int[] ownedCells, List<Stroke> strokes)
    {
        NeighborCells = neighborCells;
        OwnedCells = ownedCells;
        Strokes = strokes;
    }

    public static TacticalFrontlineGeometry Build(RegionGridSnapshot snapshot, int controlCell,
        IReadOnlyList<RegionBoundarySegment> boundary)
    {
        var neighbors = new int[boundary.Count];
        var owned = new int[boundary.Count];
        Array.Fill(neighbors, -1);
        Array.Fill(owned, -1);
        var strokes = new List<Stroke>(boundary.Count);
        if (controlCell < 0 || !snapshot.CapturedCells[controlCell]) return new(neighbors, owned, strokes);

        var definition = snapshot.Definition;
        var captured = new List<int>(snapshot.CapturedCellCount);
        for (int cell = 0; cell < snapshot.CapturedCells.Count; cell++)
            if (snapshot.CapturedCells[cell]) captured.Add(cell);
        var connected = new HashSet<int>(RegionGridConnectivity.RetainConnected(definition, captured, controlCell));
        float cellSize = (float)Math.Min(definition.Geometry.CellWidth, definition.Geometry.CellHeight);
        for (int i = 0; i < boundary.Count; i++)
        {
            var edge = boundary[i];
            Vector2 center = (edge.Start + edge.End) * .5f;
            Vector2 inset = edge.Inward * (cellSize * .25f);
            Vector2 inside = center + inset;
            Vector2 outside = center - inset;
            if (definition.TryGetCellIndex(new BattlefieldPoint(inside.x, inside.y), out int secured) &&
                connected.Contains(secured) &&
                definition.TryGetCellIndex(new BattlefieldPoint(outside.x, outside.y), out int next) &&
                definition.CapturableCells[next] && !snapshot.CapturedCells[next])
            {
                neighbors[i] = next;
                owned[i] = secured;
            }
        }

        // 기존 외곽선은 닫힌 경계마다 순서대로 나옵니다. 구멍과 고립된 경계를 서로 잇지 않습니다.
        float setback = cellSize * .42f;
        int first = 0;
        while (first < boundary.Count)
        {
            int last = first;
            while (last < boundary.Count - 1 && boundary[last].End != boundary[first].Start) last++;
            for (int i = first; i <= last; i++)
            {
                int cell = neighbors[i];
                if (cell < 0) continue;
                var edge = boundary[i];
                Vector2 direction = new Vector2(edge.Inward.y, -edge.Inward.x);
                int previous = i == first ? last : i - 1;
                int next = i == last ? first : i + 1;
                bool roundStart = IsTurn(previous, i);
                bool roundEnd = IsTurn(i, next);
                Vector2 start = roundStart ? edge.Start + direction * setback : edge.Start;
                Vector2 end = roundEnd ? edge.End - direction * setback : edge.End;
                if (roundStart)
                {
                    Vector2 inward = boundary[previous].Inward;
                    Vector2 from = edge.Start - new Vector2(inward.y, -inward.x) * setback;
                    AddCorner(from, edge.Start, start, previous, i);
                }
                strokes.Add(new Stroke(start, end, edge.Start, edge.End, cell, owned[i]));
            }
            first = last + 1;
        }
        return new TacticalFrontlineGeometry(neighbors, owned, strokes);

        bool IsTurn(int a, int b) => neighbors[a] >= 0 && neighbors[b] >= 0 &&
            boundary[a].End == boundary[b].Start && Math.Abs(Vector2.Dot(boundary[a].Inward, boundary[b].Inward)) < .5f;

        void AddCorner(Vector2 from, Vector2 corner, Vector2 to, int before, int after)
        {
            // 이차 베지어의 제어점은 실제 모서리입니다. 두 인접 변 안에서만 둥글립니다.
            Vector2 previous = from;
            for (int step = 1; step <= CornerSteps; step++)
            {
                float t = (float)step / CornerSteps;
                Vector2 point = Vector2.Lerp(Vector2.Lerp(from, corner, t), Vector2.Lerp(corner, to, t), t);
                int edge = step <= CornerSteps / 2 ? before : after;
                strokes.Add(new Stroke(previous, point, corner, corner, neighbors[edge], owned[edge]));
                previous = point;
            }
        }
    }
}
