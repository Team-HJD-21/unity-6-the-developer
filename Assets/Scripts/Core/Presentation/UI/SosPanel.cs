using System;
using System.Threading.Tasks;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using static TeamHJD.Game.Presentation.SosControls;
using static TeamHJD.Game.Presentation.SosGlyph;

namespace TeamHJD.Game.Presentation
{
    /// <summary>한 화면 안에서만 뒤로 이동합니다. 요청을 접어도 로비가 닫히지 않습니다.</summary>
    internal sealed class SosPanel : IScreenPresenter
    {
        internal enum Page { Home, Pick, List, Confirm, Party, Leave, Connecting, Error, Expired }
        private const int PageSize = 4;
        private readonly SosSession _session;
        private readonly SosControls _ui;
        private readonly RectTransform _root;
        private readonly CanvasGroup _surface;
        private readonly StartupControlsView _title;
        private readonly bool _hub;
        private readonly Action _close, _closed;
        private ISosLobbyService Directory => _session.Directory;
        private RectTransform _body;
        private Button _default;
        private SosOffer _selected;
        private PlatformLobby _snapshot;
        private Page _page;
        private int _start, _revision;
        private bool _disposed, _focused, _partnerReady, _closing;
        private float _progress;

        public SosPanel(RectTransform parent, SosControls ui, SosSession session, bool hub, StartupControlsView title,
            Page page, SosOffer selected,
            Action close, Action closed)
        {
            _ui = ui;
            _session = session;
            _hub = hub;
            _title = title;
            _close = close;
            _closed = closed;
            _selected = selected;
            _root = Box(parent, "SOS", 0, 0, 0, 0);
            _root.anchorMin = Vector2.zero;
            _root.anchorMax = Vector2.one;
            _root.gameObject.AddComponent<SosBackdrop>().Configure(hub);
            _surface = _root.gameObject.AddComponent<CanvasGroup>();
            _surface.interactable = false;
            _progress = ui.Motion ? 0 : 1;
            Go(page);
        }

        public void SetFocused(bool focused)
        {
            _focused = focused;
            _root.gameObject.SetActive(focused);
            if (focused && _surface.interactable) FocusDefault();
        }

        // 한 번 열린 뒤 친구 목록·확인 단계로 바뀔 때는 진입 연출을 다시 재생하지 않습니다.
        private void Present()
        {
            if (_hub)
            {
                // 베이스와 버튼이 한 덩어리로 움직입니다. 우측 월드의 밝기는 건드리지 않습니다.
                _surface.alpha = 1;
                float shown = 1 - Mathf.Pow(1 - _progress, 3);
                _body.anchoredPosition = Vector2.right * Mathf.Lerp(-640 * _body.localScale.x, 82, shown);
            }
            else
            {
                // 로고와 기존 메뉴가 먼저 사라지고, 같은 우주 배경 위에 SOS가 드러납니다.
                float cover = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(0, .51f, _progress));
                if (_title != null) _title.SetSosCover(cover);
                _surface.alpha = Mathf.SmoothStep(0, 1, Mathf.InverseLerp(.47f, 1, _progress));
            }
            _surface.interactable = !_closing && _progress >= 1;
        }

        private void Close()
        {
            if (_closing || _disposed) return;
            _closing = true;
            _surface.interactable = false;
            if (!_ui.Motion || _progress <= 0) _close();
        }

        private void FocusDefault()
        {
            // 자동 탐색이 뒤쪽 타이틀의 시작·종료 버튼으로 건너가지 않게 합니다.
            var buttons = _body.GetComponentsInChildren<Button>();
            Button Inside(Selectable candidate) =>
                candidate != null && candidate.transform.IsChildOf(_body) ? candidate as Button : null;
            foreach (var button in buttons)
            {
                button.navigation = new Navigation
                {
                    mode = Navigation.Mode.Explicit,
                    selectOnLeft = Inside(button.FindSelectable(Vector3.left)),
                    selectOnRight = Inside(button.FindSelectable(Vector3.right)),
                    selectOnUp = Inside(button.FindSelectable(Vector3.up)),
                    selectOnDown = Inside(button.FindSelectable(Vector3.down))
                };
            }
            if (_default != null && EventSystem.current != null && !EventSystem.current.alreadySelecting)
                EventSystem.current.SetSelectedGameObject(_default.gameObject);
        }

        public void Back()
        {
            if (!_focused || _closing) return;
            switch (_page)
            {
                case Page.Pick: Go(Page.Home); break;
                case Page.Leave: Go(Page.Party); break;
                case Page.Connecting: _session.Cancel(); Close(); break;
                default: Close(); break;
            }
        }

