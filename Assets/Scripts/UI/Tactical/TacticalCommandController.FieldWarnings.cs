using System;
using System.Collections.Generic;
using TeamHJD.Game.Application;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation;
using TeamHJD.Game.Presentation.Scene;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using EntityId = TeamHJD.Game.Domain.EntityId;

public sealed partial class TacticalCommandController
{
    internal enum FieldWarningKind { Tracking, Hit, Critical, TerritoryLost, Destroyed }
    private enum WarningEdge { Left, Right, Bottom, Top }
    private const float WarningInset = 10f;
    private const float WarningSpacing = 6f;

    internal sealed class FacilityWarning
    {
        public bool WasAlertable;
        public bool WasCaptured;
        public bool IsControlUnit;
        public bool IsTeammate;
        public EntityId TurretId;
        public bool Persistent;
        public float VisibleUntil => Persistent ? float.PositiveInfinity : Until;
        public Vector2 LastPosition;
        public Sprite Glyph;
        public FieldWarningKind Kind;
        public float Since, Until;
        public float HealthFraction;
        private float _impactAt = float.NegativeInfinity;

        public TacticalSymbolGraphic.Symbol Symbol => Kind switch
        {
            FieldWarningKind.Critical => TacticalSymbolGraphic.Symbol.Critical,
            FieldWarningKind.TerritoryLost => TacticalSymbolGraphic.Symbol.RegionExit,
            FieldWarningKind.Destroyed => TacticalSymbolGraphic.Symbol.Destroyed,
            _ => TacticalSymbolGraphic.Symbol.Impact
        };

        public Color ColorFor(TacticalHudStyle style) => Kind switch
        {
            FieldWarningKind.TerritoryLost => style.Common.Accent,
            FieldWarningKind.Tracking => IsTeammate ? TeamPingColor : style.Common.Power,
            FieldWarningKind.Critical => Color.Lerp(style.Enemy, style.Common.Power, .32f),
            _ => Color.Lerp(style.Enemy, style.Common.Text, IsControlUnit ? .35f : .2f)
        };

        public float Pulse(float now) => 1 - Mathf.SmoothStep(0, 1, (now - Since) / .42f);
        public void StampImpact(float now)
        {
            if (now - _impactAt >= .22f) _impactAt = now;
        }
        public float Shake(float now)
        {
            float elapsed = now - _impactAt;
            return elapsed < .19f ? Mathf.Sin(elapsed * 85f) * (1 - elapsed / .19f) : 0;
        }
    }

    private struct FieldWarningCluster
    {
        public Vector2 Point, Direction;
        public WarningEdge Edge;
        public FacilityWarning Warning;
        public float Until;
        public int Count;
    }

    private readonly Dictionary<EntityId, FacilityWarning> _fieldTurretWarnings = new();
    private readonly List<FacilityWarning> _activeFacilityWarnings = new();
    internal IReadOnlyList<FacilityWarning> ActiveFacilityWarnings => _activeFacilityWarnings;
    internal bool ReduceHudMotion => _app != null && _app.IsInitialized && _app.DisplaySettings.ReduceHudMotion;
    private readonly List<EntityId> _expiredFieldWarnings = new();
    private readonly List<FieldWarningCluster> _fieldWarningClusters = new();
    private readonly List<FieldWarningMarker> _fieldWarningMarkers = new();
    private readonly List<Rect> _warningReservations = new();
    private readonly Vector3[] _warningCorners = new Vector3[4];
    private CombatVitalsGroup[] _warningVitals;
    private PlayerSkillHud _warningSkillHud;
    private CombatHudHeader _warningHeader;
    private CombatWeaponStack _warningWeapons;
    private RectTransform _fieldWarningLayer;
    private FieldWarningMarker _controlUnitWarningMarker;
    private FieldWarningMarker _teammateMarker;
    private MissionHealthRing _teammateFieldRing;
    private readonly FacilityWarning _controlUnitWarning = new() { IsControlUnit = true };
    private readonly FacilityWarning _controlUnitTracking = new()
    { IsControlUnit = true, Persistent = true, Kind = FieldWarningKind.Tracking, Since = float.NegativeInfinity };
    private readonly FacilityWarning _teammateTracking = new()
    { IsTeammate = true, Kind = FieldWarningKind.Tracking, Since = float.NegativeInfinity, Until = float.PositiveInfinity };
    private Guid _fieldWarningGrid;

