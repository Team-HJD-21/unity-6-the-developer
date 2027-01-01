using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading;
using System.Threading.Tasks;
using Steamworks;
using TeamHJD.Game.Contracts;

namespace TeamHJD.Game.Infrastructure
{
    public sealed partial class SteamPlatformService
    {
        private const string HostKey = "teamhjd.host";
        private const string RecipientKey = "teamhjd.recipient";
        private const string AudienceKey = "teamhjd.sos";
        private const string PreparingKey = "teamhjd.hub-ready";
        private const EFriendFlags FriendsOnly = EFriendFlags.k_EFriendFlagImmediate;
        private Callback<LobbyInvite_t> _invite;

        private readonly List<PlatformUser> _friends = new();
        private readonly List<SosOffer> _offers = new();
        // 비공개 초대는 친구의 현재 플레이 상태가 비공개여도 로비 ID로 도착합니다.
        private readonly Dictionary<ulong, ulong> _invitations = new();
        private readonly Dictionary<ulong, ulong> _advertised = new();
        public IReadOnlyList<PlatformUser> Friends => _friends;
        public IReadOnlyList<SosOffer> Offers => _offers;
        public event Action<SosOffer> Invited;
        public PlatformUser Recipient { get; private set; }
        public PlatformUser Partner { get; private set; }
        public bool PartnerReady { get; private set; }

        private static CSteamID Id(string value) => new(ulong.Parse(value, CultureInfo.InvariantCulture));
        private PlatformUser Profile(CSteamID id) => new(Provider, id.ToString(), SteamFriends.GetFriendPersonaName(id));

        public async Task RequestAsync(PlatformUser recipient, CancellationToken cancellation)
        {
            var created = await CreateLobbyAsync(cancellation);
            try
            {
                cancellation.ThrowIfCancellationRequested();
                RequireReady();
                if (CurrentLobby?.LobbyId != created.LobbyId) throw new InvalidOperationException("로비가 변경되었습니다.");
                var lobby = Id(created.LobbyId);
                if (recipient == null)
                {
                    if (!SteamMatchmaking.SetLobbyData(lobby, AudienceKey, "friends") ||
                        !SteamMatchmaking.SetLobbyType(lobby, ELobbyType.k_ELobbyTypeFriendsOnly))
                        throw new InvalidOperationException("친구에게 공개하지 못했습니다.");
                    return;
                }

                var target = Id(recipient.PlatformId);
                if (!SteamFriends.HasFriend(target, FriendsOnly) ||
                    !SteamMatchmaking.SetLobbyData(lobby, RecipientKey, recipient.PlatformId) ||
                    !SteamMatchmaking.SetLobbyData(lobby, AudienceKey, "invite") ||
                    !SteamMatchmaking.InviteUserToLobby(lobby, target))
                    throw new InvalidOperationException("친구에게 초대를 보내지 못했습니다.");
                Recipient = recipient;
            }
            catch
            {
                if (CurrentLobby?.LobbyId == created.LobbyId) LeaveLobby();
                throw;
            }
        }

        private static bool CloseRecruitment(CSteamID lobby)
        {
            bool locked = SteamMatchmaking.SetLobbyJoinable(lobby, false);
            SteamMatchmaking.SetLobbyData(lobby, AudienceKey, "closed");
            return locked;
        }

        private void OnInvite(LobbyInvite_t message)
        {
            if (CurrentUser == null || CurrentLobby != null || message.m_ulGameID != ApplicationId ||
                !SteamFriends.HasFriend(new CSteamID(message.m_ulSteamIDUser), FriendsOnly)) return;
            _invitations[message.m_ulSteamIDLobby] = message.m_ulSteamIDUser;
            SteamMatchmaking.RequestLobbyData(new CSteamID(message.m_ulSteamIDLobby));
        }

