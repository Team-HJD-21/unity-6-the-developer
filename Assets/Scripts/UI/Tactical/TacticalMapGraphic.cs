using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

/// <summary>전체도는 공용 좌표를 그리며 별도 Camera/AudioListener/게임 원본을 만들지 않습니다.</summary>
[DefaultExecutionOrder(1100)]
[RequireComponent(typeof(CanvasRenderer))]
public sealed class TacticalMapGraphic : MaskableGraphic
{
    public TacticalHudView View;
    public bool Overview, Field;
    private TacticalCommandController Owner => View != null ? View.Owner : null;
    private VertexHelper _mesh;
    private RegionGridSnapshot _boundarySnapshot;
    private IReadOnlyList<RegionBoundarySegment> _boundary = Array.Empty<RegionBoundarySegment>();
    private IReadOnlyList<RegionBoundarySegment> _availableBoundary = Array.Empty<RegionBoundarySegment>();
    private IReadOnlyList<RegionBoundarySegment> _lockedBoundary = Array.Empty<RegionBoundarySegment>();
    private TacticalFrontlineGeometry _frontline;
    private int _frontlineControlCell = -1;
    private readonly HashSet<int> _threatenedOwnedCells = new();
    // 값은 이 변의 화살표가 진입 셀 자체의 상실 경보까지 대신하는지 나타냅니다.
    private readonly Dictionary<(int InsideCell, int OutsideCell), bool> _pressureEntryEdges = new();
    private readonly HashSet<int> _cellsWithEntryArrows = new();
    private readonly List<Vector2> _lossWarningPositions = new();
    private void LateUpdate()
    {
        if (!Overview && !Field && Owner != null) Owner.RenderVisuals();
        if (Field)
        {
            Owner?.RenderFacilityWarnings();
            SetVerticesDirty();
            Owner?.RenderSharedFieldSight();
        }
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear(); _mesh = mesh; var owner = Owner;
        if (owner == null || owner.OutputCamera == null || (!Field && !owner.IsOpen)) return;
        if (Field)
        {
            if (owner.IsOpen) return;
            DrawFacilityWarnings();
            return;
        }
        var regions = owner.DisplayedRegions;
        var liveRegions = owner.Regions;
        bool showsLiveGrid = regions != null && liveRegions != null && regions.GridId == liveRegions.GridId &&
            regions.MatchId == liveRegions.MatchId;
        _threatenedOwnedCells.Clear();
        _pressureEntryEdges.Clear();
        if (showsLiveGrid)
        {
            foreach (var marker in owner.CaptureLossMarkers)
                if (marker.CellIndex < regions.CapturedCells.Count && regions.CapturedCells[marker.CellIndex] &&
                    owner.CanPresentFieldPoint(marker.Position))
                    _threatenedOwnedCells.Add(marker.CellIndex);
            foreach (var entry in owner.CapturePressureEntries)
                if (_threatenedOwnedCells.Contains(entry.ThreatenedCell) &&
                    owner.CanPresentFieldPoint(TacticalCommandController.CaptureCellCenter(regions.Definition.Geometry, entry.InsideCell)))
                    RecordPressureEdge(_pressureEntryEdges, entry);
        }
        float frontlineBlend = 0;

        if (regions != null)
        {
            bool boundaryChanged = _boundarySnapshot == null || _boundarySnapshot.MatchId != regions.MatchId ||
                _boundarySnapshot.GridId != regions.GridId || _boundarySnapshot.Revision != regions.Revision ||
                !ReferenceEquals(_boundarySnapshot.Definition, regions.Definition);
            if (boundaryChanged)
            {
                _boundary = RegionBoundaryGeometry.Build(regions);
                (_availableBoundary, _lockedBoundary) = RegionBoundaryGeometry.BuildAccessBoundaries(regions);
                _boundarySnapshot = regions;
            }

            int controlCell = -1;
            if (owner.UsesConnectedCellCapture && owner.TryControlPosition(out Vector2 cu))
                regions.Definition.TryGetCellIndex(new BattlefieldPoint(cu.x, cu.y), out controlCell);
            if (boundaryChanged || _frontlineControlCell != controlCell)
            {
                _frontlineControlCell = controlCell;
                _frontline = controlCell >= 0 ? TacticalFrontlineGeometry.Build(regions, controlCell, _boundary) : null;
            }
            if (_frontline != null && _frontline.Strokes.Count > 0)
            {
                // 세 셀 높이까지는 실제 변을 표시하고, 다섯 셀 높이부터는 곡선을 온전히 사용합니다.
                float visibleRows = owner.CurrentCameraRect.height / (float)regions.Definition.Geometry.CellHeight;
                frontlineBlend = Overview ? 1 : Mathf.SmoothStep(0, 1, Mathf.InverseLerp(3, 5, visibleRows));
            }

            int groundStart = DrawTerritoryEdges(frontlineBlend);
            int groundEnd = mesh.currentVertCount;
            DrawTerritoryLoss(regions);
            MapTerritoryVertices(mesh, owner.TerritorySurface, groundStart, groundEnd);
        }

        if (!Overview) DrawRanges();
        if (showsLiveGrid)
        {
            DrawCaptureProgress();
            DrawCaptureLossWarnings(regions.Definition.Geometry, frontlineBlend);
        }
        DrawEnemies();
        DrawTurrets();

        if (Overview)
        {
            Vector2 player = Project(owner.PlayerPosition);
            Disc(player, 8, MarkerShadow);
            Circle(player, 6.5f, 1.5f, new Color32(141, 231, 232, 255), 18);
            Diamond(player, 3, MissionUiArt.Paper);
            if (owner.TryControlPosition(out var cu)) Brackets(Project(cu), 5, owner.Style.Common.Power);
            Rect camera = owner.CurrentCameraRect;
            Frame(Project(camera.min), Project(camera.max), 1.5f, owner.Style.Common.Text);
        }
        else
        {
            DrawVitalityMarkers();
            DrawEnemyBadges();
        }
        DrawFacilityWarnings();

        if (owner.HasGoal)
            Brackets(Project(owner.GoalPosition), Overview ? 5 : 12 * PixelScale, owner.Style.Common.Accent);
        if (owner.TeamPings != null && owner.TeamPings.TryLatest(false, out var ping, out float remaining, out var kind))
        {
            var color = TacticalPingArt.Tone(kind);
            Vector2 point = Project(ping);
            float scale = Overview ? .72f : PixelScale;
            float ripple = owner.ReduceMapMotion ? 0 : Mathf.Repeat(Time.unscaledTime * 1.4f, 1);
            float opacity = Mathf.Clamp01(remaining);
            color.a = opacity * (1 - ripple * .85f);
            Circle(point, Mathf.Lerp(17, 32, ripple) * scale, 1.6f * scale, color, 32);
            int frame = TacticalPingArt.FlagFrame(kind, MatchTeamPings.VisibleSeconds - remaining, owner.ReduceMapMotion);
            TacticalPingArt.Draw(mesh, kind, point, 27 * scale, opacity, frame);
        }
    }

