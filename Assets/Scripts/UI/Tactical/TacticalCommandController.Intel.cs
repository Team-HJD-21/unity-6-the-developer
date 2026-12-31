using System.Collections.Generic;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation;
using UnityEngine;

public sealed partial class TacticalCommandController
{
    [Header("Map-only scenery visibility (Scene references)")]
    public Renderer[] SceneryRenderers = System.Array.Empty<Renderer>();
    public BattlefieldSpatialSnapshot Battlefield { get; private set; }
    public bool ShowAllRanges { get; private set; } = true;
    public bool ShowScenery => MapDisplay.ShowTerrainDetail;
    private UiDisplaySettings _standaloneDisplay;
    private UiDisplaySettings MapDisplay => _app != null && _app.DisplaySettings != null
        ? _app.DisplaySettings : (_standaloneDisplay ??= new UiDisplaySettings());
    public bool ShowEnemyGlyphs => _showGlyphs;
    private RegionSceneBinding _regionBinding;
    private InitialStageCompositionRoot _composition;
    private readonly Dictionary<int, StaticRegionCaptureSnapshot> _captureProgress = new();
    private readonly Dictionary<Renderer, bool> _hiddenScenery = new();
    private const string RangesKey = "TheDeveloper.Tactical.AllRanges.v1";

    public TacticalPresentationRules.TurretState StateOf(TeamHJD.Game.Contracts.TurretPresentationSnapshot row)
        => TacticalPresentationRules.State(row, AvailablePower, Pending(row));
    private bool TerritoryLocked(TeamHJD.Game.Contracts.TurretPresentationSnapshot row)
        => IsOpen && row != null && Regions != null && !(Regions.TryIsCapturedAt(row.Position,out bool captured) && captured);
    internal TacticalPresentationRules.TurretState MapStateOf(TeamHJD.Game.Contracts.TurretPresentationSnapshot row)
        => !row.IsDestroyed && !row.IsActivated && TerritoryLocked(row) ? TacticalPresentationRules.TurretState.Locked : StateOf(row);

