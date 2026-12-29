using System.Linq;
using System.Runtime.CompilerServices;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Presentation;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.Tilemaps;

public sealed partial class TacticalCommandController
{
    private sealed class ExplorationScope
    {
        public string Run;
        public string Scene;
        public FieldVisibility.Exploration Memory;
    }

    // App 수명에는 살아 있지만 종료한 App/판을 붙잡지 않습니다. 안전장치로 Scene을 다시 열 수 있습니다.
    private static readonly ConditionalWeakTable<AppRoot, ExplorationScope> Explorations = new();
    private InitialStageCompositionRoot _fieldStage;
    private FieldVisibility _fieldVisibility;
    private FieldMapSurfaces _fieldMaps;
    private string _explorationRun;
    private bool _checkedFieldStage;
    private bool _hasTileBounds;
    private Rect _tileBounds;
    private float _fieldSightRadius;
    private Vector2? ControlUnitSightPosition =>
        _cuVitality.Health > 0 && TryControlPosition(out var point) ? point : (Vector2?)null;

    // 단독 실습은 전장과 같은 지도를 그리되 실제 출격의 탐사 기록은 공유하지 않습니다.
    internal bool StandaloneFieldSight { get; set; }
    internal RectTransform LocalMinimap => _fieldMaps?.LocalMinimapRect;

    public FieldVisibilityState FieldVisibilityAt(Vector2 position) =>
        _fieldVisibility?.At(position) ?? FieldVisibilityState.Unseen;
    public bool UsesSharedFieldSight => _fieldVisibility != null;
    private bool RevealFieldForDebug => _app != null && _app.IsInitialized && _app.DisplaySettings.RevealFieldForDebug;
    internal bool CanPresentFieldPoint(Vector2 position) =>
        _fieldVisibility == null || RevealFieldForDebug || _fieldVisibility.At(position) == FieldVisibilityState.Current;
    internal bool KnowsTurret(TurretPresentationSnapshot turret) =>
        CanPresentFieldPoint(Point(turret)) || _fieldVisibility?.KnowsTurret(turret.EntityId) == true;
    // 지도의 현재 시야 밖으로 필드 경계 표시가 새어 나가지 않도록 반경을 공유합니다.
    internal float LimitBoundarySight(float distance) =>
        _fieldVisibility == null ? distance : Mathf.Min(distance, _fieldSightRadius);
    internal bool ShowFieldTerritory(bool changing)
    {
        var display = _app != null && _app.IsInitialized ? _app.DisplaySettings : null;
        return (display?.FieldTerritory ?? TerritoryDisplay.Always) switch
    {
        TerritoryDisplay.Hidden => false,
        TerritoryDisplay.Changes => changing,
        _ => true
        };
    }

    private void UpdateSharedFieldSight()
    {
        if (_match.IsEmpty || Source.LocalPlayer == null) return;
        if (!StandaloneFieldSight && (_app == null || !_app.IsInitialized)) return;
        if (!_checkedFieldStage)
        {
            _fieldStage = FindObjectsByType<InitialStageCompositionRoot>(FindObjectsSortMode.None)
                .FirstOrDefault(stage => stage.gameObject.scene == gameObject.scene);
            if (_fieldStage != null || StandaloneFieldSight)
                foreach (var tilemap in FindObjectsByType<TilemapRenderer>(FindObjectsSortMode.None))
                {
                    if (tilemap.gameObject.scene != gameObject.scene || !tilemap.enabled) continue;
                    var b = tilemap.bounds;
                    var terrain = Rect.MinMaxRect(b.min.x, b.min.y, b.max.x, b.max.y);
                    if (terrain.width <= 0 || terrain.height <= 0) continue;
                    _tileBounds = _hasTileBounds ? Enclose(_tileBounds, terrain) : terrain;
                    _hasTileBounds = true;
                }
            _checkedFieldStage = true;
        }
        var camera = CameraManager.Current;
        if ((!StandaloneFieldSight && _fieldStage == null) || camera == null || camera.OutputCamera.gameObject.scene != gameObject.scene ||
            !camera.OutputCamera.orthographic || camera.FieldOrthographicSize <= 0) return;

        string run = _fieldStage?.Recovery?.Ledger.RunId.ToString("N") ?? _match.Value;
        var bounds = SharedSightBounds();
        if (bounds.width <= 0 || bounds.height <= 0) return;
        if (_fieldVisibility == null || _explorationRun != run || _fieldVisibility.Bounds != bounds)
        {
            _fieldVisibility?.Dispose();
            var scope = StandaloneFieldSight ? new ExplorationScope() : Explorations.GetValue(_app, _ => new ExplorationScope());
            if (scope.Run != run || scope.Scene != gameObject.scene.path)
            {
                scope.Run = run;
                scope.Scene = gameObject.scene.path;
                scope.Memory = new FieldVisibility.Exploration();
            }
            _explorationRun = run;
            _fieldVisibility = new FieldVisibility(bounds, scope.Memory);
            _fieldMaps ??= new FieldMapSurfaces(View, Style);
        }
        if (!StandaloneFieldSight) _app.DisplaySettings.BindFieldDebugMatch(_match.Value);
        if (!Source.HasFieldActor || Source.LocalPlayer.curHp <= 0 || _fieldStage?.IsRecovering == true) return;

        // 기본 카메라 높이는 기준값만 제공합니다. 화면 비율이나 지도 줌으로 탐사 반경이 변하지 않습니다.
        _fieldSightRadius = camera.FieldOrthographicSize * 1.65f;
#if UNITY_EDITOR
        if (IsEditorTerritoryPreviewing) return;
#endif
        _fieldVisibility.Observe(PlayerPosition, _fieldSightRadius, Regions, _rows, ControlUnitSightPosition);
    }