    private void DrawTerritoryLoss(RegionGridSnapshot regions)
    {
        float opacity = Owner.TerritoryLossOpacity;
        if (opacity <= 0 || Owner.RecentlyLostCells.Count == 0) return;
        var grid = regions.Definition.Geometry;
        var tone = Owner.Style.Enemy;
        tone.a = opacity * .36f;
        foreach (int cell in Owner.RecentlyLostCells)
        {
            float x = (float)(grid.MinimumX + cell % grid.CellsX * grid.CellWidth);
            float y = (float)(grid.MinimumY + cell / grid.CellsX * grid.CellHeight);
            Vector2 a = Project(new Vector2(x, y));
            Vector2 b = Project(new Vector2(x + (float)grid.CellWidth, y + (float)grid.CellHeight));
            if (!rectTransform.rect.Overlaps(Rect.MinMaxRect(a.x, a.y, b.x, b.y))) continue;
            Quad(a, b, tone);
        }
    }

    private static readonly Color MarkerShadow = new(.027f, .039f, .044f, .95f);
    private float PixelScale => 1 / Mathf.Min(1, Mathf.Max(.1f, View.Canvas.rootCanvas.scaleFactor));

    private void DrawFacilityWarnings()
    {
        if (!Owner.CanRenderFacilityWarnings) return;

        float now = Time.unscaledTime;
        float scale = Overview ? .52f : PixelScale;
        foreach (var warning in Owner.ActiveFacilityWarnings)
        {
            if (warning.VisibleUntil <= now) continue;
            if (Field && !warning.TurretId.IsEmpty && warning.TurretId == Owner.FieldDetailTurret) continue;
            Vector2 center = Project(warning.LastPosition);
            if (!rectTransform.rect.Contains(center)) continue;
            float pulse = warning.Pulse(now);
            float radius = (warning.IsControlUnit ? 27 : 21) * scale + (1 - pulse) * 4f * scale;
            Color accent = Color.Lerp(warning.ColorFor(Owner.Style), Owner.Style.Common.Text, pulse * .35f);
            Brackets(center, radius + 1.5f * scale, MarkerShadow);
            Brackets(center, radius, accent);
            DrawWarningSymbol(center + Vector2.up * (radius + 7f * scale), scale, accent, warning.Symbol);
        }
    }

