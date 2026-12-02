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
    private enum FieldWarningKind { Hit, TerritoryLost, Destroyed }

    private sealed class FieldTurretWarning
    {
        public bool WasManaged;
        public Vector2 LastPosition;
        public Sprite Glyph;
        public FieldWarningKind Kind;
        public float Until;
    }

    private struct FieldWarningCluster
    {
        public Vector2 Point, Direction;
        public FieldTurretWarning Warning;
        public int Count;
    }

    private readonly Dictionary<EntityId, FieldTurretWarning> _fieldTurretWarnings = new();
    private readonly List<EntityId> _expiredFieldWarnings = new();
    private readonly List<FieldWarningCluster> _fieldWarningClusters = new();
    private readonly List<FieldWarningMarker> _fieldWarningMarkers = new();
    private RectTransform _fieldWarningLayer;
    private Guid _fieldWarningGrid;

    private void ResetFieldTurretWarnings()
    {
        _fieldTurretWarnings.Clear();
        _fieldWarningGrid = Guid.Empty;
        if (_fieldWarningLayer != null) _fieldWarningLayer.gameObject.SetActive(false);
    }

    private void SampleFieldTurretWarnings(float now)
    {
        // 경계 애니메이션의 캐시 대신 터렛 프레임과 맞는 확정 Grid를 읽습니다.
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

        foreach (var row in _rows)
        {
            bool captured = regions.TryIsCapturedAt(row.Position, out bool confirmed) && confirmed;
            bool managed = captured && row.IsInitialized && !row.IsLocked && !row.IsDestroyed;
            if (!_fieldTurretWarnings.TryGetValue(row.EntityId, out var warning))
            {
                if (!managed) continue;
                _fieldTurretWarnings.Add(row.EntityId, warning = new FieldTurretWarning());
            }

            if (warning.WasManaged)
            {
                // 같은 표본에서 파괴와 점유 상실이 겹쳐도 파괴 한 건만 표시합니다.
                if (row.IsDestroyed) SetFieldWarning(warning, FieldWarningKind.Destroyed, now);
                else if (!captured) SetFieldWarning(warning, FieldWarningKind.TerritoryLost, now);
                else if (managed && _damage[row.EntityId].HitAt == now)
                    SetFieldWarning(warning, FieldWarningKind.Hit, now);
            }
            else if (managed) warning.Until = 0;

            // 점유를 잃은 이후에는 현재 시설 위치나 상태로 통지를 갱신하지 않습니다.
            if (managed)
            {
                warning.LastPosition = Point(row);
                warning.Glyph = Style.GlyphFor(row.DefinitionId.Value);
            }
            warning.WasManaged = managed;
        }

        _expiredFieldWarnings.Clear();
        foreach (var entry in _fieldTurretWarnings)
            if (!_byId.ContainsKey(entry.Key) || (!entry.Value.WasManaged && entry.Value.Until <= now))
                _expiredFieldWarnings.Add(entry.Key);
        foreach (var id in _expiredFieldWarnings) _fieldTurretWarnings.Remove(id);
    }

    private void SetFieldWarning(FieldTurretWarning warning, FieldWarningKind kind, float now)
    {
        warning.Kind = kind;
        warning.Until = now + Style.HitHoldSeconds;
    }

    internal void RenderFieldTurretWarnings()
    {
        if (_sampledRegions == null || _fieldTurretWarnings.Count == 0 || !IsHudEntryComplete || IsOpen || IsTransitioning ||
            HudPresentationVisibility.IsSuppressed || !Source.HasFieldActor || _player == null || _player.curHp <= 0 ||
            (_app != null && _app.IsInitialized && _app.LocalInput.IsBlocked))
        {
            HideFieldWarnings();
            return;
        }

        var cameraManager = CameraManager.Current;
        var camera = cameraManager != null ? cameraManager.OutputCamera : OutputCamera;
        if (camera == null || camera.gameObject.scene != gameObject.scene || (cameraManager != null && cameraManager.HasOverride))
        {
            HideFieldWarnings();
            return;
        }
        float scale = 1f / Mathf.Min(1f, Mathf.Max(.1f, View.Canvas.rootCanvas.scaleFactor));
        Rect safeArea = Screen.safeArea;
        Vector2 min = CanvasPoint(safeArea.min);
        Vector2 max = CanvasPoint(safeArea.max);
        Vector2 size = max - min;
        // 좌우 체력, 상단 시간, 하단 열린 스킬 링의 공간을 남깁니다.
        Rect bounds = Rect.MinMaxRect(
            min.x + Mathf.Min(96f * scale, size.x * .18f), min.y + Mathf.Min(300f * scale, size.y * .42f),
            max.x - Mathf.Min(112f * scale, size.x * .2f), max.y - Mathf.Min(100f * scale, size.y * .2f));
        Vector2 playerPoint = CanvasPoint(camera.WorldToScreenPoint(PlayerPosition));
        float hudScale = _app != null && _app.IsInitialized ? _app.DisplaySettings.HudScale : 1f;
        float now = Time.unscaledTime;
        _fieldWarningClusters.Clear();
        foreach (var warning in _fieldTurretWarnings.Values)
        {
            if (warning.Until <= now) continue;
            Vector3 target = camera.WorldToScreenPoint(warning.LastPosition);
            if (target.z <= 0 || camera.pixelRect.Contains(target)) continue;
            Vector2 direction = CanvasPoint(target) - playerPoint;
            float t = Mathf.Min(bounds.width * .5f / Mathf.Max(.01f, Mathf.Abs(direction.x)),
                bounds.height * .5f / Mathf.Max(.01f, Mathf.Abs(direction.y)));
            Vector2 point = bounds.center + direction * t;
            // 우상단의 원형 지도와 CU 게이지를 가리지 않으면서 화살표는 원래 방위를 유지합니다.
            float cornerWidth = Mathf.Min(375f * hudScale, size.x * .25f);
            float cornerDepth = Mathf.Min(395f * hudScale, size.y * .4f);
            if (point.x > max.x - cornerWidth && point.y > max.y - cornerDepth)
                point.y = max.y - cornerDepth;
            AddFieldWarningCluster(point, direction.normalized, warning, 72f * scale);
        }
        if (_fieldWarningClusters.Count == 0)
        {
            HideFieldWarnings();
            return;
        }

        _fieldWarningLayer ??= WarningRect("Field turret warnings", (RectTransform)View.transform, Vector2.zero, Vector2.zero);
        for (int i = 0; i < _fieldWarningClusters.Count; i++)
        {
            if (i == _fieldWarningMarkers.Count) _fieldWarningMarkers.Add(new FieldWarningMarker(_fieldWarningLayer, Style));
            _fieldWarningMarkers[i].Show(_fieldWarningClusters[i], scale, Style);
        }
        for (int i = _fieldWarningClusters.Count; i < _fieldWarningMarkers.Count; i++)
            _fieldWarningMarkers[i].Root.gameObject.SetActive(false);
        _fieldWarningLayer.gameObject.SetActive(true);
    }

    private void HideFieldWarnings()
    {
        if (_fieldWarningLayer != null) _fieldWarningLayer.gameObject.SetActive(false);
    }

    private void AddFieldWarningCluster(Vector2 point, Vector2 direction, FieldTurretWarning warning, float spacing)
    {
        for (int i = 0; i < _fieldWarningClusters.Count; i++)
        {
            var cluster = _fieldWarningClusters[i];
            if ((point - cluster.Point).sqrMagnitude >= spacing * spacing) continue;
            cluster.Count++;
            if (warning.Kind > cluster.Warning.Kind) cluster.Warning = warning;
            _fieldWarningClusters[i] = cluster;
            return;
        }
        _fieldWarningClusters.Add(new FieldWarningCluster { Point = point, Direction = direction, Warning = warning, Count = 1 });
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
        public RectTransform Root { get; }
        private readonly Image _glyph;
        private readonly TacticalGoalArrow _arrow;
        private readonly TacticalSymbolGraphic _badge;
        private readonly TextMeshProUGUI _count;

        public FieldWarningMarker(RectTransform parent, TacticalHudStyle style)
        {
            Root = WarningRect("Turret warning", parent, new Vector2(46, 34), Vector2.zero);
            var surface = Root.gameObject.AddComponent<Image>();
            surface.sprite = style.Common.Get("panel_surface");
            surface.type = surface.sprite != null ? Image.Type.Sliced : Image.Type.Simple;
            surface.color = surface.sprite != null ? Color.white : new Color(.12f, .13f, .13f, .94f);
            surface.raycastTarget = false;

            _glyph = WarningRect("Turret", Root, new Vector2(24, 24), new Vector2(-7, 0)).gameObject.AddComponent<Image>();
            _glyph.preserveAspect = true;
            _glyph.raycastTarget = false;
            _badge = WarningRect("Warning kind", Root, new Vector2(16, 16), new Vector2(13, -6)).gameObject.AddComponent<TacticalSymbolGraphic>();
            _badge.raycastTarget = false;
            _arrow = WarningRect("Direction", Root, new Vector2(16, 13), Vector2.zero).gameObject.AddComponent<TacticalGoalArrow>();
            _arrow.raycastTarget = false;
            _count = WarningRect("Nearby warning count", Root, new Vector2(22, 17), new Vector2(12, 9)).gameObject.AddComponent<TextMeshProUGUI>();
            _count.font = style.Common.LabelFont;
            _count.fontSize = 15f;
            _count.alignment = TextAlignmentOptions.Center;
            _count.color = style.Common.Text;
            _count.raycastTarget = false;
        }

        public void Show(FieldWarningCluster cluster, float scale, TacticalHudStyle style)
        {
            Root.anchoredPosition = cluster.Point;
            Root.localScale = Vector3.one * scale;
            Root.gameObject.SetActive(true);
            _glyph.sprite = cluster.Warning.Glyph;
            _glyph.enabled = _glyph.sprite != null;
            var kind = cluster.Warning.Kind;
            var symbol = kind == FieldWarningKind.Destroyed ? TacticalSymbolGraphic.Symbol.Destroyed :
                kind == FieldWarningKind.TerritoryLost ? TacticalSymbolGraphic.Symbol.RegionExit : TacticalSymbolGraphic.Symbol.Impact;
            var color = kind == FieldWarningKind.TerritoryLost ? style.Common.Accent : style.Enemy;
            if (_badge.Shape != symbol || _badge.color != color) _badge.Set(symbol, color);
            _arrow.color = color;
            _arrow.rectTransform.anchoredPosition = cluster.Direction * 29f;
            _arrow.rectTransform.localEulerAngles = new Vector3(0, 0,
                Mathf.Atan2(cluster.Direction.y, cluster.Direction.x) * Mathf.Rad2Deg - 90f);
            _count.enabled = cluster.Count > 1;
            if (_count.enabled) _count.SetText("{0}", cluster.Count);
        }
    }
}
