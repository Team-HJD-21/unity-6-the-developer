// 운영 화면의 수명/입력/게임 흐름을 연결합니다. 외형과 계층은 제작된 프리팹이 소유합니다.
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEngine;
using UnityEngine.EventSystems;

namespace TeamHJD.Game.Presentation
{
    public sealed class AppScreenPresenter : IDisposable
    {
        /// <summary>기존 씬 경로 호출부가 사용하는 공용 기본 경로입니다.</summary>
        public const string StageScene = GameFlowRoutes.DefaultStage1Scene;
        public const string HubScene = GameFlowRoutes.DefaultHubScene;
        private readonly ScreenManager _screens;
        private readonly SceneFlowController _scenes;
        private readonly Func<Task> _restartMission;
        private readonly Func<Task> _returnToHub;
        private readonly Func<Task> _returnToMainMenu;
        private readonly Func<Task> _retryPlatform;
        private readonly Func<(bool Available, PlatformLobby Lobby)> _readParty;
        private readonly Func<PlatformLobby, Task> _changeParty;
        private readonly Func<string> _travelRestriction;
        private readonly Func<bool> _isGameFlowTransitioning;
        private readonly Func<bool> _canReturnToHub;
        private readonly Func<string> _recoveryError;
        private readonly Func<Task> _retryRecovery;
        private readonly Func<Task> _useSafety;
        private readonly Func<MatchRecovery> _missionRecovery;
        private readonly Func<IDisposable> _pauseSoloMatch;
        private readonly Func<bool> _isSharedMatchRunning;
        private readonly Dictionary<long, IScreenPresenter> _views = new();
        private readonly AppScreenCanvasView _canvas;
        private readonly AppScreenStyle _style;
        private readonly SceneFadePresenter _sceneFade;
        private readonly UiDisplaySettings _display;
        private readonly GameAudioSettings _audio;
        private SosPresenter _sos;
        private readonly AlertService _alerts;
        private readonly IDisposable _alertBinding;
        private readonly bool _ownsAlerts;
        private long _loadingId;
        private long _recoveryScreenId;
        private TeamHJD.Game.Domain.MatchId _recoveryMatch;
        private bool _disposed, _actionPending;
        private string _actionFailure;

        public bool IsSceneCoverVisible => !_disposed && (_sceneFade.IsVisible || _loadingId != 0);

        public AppScreenPresenter(Transform parent, ScreenManager screens, SceneFlowController scenes,
            Func<Task> restartMission, Func<Task> returnToHub, Func<Task> returnToMainMenu, Func<string> travelRestriction,
            Func<bool> isGameFlowTransitioning = null,
            UiDisplaySettings display = null, Func<bool> canReturnToHub = null, AlertService alerts = null, GameAudioSettings audio = null,
            Func<string> recoveryError = null, Func<Task> retryRecovery = null,
            Func<MatchRecovery> missionRecovery = null, Func<Task> useSafety = null,
            Func<IDisposable> pauseSoloMatch = null, Func<bool> isSharedMatchRunning = null,
            Func<Task> retryPlatform = null,
            Func<(bool Available, PlatformLobby Lobby)> readParty = null, Func<PlatformLobby, Task> changeParty = null)
        {
            _screens = screens ?? throw new ArgumentNullException(nameof(screens));
            _scenes = scenes ?? throw new ArgumentNullException(nameof(scenes));
            _restartMission = restartMission ?? throw new ArgumentNullException(nameof(restartMission));
            _returnToHub = returnToHub ?? throw new ArgumentNullException(nameof(returnToHub));
            _returnToMainMenu = returnToMainMenu ?? throw new ArgumentNullException(nameof(returnToMainMenu));
            _retryPlatform = retryPlatform;
            _readParty = readParty;
            _changeParty = changeParty;
            _travelRestriction = travelRestriction ?? throw new ArgumentNullException(nameof(travelRestriction));
            _isGameFlowTransitioning = isGameFlowTransitioning ?? (() => false);
            _canReturnToHub = canReturnToHub ?? (() => true);
            _recoveryError = recoveryError;
            _retryRecovery = retryRecovery;
            _useSafety = useSafety;
            _missionRecovery = missionRecovery;
            _pauseSoloMatch = pauseSoloMatch;
            _isSharedMatchRunning = isSharedMatchRunning;
            _display = display ?? new UiDisplaySettings();
            _audio = audio ?? new GameAudioSettings();
            _style = Resources.Load<AppScreenStyle>("Core/AppScreenStyle");
            if (_style == null || !_style.HasAuthoredViews)
                throw new InvalidOperationException("Configure the authored common UI prefabs in Core/AppScreenStyle.");
            _canvas = UnityEngine.Object.Instantiate(_style.CanvasPrefab, parent, false);
            _canvas.name = "App Screens";
            _screens.SetPresenterFactory(Create);
            _sceneFade = new SceneFadePresenter(_canvas.TravelFade, _style.LoadingPrefab, ReadSceneProgress);
            _alerts = alerts ?? new AlertService();
            _ownsAlerts = alerts == null;
            _alertBinding = GameAlerts.Bind(_alerts);
        }