    private void DrawWarningSymbol(Vector2 point, float scale, Color color, TacticalSymbolGraphic.Symbol symbol)
    {
        Disc(point, 8.5f * scale, MarkerShadow);
        foreach (var stroke in TacticalSymbolGraphic.WarningStrokes(symbol))
        {
            Vector2 start = point + new Vector2(stroke.x, stroke.y) * (.56f * scale);
            Vector2 end = point + new Vector2(stroke.z, stroke.w) * (.56f * scale);
            Line(start, end, 1.6f * scale, color);
        }
    }

    // 경계와 상실 연출까지만 마스크 좌표를 넣고 이후 아이콘은 UV 0으로 유지한다.
    private void MapTerritoryVertices(VertexHelper mesh, FieldTerritoryRenderer surface, int groundStart, int groundEnd)
    {
        if (surface == null || surface.LandMask == null) return;
        var bounds = surface.LandBounds;
        Vector2 min = Project(new Vector2(bounds.x, bounds.y));
        Vector2 size = Project(new Vector2(bounds.x + bounds.z, bounds.y + bounds.w)) - min;
        if (Mathf.Abs(size.x) < .001f || Mathf.Abs(size.y) < .001f) return;
        var v = default(UIVertex);
        for (int i = 0; i < mesh.currentVertCount; i++)
        {
            mesh.PopulateUIVertex(ref v, i);
            Vector2 uv = ((Vector2)v.position - min) / size;
            float offset = i >= groundStart && i < groundEnd ? 6 : 2; // UV ranges identify inland lines that fade at shore.
            v.uv0 = new Vector4(offset + Mathf.Clamp(uv.x, -1, 2), uv.y, 0, 0);
            mesh.SetUIVertex(v, i);
        }
    }

    private int DrawTerritoryEdges(float frontlineBlend)
    {
        var capture = new Color(.32f, .94f, .69f, .98f);
        var available = new Color(.35f, .78f, 1f, .95f);
        var locked = new Color(1f, .68f, .28f, .89f);
        float scale = Overview ? .7f : PixelScale;
        var surface = Owner.TerritorySurface;
        if (surface != null)
        {
            if (surface.ShowFacilities) foreach (var facility in surface.Facilities)
            {
                if (Overview || facility.State == TacticalPresentationRules.CellState.Unoccupied ||
                    !Owner.CanPresentFieldPoint(facility.Center)) continue;
                foreach (var edge in facility.Edges) DrawOutline(edge, facility.State, false);
            }
            if (surface.ShowShoreline) foreach (var (edge, start, middle, end) in surface.ShoreLines)
            {
                Vector2 offset = surface.OutlinePositionOffset(true);
                Vector2 a = edge.Start + offset, b = edge.End + offset;
                if (start == middle && end == middle)
                {
                    Draw(new RegionBoundarySegment(a, b), surface.ShoreTint(middle), true, true);
                    continue;
                }

                Vector2 center = (a + b) * .5f;
                Draw(new RegionBoundarySegment(a, center), surface.ShoreTint(start), true, true, endTint: surface.ShoreTint(middle));
                Draw(new RegionBoundarySegment(center, b), surface.ShoreTint(middle), true, true, endTint: surface.ShoreTint(end));
            }

            void DrawOutline(RegionBoundarySegment edge, TacticalPresentationRules.CellState state, bool shoreline)
            {
                Vector2 offset = surface.OutlinePositionOffset(shoreline);
                Draw(new RegionBoundarySegment(edge.Start + offset, edge.End + offset),
                    surface.OutlineColor(state), true, true, shoreline);
            }
        }
        int groundStart = _mesh.currentVertCount;
        DrawAccess(_availableBoundary, available);
        DrawAccess(_lockedBoundary, locked);
        // 해안과 고립된 점유지의 원래 경계는 유지합니다. 전선과 화살표는 같은 곡선 위에 놓습니다.
        for (int i = 0; i < _boundary.Count; i++)
            if (_frontline == null || _frontline.NeighborCells[i] < 0)
                Draw(_boundary[i], capture, true, false);
        if (_frontline != null)
        {
            foreach (var stroke in _frontline.Strokes)
            {
                var tint = _pressureEntryEdges.ContainsKey((stroke.OwnedCell, stroke.NeighborCell))
                    ? Owner.Style.Enemy : capture;
                Draw(new RegionBoundarySegment(stroke.StartAt(frontlineBlend), stroke.EndAt(frontlineBlend)),
                    tint, true, false);
            }
        }
        return groundStart;

        void DrawAccess(IReadOnlyList<RegionBoundarySegment> edges, Color tint)
        {
            foreach (var (edge, start, end, openStart, openEnd, _, _) in RegionBoundaryGeometry.JoinAccessEdges(edges))
                Draw(edge, tint, false, false, joins: (start, end, openStart, openEnd));
        }

        void Draw(RegionBoundarySegment edge, Color tint, bool centered, bool outline, bool shoreline = true,
            Color? endTint = null, (Vector2 Start, Vector2 End, bool OpenStart, bool OpenEnd)? joins = null)
        {
            Vector2 a = Project(edge.Start);
            Vector2 b = Project(edge.End);
            if (!IntersectsView(a, b, 8 * scale)) return;
            Vector2 delta = b - a;
            float length = delta.magnitude;
            if (length < .01f) return;
            if (joins is { } access)
            {
                float worldOffset = 3.7f * scale * Vector2.Distance(edge.Start, edge.End) / length;
                a = Project(edge.Start + access.Start * worldOffset);
                b = Project(edge.End + access.End * worldOffset);
                Vector2 gap = delta.normalized * Mathf.Min(2.4f * scale, length * .18f);
                if (access.OpenStart) a += gap;
                if (access.OpenEnd) b -= gap;
            }
            float width = (outline ? 1.6f * (surface.OutlineWidth(shoreline) / .36f) * surface.OutlineMapWidthMultiplier : centered ? 2f : 1.35f) * scale;
            if (width <= 0f) return;
            Color last = endTint ?? tint;
            Color glow = tint, glowEnd = last;
            glow.a = outline ? surface.OutlineMapGlowOpacity * tint.a : .19f;
            glowEnd.a = outline ? surface.OutlineMapGlowOpacity * last.a : .19f;
            float glowWidth = width + (outline ? surface.OutlineMapGlowWidth : 2.5f) * scale;
            if (joins is { } ends && (ends.OpenStart || ends.OpenEnd))
            {
                Vector2 fade = (b - a).normalized * Mathf.Min(6f * scale, Vector2.Distance(a, b) * .35f);
                Vector2 start = ends.OpenStart ? a + fade : a;
                Vector2 end = ends.OpenEnd ? b - fade : b;
                if (ends.OpenStart)
                {
                    Line(a, start, glowWidth, Color.clear, glow);
                    Line(a, start, width, Color.clear, tint);
                }
                Line(start, end, glowWidth, glow, glowEnd);
                Line(start, end, width, tint, last);
                if (ends.OpenEnd)
                {
                    Line(end, b, glowWidth, glowEnd, Color.clear);
                    Line(end, b, width, last, Color.clear);
                }
                return;
            }
            Line(a, b, glowWidth, glow, glowEnd);
            Line(a, b, width, tint, last);
        }
    }

