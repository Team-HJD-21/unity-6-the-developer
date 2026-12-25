using System;
using System.Globalization;

namespace TeamHJD.Game.Contracts
{
    /// <summary>출격을 요청한 두 계정을 고정합니다. 게임 연결 번호와 매치 참가자 번호는 NGO와 Host가 따로 정합니다.</summary>
    public sealed class LobbyDeparture
    {
        public string LobbyId { get; }
        public string OwnerId { get; }
        public string GuestId { get; }
        public bool IsHost { get; }
        public ulong PeerId { get; }

        public LobbyDeparture(PlatformLobby lobby, string localId)
        {
            if (lobby == null || !ValidId(lobby.LobbyId) || !ValidId(lobby.OwnerId) || lobby.MemberIds.Count != 2)
                throw new InvalidOperationException("친구가 같은 2인 로비에 입장한 뒤 출격하세요.");

            LobbyId = lobby.LobbyId;
            OwnerId = lobby.OwnerId;
            GuestId = lobby.MemberIds[0] == OwnerId ? lobby.MemberIds[1] : lobby.MemberIds[0];
            if (!Matches(lobby) || !ValidId(GuestId) || GuestId == OwnerId || (localId != OwnerId && localId != GuestId))
                throw new InvalidOperationException("로비 참가자와 현재 계정을 확인하세요.");

            IsHost = localId == OwnerId;
            PeerId = ulong.Parse(IsHost ? GuestId : OwnerId, CultureInfo.InvariantCulture);
        }

        // 멤버 목록이 재정렬될 수 있습니다. 소유권이 이전되거나 다른 멤버가 합류하면 새로 준비합니다.
        public bool Matches(PlatformLobby lobby) =>
            lobby != null && lobby.LobbyId == LobbyId && lobby.OwnerId == OwnerId && lobby.MemberIds.Count == 2 &&
            ((lobby.MemberIds[0] == OwnerId && lobby.MemberIds[1] == GuestId) ||
             (lobby.MemberIds[1] == OwnerId && lobby.MemberIds[0] == GuestId));

        private static bool ValidId(string value) =>
            ulong.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) &&
            id != 0 && id.ToString(CultureInfo.InvariantCulture) == value;
    }
}