        public void Refresh()
        {
            if (!_focused || _disposed) return;
            if (_closing || _progress < 1)
            {
                float duration = _closing ? .19f : _hub ? .26f : .30f;
                float target = _closing ? 0 : 1;
                _progress = _ui.Motion ? Mathf.MoveTowards(_progress, target, Time.unscaledDeltaTime / duration) : target;
                Present();
                // 닫히는 동안에도 화면 스택의 입력 잠금을 유지합니다.
                if (_closing)
                {
                    if (_progress <= 0) _close();
                    return;
                }
                if (_surface.interactable) FocusDefault();
            }
            if (_page == Page.Connecting) return;
            if (!PlatformInvitation.SameParty(_snapshot, Directory.CurrentLobby))
            {
                // 도착한 동료를 이전 '초대 취소' 클릭으로 내보내지 않습니다.
                Close();
                return;
            }
            if (_page == Page.Confirm && !IsAvailable()) Go(Page.Expired);
            else if (_page == Page.Party && _partnerReady != Directory.PartnerReady) Go(Page.Party);
            else if ((_page == Page.Pick || _page == Page.List) && _revision != Revision()) Go(_page, _start);
        }

        private bool IsAvailable()
        {
            foreach (var item in Directory.Offers)
                if (item.LobbyId == _selected.LobbyId && item.Host.PlatformId == _selected.Host.PlatformId) return true;
            return false;
        }

        private int Revision()
        {
            var hash = new HashCode();
            if (_page == Page.Pick)
                foreach (var friend in Directory.Friends) { hash.Add(friend.PlatformId); hash.Add(friend.DisplayName); }
            else
                foreach (var item in Directory.Offers) { hash.Add(item.LobbyId); hash.Add(item.Invited); }
            return hash.ToHashCode();
        }

        private void Go(Page page, int start = 0)
        {
            Remove(_body);
            _page = page;
            _default = null;
            _snapshot = Directory.CurrentLobby;
            _partnerReady = Directory.PartnerReady;
            _body = Box(_root, "SOS " + page, 0, 0, 538, 420);
            _body.anchorMin = _body.anchorMax = new Vector2(_hub ? 0 : .102f, .5f);
            float scale = _hub ? 1.04f : 1.2f;
            _body.localScale = Vector3.one * Mathf.Min(scale, _root.rect.height / 732f);
            _body.pivot = new Vector2(0, .5f);
            if (_hub)
            {
                var shell = Box(_body, "Radio console", 0, 0, 0, 0);
                shell.anchorMin = Vector2.zero;
                shell.anchorMax = Vector2.one;
                shell.offsetMin = new Vector2(-34, -32);
                shell.offsetMax = new Vector2(34, 32);
                var image = shell.gameObject.AddComponent<Image>();
                MissionUiArt.UseSprite(image, MissionUiArt.Shell, new Color32(161, 179, 186, 255));
                image.raycastTarget = false;
            }
            switch (page)
            {
                case Page.Home:
                    Header("SOS 요청");
                    _default = _ui.Row(_body, "InviteFriend", 116, Shape.Mail, "친구 초대", "초대한 친구만 참가", "", () => Go(Page.Pick));
                    _ui.Row(_body, "OpenFriends", 222, Shape.Friends, "친구에게 공개", "Steam 친구 누구나 참가", "", () => Request(null));
                    Footer("닫기");
                    break;
                case Page.List:
                case Page.Pick:
                    DrawList(start);
                    break;
                case Page.Confirm:
                    Header("SOS 수신");
                    Person(_selected.Host.DisplayName, _selected.Invited ? "받은 초대" : "친구 공개");
                    Footer("나중에");
                    _ui.Key(_body, "ConfirmJoin", "참가", 306, 350, 232, Join, true);
                    break;
                case Page.Party:
                case Page.Leave:
                    DrawParty();
                    break;
                case Page.Connecting:
                    Header("SOS 연결 중");
                    Footer("취소");
                    break;
                default:
                    Header(page == Page.Expired ? "SOS 마감" : "SOS 연결 실패");
                    Note(page == Page.Expired ? "참가할 수 없는 요청입니다." : _session.Failure);
                    Footer("닫기");
                    break;
            }
            Present();
            if (_focused && _surface.interactable) FocusDefault();
        }

        private void Header(string title)
        {
            _ui.Icon(_body, Shape.Radio, 0, 5, 72);
            _ui.Text(_body, title, 94, 0, 444, 82, 52, MissionUiArt.Paper, true);
        }