    internal Color MapStateColor(TacticalPresentationRules.TurretState state) => state switch
    {
        TacticalPresentationRules.TurretState.Active => new Color32(190, 228, 124, 255),
        TacticalPresentationRules.TurretState.Off => new Color32(164, 207, 232, 255),
        TacticalPresentationRules.TurretState.Locked => new Color32(243, 194, 107, 255),
        TacticalPresentationRules.TurretState.Destroyed => new Color32(247, 122, 106, 255),
        _ => StateColor(state)
    };
    public TacticalPresentationRules.CellState StateOfCell(int index)
    {
        var regions = DisplayedRegions;
        StaticRegionCaptureSnapshot progress = null;
        if (regions != null && regions.GridId == Regions?.GridId)
            _captureProgress.TryGetValue(regions.Definition.RegionIds[index], out progress);
        return TacticalPresentationRules.Cell(regions, index, progress);
    }
    public Color StateColor(TacticalPresentationRules.TurretState state) => state switch
    {
        TacticalPresentationRules.TurretState.Active => Color.Lerp(Style.Active, Style.Common.Accent, .32f),
        TacticalPresentationRules.TurretState.Off => Color.Lerp(Style.Inactive, new Color(.37f, .45f, .48f), .55f),
        TacticalPresentationRules.TurretState.Destroyed => Style.Common.Health,
        TacticalPresentationRules.TurretState.Cooling => Style.Common.Power,
        TacticalPresentationRules.TurretState.NoPower => Style.Common.Power,
        TacticalPresentationRules.TurretState.Busy => Style.Common.Accent,
        _ => new Color(.66f,.68f,.66f)
    };
    private void InitializeMapSettings()
    {
        ShowAllRanges = PlayerPrefs.GetInt(RangesKey,0) != 0;
        View.MapSettings.onClick.AddListener(() => {
            View.SettingsDrawer.gameObject.SetActive(!View.SettingsDrawer.gameObject.activeSelf);
            RefreshMapSettings();
            UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(null);
        });
        View.Ranges.onClick.AddListener(() => SetMapVisibility(!ShowAllRanges,ShowScenery));
        View.Scenery.onClick.AddListener(() => SetMapVisibility(ShowAllRanges,!ShowScenery));
        View.ClearGoal.onClick.AddListener(ClearGoal);
        RefreshMapSettings();
    }
    public void SetMapVisibility(bool allRanges, bool scenery, bool save = true)
    {
        ShowAllRanges = allRanges;
        MapDisplay.ShowTerrainDetail = scenery;
        if (save)
        {
            PlayerPrefs.SetInt(RangesKey, allRanges ? 1 : 0);
            MapDisplay.SaveTerrainDetail();
            PlayerPrefs.Save();
        }
        ApplySceneryVisibility(); RefreshMapSettings();
        UnityEngine.EventSystems.EventSystem.current?.SetSelectedGameObject(null);
    }
    private void RefreshMapSettings()
    {
        View.RangeLabel.text = ShowAllRanges ? "사거리   전체" : "사거리   선택만";
        View.RangeState.Set(ShowAllRanges?TacticalSymbolGraphic.Symbol.RangeAll:TacticalSymbolGraphic.Symbol.RangeSelected,ShowAllRanges?Style.Common.Accent:Style.Common.Text);
        View.SceneryLabel.text = UsesSharedFieldSight
            ? (ShowScenery ? "지형   상세" : "지형   간소화")
            : (ShowScenery ? "지형지물   표시" : "지형지물   숨김");
        View.SceneryState.Set(ShowScenery?TacticalSymbolGraphic.Symbol.TerrainVisible:TacticalSymbolGraphic.Symbol.TerrainHidden,ShowScenery?Style.Common.Accent:Style.Common.Text);
        View.RangeLabel.color=ShowAllRanges?Style.Common.Accent:Style.Common.Text;
        View.SceneryLabel.color=ShowScenery?Style.Common.Accent:Style.Common.Text;
        View.MapSettings.GetComponent<TeamHJD.Game.Presentation.UiButtonFeedback>().Text =
            View.SettingsDrawer.gameObject.activeSelf ? Style.Common.Accent : Style.Common.Text;
        View.ClearGoal.gameObject.SetActive(_hasGoal);
    }
    private void ApplySceneryVisibility()
    {
        if(!IsOpen || ShowScenery) { RestoreScenery(); return; }
        foreach(var renderer in SceneryRenderers)
        {
            if(renderer==null || renderer.gameObject.scene!=gameObject.scene ||
                renderer.GetComponentInParent<TeamHJD.Game.FieldTurrets.FieldTurretBase>()!=null ||
                renderer.GetComponentInParent<PlayerInfo>()!=null || renderer.GetComponentInParent<EnemyHealth>()!=null)continue;
            if(!_hiddenScenery.ContainsKey(renderer))_hiddenScenery[renderer]=renderer.forceRenderingOff;
            renderer.forceRenderingOff=true;
        }
    }
    private void RestoreScenery()
    {
        foreach(var item in _hiddenScenery)if(item.Key!=null)item.Key.forceRenderingOff=item.Value;
        _hiddenScenery.Clear();
    }
    private void CaptureIntel()
    {
        if(_regionBinding==null || _regionBinding.Controller!=Source.Turrets)
            foreach(var binding in FindObjectsByType<RegionSceneBinding>(FindObjectsSortMode.None))
                if(binding.gameObject.scene==gameObject.scene && binding.Controller==Source.Turrets){_regionBinding=binding;break;}
        if(_composition==null)
            foreach(var root in FindObjectsByType<InitialStageCompositionRoot>(FindObjectsSortMode.None))
                if(root.gameObject.scene==gameObject.scene){_composition=root;break;}
        var battlefield=_composition!=null?_composition.TacticalBattlefield:null;
        Battlefield=battlefield!=null && battlefield.MatchId==Source.BoundMatchId?battlefield:null;
        _captureProgress.Clear();
        if(Regions!=null && _regionBinding!=null && _regionBinding.HasWriteAuthority && !_regionBinding.UsesConnectedCellCapture &&
            _regionBinding.Source?.Snapshot?.GridId==Regions.GridId)
            foreach(var progress in _regionBinding.StaticCaptureProgress)_captureProgress[progress.RegionId]=progress;
        RefreshIntelLabels();
    }
    public readonly struct CaptureMarker
    {
        public readonly Vector2 Position;
        public readonly float Progress;
        public readonly bool Holding;
        public readonly int CellIndex;

        public CaptureMarker(Vector2 position, float progress, bool holding, int cellIndex = -1)
        {
            Position = position;
            Progress = progress;
            Holding = holding;
            CellIndex = cellIndex;
        }
    }

