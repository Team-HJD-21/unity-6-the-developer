using System;
using System.Collections.Generic;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Presentation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

/// <summary>같은 월드 시야 텍스처를 출력 카메라와 두 지도에 각자 투영합니다.</summary>
internal sealed class FieldMapSurfaces : IDisposable
{
    private readonly TacticalHudView _view;
    private readonly TacticalHudStyle _style;
    private FieldTerrainCapture _terrain;
    private readonly Surface _field, _tactical, _overview, _mini;
    private readonly TacticalGoalArrow _player;
    private MissionHealthRing _teammateMiniRing;
    private readonly Image _controlUnit;
    private readonly TacticalGoalArrow _controlDirection;
    private readonly RectTransform _navigator;
    private readonly TacticalSymbolGraphic _teamPingMarker;
    private readonly TacticalSymbolGraphic _fieldTeamPing;
    private readonly TacticalGoalArrow _fieldPingBearing;
    private readonly float _navigatorHeight;
    private readonly List<Image> _markers = new();
    private readonly List<(TacticalSymbolGraphic Symbol, TacticalGoalArrow Direction, MissionHealthRing Health)> _warningMarkers = new();
    private MissionHealthRing _minimapAlarm;
    private Material _edgeMaterial;
    private readonly Material _regionMaterial, _originalRegionMaterial;
    private readonly LocalMinimapGraphic _minimapInput;
    private readonly TMP_Text _scaleLabel;
    private readonly Image _scaleLine;
    private readonly RectTransform _scalePlate;
    private readonly RectTransform _statusChip;
    private bool _insideMini;
    private int _scaleMeters;
    internal RectTransform LocalMinimapRect => _mini.Rect;
    internal RectTransform LocalMinimapScaleRect => _scalePlate;