    private bool IntersectsView(Vector2 a, Vector2 b, float margin)
    {
        var bounds = Rect.MinMaxRect(Mathf.Min(a.x, b.x) - margin, Mathf.Min(a.y, b.y) - margin,
            Mathf.Max(a.x, b.x) + margin, Mathf.Max(a.y, b.y) + margin);
        return rectTransform.rect.Overlaps(bounds);
    }

    private void DrawEnemies()
    {
        if (!Overview && !Owner.UsesSharedFieldSight && !Owner.ShowEnemyGlyphs) return;
        float radius = Overview ? 1.25f : 3.2f * PixelScale;
        Color tone = Color.Lerp(Owner.Style.Enemy, Owner.Style.Common.Text, .24f);
        foreach (var enemy in Owner.Enemies)
        {
            if (!Owner.CanPresentFieldPoint(enemy)) continue;
            Vector2 point = Project(enemy);
            if (!rectTransform.rect.Contains(point)) continue;
            Diamond(point, radius * 1.55f, MarkerShadow);
            Diamond(point, radius, tone);
        }
    }

    private void DrawTurrets()
    {
        foreach (var row in Owner.Turrets)
        {
            Vector2 world = TacticalCommandController.Point(row);
            if (!Owner.KnowsTurret(row)) continue;

            Vector2 point = Project(world);
            if (!rectTransform.rect.Overlaps(new Rect(point - Vector2.one * 25, Vector2.one * 50))) continue;
            float scale = Overview ? .52f : PixelScale;
            point += Owner.HitOffset(row.EntityId) * (Overview ? .38f : scale);
            var state = Owner.StateOf(row);
            Color tone = Owner.MapStateColor(state);
            bool hit = !row.IsDestroyed && Owner.WasHit(row.EntityId);
            bool hasGlyph = !Overview && Owner.HasTurretGlyph(row.EntityId);
            if (hasGlyph && Owner.UsesSharedFieldSight)
            {
                float radius = (Owner.Style.GlyphSize * .5f + 1) * scale;
                Disc(point, radius, MarkerShadow);
                Circle(point, radius, 2 * scale, hit ? Owner.Style.Enemy : tone, 16);
            }
            bool statusAtCenter = Overview || Owner.UsesSharedFieldSight && !hasGlyph;
            DrawStatus(statusAtCenter ? point : point + Vector2.down * (24 * scale), state, tone, scale);
            bool selected = Owner.IsSelected(row.EntityId);
            bool hovered = !Overview && Owner.Hovered?.EntityId == row.EntityId;
            if (selected || hovered || hit)
                Brackets(point, Overview ? 7 : 19 * scale,
                    hit ? Owner.Style.Enemy : selected ? Owner.Style.Common.Accent : Owner.Style.Common.Text);

            if (!Overview && (row.CurrentHealth < row.MaxHealth || selected || Owner.WasHit(row.EntityId)))
            {
                float barOffset = statusAtCenter ? 17 : 38;
                Health(point + Vector2.down * (barOffset * scale), 42 * scale, 4 * scale,
                    row.CurrentHealth / (float)Mathf.Max(1, row.MaxHealth), Owner.HealthTrail(row));
            }
        }
    }

