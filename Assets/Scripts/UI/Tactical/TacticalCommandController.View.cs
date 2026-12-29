using System.Collections.Generic;
using System.Linq;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using EntityId = TeamHJD.Game.Domain.EntityId;

public sealed partial class TacticalCommandController
{
    private readonly Dictionary<Image, Image> _turretDetails = new();
    private TacticalGoalArrow _playerHeading;
    private MissionHealthRing _teammateMapRing;
    private readonly List<(Vector2 point, int count)> _labelGroups = new();
    private readonly List<Vector2> _placedEnemyLabels = new();
    internal static readonly Vector2 EnemyBadgeSize = new(60, 24);
    internal const float EnemyBadgeCountOffset = 9;
    private static readonly Vector2[] EnemyLabelOffsets =
    {
        Vector2.zero, new(0, 30), new(-36, 12), new(36, 12), new(0, -42)
    };
    private readonly Vector3[] _uiCorners = new Vector3[4];
    private readonly List<EntityId> _incidents = new();
    private AlertStripView _visibleAlert;
    private float _nextAlertSearch;
    private Texture2D _regionTexture;
    private System.Guid _rasterGrid;
    private long _rasterRevision = -1;
    private int _regionMaskHash;

    private TurretPresentationSnapshot Pick(Vector2 screen, float pixels)
    {
        var camera = OutputCamera; if (camera == null) return null;
        TurretPresentationSnapshot best = null; float distance = pixels * pixels;
        foreach (var row in _rows)
        {
            if (IsOpen ? !KnowsTurret(row) : !CanPresentFieldPoint(Point(row))) continue;
            var point = camera.WorldToScreenPoint(Point(row)); if (point.z < 0) continue;
            float d = ((Vector2)point - screen).sqrMagnitude;
            if (d > distance) continue; distance = d; best = row;
        }
        return best;
    }
    public string Caption(TurretPresentationSnapshot row) => $"T-{_rows.IndexOf(row) + 1:00}  {TurretName(row)}";

    private static string TurretName(TurretPresentationSnapshot row)
    {
        string id = row.DefinitionId.Value.ToLowerInvariant();
        string kind = id.Contains("missile") ? "미사일" : id.Contains("laser") ? "레이저" : id.Contains("canon") || id.Contains("cannon") ? "캐논" : row.DisplayName;
        return $"{kind} Lv.{row.Level}";
    }

    private void ClearUnboundMapView()
    {
        _incidents.Clear();
        foreach (var button in View.Incidents) button.gameObject.SetActive(false);
        RefreshRegionRaster();
        RefreshIntelLabels();
    }