    public FieldMapSurfaces(TacticalHudView view, TacticalHudStyle style)
    {
        _view = view;
        _style = style;
        _navigator = (RectTransform)view.Overview.parent;
        _navigatorHeight = _navigator.sizeDelta.y;
        PlaceNavigatorButton(view.FocusPlayer, 34);
        PlaceNavigatorButton(view.FocusCU, 84);
        PlaceNavigatorButton(view.ClearGoal, 256);
        if (view.FieldStatusContent != null)
        {
            var chip = AddGraphic<Image>("Region state backing", view.FieldStatusContent, new Vector2(264, 32));
            chip.sprite = style.Common.Get("panel_surface");
            chip.type = Image.Type.Sliced;
            chip.color = new Color(.46f, .54f, .53f, .93f);
            chip.transform.SetAsFirstSibling();
            _statusChip = chip.rectTransform;
            view.FieldStatusLabel.font = style.Common.BodyFont;
            view.FieldStatusLabel.fontSharedMaterial = style.Common.BodyFont.material;
            view.FieldStatusLabel.fontSize = 20;
            view.FieldStatusLabel.textWrappingMode = TextWrappingModes.NoWrap;
        }
        _originalRegionMaterial = view.TerritoryFill.material;
        _regionMaterial = new Material(_originalRegionMaterial);
        view.TerritoryFill.material = view.OverviewFill.material = _regionMaterial;
        var material = Resources.Load<Material>("Core/FieldMapMaterial");
        _field = new Surface("Field fog", (RectTransform)view.transform, material, 0);
        _field.Rect.SetAsFirstSibling();
        _tactical = new Surface("Shared tactical terrain", view.WorldClip, material, 1);
        Stretch(_tactical.Rect);
        _tactical.Rect.SetAsFirstSibling();
        _overview = new Surface("Shared overview terrain", view.Overview, material, 1);
        _overview.Rect.SetSiblingIndex(1);
        _mini = new Surface("Local minimap", (RectTransform)view.transform, material, 2);
        _mini.Rect.anchorMin = _mini.Rect.anchorMax = Vector2.one;
        _minimapInput = (LocalMinimapGraphic)_mini.Image;
        _minimapInput.Configure(style.LocalMapRadius, style.LocalMapCursor,
            () => view.Owner?.Open(), offset => view.Owner?.ShareMinimapPoint(offset),
            () => view.Owner?.TeamPings?.CanShare == true);

        var scale = AddGraphic<Image>("Map scale plate", _mini.Rect, new Vector2(80, 27));
        scale.sprite = style.Common.Get("panel_surface");
        scale.type = Image.Type.Sliced;
        scale.color = new Color(.13f, .18f, .19f, .98f);
        _scalePlate = scale.rectTransform;
        _scaleLine = AddGraphic<Image>("Map scale", _scalePlate, new Vector2(20, 1.5f));
        _scaleLine.rectTransform.anchoredPosition = new Vector2(0, 8);
        _scaleLine.color = new Color(.87f, .90f, .85f, .8f);
        _scaleLabel = AddGraphic<TextMeshProUGUI>("Map scale distance", _scalePlate, new Vector2(68, 20));
        _scaleLabel.rectTransform.anchoredPosition = new Vector2(0, -3);
        _scaleLabel.font = style.Common.LabelFont;
        _scaleLabel.alignment = TextAlignmentOptions.Center;
        _scaleLabel.fontSize = 15;
        _scaleLabel.color = style.Common.Text;
        _player = AddGraphic<TacticalGoalArrow>("Local heading", _mini.Rect, new Vector2(17, 21));
        _player.color = style.Common.Text;
        AddMarkerOutline(_player);
        _teamPingMarker = AddGraphic<TacticalSymbolGraphic>("Team location ping", _mini.Rect, Vector2.one * 20);
        _teamPingMarker.gameObject.SetActive(false);
        AddMarkerOutline(_teamPingMarker);
        var fieldRoot = (RectTransform)view.transform;
        _fieldTeamPing = AddGraphic<TacticalSymbolGraphic>("Field team location ping", fieldRoot, Vector2.one * 34);
        AddMarkerOutline(_fieldTeamPing);
        _fieldTeamPing.gameObject.SetActive(false);
        _fieldPingBearing = AddGraphic<TacticalGoalArrow>("Team ping bearing", _fieldTeamPing.rectTransform, new Vector2(13, 19));
        AddMarkerOutline(_fieldPingBearing);
        _controlUnit = AddGraphic<Image>("Known CU", _mini.Rect, Vector2.one * 24);
        _controlUnit.sprite = style.ControlGlyph != null ? style.ControlGlyph : style.Common.Get("owner_cu");
        _controlUnit.preserveAspect = true;
        _controlUnit.color = style.Common.Power;
        AddMarkerOutline(_controlUnit);
        _controlDirection = AddGraphic<TacticalGoalArrow>("CU bearing", _mini.Rect, new Vector2(14, 13));
        _controlDirection.color = style.Common.Power;
        AddMarkerOutline(_controlDirection);
        var north = AddGraphic<TextMeshProUGUI>("North", _mini.Rect, new Vector2(22, 20));
        north.font = style.Common.BodyFont;
        north.text = "N";
        north.fontSize = 15;
        north.alignment = TextAlignmentOptions.Center;
        north.color = style.Common.Text;
        north.rectTransform.anchorMin = north.rectTransform.anchorMax = new Vector2(.5f, 1f);
        north.rectTransform.anchoredPosition = new Vector2(0, 9f);
    }

    internal void LayoutRegionStatus()
    {
        if (_statusChip == null) return;
        float width = Mathf.Clamp(_view.FieldStatusLabel.preferredWidth, 36, 165);
        _statusChip.sizeDelta = new Vector2(width + 52, 34);
        _view.FieldStatusLabel.rectTransform.anchoredPosition = new Vector2(13, 0);
        _view.FieldStatusIcon.rectTransform.anchoredPosition = new Vector2(-width * .5f - 5, 0);
        _view.FieldStatusIcon.rectTransform.sizeDelta = new Vector2(22, 22);
    }

