// 공용 낮밤 원본과 로컬 Player의 실제 감속 상태를 읽습니다. 확정되지 않은 점유 분모/효과 시간을 만들지 않습니다.
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation;
using TeamHJD.Game.Presentation.Scene;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

public sealed class CombatHudHeader : MonoBehaviour
{
    public CombatHudStyle Style;
    public PlayerSkillHud PlayerHud;
    public TMP_Text ClockLabel, OccupancyLabel, SlowCount, SlowDescription;
    public CanvasGroup SlowGroup;
    public GameObject OccupancyTitle, OccupancyDivider;
    public RectTransform HeaderBackplate;
    private bool _hasConfirmedOccupancy;
    private bool _battleMode;
    public void SetBattleMode(bool active) { _battleMode = active; ApplyOccupancyLayout(); }
    private InitialStagePlayerHUD _regionSource;
    private float _nextRegionSearch;
    private int _lastCaptured=int.MinValue,_lastEligible=int.MinValue;
    private IMatchDayNightCycle _clock;
    private MonoBehaviour _clockObject;
    private float _nextClockSearch;
    private PlayerSkillController _owner;
    private PlayerMatchPresence _presence;
    private PlayerSlowEffects _slow;
    private RectTransform _spaceshipReadout;
    private TMP_Text _spaceshipClock, _spaceshipOccupancy;
    private Canvas _fieldCanvas, _spaceshipCanvas;
    private readonly CombatHudTransition _slowVisibility = new();
    private int _lastSeconds = int.MinValue;
    private string _lastPhase;
    private float _warningAt = float.NegativeInfinity;
    public bool IsTimeWarning { get; private set; }
    public void SetConfirmedOccupancy(int capturedEligibleCells, int eligibleCells)
    {
        bool confirmed=eligibleCells>0 && capturedEligibleCells>=0 && capturedEligibleCells<=eligibleCells;
        if(_hasConfirmedOccupancy==confirmed && _lastCaptured==capturedEligibleCells && _lastEligible==eligibleCells)return;
        _lastCaptured=capturedEligibleCells;_lastEligible=eligibleCells;_hasConfirmedOccupancy=confirmed;
        double percent=confirmed?100.0*capturedEligibleCells/eligibleCells:0;
        // 100%는 보스 진입과 같은 실제 완료를 뜻합니다. 마지막 셀이 남아 있으면 반올림으로 완료를 표시하지 않습니다.
        int wholePercent=confirmed && capturedEligibleCells==eligibleCells?100:Mathf.Min(99,Mathf.RoundToInt((float)percent));
        OccupancyLabel.text = !confirmed?"":percent>0 && percent<.1?"<0.1%":percent>0 && percent<1?
            percent.ToString("0.0",System.Globalization.CultureInfo.InvariantCulture)+"%":$"{wholePercent}%";
        ApplyOccupancyLayout();
    }
    private void ApplyOccupancyLayout()
    {
        bool visible = _hasConfirmedOccupancy && !_battleMode;
        OccupancyLabel.gameObject.SetActive(visible);
        if(OccupancyTitle!=null)OccupancyTitle.SetActive(visible);
        if(OccupancyDivider!=null)OccupancyDivider.SetActive(visible);
        ClockLabel.gameObject.SetActive(!_battleMode);
        ClockLabel.rectTransform.anchoredPosition = new Vector2(visible ? -88 : 0,-28);
        OccupancyLabel.rectTransform.sizeDelta=new Vector2(132,40);
        OccupancyLabel.rectTransform.anchoredPosition=new Vector2(174,-28);
        OccupancyLabel.enableAutoSizing=true;OccupancyLabel.fontSizeMin=20;OccupancyLabel.fontSizeMax=24;
        OccupancyLabel.textWrappingMode=TextWrappingModes.NoWrap;
        ((RectTransform)transform).SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,visible?520:300);
        if(HeaderBackplate!=null)
        {
            HeaderBackplate.gameObject.SetActive(!_battleMode);
            HeaderBackplate.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal,visible?520:300);
        }
    }
    private void OnEnable()
    {
        _hasConfirmedOccupancy=false;_lastCaptured=_lastEligible=int.MinValue;_regionSource=null;_nextRegionSearch=0;
        OccupancyLabel.text = ""; ClockLabel.text = "-- --:--"; ApplyOccupancyLayout();
        _lastSeconds = int.MinValue; _lastPhase = null; _warningAt = float.NegativeInfinity;
        ApplyClock(-1, "--");
    }
    private void LateUpdate()
    {
        if (_clockObject == null && Time.unscaledTime >= _nextClockSearch)
        {
            _nextClockSearch = Time.unscaledTime + .5f; _clock = null;
            foreach (var behaviour in FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None))
                if (behaviour.gameObject.scene == gameObject.scene && behaviour is IMatchDayNightCycle cycle)
                { _clock = cycle; _clockObject = behaviour; break; }
        }
        double remaining = _clockObject != null ? _clock.RemainingSeconds : double.NaN;
        int seconds = double.IsNaN(remaining) || double.IsInfinity(remaining) ? -1 : (int)System.Math.Min(int.MaxValue, System.Math.Ceiling(System.Math.Max(0, remaining)));
        string phase = _clockObject != null && !_clock.TimeOfDayId.IsEmpty ? _clock.Phase.ToString().ToUpperInvariant() : "--";
        ApplyClock(seconds, phase);
        if (_owner != PlayerHud.Owner)
        {
            _owner = PlayerHud.Owner; _slow = _owner != null ? _owner.GetComponent<PlayerSlowEffects>() : null;
            _presence = _owner != null ? _owner.GetComponent<PlayerMatchPresence>() : null;
            _regionSource=null;
            _slowVisibility.Snap(0);
        }
        RefreshConfirmedOccupancy();
        RefreshSpaceshipReadout();
        int count = _slow != null && _slow.isActiveAndEnabled ? _slow.ActiveEffectCount : 0;
        _slowVisibility.Set(count > 0 ? 1 : 0, Style.SlideSeconds);
        SlowGroup.alpha = _slowVisibility.Tick(Time.unscaledDeltaTime); SlowGroup.blocksRaycasts = count > 0;
        if (SlowGroup.alpha > 0) PlaceSlowIndicator();
        SlowCount.text = count > 1 ? count.ToString() : "";
        SlowDescription.text = count > 0 ? $"이동 속도 {Mathf.RoundToInt(_slow.SpeedMultiplier * 100)}%" : "";
    }
    // 감속 툴팁도 포인터를 받으므로 미니맵의 실제 왼쪽 경계 바깥에 배치합니다.
    private void PlaceSlowIndicator()
    {
        var indicator = (RectTransform)SlowGroup.transform;
        var parent = (RectTransform)indicator.parent;
        float scale = indicator.localScale.x;
        float right = -95f * scale;
        var tactical = _regionSource != null ? _regionSource.Tactical : null;
        var map = tactical != null ? tactical.LocalMinimap : null;
        if (map != null && map.gameObject.activeInHierarchy)
        {
            Vector3 left = map.TransformPoint(map.rect.xMin, map.rect.center.y, 0);
            right = Mathf.Min(right, parent.InverseTransformPoint(left).x - parent.rect.xMax - 16f * scale);
        }
        indicator.anchoredPosition = new Vector2(right, indicator.anchoredPosition.y);
    }

    private void RefreshConfirmedOccupancy()
    {
        if(_regionSource==null && _owner!=null && Time.unscaledTime>=_nextRegionSearch)
        {
            _nextRegionSearch=Time.unscaledTime+.5f;
            foreach(var source in FindObjectsByType<InitialStagePlayerHUD>(FindObjectsSortMode.None))
                if(source.gameObject.scene==gameObject.scene && source.LocalPlayer!=null && source.LocalPlayer.gameObject==_owner.gameObject)
                {_regionSource=source;break;}
        }
        var tactical=_regionSource!=null && _regionSource.isActiveAndEnabled?_regionSource.Tactical:null;
        var regions=tactical!=null && tactical.isActiveAndEnabled?tactical.DisplayedRegions:null;
        if(regions!=null && (!_regionSource.RequiresCommands || regions.MatchId==_regionSource.BoundMatchId))
            SetConfirmedOccupancy(regions.CapturedCellCount,regions.Definition.CapturableCellCount);
        else SetConfirmedOccupancy(-1,0);
    }

    private void RefreshSpaceshipReadout()
    {
        var tactical = _regionSource != null ? _regionSource.Tactical : null;
        bool visible = _presence != null && _presence.CanReport &&
            _presence.Location == MatchPlayerLocation.Spaceship &&
            tactical != null && tactical.View != null && _hasConfirmedOccupancy && _lastSeconds >= 0 && !_battleMode &&
            !HudPresentationVisibility.IsSuppressed;
        if (!visible)
        {
            if (_spaceshipReadout != null) _spaceshipReadout.gameObject.SetActive(false);
            return;
        }

        // 방문 중 전투 Canvas가 꺼지므로 같은 상단바 그래픽을 전술 Canvas에서 표시합니다.
        if (_spaceshipReadout == null) MountSpaceshipReadout(tactical.View.Canvas);
        _spaceshipReadout.localScale = transform.localScale *
            (_fieldCanvas.scaleFactor / Mathf.Max(.001f, _spaceshipCanvas.scaleFactor));
        _spaceshipReadout.gameObject.SetActive(true);
        _spaceshipClock.text = ClockLabel.text;
        _spaceshipClock.color = ClockLabel.color;
        _spaceshipClock.rectTransform.localScale = ClockLabel.rectTransform.localScale;
        _spaceshipOccupancy.text = OccupancyLabel.text;
    }

    private void MountSpaceshipReadout(Canvas canvas)
    {
        var fieldHeader = (RectTransform)transform;
        _fieldCanvas = PlayerHud.GetComponent<Canvas>().rootCanvas;
        _spaceshipCanvas = canvas.rootCanvas;
        var readout = new GameObject("Spaceship Mission Status", typeof(RectTransform));
        _spaceshipReadout = (RectTransform)readout.transform;
        _spaceshipReadout.SetParent(canvas.transform, false);
        _spaceshipReadout.anchorMin = fieldHeader.anchorMin;
        _spaceshipReadout.anchorMax = fieldHeader.anchorMax;
        _spaceshipReadout.pivot = fieldHeader.pivot;
        _spaceshipReadout.anchoredPosition = fieldHeader.anchoredPosition;
        _spaceshipReadout.sizeDelta = fieldHeader.sizeDelta;

        // 상단바의 그래픽 자식만 복제하고 시계·점유를 읽는 컴포넌트는 기존 한 개를 유지합니다.
        foreach (RectTransform source in fieldHeader)
        {
            var copy = Instantiate(source, _spaceshipReadout, false);
            copy.name = source.name;
            if (source == ClockLabel.rectTransform) _spaceshipClock = copy.GetComponent<TMP_Text>();
            if (source == OccupancyLabel.rectTransform) _spaceshipOccupancy = copy.GetComponent<TMP_Text>();
        }
        foreach (var graphic in readout.GetComponentsInChildren<Graphic>(true)) graphic.raycastTarget = false;
    }

    private void ApplyClock(int seconds, string phase)
    {
        IsTimeWarning = seconds >= 0 && seconds <= 5;
        if (_lastSeconds != seconds || _lastPhase != phase)
        {
            _lastSeconds = seconds; _lastPhase = phase;
            ClockLabel.text = seconds >= 0 ? $"{phase} {seconds / 60:00}:{seconds % 60:00}" : $"{phase} --:--";
            _warningAt = IsTimeWarning ? Time.unscaledTime : float.NegativeInfinity;
        }
        ClockLabel.color = IsTimeWarning ? Style.Health : Style.Text;
        float pulse = 1 - Mathf.SmoothStep(0, 1, Mathf.Clamp01((Time.unscaledTime - _warningAt) / .32f));
        ClockLabel.rectTransform.localScale = Vector3.one * (1 + (IsTimeWarning ? .12f * pulse : 0));
    }
    private void OnDisable()
    {
        _owner = null; _presence = null; _slow = null; _clock = null; _clockObject = null; _regionSource=null;
        if (_spaceshipReadout != null) _spaceshipReadout.gameObject.SetActive(false);
    }
    private void OnDestroy()
    {
        if (_spaceshipReadout != null) Destroy(_spaceshipReadout.gameObject);
    }
}