    private void DrawVitalityMarkers()
    {
        float now = Time.unscaledTime;
        float scale = PixelScale;
        var player = Owner.PlayerVitality;
        Vector2 playerPoint = Project(Owner.PlayerPosition) + player.Offset(now) * scale;
        if (player.Maximum > 0 && player.Fraction < .999f)
            Health(playerPoint + Vector2.down * (26 * scale), 38 * scale, 4 * scale, player.Fraction, player.Trail(now));

        if (!Owner.TryControlPosition(out var cu)) return;
        var vitality = Owner.ControlVitality;
        Vector2 anchor = Project(cu);
        Vector2 position = anchor + vitality.Offset(now) * scale;
        if (Owner.UsesSharedFieldSight && View.ControlMarker.gameObject.activeSelf)
        {
            Vector2 elevated = position + Vector2.up * (29 * scale);
            Line(anchor, elevated, 2 * scale, MarkerShadow);
            Diamond(anchor, 3.5f * scale, Owner.Style.Common.Power);
            Disc(elevated, 19 * scale, MarkerShadow);
            Circle(elevated, 18 * scale, 1.5f * scale, Owner.Style.Common.Power, 16);
        }
        if (vitality.Maximum > 0 && vitality.Fraction < .999f)
            Health(position + Vector2.down * (16 * scale), 44 * scale, 4 * scale, vitality.Fraction, vitality.Trail(now));
    }

    private void DrawEnemyBadges()
    {
        float scale = PixelScale;
        Vector2 half = TacticalCommandController.EnemyBadgeSize * (.5f * scale);
        for (int i = 0; i < View.EnemyLabels.Length; i++)
        {
            var label = View.EnemyLabels[i];
            if (!label.gameObject.activeSelf) continue;
            Vector2 center = rectTransform.InverseTransformPoint(label.rectTransform.position);
            center -= Vector2.right * (TacticalCommandController.EnemyBadgeCountOffset * scale);
            Vector2 min = center - half;
            Vector2 max = center + half;
            Quad(min, max, new Color(.14f, .09f, .08f, .97f));
            Line(min, new Vector2(min.x, max.y), 2 * scale, Owner.Style.Enemy);
            if (Owner.Style.EnemyGlyph == null)
                Diamond(center + Vector2.left * (19 * scale), 3.2f * scale, Owner.Style.Enemy);
        }
    }

    private void Diamond(Vector2 center, float radius, Color tone)
    {
        if (_mesh.currentVertCount > 59990) return;
        int first = _mesh.currentVertCount;
        _mesh.AddVert(center + Vector2.left * radius, tone, Vector2.zero);
        _mesh.AddVert(center + Vector2.up * radius, tone, Vector2.zero);
        _mesh.AddVert(center + Vector2.right * radius, tone, Vector2.zero);
        _mesh.AddVert(center + Vector2.down * radius, tone, Vector2.zero);
        _mesh.AddTriangle(first, first + 1, first + 2);
        _mesh.AddTriangle(first, first + 2, first + 3);
    }

