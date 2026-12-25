using System;
using System.Threading;
using System.Threading.Tasks;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Infrastructure;
using UnityEngine;

namespace TeamHJD.Game.Bootstrap
{
    public sealed partial class AppRoot
    {
        private bool _openingLobby;
        private bool _waitingForPartner;
        private bool HasConnection => NetworkSession != null && NetworkSession.State != NetworkConnectionState.Disconnected;

        /// <summary>우주선의 초대 버튼 또는 개발 실행 옵션에서 사용합니다. 로비 생성은 출격과 별개입니다.</summary>
        public async Task InviteSteamFriendAsync()
        {
            if (!(Platform is SteamPlatformService steam) || !steam.IsInitialized || _openingLobby ||
                _waitingForPartner || HasConnection || !CurrentMatchId.IsEmpty)
                throw new InvalidOperationException("Steam 초기화와 기존 연결 종료를 확인하세요.");
            _openingLobby = true;
            try
            {
                if (steam.CurrentLobby == null) await steam.CreateLobbyAsync(destroyCancellationToken);
                steam.OpenInviteOverlay();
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
            if (!(Platform is SteamPlatformService steam) || steam.CurrentLobby == null)
            {
                await Travel();
                return;
            }
            if (HasConnection)
            {
                if (steam.Departure == null || !steam.Departure.Matches(steam.CurrentLobby))
                    throw new InvalidOperationException("기존 연결을 종료한 뒤 친구와 출격하세요.");
                await Travel();
                return;
            }
            if (steam.CurrentLobby.MemberIds.Count != 2)
                throw new InvalidOperationException("친구가 로비에 입장한 뒤 출격하세요.");

            _waitingForPartner = true;
            try
            {
                using var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                wait.CancelAfter(TimeSpan.FromSeconds(60));
                await steam.PrepareDepartureAsync(wait.Token);
                await Travel();
            }
            catch
            {
                if (!_isDisposed && steam.IsInitialized && steam.CurrentLobby != null)
                {
                    NetworkSession?.Shutdown();
                    steam.LeaveLobby();
                }
                throw;
            }
            finally { _waitingForPartner = false; }
        }
    }
}
