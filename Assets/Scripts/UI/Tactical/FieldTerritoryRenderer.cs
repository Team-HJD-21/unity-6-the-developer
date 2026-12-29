// 일반 Field의 잠금·해금·점유 경계를 지도와 같은 월드 좌표로 지형 위에 표시합니다.
// 확정 경계와 표시용 거리장을 분리하며 점유·전투·네트워크 상태를 변경하지 않습니다.
using System;
using System.Collections.Generic;
using Map;
using UnityEngine.Tilemaps;
using TeamHJD.Game.Domain;
using TeamHJD.Game.FieldTurrets;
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
    private Mesh _mesh, _fixedOutlineMesh;
    private MeshRenderer _fixedOutlineRenderer;
    private Material _material;
    internal Texture2D LandMask { get; private set; }
    internal Texture2D ShoreDistance { get; private set; }
    internal Vector4 LandBounds { get; private set; }

    private readonly List<RegionBoundarySegment> _shore = new();
    private readonly List<(int Previous, int Next)> _shoreNeighbors = new();
    private readonly List<float> _shoreLengths = new();
    private Color[] _shoreWeights = Array.Empty<Color>(), _shoreBlend = Array.Empty<Color>();
    internal readonly List<(RegionBoundarySegment Edge, Color Start, Color Middle, Color End)> ShoreLines = new();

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
    private static Texture2D BuildShoreDistance(byte[] land, int width, int height)
    {
        const int cell = 85;
        const int diagonal = 120;
        var distance = new byte[land.Length];
        for (int y = 0; y < height; y++)
        for (int x = 0; x < width; x++)
        {
            int i = y * width + x;
            if (land[i] == 0) continue;
            bool atLimit = x == 0 || x == width - 1 || y == 0 || y == height - 1;
            distance[i] = atLimit ? (byte)cell : byte.MaxValue;
        }

        // A full value is three tiles inland. The binary land mask still clips at the original tile edge.
        Relax(1);
        Relax(-1);
        var texture = new Texture2D(width, height, TextureFormat.R8, false, true)
        {
            name = "Territory shore distance", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
        };
        texture.LoadRawTextureData(distance);
        texture.Apply(false, true);
        return texture;

        void Relax(int direction)
        {
            int i = direction > 0 ? 0 : distance.Length - 1;
            for (; i >= 0 && i < distance.Length; i += direction)
            {
                if (distance[i] == 0) continue;
                int x = i % width;
                int previousX = x - direction;
                int nextX = x + direction;
                int row = i - direction * width;
                int value = distance[i];
                if (previousX >= 0 && previousX < width) value = Mathf.Min(value, distance[i - direction] + cell);
                if (row >= 0 && row < distance.Length)
                {
                    value = Mathf.Min(value, distance[row] + cell);
                    if (previousX >= 0 && previousX < width) value = Mathf.Min(value, distance[row - direction] + diagonal);
                    if (nextX >= 0 && nextX < width) value = Mathf.Min(value, distance[row + direction] + diagonal);
                }
                distance[i] = (byte)value;
            }
        }
    }

    private int _outlineRevision;
    private Tilemap _shoreMap;
    private byte[] _shoreLand;

    private void TraceShore()
    {
        _shore.Clear();
        _shoreJoins.Clear();
        _shoreNeighbors.Clear();
        _shoreLengths.Clear();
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
            Vector2 startJoin = Join(edge, edge.Start, ends, true, out int previous);
            Vector2 endJoin = Join(edge, edge.End, starts, false, out int next);
            _shoreNeighbors.Add((previous, next));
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
            _shoreLengths.Add(Vector2.Distance(inset.Start, inset.End));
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

        Vector2 Join(RegionBoundarySegment edge, Vector2 point, Dictionary<Vector2, List<int>> lookup, bool before, out int neighbor)
        {
            neighbor = -1;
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
                neighbor = i;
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
    private Vector2? _controlUnitCenter;
    private float _captureWaveRadius;

    private Texture2D _facilityJunctions;

    private void FindFacilities()
    {
        Facilities.Clear();
        _controlUnitCenter = null;
        var samples = new Dictionary<Sprite, Color32[]>();
        foreach (var root in gameObject.scene.GetRootGameObjects())
        {
            if (root.name == "Spaceship" && root.TryGetComponent<SpriteRenderer>(out var ship))
                Collect(root.transform, new[] { ship });
            if (root.name != "Turret/CU") continue;
            var cu = root.transform.Find("ControlUnit");
            if (cu != null)
            {
                var parts = Array.FindAll(cu.GetComponentsInChildren<SpriteRenderer>(),
                    part => part.enabled && part.sprite && part.name.StartsWith("STATION", StringComparison.Ordinal));
                if (parts.Length > 0)
                {
                    var facility = new FacilityOutline(cu, parts, samples);
                    Facilities.Add(facility);
                    _controlUnitCenter = facility.Center;
                }
                else _controlUnitCenter = cu.position;
            }
        }

        foreach (var turret in FindObjectsByType<FieldTurretBase>(FindObjectsSortMode.None))
        {
            if (turret.gameObject.scene != gameObject.scene) continue;
            foreach (var part in turret.GetComponentsInChildren<SpriteRenderer>())
                if (part.name == "Base" && part.enabled && part.sprite && !part.forceRenderingOff)
                    Collect(part.transform, new[] { part });
        }

        void Collect(Transform root, SpriteRenderer[] parts) =>
            Facilities.Add(new FacilityOutline(root, parts, samples));
    }

    private void RefreshFacilityJunctions()
    {
        _material.SetVector("_FacilityBounds", Vector4.zero);
        if (Facilities.Count == 0) return;

        Vector2 offset = OutlinePositionOffset(false);
        Vector2 min = new(float.PositiveInfinity, float.PositiveInfinity);
        Vector2 max = new(float.NegativeInfinity, float.NegativeInfinity);
        foreach (var facility in Facilities)
        {
            min = Vector2.Min(min, facility.RasterBounds.min);
            max = Vector2.Max(max, facility.RasterBounds.max);
        }
        min += Vector2.Min(offset, Vector2.zero);
        max += Vector2.Max(offset, Vector2.zero);
        Vector2 span = max - min;
        float resolution = Mathf.Min(6, 1536 / Mathf.Max(span.x, span.y));
        int width = Mathf.Max(1, Mathf.CeilToInt(span.x * resolution));
        int height = Mathf.Max(1, Mathf.CeilToInt(span.y * resolution));
        Vector2 step = new(span.x / width, span.y / height);
        var pixels = new Color32[width * height];
        foreach (var facility in Facilities)
        {
            Rect box = facility.RasterBounds;
            Vector2 first = (box.min + Vector2.Min(offset, Vector2.zero) - min) / step;
            Vector2 last = (box.max + Vector2.Max(offset, Vector2.zero) - min) / step;
            Color weights = ShoreWeights(facility.State);
            bool blend = ShowFacilities && facility.State != TacticalPresentationRules.CellState.Unoccupied;
            for (int y = Mathf.Max(0, Mathf.FloorToInt(first.y)); y < Mathf.Min(height, Mathf.CeilToInt(last.y)); y++)
            for (int x = Mathf.Max(0, Mathf.FloorToInt(first.x)); x < Mathf.Min(width, Mathf.CeilToInt(last.x)); x++)
            {
                Vector2 world = min + new Vector2((x + .5f) * step.x, (y + .5f) * step.y);
                ref Color32 pixel = ref pixels[y * width + x];
                if (facility.Covers(world)) pixel.a = byte.MaxValue;
                if (!blend) continue;
                float strength = facility.JunctionInfluence(world - offset);
                if (strength * 255 <= pixel.r + pixel.g + pixel.b) continue;
                Color32 tint = weights * strength;
                pixel.r = tint.r;
                pixel.g = tint.g;
                pixel.b = tint.b;
            }
        }

        if (_facilityJunctions == null || _facilityJunctions.width != width || _facilityJunctions.height != height)
        {
            if (_facilityJunctions != null) Destroy(_facilityJunctions);
            _facilityJunctions = new Texture2D(width, height, TextureFormat.RGBA32, false, true)
            {
                name = "Territory facility junctions", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
        }
        _facilityJunctions.SetPixels32(pixels);
        _facilityJunctions.Apply(false);
        _material.SetTexture("_FacilityJunctions", _facilityJunctions);
        _material.SetVector("_FacilityBounds", new Vector4(min.x, min.y, span.x, span.y));
    }

    private bool RefreshShore(RegionGridSnapshot snapshot)
    {
        ShoreLines.Clear();
        var grid = snapshot.Definition.Geometry;
        bool facilityStateChanged = false;
        foreach (var facility in Facilities)
        {
            var state = StateAt(facility.Center);
            facilityStateChanged |= facility.State != state;
            facility.State = state;
        }
        if (_shoreWeights.Length != _shore.Count)
        {
            _shoreWeights = new Color[_shore.Count];
            _shoreBlend = new Color[_shore.Count];
        }
        for (int i = 0; i < _shore.Count; i++)
        {
            var state = StateAt((_shore[i].Start + _shore[i].End) * .5f);
            _shoreWeights[i] = state == TacticalPresentationRules.CellState.Unoccupied ? Color.clear : ShoreWeights(state);
        }

        // 점유 대상이 아닌 구간은 양쪽 해안의 색을 실제 길이에 따라 이어 준다.
        for (int i = 0; i < _shore.Count; i++)
        {
            int first = _shoreNeighbors[i].Next;
            if (_shoreWeights[i].a == 0 || first < 0 || _shoreWeights[first].a > 0) continue;
            int end = first, count = 0;
            float length = 0;
            while (end >= 0 && _shoreWeights[end].a == 0 && count < _shore.Count)
            {
                length += _shoreLengths[end];
                count++;
                end = _shoreNeighbors[end].Next;
            }
            if (end < 0 || _shoreWeights[end].a == 0 || length <= 0) continue;
            int current = first;
            float distance = 0;
            for (int j = 0; j < count; j++)
            {
                float half = _shoreLengths[current] * .5f;
                _shoreWeights[current] = Color.Lerp(_shoreWeights[i], _shoreWeights[end], (distance + half) / length);
                distance += 2 * half;
                current = _shoreNeighbors[current].Next;
            }
        }

        for (int i = 0; i < _shore.Count; i++)
        {
            var (previous, next) = _shoreNeighbors[i];
            Color center = _shoreWeights[i];
            // 해금선 사이에 한 타일 이하로 걸친 잠금색만 제거한다. 점유선은 유지한다.
            bool isolated = center == Color.blue && _shoreLengths[i] <= 1.001f &&
                previous >= 0 && next >= 0 && _shoreWeights[previous] == Color.green && _shoreWeights[next] == Color.green;
            _shoreBlend[i] = isolated ? Color.green : center;
        }

        for (int i = 0; i < _shore.Count; i++)
        {
            if (_shoreBlend[i].a == 0) continue;
            float length = _shoreLengths[i];
            ShoreLines.Add((_shore[i], BlendAt(i, 0), BlendAt(i, length * .5f), BlendAt(i, length)));
        }

        Color BlendAt(int index, float offset) =>
            (Along(index, offset, false) + Along(index, _shoreLengths[index] - offset, true)) * .5f;

        // 양방향으로 해안선을 따라가며 거리 구간별 가중치를 합산한다.
        Color Along(int index, float distance, bool forward)
        {
            const float radius = 2f;
            Color sum = Color.clear;
            float remaining = 1f;
            for (int n = 0; n < _shore.Count; n++)
            {
                var color = _shoreBlend[index];
                var neighbors = _shoreNeighbors[index];
                int next = forward ? neighbors.Next : neighbors.Previous;
                if (distance >= radius || next < 0 || _shoreBlend[next].a == 0)
                    return sum + color * remaining;

                float t = distance / radius;
                float tail = 1f - t * (1.5f - .5f * t * t);
                sum += color * (remaining - tail);
                remaining = tail;
                index = next;
                distance += _shoreLengths[index];
            }
            return sum + _shoreBlend[index] * remaining;
        }

        return facilityStateChanged;

        TacticalPresentationRules.CellState StateAt(Vector2 point)
        {
            int x = (int)Math.Floor((point.x - grid.MinimumX) / grid.CellWidth);
            int y = (int)Math.Floor((point.y - grid.MinimumY) / grid.CellHeight);
            if (x < 0 || x >= grid.CellsX || y < 0 || y >= grid.CellsY) return TacticalPresentationRules.CellState.Unoccupied;
            return TacticalPresentationRules.Cell(snapshot, snapshot.Definition.GetCellIndex(x, y), null);
        }
    }

    private static Color ShoreWeights(TacticalPresentationRules.CellState state)
    {
        if (state == TacticalPresentationRules.CellState.Captured) return Color.red;
        return state == TacticalPresentationRules.CellState.Available ? Color.green : Color.blue;
    }

    internal Color ShoreTint(Color weights) =>
        OutlineColor(TacticalPresentationRules.CellState.Captured) * weights.r +
        OutlineColor(TacticalPresentationRules.CellState.Available) * weights.g +
        OutlineColor(TacticalPresentationRules.CellState.Locked) * weights.b;

    private static void SortMapForeground(Transform grid)
    {
        if (!grid) return;
        int territory = SortingLayer.GetLayerValueFromName(SortingLayerName);
        Promote(grid.Find("Field_Map_Bridge"));
        Promote(grid.Find("Environment_Obj"));

        void Promote(Transform root)
        {
            if (!root) return;
            foreach (var group in root.GetComponentsInChildren<SortingGroup>(true))
                if (SortingLayer.GetLayerValueFromID(group.sortingLayerID) <= territory)
                {
                    group.sortingLayerID = 0;
                    group.sortingOrder -= 1000;
                }
            foreach (var renderer in root.GetComponentsInChildren<Renderer>(true))
                if (SortingLayer.GetLayerValueFromID(renderer.sortingLayerID) <= territory)
                {
                    renderer.sortingLayerID = 0;
                    renderer.sortingOrder -= 1000;
                }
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
            if (Application.isPlaying) SortMapForeground(map.transform.parent);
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
            ShoreDistance = BuildShoreDistance(pixels, bounds.size.x, bounds.size.y);
            return;
        }
    }

    private RegionGridSnapshot _snapshot;
    private float _innerWidth, _outerWidth, _lockWidth, _availableWidth;
    private Texture2D _expansionTexture;
    private int _textureVersion = -1, _meshVersion = -1;
    private bool _meshExpansion;
    private const double AccessSweepSeconds = .58;
    private double _accessSweepEnd;
    private bool _meshAccessSweep;
    private const int MergeSamples = 24;
    private int _meshMergeFrame = -1;
    private RegionGridSnapshot _mergeFrom;
    private readonly List<Vector3> _meshVertices = new();
    private readonly List<Vector4> _meshUV = new();
    private readonly List<Color> _meshColors = new();
    private readonly List<int> _meshTriangles = new();
    private (Rect Cell, Vector2 Start, Vector2 End, Vector2 Offset)? _captureSlide;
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
        if (_surface != null)
        {
            FindFacilities();
            _snapshot = null;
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
#if UNITY_EDITOR
        if (IsEditorPreviewing) reduceMotion = _editorReducedMotion;
#endif
        // 숨김/지도 중에도 timeline과 Texture를 갱신하여 복귀 때 과거 점유를 재생하지 않습니다.
        if (snapshot == null)
        {
            if (_renderer != null) _renderer.enabled = false;
            ShoreLines.Clear();
            _snapshot = null;
            _accessSweepEnd = 0;
            _captureSlide = null;
            _mergeFrom = null;
            if (_fixedOutlineRenderer != null) _fixedOutlineRenderer.enabled = false;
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
        float inner = Mathf.Min(limit, Mathf.Max(.001f, ground?.Captured.InsideWidth ?? _material.GetFloat("_InnerWidth")));
        float outer = Mathf.Min(limit, Mathf.Max(.001f, ground?.Captured.OutsideWidth ?? _material.GetFloat("_OuterWidth")));
        float lockWidth = Mathf.Min(limit, Mathf.Max(.001f, ground?.Locked.BandWidth ?? _material.GetFloat("_LockWidth")));
        float availableWidth = Mathf.Min(limit, Mathf.Max(.001f, ground?.Available.BandWidth ?? _material.GetFloat("_AvailableWidth")));
        presentation.BandWidth = Mathf.Max(inner, outer);
        bool snapshotChanged = _snapshot == null || _snapshot.MatchId != snapshot.MatchId || _snapshot.GridId != snapshot.GridId ||
            _snapshot.Revision != snapshot.Revision || !ReferenceEquals(_snapshot.Definition, snapshot.Definition);
        if (snapshotChanged || outlineChanged)
        {
            bool facilityStateChanged = RefreshShore(snapshot);
            if (facilityStateChanged || outlineChanged || _snapshot == null)
                RefreshFacilityJunctions();
        }
        if (snapshotChanged)
        {
            var captured = RegionBoundaryGeometry.Build(snapshot);
            _captureWaveRadius = 0f;
            if (_controlUnitCenter is Vector2 center)
            {
                for (int i = 0; i < snapshot.CapturedCells.Count; i++)
                {
                    if (!snapshot.CapturedCells[i]) continue;
                    var corner = new Vector2(
                        (float)(grid.MinimumX + (i % grid.CellsX + .5) * grid.CellWidth),
                        (float)(grid.MinimumY + (i / grid.CellsX + .5) * grid.CellHeight));
                    var far = new Vector2(Mathf.Abs(corner.x - center.x) + (float)grid.CellWidth * .5f,
                        Mathf.Abs(corner.y - center.y) + (float)grid.CellHeight * .5f);
                    _captureWaveRadius = Mathf.Max(_captureWaveRadius, far.magnitude);
                }
            }
            var (available, locked) = RegionBoundaryGeometry.BuildAccessBoundaries(snapshot);
            bool sameGrid = _snapshot != null && _snapshot.MatchId == snapshot.MatchId &&
                _snapshot.GridId == snapshot.GridId && ReferenceEquals(_snapshot.Definition, snapshot.Definition);
            bool gained = false, lost = false;
            if (sameGrid)
                for (int cell = 0; cell < snapshot.CapturedCells.Count; cell++)
                {
                    bool before = _snapshot.CapturedCells[cell], after = snapshot.CapturedCells[cell];
                    gained |= after && !before;
                    lost |= before && !after;
                }

            if (gained && !lost)
            {
                _captureSlide = RegionBoundaryGeometry.FindSingleCellSlide(_snapshot, snapshot);
                _mergeFrom = _captureSlide.HasValue ? null : _snapshot;
                _accessSweepEnd = now + AccessSweepSeconds;
            }
            else if (!sameGrid || lost)
            {
                _captureSlide = null;
                _mergeFrom = null;
                _accessSweepEnd = 0;
            }
            BoundarySegments = captured;
            AvailableBoundarySegments = available;
            LockedBoundarySegments = locked;
        }
        // 10% 파동이 없는 셀도 경계 이동이 끝날 때까지 표시합니다.
        bool showTerritory = _owner != null && _owner.ShowFieldTerritory(changing || now < _accessSweepEnd);
#if UNITY_EDITOR
        if (IsEditorPreviewing) showTerritory = true;
#endif
        bool accessSweep = !reduceMotion && now < _accessSweepEnd;
        int mergeFrame = accessSweep && _mergeFrom != null
            ? Mathf.Clamp(Mathf.FloorToInt((1f - (float)((_accessSweepEnd - now) / AccessSweepSeconds)) * MergeSamples), 0, MergeSamples - 1)
            : -1;
        if (!accessSweep) _mergeFrom = null;
        if (snapshotChanged || outlineChanged || _meshAccessSweep != accessSweep || mergeFrame != _meshMergeFrame ||
            !Mathf.Approximately(inner, _innerWidth) || !Mathf.Approximately(outer, _outerWidth) ||
            !Mathf.Approximately(lockWidth, _lockWidth) ||
            !Mathf.Approximately(availableWidth, _availableWidth) ||
            _meshExpansion != expanding || _meshVersion != presentation.Version)
        {
            var geometry = mergeFrame < 0
                ? (BoundarySegments, AvailableBoundarySegments, LockedBoundarySegments)
                : RegionBoundaryGeometry.BuildCompletion(_mergeFrom, snapshot,
                    Mathf.RoundToInt(RegionBoundaryGeometry.CompletionSteps * TerritoryExpansionState.Ease((float)mergeFrame / MergeSamples)));
            RebuildMesh(inner, outer, lockWidth, availableWidth, (float)grid.OriginZ, expanding, presentation.Bounds,
                accessSweep ? _captureSlide : null, geometry, snapshotChanged || outlineChanged, mergeFrame >= 0);
            _meshMergeFrame = mergeFrame;
            _meshAccessSweep = accessSweep;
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
        _material.SetFloat("_AccessSweepProgress", accessSweep
            ? Mathf.Clamp01(1f - (float)((_accessSweepEnd - now) / AccessSweepSeconds)) : 1f);
        _material.SetFloat("_BoundaryBlend", expanding ? presentation.Blend(now) : 1);
        _material.SetFloat("_KeepCaptureRail", expanding && !presentation.IsLoss ? 1f : 0f);
        _material.SetFloat("_ExpansionTravel", presentation.Travel(now));
        Vector2 groundOffset = ground?.Captured.PositionOffset ?? Vector2.zero;
        Vector2 waveOrigin = _controlUnitCenter.GetValueOrDefault() + groundOffset;
        _material.SetVector("_CuCaptureWave", new Vector4(waveOrigin.x, waveOrigin.y,
            _captureWaveRadius, presentation.SweepProgress(now)));
        _material.SetFloat("_ExpansionLoss", presentation.IsLoss ? 1 : 0);
        _material.SetFloat("_ExpansionGlow", presentation.Glow(now));
        _material.SetFloat("_ExpansionCarryFade", presentation.CarryFade(now));
        _material.SetFloat("_PreviousOutline", expanding ? presentation.PreviousOutline(now) : 0);
        _material.SetFloat("_BoundaryConfirm", expanding ? presentation.BoundaryConfirm(now) : 0);
        _material.SetFloat("_Motion", reduceMotion ? 0 : 1);
        _material.SetFloat("_WaveWidth", Mathf.Max(.001f, Mathf.Min((float)Math.Min(grid.CellWidth, grid.CellHeight) * .2f, inner)));
        _material.SetVector("_BattlefieldCells", new Vector4((float)grid.MinimumX + groundOffset.x, (float)grid.MinimumY + groundOffset.y,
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
             showTerritory && (AvailableBoundarySegments.Count > 0 || LockedBoundarySegments.Count > 0));
        if (visible)
        {
            Vector2 position = _owner.PlayerPosition;
            float far = _owner.LimitBoundarySight(_material.GetFloat("_BoundaryFar"));
#if UNITY_EDITOR
            if (IsEditorPreviewing && _editorFadeDistance.HasValue) far = Mathf.Min(far, _editorFadeDistance.Value);
#endif
            float near = Mathf.Min(_material.GetFloat("_BoundaryNear"), far * .6f);
            _material.SetVector("_BoundaryViewer", new Vector4(position.x, position.y, near, far));
            _material.SetFloat("_ShowAccess", showTerritory ? 1 : 0);
        }
        _renderer.enabled = visible;
        _fixedOutlineRenderer.enabled = visible;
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
        if (_fixedOutlineMesh != null) Destroy(_fixedOutlineMesh);
        if (_material != null) Destroy(_material);
        _material = new Material(source) { name = "Field territory (runtime)" };
        if (LandMask != null)
        {
            _material.SetTexture("_LandMask", LandMask);
            _material.SetTexture("_ShoreDistance", ShoreDistance);
            _material.SetVector("_LandBounds", LandBounds);
        }
        _mesh = new Mesh { name = "Captured cell boundary (world XY)" };
        // Canvas 자식으로 만들면 화면 배율이 월드 좌표를 바꾸므로 별도 Scene 루트에 둡니다.
        _surface = new GameObject("Field territory ground");
        SceneManager.MoveGameObjectToScene(_surface, gameObject.scene);
        _mesh.MarkDynamic();
        _renderer = AddOutlineRenderer(_surface, _mesh, 1);
        _fixedOutlineMesh = new Mesh { name = "Shore and facility outlines" };
        var fixedOutlines = new GameObject("Field territory shore and facilities");
        fixedOutlines.transform.SetParent(_surface.transform, false);
        _fixedOutlineRenderer = AddOutlineRenderer(fixedOutlines, _fixedOutlineMesh, 0);
        FindFacilities(); // 월드 시설 배치는 필드 표시가 준비될 때 한 번만 읽습니다.
        _snapshot = null;
        _textureVersion = -1;
        return true;
    }

    private MeshRenderer AddOutlineRenderer(GameObject target, Mesh mesh, int sortingOrder)
    {
        target.AddComponent<MeshFilter>().sharedMesh = mesh;
        var renderer = target.AddComponent<MeshRenderer>();
        renderer.sharedMaterial = _material;
        renderer.sortingLayerName = SortingLayerName;
        renderer.sortingOrder = sortingOrder;
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        renderer.lightProbeUsage = LightProbeUsage.Off;
        renderer.reflectionProbeUsage = ReflectionProbeUsage.Off;
        return renderer;
    }

    private void RebuildMesh(float inner, float outer, float lockWidth, float availableWidth, float z,
        bool expansion, Rect expansionBounds, (Rect Cell, Vector2 Start, Vector2 End, Vector2 Offset)? slide,
        (IReadOnlyList<RegionBoundarySegment> Captured, IReadOnlyList<RegionBoundarySegment> Available,
            IReadOnlyList<RegionBoundarySegment> Locked) geometry, bool rebuildFixed, bool merging)
    {
        var (edges, available, locked) = geometry;
        var ground = _outlineSettings ? _outlineSettings.GroundBoundaries : null;
        Vector2 groundOffset = ground?.Captured.PositionOffset ?? Vector2.zero;
        var vertices = _meshVertices;
        var uv = _meshUV;
        var colors = _meshColors;
        var triangles = _meshTriangles;
        ClearGeometry();
        if (rebuildFixed)
        {
            if (ShowShoreline) foreach (var (edge, startTint, bodyTint, endTint) in ShoreLines)
            {
                var offset = OutlinePositionOffset(true);
                Vector2 a = edge.Start + offset, b = edge.End + offset;
                var normals = _shoreJoins.TryGetValue(edge, out var joins) ? joins : (edge.Inward, edge.Inward);
                Vector2 start = normals.Item1 * (OutlineWidth(true) * .5f);
                Vector2 end = normals.Item2 * (OutlineWidth(true) * .5f);
                if (startTint == bodyTint && endTint == bodyTint)
                {
                    AddShoreStrip(a, b, start, end, startTint, endTint);
                    continue;
                }

                Vector2 middle = (a + b) * .5f, normal = (start + end) * .5f;
                AddShoreStrip(a, middle, start, normal, startTint, bodyTint);
                AddShoreStrip(middle, b, normal, end, bodyTint, endTint);
            }
            if (ShowFacilities) foreach (var facility in Facilities)
            {
                if (facility.State == TacticalPresentationRules.CellState.Unoccupied) continue;
                foreach (var (edge, start, end) in facility.FieldEdges)
                    AddFacilityOutline(edge, start, end, facility.State);
            }
            Upload(_fixedOutlineMesh);
            ClearGeometry();
        }

        void AddShoreStrip(Vector2 a, Vector2 b, Vector2 start, Vector2 end, Color startTint, Color endTint)
        {
            var edge = new RegionBoundarySegment(a, b);
            AddStrip(edge, start, end, 1, 0, 1, 7, startTint, endTint);
            AddStrip(edge, -start, -end, -1, 0, 1, 7, startTint, endTint);
        }

        void AddFacilityOutline(RegionBoundarySegment edge, Vector2 start, Vector2 end, TacticalPresentationRules.CellState state)
        {
            float mode = state == TacticalPresentationRules.CellState.Captured ? 4 :
                state == TacticalPresentationRules.CellState.Available ? 5 : 6;
            var offset = OutlinePositionOffset(false);
            var translated = new RegionBoundarySegment(edge.Start + offset, edge.End + offset);
            float radius = OutlineWidth(false) * .5f;
            AddStrip(translated, start * radius, end * radius, 1, 0, 1, mode);
            AddStrip(translated, -start * radius, -end * radius, -1, 0, 1, mode);
        }
        AddAccessStrips(locked, lockWidth, 2);
        AddAccessStrips(available, availableWidth, 3);

        int first = 0;
        while (first < edges.Count)
        {
            int last = first;
            float length = 0;
            do
            {
                length += Vector2.Distance(edges[last].Start, edges[last].End);
                if (edges[last].End.Equals(edges[first].Start)) break;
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
                if (merging)
                {
                    a = LimitMergeCorner(previous, edge, a);
                    b = LimitMergeCorner(edge, next, b);
                }
                float endDistance = distance + Vector2.Distance(edge.Start, edge.End);
                float from = distance / length * repeats, to = endDistance / length * repeats;
                var translated = new RegionBoundarySegment(edge.Start + groundOffset, edge.End + groundOffset);
                var (moveFrom, moveTo, transition) = Motion(edge);
                var motionFrom = new Color(moveFrom.x, moveFrom.y, 0, 0);
                var motionTo = new Color(moveTo.x, moveTo.y, 0, 0);
                AddStrip(translated, a * inner, b * inner, 1, from, to, 0, motionFrom, motionTo, transition);
                AddStrip(translated, -a * outer, -b * outer, -1, from, to, 0, motionFrom, motionTo, transition);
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
            colors.Add(Color.clear); colors.Add(Color.clear); colors.Add(Color.clear); colors.Add(Color.clear);
            triangles.Add(index); triangles.Add(index + 1); triangles.Add(index + 2);
            triangles.Add(index); triangles.Add(index + 2); triangles.Add(index + 3);
        }
        Upload(_mesh);
        if (slide is { } motionBounds)
        {
            var bounds = _mesh.bounds;
            bounds.Expand(new Vector3(Mathf.Abs(motionBounds.Offset.x) * 2, Mathf.Abs(motionBounds.Offset.y) * 2, 0));
            _mesh.bounds = bounds;
        }

        Vector2 LimitMergeCorner(RegionBoundarySegment incoming, RegionBoundarySegment outgoing, Vector2 offset)
        {
            if (Vector2.Dot(incoming.Inward, outgoing.Inward) > .99f) return offset;
            float length = Mathf.Min(Vector2.Distance(incoming.Start, incoming.End), Vector2.Distance(outgoing.Start, outgoing.End));
            return offset * Mathf.Min(1, length * .45f / Mathf.Max(inner, outer));
        }

        void ClearGeometry()
        {
            vertices.Clear();
            uv.Clear();
            colors.Clear();
            triangles.Clear();
        }

        void Upload(Mesh target)
        {
            target.Clear();
            var format = vertices.Count > ushort.MaxValue ? IndexFormat.UInt32 : IndexFormat.UInt16;
            if (target.indexFormat != format) target.indexFormat = format;
            target.SetVertices(vertices);
            target.SetUVs(0, uv);
            target.SetColors(colors);
            target.SetTriangles(triangles, 0);
        }

        (Vector2 From, Vector2 To, float Transition) Motion(RegionBoundarySegment edge)
        {
            if (slide is not { } sweep || !InsideCell(edge.Start, sweep.Cell) || !InsideCell(edge.End, sweep.Cell))
                return (Vector2.zero, Vector2.zero, 0);
            bool startMoves = edge.Start == sweep.Start || edge.Start == sweep.End;
            bool endMoves = edge.End == sweep.Start || edge.End == sweep.End;
            return (startMoves ? sweep.Offset : Vector2.zero, endMoves ? sweep.Offset : Vector2.zero,
                startMoves && endMoves ? 1 : startMoves || endMoves ? 4 : 0);

            static bool InsideCell(Vector2 point, Rect cell) =>
                point.x >= cell.xMin && point.x <= cell.xMax && point.y >= cell.yMin && point.y <= cell.yMax;
        }

        void AddAccessStrips(IReadOnlyList<RegionBoundarySegment> segments, float width, float mode)
        {
            var style = mode == 3 ? ground?.Available : ground?.Locked;
            Vector2 offset = style?.PositionOffset ?? Vector2.zero;
            foreach (var (edge, start, end, openStart, openEnd, mixedStart, mixedEnd) in RegionBoundaryGeometry.JoinAccessEdges(segments, width))
            {
                var (from, to, transition) = mode == 3 ? Motion(edge) : (Vector2.zero, Vector2.zero, 0f);
                AddAccessEdge(edge, start, end, openStart, openEnd, mixedStart, mixedEnd, from, to, transition);
            }

            void AddAccessEdge(RegionBoundarySegment edge, Vector2 start, Vector2 end, bool openStart, bool openEnd,
                bool mixedStart, bool mixedEnd, Vector2 from, Vector2 to, float transition)
            {
                Vector2 delta = edge.End - edge.Start;
                float bandWidth = Mathf.Min(width, edge.BandLimit);
                Vector2 gap = delta.normalized * Mathf.Min(delta.magnitude * .49f, (style?.CornerGap ?? 1f) * Mathf.Min(bandWidth * .65f, delta.magnitude * .18f));
                // 중심선이 띠 가장자리에서 잘리지 않도록 발광 영역까지 함께 옮깁니다.
                float inner = style?.LinePlacement ?? .48f;
                float outer = ground?.Available.OuterLinePlacement ?? inner;
                bool split = mode == 3 && ground?.Available.SeparateOuterPlacement == true && !Mathf.Approximately(inner, outer);
                float placement = ((split && edge.FacesLocked ? outer : inner) - .5f) * bandWidth;
                Vector2 a = start * placement, b = end * placement;
                // 서로 다른 파란선의 끝은 기존 길이에서 직각으로 자르고 폭 방향으로만 옮긴다.
                if (split && mixedStart)
                {
                    a = edge.Inward * placement + (start - edge.Inward) * (inner * bandWidth);
                    start = edge.Inward;
                }
                if (split && mixedEnd)
                {
                    b = edge.Inward * placement + (end - edge.Inward) * (inner * bandWidth);
                    end = edge.Inward;
                }
                var trimmed = new RegionBoundarySegment(edge.Start + offset + a + (openStart ? gap : Vector2.zero),
                    edge.End + offset + b - (openEnd ? gap : Vector2.zero));
                float trimScale = transition == 4 ? 1 - Vector2.Distance(from, to) / delta.magnitude : 1;
                Vector2 oldStart = from + (openStart ? gap * (trimScale - 1) : Vector2.zero);
                Vector2 oldEnd = to - (openEnd ? gap * (trimScale - 1) : Vector2.zero);
                // 분리된 끝은 길이를 줄이지 않고 기존 끝 페이드만 적용한다.
                bool fadeStart = openStart || (split && mixedStart);
                bool fadeEnd = openEnd || (split && mixedEnd);
                AddStrip(trimmed, start * bandWidth, end * bandWidth, 1, fadeStart ? -1 : 0, fadeEnd ? 1 : 0,
                    mode, new Color(oldStart.x, oldStart.y, 0, 0), new Color(oldEnd.x, oldEnd.y, 0, 0), transition);
            }
        }

        void AddStrip(RegionBoundarySegment edge, Vector2 offsetA, Vector2 offsetB, float side, float from, float to,
            float mode, Color startTint = default, Color endTint = default, float transition = 0)
        {
            int index = vertices.Count;
            vertices.Add(new Vector3(edge.Start.x, edge.Start.y, z));
            vertices.Add(new Vector3(edge.End.x, edge.End.y, z));
            vertices.Add(new Vector3(edge.End.x + offsetB.x, edge.End.y + offsetB.y, z));
            vertices.Add(new Vector3(edge.Start.x + offsetA.x, edge.Start.y + offsetA.y, z));
            uv.Add(new Vector4(0, from, mode, transition)); uv.Add(new Vector4(0, to, mode, transition));
            uv.Add(new Vector4(side, to, mode, transition)); uv.Add(new Vector4(side, from, mode, transition));
            colors.Add(startTint); colors.Add(endTint); colors.Add(endTint); colors.Add(startTint);
            triangles.Add(index); triangles.Add(index + 1); triangles.Add(index + 2);
            triangles.Add(index); triangles.Add(index + 2); triangles.Add(index + 3);
        }
    }

    private static Vector2 CornerOffset(Vector2 incoming, Vector2 outgoing)
    {
        // 직각으로 꺾이는 셀 경계를 연결하며 확정된 중심선의 좌표는 유지합니다.
        return (incoming + outgoing) / Mathf.Max(.001f, 1 + Vector2.Dot(incoming, outgoing));
    }

    private void OnDisable()
    {
        if (_renderer != null) _renderer.enabled = false;
        if (_fixedOutlineRenderer != null) _fixedOutlineRenderer.enabled = false;
    }
    private void OnDestroy()
    {
        if (LandMask != null) Destroy(LandMask);
        if (ShoreDistance != null) Destroy(ShoreDistance);
        if (_surface != null) Destroy(_surface);
        if (_mesh != null) Destroy(_mesh);
        if (_fixedOutlineMesh != null) Destroy(_fixedOutlineMesh);
        if (_material != null) Destroy(_material);
        if (_expansionTexture != null) Destroy(_expansionTexture);
        if (_facilityJunctions != null) Destroy(_facilityJunctions);
    }
}
