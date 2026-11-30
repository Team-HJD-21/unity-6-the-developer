using UnityEngine;
using UnityEngine.UI;

/// <summary>조준점과 반지름을 기준으로 원형 시야와 명암을 표시합니다.</summary>
[RequireComponent(typeof(CanvasRenderer))]
public sealed class CombatPrecisionScope : Graphic
{
    // Stage 1 ControlUnit STATION1의 표시 영역은 약 984px / 40 PPU × 0.5입니다.
    internal const float WorldDiameter = 12.3f;
    internal const float OutsideOpacity = .84f;
    private const float RecoilExpansion = .12f;
    private static readonly int ScopeRadius = Shader.PropertyToID("_ScopeRadius");
    private static readonly int GradientWidth = Shader.PropertyToID("_GradientWidth");
    private static readonly int OpeningFront = Shader.PropertyToID("_OpeningFront");
    private static readonly int OpeningProgress = Shader.PropertyToID("_OpeningProgress");
    private static readonly int ShotPulse = Shader.PropertyToID("_ShotPulse");
    private Vector2 _center;
    private float _screenDiameter, _recoil, _opening, _shotPulse;
    private Material _scopeMaterial;

    public CombatPrecisionScope() => useLegacyMeshGeneration = false;

    protected override void Awake()
    {
        base.Awake();
        var shader = Resources.Load<Shader>("CombatPrecisionScope");
        if (shader == null) return;
        _scopeMaterial = new Material(shader);
        material = _scopeMaterial;
    }

    internal void Present(Vector2 center, float screenDiameter, float recoil, float opening, float shotPulse)
    {
        if (_center == center && Mathf.Approximately(_screenDiameter, screenDiameter) &&
            Mathf.Approximately(_recoil, recoil) && Mathf.Approximately(_opening, opening) &&
            Mathf.Approximately(_shotPulse, shotPulse)) return;
        _center = center;
        _screenDiameter = screenDiameter;
        _recoil = recoil;
        _opening = opening;
        _shotPulse = shotPulse;
        SetVerticesDirty();
    }

    protected override void OnPopulateMesh(VertexHelper vertices)
    {
        vertices.Clear();
        Rect rect = rectTransform.rect;
        float shortSide = Mathf.Min(rect.width, rect.height);
        if (shortSide <= 0 || _scopeMaterial == null) return;

        float diameter = _screenDiameter > 0f ? _screenDiameter / canvas.scaleFactor : shortSide * .32f;
        float radius = diameter * .5f * (1f + RecoilExpansion * _recoil);
        float gradientWidth = shortSide * .53f;
        Vector2 farCorner = new(Mathf.Max(Mathf.Abs(rect.xMin - _center.x), Mathf.Abs(rect.xMax - _center.x)),
            Mathf.Max(Mathf.Abs(rect.yMin - _center.y), Mathf.Abs(rect.yMax - _center.y)));
        float startingFront = Mathf.Max(0f, farCorner.magnitude - radius);
        _scopeMaterial.SetFloat(ScopeRadius, radius);
        _scopeMaterial.SetFloat(GradientWidth, gradientWidth);
        _scopeMaterial.SetFloat(OpeningFront, Mathf.SmoothStep(startingFront, -gradientWidth * .4f, _opening));
        _scopeMaterial.SetFloat(OpeningProgress, _opening);
        _scopeMaterial.SetFloat(ShotPulse, _shotPulse);

        AddCorner(vertices, rect.min);
        AddCorner(vertices, new Vector2(rect.xMin, rect.yMax));
        AddCorner(vertices, rect.max);
        AddCorner(vertices, new Vector2(rect.xMax, rect.yMin));
        vertices.AddTriangle(0, 1, 2);
        vertices.AddTriangle(0, 2, 3);
    }

    private void AddCorner(VertexHelper vertices, Vector2 point) =>
        vertices.AddVert(point, color, point - _center);

    protected override void OnDestroy()
    {
        if (_scopeMaterial != null) Destroy(_scopeMaterial);
        base.OnDestroy();
    }
}
