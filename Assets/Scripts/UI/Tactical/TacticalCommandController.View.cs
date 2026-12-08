using System.Collections.Generic;
using System.Linq;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.Presentation;
using UnityEngine;
using UnityEngine.UI;
using EntityId = TeamHJD.Game.Domain.EntityId;

public sealed partial class TacticalCommandController
{
    private const float FieldHoverPaddingPixels = 8f;
    private const float FieldHoverCenterPixels = 42f;
    private readonly List<Collider2D> _fieldHoverHits = new();
    private readonly List<SpriteRenderer> _fieldHoverSprites = new();
    private Image _fieldSelection;
    private FieldTurretBase _fieldHoverVisual;
    private ContactFilter2D _fieldHoverFilter;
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
            if (!CanPresentFieldPoint(Point(row))) continue;
            var point = camera.WorldToScreenPoint(Point(row)); if (point.z < 0) continue;
            float d = ((Vector2)point - screen).sqrMagnitude;
            if (d > distance) continue; distance = d; best = row;
        }
        return best;
    }
    private TurretPresentationSnapshot PickFieldHover(Vector2 pointer, TurretPresentationSnapshot centerTarget)
    {
        var camera = OutputCamera;
        if (camera == null || !camera.pixelRect.Contains(pointer)) return null;

        Vector2 position = ScreenToWorld(pointer);
        float padding = Vector2.Distance(position, ScreenToWorld(pointer + Vector2.right * FieldHoverPaddingPixels));
        if (padding <= 0f) return centerTarget;
        if (!_fieldHoverFilter.useLayerMask)
        {
            _fieldHoverFilter.useTriggers = true;
            _fieldHoverFilter.SetLayerMask(LayerMask.GetMask("Turret", "TurretBase"));
        }

        gameObject.scene.GetPhysicsScene2D().OverlapCircle(position, padding, _fieldHoverFilter, _fieldHoverHits);
        TurretPresentationSnapshot best = null;
        float bestEdgeDistance = float.PositiveInfinity;
        float bestCenterDistance = float.PositiveInfinity;
        foreach (var hit in _fieldHoverHits)
        {
            var turret = hit.GetComponentInParent<FieldTurretBase>();
            if (turret == null || !_localIds.TryGetValue(turret, out var id) || !_byId.TryGetValue(id, out var row) ||
                !CanPresentFieldPoint(Point(row))) continue;

            float edgeDistance = (hit.ClosestPoint(position) - position).sqrMagnitude;
            float centerDistance = (Point(row) - position).sqrMagnitude;
            if (edgeDistance > bestEdgeDistance ||
                (edgeDistance == bestEdgeDistance && centerDistance >= bestCenterDistance)) continue;

            best = row;
            bestEdgeDistance = edgeDistance;
            bestCenterDistance = centerDistance;
        }
        return best ?? centerTarget;
    }

    private void ConfigureFieldTooltip()
    {
        // 기존 HUD 에셋의 정보 컴포넌트를 사용하고, 필드에서는 읽기 전용으로 표시합니다.
        var card = View.Tooltip;
        card.sizeDelta = new Vector2(184, 59);
        if (card.TryGetComponent<Image>(out var backing)) backing.enabled = false;
        if (card.Find("Power") is Transform extraGlyph) extraGlyph.gameObject.SetActive(false);
        foreach (var graphic in card.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
        View.TooltipIcon.enabled = false;
        SetRect(View.TooltipLabel.rectTransform, 0, -3, 184, 25);
        SetRect(View.TooltipHealth.rectTransform, 9, -31, 166, 10);
        SetRect(View.TooltipState.rectTransform, 8, -45, 14, 14);
        SetRect(View.TooltipPower.rectTransform, 24, -43, 160, 19);
        View.TooltipLabel.alignment = TMPro.TextAlignmentOptions.Center;
        View.TooltipPower.fontSize = 16;
        if (View.Prompt.TryGetComponent<Image>(out var key)) MissionUiArt.SkinKey(key, MissionUiArt.KeyFace.Selected);
        var corners = new GameObject("Field turret selection", typeof(RectTransform), typeof(CanvasRenderer), typeof(Image));
        corners.transform.SetParent(View.transform, false);
        corners.transform.SetSiblingIndex(card.GetSiblingIndex());
        _fieldSelection = corners.GetComponent<Image>();
        _fieldSelection.raycastTarget = false;
        MissionUiArt.UseSprite(_fieldSelection, MissionUiArt.TurretSelection, new Color(1, 1, 1, .8f));
        corners.SetActive(false);

        static void SetRect(RectTransform rect, float x, float y, float width, float height)
        {
            rect.anchoredPosition = new Vector2(x, y);
            rect.sizeDelta = new Vector2(width, height);
        }
    }

    private void RefreshHover()
    {
        Vector2 pointer = GameInput.PointerPosition;
        bool overUi = GameInput.IsPointerOverUi();
        var centerTarget = overUi ? null : Pick(pointer, FieldHoverCenterPixels);
        var target = overUi ? null : PickFieldHover(pointer, centerTarget);
        var id = target != null ? target.EntityId : default;
        if (_hovered != id) { _hovered = id; _hoverSince = Time.unscaledTime; }
        bool quiet = Time.unscaledTime - _lastShot >= Style.ShotQuietSeconds && !GameInput.PrimaryPointerIsPressed;
        bool information = (_app?.DisplaySettings.ShowFieldTurretInfo ?? true) && target != null && quiet &&
            Time.unscaledTime - _hoverSince >= Style.HoverDelay;
        if (information && _locals.TryGetValue(id, out var local) &&
            _player.TryGetComponent<PlayerInstallationHealthHud>(out var repair) &&
            repair.IsShowingRepairFor(local.transform))
            information = false;
        View.Tooltip.gameObject.SetActive(information);
        _fieldSelection.gameObject.SetActive(information);
        if (information)
        {
            var state = StateOf(target);
            View.TooltipLabel.text = TurretName(target);
            bool detail = Time.unscaledTime - _hoverSince >= Style.HoverDelay + .3f;
            View.TooltipState.enabled = detail;
            View.TooltipPower.enabled = detail;
            if (detail)
                View.TooltipPower.text = state is TacticalPresentationRules.TurretState.Active or TacticalPresentationRules.TurretState.Off
                    ? $"전력 {target.Power}" : TacticalPresentationRules.Caption(state);
            View.TooltipState.Set(TacticalSymbolGraphic.ForState(state), StateColor(state));
            SetHealth(View.TooltipHealth, target);
            PlaceFieldTooltip(target);
        }
        // 기존 F 구조와 플레이어가 설치한 포탑 회수를 먼저 처리합니다. 같은 입력으로 두 행동을 실행하지 않습니다.
        var skills=_player.GetComponent<PlayerSkillController>();
        bool reserved=_player.HasRescueTarget || (skills!=null && skills.CanRecover && skills.RecoverableTurret!=null);
        var nearby=centerTarget!=null && Vector2.Distance(PlayerPosition,Point(centerTarget))<=Source.InteractionDistance?centerTarget:null;
        float nearest=Source.InteractionDistance;
        if(nearby==null)foreach(var row in _rows)
        {
            float distance=Vector2.Distance(PlayerPosition,Point(row));
            if(distance<=nearest && CanPresentFieldPoint(Point(row)) && StageTurretInteractionRules.CanToggle(row)){nearest=distance;nearby=row;}
        }
        bool near = !reserved && Source.CanOperateTurrets && nearby != null && StageTurretInteractionRules.CanToggle(nearby);
        View.Prompt.gameObject.SetActive(near);
        if (near)
        {
            bool pending = Pending(nearby);
            View.PromptLabel.text = pending ? "…" : "F"; View.PromptAction.sprite = Style.PowerGlyph;
            View.PromptAction.color = pending ? Style.Common.Power : nearby.IsActivated ? Style.Common.Health : StateColor(StateOf(nearby));
            PlaceClamped(View.Prompt, (Vector2)OutputCamera.WorldToScreenPoint(Point(nearby)) + Vector2.down * 44);
            if (!pending && GameInput.WasPressedThisFrame(GameKey.F)) { _selected = nearby.EntityId; ToggleSelected(); }
        }
    }

    private void HideFieldHover()
    {
        View.Tooltip.gameObject.SetActive(false);
        if (_fieldSelection != null) _fieldSelection.gameObject.SetActive(false);
    }

    private void PlaceFieldTooltip(TurretPresentationSnapshot target)
    {
        _locals.TryGetValue(target.EntityId, out var turret);
        if (_fieldHoverVisual != turret)
        {
            _fieldHoverVisual = turret;
            _fieldHoverSprites.Clear();
            if (turret != null) turret.GetComponentsInChildren(true, _fieldHoverSprites);
        }
        Vector2 center = Point(target);
        float left = center.x - 1.15f;
        float right = center.x + 1.15f;
        float top = center.y + 1.4f;
        float bottom = center.y - 1.4f;
        // 총구와 받침의 실제 외곽을 사용합니다. 사거리와 미니맵 렌더러는 제외합니다.
        foreach (var sprite in _fieldHoverSprites)
        {
            if (sprite == null || !sprite.enabled || !sprite.gameObject.activeInHierarchy || sprite.sprite == null ||
                (_fieldHoverFilter.layerMask.value & (1 << sprite.gameObject.layer)) == 0) continue;
            Bounds bounds = sprite.bounds;
            left = Mathf.Min(left, bounds.min.x);
            right = Mathf.Max(right, bounds.max.x);
            top = Mathf.Max(top, bounds.max.y);
            bottom = Mathf.Min(bottom, bounds.min.y);
        }
        var camera = OutputCamera;
        var corners = _fieldSelection.rectTransform;
        var minimum = CanvasPoint(camera.WorldToScreenPoint(new Vector2(left, bottom)));
        var maximum = CanvasPoint(camera.WorldToScreenPoint(new Vector2(right, top)));
        corners.anchoredPosition = (maximum + minimum) * .5f;
        corners.sizeDelta = maximum - minimum + new Vector2(10, 10);
        var card = View.Tooltip;
        float half = card.rect.height * card.localScale.y * .5f;
        float gap = half + 9;
        Vector2 screenTop = camera.WorldToScreenPoint(new Vector2(center.x, top));
        var root = (RectTransform)View.transform;
        if (CanvasPoint(screenTop).y + gap + half <= root.rect.yMax - 16)
            PlaceClamped(card, screenTop, Vector2.up * gap);
        else
            PlaceClamped(card, camera.WorldToScreenPoint(new Vector2(center.x, bottom)), Vector2.down * gap);
    }

    private void PlaceClamped(RectTransform rect, Vector2 screen, Vector2 offset = default)
    {
        var root = (RectTransform)View.transform; Vector2 p = CanvasPoint(screen) + offset; Vector2 half = Vector2.Scale(rect.rect.size,rect.localScale) * .5f;
        p.x = Mathf.Clamp(p.x, root.rect.xMin + half.x + 16, root.rect.xMax - half.x - 16);
        p.y = Mathf.Clamp(p.y, root.rect.yMin + half.y + 16, root.rect.yMax - half.y - 16); rect.anchoredPosition = p;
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
            bool cu = TryControlPosition(out var cuPoint) && IsInMapViewport(OutputCamera.WorldToScreenPoint(cuPoint)); View.ControlMarker.gameObject.SetActive(cu);
            if (cu)
            {
                View.ControlMarker.rectTransform.sizeDelta=Vector2.one*31*readableScale;
                View.ControlMarker.rectTransform.anchoredPosition = WorldCanvasPoint(OutputCamera.WorldToScreenPoint(cuPoint)) + Vector2.up * (29*readableScale)+_cuVitality.Offset(Time.unscaledTime)*readableScale;
            }
        }
        if(Regions!=null && View.TerritoryFill.texture!=null)
        {
            var g=Regions.Definition.Geometry;
            Vector2 a=WorldCanvasPoint(OutputCamera.WorldToScreenPoint(new Vector2((float)g.MinimumX,(float)g.MinimumY)));
            Vector2 b=WorldCanvasPoint(OutputCamera.WorldToScreenPoint(new Vector2((float)g.MaximumX,(float)g.MaximumY)));
            View.TerritoryFill.rectTransform.anchoredPosition=(a+b)*.5f;View.TerritoryFill.rectTransform.sizeDelta=b-a;
        }
        View.WorldGraphic.SetVerticesDirty(); View.OverviewGraphic.SetVerticesDirty();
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
    {float fraction=row.CurrentHealth/(float)Mathf.Max(1,row.MaxHealth);graphic.Set(fraction,HealthTrail(row),HealthColor(fraction));}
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
            if (!CanPresentFieldPoint(Point(row))) continue;
            var point = OutputCamera.WorldToScreenPoint(Point(row));
            if (point.z < 0 || !IsInMapViewport(point)) continue;
            Sprite sprite = Style.GlyphFor(row.DefinitionId.Value); if (sprite == null) continue;
            var icon = View.TurretGlyphs[used++]; icon.gameObject.SetActive(true); icon.sprite = sprite;
            var state=StateOf(row);
            Color tone = state==TacticalPresentationRules.TurretState.Active?Color.Lerp(Style.Common.Text,Style.Active,.3f):
                state==TacticalPresentationRules.TurretState.Off?Style.Common.Text:StateColor(state);
            tone.a = _glyphAlpha; icon.color = tone;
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
        View.OverviewFill.enabled = Regions != null;View.TerritoryFill.enabled=Regions!=null;
        if (Regions == null) return;
        var g = Regions.Definition.Geometry;
        if (_regionTexture == null || _regionTexture.width != g.CellsX*8 || _regionTexture.height != g.CellsY*8)
        {
            if (_regionTexture != null) Destroy(_regionTexture);
            _regionTexture = new Texture2D(g.CellsX*8, g.CellsY*8, TextureFormat.RGBA32, false) { name = "Tactical captured cells", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            _rasterRevision = -1;
        }
        int stateHash=17;for(int i=0;i<g.TotalCellCount;i++)stateHash=unchecked(stateHash*31+(int)StateOfCell(i));
        if (_rasterGrid != Regions.GridId || _rasterRevision != Regions.Revision || _regionMaskHash!=stateHash)
        {
            var pixels = new Color32[_regionTexture.width*_regionTexture.height];
            for(int y=0;y<g.CellsY;y++)for(int x=0;x<g.CellsX;x++)
            {
                var state=StateOfCell(Regions.Definition.GetCellIndex(x,y));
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
            _regionTexture.SetPixels32(pixels); _regionTexture.Apply(false, false); _rasterGrid = Regions.GridId; _rasterRevision = Regions.Revision;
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
