// App 범위에서 Steam SDK를 한 번 초기화하고 실제 사용자·콜백·종료를 관리합니다.
// Steam ID 조회는 Backend 인증/프로필 검증이나 NGO 연결을 대신하지 않습니다.
// 실제 Steam 실행 실패를 개발 Fake로 바꾸지 않습니다.
using System;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using TeamHJD.Game.Contracts;
using Steamworks;

namespace TeamHJD.Game.Infrastructure
{
    public sealed partial class SteamPlatformService : IPlatformRuntime, ISosLobbyService, IPlatformAccountSuspension
    {
        private static SteamPlatformService _active;
        private readonly int _thread = System.Environment.CurrentManagedThreadId;
        private bool _disposed;
        private Callback<GameLobbyJoinRequested_t> _joinRequested;
        private Callback<LobbyChatUpdate_t> _membersChanged;
        private Callback<LobbyDataUpdate_t> _lobbyChanged;
        public string Provider => "steam";
        public uint ApplicationId { get; }
        public bool IsInitialized { get; private set; }
        // 백그라운드 저장에서는 SDK를 호출하지 않고 메인 스레드가 확인한 계정만 읽습니다.
        private volatile PlatformUser _currentUser;
        // 미확인 동안에는 원래 ID 대조용으로만 보관하고 저장소에는 노출하지 않습니다.
        private volatile PlatformUser _suspendedUser;
        public bool IsAccountSuspended => _suspendedUser != null;
        public PlatformUser CurrentUser { get => _currentUser; private set => _currentUser = value; }
        // 이미 취소된 로비 요청의 실패 콜백이 늦게 와도 계정 복구 절차가 우선입니다.
        private string _lastError;
        public string LastError
        {
            get => IsInitialized && CurrentUser == null
                ? _suspendedUser != null
                    ? "Steam 연결을 확인하고 있습니다. 같은 계정으로 다시 연결하면 저장을 재개합니다."
                    : "Steam 계정이 변경되었습니다. 로그인 후 게임을 다시 시작하세요."
                : _lastError;
            private set => _lastError = value;
        }

        /// <summary>SDK가 사용자와 이용 권한을 확인한 뒤에만 알립니다.</summary>
        public event Action SignedIn;

        public SteamPlatformService(uint appId)
        {
            if (appId == 0)
                throw new ArgumentOutOfRangeException(nameof(appId), "Set the actual Steam AppID.");
            ApplicationId = appId;
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += BeforeEditorReload;
#endif
        }

        /// <summary>시작 화면/진단에서 현재 Steam 클라이언트의 계정을 확인합니다. 별도의 비밀번호 입력을 받지 않습니다.</summary>
        public Task<PlatformUser> SignInAsync(CancellationToken cancellationToken)
        {
            RequireThread();
            cancellationToken.ThrowIfCancellationRequested();
            if (IsInitialized)
            {
                RequireReady();
                SignedIn?.Invoke();
                return Task.FromResult(CurrentUser);
            }

            if (_active != null && !ReferenceEquals(_active, this))
                throw new InvalidOperationException("Another App already owns Steam SDK initialization.");
            try
            {
                var result = SteamAPI.InitEx(out var message);
                if (result != ESteamAPIInitResult.k_ESteamAPIInitResult_OK)
                    throw new InvalidOperationException($"Steam initialization failed ({result}): {message}");
                IsInitialized = true;
                _active = this;
                if (SteamUtils.GetAppID().m_AppId != ApplicationId)
                    throw new InvalidOperationException("Steam AppID differs from Core settings. Check steam_appid.txt or the Steam launch context.");
                RequireOnline();
                if (!SteamApps.BIsSubscribedApp(new AppId_t(ApplicationId)))
                    throw new InvalidOperationException("This Steam account does not have access to the configured AppID.");
                string id = SteamUser.GetSteamID().m_SteamID.ToString(CultureInfo.InvariantCulture);
                CurrentUser = new PlatformUser(Provider, id, SteamFriends.GetPersonaName());
                _joinRequested = Callback<GameLobbyJoinRequested_t>.Create(value =>
                {
                    if (CurrentUser != null) JoinRequested?.Invoke(value.m_steamIDLobby.ToString());
                });
                _invite = Callback<LobbyInvite_t>.Create(OnInvite);
                _membersChanged = Callback<LobbyChatUpdate_t>.Create(value =>
                {
                    if (CurrentLobby?.LobbyId == value.m_ulSteamIDLobby.ToString())
                        RefreshLobby();
                });
                _lobbyChanged = Callback<LobbyDataUpdate_t>.Create(value =>
                {
                    if (CurrentLobby?.LobbyId == value.m_ulSteamIDLobby.ToString())
                        RefreshLobby();
                    else if (CurrentUser != null && CurrentLobby == null)
                        ReadOffer(value);
                });
                LastError = null;
            }
            catch (Exception error)
            {
                LastError = error.Message;
                ShutdownSdk();
                throw;
            }
            // 초대 처리 오류가 이미 성공한 SDK 초기화를 되돌리지 않도록 로그인 예외 처리와 분리한다.
            SignedIn?.Invoke();
            return Task.FromResult(CurrentUser);
        }

