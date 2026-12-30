using System;
using System.Threading;
using System.Threading.Tasks;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Infrastructure;
using UnityEngine;

namespace TeamHJD.Game.Bootstrap
{
    public sealed partial class AppRoot
    {
        private bool _openingLobby;
        private bool _waitingForPartner;
        private bool HasConnection => NetworkSession != null && NetworkSession.State != NetworkConnectionState.Disconnected;

        // 새 파티는 출격 전 우주선에서만 관리합니다. 연결된 재출격과 필드 중 임시 방문은 제외합니다.
        private (bool Available, PlatformLobby Lobby) ReadHubParty()
        {
            if (_isDisposed || _waitingForPartner || _openingLobby || HasConnection || !CurrentMatchId.IsEmpty ||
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
                if (!string.IsNullOrEmpty(lobby)) AcceptSteamInvite(lobby);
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
            if (!(Platform is SteamPlatformService steam) || !steam.IsInitialized || _openingLobby ||
                _waitingForPartner || HasConnection || !CurrentMatchId.IsEmpty ||
                steam.CurrentLobby != null || GameFlow?.IsTransitioning == true) return;
            _openingLobby = true;
            try { await steam.JoinLobbyAsync(lobbyId, destroyCancellationToken); }
            catch (OperationCanceledException) { }
            catch (Exception error) { Debug.LogWarning("Steam 초대 참가 실패 " + error.Message, this); }
            finally { _openingLobby = false; }
        }

        // 두 플레이어가 각각 우주선에서 출격을 선택합니다. 이미 연결된 재출격은 기존 Host 씬 전환을 사용합니다.
        internal async Task LaunchFromHubAsync(string scene, CancellationToken cancellation, bool fade = false)
        {
            if (_openingLobby || _waitingForPartner) throw new InvalidOperationException("친구 참가나 출격 요청이 진행 중입니다.");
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
