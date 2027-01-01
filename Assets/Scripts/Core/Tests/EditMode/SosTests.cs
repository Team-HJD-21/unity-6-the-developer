using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TeamHJD.Game.Tests.EditMode
{
    public sealed class SosTests
    {
        private const string Armed = "TeamHJD.SOS.Test";
        private sealed class Platform : ISosLobbyService, IPlatformRuntime
        {
            public string Provider => "steam";
            public uint ApplicationId => 1;
            public bool IsInitialized => true;
            public string LastError => null;
            public PlatformUser CurrentUser { get; } = new("steam", "1", "노바");
            public PlatformUser Recipient { get; private set; }
            public PlatformUser Partner { get; private set; }
            public bool PartnerReady { get; set; }
            public bool Ready;
            public TaskCompletionSource<PlatformLobby> Pending;
            public PlatformLobby CurrentLobby { get; private set; }
            public IReadOnlyList<PlatformUser> Friends { get; } = new[]
            {
                new PlatformUser("steam", "2", "유성"),
                new PlatformUser("steam", "3", "Sparrow"),
                new PlatformUser("steam", "4", "Orbit")
            };
            public List<SosOffer> Incoming { get; } = new();
            public IReadOnlyList<SosOffer> Offers => Incoming;
            public event Action<string> JoinRequested { add { } remove { } }
            public event Action<SosOffer> Invited;
            public void Pump() { }
            public void Dispose() { }
            public void RefreshDirectory() { }
            public void OpenInviteOverlay() => Assert.Fail("게임 내 초대에서 오버레이를 열면 안 됩니다.");
            public void SetReady(bool ready) => Ready = ready;
            public Task<PlatformUser> SignInAsync(CancellationToken token) => Task.FromResult(CurrentUser);
            public Task<PlatformLobby> CreateLobbyAsync(CancellationToken token) =>
                Task.FromResult(CurrentLobby = new PlatformLobby("11", "1", new[] { "1" }));
            public Task RequestAsync(PlatformUser recipient, CancellationToken token)
            {
                Recipient = recipient;
                return CreateLobbyAsync(token);
            }
            public void Invite()
            {
                var offer = new SosOffer("22", Friends[0], true);
                Incoming.Insert(0, offer);
                Invited?.Invoke(offer);
            }
            public Task<PlatformLobby> JoinLobbyAsync(string id, CancellationToken token)
            {
                if (Pending != null) return Pending.Task;
                Partner = Incoming.Single(o => o.LobbyId == id).Host;
                Incoming.Clear();
                CurrentLobby = new PlatformLobby(id, Partner.PlatformId, new[] { Partner.PlatformId, "1" });
                return Task.FromResult(CurrentLobby);
            }
            public void Accept()
            {
                Partner = Friends[0];
                CurrentLobby = new PlatformLobby("11", "1", new[] { "1", "2" });
            }
            public void LeaveLobby()
            {
                CurrentLobby = null;
                Ready = PartnerReady = false;
                Recipient = Partner = null;
            }
        }

        [Test]
        public async Task LateCompletionAfterCancelDoesNotLeaveAnUnwantedLobby()
        {
            var platform = new Platform { Pending = new TaskCompletionSource<PlatformLobby>() };
            using var session = new SosSession(platform);
            var joining = session.JoinAsync("11");
            Assert.That(session.Busy, Is.True);
            await session.RequestAsync(null);
            Assert.That(platform.CurrentLobby, Is.Null);
            session.Cancel();
            platform.Accept();
            platform.Pending.SetResult(platform.CurrentLobby);
            await joining;
            Assert.That(platform.CurrentLobby, Is.Null);
            Assert.That(session.Busy, Is.False);
        }

        [Test]
        public async Task WaitingForPeerDoesNotStartDepartureOrCancelTheNewPair()
        {
            var platform = new Platform();
            using var session = new SosSession(platform);
            await session.RequestAsync(null);
            var waiting = platform.CurrentLobby;
            platform.Accept();
            session.Tick(1);
            Assert.That(session.Leave(waiting), Is.False);
            session.SetReady(waiting, true);
            Assert.That(platform.Ready, Is.False);
            session.SetReady(platform.CurrentLobby, true);
            Assert.That(session.CanDepart, Is.False);
            platform.PartnerReady = true;
            session.Tick(2);
            Assert.That(session.CanDepart, Is.True);
            platform.LeaveLobby();
            session.Tick(3);
            Assert.That(session.CanDepart || session.Ready, Is.False);
        }

        private sealed class TestScreen : IScreenPresenter
        {
            public void SetFocused(bool focused) { }
            public void Dispose() { }
        }

        [TestCase(ScreenKind.Menu)]
        [TestCase(ScreenKind.Settings)]
        [TestCase(ScreenKind.MainMenuConfirmation)]
        [TestCase(ScreenKind.Sos)]
        public void JointDepartureReleasesMenuInputOnlyAfterBothPlayersAgree(ScreenKind kind)
        {
            var platform = new Platform();
            using var session = new SosSession(platform);
            using var input = new InputLockService();
            using var screens = new ScreenManager(input);
            screens.SetPresenterFactory(_ => new TestScreen());
            platform.Accept();
            session.Tick(1);
            Assert.That(session.TryReadyFromDoor(platform.CurrentLobby), Is.True);
            if (kind == ScreenKind.Sos) screens.ShowSos();
            else screens.ShowMenu();
            if (kind == ScreenKind.Settings) screens.ShowSettings();
            if (kind == ScreenKind.MainMenuConfirmation) screens.ShowMainMenuConfirmation();
            Assert.That(AppRoot.TryPrepareSosDeparture(session, screens), Is.False);
            Assert.That(screens.Top.Kind, Is.EqualTo(kind));
            Assert.That(input.IsBlocked, Is.True);
            platform.PartnerReady = true;
            session.Tick(2);
            Assert.That(AppRoot.TryPrepareSosDeparture(session, screens), Is.True);
            Assert.That(screens.Count, Is.Zero);
            Assert.That(input.IsBlocked, Is.False);
            screens.ShowLoading();
            Assert.That(AppRoot.TryPrepareSosDeparture(session, screens), Is.False);
            Assert.That(screens.Top.Kind, Is.EqualTo(ScreenKind.Loading));
        }

        [Test]
        public void DoorConfirmationCannotSwitchBetweenSoloAndCoop()
        {
            var platform = new Platform();
            using var session = new SosSession(platform);
            int warnings = 0;
            session.Notice += (_, message, _) => { if (message.Contains("파티가 변경")) warnings++; };
            Assert.That(session.TryReadyFromDoor(null), Is.False);
            platform.Accept();
            Assert.That(session.TryReadyFromDoor(null), Is.True);
            Assert.That(platform.Ready, Is.False);
            var displayed = platform.CurrentLobby;
            platform.LeaveLobby();
            Assert.That(session.TryReadyFromDoor(displayed), Is.True, "동료가 떠난 확인으로 혼자 출격하지 않습니다.");
            Assert.That(platform.Ready, Is.False);
            Assert.That(warnings, Is.EqualTo(2));
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        private static void Inject()
        {
            if (!SessionState.GetBool(Armed, false)) return;
            SessionState.EraseBool(Armed);
            AppBootstrap.NextPlayModeTestPlatform = new Platform();
        }

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            SessionState.EraseBool(Armed);
            if (UnityEngine.Application.isPlaying) yield return new ExitPlayMode();
        }

        private static IEnumerator WaitFor(Func<bool> check, string description)
        {
            double deadline = EditorApplication.timeSinceStartup + 24;
            while (!check() && EditorApplication.timeSinceStartup < deadline) yield return null;
            Assert.That(check(), Is.True, description);
        }

        private static Button Find(string name) => Object.FindObjectsByType<Button>(FindObjectsSortMode.None)
            .FirstOrDefault(b => b.name == name && b.isActiveAndEnabled && b.IsInteractable());

        private static bool CanRender => SystemInfo.graphicsDeviceType != UnityEngine.Rendering.GraphicsDeviceType.Null;

        private static IEnumerator Click(string name)
        {
            // 새 페이지의 캔버스와 Raycaster가 등록된 첫 표시 프레임을 기다립니다.
            yield return null;
            yield return WaitFor(() => Find(name) != null, name + " 버튼 활성화");
            var button = Find(name);
            Assert.That(button != null, Is.True, name);
            Canvas.ForceUpdateCanvases();
            // 일괄 실행에서는 Game View가 자동으로 그려지지 않아 새 Graphic.depth가 -1로 남습니다.
            if (CanRender && UnityEngine.Application.isBatchMode && button.image.depth < 0 && Camera.main != null)
                Bootstrap.SceneComposition.LocalFieldPair.CaptureField(null);
            var rect = (RectTransform)button.transform;
            var point = new PointerEventData(EventSystem.current)
                { position = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center)) };
            Assert.That(new Rect(0, 0, Screen.width, Screen.height).Contains(point.position), Is.True, name);
            // -nographics에서는 화면 깊이가 없어 입력 결과만 검증합니다. 그래픽 실행에서는 가림까지 검사합니다.
            if (CanRender)
            {
                var hits = new List<RaycastResult>();
                EventSystem.current.RaycastAll(point, hits);
                Assert.That(hits.Count, Is.Positive, name);
                Assert.That(hits[0].gameObject.GetComponentInParent<Button>(), Is.EqualTo(button),
                    $"{name} {point.position} depth={button.image.depth} / " +
                    string.Join(", ", hits.Select(h => $"{h.gameObject.name} in {h.gameObject.transform.root.name} order={h.sortingOrder}")));
            }
            ExecuteEvents.Execute(button.gameObject, point, ExecuteEvents.pointerClickHandler);
        }

        private static IEnumerator Capture(string name, bool settled = true)
        {
            if (!CanRender || !Environment.GetCommandLineArgs().Contains("-sos-captures")) yield break;
            if (settled) yield return new WaitForSecondsRealtime(.45f);
            Bootstrap.SceneComposition.LocalFieldPair.CaptureField(System.IO.Path.GetFullPath("Logs/sos-" + name + ".png"), 1920, 1080);
            yield return null;
            yield return null;
        }

        [UnityTest]
        public IEnumerator MainToSpaceshipUsesOneLobbyForBothRoutes()
        {
            EditorSceneManager.OpenScene("Assets/Scenes/Bootstrap/Startup.unity");
            SessionState.SetBool(Armed, true);
            yield return new EnterPlayMode();
            var app = Object.FindAnyObjectByType<AppRoot>();
            var menu = Object.FindAnyObjectByType<StartupControlsView>();
            var platform = (Platform)app.Platform;
            app.DisplaySettings.ReduceHudMotion = false;
            yield return WaitFor(() => menu.IsRevealed && Find("SosRequest") != null, "메인 SOS 표시");
            yield return Capture("main");
            yield return Click("SosRequest");
            Assert.That(app.LocalInput.IsBlocked, Is.True);
            Assert.That(menu.Group.interactable || menu.Group.blocksRaycasts, Is.False, "메인 전환 중 입력 차단");
            yield return WaitFor(() => Find("InviteFriend") != null, "타이틀 전환");
            Assert.That(menu.Group.alpha, Is.Zero);
            Assert.That(menu.Group.interactable || menu.Group.blocksRaycasts, Is.False);
            Assert.That(menu.IntroLogo.GetComponent<CanvasGroup>().alpha, Is.Zero);
            var version = GameObject.Find("Version").GetComponent<CanvasGroup>();
            Assert.That(version.alpha, Is.Zero);
            Assert.That(GameObject.Find("Radio console"), Is.Null);
            yield return Capture("host");
            yield return Click("InviteFriend");
            yield return Capture("friends");
            yield return Click("SendInvite-0");
            Assert.That(platform.Recipient, Is.EqualTo(platform.Friends[0]));
            yield return Capture("waiting");
            yield return Click("SosBack");
            yield return null;
            yield return WaitFor(() => Find("SosPending") != null, "초대 유지");
            Assert.That(menu.Group.alpha, Is.EqualTo(1));
            Assert.That(menu.Group.interactable && menu.Group.blocksRaycasts, Is.True);
            Assert.That(menu.IntroLogo.GetComponent<CanvasGroup>().alpha, Is.EqualTo(1));
            Assert.That(version.alpha, Is.EqualTo(1));
            yield return Capture("main-return");
            yield return Click("SosPending");
            yield return Click("CancelRequest");
            Assert.That(platform.CurrentLobby, Is.Null);
            yield return WaitFor(() => Find("SosRequest") != null, "요청 취소");
            yield return Click("SosRequest");
            yield return Click("OpenFriends");
            Assert.That(platform.Recipient, Is.Null);
            Assert.That(platform.CurrentLobby, Is.Not.Null);
            yield return Capture("public");
            yield return Click("CancelRequest");
            yield return WaitFor(() => Find("SosRequest") != null, "공개 중지");
            platform.Incoming.Add(new SosOffer("33", platform.Friends[1], false));
            yield return null;
            Assert.That(Find("SosNotice"), Is.Null);
            platform.Invite();
            yield return WaitFor(() => Find("SosNotice") != null, "초대 알림");
            yield return Capture("notice");
            yield return Click("SosNotice");
            yield return Capture("confirm");
            yield return Click("SosBack");
            yield return WaitFor(() => Find("SosList") != null, "나중에");
            yield return Click("SosList");
            yield return Capture("offers");
            yield return Click("Join-0");
            platform.Incoming.RemoveAt(0);
            yield return null;
            yield return WaitFor(() => Find("ConfirmJoin") == null, "취소된 초대");
            yield return Click("SosBack");
            yield return WaitFor(() => Find("SosList") != null, "초대 마감");
            yield return Click("SosList");
            yield return Click("Join-0");
            yield return Click("ConfirmJoin");
            yield return WaitFor(() => Find("EnterHub") != null, "공개 참가");
            Assert.That(app.LocalInput.IsBlocked, Is.False);
            Assert.That(platform.CurrentLobby.LobbyId, Is.EqualTo("33"));
            yield return Capture("paired");
            yield return Click("EnterHub");
            yield return WaitFor(() => app.GameFlow.Phase == GameFlowPhase.Spaceship && Find("SosReady") != null, "우주선 SOS");
            yield return Capture("hub");
            var depart = Find("SosReady");
            yield return Click("SosReady");
            Assert.That(platform.Ready, Is.True);
            // 출격과 취소는 같은 이름을 사용합니다. 캡처를 생략한 실행에서도 이전 출격 버튼을 두 번 누르지 않습니다.
            yield return WaitFor(() => Find("SosReady") is Button cancel && cancel != depart, "준비 취소 버튼으로 교체");
            yield return Capture("ready");
            yield return Click("SosReady");
            Assert.That(platform.Ready, Is.False);
            yield return Click("SosCrew");
            yield return Click("LeaveParty");
            yield return Click("LeaveParty");
            Assert.That(platform.CurrentLobby, Is.Null);
            yield return WaitFor(() => Find("SosList") != null, "우주선에서 다시 모집");
            platform.Invite();
            yield return WaitFor(() => Find("DismissSos") != null, "알림 닫기");
            yield return Capture("hub-notice");
            yield return Click("DismissSos");
            Assert.That(platform.Offers.Count, Is.EqualTo(1));
            yield return Click("SosList");
            yield return WaitFor(() => Find("Join-0") != null, "우주선 참가 목록");
            yield return Capture("hub-offers");
            yield return Click("Join-0");
            yield return Click("ConfirmJoin");
            yield return WaitFor(() => Find("SosReady") != null, "직접 초대로 참가");
            Assert.That(platform.CurrentLobby.LobbyId, Is.EqualTo("22"));
            platform.LeaveLobby();
            yield return WaitFor(() => Find("SosRequest") != null, "동료 이탈");
            yield return Capture("hub-idle");
            yield return Click("SosRequest");
            var console = (RectTransform)GameObject.Find("Radio console").transform.parent;
            Assert.That(app.LocalInput.IsBlocked, Is.True);
            Assert.That(console.anchoredPosition.x, Is.LessThan(0));
            yield return new WaitForSecondsRealtime(.055f);
            yield return Capture("hub-opening", false);
            yield return WaitFor(() => Find("InviteFriend") != null, "우주선 통신 패널 진입");
            Assert.That(console.anchoredPosition.x, Is.GreaterThan(0));
            yield return Capture("hub-host");
            yield return Click("InviteFriend");
            yield return Capture("hub-friends");
            yield return Click("SosBack");
            yield return Click("SosBack");
            yield return WaitFor(() => Find("SosRequest") != null, "우주선 통신 패널 닫기");
            Assert.That(app.LocalInput.IsBlocked, Is.False);
            Assert.That(GameObject.Find("Radio console"), Is.Null);
            app.DisplaySettings.ReduceHudMotion = true;
            yield return Click("SosRequest");
            Assert.That(Find("OpenFriends"), Is.Not.Null, "모션 감소는 이동 없이 즉시 입력 가능");
            yield return Click("OpenFriends");
            yield return Capture("hub-public");
            platform.Accept();
            yield return WaitFor(() => Find("SosReady") != null, "공개 요청자도 합류 시 대기 종료");
            Assert.That(app.Screens.Top, Is.Null);
            Assert.That(app.LocalInput.IsBlocked, Is.False);
        }
    }
}
