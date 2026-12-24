// 일반 Field의 잠금·해금·점유 경계를 지도와 같은 월드 좌표로 지형 위에 표시합니다.
// 확정 경계와 표시용 거리장을 분리하며 점유·전투·네트워크 상태를 변경하지 않습니다.
using System;
using System.Collections.Generic;
using Map;
using UnityEngine.Tilemaps;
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
    internal Texture2D LandMask { get; private set; }
    internal Vector4 LandBounds { get; private set; }

    private readonly List<RegionBoundarySegment> _shore = new();
    internal readonly List<(RegionBoundarySegment Edge, TacticalPresentationRules.CellState State)> ShoreLines = new();

    private readonly Dictionary<RegionBoundarySegment, (Vector2 Start, Vector2 End)> _shoreJoins = new();
    private RegionOutlineSettings _outlineSettings;
    private RegionOutlineSettings _defaultOutlineSettings;
    private RegionOutlineProfileOverride _outlineOverride;

    private RegionOutlineSettings ActiveOutlineSettings =>
        _outlineOverride && _outlineOverride.Profile ? _outlineOverride.Profile : _defaultOutlineSettings;
    internal bool ShowShoreline => !_outlineSettings || _outlineSettings.ShowShoreline;
    internal bool ShowFacilities => !_outlineSettings || _outlineSettings.ShowFacilities;
    internal float OutlineWidth(bool shoreline) => _outlineSettings ? _outlineSettings.Width(shoreline) : .36f;
    internal Vector2 OutlinePositionOffset(bool shoreline) => _outlineSettings ? _outlineSettings.Offset(shoreline) : Vector2.zero;
    internal float OutlineMapWidthMultiplier => _outlineSettings ? _outlineSettings.MapWidthMultiplier : 1f;
    internal float OutlineMapGlowWidth => _outlineSettings ? _outlineSettings.MapGlowWidth : 2.5f;
    internal float OutlineMapGlowOpacity => _outlineSettings ? _outlineSettings.MapGlowOpacity : .19f;

    internal Color OutlineColor(TacticalPresentationRules.CellState state)
    {
        if (state == TacticalPresentationRules.CellState.Captured)
            return _outlineSettings ? _outlineSettings.CapturedColor : new Color(.32f, .94f, .69f);
        if (state == TacticalPresentationRules.CellState.Available)
            return _outlineSettings ? _outlineSettings.AvailableColor : new Color(.35f, .78f, 1f);
        return _outlineSettings ? _outlineSettings.LockedColor : new Color(1f, .68f, .28f);
    }
    private int _outlineRevision;
    private Tilemap _shoreMap;
    private byte[] _shoreLand;

    private void TraceShore()
    {
        _shore.Clear();
        _shoreJoins.Clear();
        if (!_shoreMap || _shoreLand == null) return;
        var bounds = _shoreMap.cellBounds;
        int width = bounds.size.x;
        int height = bounds.size.y;
        var parent = _shoreMap.transform.parent;
        var waterNode = parent ? parent.Find("Field_Map_Water") ?? parent.Find("Initial_Overworld_Water") : null;
        var water = waterNode ? waterNode.GetComponent<Tilemap>() : null;
        bool upper = !_outlineSettings || _outlineSettings.UseUpperCliffSurface;
        float bankInset = _outlineSettings ? _outlineSettings.SouthBankInset : RegionOutlineSettings.DefaultSouthBankInset;
        Vector2Int up = Vector2Int.up, right = Vector2Int.right;

        bool Land(Vector2Int p) => p.x >= 0 && p.y >= 0 && p.x < width && p.y < height && _shoreLand[p.y * width + p.x] != 0;
        bool Wet(Vector2Int p)
        {
            if (!water) return false;
            var cell = bounds.min + new Vector3Int(p.x, p.y, 0);
            return water.HasTile(water.WorldToCell(_shoreMap.GetCellCenterWorld(cell)));
        }
        bool Surface(Vector2Int p) => Land(p) && !(upper && Land(p + up) && !Land(p - up) && Wet(p - up));
        float Bottom(Vector2Int p)
        {
            var below = p - up;
            return !Surface(below) && (Wet(below) || (Land(below) && Wet(below - up))) ? bankInset : 0f;
        }

        var rawEdges = new List<RegionBoundarySegment>();
        var starts = new Dictionary<Vector2, List<int>>();
        var ends = new Dictionary<Vector2, List<int>>();
        Vector2 origin = new Vector2(LandBounds.x, LandBounds.y);
        Vector2 step = new Vector2(LandBounds.z / width, LandBounds.w / height);
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            var p = new Vector2Int(x, y);
            if (!Surface(p)) continue;
            bool below = Surface(p - up), above = Surface(p + up);
            bool left = Surface(p - right), next = Surface(p + right);
            if (below && above && left && next && Surface(p - right - up) && Surface(p + right - up)) continue;

            float bottom = below ? 0f : Bottom(p);
            if (!below) Add(new Vector2(x, y + bottom), new Vector2(x + 1, y + bottom));
            if (!above) Add(new Vector2(x + 1, y + 1), new Vector2(x, y + 1));
            float leftBottom = left ? Bottom(p - right) : 1f;
            if (leftBottom > bottom) Add(new Vector2(x, y + leftBottom), new Vector2(x, y + bottom));
            float rightBottom = next ? Bottom(p + right) : 1f;
            if (rightBottom > bottom) Add(new Vector2(x + 1, y + bottom), new Vector2(x + 1, y + rightBottom));
        }

        float joinLimit = _outlineSettings ? _outlineSettings.CornerMiterLimit : 1.5f;
        Vector2 insetDistance = (_outlineSettings ? _outlineSettings.ShoreInset : Vector2.one * .22f) * step;
        var joins = new (Vector2 Start, Vector2 End)[rawEdges.Count];
        var cornerScales = new Dictionary<(Vector2 Point, Vector2 Join), Vector2>();
        for (int i = 0; i < rawEdges.Count; i++)
        {
            var edge = rawEdges[i];
            Vector2 startJoin = Join(edge, edge.Start, ends, true);
            Vector2 endJoin = Join(edge, edge.End, starts, false);
            joins[i] = (startJoin, endJoin);

            Vector2 delta = edge.End - edge.Start;
            Vector2 direction = delta.normalized;
            float startInset = Mathf.Max(0f, Vector2.Dot(startJoin * insetDistance, direction));
            float endInset = Mathf.Max(0f, Vector2.Dot(endJoin * insetDistance, -direction));
            float shrink = startInset + endInset;
            float budget = delta.magnitude * .75f;
            if (shrink <= budget) continue;

            // Keep a visible segment and apply each corner limit to both adjoining edges.
            float scale = budget / shrink;
            bool horizontal = delta.y == 0f;
            if (startInset > 0f) LimitCorner(edge.Start, startJoin, horizontal, scale);
            if (endInset > 0f) LimitCorner(edge.End, endJoin, horizontal, scale);
        }

        for (int i = 0; i < rawEdges.Count; i++)
        {
            var edge = rawEdges[i];
            var (startJoin, endJoin) = joins[i];
            var inset = new RegionBoundarySegment(
                InsetCorner(edge.Start, startJoin), InsetCorner(edge.End, endJoin));
            _shore.Add(inset);
            _shoreJoins[inset] = (startJoin, endJoin);
        }

        void LimitCorner(Vector2 point, Vector2 join, bool horizontal, float limit)
        {
            var key = (point, join);
            if (!cornerScales.TryGetValue(key, out var scale)) scale = Vector2.one;
            if (horizontal) scale.x = Mathf.Min(scale.x, limit);
            else scale.y = Mathf.Min(scale.y, limit);
            cornerScales[key] = scale;
        }

        Vector2 InsetCorner(Vector2 point, Vector2 join)
        {
            var inset = join * insetDistance;
            if (cornerScales.TryGetValue((point, join), out var scale)) inset *= scale;
            return point + inset;
        }

        Vector2 Join(RegionBoundarySegment edge, Vector2 point, Dictionary<Vector2, List<int>> lookup, bool before)
        {
            if (!lookup.TryGetValue(point, out var candidates)) return edge.Inward;
            Vector2 other = edge.Inward;
            float best = float.NegativeInfinity;
            foreach (int i in candidates)
            {
                Vector2 candidate = rawEdges[i].Inward;
                if (Vector2.Dot(edge.Inward, candidate) < -.99f) continue;
                float turn = edge.Inward.x * candidate.y - edge.Inward.y * candidate.x;
                if (before) turn = -turn;
                if (turn <= best) continue;
                best = turn;
                other = candidate;
            }
            return Vector2.ClampMagnitude(CornerOffset(edge.Inward, other), joinLimit);
        }

        void Add(Vector2 a, Vector2 b)
        {
            Vector2 start = origin + a * step;
            Vector2 end = origin + b * step;
            Index(starts, start);
            Index(ends, end);
            rawEdges.Add(new RegionBoundarySegment(start, end));
        }

        void Index(Dictionary<Vector2, List<int>> lookup, Vector2 point)
        {
            if (!lookup.TryGetValue(point, out var indices)) lookup[point] = indices = new List<int>(2);
            indices.Add(rawEdges.Count);
        }
    }

    internal readonly List<FacilityOutline> Facilities = new();

    private void FindFacilities()
    {
        var samples = new Dictionary<Sprite, Color32[]>();
        foreach (var root in gameObject.scene.GetRootGameObjects())
        {
            if (root.name == "Spaceship" && root.TryGetComponent<SpriteRenderer>(out var ship))
                Facilities.Add(new FacilityOutline(root.transform, new[] { ship }, samples));
            if (root.name != "Turret/CU") continue;
            var cu = root.transform.Find("ControlUnit");
            if (cu != null)
            {
                var parts = Array.FindAll(cu.GetComponentsInChildren<SpriteRenderer>(),
                    part => part.enabled && part.sprite && part.name.StartsWith("STATION", StringComparison.Ordinal));
                if (parts.Length > 0) Facilities.Add(new FacilityOutline(cu, parts, samples));
            }
            var turrets = root.transform.Find("Turrets");
            if (turrets == null) continue;
            foreach (var part in turrets.GetComponentsInChildren<SpriteRenderer>())
                if (part.name == "Base" && part.enabled && part.sprite)
                    Facilities.Add(new FacilityOutline(part.transform, new[] { part }, samples));
        }
    }

    private void RefreshShore(RegionGridSnapshot snapshot)
    {
        ShoreLines.Clear();
        var grid = snapshot.Definition.Geometry;
        foreach (var facility in Facilities) facility.State = StateAt(facility.Center);
        foreach (var edge in _shore)
        {
            var state = StateAt((edge.Start + edge.End) * .5f);
            if (state != TacticalPresentationRules.CellState.Unoccupied) ShoreLines.Add((edge, state));
        }

        TacticalPresentationRules.CellState StateAt(Vector2 point)
        {
            int x = (int)Math.Floor((point.x - grid.MinimumX) / grid.CellWidth);
            int y = (int)Math.Floor((point.y - grid.MinimumY) / grid.CellHeight);
            if (x < 0 || x >= grid.CellsX || y < 0 || y >= grid.CellsY) return TacticalPresentationRules.CellState.Unoccupied;
            return TacticalPresentationRules.Cell(snapshot, snapshot.Definition.GetCellIndex(x, y), null);
        }
    }

    private void BuildLandMask()
    {
        if (LandMask != null) return;
        foreach (var root in gameObject.scene.GetRootGameObjects())
        {
            if (root.name != "Core") continue;
            var node = root.transform.Find("Grid/Field_Map_Base") ?? root.transform.Find("Grid/Initial_Overworld_Base");
            if (node == null || !node.TryGetComponent<UnityEngine.Tilemaps.Tilemap>(out var map)) continue;
            var bounds = map.cellBounds;
            if (bounds.size.x <= 0 || bounds.size.y <= 0) continue;
            var min = map.CellToWorld(bounds.min);
            var span = map.CellToWorld(bounds.max) - min;
            if (span.x <= 0 || span.y <= 0) continue;
            var tiles = map.GetTilesBlock(bounds);
            var pixels = new byte[bounds.size.x * bounds.size.y];
            for (int i = 0; i < tiles.Length; i++)
                if (tiles[i] != null) pixels[i % pixels.Length] = 255;
            LandBounds = new Vector4(min.x, min.y, span.x, span.y);
            FindFacilities();
            _shoreMap = map;
            _shoreLand = pixels;
            _outlineOverride = map.GetComponent<RegionOutlineProfileOverride>();
            string sceneProfileKey = RegionOutlineSettings.SceneProfileKey(map.gameObject.scene);
            _defaultOutlineSettings = sceneProfileKey != null ? Resources.Load<RegionOutlineSettings>(sceneProfileKey) : null;
            if (!_defaultOutlineSettings)
                _defaultOutlineSettings = Resources.Load<RegionOutlineSettings>("RegionOutlineSettings");
            _outlineSettings = ActiveOutlineSettings;
            _outlineRevision = _outlineSettings ? _outlineSettings.Revision : 0;
            TraceShore();
            LandMask = new Texture2D(bounds.size.x, bounds.size.y, TextureFormat.R8, false, true)
            {
                name = "Territory land mask", filterMode = FilterMode.Point, wrapMode = TextureWrapMode.Clamp
            };
            LandMask.LoadRawTextureData(pixels);
            LandMask.Apply(false, true);
            return;
        }
    }

    private RegionGridSnapshot _snapshot;
    private float _innerWidth, _outerWidth, _lockWidth, _availableWidth;
    private Texture2D _expansionTexture;
    private int _textureVersion = -1, _meshVersion = -1;
    private bool _meshExpansion;
    public TerritoryExpansionState Presentation { get; } = new();
