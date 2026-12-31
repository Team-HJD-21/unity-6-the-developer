using System;
using System.Threading.Tasks;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEngine;
using UnityEngine.InputSystem;
using static TeamHJD.Game.Presentation.SosControls;
using static TeamHJD.Game.Presentation.SosGlyph;

namespace TeamHJD.Game.Presentation
{
    /// <summary>메인과 우주선이 공유하는 SOS 단축 버튼과 수신 알림. 알림 수명과 실제 초대 수명은 다릅니다.</summary>
    internal sealed class SosPresenter : IDisposable
    {
        private readonly RectTransform _canvas;
        private readonly ScreenManager _screens;
        private readonly SosSession _session;
        private readonly SosControls _ui;
        private readonly Func<Task> _enterHub;
        private readonly GameAudioCue _radio;
        private ISosLobbyService Directory => _session.Directory;
        private RectTransform _dock, _toast;
        private CanvasGroup _fade;
        private SosPanel _panel;
        private StartupControlsView _title;
        private SosPanel.Page _page;
        private SosOffer _selection;
        private string _invitation, _sender, _message, _noticeLobby;
        private float _age;
        private bool _visible, _hub;
        private (string lobby, string peer, int count, bool hub, bool ready, bool partnerReady, bool busy) _last;

        public SosPresenter(RectTransform canvas, AppScreenStyle style, UiDisplaySettings display,
            ScreenManager screens, SosSession session, Func<Task> enterHub)
        {
            _canvas = canvas;
            _screens = screens;
            _session = session;
            _enterHub = enterHub;
            _ui = new SosControls(style.MenuPrefab, display);
            _radio = Resources.Load<GameAudioCue>("Core/SosRadio");
            _session.Notice += Receive;
        }

        public void Render(bool visible, bool hub, StartupControlsView title)
        {
            _hub = hub;
            _title = title;
            _visible = visible && _screens.Top == null;
            if (_panel != null && _screens.Top?.Kind == ScreenKind.Sos) _panel.Refresh();
            if (_visible)
            {
                var state = (Directory.CurrentLobby?.LobbyId, Directory.Partner?.PlatformId, Directory.Offers.Count,
                    hub, _session.Ready, Directory.PartnerReady, _session.Busy);
                if (_dock == null || _last != state)
                {
                    _last = state;
                    DrawDock();
                }
                UpdateToast();
            }
            if (_dock != null) _dock.gameObject.SetActive(_visible);
            if (_toast != null) _toast.gameObject.SetActive(_visible);
        }

        private void DrawDock()
        {
            Remove(_dock);
            // 우주선의 I 상태 버튼과 메인 메뉴의 버전 문자열 위에 한 줄을 확보합니다.
            _dock = Box(_canvas, "SOS Dock", _hub ? 42 : 60, _hub ? -182 : -150, 650, 70);
            _dock.anchorMin = _dock.anchorMax = Vector2.zero;
            var lobby = Directory.CurrentLobby;
            if (_session.Busy)
            {
                _ui.Text(_dock, "SOS 연결 중", 0, 0, 280, 64, 26, MissionUiArt.Power);
                return;
            }
            if (lobby == null)
            {
                var host = _ui.Key(_dock, "SosRequest", "     SOS 요청", 0, 0, 209, Open);
                _ui.Icon(host.transform, Shape.Radio, 16, 13, 40);
                int count = Directory.Offers.Count;
                var guest = _ui.Key(_dock, "SosList", count > 0 ? $"     SOS 참가   {count}" : "     SOS 참가",
                    222, 0, 234, () => Show(SosPanel.Page.List));
                _ui.Icon(guest.transform, count > 0 ? Shape.Mail : Shape.Friends, 15, 13, 40);
                return;
            }
            if (Directory.Partner == null)
            {
                var pending = _ui.Key(_dock, "SosPending", "     SOS 요청 중   1/2", 0, 0, 313, Open);
                _ui.Icon(pending.transform, Shape.Radio, 17, 12, 42);
                return;
            }
            var crew = _ui.Key(_dock, "SosCrew", "", 0, 0, 354, Open);
            _ui.Icon(crew.transform, Shape.Helmet, 15, 11, 44);
            _ui.Text(crew.transform, Directory.Partner.DisplayName, 70, 9, 200, 48, 26, MissionUiArt.Paper);
            _ui.Text(crew.transform, "2/2", 280, 9, 65, 48, 24,
                Directory.PartnerReady ? new Color32(144, 222, 212, 255) : MissionUiArt.Power);
            bool ready = _session.Ready;
            if (_hub)
                _ui.Key(_dock, "SosReady", ready ? "준비 취소" : "출격", 367, 0, 195,
                    () => _session.SetReady(lobby, !ready), !ready);
            else _ui.Key(_dock, "EnterHub", "우주선으로", 367, 0, 195, EnterHub, true);
        }

