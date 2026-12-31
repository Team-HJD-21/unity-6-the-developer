using System;
using System.Threading;
using System.Threading.Tasks;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Infrastructure;
using TeamHJD.Game.Presentation;
using UnityEngine;

namespace TeamHJD.Game.Bootstrap
{
    public sealed partial class AppRoot
    {
        private SosSession _sos;
        private bool _sosLaunching;
        private bool _sosOnline;
        private string _queuedInvite;
        internal StartupAtmosphere StartupMenu { get; set; }

        private void TickSos()
        {
            if (_sos == null || _screenPresenter == null) return;
            bool online = Services.IsPlatformReadyForPlay && _sos.Directory.CurrentUser != null;
            if (_sosOnline && !online)
            {
                _sos.Reset();
                _queuedInvite = null;
                _screenPresenter.ClearSos();
            }
            _sosOnline = online;
            if (HasConnection || !CurrentMatchId.IsEmpty) _queuedInvite = null;
            bool hub = GameFlow?.Phase == GameFlowPhase.Spaceship;
            bool eligible = online && (hub || GameFlow?.Phase == GameFlowPhase.MainMenu) &&
                !GameFlow.IsTransitioning && !_spaceshipTravel.IsTransitioning && !_screenPresenter.IsSceneCoverVisible &&
                !Services.SceneTransitions.IsTransitioning && !HasConnection && CurrentMatchId.IsEmpty &&
                !_waitingForPartner && !_sosLaunching && !_openingLobby && Platform is not SteamPlatformService { Departure: not null };
            bool menuReady = hub || StartupMenu == null ||
                (StartupMenu.Controls == null || StartupMenu.Controls.IsRevealed) &&
                (StartupMenu.Credits == null || !StartupMenu.Credits.IsOpen);
            bool visible = eligible && menuReady &&
                (Screens.Top?.Kind == ScreenKind.Sos || Screens.Top == null && !LocalInput.IsBlocked);
            if (eligible)
            {
                _sos.Tick(Time.unscaledTimeAsDouble);
                if (visible && Screens.Top == null && _queuedInvite != null)
                {
                    var invitation = _queuedInvite;
                    _queuedInvite = null;
                    AcceptSteamInvite(invitation);
                }
                if (hub && TryPrepareSosDeparture(_sos, Screens)) DepartTogether();
            }
            var title = !hub && StartupMenu != null ? StartupMenu.Controls : null;
            _screenPresenter.RenderSos(visible && !_sosLaunching, hub, title);
        }

        // 양쪽이 이미 동의한 뒤에는 메뉴가 SOS 버튼을 가려도 상대의 연결 대기를 시작해야 합니다.
        internal static bool TryPrepareSosDeparture(SosSession session, ScreenManager screens)
        {
            if (!session.CanDepart) return false;
            while (screens.Top?.Kind is ScreenKind.Menu or ScreenKind.Settings or ScreenKind.MainMenuConfirmation or ScreenKind.Sos)
                if (!screens.Back()) return false;
            return screens.Top == null;
        }

        internal PlatformLobby SosDoorParty => _sos?.Directory.CurrentLobby;
        internal bool IsSosReady => _sos?.Ready == true;

        internal bool TryReadyFromDoor(PlatformLobby displayed)
        {
            if (_sos == null || HasConnection ||
                !CurrentMatchId.IsEmpty || Platform is SteamPlatformService { Departure: not null }) return false;
            return _sos.TryReadyFromDoor(displayed);
        }

        private async void DepartTogether()
        {
            if (_sosLaunching) return;
            _sosLaunching = true;
            try
            {
                _screenPresenter.ClearSos();
                using var input = LocalInput.Acquire("SOS departure");
                await LaunchFromHubAsync(DefaultStage1Scene, destroyCancellationToken, fade: true);
            }
            catch (Exception error)
            {
                if (!_isDisposed)
                {
                    _sos.Report("출격 실패 · 동료 연결을 확인하세요.");
                    Debug.LogWarning("SOS 출격 실패 " + error.Message);
                }
            }
            finally { _sos.Reset(); _sosLaunching = false; }
        }
        private bool _openingLobby;
        private bool _waitingForPartner;
        private bool HasConnection => NetworkSession != null && NetworkSession.State != NetworkConnectionState.Disconnected;

        // 새 파티는 출격 전 우주선에서만 관리합니다. 연결된 재출격과 필드 중 임시 방문은 제외합니다.
        private (bool Available, PlatformLobby Lobby) ReadHubParty()
        {
            if (_isDisposed || _waitingForPartner || _openingLobby || _sos?.Busy == true || HasConnection || !CurrentMatchId.IsEmpty ||
                GameFlow?.Phase != GameFlowPhase.Spaceship || GameFlow.IsTransitioning ||
                Platform is not IPlatformLobbyService lobby || !Services.IsPlatformReadyForPlay ||
                Platform is SteamPlatformService { Departure: not null })
                return default;
            return (true, lobby.CurrentLobby);
        }

        private Task ChangeHubPartyAsync(PlatformLobby displayed)
        {
            var party = ReadHubParty();
            if (!party.Available) return Task.CompletedTask;
            if (_sos != null)
            {
                Screens.Back();
                _screenPresenter.OpenSos();
                return Task.CompletedTask;
            }
            if (displayed == null)
                return party.Lobby == null ? InviteSteamFriendAsync() : Task.CompletedTask;

            PlatformInvitation.TryLeave((IPlatformLobbyService)Platform, displayed);
            return Task.CompletedTask;
        }