    internal readonly struct CaptureLossMarker
    {
        public readonly int CellIndex;
        public readonly Vector2 Position;
        public readonly float Remaining;

        public CaptureLossMarker(int cellIndex, Vector2 position, float remaining)
        {
            CellIndex = cellIndex;
            Position = position;
            Remaining = remaining;
        }
    }

    internal bool UsesConnectedCellCapture => _regionBinding != null && _regionBinding.UsesConnectedCellCapture;
    public readonly List<CaptureMarker> CaptureMarkers=new();
    private readonly List<CaptureLossMarker> _captureLossMarkers = new();
    internal IReadOnlyList<CaptureLossMarker> CaptureLossMarkers => _captureLossMarkers;
    internal IReadOnlyCollection<(int ThreatenedCell, int OutsideCell, int InsideCell)> CapturePressureEntries =>
        UsesConnectedCellCapture && Regions != null && _regionBinding.Source?.Snapshot?.GridId == Regions.GridId
            ? _regionBinding.CellPressureEntries : System.Array.Empty<(int, int, int)>();

    private void RefreshIntelLabels()
    {
        CaptureMarkers.Clear();
        _captureLossMarkers.Clear();
        if (Regions == null || _regionBinding == null) return;
        var g=Regions.Definition.Geometry;
        if (_regionBinding.UsesConnectedCellCapture && _regionBinding.Source?.Snapshot?.GridId == Regions.GridId)
        {
            var settings = _regionBinding.CaptureSettings;
            foreach (var cell in _regionBinding.CellCaptureProgress)
                CaptureMarkers.Add(new CaptureMarker(CaptureCellCenter(g, cell.Cell),
                    Mathf.Clamp01((float)(cell.HoldSeconds / settings.HoldSeconds)),
                    !cell.IsContested, cell.Cell));

            // 잠깐 지나가는 적을 강조하지 않습니다. 짧은 디버그 시간에도 경고가 먼저 보이게 합니다.
            double warningDelay = System.Math.Min(AdjacentCellCapture.EnemyContestSeconds, settings.LossSeconds * .2);
            foreach (var cell in _regionBinding.CellLossProgress)
                if (cell.ElapsedSeconds >= warningDelay)
                    _captureLossMarkers.Add(new CaptureLossMarker(cell.Cell, CaptureCellCenter(g, cell.Cell),
                        Mathf.Clamp01((float)(1 - cell.ElapsedSeconds / settings.LossSeconds))));
            _captureLossMarkers.Sort(static (left, right) => left.Remaining.CompareTo(right.Remaining));
            return;
        }
        foreach(var p in _captureProgress.Values)
        {
            if(p.IsSecured || p.HoldSeconds<=0 && p.Reason!=StaticRegionCaptureReason.Holding)continue;
            Vector2 sum=Vector2.zero;int count=0;
            for(int y=0;y<g.CellsY;y++)for(int x=0;x<g.CellsX;x++)
                if(Regions.Definition.RegionIds[Regions.Definition.GetCellIndex(x,y)]==p.RegionId)
                {sum+=new Vector2((float)(g.MinimumX+(x+.5)*g.CellWidth),(float)(g.MinimumY+(y+.5)*g.CellHeight));count++;}
            if(count>0)CaptureMarkers.Add(new CaptureMarker(sum/count,Mathf.Clamp01((float)(p.HoldSeconds/System.Math.Max(.001,_regionBinding.CaptureSettings.HoldSeconds))),p.Reason==StaticRegionCaptureReason.Holding));
        }
    }