    private void RefreshIncidents()
    {
        if (UsesSharedFieldSight)
        {
            _incidents.Clear();
            foreach (var button in View.Incidents) button.gameObject.SetActive(false);
            return;
        }
        // 포인터가 목록에 있는 동안 순서를 유지해 클릭 직전 대상이 바뀌지 않게 합니다.
        bool keep = IsOpen && View.Incidents.Any(b => RectTransformUtility.RectangleContainsScreenPoint((RectTransform)b.transform, GameInput.PointerPosition));
        if (!keep)
        {
            _incidents.Clear();
            foreach (var r in _rows.Where(r => WasHit(r.EntityId)).OrderBy(r => r.CurrentHealth / (float)Mathf.Max(1, r.MaxHealth))) _incidents.Add(r.EntityId);
            foreach (var r in _rows.Where(r => !r.IsActivated && !r.IsLocked && !r.IsDestroyed && EnemyCount(r) > 0))
                if (!_incidents.Contains(r.EntityId)) _incidents.Add(r.EntityId);
        }
        for (int i = 0; i < View.Incidents.Length; i++)
        {
            bool show = i < _incidents.Count && _byId.TryGetValue(_incidents[i], out _);
            View.Incidents[i].gameObject.SetActive(show); if (!show) continue;
            var row = _byId[_incidents[i]];
            View.IncidentIcons[i].sprite=Style.GlyphFor(row.DefinitionId.Value);
            View.IncidentStates[i].Set(WasHit(row.EntityId)?TacticalSymbolGraphic.Symbol.Impact:TacticalSymbolGraphic.Symbol.Threat,Style.Enemy);
            SetHealth(View.IncidentHealth[i],row);
        }
    }
    private void FocusIncident(int index)
    {
        if (index >= _incidents.Count || !_byId.TryGetValue(_incidents[index], out var row)) return;
        Focus(Point(row)); Select(row.EntityId);
    }
    private void RefreshGoal(bool field)
    {
        bool show = field && !IsOpen && _hasGoal && OutputCamera != null &&
            _player.GetComponent<PlayerSkillController>()?.IsSelectionOpen!=true &&
            !(_app!=null && _app.IsInitialized && _app.LocalInput.IsBlocked);
        View.Goal.gameObject.SetActive(show); if (!show) return;
        var root = (RectTransform)View.transform;
        Vector2 target = CanvasPoint(OutputCamera.WorldToScreenPoint(_goal));
        float readable=1/Mathf.Min(1,Mathf.Max(.1f,View.Canvas.rootCanvas.scaleFactor));
        // HP/CU 표시, 상단 시간, 하단 무기/스킬의 안전 영역 안에서만 방향을 배치합니다.
        var bounds = Rect.MinMaxRect(root.rect.xMin+Mathf.Min(110*readable,root.rect.width*.18f),
            root.rect.yMin+Mathf.Min(250*readable,root.rect.height*.42f),
            root.rect.xMax-Mathf.Min(150*readable,root.rect.width*.22f),root.rect.yMax-Mathf.Min(110*readable,root.rect.height*.2f));
        Vector2 point = target; bool offscreen = !bounds.Contains(target);
        if (offscreen)
        {
            float scale = Mathf.Min(bounds.width * .5f / Mathf.Max(.01f, Mathf.Abs(target.x - bounds.center.x)),
                bounds.height * .5f / Mathf.Max(.01f, Mathf.Abs(target.y - bounds.center.y)));
            point = bounds.center + (target - bounds.center) * scale;
        }
        View.Goal.anchoredPosition = point;
        View.GoalPin.enabled = !offscreen && Style.GoalGlyph != null;
        View.GoalArrow.enabled = offscreen || Style.GoalGlyph == null;
        if(_visibleAlert!=null && _visibleAlert.Group.alpha>.001f)
        {
            ((RectTransform)_visibleAlert.transform).GetWorldCorners(_uiCorners);
            var a=CanvasPoint(RectTransformUtility.WorldToScreenPoint(null,_uiCorners[0]));
            var b=CanvasPoint(RectTransformUtility.WorldToScreenPoint(null,_uiCorners[2]));
            if(new Rect(point-new Vector2(50,30)*readable,new Vector2(100,60)*readable).Overlaps(Rect.MinMaxRect(a.x,a.y,b.x,b.y)))
            {offscreen=true;point.x=target.x>=bounds.center.x?bounds.xMax:bounds.xMin;View.Goal.anchoredPosition=point;View.GoalPin.enabled=false;View.GoalArrow.enabled=true;}
        }
        Vector2 direction=target-CanvasPoint(OutputCamera.WorldToScreenPoint(PlayerPosition));
        View.GoalArrow.rectTransform.localEulerAngles = new Vector3(0, 0, offscreen ? Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90 : 0);
        float t=Mathf.Clamp01((Time.unscaledTime-_goalSetAt)/.22f);t=t*t*(3-2*t);
        View.Goal.localScale=Vector3.one*readable*Mathf.Lerp(.85f,1,t);
        View.GoalLabel.text = $"{Vector2.Distance(PlayerPosition, _goal):0}m";
        if (Vector2.Distance(PlayerPosition, _goal) < 3) ClearGoal();
    }
    /// <summary>카메라 적용 이후의 좌표로 UI를 배치합니다.</summary>
    public void RenderVisuals()
    {
        if (View == null) return;
        float readableScale=1/Mathf.Min(1,Mathf.Max(.1f,View.Canvas.rootCanvas.scaleFactor));
        if (IsOpen)
        {
            RenderViewport();
            RenderTurretGlyphs();
            RenderTacticalDetails();
            RenderEnemyLabels(readableScale);
            Vector3 playerScreen = OutputCamera.WorldToScreenPoint(PlayerPosition);
            View.PlayerMarker.gameObject.SetActive(IsInMapViewport(playerScreen));
            View.PlayerMarker.rectTransform.sizeDelta=Vector2.one*46*readableScale;
            View.PlayerMarker.rectTransform.anchoredPosition = WorldCanvasPoint(playerScreen)+_playerVitality.Offset(Time.unscaledTime)*readableScale;
            if (_playerHeading == null)
            {
                var heading = new GameObject("Player heading", typeof(RectTransform), typeof(TacticalGoalArrow));
                heading.transform.SetParent(View.PlayerMarker.transform, false);
                _playerHeading = heading.GetComponent<TacticalGoalArrow>();
                _playerHeading.rectTransform.sizeDelta = new Vector2(11, 14);
                _playerHeading.color = TeamPingColor;
                _playerHeading.raycastTarget = false;
            }
            Vector2 aim = _player.GetComponent<PlayerInputHandler>()?.AimDirection ?? Vector2.down;
            if (aim.sqrMagnitude > .001f)
            {
                _playerHeading.rectTransform.anchoredPosition = aim * (30 * readableScale);
                _playerHeading.rectTransform.up = aim;
            }
            bool cu = TryControlPosition(out var cuPoint) && IsInMapViewport(OutputCamera.WorldToScreenPoint(cuPoint)); View.ControlMarker.gameObject.SetActive(cu);
            if (cu)
            {
                View.ControlMarker.rectTransform.sizeDelta=Vector2.one*31*readableScale;
                View.ControlMarker.rectTransform.anchoredPosition = WorldCanvasPoint(OutputCamera.WorldToScreenPoint(cuPoint)) + Vector2.up * (29*readableScale)+_cuVitality.Offset(Time.unscaledTime)*readableScale;
            }
            RenderTeammateOnMap(readableScale);
        }
        if(DisplayedRegions!=null && View.TerritoryFill.texture!=null)
        {
            var g=DisplayedRegions.Definition.Geometry;
            Vector2 a=WorldCanvasPoint(OutputCamera.WorldToScreenPoint(new Vector2((float)g.MinimumX,(float)g.MinimumY)));
            Vector2 b=WorldCanvasPoint(OutputCamera.WorldToScreenPoint(new Vector2((float)g.MaximumX,(float)g.MaximumY)));
            View.TerritoryFill.rectTransform.anchoredPosition=(a+b)*.5f;View.TerritoryFill.rectTransform.sizeDelta=b-a;
        }
        View.WorldGraphic.SetVerticesDirty(); View.OverviewGraphic.SetVerticesDirty();
    }