        public Task FadeSceneAsync(Func<Task> move, CancellationToken cancellation, bool showLoading = false) =>
            FadeSceneAsync(move, cancellation, SceneFadePresenter.PhaseSeconds, showLoading);

        public Task FadeSceneAsync(Func<Task> move, CancellationToken cancellation, double phaseSeconds, bool showLoading = false)
        {
            _alerts.Tick(Time.unscaledTimeAsDouble, _canvas.Alerts.DisplaySeconds, suppressed: true);
            _canvas.Alerts.Hide();
            return _sceneFade.RunAsync(move, cancellation, phaseSeconds, showLoading);
        }

        private float ReadSceneProgress() => _scenes.IsTransitioning ? _scenes.Progress : float.NaN;

        private IScreenPresenter Create(ScreenState state)
        {
            EnsureEventSystem();
            IScreenPresenter view;
            if (state.Kind == ScreenKind.Loading)
                view = new LoadingScreenPresenter(_canvas.Screens, ReadSceneProgress,
                    () => _views.Remove(state.Id), authored: _style.LoadingPrefab);
            else if (state.Kind == ScreenKind.Settings)
                view = new SettingsScreenPresenter(_canvas.Screens, _style.SettingsPrefab, _display,
                    () => _screens.Close(state.Id), () => _views.Remove(state.Id), _audio);
            else if (state.Kind == ScreenKind.Sos)
                view = _sos.CreatePanel(() => _views.Remove(state.Id));
            else view = new View(this, state);
            _views.Add(state.Id, view); return view;
        }

        public void BindSos(SosSession session, Func<Task> enterHub) =>
            _sos = new SosPresenter(_canvas.Screens, _style, _display, _screens, session, enterHub);
        public void OpenSos() => _sos?.Open();
        public void ClearSos() => _sos?.Clear();
        public void RenderSos(bool visible, bool hub, StartupControlsView title = null) => _sos?.Render(visible, hub, title);