#if UNITY_EDITOR
    private TerritoryExpansionState _editorPreview;
    private bool _editorReducedMotion;
    private float? _editorFadeDistance;
    private TerritoryExpansionState RenderedPresentation => _editorPreview ?? Presentation;
    internal bool IsEditorPreviewing => _editorPreview != null;

    internal double SetEditorPreview(RegionGridSnapshot snapshot, bool reduceMotion, float? fadeDistance)
    {
        if (_editorPreview == null)
        {
            _editorPreview = new TerritoryExpansionState { BandWidth = Presentation.BandWidth };
            _meshVersion = _textureVersion = -1;
        }
        if (snapshot.Change.Kind == RegionChangeKind.Baseline) _editorPreview.Reset(null);
        _editorReducedMotion = reduceMotion;
        _editorFadeDistance = fadeDistance;
        PresentWithStyle(_editorPreview, snapshot, Time.unscaledTimeAsDouble);
        return _editorPreview.SweepEndsAt;
    }

    internal void ClearEditorPreview()
    {
        if (_editorPreview == null) return;
        _editorPreview = null;
        _meshVersion = _textureVersion = -1;
    }
#else
    private TerritoryExpansionState RenderedPresentation => Presentation;
#endif
    public RegionGridSnapshot DisplayedSnapshot => RenderedPresentation.Snapshot;
    public Texture2D ExpansionTexture => _expansionTexture;
    public MeshRenderer SurfaceRenderer => _renderer;
    public RegionGridSnapshot Snapshot => _snapshot;
    public IReadOnlyList<RegionBoundarySegment> BoundarySegments { get; private set; } = Array.Empty<RegionBoundarySegment>();
    public IReadOnlyList<RegionBoundarySegment> AvailableBoundarySegments { get; private set; } = Array.Empty<RegionBoundarySegment>();
    public IReadOnlyList<RegionBoundarySegment> LockedBoundarySegments { get; private set; } = Array.Empty<RegionBoundarySegment>();

    /// <summary>TacticalCommandController.Awake에서 한 번 연결합니다. HUD와 함께 생성·해제됩니다.</summary>
    public static FieldTerritoryRenderer Attach(TacticalCommandController owner)
    {
        if (owner == null) throw new ArgumentNullException(nameof(owner));
        var view = owner.GetComponent<FieldTerritoryRenderer>();
        if (view == null) view = owner.gameObject.AddComponent<FieldTerritoryRenderer>();
        view._owner = owner;
        view.BuildLandMask();
        return view;
    }

    public TerritoryExpansionState.Receipt Present(RegionGridSnapshot snapshot, double now)
        => PresentWithStyle(Presentation, snapshot, now);

    private TerritoryExpansionState.Receipt PresentWithStyle(TerritoryExpansionState presentation,
        RegionGridSnapshot snapshot, double now)
    {
        var style = _owner != null ? _owner.Style : null;
        if (style != null)
        {
            presentation.SweepSeconds = style.CaptureSweepSeconds; presentation.HoldSeconds = style.CaptureGlowSeconds;
            presentation.SettleSeconds = style.CaptureSettleSeconds; presentation.LossSeconds = style.CaptureLossSeconds;
            presentation.MergeSeconds = style.CaptureMergeSeconds;
        }
        return presentation.Accept(snapshot, now);
    }

    private void LateUpdate()
    {
        double now = Time.unscaledTimeAsDouble;
        var presentation = RenderedPresentation;
        presentation.Tick(now);
        var snapshot = presentation.Snapshot;
        bool changing = presentation.Animating(now);
        bool reduceMotion = _owner != null && _owner.ReduceHudMotion;
        bool showAccess = _owner != null && _owner.ShowFieldTerritory(false);
        bool showTerritory = _owner != null && _owner.ShowFieldTerritory(changing);
#if UNITY_EDITOR
        if (IsEditorPreviewing)
        {
            reduceMotion = _editorReducedMotion;
            showAccess = showTerritory = true;
        }
#endif
        // 숨김/지도 중에도 timeline과 Texture를 갱신하여 복귀 때 과거 점유를 재생하지 않습니다.
        if (snapshot == null)
        {
            if (_renderer != null) _renderer.enabled = false;
            ShoreLines.Clear();
            _snapshot = null;
            BoundarySegments = AvailableBoundarySegments = LockedBoundarySegments = Array.Empty<RegionBoundarySegment>();
            RefreshExpansionTexture(presentation);
            return;
        }
        if (_surface == null && !CreateSurface()) return;
        RefreshExpansionTexture(presentation);
        bool expanding = changing && !reduceMotion && _expansionTexture != null;

        var activeSettings = ActiveOutlineSettings;
        int activeRevision = activeSettings ? activeSettings.Revision : 0;
        bool outlineChanged = activeSettings != _outlineSettings || activeRevision != _outlineRevision;
        if (outlineChanged)
        {
            _outlineSettings = activeSettings;
            _outlineRevision = activeRevision;
            TraceShore();
        }
        var ground = _outlineSettings ? _outlineSettings.GroundBoundaries : null;
        // 작은 셀에서도 안팎 띠가 반대편 경계를 넘지 않도록 폭을 제한합니다.
        var grid = snapshot.Definition.Geometry;
        float limit = (float)Math.Min(grid.CellWidth, grid.CellHeight) * .45f;
        float inner = Mathf.Min(limit, Mathf.Max(.001f, ground?.CapturedInsideWidth ?? _material.GetFloat("_InnerWidth")));
        float outer = Mathf.Min(limit, Mathf.Max(.001f, ground?.CapturedOutsideWidth ?? _material.GetFloat("_OuterWidth")));
        float lockWidth = Mathf.Min(limit, Mathf.Max(.001f, ground?.LockedWidth ?? _material.GetFloat("_LockWidth")));
        float availableWidth = Mathf.Min(limit, Mathf.Max(.001f, ground?.AvailableWidth ?? _material.GetFloat("_AvailableWidth")));
        presentation.BandWidth = Mathf.Max(inner, outer);
        bool snapshotChanged = _snapshot == null || _snapshot.MatchId != snapshot.MatchId || _snapshot.GridId != snapshot.GridId ||
            _snapshot.Revision != snapshot.Revision || !ReferenceEquals(_snapshot.Definition, snapshot.Definition);
        if (snapshotChanged || outlineChanged) RefreshShore(snapshot);
        if (snapshotChanged)
        {
            BoundarySegments = RegionBoundaryGeometry.Build(snapshot);
            (AvailableBoundarySegments, LockedBoundarySegments) = RegionBoundaryGeometry.BuildAccessBoundaries(snapshot);
        }
        if (snapshotChanged || outlineChanged ||
            !Mathf.Approximately(inner, _innerWidth) || !Mathf.Approximately(outer, _outerWidth) ||
            !Mathf.Approximately(lockWidth, _lockWidth) ||
            !Mathf.Approximately(availableWidth, _availableWidth) ||
            _meshExpansion != expanding || _meshVersion != presentation.Version)
        {
            RebuildMesh(inner, outer, lockWidth, availableWidth, (float)grid.OriginZ, expanding, presentation.Bounds);
            _snapshot = snapshot;
            _innerWidth = inner;
            _outerWidth = outer;
            _lockWidth = lockWidth;
            _availableWidth = availableWidth;
            _meshVersion = presentation.Version; _meshExpansion = expanding;
        }
        if (_outlineSettings) _outlineSettings.ApplyEffects(_material);
        else if (outlineChanged)
        {
            _material.SetVector("_OutlineStroke", new Vector4(.34f, .78f, .23f, 2f));
            _material.SetVector("_OutlineSweep", new Vector4(.39f, .31f, 1.6f, .44f));
        }
        _material.SetFloat("_GroundOverride", ground != null ? 1f : 0f);
        ground?.Apply(_material);
        _material.SetColor("_OutlineCapturedColor", OutlineColor(TacticalPresentationRules.CellState.Captured));
        _material.SetColor("_OutlineAvailableColor", OutlineColor(TacticalPresentationRules.CellState.Available));
        _material.SetColor("_OutlineLockedColor", OutlineColor(TacticalPresentationRules.CellState.Locked));
        _material.SetFloat("_BoundaryBlend", expanding ? presentation.Blend(now) : 1);
        _material.SetFloat("_ExpansionTravel", presentation.Travel(now));
        _material.SetFloat("_ExpansionLoss", presentation.IsLoss ? 1 : 0);
        _material.SetFloat("_ExpansionGlow", presentation.Glow(now));
        _material.SetFloat("_ExpansionCarryFade", presentation.CarryFade(now));
        _material.SetFloat("_PreviousOutline", expanding ? presentation.PreviousOutline(now) : 0);
        _material.SetFloat("_BoundaryConfirm", expanding ? presentation.BoundaryConfirm(now) : 0);
        _material.SetFloat("_Motion", reduceMotion ? 0 : 1);
        _material.SetFloat("_WaveWidth", Mathf.Max(.001f, Mathf.Min((float)Math.Min(grid.CellWidth, grid.CellHeight) * .2f, inner)));
        _material.SetVector("_BattlefieldCells", new Vector4((float)grid.MinimumX, (float)grid.MinimumY,
            (float)grid.CellWidth, (float)grid.CellHeight));
        if (_owner != null && _owner.Style != null)
        {
            _material.SetColor("_ExpansionColor", _owner.Style.CaptureGlow);
            if (_owner.Style.Common != null) _material.SetColor("_LockTint", _owner.Style.Common.Power);
        }
        if (_expansionTexture != null) _material.SetVector("_ExpansionPixelSize", new Vector4(
            presentation.Bounds.width / _expansionTexture.width, presentation.Bounds.height / _expansionTexture.height, inner, outer));
        bool visible = _owner != null && _owner.isActiveAndEnabled && _owner.Source != null &&
            _owner.Source.HasFieldActor && _owner.Source.LocalPlayer != null && _owner.Source.LocalPlayer.curHp > 0 &&
            !_owner.IsOpen && !_owner.IsTransitioning && CameraManager.Current?.HasOverride != true &&
            !HudPresentationVisibility.IsSuppressed && showTerritory &&
            (BoundarySegments.Count > 0 || ShoreLines.Count > 0 || expanding ||
             showAccess && (AvailableBoundarySegments.Count > 0 || LockedBoundarySegments.Count > 0));
        if (visible)
        {
            Vector2 position = _owner.PlayerPosition;
            float far = _owner.LimitBoundarySight(_material.GetFloat("_BoundaryFar"));
#if UNITY_EDITOR
            if (IsEditorPreviewing && _editorFadeDistance.HasValue) far = Mathf.Min(far, _editorFadeDistance.Value);
#endif
            float near = Mathf.Min(_material.GetFloat("_BoundaryNear"), far * .6f);
            _material.SetVector("_BoundaryViewer", new Vector4(position.x, position.y, near, far));
            _material.SetFloat("_ShowAccess", showAccess ? 1 : 0);
        }
        _renderer.enabled = visible;
    }

    private void RefreshExpansionTexture(TerritoryExpansionState presentation)
    {
        if (_textureVersion == presentation.Version) return;
        _textureVersion = presentation.Version;
        if (presentation.Pixels == null)
        {
            if (_expansionTexture != null) Destroy(_expansionTexture);
            _expansionTexture = null;
            if (_material != null) _material.SetTexture("_ExpansionField", Texture2D.blackTexture);
            return;
        }
        if (_expansionTexture == null || _expansionTexture.width != presentation.Width || _expansionTexture.height != presentation.Height)
        {
            if (_expansionTexture != null) Destroy(_expansionTexture);
            var format = SystemInfo.SupportsTextureFormat(TextureFormat.RGBAFloat) ? TextureFormat.RGBAFloat : TextureFormat.RGBAHalf;
            bool halfOverflow = format == TextureFormat.RGBAHalf &&
                (presentation.MaximumArrival > 55000 || (presentation.Bounds.width + presentation.Bounds.height) * 2 > 55000);
            if (!SystemInfo.SupportsTextureFormat(format) || halfOverflow)
            { presentation.Reset(presentation.Snapshot); _expansionTexture = null; return; }
            _expansionTexture = new Texture2D(presentation.Width, presentation.Height, format, false, true)
            { name = "Territory display distances (local)", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
        }
        _expansionTexture.SetPixels(presentation.Pixels); _expansionTexture.Apply(false, false);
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
        if (LandMask != null)
        {
            _material.SetTexture("_LandMask", LandMask);
            _material.SetVector("_LandBounds", LandBounds);
        }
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

    private void RebuildMesh(float inner, float outer, float lockWidth, float availableWidth, float z, bool expansion, Rect expansionBounds)
    {
        var edges = BoundarySegments;
        var ground = _outlineSettings ? _outlineSettings.GroundBoundaries : null;
        Vector2 groundOffset = ground?.PositionOffset ?? Vector2.zero;
        int edgeCount = edges.Count + LockedBoundarySegments.Count + AvailableBoundarySegments.Count;
        var vertices = new List<Vector3>(edgeCount * 8);
        var uv = new List<Vector4>(edgeCount * 8);
        var triangles = new List<int>(edgeCount * 12);
        if (ShowFacilities) foreach (var facility in Facilities)
        {
            if (facility.State == TacticalPresentationRules.CellState.Unoccupied) continue;
            foreach (var edge in facility.Edges) AddOutline(edge, facility.State, false);
        }
        if (ShowShoreline) foreach (var (edge, state) in ShoreLines) AddOutline(edge, state, true);

        void AddOutline(RegionBoundarySegment edge, TacticalPresentationRules.CellState state, bool shoreline)
        {
            float mode = state == TacticalPresentationRules.CellState.Captured ? 4 :
                state == TacticalPresentationRules.CellState.Available ? 5 : 6;
            var normals = shoreline && _shoreJoins.TryGetValue(edge, out var joins) ? joins : (edge.Inward, edge.Inward);
            var offset = OutlinePositionOffset(shoreline);
            var translated = new RegionBoundarySegment(edge.Start + offset, edge.End + offset);
            Vector2 start = normals.Item1 * (OutlineWidth(shoreline) * .5f);
            Vector2 end = normals.Item2 * (OutlineWidth(shoreline) * .5f);
            AddStrip(translated, start, end, 1, 0, 1, mode);
            AddStrip(translated, -start, -end, -1, 0, 1, mode);
        }
        AddAccessStrips(LockedBoundarySegments, lockWidth, 2);
        AddAccessStrips(AvailableBoundarySegments, availableWidth, 3);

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
                var translated = new RegionBoundarySegment(edge.Start + groundOffset, edge.End + groundOffset);
                AddStrip(translated, a * inner, b * inner, 1, from, to, 0);
                AddStrip(translated, -a * outer, -b * outer, -1, from, to, 0);
                distance = endDistance;
            }
            first = last + 1;
        }
        if (expansion)
        {
            var area = expansionBounds; area.position += groundOffset;
            int index = vertices.Count;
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

        void AddAccessStrips(IReadOnlyList<RegionBoundarySegment> segments, float width, float mode)
        {
            // 교차점에서 양쪽 표시가 겹치지 않도록 보조선 끝에 여백을 둔다.
            foreach (var edge in segments)
            {
                bool horizontal = edge.Start.y == edge.End.y;
                float from = horizontal ? edge.Start.x : edge.Start.y;
                float to = horizontal ? edge.End.x : edge.End.y;
                Vector2 offset = edge.Inward * width;
                float trim = Mathf.Min(Mathf.Abs(to - from) * (ground?.AccessCornerGap ?? .22f), width * .85f);
                Vector2 margin = (edge.End - edge.Start).normalized * trim;
                var inset = new RegionBoundarySegment(edge.Start + margin + groundOffset, edge.End - margin + groundOffset);
                AddStrip(inset, offset, offset, 1, -1, 1, mode);
            }
        }

        void AddStrip(RegionBoundarySegment edge, Vector2 offsetA, Vector2 offsetB, float side, float from, float to,
            float mode, float halfLength = 0)
        {
            int index = vertices.Count;
            vertices.Add(new Vector3(edge.Start.x, edge.Start.y, z));
            vertices.Add(new Vector3(edge.End.x, edge.End.y, z));
            vertices.Add(new Vector3(edge.End.x + offsetB.x, edge.End.y + offsetB.y, z));
            vertices.Add(new Vector3(edge.Start.x + offsetA.x, edge.Start.y + offsetA.y, z));
            uv.Add(new Vector4(0, from, mode, -halfLength)); uv.Add(new Vector4(0, to, mode, halfLength));
            uv.Add(new Vector4(side, to, mode, halfLength)); uv.Add(new Vector4(side, from, mode, -halfLength));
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
        if (LandMask != null) Destroy(LandMask);
        if (_surface != null) Destroy(_surface);
        if (_mesh != null) Destroy(_mesh);
        if (_material != null) Destroy(_material);
        if (_expansionTexture != null) Destroy(_expansionTexture);
    }
}