    private void RenderTeammateOnMap(float scale)
    {
        bool available = TryGetTeammate(out var position, out float health);
        Vector2 screen = available ? OutputCamera.WorldToScreenPoint(position) : Vector2.zero;
        bool visible = available && IsInMapViewport(screen);
        RenderPartnerMarker(ref _teammateMapRing, View.WorldClip, visible, visible ? WorldCanvasPoint(screen) : default,
            scale, health);
    }

    private void RenderPartnerMarker(ref MissionHealthRing ring, Transform parent, bool visible,
        Vector2 point, float scale, float health)
    {
        if (ring == null && visible)
        {
            var marker = new GameObject("Field partner", typeof(RectTransform));
            var rect = (RectTransform)marker.transform;
            rect.SetParent(parent, false);
            rect.sizeDelta = Vector2.one * 34;
            ring = MissionHealthRing.Mount(rect, 34);
            var icon = new GameObject("Teammate", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            icon.rectTransform.SetParent(rect, false);
            icon.rectTransform.sizeDelta = Vector2.one * 20;
            icon.sprite = Style.Common.Get("owner_player");
            icon.color = TeamPingColor;
            icon.raycastTarget = false;
        }
        if (ring == null) return;
        var root = (RectTransform)ring.transform.parent;
        root.gameObject.SetActive(visible);
        if (!visible) return;
        root.anchoredPosition = point;
        root.localScale = Vector3.one * scale;
        ring.Set(health, TeamPingColor);
    }

    private void RenderEnemyLabels(float scale)
    {
        if (_visibleAlert == null && Time.unscaledTime >= _nextAlertSearch)
        {
            _nextAlertSearch = Time.unscaledTime + .5f;
            _visibleAlert = FindFirstObjectByType<AlertStripView>();
        }

        _labelGroups.Clear();
        int capacity = Mathf.Min(Style.MaximumEnemyGroups, View.EnemyLabels.Length);
        // 가까이서는 개별 적 표식을 우선하며, 겹친 적이 많을 때만 정확한 수량을 보강합니다.
        int minimumCount = _showGlyphs ? 2 : 4;
        if (UsesSharedFieldSight || _showGlyphs)
        {
            foreach (var group in _groups)
            {
                if (group.Count < minimumCount || !CanPresentFieldPoint(group.Position)) continue;
                Vector3 screen = OutputCamera.WorldToScreenPoint(group.Position);
                if (screen.z < 0 || !IsInMapViewport(screen)) continue;

                Vector2 point = WorldCanvasPoint(screen) + new Vector2(0, 22) * scale;
                int mergeIndex = -1;
                for (int i = 0; i < _labelGroups.Count; i++)
                {
                    var other = _labelGroups[i];
                    if (Mathf.Abs(other.point.x - point.x) >= 66 * scale ||
                        Mathf.Abs(other.point.y - point.y) >= 28 * scale) continue;
                    mergeIndex = i;
                    break;
                }
                if (mergeIndex >= 0)
                {
                    var other = _labelGroups[mergeIndex];
                    int combinedCount = other.count + group.Count;
                    _labelGroups[mergeIndex] = ((other.point * other.count + point * group.Count) / combinedCount, combinedCount);
                }
                else if (_labelGroups.Count < capacity) _labelGroups.Add((point, group.Count));
            }
        }

        int used = 0;
        _placedEnemyLabels.Clear();
        foreach (var group in _labelGroups)
        {
            if (!TryPlaceEnemyLabel(group.point, scale, out var point)) continue;
            _placedEnemyLabels.Add(point);

            var icon = View.EnemyIcons[used];
            icon.gameObject.SetActive(Style.EnemyGlyph != null);
            icon.rectTransform.sizeDelta = Vector2.one * 13 * scale;
            icon.rectTransform.anchoredPosition = point + Vector2.left * (19 * scale);

            var label = View.EnemyLabels[used++];
            label.gameObject.SetActive(true);
            label.text = group.count.ToString();
            label.fontSize = 17 * scale;
            label.alignment = TMPro.TextAlignmentOptions.Center;
            label.rectTransform.sizeDelta = new Vector2(36, 22) * scale;
            label.rectTransform.anchoredPosition = point + Vector2.right * (EnemyBadgeCountOffset * scale);
        }
        for (int i = used; i < View.EnemyLabels.Length; i++)
        {
            View.EnemyLabels[i].gameObject.SetActive(false);
            View.EnemyIcons[i].gameObject.SetActive(false);
        }
    }

    private Color HealthColor(float fraction)=>fraction<.3f?Style.Enemy:fraction<.6f?Style.Common.Power:Style.Active;
    private void SetHealth(TacticalHealthGraphic graphic,TurretPresentationSnapshot row)
    {
        float fraction = row.CurrentHealth / (float)Mathf.Max(1, row.MaxHealth);
        graphic.Set(fraction, HealthTrail(row), graphic == View.DockHealth ? MissionUiArt.Health : HealthColor(fraction));
    }
    private void RenderTacticalDetails()
    {
        var row=Selected;
        if(row!=null && _batch.Count<=1)
        {
            SetHealth(View.DockHealth,row);
            View.TurretIcon.rectTransform.anchoredPosition=new Vector2(8,-12)+HitOffset(row.EntityId);
            View.DockState.rectTransform.anchoredPosition=new Vector2(104,-75)+HitOffset(row.EntityId);
        }
        for(int i=0;i<View.Incidents.Length;i++)
            if(View.Incidents[i].gameObject.activeSelf && i<_incidents.Count && _byId.TryGetValue(_incidents[i],out var incident))
            {
                SetHealth(View.IncidentHealth[i],incident);
                View.IncidentIcons[i].rectTransform.anchoredPosition=new Vector2(10,-5)+HitOffset(incident.EntityId);
                View.IncidentStates[i].rectTransform.anchoredPosition=new Vector2(-12,-9)+HitOffset(incident.EntityId);
            }
        View.FocusCU.interactable=TryControlPosition(out _);
        View.FocusPlayer.GetComponent<TeamHJD.Game.Presentation.UiButtonFeedback>().Icon.color=
            _playerVitality.Impact(Time.unscaledTime)>0?Style.Enemy:Style.Common.Text;
        View.FocusCU.GetComponent<TeamHJD.Game.Presentation.UiButtonFeedback>().Icon.color=
            _cuVitality.Impact(Time.unscaledTime)>0?Style.Enemy:Style.Common.Text;
    }
    private void RenderTurretGlyphs()
    {
        float zoom = _baseSize > 0 ? _size / _baseSize : 1;
        if (_showGlyphs ? zoom < Style.GlyphLeaveZoom : zoom > Style.GlyphEnterZoom) _showGlyphs = !_showGlyphs;
        // 공유 시야 지도는 지형판 자체가 월드 오브젝트를 가리므로 모든 배율에서 도상을 유지합니다.
        _glyphAlpha = Mathf.MoveTowards(_glyphAlpha, UsesSharedFieldSight || _showGlyphs ? 1 : 0, Time.unscaledDeltaTime / .12f);
        _visibleGlyphs.Clear(); int used = 0;
        foreach (var row in _rows)
        {
            if (used >= View.TurretGlyphs.Length || _glyphAlpha <= .001f) break;
            if (!KnowsTurret(row)) continue;
            var point = OutputCamera.WorldToScreenPoint(Point(row));
            if (point.z < 0 || !IsInMapViewport(point)) continue;
            Sprite sprite = Style.GlyphFor(row.DefinitionId.Value); if (sprite == null) continue;
            var icon = View.TurretGlyphs[used++]; icon.gameObject.SetActive(true); icon.sprite = sprite;
            var state = MapStateOf(row);
            Color tone = MapStateColor(state);
            bool current = CanPresentFieldPoint(Point(row));
            float detailBlend = current ? TurretDetailBlend : 0;
            var detailSprite = detailBlend > .001f ? Style.DetailFor(row.DefinitionId.Value) : null;
            if (detailSprite == null || detailSprite == sprite) detailBlend = 0;
            if (detailBlend > 0 && !_turretDetails.ContainsKey(icon))
            {
                var graphic = new GameObject("Close turret illustration", typeof(RectTransform), typeof(Image));
                var rect = (RectTransform)graphic.transform;
                rect.SetParent(icon.transform, false);
                TacticalHudView.FitViewport(rect, new Rect(0, 0, 1, 1));
                var detail = graphic.GetComponent<Image>();
                detail.raycastTarget = false;
                detail.preserveAspect = true;
                _turretDetails.Add(icon, detail);
            }
            if (_turretDetails.TryGetValue(icon, out var close))
            {
                close.enabled = detailBlend > 0;
                close.sprite = detailSprite;
                close.color = new Color(1, 1, 1, _glyphAlpha * detailBlend);
            }
            tone.a = _glyphAlpha * (current ? 1 : .86f) * (1 - detailBlend); icon.color = tone;
            icon.rectTransform.anchoredPosition = WorldCanvasPoint(point)+HitOffset(row.EntityId)/Mathf.Min(1,Mathf.Max(.1f,View.Canvas.rootCanvas.scaleFactor));
            icon.rectTransform.sizeDelta = Vector2.one * Style.GlyphSize / Mathf.Min(1,Mathf.Max(.1f,View.Canvas.rootCanvas.scaleFactor));
            float targetScale=IsSelected(row.EntityId)?1.1f:row.EntityId==_hovered?1.07f:1;
            icon.rectTransform.localScale=Vector3.Lerp(icon.rectTransform.localScale,Vector3.one*targetScale,1-Mathf.Exp(-18*Time.unscaledDeltaTime));
            if (_glyphAlpha > .5f) _visibleGlyphs.Add(row.EntityId);
        }
        for (int i = used; i < View.TurretGlyphs.Length; i++) View.TurretGlyphs[i].gameObject.SetActive(false);
    }
    private bool LabelCovered(Vector2 point)
    {
        point = ((RectTransform)View.transform).InverseTransformPoint(View.WorldClip.TransformPoint(point));
        float scale=1/Mathf.Min(1,Mathf.Max(.1f,View.Canvas.rootCanvas.scaleFactor));
        Vector2 size = EnemyBadgeSize * scale;
        var label = new Rect(point - size * .5f, size);
        // 수량 카드가 터렛 도상·상태·HP와 Player/CU 표식을 가리지 않게 합니다.
        foreach(var row in _rows)
        {
            Vector2 world = Point(row);
            if (!CanPresentFieldPoint(world)) continue;
            Vector2 p=CanvasPoint(OutputCamera.WorldToScreenPoint(world));
            if(label.Overlaps(new Rect(p-new Vector2(24,44)*scale,new Vector2(48,70)*scale)))return true;
        }
        Vector2 player=CanvasPoint(OutputCamera.WorldToScreenPoint(PlayerPosition));
        if(label.Overlaps(new Rect(player-new Vector2(27,31)*scale,new Vector2(54,58)*scale)))return true;
        if(TryControlPosition(out var cu))
        {
            Vector2 p=CanvasPoint(OutputCamera.WorldToScreenPoint(cu));
            if(label.Overlaps(new Rect(p-new Vector2(30,30)*scale,new Vector2(60,70)*scale)))return true;
        }
        if (Covers(View.Dock) || Covers(View.UpgradeDrawer) || Covers((RectTransform)View.Overview.parent) || Covers((RectTransform)View.Close.transform) ||
            Covers(View.SettingsDrawer) || Covers((RectTransform)View.MapSettings.transform) || Covers(View.VitalsStrip)) return true;
        foreach (var b in View.Incidents) if (Covers((RectTransform)b.transform)) return true;
        if(Covers((RectTransform)View.AutoActivate.transform) || Covers((RectTransform)View.BatchActivate.transform) ||
            Covers((RectTransform)View.BatchDeactivate.transform) || Covers((RectTransform)View.SelectMultiple.transform) ||
            Covers((RectTransform)View.FocusPlayer.transform) || Covers((RectTransform)View.FocusCU.transform))return true;
        if(_visibleAlert!=null && _visibleAlert.Group.alpha>.001f && Covers((RectTransform)_visibleAlert.transform))return true;
        return false;
        bool Covers(RectTransform r)
        {
            if (r == null || !r.gameObject.activeInHierarchy) return false;
            r.GetWorldCorners(_uiCorners);
            Vector2 a = CanvasPoint(RectTransformUtility.WorldToScreenPoint(null, _uiCorners[0]));
            Vector2 b = CanvasPoint(RectTransformUtility.WorldToScreenPoint(null, _uiCorners[2]));
            return label.Overlaps(Rect.MinMaxRect(a.x, a.y, b.x, b.y));
        }
    }
    private bool TryPlaceEnemyLabel(Vector2 origin,float scale,out Vector2 point)
    {
        foreach(var offset in EnemyLabelOffsets)
        {
            point=origin+offset*scale;
            var area=View.WorldClip.rect;
            Vector2 half = EnemyBadgeSize * (.5f * scale);
            if (!area.Contains(point - half) || !area.Contains(point + half) || LabelCovered(point)) continue;
            bool overlaps = false;
            foreach (var other in _placedEnemyLabels)
                if (Mathf.Abs(other.x - point.x) < (EnemyBadgeSize.x + 4) * scale &&
                    Mathf.Abs(other.y - point.y) < (EnemyBadgeSize.y + 4) * scale)
                {
                    overlaps = true;
                    break;
                }
            if(!overlaps)return true;
        }
        point=default;return false;
    }
    private void RenderViewport()
    {
        Rect viewport = OutputCamera.rect;
        TacticalHudView.FitViewport(View.WorldClip, viewport);
        Set(View.ViewportMatte[0], Rect.MinMaxRect(0, 0, viewport.xMin, 1));
        Set(View.ViewportMatte[1], Rect.MinMaxRect(viewport.xMax, 0, 1, 1));
        Set(View.ViewportMatte[2], Rect.MinMaxRect(viewport.xMin, 0, viewport.xMax, viewport.yMin));
        Set(View.ViewportMatte[3], Rect.MinMaxRect(viewport.xMin, viewport.yMax, viewport.xMax, 1));

        static void Set(RectTransform target, Rect bounds)
        {
            target.gameObject.SetActive(bounds.width > .0001f && bounds.height > .0001f);
            TacticalHudView.FitViewport(target, bounds);
        }
    }
    private void RefreshRegionRaster()
    {
        bool terrain = !UsesSharedFieldSight && Style.OverviewTerrain != null && gameObject.scene.path == Style.TerrainScene &&
            Mathf.Abs(WorldBounds.x - Style.TerrainBounds.x) < .01f && Mathf.Abs(WorldBounds.y - Style.TerrainBounds.y) < .01f &&
            Mathf.Abs(WorldBounds.width - Style.TerrainBounds.width) < .01f && Mathf.Abs(WorldBounds.height - Style.TerrainBounds.height) < .01f;
        View.OverviewTerrain.enabled = terrain;
        if (terrain)
        {
            View.OverviewTerrain.texture = Style.OverviewTerrain;
            Rect terrainFit = TacticalMapMath.Fit(View.Overview.rect, WorldBounds);
            View.OverviewTerrain.rectTransform.anchoredPosition = terrainFit.center; View.OverviewTerrain.rectTransform.sizeDelta = terrainFit.size;
        }
        var regions = DisplayedRegions;
        View.OverviewFill.enabled = regions != null;View.TerritoryFill.enabled=regions!=null;
        if (regions == null) return;
        var g = regions.Definition.Geometry;
        if (_regionTexture == null || _regionTexture.width != g.CellsX*8 || _regionTexture.height != g.CellsY*8)
        {
            if (_regionTexture != null) Destroy(_regionTexture);
            _regionTexture = new Texture2D(g.CellsX*8, g.CellsY*8, TextureFormat.RGBA32, false) { name = "Tactical captured cells", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            _rasterRevision = -1;
        }
        int stateHash=17;for(int i=0;i<g.TotalCellCount;i++)stateHash=unchecked(stateHash*31+(int)StateOfCell(i));
        if (_rasterGrid != regions.GridId || _rasterRevision != regions.Revision || _regionMaskHash!=stateHash)
        {
            var pixels = new Color32[_regionTexture.width*_regionTexture.height];
            for(int y=0;y<g.CellsY;y++)for(int x=0;x<g.CellsX;x++)
            {
                var state=StateOfCell(regions.Definition.GetCellIndex(x,y));
                // RGBA는 각각 점유·점유 가능·확보 중·잠김 마스크입니다. 점유 불가 지형은 모든 채널을 비웁니다.
                Color32 c = state switch
                {
                    TacticalPresentationRules.CellState.Captured => new Color32(255, 0, 0, 0),
                    TacticalPresentationRules.CellState.Available => new Color32(0, 255, 0, 0),
                    TacticalPresentationRules.CellState.Capturing => new Color32(0, 0, 255, 0),
                    TacticalPresentationRules.CellState.Locked => new Color32(0, 0, 0, 255),
                    _ => default
                };
                for(int yy=0;yy<8;yy++)for(int xx=0;xx<8;xx++)pixels[(y*8+yy)*_regionTexture.width+x*8+xx]=c;
            }
            _regionMaskHash=stateHash;
            _regionTexture.SetPixels32(pixels); _regionTexture.Apply(false, false); _rasterGrid = regions.GridId; _rasterRevision = regions.Revision;
        }
        View.OverviewFill.texture = _regionTexture;View.TerritoryFill.texture=_regionTexture;
        Rect regionBounds = Rect.MinMaxRect((float)g.MinimumX, (float)g.MinimumY, (float)g.MaximumX, (float)g.MaximumY);
        bool visible = TacticalMapMath.TryRasterPlacement(regionBounds, WorldBounds, View.Overview.rect, out Rect fit, out Rect uv);
        View.OverviewFill.enabled = visible;
        if (visible)
        {
            View.OverviewFill.uvRect = uv;
            View.OverviewFill.rectTransform.anchoredPosition = fit.center; View.OverviewFill.rectTransform.sizeDelta = fit.size;
        }
    }
}