        public void Pump()
        {
            RequireThread();
            if (!IsInitialized)
                return;
            RefreshAccount();
            foreach (var call in _calls.ToArray())
                call.CheckDeadline();
            SteamAPI.RunCallbacks();
        }

        private void RefreshAccount()
        {
            if (CurrentUser != null || _suspendedUser != null)
                ObserveAccount(SteamUser.BLoggedOn() ? SteamUser.GetSteamID().m_SteamID : 0UL);
        }

        private void ObserveAccount(ulong id)
        {
            var user = CurrentUser ?? _suspendedUser;
            if (user == null) return;

            if (id != 0 && ulong.TryParse(user.PlatformId, NumberStyles.None, CultureInfo.InvariantCulture,
                    out ulong previous) && id == previous)
            {
                if (_suspendedUser == null) return;
                // 같은 계정의 저장 접근만 재개합니다. 종료된 로비나 매치를 되살리지 않습니다.
                LastError = null;
                CurrentUser = user;
                _suspendedUser = null;
                return;
            }

            // 0은 계정을 확인할 수 없는 상태입니다. 다른 ID가 한 번이라도 확인되면 복귀를 막습니다.
            if (id == 0 && _suspendedUser != null) return;
            _suspendedUser = id == 0 ? user : null;
            CurrentUser = null;
            ClearSos();
            CurrentLobby = null;
            ClearDeparture();
            foreach (var call in _calls.ToArray()) call.Abandon();
        }

        private void RequireOnline()
        {
            if (!SteamUser.BLoggedOn())
                throw new InvalidOperationException("Sign into the Steam client and connect it to Steam.");
        }

        private void RequireReady()
        {
            RequireThread();
            if (!IsInitialized)
                throw new InvalidOperationException("Initialize the Steam platform first.");
            RefreshAccount();
            if (CurrentUser == null) throw new InvalidOperationException(LastError);
        }

        private void RequireThread()
        {
            if (_disposed)
                throw new ObjectDisposedException(nameof(SteamPlatformService));
            if (System.Environment.CurrentManagedThreadId != _thread)
                throw new InvalidOperationException("Use Steam SDK on the App's owning Unity thread.");
        }

        private void ShutdownSdk()
        {
            // NGO 종료가 다음 프레임까지 미뤄져도 네이티브 소켓은 SDK보다 먼저 닫습니다.
            Stopping?.Invoke();
            Stopping = null;
            ClearDeparture();
            _joinRequested?.Dispose();
            _joinRequested = null;
            _invite?.Dispose();
            _invite = null;
            ClearSos();
            _membersChanged?.Dispose();
            _membersChanged = null;
            _lobbyChanged?.Dispose();
            _lobbyChanged = null;
            if (IsInitialized)
                SteamAPI.Shutdown();
            IsInitialized = false;
            _suspendedUser = null;
            CurrentUser = null;
            if (ReferenceEquals(_active, this))
                _active = null;
        }

#if UNITY_EDITOR
        private void BeforeEditorReload()
        {
            try { Dispose(); }
            catch (Exception error) { UnityEngine.Debug.LogException(error); }
        }
#endif
        public void Dispose()
        {
            if (_disposed)
                return;
            RequireThread();
#if UNITY_EDITOR
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= BeforeEditorReload;
#endif
            try
            {
                foreach (var call in _calls.ToArray())
                    call.Dispose();
                _calls.Clear();
                if (IsInitialized && CurrentLobby != null)
                    SteamMatchmaking.LeaveLobby(new CSteamID(ulong.Parse(CurrentLobby.LobbyId, CultureInfo.InvariantCulture)));
                CurrentLobby = null;
                SignedIn = null;
                JoinRequested = null;
                Invited = null;
            }
            finally
            {
                ShutdownSdk();
                _disposed = true;
            }
        }
    }
}
