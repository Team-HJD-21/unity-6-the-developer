// 일반 Field의 잠금·점유 경계를 지도와 같은 월드 좌표로 지형 위에 표시합니다.
// 확정 경계와 표시용 거리장을 분리하며 점유·전투·네트워크 상태를 변경하지 않습니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

[DisallowMultipleComponent]
public sealed class FieldTerritoryRenderer : MonoBehaviour
{
    public const string SortingLayerName = "Territory";
    private TacticalCommandController _owner;
    private GameObject _surface;
    private MeshRenderer _renderer;
    private Mesh _mesh;
    private Material _material;
    private RegionGridSnapshot _snapshot;
    private float _innerWidth, _outerWidth, _lockWidth;
    private Texture2D _expansionTexture;
    private int _textureVersion = -1, _meshVersion = -1;
    private bool _meshExpansion;
    public TerritoryExpansionState Presentation { get; } = new();
    public Texture2D ExpansionTexture => _expansionTexture;
    public MeshRenderer SurfaceRenderer => _renderer;
    public RegionGridSnapshot Snapshot => _snapshot;
    public IReadOnlyList<RegionBoundarySegment> BoundarySegments { get; private set; } = Array.Empty<RegionBoundarySegment>();
    public IReadOnlyList<RegionBoundarySegment> UnlockBoundarySegments { get; private set; } = Array.Empty<RegionBoundarySegment>();

    /// <summary>TacticalCommandController.Awake에서 한 번 연결합니다. HUD와 함께 생성·해제됩니다.</summary>
    public static FieldTerritoryRenderer Attach(TacticalCommandController owner)
    {
        if (owner == null) throw new ArgumentNullException(nameof(owner));
        var view = owner.GetComponent<FieldTerritoryRenderer>();
        if (view == null) view = owner.gameObject.AddComponent<FieldTerritoryRenderer>();
        view._owner = owner;
        return view;
    }

    public TerritoryExpansionState.Receipt Present(RegionGridSnapshot snapshot, double now)
    {
        var style = _owner != null ? _owner.Style : null;
        if (style != null)
        {
            Presentation.SweepSeconds = style.CaptureSweepSeconds; Presentation.HoldSeconds = style.CaptureGlowSeconds;
            Presentation.SettleSeconds = style.CaptureSettleSeconds; Presentation.LossSeconds = style.CaptureLossSeconds;
            Presentation.MergeSeconds = style.CaptureMergeSeconds;
        }
        return Presentation.Accept(snapshot, now);
    }

    private void LateUpdate()
    {
        double now = Time.unscaledTimeAsDouble;
        Presentation.Tick(now);
        var snapshot = Presentation.Snapshot;
        bool expanding = Presentation.Animating(now);
        // 숨김/지도 중에도 timeline과 Texture를 갱신하여 복귀 때 과거 점유를 재생하지 않습니다.
        if (snapshot == null)
        {
            if (_renderer != null) _renderer.enabled = false;
            _snapshot = null;
            BoundarySegments = UnlockBoundarySegments = Array.Empty<RegionBoundarySegment>();
            RefreshExpansionTexture();
            return;
        }
        if (_surface == null && !CreateSurface()) return;
        RefreshExpansionTexture();

        // 작은 셀에서도 안팎 띠가 반대편 경계를 넘지 않도록 폭을 제한합니다.
        var grid = snapshot.Definition.Geometry;
        float limit = (float)Math.Min(grid.CellWidth, grid.CellHeight) * .45f;
        float inner = Mathf.Min(limit, Mathf.Max(.001f, _material.GetFloat("_InnerWidth")));
        float outer = Mathf.Min(limit, Mathf.Max(.001f, _material.GetFloat("_OuterWidth")));
        float lockWidth = Mathf.Min(limit, Mathf.Max(.001f, _material.GetFloat("_LockWidth")));
        Presentation.BandWidth = Mathf.Max(inner, outer);
        if (_snapshot == null || _snapshot.MatchId != snapshot.MatchId || _snapshot.GridId != snapshot.GridId ||
            _snapshot.Revision != snapshot.Revision || !ReferenceEquals(_snapshot.Definition, snapshot.Definition) ||
            !Mathf.Approximately(inner, _innerWidth) || !Mathf.Approximately(outer, _outerWidth) ||
            !Mathf.Approximately(lockWidth, _lockWidth) ||
            _meshExpansion != expanding || _meshVersion != Presentation.Version)
        {
            BoundarySegments = RegionBoundaryGeometry.Build(snapshot);
            UnlockBoundarySegments = RegionBoundaryGeometry.BuildUnlockBoundary(snapshot);
            RebuildMesh(BoundarySegments, UnlockBoundarySegments, inner, outer, lockWidth, (float)grid.OriginZ, expanding);
            _snapshot = snapshot;
            _innerWidth = inner;
            _outerWidth = outer;
            _lockWidth = lockWidth;
            _meshVersion = Presentation.Version; _meshExpansion = expanding;
        }
        _material.SetFloat("_BoundaryBlend", expanding ? Presentation.Blend(now) : 1);
        _material.SetFloat("_ExpansionTravel", Presentation.Travel(now));
        _material.SetFloat("_ExpansionLoss", Presentation.IsLoss ? 1 : 0);
        _material.SetFloat("_ExpansionGlow", Presentation.Glow(now));
        _material.SetFloat("_ExpansionCarryFade", Presentation.CarryFade(now));
        _material.SetFloat("_WaveWidth", Mathf.Max(.001f, Mathf.Min(limit, Mathf.Max(inner, outer))));
        if (_owner != null && _owner.Style != null)
        {
            _material.SetColor("_ExpansionColor", _owner.Style.CaptureGlow);
            if (_owner.Style.Common != null) _material.SetColor("_LockTint", _owner.Style.Common.Power);
        }
        if (_expansionTexture != null) _material.SetVector("_ExpansionPixelSize", new Vector4(
            Presentation.Bounds.width / _expansionTexture.width, Presentation.Bounds.height / _expansionTexture.height, inner, outer));
        bool showLock = _owner != null && _owner.ShowFieldTerritory(false);
        bool visible = _owner != null && _owner.isActiveAndEnabled && _owner.Source != null &&
            _owner.Source.HasFieldActor && _owner.Source.LocalPlayer != null && _owner.Source.LocalPlayer.curHp > 0 &&
            !_owner.IsOpen && !_owner.IsTransitioning && CameraManager.Current?.HasOverride != true &&
            !HudPresentationVisibility.IsSuppressed && _owner.ShowFieldTerritory(expanding) &&
            (BoundarySegments.Count > 0 || expanding || showLock && UnlockBoundarySegments.Count > 0);
        if (visible)
        {
            Vector2 position = _owner.PlayerPosition;
            float far = _owner.LimitBoundarySight(_material.GetFloat("_BoundaryFar"));
            float near = Mathf.Min(_material.GetFloat("_BoundaryNear"), far * .6f);
            _material.SetVector("_BoundaryViewer", new Vector4(position.x, position.y, near, far));
            _material.SetFloat("_ShowLock", showLock ? 1 : 0);
        }
        _renderer.enabled = visible;
    }

