using System;
using System.Collections.Generic;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.FieldTurrets.Contracts;
using TeamHJD.Game.Presentation;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using EntityId = TeamHJD.Game.Domain.EntityId;

/// <summary>로컬 전술 카메라·입력·제작 HUD를 연결합니다. 상태 변경은 기존 Host 터렛 명령으로 요청합니다.</summary>
[DefaultExecutionOrder(-250)]
public sealed partial class TacticalCommandController : MonoBehaviour
{
    public InitialStagePlayerHUD Source;
    public TacticalHudStyle Style;
    [Header("Scene camera limits")]
    public Transform CameraLeftTop, CameraRightBottom;
    public bool IsOpen { get; private set; }
    public bool IsTransitioning=>View!=null && View.ModeEffect.Animating;
    public bool IsMapPresented { get; private set; }
    public bool IsHudEntryComplete => _hudIntro == null || _hudIntro.Completed;
    public TacticalHudView View { get; private set; }
    public IReadOnlyList<TurretPresentationSnapshot> Turrets => _rows;
    public IReadOnlyList<Vector2> Enemies => _enemies;
    private RegionGridSnapshot _sampledRegions;
    public RegionGridSnapshot Regions
    {
        get => _territoryRenderer != null ? _territoryRenderer.Presentation.Snapshot ?? _sampledRegions : _sampledRegions;
        private set => _sampledRegions = value;
    }
    public Rect WorldBounds { get; private set; } = new(-40, -40, 80, 80);
    public Vector2 PlayerPosition => _player != null ? (Vector2)_player.transform.position : Vector2.zero;
    public Vector2 CameraPosition => _rig != null ? (Vector2)_rig.position : PlayerPosition;
    public Camera OutputCamera => _camera != null ? _camera.OutputCamera : Camera.main;
    public Rect CurrentCameraRect => OutputCamera != null ? TacticalMapMath.CameraRect(OutputCamera.transform.position, OutputCamera.orthographicSize, OutputCamera.aspect) : new Rect();
    public EntityId SelectedId => _selected;
    public int SelectionCount => _batch.Count;
    public TurretPresentationSnapshot Hovered =>
        _byId.TryGetValue(_hovered, out var hovered) && (IsOpen ? KnowsTurret(hovered) : CanPresentFieldPoint(Point(hovered))) ? hovered : null;
    public bool HasGoal => _hasGoal;
    public bool MultipleSelection { get; private set; }
    public Vector2 GoalPosition => _goal;
    internal MatchTeamPings TeamPings => _fieldStage?.TeamPings;
    // 세 화면이 같은 Match의 최근 관측만 사용합니다. 추정 좌표나 이전 매치의 값을 보관하지 않습니다.
    internal bool TryGetTeammate(out Vector2 position, out float healthFraction)
    {
        position = default;
        healthFraction = 0;
        if (_fieldStage == null || _fieldStage.FieldPartner is not FieldPartnerState peer || peer.MaxHealth <= 0)
            return false;
        position = new Vector2((float)peer.Position.X, (float)peer.Position.Y);
        healthFraction = Mathf.Clamp01(peer.Health / (float)peer.MaxHealth);
        return true;
    }