    private void ResetFieldTurretWarnings()
    {
        _fieldTurretWarnings.Clear();
        _activeFacilityWarnings.Clear();
        _controlUnitWarning.Until = 0;
        _controlUnitWarning.Persistent = false;
        _fieldWarningGrid = Guid.Empty;
        HideFieldWarnings();
    }

    private void SampleFacilityWarnings(float now)
    {
        // 경계 애니메이션의 캐시 대신 터렛 프레임과 맞는 확정 Grid를 읽습니다.
        _activeFacilityWarnings.Clear();
        var regions = _sampledRegions;
        var screen = _app != null && _app.IsInitialized ? _app.Screens.Top?.Kind : null;
        if (!Source.HasFieldActor || _player.curHp <= 0 ||
            screen is ScreenKind.Loading or ScreenKind.MatchResult or ScreenKind.MissionRecovery)
        {
            ResetFieldTurretWarnings();
            return;
        }
        if (regions == null) return;
        if (_fieldWarningGrid != regions.GridId)
        {
            ResetFieldTurretWarnings();
            _fieldWarningGrid = regions.GridId;
        }

        // CU와 터렛 모두 같은 Match 표본을 사용합니다. 회복·최초 바인딩은 피격이 아닙니다.
        Vector2 controlPosition = default;
        bool hasControl = _cuVitality.Maximum > 0 && TryControlPosition(out controlPosition);
        float lowHealth = (_app?.DisplaySettings.LowFacilityHealthPercent ?? 10) * .01f;
        _controlUnitWarning.Persistent = hasControl && _cuVitality.Health > 0 && _cuVitality.Fraction <= lowHealth;
        if (!hasControl) _controlUnitWarning.Until = 0;
        else
        {
            _controlUnitWarning.LastPosition = controlPosition;
            _controlUnitWarning.Glyph = Style.ControlGlyph != null ? Style.ControlGlyph : Style.Common.Get("owner_cu");
            if (_cuVitality.HitAt == now) SetFieldWarning(_controlUnitWarning, DamageKind(_cuVitality), now);
            else if (_controlUnitWarning.Persistent && _controlUnitWarning.Until <= now)
                _controlUnitWarning.Kind = FieldWarningKind.Critical;
        }
        _controlUnitWarning.HealthFraction = _cuVitality.Fraction;
        if (_controlUnitWarning.VisibleUntil > now) _activeFacilityWarnings.Add(_controlUnitWarning);

        foreach (var row in _rows)
        {
            bool captured = regions.TryIsCapturedAt(row.Position, out bool confirmed) && confirmed;
            Vector2 position = Point(row);
            bool known = captured || KnowsTurret(row) || _fieldVisibility?.At(position) == FieldVisibilityState.Remembered;
            bool alertable = known && row.IsInitialized && !row.IsLocked && !row.IsDestroyed;
            float fraction = row.MaxHealth > 0 ? row.CurrentHealth / (float)row.MaxHealth : 0;
            bool low = known && row.IsInitialized && !row.IsDestroyed && fraction > 0 && fraction <= lowHealth;
            if (!_fieldTurretWarnings.TryGetValue(row.EntityId, out var warning))
            {
                if (!alertable && !low) continue;
                _fieldTurretWarnings.Add(row.EntityId, warning = new FacilityWarning { TurretId = row.EntityId });
            }

            // 발견한 터렛의 피격과 전술지도의 점유지 원격 조작은 다른 조건을 사용합니다.
            if (alertable || low)
            {
                warning.LastPosition = position;
                warning.Glyph = Style.GlyphFor(row.DefinitionId.Value);
            }
            // 같은 표본에서 파괴와 점유 상실이 겹치면 파괴 한 건만 표시합니다.
            if (warning.WasAlertable && row.IsDestroyed)
            {
                SetFieldWarning(warning, FieldWarningKind.Destroyed, now);
            }
            else if (warning.WasCaptured && !captured)
            {
                SetFieldWarning(warning, FieldWarningKind.TerritoryLost, now);
            }
            else if (alertable && _damage[row.EntityId].HitAt == now &&
                (warning.Until <= now || warning.Kind < FieldWarningKind.TerritoryLost))
            {
                SetFieldWarning(warning, DamageKind(_damage[row.EntityId]), now);
            }
            warning.WasAlertable = alertable;
            warning.HealthFraction = fraction;
            warning.Persistent = low;
            if (low && warning.Until <= now) warning.Kind = FieldWarningKind.Critical;
            warning.WasCaptured = alertable && captured;
            if (warning.VisibleUntil > now) _activeFacilityWarnings.Add(warning);
        }

        _expiredFieldWarnings.Clear();
        foreach (var entry in _fieldTurretWarnings)
            if (!_byId.ContainsKey(entry.Key) || (!entry.Value.WasAlertable && entry.Value.VisibleUntil <= now))
                _expiredFieldWarnings.Add(entry.Key);
        foreach (var id in _expiredFieldWarnings) _fieldTurretWarnings.Remove(id);
    }