    private void RefreshExpansionTexture()
    {
        if (_textureVersion == Presentation.Version) return;
        _textureVersion = Presentation.Version;
        if (Presentation.Pixels == null)
        {
            if (_expansionTexture != null) Destroy(_expansionTexture);
            _expansionTexture = null;
            if (_material != null) _material.SetTexture("_ExpansionField", Texture2D.blackTexture);
            return;
        }
        if (_expansionTexture == null || _expansionTexture.width != Presentation.Width || _expansionTexture.height != Presentation.Height)
        {
            if (_expansionTexture != null) Destroy(_expansionTexture);
            var format = SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat) ? TextureFormat.RGBAFloat : TextureFormat.RGBAHalf;
            bool halfOverflow = format == TextureFormat.RGBAHalf &&
                (Presentation.MaximumArrival > 55000 || (Presentation.Bounds.width + Presentation.Bounds.height) * 2 > 55000);
            if (!SystemInfo.SupportsTextureFormat(format) || halfOverflow)
            { Presentation.Reset(Presentation.Snapshot); _expansionTexture = null; return; }
            _expansionTexture = new Texture2D(Presentation.Width, Presentation.Height, format, false, true)
            { name = "Territory display distances (local)", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        }
        _expansionTexture.SetPixels(Presentation.Pixels); _expansionTexture.Apply(false, false);
        if (_material != null) _material.SetTexture("_ExpansionField", _expansionTexture);
    }

    private bool CreateSurface()
    {
        var source = Resources.Load<Material>("Core/FieldTerritory");
        if (source == null || SortingLayer.NameToID(SortingLayerName) == 0)
        {
            Debug.LogError("Field territory requires Core/FieldTerritory and the Territory Sorting Layer.", this);
            enabled = false;
            return false;
        }
        if (_mesh != null) Destroy(_mesh);
        if (_material != null) Destroy(_material);
        _material = new Material(source) { name = "Field territory (runtime)" };
        _mesh = new Mesh { name = "Captured cell boundary (world XY)" };
        // Canvas 자식으로 만들면 화면 배율이 월드 좌표를 바꾸므로 별도 Scene 루트에 둡니다.
        _surface = new GameObject("Field territory ground");
        SceneManager.MoveGameObjectToScene(_surface, gameObject.scene);
        _surface.AddComponent<MeshFilter>().sharedMesh = _mesh;
        _renderer = _surface.AddComponent<MeshRenderer>();
        _renderer.sharedMaterial = _material;
        _renderer.sortingLayerName = SortingLayerName;
        _renderer.sortingOrder = 0;
        _renderer.shadowCastingMode = ShadowCastingMode.Off;
        _renderer.receiveShadows = false;
        _renderer.lightProbeUsage = LightProbeUsage.Off;
        _renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        _snapshot = null;
        _textureVersion = -1;
        return true;
    }

