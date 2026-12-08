using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Sprites;
using UnityEngine.UI;

/// <summary>전체도는 공용 좌표를 그리며 별도 Camera/AudioListener/게임 원본을 만들지 않습니다.</summary>
[DefaultExecutionOrder(1100)]
[RequireComponent(typeof(CanvasRenderer))]
public sealed class TacticalMapGraphic : MaskableGraphic
{
    public TacticalHudView View;
    public bool Overview, Field;
    private TacticalCommandController Owner => View != null ? View.Owner : null;
    private const float HoverRangeSeconds = 0.8f;
    private const double HoverRangeHoldSeconds = 2.0;
    private readonly List<(TurretPresentationSnapshot Turret, float Progress, double? ShrinkAt)> _hoverRanges = new();
    private Sprite _hoverRangeSprite;
    private Vector4 _hoverRangeUv;
    private Vector2 _solidUv;
    private VertexHelper _mesh;
    private RegionGridSnapshot _boundarySnapshot;
    private IReadOnlyList<RegionBoundarySegment> _boundary = Array.Empty<RegionBoundarySegment>();
    private IReadOnlyList<RegionBoundarySegment> _unlockBoundary = Array.Empty<RegionBoundarySegment>();
    private readonly List<Vector2> _lockSymbols = new();
    public override Texture mainTexture =>
        Field && _hoverRangeSprite != null ? _hoverRangeSprite.texture : base.mainTexture;

    private void LateUpdate()
    {
        if (!Overview && !Field && Owner != null) Owner.RenderVisuals();
        if (Field)
        {
            Owner?.RenderFacilityWarnings();
            RefreshHoverRangeSprite();
            UpdateHoverRanges();
            SetVerticesDirty();
            Owner?.RenderSharedFieldSight();
        }
    }

    protected override void OnDisable()
    {
        _hoverRanges.Clear();
        base.OnDisable();
    }

    private void RefreshHoverRangeSprite()
    {
        var owner = Owner;
        Sprite sprite = owner != null && owner.Style != null ? owner.Style.HoverRangeSprite : null;
        if (_hoverRangeSprite == sprite) return;

        _hoverRangeSprite = sprite;
        _hoverRangeUv = sprite != null ? DataUtility.GetOuterUV(sprite) : default;
        _solidUv = new Vector2(
            (_hoverRangeUv.x + _hoverRangeUv.z) * .5f, (_hoverRangeUv.y + _hoverRangeUv.w) * .5f); // 원의 중앙 흰색 픽셀을 괄호에 사용합니다.
        SetMaterialDirty();
    }

    private void UpdateHoverRanges()
    {
        var owner = Owner;
        if (_hoverRangeSprite == null || owner == null || !owner.isActiveAndEnabled || owner.IsOpen ||
            owner.IsTransitioning || HudPresentationVisibility.IsSuppressed ||
            !View.ToggleMap.gameObject.activeInHierarchy)
        {
            _hoverRanges.Clear();
            return;
        }

        var hovered = owner.Hovered;
        double now = Time.unscaledTimeAsDouble;
        float step = Time.unscaledDeltaTime / HoverRangeSeconds;
        bool hasHoveredRange = false;
        for (int i = _hoverRanges.Count - 1; i >= 0; i--)
        {
            var range = _hoverRanges[i];
            bool isHovered = hovered != null && range.Turret.EntityId == hovered.EntityId;
            if (isHovered)
            {
                range.Turret = hovered;
                range.ShrinkAt = null;
                hasHoveredRange = true;
            }

            bool show = !range.ShrinkAt.HasValue || now < range.ShrinkAt.Value;
            range.Progress = Mathf.MoveTowards(range.Progress, show ? 1f : 0f, step);
            if (!isHovered && !range.ShrinkAt.HasValue)
                range.ShrinkAt = now + (1f - range.Progress) * HoverRangeSeconds + HoverRangeHoldSeconds;

            if (show || range.Progress > 0f)
                _hoverRanges[i] = range;
            else
                _hoverRanges.RemoveAt(i);
        }
        if (hovered != null && !hasHoveredRange)
            _hoverRanges.Add((hovered, Mathf.Min(1f, step), null));
    }