    private static FieldWarningKind DamageKind(TacticalPresentationRules.Vitality vitality)
    {
        if (vitality.Health == 0) return FieldWarningKind.Destroyed;
        return vitality.Fraction <= .25f ? FieldWarningKind.Critical : FieldWarningKind.Hit;
    }

    private void SetFieldWarning(FacilityWarning warning, FieldWarningKind kind, float now)
    {
        int holdOverride = _app?.DisplaySettings.FacilityHitHoldSeconds ?? 0;
        float hold = holdOverride > 0 && (kind is FieldWarningKind.Hit or FieldWarningKind.Critical) ? holdOverride : Style.HitHoldSeconds;
        // 연속 피격은 유지하고, 처음 맞거나 표시 주기가 지나 다시 맞았을 때만 강조합니다.
        if (warning.Until <= now || warning.Kind != kind || now - warning.Since >= hold)
            warning.Since = now;
        warning.Kind = kind;
        warning.Until = now + hold;
        if (kind is FieldWarningKind.Hit or FieldWarningKind.Critical) warning.StampImpact(now);
    }

    internal void RenderFacilityWarnings()
    {
        // 지도에서는 시설의 실제 좌표에 표식을 그리고 필드용 방향 표식은 숨깁니다.
        if (IsOpen || _sampledRegions == null || !CanRenderFacilityWarnings)
        {
            HideFieldWarnings();
            return;
        }

        var camera = OutputCamera;
        if (camera == null || camera.gameObject.scene != gameObject.scene)
        {
            HideFieldWarnings();
            return;
        }
        float now = Time.unscaledTime;
        var root = (RectTransform)View.transform;
        Rect canvas = root.rect;
        Rect safeArea = WarningSafeArea(canvas);
        var display = _app != null && _app.IsInitialized ? _app.DisplaySettings : null;
        float hudScale = display?.HudScale ?? 1f;
        bool orbit = display?.FacilityAlerts == FacilityAlertPlacement.AroundPlayer;
        bool reduceMotion = display?.ReduceHudMotion == true;
        float scale = Mathf.Max(hudScale, .85f / Mathf.Max(.1f, View.Canvas.rootCanvas.scaleFactor));
        Vector2 turretHalf = FieldWarningMarker.Size(false) * (scale * .5f);
        Vector2 cuHalf = FieldWarningMarker.Size(true) * (scale * .5f);
        Rect turretRail = WarningRail(safeArea, turretHalf, scale);
        Rect cuRail = WarningRail(safeArea, cuHalf, scale);
        Rect viewport = camera.rect;
        Vector2 origin = WarningCanvasPoint(camera.WorldToViewportPoint(PlayerPosition));

        _fieldWarningClusters.Clear();
        foreach (var warning in _fieldTurretWarnings.Values)
        {
            if (TryProject(warning, turretRail, out var threat))
                AddFieldWarningCluster(threat, turretHalf, scale);
        }

        var control = _controlUnitWarning;
        bool trackControl = !IsOpen && display?.ShowFieldMinimap == false;
        if (trackControl && control.VisibleUntil <= now &&
            _cuVitality.Health > 0 && TryControlPosition(out var controlPosition))
        {
            _controlUnitTracking.Glyph = Style.ControlGlyph;
            _controlUnitTracking.LastPosition = controlPosition;
            _controlUnitTracking.HealthFraction = _cuVitality.Fraction;
            control = _controlUnitTracking;
        }
        bool controlOffscreen = TryProject(control, cuRail, out var controlThreat, trackControl);
        FieldWarningCluster peerThreat = default;
        bool peerOffscreen = false;
        bool showPartner = TryGetTeammate(out var partner, out float health);
        Vector3 projected = showPartner ? camera.WorldToViewportPoint(partner) : default;
        bool inView = projected.z > 0 && InCameraViewport(projected);
        Vector2 markerPoint = WarningCanvasPoint(projected);
        float markerInset = 17f * scale;
        if (inView && _control != null && _control.PartnerBodyBounds is Bounds body)
        {
            // 게스트는 보간 중인 동료 외형의 위쪽에 표시하고 공간이 부족하면 발밑으로 내립니다.
            Vector2 top = WarningCanvasPoint(camera.WorldToViewportPoint(body.center + Vector3.up * body.extents.y));
            Vector2 bottom = WarningCanvasPoint(camera.WorldToViewportPoint(body.center - Vector3.up * body.extents.y));
            markerPoint = top.y + 2 * markerInset <= safeArea.yMax
                ? top + Vector2.up * markerInset : bottom - Vector2.up * markerInset;
        }
        else if (inView && _app != null && _app.NetworkSession?.IsServer == true)
        {
            // 기준 외형 높이와 여백을 월드 단위로 잡아 카메라 확대 배율을 따릅니다.
            float clearance = 2.2f * canvas.height * viewport.height / (2f * camera.orthographicSize);
            float above = markerPoint.y + clearance + markerInset;
            markerPoint.y = above + markerInset <= safeArea.yMax ? above : markerPoint.y - markerInset;
        }
        markerPoint.x = Mathf.Clamp(markerPoint.x, safeArea.xMin + markerInset, safeArea.xMax - markerInset);
        markerPoint.y = Mathf.Clamp(markerPoint.y, safeArea.yMin + markerInset, safeArea.yMax - markerInset);
        RenderPartnerMarker(ref _teammateFieldRing, root, inView, markerPoint, .85f * scale, health);
        if (showPartner && !inView && display?.ShowTeammateBearing != false)
        {
            _teammateTracking.LastPosition = partner;
            _teammateTracking.HealthFraction = health;
            _teammateTracking.Glyph = Style.Common.Get("owner_player");
            peerOffscreen = TryProject(_teammateTracking, turretRail, out peerThreat);
        }
        if (!controlOffscreen && !peerOffscreen && !inView && _fieldWarningClusters.Count == 0)
        {
            HideFieldWarnings();
            return;
        }

        ReserveFieldHud(root, scale);
        // 화면에 들어온 시설은 월드 피격 표시와 HUD 체력 반응으로 이어집니다.
        if (controlOffscreen && TryPlaceWarning(controlThreat, cuRail, cuHalf, scale, orbit, origin, out controlThreat.Point))
        {
            _controlUnitWarningMarker ??= new FieldWarningMarker(root, Style, true);
            _controlUnitWarningMarker.Show(controlThreat, canvas, scale, now, Style, reduceMotion);
        }
        else if (_controlUnitWarningMarker != null) _controlUnitWarningMarker.Root.gameObject.SetActive(false);

        if (peerOffscreen && TryPlaceWarning(peerThreat, turretRail, turretHalf, scale, orbit, origin, out peerThreat.Point))
        {
            if (_teammateMarker == null)
            {
                _teammateMarker = new FieldWarningMarker(root, Style, false);
                _teammateMarker.Root.name = "Teammate bearing";
            }
            _teammateMarker.Show(peerThreat, canvas, scale, now, Style, reduceMotion);
        }
        else if (_teammateMarker != null) _teammateMarker.Root.gameObject.SetActive(false);

        int visible = 0;
        foreach (var pending in _fieldWarningClusters)
        {
            var threat = pending;
            if (!TryPlaceWarning(threat, turretRail, turretHalf, scale, orbit, origin, out threat.Point)) continue;
            if (_fieldWarningLayer == null)
            {
                _fieldWarningLayer = WarningRect("Field turret warnings", root, Vector2.zero, Vector2.zero);
                TacticalHudView.FitViewport(_fieldWarningLayer, new Rect(0, 0, 1, 1));
            }
            if (visible == _fieldWarningMarkers.Count)
                _fieldWarningMarkers.Add(new FieldWarningMarker(_fieldWarningLayer, Style, false));
            _fieldWarningMarkers[visible++].Show(threat, canvas, scale, now, Style, reduceMotion);
        }
        for (int i = visible; i < _fieldWarningMarkers.Count; i++)
            _fieldWarningMarkers[i].Root.gameObject.SetActive(false);
        if (_fieldWarningLayer != null) _fieldWarningLayer.gameObject.SetActive(visible > 0);

        Vector2 WarningCanvasPoint(Vector2 cameraPoint) => canvas.min +
            Vector2.Scale(canvas.size, viewport.min + Vector2.Scale(viewport.size, cameraPoint));

        bool TryProject(FacilityWarning warning, Rect rail, out FieldWarningCluster threat, bool showInView = false)
        {
            threat = default;
            if (warning.VisibleUntil <= now || rail.width <= 0 || rail.height <= 0) return false;
            Vector3 screen = camera.WorldToViewportPoint(warning.LastPosition);
            if (screen.z <= 0 || InCameraViewport(screen) && !warning.Persistent && !showInView) return false;
            Vector2 direction = (WarningCanvasPoint(screen) - origin).normalized;
            if (direction.sqrMagnitude < .01f)
            {
                if (!showInView) return false;
                direction = Vector2.down;
            }
            Vector2 start = new(Mathf.Clamp(origin.x, rail.xMin, rail.xMax), Mathf.Clamp(origin.y, rail.yMin, rail.yMax));
            float x = direction.x < 0 ? rail.xMin : rail.xMax;
            float y = direction.y < 0 ? rail.yMin : rail.yMax;
            float dx = Mathf.Abs(direction.x) > .001f ? (x - start.x) / direction.x : float.PositiveInfinity;
            float dy = Mathf.Abs(direction.y) > .001f ? (y - start.y) / direction.y : float.PositiveInfinity;
            bool side = dx < dy;
            Vector2 point = start + direction * Mathf.Min(dx, dy);
            if (side) point.x = x;
            else point.y = y;
            threat = new FieldWarningCluster
            {
                Point = point, Direction = direction, Warning = warning, Until = warning.VisibleUntil, Count = 1,
                Edge = side ? direction.x < 0 ? WarningEdge.Left : WarningEdge.Right
                    : direction.y < 0 ? WarningEdge.Bottom : WarningEdge.Top
            };
            return true;
        }
    }