    private void Health(Vector2 p,float width,float height,float fraction,float trail)
    {
        var half=new Vector2(width*.5f,height*.5f);
        Quad(p-half-Vector2.one*PixelScale,p+half+Vector2.one*PixelScale,new Color(.025f,.04f,.035f,.98f));
        Quad(p-half,p+half,new Color(.18f,.22f,.19f,.98f));
        Quad(p-half,p+new Vector2(-half.x+width*Mathf.Clamp01(trail),half.y),Owner.Style.Enemy);
        var tone=fraction<.3f?Owner.Style.Enemy:fraction<.6f?Owner.Style.Common.Power:Owner.Style.Active;
        Quad(p-half,p+new Vector2(-half.x+width*Mathf.Clamp01(fraction),half.y),tone);
        for(int n=1;n<4;n++){float x=p.x-half.x+width*n/4;Line(new Vector2(x,p.y-half.y),new Vector2(x,p.y+half.y),PixelScale,new Color(.025f,.04f,.035f,.75f));}
    }
    internal static void RecordPressureEdge(Dictionary<(int InsideCell, int OutsideCell), bool> edges,
        (int ThreatenedCell, int OutsideCell, int InsideCell) entry)
    {
        // A를 거쳐 B로 간 적의 진입 변은 표시하되 A에서 따로 진행 중인 상실 경보는 남깁니다.
        var edge = (entry.InsideCell, entry.OutsideCell);
        if (entry.ThreatenedCell == entry.InsideCell) edges[edge] = true;
        else edges.TryAdd(edge, false);
    }

    private void DrawCaptureLossWarnings(BattlefieldGridConfiguration grid, float frontlineBlend)
    {
        if (_threatenedOwnedCells.Count == 0) return;
        var tone = Owner.Style.Enemy;
        float scale = Overview ? .62f : PixelScale;
        bool broadView = Overview || frontlineBlend > .65f;
        float spacing = 32 * scale;
        const double pulseSeconds = 1.2;
        float phase = (float)(Time.unscaledTimeAsDouble % pulseSeconds / pulseSeconds);
        bool reduceMotion = Owner.ReduceHudMotion;
        _cellsWithEntryArrows.Clear();
        DrawInwardPressureArrows(grid, frontlineBlend, scale, phase, reduceMotion, tone);
        _lossWarningPositions.Clear();
        foreach (var marker in Owner.CaptureLossMarkers)
        {
            if (!_threatenedOwnedCells.Contains(marker.CellIndex)) continue;
            if (broadView && _cellsWithEntryArrows.Contains(marker.CellIndex)) continue;
            Vector2 center = Project(marker.Position);
            float radius = (Overview ? 12 : 23) * scale;
            if (!IntersectsView(center, center, radius + 3 * scale)) continue;
            bool nearWarning = false;
            if (broadView)
                foreach (Vector2 drawn in _lossWarningPositions)
                    if ((drawn - center).sqrMagnitude < spacing * spacing) { nearWarning = true; break; }
            if (nearWarning) continue;

            // 남은 상실 시간은 Host 판정에서 읽습니다. 지도 자체에서는 시간을 진행시키지 않습니다.
            Circle(center, radius, 4 * scale, MarkerShadow, 28);
            Arc(center, radius, 2.2f * scale, tone, 90, 90 - 360 * marker.Remaining, 28);
            _lossWarningPositions.Add(center);
        }
    }

    private void DrawInwardPressureArrows(BattlefieldGridConfiguration grid, float frontlineBlend, float scale,
        float phase, bool reduceMotion, Color tone)
    {
        if (_frontline == null || _pressureEntryEdges.Count == 0) return;
        Span<TacticalFrontlineGeometry.PressureArrow> arrows = stackalloc TacticalFrontlineGeometry.PressureArrow[3];
        Span<(Vector2 Start, Vector2 End)> outline = stackalloc (Vector2, Vector2)[TacticalFrontlineGeometry.MaximumStrokesPerEdge];
        for (int edgeIndex = 0; edgeIndex < _frontline.OwnedCells.Length; edgeIndex++)
        {
            int cell = _frontline.OwnedCells[edgeIndex];
            int neighbor = _frontline.NeighborCells[edgeIndex];
            if (!_pressureEntryEdges.TryGetValue((cell, neighbor), out bool warnsAboutThisCell)) continue;
            var edge = _boundary[edgeIndex];
            Vector2 center = Project(TacticalCommandController.CaptureCellCenter(grid, cell));
            int segments = 0;
            foreach (var stroke in _frontline.Strokes)
            {
                if (stroke.OwnedCell != cell || stroke.NeighborCell != neighbor) continue;
                outline[segments++] = (Project(stroke.StartAt(frontlineBlend)), Project(stroke.EndAt(frontlineBlend)));
            }
            int count = TacticalFrontlineGeometry.PlacePressureArrows(Project(edge.Start), Project(edge.End),
                center, rectTransform.rect, scale, phase, reduceMotion, outline[..segments], arrows);
            if (count == 0) continue;
            for (int i = 0; i < count; i++)
            {
                var arrow = arrows[i];
                Vector2 headBase = (arrow.Left + arrow.Right) * .5f;
                Vector2 tipOutline = (arrow.Tip - headBase).normalized * (.95f * scale);
                Vector2 wingOutline = (arrow.Left - headBase).normalized * (.75f * scale);
                Line(arrow.Tail, headBase, 3.4f * scale, MarkerShadow);
                Triangle(arrow.Tip + tipOutline, arrow.Left + wingOutline - tipOutline * .45f,
                    arrow.Right - wingOutline - tipOutline * .45f, MarkerShadow);
                Line(arrow.Tail, headBase, 1.7f * scale, tone);
                Triangle(arrow.Tip, arrow.Left, arrow.Right, tone);
            }
            if (warnsAboutThisCell) _cellsWithEntryArrows.Add(cell);
        }
    }