    public void Render(TacticalCommandController owner, FieldVisibility sight, bool showFog, bool showMini,
        bool showOverview, bool debugReveal, float hudScale, bool compact)
    {
        var camera = owner.OutputCamera;
        bool mapCamera = showFog && owner.IsOpen;
        if ((showMini || mapCamera || showOverview) && owner.gameObject.scene.path == TeamHJD.Game.Bootstrap.AppRoot.DefaultStage1Scene)
        {
            _terrain ??= new FieldTerrainCapture(owner.gameObject.scene);
            _terrain.Update(sight.Bounds, owner.CurrentCameraRect, mapCamera && owner.ShowScenery, owner.MapTerrainBlur);
        }
        if (showFog)
        {
            Rect field = owner.CurrentCameraRect;
            TacticalHudView.FitViewport(_field.Rect, camera.rect);
            _field.Paint(sight, _style, field, debugReveal);
            if (mapCamera) _tactical.Paint(sight, _style, field, debugReveal, owner.ShowScenery, blur: owner.MapTerrainBlur, terrain: _terrain, closeView: true);
        }
        _field.SetVisible(showFog);
        _tactical.SetVisible(mapCamera);
        var geometry = owner.Regions?.Definition.Geometry;
        if (geometry != null && owner.IsOpen)
        {
            var regionBounds = new Vector4((float)geometry.MinimumX, (float)geometry.MinimumY,
                (float)(geometry.MaximumX - geometry.MinimumX), (float)(geometry.MaximumY - geometry.MinimumY));
            Rect vision = sight.Bounds;
            var surface = owner.TerritorySurface;
            if (_edgeMaterial == null && surface != null && surface.LandMask != null)
            {
                _regionMaterial.SetTexture("_LandMask", surface.LandMask);
                _regionMaterial.SetTexture("_ShoreDistance", surface.ShoreDistance);
                _regionMaterial.SetVector("_LandBounds", surface.LandBounds);
                _edgeMaterial = new Material(_regionMaterial) { name = "Tactical land edges" };
                _edgeMaterial.SetFloat("_EdgeMode", 1);
                _view.WorldGraphic.material = _view.OverviewGraphic.material = _edgeMaterial;
            }
            if (_edgeMaterial != null) _edgeMaterial.SetFloat("_EdgeMotion", owner.ReduceHudMotion ? 0 : 1);
            _regionMaterial.SetVector("_RegionBounds", regionBounds);
            _regionMaterial.SetVector("_VisionBounds", new Vector4(vision.x, vision.y, vision.width, vision.height));
            _regionMaterial.SetTexture("_FieldSight", sight.Mask);
            _regionMaterial.SetVector("_SightCircle", sight.ObserverCircle);
            _regionMaterial.SetFloat("_ApplyFieldSight", debugReveal ? 0 : 1);
        }
        _view.Overview.gameObject.SetActive(showOverview);
        if (owner.IsOpen)
        {
            var nav = _navigator.sizeDelta;
            nav.y = showOverview || (_view.SettingsDrawer != null && _view.SettingsDrawer.gameObject.activeSelf) ? _navigatorHeight : 50;
            _navigator.sizeDelta = nav;
        }
        _view.OverviewTerrain.enabled = false;
        if (showOverview)
        {
            Rect fit = TacticalMapMath.Fit(_view.Overview.rect, owner.WorldBounds);
            _overview.Rect.anchoredPosition = fit.center;
            _overview.Rect.sizeDelta = fit.size;
            _overview.Paint(sight, _style, owner.WorldBounds, debugReveal, owner.ShowScenery, blur: 1, terrain: _terrain);
        }
        _overview.SetVisible(showOverview);
        _mini.SetVisible(showMini);
        if (showMini) RenderMini(owner, sight, debugReveal, hudScale, compact);
        RenderFieldTeamPing(owner, showFog && !owner.IsOpen, hudScale);
    }

