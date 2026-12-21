using UnityEngine;
using UnityEngine.UI;

/// <summary>잠금, 재장전, 장착 가능 표시 등 작은 HUD 심볼을 그립니다.</summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class CombatHudSymbol : MaskableGraphic
{
    public enum Shape { Lock, Reload, SlotArrow, SkillPointer, UpgradeRank, Movement, EnhancedRounds }
    public Shape Symbol;
    [Range(.5f, 4)] public float Stroke = 1.8f;
    [Range(1, 3)] public int Rank = 1;
    private CombatSkillPicker.PointerMode _pointer;
    private Color _pointerAccent;
    private float _wheelPulse;
    private int _period, _fired;

    internal void SetEnhancedRounds(int period, int fired)
    {
        if (_period == period && _fired == fired) return;
        _period = period;
        _fired = fired;
        SetVerticesDirty();
    }

    internal void SetSkillPointer(CombatSkillPicker.PointerMode pointer, Color accent, float wheelPulse)
    {
        if (_pointer == pointer && _pointerAccent == accent && Mathf.Approximately(_wheelPulse, wheelPulse)) return;
        _pointer = pointer;
        _pointerAccent = accent;
        _wheelPulse = wheelPulse;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        var rect = GetPixelAdjustedRect();
        float size = Mathf.Min(rect.width, rect.height);
        Vector2 center = rect.center;
        if (Symbol == Shape.EnhancedRounds)
            DrawEnhancedRounds(mesh, center);
        else if (Symbol == Shape.Lock)
        {
            // Body outline plus a curved shackle; no pin head or decorative glow.
            float half = size * .28f, bottom = -size * .36f, top = size * .05f;
            Line(mesh, center + new Vector2(-half, bottom), center + new Vector2(half, bottom));
            Line(mesh, center + new Vector2(half, bottom), center + new Vector2(half, top));
            Line(mesh, center + new Vector2(half, top), center + new Vector2(-half, top));
            Line(mesh, center + new Vector2(-half, top), center + new Vector2(-half, bottom));
            Arc(mesh, center + Vector2.up * size * .1f, size * .19f, 0, 180, 16);
            Line(mesh, center + new Vector2(-size * .19f, size * .1f), center + new Vector2(-size * .19f, top));
            Line(mesh, center + new Vector2(size * .19f, size * .1f), center + new Vector2(size * .19f, top));
            Line(mesh, center + new Vector2(0, -size * .12f), center + new Vector2(0, -size * .23f));
        }
        else if (Symbol == Shape.SlotArrow)
        {
            Triangle(mesh, center + Vector2.down * size * .36f,
                center + new Vector2(-size * .53f, size * .32f),
                center + new Vector2(size * .53f, size * .32f));
        }
        else if (Symbol == Shape.SkillPointer)
            DrawSkillPointer(mesh, new Vector2(rect.xMin, rect.yMax));
        else if (Symbol == Shape.UpgradeRank)
        {
            int count = Mathf.Clamp(Rank, 1, 3);
            float halfWidth = rect.width * .27f;
            float step = rect.height / (count + 1);
            for (int i = 0; i < count; i++)
            {
                var at = new Vector2(center.x, rect.yMin + (i + 1) * step - 1f);
                Vector2 tip = at + Vector2.up * 2.8f;
                Line(mesh, at + Vector2.left * halfWidth, tip);
                Line(mesh, tip, at + Vector2.right * halfWidth);
            }
        }
        else if (Symbol == Shape.Movement)
        {
            // 이동 효과의 진행 방향과 속도를 가로선으로 표시합니다.
            float unit = size * .1f;
            Vector2 tip = center + Vector2.right * 3.2f * unit;
            Vector2 back = center + Vector2.right * .9f * unit;
            Line(mesh, back + Vector2.up * 2.2f * unit, tip);
            Line(mesh, tip, back + Vector2.down * 2.2f * unit);
            Line(mesh, center + Vector2.left * 3.3f * unit, tip);
            Line(mesh, center + new Vector2(-2.2f, 1.65f) * unit, center + Vector2.up * 1.65f * unit);
            Line(mesh, center + new Vector2(-2.2f, -1.65f) * unit, center + Vector2.down * 1.65f * unit);
        }
        else
        {
            for (int i = 0; i < 2; i++)
            {
                float end = 20 + 180 * i;
                Arc(mesh, center, size * .32f, end + 132, end, 28);
                Vector2 point = center + Direction(end) * (size * .32f);
                Vector2 tangent = new(Mathf.Sin(end * Mathf.Deg2Rad), -Mathf.Cos(end * Mathf.Deg2Rad));
                Vector2 normal = new(-tangent.y, tangent.x);
                Triangle(mesh, point + tangent * size * .065f, point - tangent * size * .08f + normal * size * .075f,
                    point - tangent * size * .08f - normal * size * .075f);
            }
        }
    }

    private void DrawSkillPointer(VertexHelper mesh, Vector2 tip)
    {
        Color shadow = new(.035f, .055f, .061f, .98f);
        Triangle(mesh, tip, tip + new Vector2(1, -16), tip + new Vector2(12, -9), shadow);
        Triangle(mesh, tip + new Vector2(1, -2), tip + new Vector2(2, -13), tip + new Vector2(10, -9), color);

        Block(13, -28, 33, -4, shadow);
        Edge(15, -26, 31, -26);
        Edge(31, -26, 31, -6);
        Edge(31, -6, 15, -6);
        Edge(15, -6, 15, -26);
        Edge(15, -17, 31, -17);
        Edge(23, -6, 23, -17);
        if (_pointer is CombatSkillPicker.PointerMode.Open or CombatSkillPicker.PointerMode.Choose)
            Block(17, -15, 21, -8, _pointerAccent);
        if (_pointer is CombatSkillPicker.PointerMode.Browse or CombatSkillPicker.PointerMode.Choose)
        {
            float width = 1.25f + _wheelPulse;
            Block(23 - width, -14f - _wheelPulse, 23 + width, -9f, Color.Lerp(color, _pointerAccent, _wheelPulse));
        }

        void Edge(float x, float y, float endX, float endY) =>
            Line(mesh, tip + new Vector2(x, y), tip + new Vector2(endX, endY), color, 1.25f);
        void Block(float xMin, float yMin, float xMax, float yMax, Color tint)
        {
            int start = mesh.currentVertCount;
            mesh.AddVert(tip + new Vector2(xMin, yMin), tint, Vector2.zero);
            mesh.AddVert(tip + new Vector2(xMin, yMax), tint, Vector2.zero);
            mesh.AddVert(tip + new Vector2(xMax, yMax), tint, Vector2.zero);
            mesh.AddVert(tip + new Vector2(xMax, yMin), tint, Vector2.zero);
            mesh.AddTriangle(start, start + 1, start + 2);
            mesh.AddTriangle(start, start + 2, start + 3);
        }
    }
    // 일반 사격은 왼쪽부터 채웁니다. 마지막 탄은 크기와 탄두 모양으로 구분하고 발사 직전에 금색으로 밝힙니다.
    private void DrawEnhancedRounds(VertexHelper mesh, Vector2 center)
    {
        for (int i = 0; i < _period; i++)
        {
            bool last = i == _period - 1;
            bool lit = last ? _fired == i : i < _fired;
            var p = center + Vector2.right * ((i - (_period - 1) * .5f) * 18f);
            float w = last ? 5 : 4;
            float h = last ? 6 : 4;
            Color body = lit ? last ? color : new Color32(242, 225, 175, 255) : new Color32(88, 103, 105, 255);
            Color tip = last ? lit ? Color.white : new Color32(183, 148, 77, 255) : body;
            Line(mesh, p + Vector2.down * h, p + Vector2.up * h, body, 2 * w);
            Triangle(mesh, p + new Vector2(-w, h), p + new Vector2(0, h + w), p + new Vector2(w, h), tip);
            Line(mesh, p + new Vector2(-w, -h - 3), p + new Vector2(w, -h - 3), body, 2);
        }
    }

    private static Vector2 Direction(float angle) => new(Mathf.Cos(angle * Mathf.Deg2Rad), Mathf.Sin(angle * Mathf.Deg2Rad));
    private void Arc(VertexHelper mesh, Vector2 center, float radius, float from, float to, int steps)
    {
        for (int i = 0; i < steps; i++)
            Line(mesh, center + Direction(Mathf.Lerp(from, to, (float)i / steps)) * radius,
                center + Direction(Mathf.Lerp(from, to, (float)(i + 1) / steps)) * radius);
    }
    private void Line(VertexHelper mesh, Vector2 from, Vector2 to) => Line(mesh, from, to, color, Stroke);

    private static void Line(VertexHelper mesh, Vector2 from, Vector2 to, Color tint, float stroke)
    {
        Vector2 direction = to - from;
        if (direction.sqrMagnitude < .00001f) return;
        Vector2 side = new Vector2(-direction.y, direction.x).normalized * (stroke * .5f);
        int at = mesh.currentVertCount;
        mesh.AddVert(from - side, tint, Vector2.zero); mesh.AddVert(from + side, tint, Vector2.zero);
        mesh.AddVert(to + side, tint, Vector2.zero); mesh.AddVert(to - side, tint, Vector2.zero);
        mesh.AddTriangle(at, at + 1, at + 2); mesh.AddTriangle(at, at + 2, at + 3);
    }
    private void Triangle(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c) => Triangle(mesh, a, b, c, color);

    private static void Triangle(VertexHelper mesh, Vector2 a, Vector2 b, Vector2 c, Color tint)
    {
        int at = mesh.currentVertCount;
        mesh.AddVert(a, tint, Vector2.zero); mesh.AddVert(b, tint, Vector2.zero); mesh.AddVert(c, tint, Vector2.zero);
        mesh.AddTriangle(at, at + 1, at + 2);
    }
}