    private static Rect WarningSafeArea(Rect canvas)
    {
        Rect safe = Screen.safeArea;
        var screen = new Vector2(Mathf.Max(1, Screen.width), Mathf.Max(1, Screen.height));
        Vector2 min = canvas.min + Vector2.Scale(canvas.size, Vector2.Max(Vector2.zero, safe.min / screen));
        Vector2 max = canvas.min + Vector2.Scale(canvas.size, Vector2.Min(Vector2.one, safe.max / screen));
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    private static Rect WarningRail(Rect safeArea, Vector2 half, float scale)
    {
        Vector2 inset = half + Vector2.one * (WarningInset * scale);
        return Rect.MinMaxRect(safeArea.xMin + inset.x, safeArea.yMin + inset.y, safeArea.xMax - inset.x, safeArea.yMax - inset.y);
    }

    private static bool InCameraViewport(Vector2 point) =>
        point.x >= 0 && point.x <= 1 && point.y >= 0 && point.y <= 1;

    internal bool CanRenderFacilityWarnings => IsHudEntryComplete && !IsTransitioning && Source.HasFieldActor &&
        _player != null && _player.curHp > 0 && !HudPresentationVisibility.IsSuppressed &&
        !(_app != null && _app.IsInitialized && _app.LocalInput.IsBlocked) &&
        (IsOpen ? IsMapPresented : CameraManager.Current?.HasOverride != true);

    private void ReserveFieldHud(RectTransform root, float scale)
    {
        _warningReservations.Clear();
        if (_warningSkillHud == null || _warningSkillHud.Owner == null || _warningSkillHud.Owner.gameObject != _player.gameObject)
        {
            foreach (var hud in FindObjectsByType<PlayerSkillHud>(FindObjectsSortMode.None))
                if (hud.Owner != null && hud.Owner.gameObject == _player.gameObject)
                {
                    _warningSkillHud = hud;
                    _warningHeader = hud.GetComponentInChildren<CombatHudHeader>(true);
                    _warningWeapons = hud.GetComponentInChildren<CombatWeaponStack>(true);
                    break;
                }
        }
        _warningVitals ??= Source.GetComponentsInChildren<CombatVitalsGroup>(true);
        foreach (var vitals in _warningVitals)
            if (vitals != null && vitals.Group != null && vitals.Group.alpha > .05f) Reserve(vitals.Slide);
        Reserve(_warningHeader != null ? _warningHeader.HeaderBackplate : null);
        if (IsOpen)
        {
            Reserve(View.VitalsStrip);
            Reserve(View.Dock);
            Reserve(View.UpgradeDrawer);
            Reserve(View.Overview != null ? View.Overview.parent as RectTransform : null);
            Reserve(View.SettingsDrawer);
            Reserve(View.Close != null ? View.Close.transform as RectTransform : null);
            Reserve(View.MapSettings != null ? View.MapSettings.transform as RectTransform : null);
        }
        else
        {
            Reserve(_fieldMaps?.LocalMinimapRect);
            Reserve(_fieldMaps?.LocalMinimapScaleRect);
            if (_warningWeapons != null) Reserve(_warningWeapons.PanelRect);
            if (_warningSkillHud != null && _warningSkillHud.CombatPicker is { } picker)
            {
                if (picker.CompactGroup.alpha > .05f)
                {
                    Reserve(_warningSkillHud.SlotRect(0));
                    Reserve(_warningSkillHud.SlotRect(1));
                }
                if (picker.PickerGroup.alpha > .05f)
                {
                    Reserve(picker.PickerRect);
                    Reserve(picker.TooltipRect);
                }
            }
            Reserve(View.ToggleMap != null ? View.ToggleMap.transform as RectTransform : null);
        }

        void Reserve(RectTransform rect)
        {
            if (rect == null || !rect.gameObject.activeInHierarchy) return;
            rect.GetWorldCorners(_warningCorners);
            Vector2 min = root.InverseTransformPoint(_warningCorners[0]);
            Vector2 max = root.InverseTransformPoint(_warningCorners[2]);
            float padding = WarningSpacing * scale;
            _warningReservations.Add(Rect.MinMaxRect(min.x - padding, min.y - padding, max.x + padding, max.y + padding));
        }
    }

    private bool TryPlaceWarning(FieldWarningCluster threat, Rect rail, Vector2 half, float scale,
        bool orbit, Vector2 origin, out Vector2 point)
    {
        if (orbit)
        {
            float angle = Mathf.Atan2(threat.Direction.y, threat.Direction.x);
            float distance = Mathf.Min(176 * scale, rail.height * .19f);
            for (int i = 0; i < 7; i++)
            {
                int step = (i + 1) / 2 * (i % 2 == 0 ? 1 : -1);
                float a = angle + step * .22f;
                var candidate = origin + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * distance;
                if (!rail.Contains(candidate) || !Clear(candidate)) continue;
                point = candidate;
                Reserve(point);
                return true;
            }
        }
        // HUD가 점유한 구간은 같은 변을 따라 벗어나며, 막힌 변은 방향 쪽 모서리에서 이웃 변으로 이어집니다.
        bool vertical = threat.Edge is WarningEdge.Left or WarningEdge.Right;
        Vector2 adjacent = vertical
            ? new Vector2(threat.Point.x, threat.Direction.y >= 0 ? rail.yMax : rail.yMin)
            : new Vector2(threat.Direction.x >= 0 ? rail.xMax : rail.xMin, threat.Point.y);
        if (!TryPlaceOnRail(threat.Point, vertical, out point) && !TryPlaceOnRail(adjacent, !vertical, out point))
            return false;

        Reserve(point);
        return true;

        void Reserve(Vector2 at)
        {
            float padding = WarningSpacing * scale;
            _warningReservations.Add(new Rect(at - half - Vector2.one * padding, (half + Vector2.one * padding) * 2f));
        }

        bool TryPlaceOnRail(Vector2 start, bool upAndDown, out Vector2 placed)
        {
            placed = start;
            if (Clear(start)) return true;

            Vector2 best = start;
            float wanted = upAndDown ? start.y : start.x;
            float min = upAndDown ? rail.yMin : rail.xMin;
            float max = upAndDown ? rail.yMax : rail.xMax;
            float extent = upAndDown ? half.y : half.x;
            float nearest = float.PositiveInfinity;
            foreach (Rect obstacle in _warningReservations)
            {
                TryCandidate((upAndDown ? obstacle.yMin : obstacle.xMin) - extent - .01f);
                TryCandidate((upAndDown ? obstacle.yMax : obstacle.xMax) + extent + .01f);
            }
            placed = best;
            return nearest < float.PositiveInfinity;

            void TryCandidate(float axis)
            {
                float distance = Mathf.Abs(axis - wanted);
                if (axis < min || axis > max || distance >= nearest) return;
                Vector2 position = upAndDown ? new Vector2(start.x, axis) : new Vector2(axis, start.y);
                if (!Clear(position)) return;
                best = position;
                nearest = distance;
            }
        }

        bool Clear(Vector2 at)
        {
            var card = new Rect(at - half, half * 2f);
            foreach (Rect obstacle in _warningReservations)
                if (obstacle.Overlaps(card)) return false;
            return true;
        }
    }

    private void HideFieldWarnings()
    {
        if (_fieldWarningLayer != null) _fieldWarningLayer.gameObject.SetActive(false);
        if (_controlUnitWarningMarker != null) _controlUnitWarningMarker.Root.gameObject.SetActive(false);
        if (_teammateMarker != null) _teammateMarker.Root.gameObject.SetActive(false);
        if (_teammateFieldRing != null) _teammateFieldRing.transform.parent.gameObject.SetActive(false);
    }

    private void AddFieldWarningCluster(FieldWarningCluster threat, Vector2 half, float scale)
    {
        for (int i = 0; i < _fieldWarningClusters.Count; i++)
        {
            var cluster = _fieldWarningClusters[i];
            Vector2 gap = threat.Point - cluster.Point;
            if (cluster.Edge != threat.Edge || Mathf.Abs(gap.x) >= half.x * 2 + WarningSpacing * scale ||
                Mathf.Abs(gap.y) >= half.y * 2 + WarningSpacing * scale) continue;
            cluster.Count++;
            cluster.Until = Mathf.Max(cluster.Until, threat.Until);
            if (threat.Warning.Kind > cluster.Warning.Kind)
            {
                cluster.Warning = threat.Warning;
                cluster.Direction = threat.Direction;
            }
            _fieldWarningClusters[i] = cluster;
            return;
        }
        _fieldWarningClusters.Add(threat);
    }

    private static RectTransform WarningRect(string name, RectTransform parent, Vector2 size, Vector2 position)
    {
        var rect = (RectTransform)new GameObject(name, typeof(RectTransform)).transform;
        rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = new Vector2(.5f, .5f);
        rect.sizeDelta = size;
        rect.anchoredPosition = position;
        return rect;
    }

    private sealed class FieldWarningMarker
    {
        public static Vector2 Size(bool controlUnit) => new(controlUnit ? 72f : 66f, 52f);
        public RectTransform Root { get; }
        private readonly CanvasGroup _presence;
        private readonly Image _glyph;
        private readonly TacticalGoalArrow _arrow;
        private readonly TacticalSymbolGraphic _badge;
        private readonly TextMeshProUGUI _count;
        private readonly MissionHealthRing _healthRing;
        private int _shownCount;

        public FieldWarningMarker(RectTransform parent, TacticalHudStyle style, bool isControlUnit)
        {
            Vector2 size = Size(isControlUnit);
            float width = size.x;
            Root = WarningRect(isControlUnit ? "Control unit warning" : "Turret warning", parent,
                size, Vector2.zero);
            _presence = Root.gameObject.AddComponent<CanvasGroup>();
            _presence.blocksRaycasts = false;
            _presence.interactable = false;
            _healthRing = MissionHealthRing.Mount(Root, isControlUnit ? 46 : 40);
            _glyph = WarningRect("Facility", Root, Vector2.one * 29, Vector2.zero).gameObject.AddComponent<Image>();
            _glyph.preserveAspect = true;
            _glyph.raycastTarget = false;
            _badge = WarningRect("Warning kind", Root, Vector2.one * 18, new Vector2(15, -15)).gameObject.AddComponent<TacticalSymbolGraphic>();
            _badge.raycastTarget = false;
            _arrow = WarningRect("Direction", Root, new Vector2(15, 13), new Vector2(width * .5f - 13, 0)).gameObject.AddComponent<TacticalGoalArrow>();
            _arrow.raycastTarget = false;
            _count = WarningRect("Nearby warning count", Root, new Vector2(22, 16),
                new Vector2(0, -25)).gameObject.AddComponent<TextMeshProUGUI>();
            _count.font = style.Common.LabelFont;
            _count.fontSize = 11;
            _count.color = style.Common.Text;
            _count.textWrappingMode = TextWrappingModes.NoWrap;
            _count.raycastTarget = false;
            _count.alignment = TextAlignmentOptions.Center;
        }

        public void Show(FieldWarningCluster cluster, Rect canvas, float scale, float now, TacticalHudStyle style, bool reduceMotion)
        {
            float fadeSeconds = Mathf.Max(.01f, style.Common.HoverSeconds);
            float entry = Mathf.Clamp01((now - cluster.Warning.Since) / fadeSeconds);
            float exit = Mathf.Clamp01((cluster.Until - now) / (fadeSeconds * 1.5f));
            Root.anchorMin = Root.anchorMax = (cluster.Point - canvas.min) / Vector2.Max(Vector2.one, canvas.size);
            Root.anchoredPosition = reduceMotion ? Vector2.zero : Vector2.right * (cluster.Warning.Shake(now) * 3);
            Root.localScale = Vector3.one * scale;
            _presence.alpha = reduceMotion ? 1 : Mathf.Lerp(.84f, 1f, entry) * exit;
            Root.gameObject.SetActive(true);
            _glyph.sprite = cluster.Warning.Glyph != null ? cluster.Warning.Glyph :
                cluster.Warning.IsControlUnit ? MissionUiArt.ControlUnitMark : MissionUiArt.TurretMark;
            _glyph.enabled = _glyph.sprite != null;
            var symbol = cluster.Warning.Symbol;
            float pulse = reduceMotion ? 0 : cluster.Warning.Pulse(now);
            Color color = Color.Lerp(cluster.Warning.ColorFor(style), style.Common.Text, pulse * .35f);
            _healthRing.Set(cluster.Warning.HealthFraction, color);
            _badge.enabled = cluster.Warning.Kind != FieldWarningKind.Tracking;
            if (_badge.Shape != symbol || _badge.color != color) _badge.Set(symbol, color);
            _arrow.enabled = cluster.Direction.sqrMagnitude > .001f;
            _arrow.color = color;
            bool grouped = cluster.Count > 1;
            if (_arrow.enabled)
            {
                _arrow.rectTransform.anchoredPosition = Vector2.Scale(cluster.Direction, new Vector2(26, 20));
                _arrow.rectTransform.localEulerAngles = new Vector3(0, 0,
                    Mathf.Atan2(cluster.Direction.y, cluster.Direction.x) * Mathf.Rad2Deg - 90f);
            }
            _count.enabled = grouped;
            if (grouped && _shownCount != cluster.Count)
            {
                _shownCount = cluster.Count;
                _count.SetText("×{0}", cluster.Count);
            }
        }
    }
}