    private void RenderFieldTeamPing(TacticalCommandController owner, bool field, float hudScale)
    {
        Vector2 ping = default;
        float remaining = 0;
        bool show = field && owner.CanRenderFacilityWarnings && owner.TeamPings != null &&
            owner.TeamPings.TryLatest(false, out ping, out remaining);
        _fieldTeamPing.gameObject.SetActive(show);
        if (!show) return;
        var root = (RectTransform)_view.transform;
        var screen = (Vector2)owner.OutputCamera.WorldToScreenPoint(ping);
        RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, null, out var point);
        float margin = 91 * hudScale;
        var safe = Rect.MinMaxRect(root.rect.xMin + margin, root.rect.yMin + 2 * margin,
            root.rect.xMax - margin, root.rect.yMax - margin);
        var visiblePoint = new Vector2(Mathf.Clamp(point.x, safe.xMin, safe.xMax),
            Mathf.Clamp(point.y, safe.yMin, safe.yMax));
        var glow = TacticalCommandController.TeamPingColor;
        glow.a = Mathf.Clamp01(remaining);
        _fieldTeamPing.rectTransform.anchoredPosition = visiblePoint;
        _fieldTeamPing.rectTransform.localScale = Vector3.one * (hudScale * PingPulse(owner, remaining));
        _fieldTeamPing.Set(TacticalSymbolGraphic.Symbol.TeamPing, glow);
        _fieldPingBearing.enabled = visiblePoint != point;
        if (_fieldPingBearing.enabled)
        {
            Vector2 direction = (point - visiblePoint).normalized;
            _fieldPingBearing.color = glow;
            _fieldPingBearing.rectTransform.anchoredPosition = direction * 26;
            Turn(_fieldPingBearing, direction);
        }
    }

    private static float PingPulse(TacticalCommandController owner, float remaining)
    {
        if (owner.ReduceMapMotion) return 1;
        float age = MatchTeamPings.VisibleSeconds - remaining;
        return 1 + .24f * Mathf.Max(0, Mathf.Sin(age * 11f)) * Mathf.Clamp01(1 - age * .55f);
    }

    private void RenderMini(TacticalCommandController owner, FieldVisibility sight, bool debugReveal, float hudScale, bool compact)
    {
        float size = compact ? _style.LocalMapSize * .8f : _style.LocalMapSize;
        _minimapInput.Tick(Time.unscaledDeltaTime);
        float radius = _minimapInput.Radius;
        Vector2 player = owner.PlayerPosition;
        _mini.Rect.sizeDelta = Vector2.one * size;
        _mini.Rect.localScale = Vector3.one * hudScale;
        _mini.Rect.anchoredPosition = TeamHJD.Game.Presentation.FieldHudLayout.MinimapCenter(size) * hudScale;
        float zoomOut = Mathf.InverseLerp(.4f, 2.05f, 1 / _minimapInput.Zoom);
        _mini.Paint(sight, _style, new Rect(player - Vector2.one * radius, Vector2.one * radius * 2), debugReveal,
            owner.ShowScenery, _minimapInput.Focus, Mathf.Lerp(.3f, 1, zoomOut), _terrain);
        int meters = radius < 28 ? 10 : radius < 56 ? 20 : 40;
        if (_scaleMeters != meters)
        {
            _scaleMeters = meters;
            _scaleLabel.text = $"{meters} m";
        }
        _scalePlate.anchoredPosition = new Vector2(0, -size * .5f - 6);
        _scaleLine.rectTransform.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, meters * size * .5f / radius);

        var aim = GameInput.PointerPosition - (Vector2)owner.OutputCamera.WorldToScreenPoint(player);
        if (!_minimapInput.IsHovered && aim.sqrMagnitude > 1) Turn(_player, aim);
        bool known = owner.TryControlPosition(out var cu);
        Vector2 delta = cu - player;
        float distance = delta.magnitude;
        _insideMini = distance <= radius + (_insideMini ? .4f : -.4f);
        _controlUnit.enabled = known && _controlUnit.sprite != null;
        _controlDirection.enabled = known && !_insideMini;
        _controlUnit.rectTransform.anchoredPosition =
            _insideMini ? Vector2.ClampMagnitude(delta * (size * .5f / radius), size * .5f - 12f)
                : delta.normalized * (size * .5f - 24f);
        if (_controlDirection.enabled)
        {
            _controlDirection.rectTransform.anchoredPosition = delta.normalized * (size * .5f - 7);
            Turn(_controlDirection, delta);
        }

        int used = 0;
        foreach (var turret in owner.Turrets)
        {
            Vector2 at = TacticalCommandController.Point(turret);
            if (!owner.KnowsTurret(turret)) continue;
            Color tone = Color.Lerp(owner.StateColor(owner.StateOf(turret)), _style.Common.Text, .42f);
            tone.a = owner.CanPresentFieldPoint(at) ? 1 : .6f;
            PutMarker(at, _style.GlyphFor(turret.DefinitionId.Value), tone, 18);
        }
        foreach (var enemy in owner.Enemies)
            if (owner.CanPresentFieldPoint(enemy)) PutMarker(enemy, _style.EnemyGlyph, _style.Enemy, 5);
        for (int i = used; i < _markers.Count; i++) _markers[i].gameObject.SetActive(false);
        bool hasPartner = owner.TryGetTeammate(out var partner, out float health);
        if (_teammateMiniRing == null && hasPartner)
        {
            var icon = AddGraphic<Image>("Teammate minimap marker", _mini.Rect, Vector2.one * 17);
            icon.sprite = _style.Common.Get("owner_player");
            icon.color = TacticalCommandController.TeamPingColor;
            AddMarkerOutline(icon);
            _teammateMiniRing = MissionHealthRing.Mount(icon.rectTransform, 23);
        }
        if (_teammateMiniRing != null)
        {
            var marker = (RectTransform)_teammateMiniRing.transform.parent;
            marker.gameObject.SetActive(hasPartner);
            if (hasPartner)
            {
                marker.anchoredPosition = Vector2.ClampMagnitude((partner - player) * (size * .5f / radius), size * .5f - 17);
                _teammateMiniRing.Set(health, TacticalCommandController.TeamPingColor);
            }
        }
        RenderMiniWarnings(owner, player, radius, size);
        Vector2 ping = default;
        float remaining = 0;
        bool showPing = owner.TeamPings != null && owner.TeamPings.TryLatest(false, out ping, out remaining);
        _teamPingMarker.gameObject.SetActive(showPing);
        if (showPing)
        {
            var position = (ping - player) * (size * .5f / radius);
            _teamPingMarker.rectTransform.anchoredPosition = Vector2.ClampMagnitude(position, size * .5f - 14);
            var glow = TacticalCommandController.TeamPingColor;
            glow.a = Mathf.Clamp01(remaining);
            _teamPingMarker.rectTransform.localScale = Vector3.one * PingPulse(owner, remaining);
            _teamPingMarker.Set(TacticalSymbolGraphic.Symbol.TeamPing, glow);
        }

        void PutMarker(Vector2 at, Sprite sprite, Color tint, float markerSize)
        {
            var offset = (at - player) * (size * .5f / radius);
            if (sprite == null || offset.sqrMagnitude >= Mathf.Pow(size * .5f - markerSize, 2)) return;
            if (used == _markers.Count)
            {
                var icon = AddGraphic<Image>("Local map marker", _mini.Rect, Vector2.one * markerSize);
                icon.preserveAspect = true;
                AddMarkerOutline(icon);
                icon.rectTransform.SetSiblingIndex(_player.transform.GetSiblingIndex());
                _markers.Add(icon);
            }
            var marker = _markers[used++];
            marker.gameObject.SetActive(true);
            marker.sprite = sprite;
            marker.color = tint;
            marker.rectTransform.sizeDelta = Vector2.one * markerSize;
            marker.rectTransform.anchoredPosition = offset;
        }
    }

    private void RenderMiniWarnings(TacticalCommandController owner, Vector2 player, float radius, float size)
    {
        float now = Time.unscaledTime;
        int count = 0;
        float strongest = 0;
        Vector2 alarmBearing = Vector2.up;
        Color alarmTone = MissionUiArt.Health;
        if (owner.CanRenderFacilityWarnings)
        {
            foreach (var warning in owner.ActiveFacilityWarnings)
            {
                if (warning.VisibleUntil <= now) continue;
                Vector2 offset = (warning.LastPosition - player) * (size * .5f / radius);
                bool outside = offset.sqrMagnitude >= size * size * .25f;
                Vector2 position = Vector2.ClampMagnitude(offset + (outside ? Vector2.zero : Vector2.up * 12f), size * .5f - 21f);
                if (count == _warningMarkers.Count)
                {
                    var health = MissionHealthRing.Mount(_mini.Rect, 25);
                    var symbol = AddGraphic<TacticalSymbolGraphic>("Facility alert", _mini.Rect, Vector2.one * 20);
                    AddMarkerOutline(symbol);
                    var direction = AddGraphic<TacticalGoalArrow>("Facility alert bearing", _mini.Rect, Vector2.one * 9);
                    AddMarkerOutline(direction);
                    _warningMarkers.Add((symbol, direction, health));
                }
                var marker = _warningMarkers[count++];
                float pulse = owner.ReduceHudMotion ? 0 : warning.Pulse(now);
                Color tone = Color.Lerp(warning.ColorFor(_style), _style.Common.Text, pulse * .35f);
                if (pulse > strongest)
                {
                    strongest = pulse;
                    alarmBearing = offset.sqrMagnitude > .01f ? offset.normalized : Vector2.up;
                    alarmTone = tone;
                }
                marker.Health.gameObject.SetActive(true);
                marker.Health.rectTransform.anchoredPosition = position;
                marker.Health.Set(warning.HealthFraction, tone);
                marker.Symbol.gameObject.SetActive(true);
                marker.Symbol.rectTransform.anchoredPosition = position;
                marker.Symbol.rectTransform.localScale = Vector3.one * (1 + pulse * .16f);
                if (marker.Symbol.Shape != warning.Symbol || marker.Symbol.color != tone)
                    marker.Symbol.Set(warning.Symbol, tone);
                marker.Direction.gameObject.SetActive(outside);
                if (!outside) continue;
                marker.Direction.color = tone;
                marker.Direction.rectTransform.anchoredPosition = offset.normalized * (size * .5f - 7f);
                Turn(marker.Direction, offset);
            }
        }
        for (int i = count; i < _warningMarkers.Count; i++)
        {
            _warningMarkers[i].Symbol.gameObject.SetActive(false);
            _warningMarkers[i].Direction.gameObject.SetActive(false);
            _warningMarkers[i].Health.gameObject.SetActive(false);
        }
        if (strongest > 0 && !_minimapInput.IsHovered)
        {
            _minimapAlarm ??= MissionHealthRing.Mount(_mini.Rect, size);
            _minimapAlarm.gameObject.SetActive(true);
            _minimapAlarm.rectTransform.sizeDelta = Vector2.one * (size * (1 + .06f * strongest));
            _minimapAlarm.rectTransform.localEulerAngles = new Vector3(0, 0,
                Mathf.Atan2(alarmBearing.y, alarmBearing.x) * Mathf.Rad2Deg - 69f);
            alarmTone.a = strongest * .95f;
            _minimapAlarm.Set(.12f, alarmTone, showTrack: false);
        }
        else if (_minimapAlarm != null) _minimapAlarm.gameObject.SetActive(false);
    }

    private static void Turn(TacticalGoalArrow arrow, Vector2 direction)
    {
        arrow.rectTransform.localEulerAngles = new Vector3(0, 0, Mathf.Atan2(direction.y, direction.x) * Mathf.Rad2Deg - 90);
    }

    private static void AddMarkerOutline(Graphic graphic)
    {
        var outline = graphic.gameObject.AddComponent<Outline>();
        outline.effectDistance = Vector2.one * 1.2f;
        outline.effectColor = new Color(.03f, .04f, .045f, .95f);
    }

    private static void PlaceNavigatorButton(Button button, float x)
    {
        if (button == null) return;
        var rect = (RectTransform)button.transform;
        rect.pivot = new Vector2(.5f, 1);
        rect.anchoredPosition = new Vector2(x, -7);
        rect.sizeDelta = new Vector2(44, 34);
    }

    private static T AddGraphic<T>(string name, RectTransform parent, Vector2 size) where T : Graphic
    {
        var child = new GameObject(name, typeof(RectTransform), typeof(CanvasRenderer));
        var rect = (RectTransform)child.transform;
        rect.SetParent(parent, false);
        rect.sizeDelta = size;
        var component = child.AddComponent<T>();
        component.raycastTarget = false;
        return component;
    }

    private static void Stretch(RectTransform rect)
    {
        rect.anchorMin = Vector2.zero;
        rect.anchorMax = Vector2.one;
        rect.offsetMin = rect.offsetMax = Vector2.zero;
    }

    private sealed class Surface : IDisposable
    {
        private readonly RawImage _image;
        private readonly Material _material;
        public RectTransform Rect => _image.rectTransform;
        public RawImage Image => _image;

        public Surface(string name, RectTransform parent, Material template, int surface)
        {
            _image = surface == 2
                ? AddGraphic<LocalMinimapGraphic>(name, parent, Vector2.zero)
                : AddGraphic<RawImage>(name, parent, Vector2.zero);
            _image.raycastTarget = surface == 2;
            if (template != null)
            {
                _material = new Material(template);
                _material.SetFloat("_Surface", surface);
                _image.material = _material;
            }
            SetVisible(false);
        }

        public void Paint(FieldVisibility sight, TacticalHudStyle style, Rect world, bool reveal, bool terrainDetail = true,
            float focus = 0, float blur = 0, FieldTerrainCapture terrain = null, bool closeView = false)
        {
            if (_material == null) return;
            _image.texture = sight.Mask;
            bool live = terrain?.Overview != null;
            bool fallback = !live && style.OverviewTerrain != null && _image.gameObject.scene.path == style.TerrainScene;
            _material.SetTexture("_TerrainTex", live ? terrain.Overview : fallback ? style.OverviewTerrain : Texture2D.blackTexture);
            _material.SetTexture("_GroundTex", live ? terrain.Ground : fallback ? style.OverviewTerrain : Texture2D.blackTexture);
            _material.SetVector("_TerrainBounds", Vector(live ? terrain.Bounds : fallback ? style.TerrainBounds : sight.Bounds));
            bool detail = closeView && live && terrain.DetailWeight > 0 && terrain.Detail != null;
            _material.SetTexture("_DetailTex", detail ? terrain.Detail : Texture2D.blackTexture);
            _material.SetVector("_DetailBounds", Vector(detail ? terrain.DetailBounds : sight.Bounds));
            _material.SetFloat("_DetailWeight", detail ? terrain.DetailWeight : 0);
            _material.SetVector("_VisionBounds", Vector(sight.Bounds));
            _material.SetVector("_DrawBounds", Vector(world));
            _material.SetVector("_SightCircle", sight.ObserverCircle);
            _material.SetFloat("_SightFadeWidth", FieldVisibility.FadeWidth);
            _material.SetFloat("_RevealAll", reveal ? 1 : 0);
            _material.SetFloat("_TerrainDetail", terrainDetail ? 1 : 0);
            _material.SetFloat("_TerrainBlur", blur);
            _material.SetFloat("_MapFocus", focus);
        }

        public void SetVisible(bool visible) => _image.gameObject.SetActive(visible && _material != null);
        public void Dispose() { if (_material != null) UnityEngine.Object.Destroy(_material); }
        private static Vector4 Vector(Rect rect) => new(rect.xMin, rect.yMin, Mathf.Max(.001f, rect.width), Mathf.Max(.001f, rect.height));
    }

    public void Dispose()
    {
        if (_view != null && _view.TerritoryFill != null && _view.OverviewFill != null)
            _view.TerritoryFill.material = _view.OverviewFill.material = _originalRegionMaterial;
        if (_edgeMaterial != null)
        {
            if (_view != null && _view.WorldGraphic != null && _view.WorldGraphic.material == _edgeMaterial) _view.WorldGraphic.material = null;
            if (_view != null && _view.OverviewGraphic != null && _view.OverviewGraphic.material == _edgeMaterial) _view.OverviewGraphic.material = null;
            UnityEngine.Object.Destroy(_edgeMaterial);
        }
        UnityEngine.Object.Destroy(_regionMaterial);
        _terrain?.Dispose();
        _field.Dispose();
        _tactical.Dispose();
        _overview.Dispose();
        _mini.Dispose();
    }
}