    private void RebuildMesh(IReadOnlyList<RegionBoundarySegment> edges, IReadOnlyList<RegionBoundarySegment> unlockEdges,
        float inner, float outer, float lockWidth, float z, bool expansion)
    {
        int edgeCount = edges.Count + unlockEdges.Count;
        var vertices = new List<Vector3>(edgeCount * 8);
        var uv = new List<Vector4>(edgeCount * 8);
        var triangles = new List<int>(edgeCount * 12);
        int first = 0;
        while (first < edges.Count)
        {
            int last = first;
            float length = 0;
            do
            {
                length += Vector2.Distance(edges[last].Start, edges[last].End);
                if (edges[last].End == edges[first].Start) break;
                last++;
            } while (last < edges.Count);

            // 닫힌 경계에 정수 개의 빛을 배치해 시작/끝 연결부에서도 흐름이 끊기지 않습니다.
            float repeats = Mathf.Max(1, Mathf.Round(length / 24));
            float distance = 0;
            for (int i = first; i <= last; i++)
            {
                var edge = edges[i];
                var previous = edges[i == first ? last : i - 1];
                var next = edges[i == last ? first : i + 1];
                Vector2 a = CornerOffset(previous.Inward, edge.Inward);
                Vector2 b = CornerOffset(edge.Inward, next.Inward);
                float endDistance = distance + Vector2.Distance(edge.Start, edge.End);
                float from = distance / length * repeats, to = endDistance / length * repeats;
                AddStrip(edge, a * inner, b * inner, 1, from, to, 0);
                AddStrip(edge, -a * outer, -b * outer, -1, from, to, 0);
                distance = endDistance;
            }
            first = last + 1;
        }
        foreach (var edge in unlockEdges)
        {
            // 월드 축 기준으로 같은 직선 위 대시 위상을 이어 붙입니다.
            bool horizontal = edge.Start.y == edge.End.y;
            float from = horizontal ? edge.Start.x : edge.Start.y;
            float to = horizontal ? edge.End.x : edge.End.y;
            Vector2 offset = edge.Inward * lockWidth;
            AddStrip(edge, offset, offset, 1, from, to, 2);
            AddStrip(edge, -offset, -offset, -1, from, to, 2);
        }
        if (expansion)
        {
            var area = Presentation.Bounds; int index = vertices.Count;
            vertices.Add(new Vector3(area.xMin, area.yMin, z)); vertices.Add(new Vector3(area.xMax, area.yMin, z));
            vertices.Add(new Vector3(area.xMax, area.yMax, z)); vertices.Add(new Vector3(area.xMin, area.yMax, z));
            uv.Add(new Vector4(0, 0, 1, 0)); uv.Add(new Vector4(1, 0, 1, 0));
            uv.Add(new Vector4(1, 1, 1, 0)); uv.Add(new Vector4(0, 1, 1, 0));
            triangles.Add(index); triangles.Add(index + 1); triangles.Add(index + 2);
            triangles.Add(index); triangles.Add(index + 2); triangles.Add(index + 3);
        }
        _mesh.Clear();
        _mesh.indexFormat = vertices.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
        _mesh.SetVertices(vertices);
        _mesh.SetUVs(0, uv);
        _mesh.SetTriangles(triangles, 0);
        _mesh.RecalculateBounds();

        void AddStrip(RegionBoundarySegment edge, Vector2 offsetA, Vector2 offsetB, float side, float from, float to, float mode)
        {
            int index = vertices.Count;
            vertices.Add(new Vector3(edge.Start.x, edge.Start.y, z));
            vertices.Add(new Vector3(edge.End.x, edge.End.y, z));
            vertices.Add(new Vector3(edge.End.x + offsetB.x, edge.End.y + offsetB.y, z));
            vertices.Add(new Vector3(edge.Start.x + offsetA.x, edge.Start.y + offsetA.y, z));
            uv.Add(new Vector4(0, from, mode, 0)); uv.Add(new Vector4(0, to, mode, 0));
            uv.Add(new Vector4(side, to, mode, 0)); uv.Add(new Vector4(side, from, mode, 0));
            triangles.Add(index); triangles.Add(index + 1); triangles.Add(index + 2);
            triangles.Add(index); triangles.Add(index + 2); triangles.Add(index + 3);
        }
    }

    private static Vector2 CornerOffset(Vector2 incoming, Vector2 outgoing)
    {
        // 직각으로 꺾이는 셀 경계를 연결하며 확정된 중심선의 좌표는 유지합니다.
        return (incoming + outgoing) / Mathf.Max(.001f, 1 + Vector2.Dot(incoming, outgoing));
    }

    private void OnDisable() { if (_renderer != null) _renderer.enabled = false; }
    private void OnDestroy()
    {
        if (_surface != null) Destroy(_surface);
        if (_mesh != null) Destroy(_mesh);
        if (_material != null) Destroy(_material);
        if (_expansionTexture != null) Destroy(_expansionTexture);
    }
}
