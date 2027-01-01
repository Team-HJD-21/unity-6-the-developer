using System;
using System.Threading;
using System.Threading.Tasks;
using TeamHJD.Game.Contracts;

namespace TeamHJD.Game.Application
{
    /// <summary>출격 전 로비 한 개만 관리합니다. Steam 채팅 수락과 게임 안의 참가가 같은 작업 슬롯을 사용합니다.</summary>
    public sealed class SosSession : IDisposable
    {
        private readonly ISosLobbyService _platform;
        private CancellationTokenSource _operation;
        private string _peer;
        private bool _wasReady, _disposed;
        private double _nextScan;
        public ISosLobbyService Directory => _platform;
        public bool Busy => _operation != null;
        public bool Ready { get; private set; }
        public bool CanDepart => Ready && _platform.PartnerReady && _platform.Partner != null && !Busy;
        public string Failure { get; private set; }
        public event Action<string, string, string> Notice;

        public SosSession(ISosLobbyService platform)
        {
            _platform = platform ?? throw new ArgumentNullException(nameof(platform));
            _platform.Invited += Receive;
        }

        private void Receive(SosOffer offer)
        {
            if (!Busy && _platform.CurrentLobby == null)
                Notice?.Invoke(offer.Host.DisplayName, "SOS 초대", offer.LobbyId);
        }

        public void Tick(double now)
        {
            if (_disposed || Busy) return;
            var partner = _platform.Partner;
            if (partner?.PlatformId != _peer)
            {
                Ready = _wasReady = false;
                _peer = partner?.PlatformId;
                if (partner == null) Notice?.Invoke("SOS", "동료가 나갔습니다.", null);
                else
                {
                    bool host = _platform.CurrentLobby?.OwnerId == _platform.CurrentUser?.PlatformId;
                    Notice?.Invoke(partner.DisplayName, host ? "동료 합류" : "SOS 참가 완료", null);
                }
            }
            if (_platform.PartnerReady && !_wasReady && partner != null)
                Notice?.Invoke(partner.DisplayName, "출격 준비 완료", null);
            _wasReady = _platform.PartnerReady;

            if (_platform.CurrentLobby != null || now < _nextScan) return;
            _nextScan = now + 5;
            // 네이티브 호출 직전에 Steam 계정이 끊겨도 AppRoot의 나머지 화면은 계속 갱신합니다.
            try { _platform.RefreshDirectory(); }
            catch (InvalidOperationException) { Report("친구 목록을 새로 고칠 수 없습니다."); }
        }

        public Task RequestAsync(PlatformUser recipient) =>
            RunAsync(token => _platform.RequestAsync(recipient, token), "SOS 요청 실패 · Steam 연결을 확인하세요.");

        public Task JoinAsync(string lobbyId) =>
            RunAsync(token => _platform.JoinLobbyAsync(lobbyId, token), "참가 실패 · 모집 상태와 게임 버전을 확인하세요.");

        private async Task RunAsync(Func<CancellationToken, Task> start, string error)
        {
            if (_disposed || Busy || _platform.CurrentLobby != null) return;
            Failure = null;
            using var operation = new CancellationTokenSource();
            _operation = operation;
            try
            {
                await start(operation.Token);
                // 취소와 같은 프레임에 이미 완료된 작업도 남겨두지 않습니다.
                if (operation.IsCancellationRequested && !_disposed && _platform.CurrentLobby != null)
                    _platform.LeaveLobby();
            }
            catch (OperationCanceledException) when (operation.IsCancellationRequested) { }
            catch (Exception) { Failure = error; }
            finally { _operation = null; _nextScan = 0; }
        }

        public void Cancel() => _operation?.Cancel();

        /// <summary>확인 전후 모두 파티가 없을 때만 false를 반환해 단독 출격을 허용합니다.</summary>
        public bool TryReadyFromDoor(PlatformLobby displayed)
        {
            if (!PlatformInvitation.SameParty(displayed, _platform.CurrentLobby))
                Report("파티가 변경되었습니다. 출격을 다시 확인하세요.");
            else if (displayed == null) return false;
            else if (_platform.Partner == null) Report("친구 참가를 기다리고 있습니다.");
            else SetReady(displayed, true);
            return true;
        }

        public void SetReady(PlatformLobby displayed, bool ready)
        {
            if (Busy || _disposed || _platform.Partner == null || !PlatformInvitation.SameParty(displayed, _platform.CurrentLobby)) return;
            try
            {
                _platform.SetReady(ready);
                Ready = ready;
            }
            catch (InvalidOperationException) { Report("동료와의 연결을 확인하세요."); }
        }

        public bool Leave(PlatformLobby displayed)
        {
            if (_disposed || Busy || !PlatformInvitation.TryLeave(_platform, displayed)) return false;
            Reset();
            return true;
        }

        public void Report(string message) => Notice?.Invoke("SOS", message, null);

        public void Reset()
        {
            Cancel();
            Ready = _wasReady = false;
            _peer = Failure = null;
            _nextScan = 0;
        }

        public void Dispose()
        {
            _disposed = true;
            _platform.Invited -= Receive;
            Notice = null;
            Reset();
        }
    }
}