    internal bool ReduceMapMotion => _app?.DisplaySettings?.ReduceHudMotion == true;
    internal static readonly Color TeamPingColor = new(.43f, .88f, .92f);
    private PlayerInfo _player;
    private PlayerControlState _control;
    private PlayerAttack _attack;
    private AppRoot _app;
    private IDisposable _mapPause;
    private IDisposable _mapWorldFeedback;
    private CombatHudIntro _hudIntro;
    private CameraManager _camera;
    private Transform _rig;
    private IDisposable _cameraLease, _controlLease;
    private float _baseSize, _size, _nextSample, _lastShot = -100, _hoverSince;
    private EntityId _selected, _hovered;
    private readonly HashSet<EntityId> _batch = new();
    private Vector2 _goal;
    private bool _hasGoal, _boxSelecting;
    private bool _mapPointerInside;
    public void SetMapPointerInside(bool inside) { _mapPointerInside=inside; if(!inside && IsOpen)_hovered=default; }
    private bool _showGlyphs;
    private float _glyphAlpha;
    private readonly HashSet<EntityId> _visibleGlyphs = new();
    public bool HasTurretGlyph(EntityId id) => _visibleGlyphs.Contains(id);
    private Vector2 _overviewDragOffset;
    private Rect _defaultViewport;
    private float _viewAspect;
    private TacticalMapMath.CameraFrame Frame => TacticalMapMath.FrameCamera(WorldBounds, _size, FullAspect, _defaultViewport);
    private float FullAspect => Screen.width / (float)Mathf.Max(1, Screen.height) * _defaultViewport.width / Mathf.Max(.001f, _defaultViewport.height);
    private float FullMapSize => TacticalMapMath.ClampViewSize(float.MaxValue, WorldBounds, FullAspect, _baseSize * Style.MinimumZoom);
    internal float MapTerrainBlur => Mathf.InverseLerp(1.25f, 4, _size / Mathf.Max(.01f, _baseSize));
    private float TurretDetailBlend => 1 - Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.95f, 1.65f, _size / Mathf.Max(.01f, _baseSize)));
    public bool IsInMapViewport(Vector2 screen) => OutputCamera != null && OutputCamera.pixelRect.Contains(screen);
    private MatchId _match;
    private void Awake()
    {
        if (Source == null) Source = GetComponent<InitialStagePlayerHUD>();
        if (Source == null || Style == null || Style.ViewPrefab == null) { enabled = false; return; }
        _hudIntro = Source.GetComponent<CombatHudIntro>();
        View = Instantiate(Style.ViewPrefab, transform, false); View.name = "Tactical HUD (Local)"; View.Bind(this);
        if (Style.ControlGlyph != null) View.ControlMarker.sprite = Style.ControlGlyph;
        View.BindVitals(Style);
        var viewRect = (RectTransform)View.transform;
        viewRect.pivot = new Vector2(.5f, .5f);
        viewRect.anchorMin = Vector2.zero; viewRect.anchorMax = Vector2.one;
        viewRect.offsetMin = viewRect.offsetMax = Vector2.zero; viewRect.localScale = Vector3.one;
        ConfigureFieldTooltip();
        View.ShowCommand(false); View.Tooltip.gameObject.SetActive(false); View.Prompt.gameObject.SetActive(false); View.Goal.gameObject.SetActive(false);
        // 카메라 월드 marker는 Canvas 배율/해상도 변화에 영향을 받지 않습니다.
        _rig = new GameObject("Tactical camera target").transform;
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(_rig.gameObject, gameObject.scene);
        View.ToggleMap.onClick.AddListener(Toggle); View.Close.onClick.AddListener(Close);
        View.ToggleTurret.onClick.AddListener(ToggleSelected); View.Upgrade.onClick.AddListener(ToggleUpgrade);
        View.LevelUp.onClick.AddListener(() => ChangeLevel(true)); View.LevelDown.onClick.AddListener(() => ChangeLevel(false));
        View.AutoActivate.onClick.AddListener(AutoActivate); View.BatchActivate.onClick.AddListener(() => BatchActivation(true));
        View.BatchDeactivate.onClick.AddListener(() => BatchActivation(false));
        View.SelectMultiple.onClick.AddListener(() => { MultipleSelection = !MultipleSelection; RefreshDock(); EventSystem.current?.SetSelectedGameObject(null); });
        View.FocusPlayer.onClick.AddListener(() => Focus(PlayerPosition));
        View.FocusCU.onClick.AddListener(() => { if (TryControlPosition(out var p)) Focus(p); });
        for (int i = 0; i < View.Incidents.Length; i++) { int index = i; View.Incidents[i].onClick.AddListener(() => FocusIncident(index)); }
        Source.TurretCommandCompleted += OnCommandResult;
        InitializeMapSettings();
        _territoryRenderer = FieldTerritoryRenderer.Attach(this);
    }
    private void Update()
    {
        if (View == null) return;
        if (_app == null) _app = FindFirstObjectByType<AppRoot>();
        var player = Source.LocalPlayer;
        if (_player != player || _match != Source.BoundMatchId)
        {
            StopTerritoryFeedback();
            ResetFieldTurretWarnings();
            ClearPowerPopups();
            _fieldTurretArt.Clear();
            CloseImmediate(); if (_attack != null) _attack.AttackPerformed -= OnAttack;
            if (_fieldRepairHud != null) _fieldRepairHud.UsesUnifiedFieldCard = false;
            _fieldRepairHud = player != null ? player.GetComponent<PlayerInstallationHealthHud>() : null;
            _player = player; _match = Source.BoundMatchId; _control = player != null ? player.GetComponent<PlayerControlState>() : null;
            _attack = player != null ? player.GetComponent<PlayerAttack>() : null; if (_attack != null) _attack.AttackPerformed += OnAttack;
            _selected = default; _hasGoal = false; _damage.Clear(); _fieldCaptureRegion=-1; _fieldExitAt=-100; _playerVitality=new(); _cuVitality=new(); _nextSample = 0;
        }
        RefreshTerritoryFeedback();
        bool field = Source.HasFieldActor && _player != null && _player.curHp > 0;
        bool available = IsHudEntryComplete && field && _control != null && _control.CanIssueTurretCommands &&
            !(_app != null && _app.IsInitialized && _app.LocalInput.IsBlocked);
        var display = _app != null && _app.IsInitialized ? _app.DisplaySettings : null;
        float hudScale = display?.HudScale ?? UiDisplaySettings.DefaultScale;
        View.ToggleMap.gameObject.SetActive(false);
        if (IsOpen && (!available || _camera == null || (!IsTransitioning && _camera.ActiveTarget != _rig))) CloseImmediate();
        if (available && GameInput.WasPressedThisFrame(GameKey.M)) Toggle();
        if (available && !IsOpen && CanRenderFacilityWarnings && TeamPings is { CanPlace: true } &&
            GameInput.TeamPingModifierPressed && GameInput.PrimaryPointerWasPressedThisFrame &&
            IsInMapViewport(GameInput.PointerPosition) && !GameInput.IsPointerOverUi() &&
            GameInput.TryConsumePrimaryPointerPress())
        {
            // 월드 상호작용보다 먼저 받아 같은 클릭이 사격이나 설치로 이어지지 않게 합니다.
            BeginPing(ScreenToWorld(GameInput.PointerPosition), GameInput.PointerPosition);
        }
        UpdatePingInput(available, hudScale);
        if (IsOpen && UIEscapeInput.TryConsume()) Close();
        if (Time.unscaledTime >= _nextSample)
        {
            _nextSample = Time.unscaledTime + .15f; CaptureData(); RefreshDock();
        }
        View.RefreshVitals(PlayerVitality, ControlVitality, _sampledPower, _sampledMaxPower, hudScale);
        if (IsOpen && !IsTransitioning)
        {
            var hovered=_mapPointerInside && IsInMapViewport(GameInput.PointerPosition)?Pick(GameInput.PointerPosition,34):null;
            _hovered=hovered!=null?hovered.EntityId:default;
            Vector2 pan = GameInput.Move * (_size * Style.PanSpeed * Time.unscaledDeltaTime);
            if (pan.sqrMagnitude > 0)
            {
                if (!_axisPanning) BeginCameraPan();
                Pan(pan);
            }
            _axisPanning = pan.sqrMagnitude > 0;
            ApplyZoomBounds();
            if (GameInput.WasPressedThisFrame(GameKey.Return) && EventSystem.current?.currentSelectedGameObject == null) ToggleSelected();
            if (GameInput.WasPressedThisFrame(GameKey.U)) ToggleUpgrade();
            if (GameInput.WasPressedThisFrame(GameKey.Home)) Focus(PlayerPosition);
            HideFieldHover(); View.Prompt.gameObject.SetActive(false);
        }
        else if (available && !IsOpen && !IsTransitioning) RefreshHover();
        else { HideFieldHover(); View.Prompt.gameObject.SetActive(false); }
        RenderPowerPopups(display?.ReduceHudMotion == true);
        RefreshGoal(field);
        RefreshFieldStatus(field);
    }
    public void Toggle() { if (IsOpen && (!IsTransitioning || View.ModeEffect.Opened)) Close(); else Open(); }
    public bool Open()
    {
        // 숨겨진 버튼의 오래된 이벤트·M 입력·외부 호출이 진입 연출을 건너뛰지 못하게 같은 경계를 사용합니다.
        if (!IsHudEntryComplete) return false;
        if (IsOpen && IsTransitioning && !View.ModeEffect.Opened)
        { View.ModeEffect.SetOpen(true,CommitMapView,FinishMapOpen);return true; }
        if (IsOpen || Source == null || !Source.HasFieldActor || _control == null || !_control.CanIssueTurretCommands ||
            _player.curHp <= 0 || (_app != null && _app.IsInitialized && _app.LocalInput.IsBlocked)) return false;
        var skills = _player.GetComponent<PlayerSkillController>(); if (skills != null && skills.IsPlacingSkill) return false;
        var status=Source.GetComponent<PlayerStatusPanel>(); if(status!=null && status.IsOpen)return false;
        _camera = CameraManager.Current; if (_camera == null || _camera.HasOverride) return false;
        skills?.CloseSelection();
        if (!CaptureData()) UpdateBounds();
        _baseSize = _camera.OutputCamera.orthographicSize;
        _defaultViewport = _camera.OutputCamera.rect;
        // 점유지가 커져도 처음에는 플레이어 주변을 같은 크기로 확인합니다.
        _size = Mathf.Clamp(_baseSize * Style.EntryZoom, _baseSize * Style.MinimumZoom, _baseSize * Style.MaximumZoom);
        _size = TacticalMapMath.ClampViewSize(_size, WorldBounds, FullAspect, _baseSize * Style.MinimumZoom);
        var frame = Frame; _viewAspect = frame.Aspect;
        _rig.position = TacticalMapMath.ClampViewCenter(PlayerPosition, WorldBounds, frame.Size, frame.Aspect); _rig.rotation = Quaternion.identity;
        ResetCameraMotion();
        _controlLease = _control.EnterTacticalView(() => _app?.CanPlanDuringTacticalPause() == true);
        _mapWorldFeedback = HudPresentationVisibility.SuppressWorldFeedback();
        _player.GetComponent<PlayerMovement>()?.StopImmediately(); _player.GetComponent<PlayerInputHandler>()?.CancelAttackGesture();
        IsOpen=true;MultipleSelection=false;
        HideFieldHover();View.Prompt.gameObject.SetActive(false);
        View.ModeEffect.SetOpen(true,CommitMapView,FinishMapOpen);
        Cursor.visible=true;EventSystem.current?.SetSelectedGameObject(null);return true;
    }
    private void CommitMapView()
    {
        if(!IsOpen || _camera==null)return;
        if(_cameraLease==null && _camera.HasOverride){CloseImmediate();return;}
        if(_cameraLease==null){var frame=Frame;_cameraLease=_camera.PushView(_rig,0,frame.Size,frame.Viewport);}
        View.ModeEffect.SetRevealViewport(Frame.Viewport);
        View.ShowCommand(true);View.CommandGroup.alpha=0;
        ApplySceneryVisibility();RefreshMapSettings();RefreshDock();
    }
    private void FinishMapOpen()
    {
        if (!IsOpen) return;
        IsMapPresented = true;
        _mapPause ??= _app?.TryPauseMatchFromTacticalMap();
        View.ShowCommand(true);
        RefreshDock();
    }
    public void Close()
    {
        if(!IsOpen)return;
        if(IsTransitioning && !View.ModeEffect.Opened)return;
        View.ModeEffect.SetOpen(false,ReleaseMapCamera,FinishMapClose);
    }
    private void ReleaseMapCamera()
    {
        _mapPause?.Dispose();
        _mapPause = null;
        _cameraLease?.Dispose();_cameraLease=null;RestoreScenery();
        if(View!=null){View.ShowCommand(false);View.SelectionBox.gameObject.SetActive(false);}
    }
    private void FinishMapClose()
    {
        _mapWorldFeedback?.Dispose(); _mapWorldFeedback = null;
        IsOpen=false;IsMapPresented=false;_controlLease?.Dispose();_controlLease=null;
        _batch.Clear();_boxSelecting=false;MultipleSelection=false;_mapPointerInside=false;_hovered=default;_axisPanning=false;
        EventSystem.current?.SetSelectedGameObject(null);
    }
    private void CloseImmediate()
    {
        ReleaseMapCamera();FinishMapClose();if(View!=null)View.ModeEffect.Reset(false);
    }
    private void Pan(Vector2 delta)
    {
        if (_rig == null) return;
        if (_zoomPivot.HasValue) BeginCameraPan();
        _cameraGoal = ClampCameraGoal(_cameraGoal + delta);
    }
    private void Focus(Vector2 position)
    {
        if (!IsOpen) return;
        if (UsesSharedFieldSight && _size >= FullMapSize - .01f)
            FocusZoom(_baseSize * Style.EntryZoom);
        MoveCameraTo(position);
        EventSystem.current?.SetSelectedGameObject(null);
    }
    private void FocusZoom(float size)
    {
        _zoomGoal = TacticalMapMath.ClampViewSize(size, WorldBounds, FullAspect, _baseSize * Style.MinimumZoom);
        _zoomRemaining = Style.CameraZoomSeconds;
    }
    public void PointerClick(Vector2 screen, bool overview, bool secondary)
    {
        if (!IsOpen || IsTransitioning) return;
        if (!overview && !IsInMapViewport(screen)) return;
        Vector2 position = overview ? OverviewToWorld(screen) : ScreenToWorld(screen);
        if (secondary) { SetGoal(position); return; }
        if (overview) { Focus(position); return; }
        var target = Pick(screen, 34);
        if (target == null) { _selected = default; _batch.Clear(); RefreshDock(); return; }
        Select(target.EntityId);
    }

    private MatchTeamPings _pingSession;
    private TacticalPingWheel _pingWheel;
    private Vector2 _pingScreen, _pingWorld;
    private float _pingStartTime;
    private bool _pingOnMap;
    private const float PingHoldSeconds = .22f;

    internal void BeginMapPing(Vector2 screen, bool overview)
    {
        if (!IsOpen || !CanRenderFacilityWarnings || (!overview && !IsInMapViewport(screen))) return;
        BeginPing(overview ? OverviewToWorld(screen) : ScreenToWorld(screen), screen);
    }

    internal void BeginMinimapPing(Vector2 offset)
    {
        if (!IsOpen && CanRenderFacilityWarnings)
            BeginPing(PlayerPosition + offset, GameInput.PointerPosition);
    }

    private void BeginPing(Vector2 position, Vector2 screen)
    {
        if (_pingSession != null || TeamPings is not { CanPlace: true } session) return;
        _pingSession = session;
        _pingOnMap = IsOpen;
        _pingScreen = screen;
        _pingWorld = position;
        _pingStartTime = Time.unscaledTime;
    }

    // UI의 클릭 콜백은 버튼 밖에서 놓으면 오지 않습니다. 세 입력 경로의 확정은 여기서 한 번만 처리합니다.
    private void UpdatePingInput(bool available, float hudScale)
    {
        if (_pingSession == null) return;
        if (!available || !CanRenderFacilityWarnings || IsOpen != _pingOnMap ||
            TeamPings != _pingSession || !_pingSession.CanPlace || UIEscapeInput.TryConsume())
        {
            CancelPing();
            return;
        }

        float elapsed = Time.unscaledTime - _pingStartTime;
        var kind = TeamPingKind.Location;
        if (elapsed >= PingHoldSeconds)
        {
            if (_pingWheel == null) _pingWheel = TacticalPingWheel.Create(View, Style);
            _pingWheel.Show(_pingScreen, GameInput.PointerPosition, hudScale,
                ReduceMapMotion ? 1 : Mathf.Clamp01((elapsed - PingHoldSeconds) / .09f));
            kind = _pingWheel.Selected;
        }
        if (GameInput.PrimaryPointerIsPressed) return;
        _pingSession.TrySend(_pingWorld, kind);
        CancelPing();
    }

    private void CancelPing()
    {
        _pingSession = null;
        if (_pingWheel != null) _pingWheel.gameObject.SetActive(false);
    }

    private void OnApplicationFocus(bool focused)
    {
        if (!focused) CancelPing();
    }

    public void PointerDrag(Vector2 start, Vector2 screen, Vector2 delta, bool overview, bool left)
    {
        if (!IsOpen || IsTransitioning) return;
        if (overview) { _cameraGoal = ClampCameraGoal(OverviewToWorld(screen) + _overviewDragOffset); return; }
        if (!left)
        {
            var camera=OutputCamera;
            if(camera!=null)Pan(TacticalPresentationRules.DragPan(delta,camera.orthographicSize,camera.pixelHeight));
            return;
        }
        if (left && Source.IsAtControlUnit && (MultipleSelection || GameInput.IsPressed(GameKey.LeftShift) || GameInput.IsPressed(GameKey.RightShift)))
        {
            _boxSelecting = true; var a = CanvasPoint(start); var b = CanvasPoint(ClampMapPoint(screen));
            View.SelectionBox.gameObject.SetActive(true); View.SelectionBox.anchoredPosition = (a + b) * .5f;
            View.SelectionBox.sizeDelta = new Vector2(Mathf.Abs(a.x - b.x), Mathf.Abs(a.y - b.y));
        }
    }
    public void BeginPointerDrag(Vector2 start, bool overview)
    {
        if (!IsOpen || IsTransitioning) return;
        if (!overview) { BeginCameraPan(); return; }
        Vector2 point = OverviewToWorld(start);
        _overviewDragOffset = CurrentCameraRect.Contains(point) ? CameraPosition - point : Vector2.zero;
        BeginCameraPan();
    }
    public void EndPointerDrag(Vector2 start, Vector2 end, bool overview)
    {
        if (!_boxSelecting || overview || !IsOpen) return;
        _boxSelecting = false; View.SelectionBox.gameObject.SetActive(false); _batch.Clear();
        end = ClampMapPoint(end);
        Rect box = Rect.MinMaxRect(Mathf.Min(start.x, end.x), Mathf.Min(start.y, end.y), Mathf.Max(start.x, end.x), Mathf.Max(start.y, end.y));
        foreach (var row in _rows) if (box.Contains(OutputCamera.WorldToScreenPoint(Point(row))) && CanOperate(row)) _batch.Add(row.EntityId);
        if (_batch.Count > 0) foreach (var id in _batch) { _selected = id; break; }
        RefreshDock();
    }
    private Vector2 ClampMapPoint(Vector2 p)
    { Rect r = OutputCamera.pixelRect; return new Vector2(Mathf.Clamp(p.x,r.xMin,r.xMax),Mathf.Clamp(p.y,r.yMin,r.yMax)); }
    public bool Select(EntityId id)
    {
        if (!IsOpen || !_byId.TryGetValue(id, out var row) || !KnowsTurret(row)) return false;
        if (Source.IsAtControlUnit && (MultipleSelection || GameInput.IsPressed(GameKey.LeftShift) || GameInput.IsPressed(GameKey.RightShift)))
        {
            if (_batch.Add(id)) _selected = id;
            else
            {
                _batch.Remove(id); _selected = default;
                foreach (var remaining in _batch) { _selected = remaining; break; }
            }
        }
        else { _selected = id; _batch.Clear(); _batch.Add(id); }
        View.UpgradeDrawer.gameObject.SetActive(false); EventSystem.current?.SetSelectedGameObject(null); RefreshDock(); return true;
    }
    private Vector2 OverviewToWorld(Vector2 screen)
    {
        RectTransformUtility.ScreenPointToLocalPointInRectangle(View.Overview, screen, null, out var p);
        return TacticalMapMath.Unproject(p, WorldBounds, View.Overview.rect);
    }
    public Vector2 ScreenToWorld(Vector2 screen)
    {
        var camera = OutputCamera; if (camera == null) return Vector2.zero;
        Ray ray = camera.ScreenPointToRay(screen);
        return new Plane(Vector3.forward, Vector3.zero).Raycast(ray, out float distance) ? (Vector2)ray.GetPoint(distance) : Vector2.zero;
    }
    public Vector2 CanvasPoint(Vector2 screen)
    { RectTransformUtility.ScreenPointToLocalPointInRectangle((RectTransform)View.transform, screen, null, out var point); return point; }
    public Vector2 WorldCanvasPoint(Vector2 screen)
    { RectTransformUtility.ScreenPointToLocalPointInRectangle(View.WorldClip, screen, null, out var point); return point; }
    private void OnAttack() { _lastShot = Time.unscaledTime; if (View != null) HideFieldHover(); }
    private void OnCommandResult(TurretCommandResult result)
    {
        if (IsOpen && result.Kind == TurretCommandKind.SetActivation && result.Status == TurretCommandStatus.Applied &&
            result.FeatureCode == nameof(FieldTurretActivationResult.Deactivated) &&
            Source.Commands?.Presentation.Snapshot is { } returned &&
            returned.MatchId == result.MatchId && returned.TryGet(result.TargetId, out var stopped) && !stopped.IsActivated)
            ShowPowerPopup(stopped, returning: true);
        if (result.Kind == TurretCommandKind.SetActivation && result.Status == TurretCommandStatus.Applied &&
            result.FeatureCode == nameof(FieldTurretActivationResult.Activated))
        {
            var frame = Source.Commands?.Presentation.Snapshot;
            if (frame != null && frame.MatchId == result.MatchId && frame.TryGet(result.TargetId, out var row) && row.IsActivated)
            {
                ShowPowerPopup(row);
                // 필드의 가동 위치에는 전력 팝업이 이미 결과를 알려 줍니다.
                if (!IsOpen && row.Power > 0 && OutputCamera is Camera output && IsInMapViewport(output.WorldToScreenPoint(Point(row))))
                {
                    _nextSample = 0;
                    return;
                }
            }
        }
        StageTurretAlertFeedback.Show(StageTurretUIText.Command(result)); _nextSample = 0;
    }
    private void OnDisable()
    {
        CancelPing();
        if (_fieldRepairHud != null) _fieldRepairHud.UsesUnifiedFieldCard = false;
        StopTerritoryFeedback();
        ResetFieldTurretWarnings();
        ClearPowerPopups();
        CloseImmediate(); if (View != null) View.gameObject.SetActive(false);
    }
    private void OnEnable() { if (View != null) View.gameObject.SetActive(true); }
    private void OnDestroy()
    {
        ReleaseSharedFieldSight();
        StopTerritoryFeedback();
        RestoreScenery();
        CloseImmediate(); if (_attack != null) _attack.AttackPerformed -= OnAttack;
        if (Source != null) Source.TurretCommandCompleted -= OnCommandResult;
        if (_regionTexture != null) Destroy(_regionTexture);
        if (_rig != null) Destroy(_rig.gameObject);
    }
}