    protected override void OnPopulateMesh(VertexHelper mesh)
    {
        mesh.Clear(); _mesh = mesh; var owner = Owner;
        if (owner == null || owner.OutputCamera == null || (!Field && !owner.IsOpen)) return;
        if (Field)
        {
            if (owner.IsOpen) return;
            DrawHoverRanges();
            DrawFacilityWarnings();
            var hover = owner.Hovered;
            if (hover != null && View.ToggleMap.gameObject.activeSelf) Brackets(Project(TacticalCommandController.Point(hover)), 20, owner.Style.Common.Accent);
            return;
        }
        var regions = owner.Regions;

        if (regions != null)
        {
            if (_boundarySnapshot == null || _boundarySnapshot.MatchId != regions.MatchId ||
                _boundarySnapshot.GridId != regions.GridId || _boundarySnapshot.Revision != regions.Revision ||
                !ReferenceEquals(_boundarySnapshot.Definition, regions.Definition))
            {
                _boundary = RegionBoundaryGeometry.Build(regions);
                _unlockBoundary = RegionBoundaryGeometry.BuildUnlockBoundary(regions);
                _boundarySnapshot = regions;
            }

            DrawTerritoryEdges();
        }

        if (!Overview) DrawRanges();
        DrawCaptureProgress();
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
        if (owner.TeamPings != null && owner.TeamPings.TryLatest(false, out var ping, out float remaining))
        {
            var color = TacticalCommandController.TeamPingColor;
            color.a = Mathf.Clamp01(remaining);
            Vector2 point = Project(ping);
            float scale = Overview ? .54f : PixelScale;
            float ripple = Mathf.Repeat(Time.unscaledTime * 1.4f, 1);
            Diamond(point, 7 * scale, MarkerShadow);
            Diamond(point, 4 * scale, color);
            color.a *= 1 - ripple * .7f;
            Circle(point, Mathf.Lerp(10, 23, ripple) * scale, 1.5f * scale, color, 24);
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
            if (warning.Until <= now) continue;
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

    private void DrawTerritoryEdges()
    {
        Color capture = Color.Lerp(Owner.Style.Territory, Owner.Style.Active, .65f);
        capture.a = .95f;
        Color available = Owner.Style.Common.Power;
        available.a = .83f;
        float scale = Overview ? .7f : PixelScale;
        // 확정 점유는 Field와 동일한 월드 외곽선입니다. 해금 경계만 점선으로 구별합니다.
        foreach (var edge in _boundary)
        {
            Vector2 start = Project(edge.Start);
            Vector2 end = Project(edge.End);
            if (!IntersectsView(start, end, 4 * scale)) continue;
            Line(start, end, 4 * scale, MarkerShadow);
            Line(start, end, 2 * scale, capture);
        }
        _lockSymbols.Clear();
        foreach (var edge in _unlockBoundary)
        {
            Vector2 start = Project(edge.Start);
            Vector2 end = Project(edge.End);
            if (!IntersectsView(start, end, 3 * scale)) continue;
            float length = Vector2.Distance(start, end);
            if (length < .01f) continue;

            int dashCount = Mathf.Clamp(Mathf.RoundToInt(length / (13 * scale)), 1, 48);
            for (int i = 0; i < dashCount; i++)
            {
                float from = (i + .14f) / dashCount;
                float to = (i + .81f) / dashCount;
                Vector2 a = Vector2.Lerp(start, end, from);
                Vector2 b = Vector2.Lerp(start, end, to);
                Line(a, b, 3 * scale, MarkerShadow);
                Line(a, b, 1.35f * scale, available);
            }
            if (!Overview) DrawBoundaryLock((start + end) * .5f, scale, available);
        }
    }

    private void DrawBoundaryLock(Vector2 center, float scale, Color color)
    {
        if (!rectTransform.rect.Contains(center)) return;
        float spacing = 69 * scale;
        foreach (Vector2 placed in _lockSymbols)
            if ((placed - center).sqrMagnitude < spacing * spacing) return;
        _lockSymbols.Add(center);

        Disc(center, 10 * scale, MarkerShadow);
        Vector2 At(float x, float y) => center + new Vector2(x, y) * scale;
        Frame(At(-4.5f, -5), At(4.5f, 1), 1.3f * scale, color);
        Line(At(-2.7f, 1), At(-2.7f, 5), 1.3f * scale, color);
        Line(At(-2.7f, 5), At(2.7f, 5), 1.3f * scale, color);
        Line(At(2.7f, 5), At(2.7f, 1), 1.3f * scale, color);
        Line(At(0, -1), At(0, -3), 1.3f * scale, color);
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
            if (!Owner.CanPresentFieldPoint(world)) continue;

            Vector2 point = Project(world);
            if (!rectTransform.rect.Overlaps(new Rect(point - Vector2.one * 25, Vector2.one * 50))) continue;
            float scale = Overview ? .52f : PixelScale;
            point += Owner.HitOffset(row.EntityId) * (Overview ? .38f : scale);
            var state = Owner.StateOf(row);
            Color tone = Owner.StateColor(state);
            bool hasGlyph = !Overview && Owner.HasTurretGlyph(row.EntityId);
            if (hasGlyph && Owner.UsesSharedFieldSight)
            {
                float radius = (Owner.Style.GlyphSize * .5f + 1) * scale;
                Disc(point, radius, MarkerShadow);
                tone.a = .65f;
                Circle(point, radius, 1.25f * scale, tone, 12);
                tone = Owner.StateColor(state);
            }
            bool statusAtCenter = Overview || Owner.UsesSharedFieldSight && !hasGlyph;
            DrawStatus(statusAtCenter ? point : point + Vector2.down * (24 * scale), state, tone, scale);
            bool selected = Owner.IsSelected(row.EntityId);
            bool hovered = !Overview && Owner.Hovered?.EntityId == row.EntityId;
            if (selected || hovered)
                Brackets(point, Overview ? 7 : 19 * scale,
                    selected ? Owner.Style.Common.Accent : Owner.Style.Common.Text);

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

    private void DrawHoverRanges()
    {
        foreach (var range in _hoverRanges)
        {
            Vector2 position = TacticalCommandController.Point(range.Turret);
            if (!Owner.CanPresentFieldPoint(position)) continue;
            Vector2 center = Project(position);
            Vector2 edge = Project(position + Vector2.right * (float)range.Turret.Range);
            float radius = Vector2.Distance(center, edge) * Mathf.SmoothStep(0f, 1f, range.Progress);
            Vector2 halfSize = Vector2.one * radius;
            if (radius <= 0f ||
                !rectTransform.rect.Overlaps(new Rect(center - halfSize, halfSize * 2f))) continue;

            Quad(center - halfSize, center + halfSize, Owner.Style.HoverRangeTint, _hoverRangeUv);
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
    private void Line(Vector2 a, Vector2 b, float width, Color c)
    {
        if (_mesh.currentVertCount > 59990 || !float.IsFinite(a.x + a.y + b.x + b.y)) return;
        Vector2 normal = (b - a).normalized; normal = new Vector2(-normal.y, normal.x) * width * .5f;
        int i = _mesh.currentVertCount;
        Vector2 uv = Field ? _solidUv : Vector2.zero;
        _mesh.AddVert(a - normal, c, uv); _mesh.AddVert(a + normal, c, uv);
        _mesh.AddVert(b + normal, c, uv); _mesh.AddVert(b - normal, c, uv);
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