        private async void EnterHub()
        {
            if (!_visible || _screens.Top != null || Directory.Partner == null) return;
            try { await _enterHub(); }
            catch (Exception e)
            {
                Debug.LogException(e);
                _session.Report("우주선에 입장할 수 없습니다.");
            }
        }

        private void Receive(string sender, string message, string invitation)
        {
            Dismiss();
            _sender = sender;
            _message = message;
            _invitation = invitation;
            _noticeLobby = Directory.CurrentLobby?.LobbyId;
            _age = 0;
        }

        private void UpdateToast()
        {
            if (_message == null) return;
            if (_noticeLobby != Directory.CurrentLobby?.LobbyId || _invitation != null && !TryFindOffer(out _))
            {
                Dismiss();
                return;
            }
            if (_toast == null)
            {
                _toast = Box(_canvas, "SOS Toast", -42, 42, 536, 92);
                _toast.anchorMax = _toast.anchorMin = _toast.pivot = Vector2.one;
                _fade = _toast.gameObject.AddComponent<CanvasGroup>();
                var symbol = _invitation != null ? Shape.Mail : Directory.Partner != null ? Shape.Link : Shape.Radio;
                var row = _ui.Row(_toast, "SosNotice", 0, symbol,
                    _sender, _message, _invitation != null ? "확인" : Directory.CurrentLobby == null ? "닫기" : "보기", Read, Dismiss);
                if (_radio != null) GameAudioManager.Play(_radio, row);
            }
            // 커서가 수신 위치에 있더라도 알림은 끝까지 나타나야 합니다.
            if (_age < .18f || Mouse.current == null ||
                !RectTransformUtility.RectangleContainsScreenPoint(_toast, Mouse.current.position.ReadValue()))
                _age += Time.unscaledDeltaTime;
            float enter = Mathf.Clamp01(_age / .18f);
            _fade.alpha = Mathf.Min(enter, Mathf.Clamp01((7 - _age) / .32f));
            if (_ui.Motion) _toast.anchoredPosition = new Vector2(-42 + 48 * (1 - enter) * (1 - enter), -42);
            if (_age >= 7) Dismiss();
        }

        private bool TryFindOffer(out SosOffer offer)
        {
            foreach (var item in Directory.Offers)
                if (item.LobbyId == _invitation) { offer = item; return true; }
            offer = default;
            return false;
        }

        private void Read()
        {
            if (_invitation == null && Directory.CurrentLobby == null) { Dismiss(); return; }
            if (_invitation == null) Open();
            else if (TryFindOffer(out var offer)) Show(SosPanel.Page.Confirm, offer);
            else Show(SosPanel.Page.Expired);
            Dismiss();
        }

        private void Dismiss()
        {
            Remove(_toast);
            _toast = null;
            _message = _invitation = null;
        }

        public void Open() => Show(Directory.CurrentLobby == null ? SosPanel.Page.Home : SosPanel.Page.Party);

        private void Show(SosPanel.Page page, SosOffer selection = default)
        {
            if (_screens.Top != null || _session.Busy) return;
            _selection = selection;
            _page = page;
            if (_screens.ShowSos() != null && _dock != null) _dock.gameObject.SetActive(false);
        }

        public IScreenPresenter CreatePanel(Action closed) =>
            _panel = new SosPanel(_canvas, _ui, _session, _hub, _title, _page, _selection,
                () => _screens.Back(), () => { _panel = null; closed(); });

        public void Back() => _panel?.Back();

        public void Clear()
        {
            Dismiss();
            if (_screens.Top?.Kind == ScreenKind.Sos) _screens.Back();
            Remove(_dock);
            _dock = null;
        }

        public void Dispose()
        {
            _session.Notice -= Receive;
            Dismiss();
            Remove(_dock);
        }
    }
}