    private void Triangle(Vector2 a, Vector2 b, Vector2 c, Color color)
    {
        if (_mesh.currentVertCount > 59990) return;
        int first = _mesh.currentVertCount;
        _mesh.AddVert(a, color, Vector2.zero);
        _mesh.AddVert(b, color, Vector2.zero);
        _mesh.AddVert(c, color, Vector2.zero);
        _mesh.AddTriangle(first, first + 1, first + 2);
    }
    private void DrawCaptureProgress()
    {
        foreach(var capture in Owner.CaptureMarkers)
        {
            if (!Owner.CanPresentFieldPoint(capture.Position)) continue;
            Vector2 p=Project(capture.Position);float radius=Overview?7:18*PixelScale,w=Overview?2:3*PixelScale;
            Circle(p,radius,w+2*PixelScale,new Color(.025f,.04f,.035f,.94f),32);
            Arc(p,radius,w,Owner.Style.Common.Power,-90,-90+360*capture.Progress,40);
            if(!capture.Holding){Line(p+new Vector2(-3,-4)*PixelScale,p+new Vector2(-3,4)*PixelScale,2*PixelScale,Owner.Style.Common.Power);Line(p+new Vector2(3,-4)*PixelScale,p+new Vector2(3,4)*PixelScale,2*PixelScale,Owner.Style.Common.Power);}
            else if(!Overview)Brackets(p,8*PixelScale,Owner.Style.Common.Power);
        }
    }
    private void Arc(Vector2 p,float radius,float width,Color c,float from,float to,int steps)
    {
        for(int i=0;i<steps;i++){float a=Mathf.Lerp(from,to,i/(float)steps)*Mathf.Deg2Rad,b=Mathf.Lerp(from,to,(i+1)/(float)steps)*Mathf.Deg2Rad;Line(p+new Vector2(Mathf.Cos(a),Mathf.Sin(a))*radius,p+new Vector2(Mathf.Cos(b),Mathf.Sin(b))*radius,width,c);}
    }
    private void DrawRanges()
    {
        foreach(var row in Owner.Turrets)
        {
            if (!Owner.CanPresentFieldPoint(TacticalCommandController.Point(row))) continue;
            bool selected=Owner.IsSelected(row.EntityId);
            if(!(selected || Owner.ShowAllRanges && row.IsActivated && !row.IsDestroyed))continue;
            var p=Project(TacticalCommandController.Point(row));
            var edge=Project(TacticalCommandController.Point(row)+Vector2.right*(float)row.Range);
            float radius=Vector2.Distance(p,edge);if(radius<=0 || !rectTransform.rect.Overlaps(new Rect(p-Vector2.one*radius,Vector2.one*radius*2)))continue;
            var c=selected?Owner.Style.Common.Accent:Owner.StateColor(Owner.StateOf(row));c.a=selected?.85f:.4f;
            Circle(p,radius,(selected?3.4f:2.6f)*PixelScale,new Color(.03f,.045f,.04f,.62f),64);
            Circle(p,radius,(selected?1.8f:1.1f)*PixelScale,c,64);
        }
    }