    private void PruneUnobservedSelection()
    {
        if (_fieldVisibility == null) return;
        _batch.RemoveWhere(id => !_byId.TryGetValue(id, out var row) || !KnowsTurret(row));
        if (Selected != null) return;
        _selected = default;
        foreach (var id in _batch) { _selected = id; break; }
    }

    private Rect SharedSightBounds()
    {
        Rect bounds = _hasTileBounds ? Enclose(_tileBounds, WorldBounds) : WorldBounds;
        if (gameObject.scene.path == AppRoot.DefaultStage1Scene) return bounds;
        return Style.OverviewTerrain != null && Style.TerrainScene == gameObject.scene.path
            ? Enclose(bounds, Style.TerrainBounds) : bounds;
    }

    private static Rect Enclose(Rect a, Rect b) => Rect.MinMaxRect(
        Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin), Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax));

    internal void RenderSharedFieldSight()
    {
        if (_fieldMaps == null || _fieldVisibility == null) return;
        var camera = OutputCamera;
        bool active = Source.HasFieldActor && Source.LocalPlayer != null && Source.LocalPlayer.curHp > 0 &&
            camera != null && camera.gameObject.scene == gameObject.scene &&
            (StandaloneFieldSight || (_fieldStage != null && !_fieldStage.IsRecovering));
        bool normalField = active && !IsOpen && !IsTransitioning &&
            !HudPresentationVisibility.IsSuppressed && !(_app != null && _app.IsInitialized && _app.LocalInput.IsBlocked);
        bool showMini = normalField && (_app == null || !_app.IsInitialized || _app.DisplaySettings.ShowFieldMinimap);
        bool showOverview = IsOpen && _app != null && _app.IsInitialized && _app.DisplaySettings.ShowTacticalOverview;
        bool showFog = active && (IsOpen || !(CameraManager.Current?.HasOverride ?? false));
        var sight = _fieldVisibility;
#if UNITY_EDITOR
        if (active && IsEditorTerritoryPreviewing)
        {
            // 검증 위치와 확보 구역은 같은 판의 탐사 기억으로 기록하지 않습니다.
            if (_editorTerritorySight == null || _editorTerritorySight.Bounds != _fieldVisibility.Bounds)
            {
                _editorTerritorySight?.Dispose();
                _editorTerritorySight = new FieldVisibility(_fieldVisibility.Bounds, new FieldVisibility.Exploration());
            }
            sight = _editorTerritorySight;
            sight.Observe(PlayerPosition, _fieldSightRadius, DisplayedRegions, controlUnitPosition: ControlUnitSightPosition);
        }
        else
#endif
        if (active && _fieldSightRadius > 0)
            sight.MoveObserver(PlayerPosition, _fieldSightRadius);
        var display = _app != null && _app.IsInitialized ? _app.DisplaySettings : null;
        _fieldMaps.Render(this, sight, showFog, showMini, showOverview, RevealFieldForDebug,
            display?.HudScale ?? UiDisplaySettings.DefaultScale, display?.CompactMinimap == true);
    }

    private void ReleaseSharedFieldSight()
    {
        _fieldMaps?.Dispose();
        _fieldMaps = null;
        _fieldVisibility?.Dispose();
        _fieldVisibility = null;
    }
}