        // 최초 성공 시 한 번만 실행한다. 실패 뒤 재시도해도 초대를 놓치거나 중복 구독하지 않는다.
        private async void OnSteamSignedIn()
        {
            if (_isDisposed || Platform is not SteamPlatformService steam) return;
            steam.SignedIn -= OnSteamSignedIn;
            // Editor에서는 Game Debugger가 초대 ID를 표시하고 개발자가 명시적으로 참가한다.
            if (!UnityEngine.Application.isEditor) steam.JoinRequested += AcceptSteamInvite;
            try
            {
                string lobby = steam.GetLaunchLobby();
                if (!string.IsNullOrEmpty(lobby)) _queuedInvite = lobby;
                else if (Array.IndexOf(Environment.GetCommandLineArgs(), "-teamhjd-invite") >= 0)
                    await InviteSteamFriendAsync();
            }
            catch (OperationCanceledException) { }
            catch (Exception error) { Debug.LogWarning("Steam 시작 초대 처리 실패: " + error.Message, this); }
        }

        /// <summary>우주선의 초대 버튼 또는 개발 실행 옵션에서 사용합니다. 로비 생성은 출격과 별개입니다.</summary>
        public async Task InviteSteamFriendAsync()
        {
            if (_isDisposed || Platform is not IPlatformLobbyService lobby || !Services.IsPlatformReadyForPlay || _openingLobby ||
                _waitingForPartner || HasConnection || !CurrentMatchId.IsEmpty)
                throw new InvalidOperationException("Steam 초기화와 기존 연결 종료를 확인하세요.");
            _openingLobby = true;
            try
            {
                await PlatformInvitation.OpenAsync(lobby, destroyCancellationToken);
            }
            finally { _openingLobby = false; }
        }

        private async void AcceptSteamInvite(string lobbyId)
        {
            if (_isDisposed || _sos == null || _sos.Busy || _openingLobby || _waitingForPartner) return;
            if (HasConnection || !CurrentMatchId.IsEmpty || _sos.Directory.CurrentLobby != null ||
                GameFlow?.Phase is GameFlowPhase.Mission or GameFlowPhase.Faulted)
            {
                GameAlerts.Show("현재 참가 중인 SOS 또는 임무를 먼저 종료하세요.", AlertTone.Info, "sos/busy");
                return;
            }
            if (GameFlow == null || GameFlow.IsTransitioning || _spaceshipTravel.IsTransitioning ||
                Screens.Top != null && Screens.Top.Kind != ScreenKind.Sos)
            {
                _queuedInvite = lobbyId;
                return;
            }
            await _sos.JoinAsync(lobbyId);
            if (!_isDisposed && _sos.Failure != null) _sos.Report(_sos.Failure);
        }

        // 두 플레이어가 각각 우주선에서 출격을 선택합니다. 이미 연결된 재출격은 기존 Host 씬 전환을 사용합니다.
        internal async Task LaunchFromHubAsync(string scene, CancellationToken cancellation, bool fade = false)
        {
            if (_openingLobby || _waitingForPartner || _sos?.Busy == true) throw new InvalidOperationException("친구 참가나 출격 요청이 진행 중입니다.");
            Task Launch() => GameFlow.LaunchMissionAsync(scene, cancellation);
            Task Travel() => fade ? FadeSpaceshipTravelAsync(Launch) : Launch();
            if (!(Platform is SteamPlatformService steam))
            {
                await Travel();
                return;
            }
            if (steam.CurrentUser == null) throw new InvalidOperationException("Steam 로그인 상태를 확인하세요.");
            if (steam.CurrentLobby == null && steam.Departure == null)
            {
                if (_sosLaunching) throw new InvalidOperationException("출격 직전에 동료가 나갔습니다.");
                await Travel();
                return;
            }
            _waitingForPartner = true;
            try
            {
                var previous = steam.Departure;
                if (previous != null)
                {
                    var ngo = NetworkSession as NgoNetworkSession;
                    var transport = ngo?.Manager?.NetworkConfig.NetworkTransport as SteamLobbyTransport;
                    if (previous.Matches(steam.CurrentLobby) && transport != null && transport.IsPartnerConnected)
                    {
                        if (!previous.IsHost && ngo.State == NetworkConnectionState.ConnectedClient) return;
                        if (previous.IsHost && ngo.HasSynchronizedPair)
                        {
                            await Travel();
                            return;
                        }
                    }

                    // 친구가 로비에 남아도 소켓만 끊길 수 있습니다. 이전 Host를 닫고 새 준비 신호부터 기다립니다.
                    ngo?.Shutdown();
                    using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                    stop.CancelAfter(TimeSpan.FromSeconds(5));
                    while (ngo != null && (ngo.IsListening || ngo.Manager != null && ngo.Manager.ShutdownInProgress))
                        await Task.Delay(50, stop.Token);
                    steam.EndDeparture(previous);
                }
                if (HasConnection) throw new InvalidOperationException("기존 연결을 종료한 뒤 친구와 출격하세요.");
                if (steam.CurrentLobby?.MemberIds.Count != 2)
                    throw new InvalidOperationException("친구가 로비에 입장한 뒤 출격하세요.");
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                wait.CancelAfter(TimeSpan.FromSeconds(60));
                await steam.PrepareDepartureAsync(wait.Token);
                await Travel();
            }
            catch
            {
                if (!_isDisposed && steam.IsInitialized && steam.Departure != null)
                {
                    NetworkSession?.Shutdown();
                    if (steam.CurrentUser != null && steam.CurrentLobby != null) steam.LeaveLobby();
                }
                throw;
            }
            finally { _waitingForPartner = false; }
        }
    }
}