        private void Person(string name, string state, Shape symbol = Shape.Helmet)
        {
            _ui.Icon(_body, symbol, 0, 137, 104);
            _ui.Text(_body, name, 133, 132, 405, 58, 37, MissionUiArt.Paper);
            _ui.Text(_body, state, 133, 194, 405, 38, 27, MissionUiArt.Power);
        }

        private void Note(string message, float y = 161) =>
            _ui.Text(_body, message, 0, y, 538, 54, 25, MissionUiArt.Paper);

        private void Footer(string label, float y = 350)
        {
            var back = _ui.Key(_body, "SosBack", label, 0, y, 161, Back);
            if (_default == null) _default = back;
        }

        private void DrawParty()
        {
            var lobby = _snapshot;
            var peer = Directory.Partner;
            if (peer == null)
            {
                var friend = Directory.Recipient;
                Header("SOS 요청 중");
                Person(friend?.DisplayName ?? "친구에게 공개", friend != null ? "초대 응답 대기 중" : "친구 참가 대기 중",
                    friend == null ? Shape.Friends : Shape.Helmet);
                Note("닫아도 요청은 유지됩니다.", 261);
                Footer("닫기");
                _ui.Key(_body, "CancelRequest", friend != null ? "초대 취소" : "공개 중지", 306, 350, 232, () => Leave(lobby));
                return;
            }
            bool leave = _page == Page.Leave;
            Header(leave ? "SOS 종료" : "SOS   2/2");
            Person(peer.DisplayName, _partnerReady ? "출격 준비 완료" : "동료 합류");
            if (leave) Note("동료와의 연결을 종료할까요?", 261);
            Footer(leave ? "취소" : "닫기");
            _ui.Key(_body, "LeaveParty", leave ? "종료" : "나가기", 306, 350, 232,
                () => { if (leave) Leave(lobby); else Go(Page.Leave); });
        }

        private void DrawList(int start)
        {
            bool pick = _page == Page.Pick;
            Header(pick ? "친구 초대" : "SOS 참가");
            int count = pick ? Directory.Friends.Count : Directory.Offers.Count;
            _revision = Revision();
            _start = Mathf.Clamp(start, 0, Math.Max(0, count - 1)) / PageSize * PageSize;
            if (count == 0) Note(pick ? "접속 중인 친구가 없습니다." : "지금은 SOS를 보낸 친구가 없습니다.");
            int rows = Math.Min(PageSize, count - _start);
            float footer = 350 + Math.Max(0, rows - 2) * 106;
            _body.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, footer + 68);
            for (int i = 0; i < rows; i++)
            {
                int index = _start + i;
                var offer = pick ? default : Directory.Offers[index];
                var person = pick ? Directory.Friends[index] : offer.Host;
                var row = _ui.Row(_body, (pick ? "SendInvite-" : "Join-") + index, 116 + i * 106,
                    offer.Invited ? Shape.Mail : Shape.Helmet, person.DisplayName,
                    pick ? "" : offer.Invited ? "받은 초대" : "친구 공개", pick ? "초대" : "참가",
                    () => { if (pick) Request(person); else { _selected = offer; Go(Page.Confirm); } });
                if (i == 0) _default = row;
            }
            Footer(pick ? "뒤로" : "닫기", footer);
            if (_start > 0) _ui.Key(_body, "Previous", "이전", 290, footer, 113, () => Go(_page, _start - PageSize));
            if (_start + rows < count) _ui.Key(_body, "Next", "다음", 425, footer, 113, () => Go(_page, _start + PageSize));
        }

        private void Leave(PlatformLobby lobby)
        {
            _session.Leave(lobby);
            Close();
        }

        private void Request(PlatformUser recipient) => Connect(() => _session.RequestAsync(recipient));

        private void Join()
        {
            if (!IsAvailable()) { Go(Page.Expired); return; }
            Connect(() => _session.JoinAsync(_selected.LobbyId));
        }

        private async void Connect(Func<Task> operation)
        {
            if (!_focused || _session.Busy || Directory.CurrentLobby != null) return;
            Go(Page.Connecting);
            await operation();
            if (_disposed || _closing) return;
            if (_session.Failure != null) Go(Page.Error);
            else if (Directory.Partner != null || Directory.CurrentLobby == null) Close();
            else Go(Page.Party);
        }

        public void Dispose()
        {
            _disposed = true;
            if (_title != null) _title.SetSosCover(0, restoreInput: true);
            Remove(_root);
            _closed();
        }
    }
}