        public void Render()
        {
            if (_disposed) return;
            if (_recoveryMatch != _screens.BoundMatchId)
            { _recoveryScreenId = 0; _recoveryMatch = _screens.BoundMatchId; }
            var recovery = _missionRecovery?.Invoke();
            bool needsRecovery = recovery?.IsRecoveryPending == true && !recovery.Ledger.IsEnded && _screens.LastCompletion == null;
            if (needsRecovery && _recoveryScreenId == 0)
                _recoveryScreenId = _screens.ShowRecovery()?.Id ?? 0;
            else if (!needsRecovery && _recoveryScreenId != 0)
            { _screens.Close(_recoveryScreenId); _recoveryScreenId = 0; }
            // 빌드에서도 기술 실패를 재시도할 수 있게 기존 메뉴를 엽니다. 별도 전투 결과/새 게임으로 바꾸지 않습니다.
            if (HasRecoveryFailure && !needsRecovery && !_actionPending && !_scenes.IsTransitioning && !_isGameFlowTransitioning() && _screens.Top == null)
                _screens.ShowMenu();
            if (!_sceneFade.IsVisible && (_scenes.IsTransitioning || _isGameFlowTransitioning() || _actionPending))
            {
                if (_loadingId == 0) _loadingId = _screens.ShowLoading().Id;
            }
            else if (_loadingId != 0)
            {
                long loading = _loadingId; _loadingId = 0; _screens.Close(loading);
            }
            if (!_sceneFade.IsVisible && UIEscapeInput.WasPressedThisFrame)
            {
                if (_screens.Top?.Kind == ScreenKind.Sos) _sos.Back();
                else if (_screens.Top == null) _screens.ShowMenu();
                else if (_screens.Top.Kind != ScreenKind.Menu || !HasRecoveryFailure) _screens.Back();
            }
            foreach (var view in _views.Values)
            {
                if (view is LoadingScreenPresenter loading) loading.Refresh();
                else if (view is View panel) panel.Refresh();
            }
            // 개인 메뉴/설정의 결과는 읽게 두고, Scene 전환/결과 화면에는 묵은 알림을 남기지 않습니다.
            bool covered = _sceneFade.IsVisible || _scenes.IsTransitioning || _isGameFlowTransitioning() || _actionPending ||
                _screens.Top?.Kind is ScreenKind.Loading or ScreenKind.MatchResult or ScreenKind.PlatformFailure || HasRecoveryFailure;
            _alerts.Tick(Time.unscaledTimeAsDouble, _canvas.Alerts.DisplaySeconds, covered);
            _canvas.Alerts.Render(_alerts);
            _sceneFade.Render();
        }
        internal static void EnsureEventSystem()
        {
            if (EventSystem.current != null) return;
            // Scene에 UI가 없는 격리 경로만 준비합니다. 제품 Scene에는 제작된 입력 모듈을 사용합니다.
            new GameObject("Core UI EventSystem", typeof(EventSystem), typeof(UnityEngine.InputSystem.UI.InputSystemUIInputModule));
        }
        private async void Travel(Func<Task> move)
        {
            if (_disposed || _actionPending) return;
            _actionFailure = null; _actionPending = true;
            try
            {
                if (_loadingId == 0) _loadingId = _screens.ShowLoading().Id;
                await move();
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { _actionFailure = "이동하지 못했습니다. 다시 시도해 주세요."; Debug.LogException(error); }
            finally
            {
                _actionPending = false;
                if (!_disposed && !_scenes.IsTransitioning && _loadingId != 0)
                { long loading = _loadingId; _loadingId = 0; _screens.Close(loading); }
            }
        }

        private bool HasRecoveryFailure => !string.IsNullOrEmpty(_recoveryError?.Invoke());
        private bool CanReturnToHubFromRecovery => HasRecoveryFailure && _canReturnToHub();

        private async void RetryRecovery(long menuId)
        {
            var action = _missionRecovery?.Invoke()?.IsAwaitingSafetyChoice == true ? _useSafety : _retryRecovery;
            if (_disposed || _actionPending || action == null) return;
            _actionFailure = null;
            _actionPending = true;
            try
            {
                await action();
                if (!_disposed && !HasRecoveryFailure) { _screens.Close(menuId); if (_recoveryScreenId == menuId) _recoveryScreenId = 0; }
            }
            catch (Exception)
            {
                // 원본 예외는 App/Scene이 보존합니다. 메뉴에는 짧은 안내만 표시합니다.
                if (!_disposed) _actionFailure = "복귀하지 못했습니다. 다시 시도해 주세요.";
            }
            finally { _actionPending = false; }
        }
        public void Dispose()
        {
            if (_disposed) return; _disposed = true;
            _alertBinding.Dispose();
            _alerts.Clear();
            if (_ownsAlerts) _alerts.Dispose();
            _sos?.Dispose();
            _sceneFade.Dispose(); UnityEngine.Object.Destroy(_canvas.gameObject);
        }

        private sealed class View : IScreenPresenter
        {
            private readonly AppScreenPresenter _owner;
            private readonly ScreenState _state;
            private readonly AppPanelView _view;
            private readonly AppPanelView _underlay;
            private GameObject _previousSelection;
            private GameObject _lastSelection;
            private readonly string _menuTitle, _menuPrimary;
            private readonly TMPro.TMP_Text _primaryLabel, _secondaryLabel;
            private readonly string _menuSecondary;
            private PlatformLobby _displayedParty;
            private bool _partyVisible, _partyBusy;
            private int _cancelledReleaseFrame = -1;
            private string _partyError;
            private readonly IDisposable _matchPause;
            private bool _disposed;
            private bool IsConfirmation => _state.Kind is ScreenKind.DepartureConfirmation
                or ScreenKind.MainMenuConfirmation or ScreenKind.PlatformFailure;

            public View(AppScreenPresenter owner, ScreenState state)
            {
                _owner = owner; _state = state;
                _previousSelection = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
                bool menu = state.Kind == ScreenKind.Menu;
                bool recovery = state.Kind == ScreenKind.MissionRecovery;
                _view = UnityEngine.Object.Instantiate(menu ? owner._style.MenuPrefab : recovery ? owner._style.RecoveryPrefab : owner._style.ResultPrefab, owner._canvas.Screens, false);
                _view.name = "Screen:" + state.Kind;
                if (state.Kind == ScreenKind.MainMenuConfirmation && owner._screens.Top is ScreenState previous &&
                    owner._views.TryGetValue(previous.Id, out var previousView) && previousView is View menuView)
                    _underlay = menuView._view;
                var illustration = state.Completion?.Result.EndReason == TeamHJD.Game.Domain.MatchEndReason.ControlUnitDestroyed
                    ? owner._style.ControlUnitIllustration : null;
                _view.ApplyMissionLayout(state.Kind, illustration);
                _primaryLabel = _view.Primary.GetComponentInChildren<TMPro.TMP_Text>(true);
                if (IsConfirmation)
                {
                    ConfigureConfirmation();
                    return;
                }
                if (menu)
                {
                    _menuTitle = _view.Title.text;
                    _menuPrimary = _primaryLabel.text;
                    _secondaryLabel = _view.Secondary.GetComponentInChildren<TMPro.TMP_Text>(true);
                    _menuSecondary = _secondaryLabel.text;
                    _view.Primary.onClick.AddListener(Resume);
                    _view.Settings.onClick.AddListener(Settings);
                    GuardPartyPress();
                    _view.Secondary.onClick.AddListener(MenuSecondary);
                }
                else if (recovery)
                {
                    _view.Primary.onClick.AddListener(UseSafety);
                    _view.Secondary.onClick.AddListener(Restart);
                }
                else
                {
                    _view.Primary.onClick.AddListener(Restart);
                    _view.Secondary.onClick.AddListener(ReturnToHub);
                }
                if (_view.MainMenu != null) _view.MainMenu.onClick.AddListener(ReturnToMain);
                // 설정 탭을 열어도 메뉴를 닫을 때까지 정지 수명을 유지합니다.
                if (menu) _matchPause = owner._pauseSoloMatch?.Invoke();
                Refresh();
            }

            private void ConfigureConfirmation()
            {
                bool login = _state.Kind == ScreenKind.PlatformFailure;
                if (login)
                {
                    _view.Title.text = "Steam 연결 실패";
                    _view.Body.text = "Steam을 실행하고 로그인과 게임 이용 권한을 확인하세요.";
                    _primaryLabel.text = "다시 시도";
                    _view.Primary.interactable = _owner._retryPlatform != null;
                }
                else if (_state.Kind == ScreenKind.DepartureConfirmation)
                {
                    _view.Title.text = "임무 출격";
                    _view.Body.text = "출격할까요? 준비를 마친 뒤 진행하세요.";
                    _primaryLabel.text = "출격";
                }
                else
                {
                    _view.Title.text = _owner._screens.BoundMatchId.IsEmpty
                        ? "메인 화면으로 이동할까요?" : "현재 임무에서 나갈까요?";
                    _primaryLabel.text = "메인 화면으로";
                }
                _view.Secondary.GetComponentInChildren<TMPro.TMP_Text>(true).text = login ? "메인 화면" : "취소";
                _view.SetSecondaryVisible(true);
                if (_view.Status != null) _view.Status.gameObject.SetActive(false);
                if (_view.MainMenu != null) _view.MainMenu.gameObject.SetActive(false);
                if (_view.Settings != null) _view.Settings.gameObject.SetActive(false);
                SetNeighbor(_view.Primary, _view.Secondary);
                SetNeighbor(_view.Secondary, _view.Primary);
                _view.Primary.onClick.AddListener(AcceptConfirmation);
                _view.Secondary.onClick.AddListener(CancelConfirmation);
                Refresh();

                static void SetNeighbor(UnityEngine.UI.Button button, UnityEngine.UI.Button neighbor)
                {
                    button.navigation = new UnityEngine.UI.Navigation
                    {
                        mode = UnityEngine.UI.Navigation.Mode.Explicit,
                        selectOnLeft = neighbor, selectOnRight = neighbor,
                        selectOnUp = neighbor, selectOnDown = neighbor
                    };
                }
            }
            private void AcceptConfirmation()
            {
                if (_disposed || _owner._screens.Top?.Id != _state.Id) return;
                if (_state.Kind == ScreenKind.DepartureConfirmation)
                {
                    _owner._screens.AcceptDeparture(_state.Id);
                    return;
                }
                if (_state.Kind == ScreenKind.PlatformFailure)
                {
                    if (_owner._retryPlatform != null) _owner.Travel(RetryPlatformAsync);
                    return;
                }
                if (!CanTravelToMain()) return;
                if (_owner._screens.Close(_state.Id)) _owner.Travel(_owner._returnToMainMenu);
            }

            private async Task RetryPlatformAsync()
            {
                await _owner._retryPlatform();
                if (!_disposed) _view.Body.text = "다시 연결하지 못했습니다.\nSteam 로그인과 게임 이용 권한을 확인하세요.";
            }

            private void CancelConfirmation()
            {
                if (_disposed || _owner._screens.Top?.Id != _state.Id) return;
                // 연결 전 로그인 실패의 복귀 조건은 AppRoot에서 별도로 확인한다.
                if (_state.Kind == ScreenKind.PlatformFailure) _owner.Travel(_owner._returnToMainMenu);
                else _owner._screens.Close(_state.Id);
            }
            private void Resume()
            {
                if (_owner.HasRecoveryFailure) _owner.RetryRecovery(_state.Id);
                else _owner._screens.Close(_state.Id);
            }
            private void Settings() => _owner._screens.ShowSettings();
            private void Restart() => _owner.Travel(_owner._restartMission);
            // 버튼을 누르는 동안에도 Steam 콜백으로 '초대 취소'가 '로비 나가기'로 바뀔 수 있습니다.
            private void GuardPartyPress()
            {
                var trigger = _view.Secondary.GetComponent<EventTrigger>() ??
                    _view.Secondary.gameObject.AddComponent<EventTrigger>();
                PlatformLobby pressedParty = null;
                bool pressedInPartyMenu = false;
                var down = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
                down.callback.AddListener(data =>
                {
                    if (data is not PointerEventData { button: PointerEventData.InputButton.Left }) return;
                    pressedParty = _displayedParty;
                    pressedInPartyMenu = _partyVisible;
                });
                var up = new EventTrigger.Entry { eventID = EventTriggerType.PointerUp };
                up.callback.AddListener(data =>
                {
                    if (data is not PointerEventData { button: PointerEventData.InputButton.Left }) return;
                    // uGUI는 PointerUp 직후 같은 프레임에 onClick을 호출합니다. 다음 키보드 입력은 막지 않습니다.
                    if (pressedInPartyMenu != _partyVisible || !PlatformInvitation.SameParty(pressedParty, _displayedParty))
                        _cancelledReleaseFrame = Time.frameCount;
                });
                trigger.triggers.Add(down);
                trigger.triggers.Add(up);
            }

            private async void MenuSecondary()
            {
                if (_disposed || _partyBusy || _owner._actionPending || _owner._screens.Top?.Id != _state.Id ||
                    _cancelledReleaseFrame == Time.frameCount) return;
                if (!_partyVisible)
                {
                    ReturnToHub();
                    return;
                }
                // Steam 오버레이를 여는 동안 씬 전환이나 로딩 화면을 만들지 않습니다.
                _partyBusy = true;
                _partyError = null;
                try { await _owner._changeParty(_displayedParty); }
                catch (OperationCanceledException) { }
                catch (Exception error)
                {
                    _partyError = _displayedParty == null ? "Steam 연결과 오버레이를 확인하세요." : "로비 상태를 확인하세요.";
                    Debug.LogWarning("우주선 파티 변경 실패 " + error.Message);
                }
                finally { _partyBusy = false; }
            }

            private void ReturnToHub()
            {
                if (_state.Kind == ScreenKind.Menu && !_owner.CanReturnToHubFromRecovery) return;
                _owner.Travel(_owner._returnToHub);
            }
            private bool CanTravelToMain() => !_owner._actionPending && string.IsNullOrEmpty(_owner._travelRestriction());

            private void ReturnToMain()
            {
                if (_disposed || _owner._screens.Top?.Id != _state.Id || !CanTravelToMain()) return;
                if (_state.Kind == ScreenKind.Menu) _owner._screens.ShowMainMenuConfirmation();
                else _owner.Travel(_owner._returnToMainMenu);
            }
            private void UseSafety() => _owner.RetryRecovery(_state.Id);
            public void Refresh()
            {
                if (_disposed) return;
                if (IsConfirmation)
                {
                    if (_state.Kind == ScreenKind.MainMenuConfirmation) _view.Primary.interactable = CanTravelToMain();
                    return;
                }
                string restriction = _owner._travelRestriction();
                if (_view.MainMenu != null) _view.MainMenu.interactable = !_owner._actionPending && string.IsNullOrEmpty(restriction);
                if (_state.Kind == ScreenKind.Menu)
                {
                    bool recovering = _owner.HasRecoveryFailure;
                    _view.Title.text = recovering ? "복귀 오류" : _matchPause != null ? "일시정지" : _menuTitle;
                    _primaryLabel.text = recovering ? "같은 복귀 재시도" : _menuPrimary;
                    _view.Primary.interactable = !_owner._actionPending && (!recovering || _owner._retryRecovery != null);
                    bool showHubReturn = _owner.CanReturnToHubFromRecovery;
                    var party = _owner._readParty?.Invoke() ?? default;
                    _partyVisible = !recovering && _owner._changeParty != null && (party.Available || _partyBusy);
                    if (!_partyBusy) _displayedParty = party.Lobby;
                    bool joined = _displayedParty?.MemberIds.Count == 2;
                    _secondaryLabel.text = !_partyVisible ? _menuSecondary : _owner._sos != null ? "SOS" : _partyBusy ? "연결 중" :
                        _displayedParty == null ? "친구 초대" : joined ? "로비 나가기" : "초대 취소";
                    _view.SetSecondaryVisible(showHubReturn || _partyVisible);
                    _view.Secondary.interactable = (showHubReturn || _partyVisible) && !_partyBusy &&
                        !_owner._actionPending && string.IsNullOrEmpty(restriction);
                    if (!_partyVisible) _partyError = null;
                    _view.Status.text = _owner._actionFailure ?? (recovering ? "복귀하지 못했습니다.\n재시도 시 안전장치 추가 차감 없음" :
                        _partyVisible ? _partyError ?? (_displayedParty == null ? "" : joined ? "두 명 모두 출격을 선택하세요." : "친구 참가 대기 중") :
                        _owner._isSharedMatchRunning?.Invoke() == true ? "협동 임무 진행 중" : "");
                    _view.Status.gameObject.SetActive(_view.Status.text.Length > 0);
                    return;
                }
                if (_state.Kind == ScreenKind.MissionRecovery)
                {
                    var recovery = _owner._missionRecovery?.Invoke();
                    bool pending = recovery?.IsRecoveryPending == true && !recovery.Ledger.IsEnded;
                    _view.Body.text = FailureCaption(recovery?.FailureReason);
                    _view.SetSafetyUses(recovery?.RemainingSafetyUses ?? 0);
                    _primaryLabel.text = _owner.HasRecoveryFailure ? "복귀 재시도" : "안전장치 사용";
                    bool hasAction = recovery?.IsAwaitingSafetyChoice == true ? _owner._useSafety != null : _owner._retryRecovery != null;
                    _view.Primary.interactable = pending && !_owner._actionPending && string.IsNullOrEmpty(restriction) && hasAction;
                    _view.Secondary.interactable = !_owner._actionPending && string.IsNullOrEmpty(restriction);
                    _view.Status.text = _owner._actionFailure ?? (_owner.HasRecoveryFailure ? "복귀하지 못했습니다." : "");
                    _view.Status.gameObject.SetActive(_view.Status.text.Length > 0);
                    return;
                }
                var result = _state.Completion.Result;
                _view.Title.text = result.Outcome switch
                {
                    TeamHJD.Game.Domain.MatchOutcome.Victory => "승리",
                    TeamHJD.Game.Domain.MatchOutcome.Defeat => "임무 실패",
                    _ => "임무 종료"
                };
                _view.Body.text = result.Outcome switch
                {
                    TeamHJD.Game.Domain.MatchOutcome.Victory => "임무를 완수했습니다.",
                    TeamHJD.Game.Domain.MatchOutcome.Defeat => result.EndReason switch
                    {
                        TeamHJD.Game.Domain.MatchEndReason.ControlUnitDestroyed => "제어장치가 파괴되었습니다.",
                        TeamHJD.Game.Domain.MatchEndReason.AllPlayersDown => "모든 대원이 쓰러졌습니다.\n안전장치를 모두 사용했습니다.",
                        TeamHJD.Game.Domain.MatchEndReason.RescueBudgetExhausted => "구조 시간이 소진되었습니다.\n안전장치를 모두 사용했습니다.",
                        _ => "임무를 계속할 수 없습니다."
                    },
                    _ => "임무가 종료되었습니다."
                };
                _view.Title.color = result.Outcome == TeamHJD.Game.Domain.MatchOutcome.Defeat
                    ? new Color32(240, 128, 101, 255) : MissionUiArt.Paper;
                if(result.CompletedWave>0)_view.Body.text += $"\n완료 웨이브  {result.CompletedWave}";
                _view.Primary.interactable = _view.Secondary.interactable = !_owner._actionPending && string.IsNullOrEmpty(restriction);
                _view.Status.text = _owner._actionFailure ?? (!string.IsNullOrEmpty(restriction) ? "결과를 확인하고 있습니다." : "");
                _view.Status.gameObject.SetActive(_view.Status.text.Length > 0);
            }
            private static string FailureCaption(string reason) => reason switch
            {
                "RescueBudgetExhausted" => "구조 시간이 소진되었습니다.",
                "AllPlayersDown" => "모든 대원이 쓰러졌습니다.",
                _ => "전투가 중단되었습니다."
            };
            public void SetFocused(bool focused)
            {
                if (_disposed) return;
                if (!focused && EventSystem.current != null)
                {
                    var selected = EventSystem.current.currentSelectedGameObject;
                    if (selected != null && selected.transform.IsChildOf(_view.transform)) _lastSelection = selected;
                }
                _view.SetFocused(focused);
                // 모달 뒤에는 Pause의 마지막 화면을 표시하고 포인터와 선택 입력은 모달에만 둡니다.
                if (focused) _underlay?.ShowCovered();
                else _underlay?.SetFocused(false);
                if (focused)
                {
                    EnsureEventSystem();
                    var selectable = _lastSelection != null ? _lastSelection.GetComponent<UnityEngine.UI.Selectable>() : null;
                    EventSystem.current.SetSelectedGameObject(selectable != null && selectable.IsActive() && selectable.IsInteractable()
                        ? _lastSelection : IsConfirmation && _state.Kind != ScreenKind.PlatformFailure ? _view.Secondary.gameObject :
                        _view.Primary.interactable ? _view.Primary.gameObject : null);
                }
                else ClearSelection(false);
            }
            private void ClearSelection(bool restore)
            {
                if (EventSystem.current == null || EventSystem.current.currentSelectedGameObject == null ||
                    !EventSystem.current.currentSelectedGameObject.transform.IsChildOf(_view.transform)) return;
                EventSystem.current.SetSelectedGameObject(restore && _previousSelection != null && _previousSelection.activeInHierarchy ? _previousSelection : null);
            }
            public void Dispose()
            {
                if (_disposed) return; _disposed = true;
                try
                {
                    _view.Primary.onClick.RemoveListener(Resume); _view.Primary.onClick.RemoveListener(Restart);
                    _view.Primary.onClick.RemoveListener(UseSafety); _view.Primary.onClick.RemoveListener(AcceptConfirmation);
                    if (_view.Secondary != null)
                    {
                        _view.Secondary.onClick.RemoveListener(MenuSecondary);
                        _view.Secondary.onClick.RemoveListener(ReturnToHub);
                        _view.Secondary.onClick.RemoveListener(Restart);
                        _view.Secondary.onClick.RemoveListener(CancelConfirmation);
                    }
                    if (_view.MainMenu != null) _view.MainMenu.onClick.RemoveListener(ReturnToMain);
                    if (_view.Settings != null) _view.Settings.onClick.RemoveListener(Settings);
                    ClearSelection(true); _owner._views.Remove(_state.Id); _view.CloseAndDestroy();
                }
                finally { _matchPause?.Dispose(); }
            }
        }
    }
}