    internal static Vector2 CaptureCellCenter(BattlefieldGridConfiguration grid, int cell) =>
        new((float)(grid.MinimumX + (cell % grid.CellsX + .5) * grid.CellWidth),
            (float)(grid.MinimumY + (cell / grid.CellsX + .5) * grid.CellHeight));

    private int _fieldCaptureRegion=-1;
    private int _lastExitedCaptureRegion = -1;
    private float _fieldExitAt=-100,_fieldStatusChanged=-100;
    private TacticalPresentationRules.FieldState _fieldStatus;
    private void RefreshFieldStatus(bool field)
    {
        if(IsTransitioning)
        {
            View.FieldStatusGroup.alpha=0;
            View.FieldStatusGroup.gameObject.SetActive(false);
            return;
        }
        var state=TacticalPresentationRules.FieldState.Hidden;
        StaticRegionCaptureSnapshot statusProgress=null;
        string cellCaption = null;
        if(_fieldCaptureRegion>=0 && (!_captureProgress.TryGetValue(_fieldCaptureRegion,out var previous) || previous.IsSecured || previous.HoldSeconds<=0 && previous.Reason!=StaticRegionCaptureReason.Holding))_fieldCaptureRegion=-1;
        var displayRegions = DisplayedRegions;
        if(field && !IsOpen && !IsTransitioning && displayRegions!=null && !(_app!=null && _app.IsInitialized && _app.LocalInput.IsBlocked))
        {
            var position=new BattlefieldPoint(PlayerPosition.x,PlayerPosition.y);
            int region=-1;if(displayRegions.Definition.TryGetCellIndex(position,out int index))region=displayRegions.Definition.RegionIds[index];
            bool usesLiveProgress = displayRegions.GridId == Regions?.GridId;
            StaticRegionCaptureSnapshot progress = null;
            if (usesLiveProgress) _captureProgress.TryGetValue(region,out progress);
            statusProgress=progress;
            if (_fieldCaptureRegion >= 0 && region != _fieldCaptureRegion)
            {
                _lastExitedCaptureRegion = _fieldCaptureRegion;
                _fieldExitAt = Time.unscaledTime;
                _fieldCaptureRegion = -1;
            }
            if(progress!=null && !progress.IsSecured && progress.Reason==StaticRegionCaptureReason.Holding)_fieldCaptureRegion=region;
            bool recentlyLeft = usesLiveProgress && region != _lastExitedCaptureRegion &&
                Time.unscaledTime - _fieldExitAt < 2.4f &&
                _captureProgress.TryGetValue(_lastExitedCaptureRegion, out var exited) &&
                exited.Reason == StaticRegionCaptureReason.NoParticipant && exited.HoldSeconds > 0;
            if (recentlyLeft) statusProgress = _captureProgress[_lastExitedCaptureRegion];
            state=TacticalPresentationRules.Field(displayRegions,position,progress,recentlyLeft);
            if (usesLiveProgress && _regionBinding?.UsesConnectedCellCapture == true &&
                _regionBinding.Source?.Snapshot?.GridId == displayRegions.GridId && region >= 0)
            {
                double holdSeconds = _regionBinding.CaptureSettings.HoldSeconds;
                foreach (var cell in _regionBinding.CellCaptureProgress)
                {
                    if (cell.Cell != index) continue;
                    state = cell.IsContested ? TacticalPresentationRules.FieldState.Contested : TacticalPresentationRules.FieldState.Capturing;
                    int percent = Mathf.Clamp(Mathf.FloorToInt((float)(cell.HoldSeconds / holdSeconds * 100)), 0, 99);
                    cellCaption = cell.IsContested ? "대치" : "확보 중";
                    if (percent > 0) cellCaption += $"  {percent}%";
                    break;
                }
            }
        }
        if(state!=_fieldStatus)
        {
            _fieldStatus=state;_fieldStatusChanged=Time.unscaledTime;
            if(state!=TacticalPresentationRules.FieldState.Hidden)
            {
                Color tone=state==TacticalPresentationRules.FieldState.LeftCapture || state==TacticalPresentationRules.FieldState.Contested?Color.Lerp(Style.Enemy,Style.Common.Text,.55f):state==TacticalPresentationRules.FieldState.Outside || state==TacticalPresentationRules.FieldState.Locked?Style.Common.Text:Color.Lerp(Style.Common.Power,Style.Common.Text,.55f);
                View.FieldStatusLabel.color=tone;
                View.FieldStatusIcon.Set(state switch{TacticalPresentationRules.FieldState.Capturing=>TacticalSymbolGraphic.Symbol.Capturing,TacticalPresentationRules.FieldState.Paused=>TacticalSymbolGraphic.Symbol.Busy,TacticalPresentationRules.FieldState.LeftCapture=>TacticalSymbolGraphic.Symbol.RegionExit,TacticalPresentationRules.FieldState.Locked=>TacticalSymbolGraphic.Symbol.Locked,TacticalPresentationRules.FieldState.Contested=>TacticalSymbolGraphic.Symbol.Threat,_=>TacticalSymbolGraphic.Symbol.OutsideTerritory},tone);
            }
        }
        if(state!=TacticalPresentationRules.FieldState.Hidden)
        {
            string caption=cellCaption ?? TacticalPresentationRules.FieldCaption(state,statusProgress,
                statusProgress!=null && _regionBinding!=null?_regionBinding.CaptureSettings.HoldSeconds:0);
            if(View.FieldStatusLabel.text!=caption)
            {
                View.FieldStatusLabel.text=caption;
                _fieldMaps?.LayoutRegionStatus();
            }
        }
        float sinceChange = Time.unscaledTime - _fieldStatusChanged;
        // 지형 진입은 잠깐 알리고, 확보가 진행되거나 막힌 동안에는 현재 판단을 계속 보여줍니다.
        bool traversal = state == TacticalPresentationRules.FieldState.Outside || state == TacticalPresentationRules.FieldState.Locked;
        float target = state == TacticalPresentationRules.FieldState.Hidden || traversal && sinceChange > 2.2f ? 0 : 1;
        View.FieldStatusGroup.alpha=Mathf.MoveTowards(View.FieldStatusGroup.alpha,target,Time.unscaledDeltaTime/.14f);
        float pulse=Mathf.Sin(Mathf.Clamp01(sinceChange/.5f)*Mathf.PI);
        View.FieldStatusContent.localScale=Vector3.one*(1+pulse*.045f);
        View.FieldStatusGroup.gameObject.SetActive(target>0 || View.FieldStatusGroup.alpha>.001f);
    }
    public void SetGoal(Vector2 position)
    {
        _goal=new Vector2(Mathf.Clamp(position.x,WorldBounds.xMin,WorldBounds.xMax),Mathf.Clamp(position.y,WorldBounds.yMin,WorldBounds.yMax));
        _hasGoal=true; _goalSetAt=Time.unscaledTime; RefreshMapSettings();
    }
    public void ClearGoal() { _hasGoal=false; RefreshMapSettings(); }
    private float _goalSetAt;
}