        // GetLobbyOwner는 참가자만 조회할 수 있어 목록에서는 게시자가 남긴 ID와 친구의 로비를 대조합니다.
        // 클릭 후에는 LobbyEnter 응답의 실제 owner, 인원, 빌드를 AcceptLobby에서 다시 검증합니다.
        public void RefreshDirectory()
        {
            RequireReady();
            if (CurrentLobby != null) return;
            _advertised.Clear();
            _friends.Clear();
            int count = SteamFriends.GetFriendCount(FriendsOnly);
            if (count < 0) return;
            for (int i = 0; i < count; i++)
            {
                var id = SteamFriends.GetFriendByIndex(i, FriendsOnly);
                if (SteamFriends.GetFriendPersonaState(id) != EPersonaState.k_EPersonaStateOffline)
                    _friends.Add(Profile(id));
                if (SteamFriends.GetFriendGamePlayed(id, out var game) && game.m_gameID.AppID().m_AppId == ApplicationId &&
                    game.m_steamIDLobby.IsValid())
                {
                    _advertised[game.m_steamIDLobby.m_SteamID] = id.m_SteamID;
                    SteamMatchmaking.RequestLobbyData(game.m_steamIDLobby);
                }
            }
            _friends.Sort((a, b) => string.Compare(a.DisplayName, b.DisplayName, StringComparison.Ordinal));
            foreach (var entry in _invitations)
                if (!_advertised.ContainsKey(entry.Key)) SteamMatchmaking.RequestLobbyData(new CSteamID(entry.Key));
            _offers.RemoveAll(o => !o.Invited && !_advertised.ContainsKey(Id(o.LobbyId).m_SteamID));
        }

        private void ReadOffer(LobbyDataUpdate_t data)
        {
            ulong key = data.m_ulSteamIDLobby;
            if (key != data.m_ulSteamIDMember) return;
            bool invited = _invitations.TryGetValue(key, out ulong owner);
            if (!invited && !_advertised.TryGetValue(key, out owner)) return;
            var lobby = new CSteamID(key);
            string audience = SteamMatchmaking.GetLobbyData(lobby, AudienceKey);
            int index = _offers.FindIndex(o => o.LobbyId == lobby.ToString());
            bool unavailable = data.m_bSuccess == 0 || audience == "closed" ||
                !SteamFriends.HasFriend(new CSteamID(owner), FriendsOnly);
            if (unavailable ||
                SteamMatchmaking.GetLobbyData(lobby, HostKey) != owner.ToString(CultureInfo.InvariantCulture) ||
                SteamMatchmaking.GetLobbyData(lobby, ProtocolKey) != Protocol ||
                !SteamAppSettings.SameBuild(UnityEngine.Application.buildGUID, SteamMatchmaking.GetLobbyData(lobby, BuildKey)) ||
                !invited && audience != "friends" ||
                audience == "invite" && SteamMatchmaking.GetLobbyData(lobby, RecipientKey) != CurrentUser.PlatformId)
            {
                if (index >= 0) _offers.RemoveAt(index);
                if (unavailable) _invitations.Remove(key);
                return;
            }

            if (index >= 0 && _offers[index].Invited == invited) return;
            if (index >= 0) _offers.RemoveAt(index);
            var offer = new SosOffer(lobby.ToString(), Profile(new CSteamID(owner)), invited);
            _offers.Insert(invited ? 0 : _offers.Count, offer);
            if (invited) Invited?.Invoke(offer);
        }

        private void ReadPartner(CSteamID lobby)
        {
            if (CurrentLobby.MemberIds.Count != 2) { Partner = null; PartnerReady = false; return; }
            var pair = new LobbyDeparture(CurrentLobby, CurrentUser.PlatformId);
            var peer = new CSteamID(pair.PeerId);
            Partner = Profile(peer);
            PartnerReady = SteamMatchmaking.GetLobbyMemberData(lobby, peer, PreparingKey) == CurrentUser.PlatformId;
        }

        // 양쪽이 출격을 선택하기 전까지만 취소할 수 있습니다. 실제 연결 협상은 기존 Departure를 사용합니다.
        public void SetReady(bool ready)
        {
            RequireReady();
            if (Partner == null || Departure != null) throw new InvalidOperationException("출격할 동료를 확인하세요.");
            SteamMatchmaking.SetLobbyMemberData(Id(CurrentLobby.LobbyId), PreparingKey, ready ? Partner.PlatformId : "0");
        }

        private void ClearSos()
        {
            _invitations.Clear();
            _advertised.Clear();
            _friends.Clear();
            _offers.Clear();
            Recipient = Partner = null;
            PartnerReady = false;
        }
    }
}
