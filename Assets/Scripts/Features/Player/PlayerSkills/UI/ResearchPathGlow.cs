using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

public sealed class ResearchPathGlow : MaskableGraphic
{
    private readonly List<(Vector2 start, Vector2 end, float incoming)> _paths = new();

    private static readonly int Travel = Shader.PropertyToID("_Travel");
    private Material _flow;
    private Vector2 _source;
    private float _started;

    protected override void Awake()
    {
        base.Awake();
        _flow = new Material(Resources.Load<Shader>("SkillMenuArt/ResearchPathFlow"));
        material = _flow;
    }

    protected override void OnDestroy()
    {
        base.OnDestroy();
        if (_flow != null) Destroy(_flow);
    }

    private void Update()
    {
        _flow.SetFloat(Travel, (Time.unscaledTime - _started) * 460f);
    }

    internal void BeginPaths(Vector2 source)
    {
        if (_source != source || _paths.Count == 0)
        {
            _source = source;
            _started = Time.unscaledTime;
            _flow.SetFloat(Travel, 0);
        }
        _paths.Clear();
        SetVerticesDirty();
    }

    internal void AddPath(Vector2 start, Vector2 end, float incoming = 0)
    {
        if (start != end) _paths.Add((start, end, incoming));
    }

    private readonly List<float> _xs = new(), _ys = new();
    private static readonly float[] Samples = { -15, -10, -6, -3, -1, 0, 1, 3, 6, 10, 15 };
    private static readonly Color32 Hot = new(255, 248, 183, 255);

    private void Sample(Vector2 p)
    {
        foreach (float offset in Samples)
        {
            _xs.Add(p.x + offset);
            _ys.Add(p.y + offset);
        }
    }

    private float Distance(Vector2 p, out float incoming)
    {
        float best = 225;
        incoming = 0;
        foreach (var line in _paths)
        {
            var nearest = Vector2.Max(Vector2.Min(line.start, line.end), Vector2.Min(p, Vector2.Max(line.start, line.end)));
            float sqr = (nearest - p).sqrMagnitude;
            if (sqr >= best) continue;
            best = sqr;
            incoming = line.incoming;
        }
        return Mathf.Sqrt(best);
    }

    private static Color32 Shade(float d)
    {
        float a = Mathf.Exp(-d * d / 48);
        return Color.Lerp(new Color(1, .61f, .12f, a * .88f), Hot, 1 - Mathf.SmoothStep(0, 1, (d - 1) / 4));
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear();
        _xs.Clear();
        _ys.Clear();
        foreach (var path in _paths)
        {
            Sample(path.start);
            Sample(path.end);
        }
        _xs.Sort();
        _ys.Sort();
        Vector2 origin = new Vector2(rectTransform.rect.xMin, rectTransform.rect.yMax);
        Vector2 Local(Vector2 p) => origin + new Vector2(p.x, -p.y);
        void Vertex(float x, float y, float incoming)
        {
            var point = new Vector2(x, y);
            Vector2 delta = point - _source;
            float distance = Mathf.Max(0, Mathf.Abs(delta.x) + Mathf.Abs(delta.y) - 88);
            float travel = incoming > 0 ? Mathf.Max(0, incoming - distance) : distance; // 선행 경로는 선택 노드로 들어오고 후속 경로는 바깥으로 흐름
            mesh.AddVert(Local(point), Shade(Distance(point, out _)), new Vector2(travel, 0));
        }

        // 꺾임과 분기는 가장 가까운 선까지의 거리로 한 번만 칠한다.
        for (int x = 1; x < _xs.Count; x++)
        {
            float l = _xs[x - 1], r = _xs[x];
            if (l == r) continue;
            for (int y = 1; y < _ys.Count; y++)
            {
                float t = _ys[y - 1], b = _ys[y];
                if (t == b || Distance(new Vector2((l + r) * .5f, (t + b) * .5f), out float incoming) >= 15) continue;
                int i = mesh.currentVertCount;
                Vertex(l, t, incoming);
                Vertex(r, t, incoming);
                Vertex(r, b, incoming);
                Vertex(l, b, incoming);
                mesh.AddTriangle(i, i + 1, i + 2);
                mesh.AddTriangle(i, i + 2, i + 3);
            }
        }
    }
}