    private void DrawStatus(Vector2 p,TacticalPresentationRules.TurretState status,Color c,float scale)
    {
        Vector2 S(float x,float y)=>p+new Vector2(x,y)*scale;
        Quad(S(-9,-8),S(9,8),new Color(.035f,.05f,.045f,.94f));
        float w=1.7f*scale;
        switch(status)
        {
            case TacticalPresentationRules.TurretState.Active:
                Circle(p,5*scale,w,c,12);Line(S(0,1),S(0,7),w,c);Disc(S(6,5),2*scale,c);break;
            case TacticalPresentationRules.TurretState.Off:
                Circle(p,5*scale,w,c,12);Line(S(-3,0),S(3,0),w,c);break;
            case TacticalPresentationRules.TurretState.Locked:
                Frame(S(-5,-6),S(5,1),w,c);Line(S(-3,1),S(-3,5),w,c);Line(S(-3,5),S(3,5),w,c);Line(S(3,5),S(3,1),w,c);break;
            case TacticalPresentationRules.TurretState.Cooling:
                Circle(p,6*scale,w,c,12);Line(p,S(0,4),w,c);Line(p,S(3,-2),w,c);break;
            case TacticalPresentationRules.TurretState.NoPower:
                Line(S(2,6),S(-3,0),w,c);Line(S(-3,0),S(3,0),w,c);Line(S(3,0),S(-2,-6),w,c);
                Line(S(-7,6),S(-7,-2),w,c);Disc(S(-7,-5),scale,c);break;
            case TacticalPresentationRules.TurretState.Destroyed:
                Line(S(-5,-5),S(5,5),w,c);Line(S(-5,5),S(5,-5),w,c);break;
            default:
                Quad(S(-4,-4),S(-1,4),c);Quad(S(1,-4),S(4,4),c);break;
        }
    }
    private void Disc(Vector2 p,float radius,Color c)
    {
        if(_mesh.currentVertCount>59940)return;
        int first=_mesh.currentVertCount;_mesh.AddVert(p,c,Vector2.zero);
        for(int n=0;n<=12;n++){float t=n*Mathf.PI*2/12;_mesh.AddVert(p+new Vector2(Mathf.Cos(t),Mathf.Sin(t))*radius,c,Vector2.zero);if(n>0)_mesh.AddTriangle(first,first+n,first+n+1);}
    }
    private Vector2 Project(Vector2 p)
    {
        if (Overview) return TacticalMapMath.Project(p, Owner.WorldBounds, rectTransform.rect);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(rectTransform,Owner.OutputCamera.WorldToScreenPoint(p),null,out var point);
        return point;
    }
    private void Line(Vector2 a, Vector2 b, float width, Color c, Color? endColor = null)
    {
        if (_mesh.currentVertCount > 59990 || !float.IsFinite(a.x + a.y + b.x + b.y)) return;
        Vector2 normal = (b - a).normalized; normal = new Vector2(-normal.y, normal.x) * width * .5f;
        int i = _mesh.currentVertCount;
        Vector2 uv = Vector2.zero;
        _mesh.AddVert(a - normal, c, uv); _mesh.AddVert(a + normal, c, uv);
        _mesh.AddVert(b + normal, endColor ?? c, uv); _mesh.AddVert(b - normal, endColor ?? c, uv);
        _mesh.AddTriangle(i, i + 1, i + 2); _mesh.AddTriangle(i, i + 2, i + 3);
    }
    private void Quad(Vector2 a, Vector2 b, Color c, Vector4 uv = default)
    {
        if (_mesh.currentVertCount > 59990) return;
        int i = _mesh.currentVertCount;
        _mesh.AddVert(a, c, new Vector2(uv.x, uv.y));
        _mesh.AddVert(new Vector2(a.x, b.y), c, new Vector2(uv.x, uv.w));
        _mesh.AddVert(b, c, new Vector2(uv.z, uv.w));
        _mesh.AddVert(new Vector2(b.x, a.y), c, new Vector2(uv.z, uv.y));
        _mesh.AddTriangle(i, i + 1, i + 2); _mesh.AddTriangle(i, i + 2, i + 3);
    }
    private void Frame(Vector2 a, Vector2 b, float w, Color c)
    { Line(a, new Vector2(a.x, b.y), w, c); Line(new Vector2(a.x, b.y), b, w, c); Line(b, new Vector2(b.x, a.y), w, c); Line(new Vector2(b.x, a.y), a, w, c); }
    private void Brackets(Vector2 p, float r, Color c)
    {
        for (int y = -1; y <= 1; y += 2)
        for (int x = -1; x <= 1; x += 2)
        {
            Vector2 corner = p + new Vector2(x, y) * r;
            Line(corner, corner - Vector2.right * (x * r * .4f), 1.6f, c);
            Line(corner, corner - Vector2.up * (y * r * .4f), 1.6f, c);
        }
    }
    private void Circle(Vector2 p, float radius, float width, Color c, int steps)
    {
        Vector2 previous = p + Vector2.right * radius;
        for (int i = 1; i <= steps; i++) { float t = i * Mathf.PI * 2 / steps; Vector2 next = p + new Vector2(Mathf.Cos(t), Mathf.Sin(t)) * radius; Line(previous, next, width, c); previous = next; }
    }
}
