using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace TeamHJD.Game.Contracts
{
    // 초대는 친구 한 명에게, 공개 요청은 친구 목록에만 노출합니다.
    public readonly struct SosOffer
    {
        public readonly string LobbyId;
        public readonly PlatformUser Host;
        public readonly bool Invited;
        public SosOffer(string lobbyId, PlatformUser host, bool invited)
        {
            LobbyId = lobbyId;
            Host = host;
            Invited = invited;
        }
    }

    /// <summary>출격 전 SOS에 필요한 플랫폼 동작. 전장 접속은 기존 출격 절차에서만 시작합니다.</summary>
    public interface ISosLobbyService : IPlatformLobbyService
    {
        PlatformUser CurrentUser { get; }
        PlatformUser Recipient { get; }
        PlatformUser Partner { get; }
        bool PartnerReady { get; }
        IReadOnlyList<PlatformUser> Friends { get; }
        IReadOnlyList<SosOffer> Offers { get; }
        event Action<SosOffer> Invited;
        void RefreshDirectory();
        Task RequestAsync(PlatformUser recipient, CancellationToken cancellation);
        void SetReady(bool ready);
    }
}
