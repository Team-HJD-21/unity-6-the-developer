using System;
using System.Threading;
using System.Threading.Tasks;
using TeamHJD.Game.Contracts;

namespace TeamHJD.Game.Application
{
    /// <summary>초대 창을 열지 못해 새 1인 로비에 남으면 단독 출격과 다른 초대 수락도 막힙니다.</summary>
    public static class PlatformInvitation
    {
        // 클릭 직전에 친구가 참가했거나 로비가 교체됐다면 이전 화면의 '초대 취소'를 실행하지 않습니다.
        public static bool TryLeave(IPlatformLobbyService service, PlatformLobby displayed)
        {
            var current = service?.CurrentLobby;
            if (displayed == null || !SameParty(displayed, current)) return false;
            service.LeaveLobby();
            return true;
        }

        /// <summary>SDK가 목록을 다시 만들어도 같은 파티인지 판별합니다. 양쪽 모두 null이면 초대 전입니다.</summary>
        public static bool SameParty(PlatformLobby displayed, PlatformLobby current)
        {
            if (ReferenceEquals(displayed, current)) return true;
            if (displayed == null || current == null || current.LobbyId != displayed.LobbyId ||
                current.OwnerId != displayed.OwnerId || current.MemberIds.Count != displayed.MemberIds.Count)
                return false;
            for (int i = 0; i < current.MemberIds.Count; i++)
                if (current.MemberIds[i] != displayed.MemberIds[i]) return false;
            return true;
        }

        public static async Task OpenAsync(IPlatformLobbyService service, CancellationToken cancellation)
        {
            if (service == null) throw new ArgumentNullException(nameof(service));
            cancellation.ThrowIfCancellationRequested();
            var lobby = service.CurrentLobby;
            bool created = lobby == null;
            if (created) lobby = await service.CreateLobbyAsync(cancellation);

            try
            {
                cancellation.ThrowIfCancellationRequested();
                if (lobby == null || service.CurrentLobby?.LobbyId != lobby.LobbyId)
                    throw new InvalidOperationException("초대할 로비가 변경되었습니다.");
                service.OpenInviteOverlay();
            }
            catch
            {
                // SDK 콜백에서 멤버 목록을 새로 읽으므로 오브젝트 참조가 아닌 로비와 소유자를 대조합니다.
                var current = service.CurrentLobby;
                if (created && lobby != null && current != null && current.LobbyId == lobby.LobbyId &&
                    current.OwnerId == lobby.OwnerId && current.MemberIds.Count == 1 &&
                    current.MemberIds[0] == lobby.OwnerId)
                    service.LeaveLobby();
                throw;
            }
        }
    }
}
