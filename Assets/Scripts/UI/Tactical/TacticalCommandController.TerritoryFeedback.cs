// 확정 점유 변경을 Field 연출과 기존 완료 Alert에 연결합니다.
// 지도와 게임 판정은 최신 Snapshot을 유지하며 표시 구독만 관리합니다.
using System.Collections.Generic;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation;
using UnityEngine;

public sealed partial class TacticalCommandController
{
    private IRegionGridSource _territorySource;
    private FieldTerritoryRenderer _territoryRenderer;
    internal FieldTerritoryRenderer TerritorySurface => _territoryRenderer;
    private readonly TerritoryCaptureNotices _territoryNotices = new();
    private RegionGridSnapshot _previousTerritory;
    private readonly List<int> _recentlyLostCells = new();
    private float _lossUntil;
    internal IReadOnlyList<int> RecentlyLostCells => _recentlyLostCells;
    internal float TerritoryLossOpacity => Mathf.Clamp01(_lossUntil - Time.unscaledTime);
    /// <summary>HUD와 지도에 그리는 셀입니다. 명령과 시뮬레이션에는 Regions를 사용합니다.</summary>
    public RegionGridSnapshot DisplayedRegions => _territoryRenderer?.DisplayedSnapshot ?? Regions;

#if UNITY_EDITOR
    private FieldVisibility _editorTerritorySight;
    public bool IsEditorTerritoryPreviewing => _territoryRenderer != null && _territoryRenderer.IsEditorPreviewing;

    /// <summary>Game Debugger가 실제 Grid로 만든 로컬 표시 Preview를 재생합니다.</summary>
    public double SetEditorTerritoryPreview(RegionGridSnapshot snapshot, bool reduceMotion, float? fadeDistance)
    {
        if (!isActiveAndEnabled || _territoryRenderer == null || snapshot == null || Regions == null ||
            snapshot.MatchId != Regions.MatchId || !ReferenceEquals(snapshot.Definition, Regions.Definition))
            return double.NegativeInfinity;

        double sweepEndsAt = _territoryRenderer.SetEditorPreview(snapshot, reduceMotion, fadeDistance);
        RefreshRegionRaster();
        return sweepEndsAt;
    }

    public void ClearEditorTerritoryPreview()
    {
        if (!IsEditorTerritoryPreviewing) return;
        ReleaseEditorTerritoryPreview();
        RefreshRegionRaster();
    }

    private void ReleaseEditorTerritoryPreview()
    {
        if (_territoryRenderer != null) _territoryRenderer.ClearEditorPreview();
        _editorTerritorySight?.Dispose();
        _editorTerritorySight = null;
    }
#endif

    private void RefreshTerritoryFeedback()
    {
        if (_territoryRenderer == null) return;
        var source = Source.Turrets?.Regions;
        if (!ReferenceEquals(source, _territorySource))
        {
            StopTerritoryFeedback(); _territorySource = source;
            if (_territorySource != null)
            {
                _territorySource.Changed += OnTerritoryChanged;
                OnTerritoryChanged(_territorySource.Snapshot);
            }
        }
        double now = Time.unscaledTimeAsDouble;
        _territoryRenderer.Presentation.Tick(now);
        var snapshot = _territoryRenderer.Presentation.Snapshot;
        _territoryNotices.Align(_territoryRenderer.Presentation.SweepEndsAt, Style.CaptureToastFreshSeconds);
        if (!Source.HasFieldActor || _player == null || _player.curHp <= 0) { _territoryNotices.Clear(); return; }
        if (!_territoryNotices.Ready(snapshot, now) || !IsHudEntryComplete || IsTransitioning || HudPresentationVisibility.IsSuppressed ||
            (_app != null && _app.IsInitialized && _app.LocalInput.IsBlocked)) return;
        if (GameAlerts.TryShowIfIdle("점유 완료", AlertTone.Success, _territoryNotices.Key(snapshot))) _territoryNotices.Clear();
    }

    private void OnTerritoryChanged(RegionGridSnapshot snapshot)
    {
        if (_territoryRenderer == null) return;
        if (snapshot != null && Source.RequiresCommands && snapshot.MatchId != Source.BoundMatchId) return;
        double now = Time.unscaledTimeAsDouble;
        ObserveLostCells(snapshot);
        var receipt = _territoryRenderer.Present(snapshot, now);
        if (receipt == TerritoryExpansionState.Receipt.Ignored) return;
        _territoryNotices.Observe(snapshot, receipt, now, _territoryRenderer.Presentation.SweepEndsAt,
            Style.CaptureMergeSeconds, Style.CaptureToastFreshSeconds);
        // 지도·상단 수치는 확정값을 즉시 읽고 바닥의 중간 표시를 판정에 사용하지 않습니다.
        if (View != null && WorldBounds.width > 0 && WorldBounds.height > 0) RefreshRegionRaster();
    }

    private void ObserveLostCells(RegionGridSnapshot snapshot)
    {
        var previous = _previousTerritory;
        _previousTerritory = snapshot;
        if (snapshot == null || previous == null || previous.GridId != snapshot.GridId ||
            previous.MatchId != snapshot.MatchId || !ReferenceEquals(previous.Definition, snapshot.Definition))
        {
            _recentlyLostCells.Clear(); _lossUntil = 0; return;
        }
        if (snapshot.Revision <= previous.Revision) return;
        bool hadRecentLoss = TerritoryLossOpacity > 0;
        if (!hadRecentLoss) _recentlyLostCells.Clear();
        int newlyLost = 0;
        for (int i = 0; i < snapshot.CapturedCells.Count; i++)
        {
            if (snapshot.CapturedCells[i]) { _recentlyLostCells.Remove(i); continue; }
            if (!previous.CapturedCells[i] || _recentlyLostCells.Contains(i)) continue;
            _recentlyLostCells.Add(i);
            newlyLost++;
        }
        if (newlyLost == 0) return;
        if (!hadRecentLoss && Source.HasFieldActor && _player != null && _player.curHp > 0)
            GameAlerts.Show("점유 상실", AlertTone.Error, "territory-loss/" + snapshot.GridId + "/" + snapshot.Revision);
        _lossUntil = Time.unscaledTime + 4;
    }

    private void StopTerritoryFeedback()
    {
#if UNITY_EDITOR
        ReleaseEditorTerritoryPreview();
#endif
        if (_territorySource != null) _territorySource.Changed -= OnTerritoryChanged;
        _territorySource = null; _territoryNotices.Clear();
        _previousTerritory = null; _recentlyLostCells.Clear(); _lossUntil = 0;
        _sampledRegions = null;
        if (_territoryRenderer != null) _territoryRenderer.Presentation.Reset(null);
    }
}
