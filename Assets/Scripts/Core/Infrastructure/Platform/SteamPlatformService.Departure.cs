using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Steamworks;
using TeamHJD.Game.Contracts;

namespace TeamHJD.Game.Infrastructure
{
    // 양쪽에서 우주선 출격을 확인해야 합니다. 이 신호는 SDK 계정 인증이나 씬 준비 신호를 대신하지 않습니다.
    public sealed partial class SteamPlatformService
    {
        private const string ReadyKey = "teamhjd.ready";
        private const string ListeningKey = "teamhjd.listening";
        private string _departureId;
        public LobbyDeparture Departure { get; private set; }
        public event Action Stopping;

        /// <summary>Steam에서 게임을 실행하면서 넘긴 초대를 받습니다. 일반 실행에는 빈 문자열을 반환합니다.</summary>
        public string GetLaunchLobby()
        {
            RequireReady();
            SteamApps.GetLaunchCommandLine(out string launch, 4096);
            string[] args = (launch ?? string.Empty).Split(' ');
            return FindLobby(args) ?? FindLobby(Environment.GetCommandLineArgs());
        }

        private static string FindLobby(string[] args)
        {
            int index = Array.IndexOf(args, "+connect_lobby");
            return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
        }

        public async Task PrepareDepartureAsync(CancellationToken cancellation)
        {
            RequireReady();
            cancellation.ThrowIfCancellationRequested();
            if (Departure != null) throw new InvalidOperationException("이미 출격 중입니다.");
            var pair = new LobbyDeparture(CurrentLobby, CurrentUser.PlatformId);
            Departure = pair;
            var lobby = new CSteamID(ulong.Parse(pair.LobbyId, CultureInfo.InvariantCulture));
            var guest = new CSteamID(ulong.Parse(pair.GuestId, CultureInfo.InvariantCulture));
            if (!pair.IsHost)
            {
                _departureId = Guid.NewGuid().ToString("N");
                SteamMatchmaking.SetLobbyMemberData(lobby, ReadyKey, _departureId);
            }

            // Host는 Guest의 새 출격 요청을 보고 먼저 씬을 엽니다. Guest는 이번 요청에 대한 수신 준비만 기다립니다.
            while (true)
            {
                cancellation.ThrowIfCancellationRequested();
                RequireReady();
                if (Departure != pair || !pair.Matches(CurrentLobby))
                    throw new InvalidOperationException("로비 참가자가 변경되었습니다.");
                string listening = SteamMatchmaking.GetLobbyData(lobby, ListeningKey);
                if (pair.IsHost)
                {
                    string ready = SteamMatchmaking.GetLobbyMemberData(lobby, guest, ReadyKey);
                    if (Guid.TryParseExact(ready, "N", out _) && ready != listening)
                    {
                        _departureId = ready;
                        return;
                    }
                }
                else if (listening == _departureId) return;
                await Task.Delay(100, cancellation);
            }
        }

        /// <summary>실제로 NGO Host가 수신을 시작한 뒤에만 같은 Guest의 출격 요청에 응답합니다.</summary>
        public void PublishListening()
        {
            RequireReady();
            if (Departure?.IsHost != true || !Departure.Matches(CurrentLobby) || string.IsNullOrEmpty(_departureId))
                throw new InvalidOperationException("로비와 수신 대상이 일치하지 않습니다.");
            var lobby = new CSteamID(ulong.Parse(Departure.LobbyId, CultureInfo.InvariantCulture));
            if (!SteamMatchmaking.SetLobbyData(lobby, ListeningKey, _departureId))
                throw new InvalidOperationException("Steam 로비에 출격 정보를 전송하지 못했습니다.");
        }

        public void EndDeparture(LobbyDeparture pair)
        {
            if (Departure == pair) ClearDeparture();
        }

        private void ClearDeparture()
        {
            Departure = null;
            _departureId = null;
        }
    }
}
