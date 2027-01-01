using System;
using System.Collections;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace TeamHJD.Game.Tests.EditMode
{
    /// <summary>인증 응답만 제어하고 Stage_1 조립과 화면, NGO 연결은 실제 경로를 사용한다.</summary>
    public sealed class PlatformEntryTests
    {
        private const string Armed = "TeamHJD.PlatformEntryTests.NextPlay";

        private sealed class Login : IPlatformRuntime, IPlatformLobbyService
        {
            public PlatformLobby CurrentLobby { get; set; }
            public int Invites { get; private set; }
            public event Action<string> JoinRequested { add { } remove { } }
            public Task<PlatformLobby> CreateLobbyAsync(CancellationToken cancellation)
            {
                Assert.That(CurrentLobby, Is.Null);
                CurrentLobby = new PlatformLobby("1", "test", new[] { "test" });
                return Task.FromResult(CurrentLobby);
            }
            public Task<PlatformLobby> JoinLobbyAsync(string lobbyId, CancellationToken cancellation) =>
                throw new NotSupportedException();
            public void LeaveLobby() => CurrentLobby = null;
            public void OpenInviteOverlay() => Invites++;
            private TaskCompletionSource<PlatformUser> _pending;
            public int Attempts { get; private set; }
            public string Provider => "steam";
            public uint ApplicationId => 1;
            public bool IsInitialized => CurrentUser != null;
            public PlatformUser CurrentUser { get; private set; }
            public string LastError { get; private set; }
            public void Pump() { }
            public void Dispose() => _pending?.TrySetCanceled();

            public Task<PlatformUser> SignInAsync(CancellationToken token)
            {
                Attempts++;
                _pending = new TaskCompletionSource<PlatformUser>(TaskCreationOptions.RunContinuationsAsynchronously);
                return _pending.Task;
            }

            public void Fail()
            {
                LastError = "test account unavailable";
                _pending.SetException(new InvalidOperationException(LastError));
            }

            public void Succeed()
            {
                LastError = null;
                CurrentUser = new PlatformUser(Provider, "test", "Test");
                _pending.SetResult(CurrentUser);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        private static void InjectLogin()
        {
            if (!SessionState.GetBool(Armed, false)) return;
            SessionState.EraseBool(Armed);
            AppBootstrap.NextPlayModeTestPlatform = new Login();
        }

        private static EnterPlayMode OpenScene(string scene)
        {
            EditorSceneManager.OpenScene(scene);
            SessionState.SetBool(Armed, true);
            return new EnterPlayMode();
        }

        [UnityTearDown]
        public IEnumerator Cleanup()
        {
            SessionState.EraseBool(Armed);
            if (UnityEngine.Application.isPlaying) yield return new ExitPlayMode();
        }

        private static IEnumerator WaitUntil(Func<bool> ready)
        {
            double deadline = EditorApplication.timeSinceStartup + 20;
            while (!ready() && EditorApplication.timeSinceStartup < deadline) yield return null;
            Assert.That(ready(), Is.True);
        }

        private static AppPanelView FailurePanel() =>
            Object.FindObjectsByType<AppPanelView>(FindObjectsSortMode.None)
                .Single(view => view.name == "Screen:PlatformFailure" && view.Group.interactable);

        [UnityTest]
        public IEnumerator HubPartyMenuInvitesCancelsAndKeepsAJoiningFriend()
        {
            yield return OpenScene("Assets/Scenes/Bootstrap/Startup.unity");
            var app = Object.FindAnyObjectByType<AppRoot>();
            var login = (Login)app.Platform;
            var menu = Object.FindAnyObjectByType<StartupControlsView>();
            yield return WaitUntil(() => menu.IsRevealed && menu.Start.IsInteractable());
            login.Succeed();
            menu.Start.onClick.Invoke();
            yield return WaitUntil(() => app.GameFlow.Phase == GameFlowPhase.Spaceship && !app.GameFlow.IsTransitioning);
            yield return WaitUntil(() => app.Screens.Top == null);
            Assert.That(app.Screens.ShowMenu(), Is.Not.Null);
            var panel = Object.FindObjectsByType<AppPanelView>(FindObjectsSortMode.None)
                .Single(view => view.name == "Screen:Menu");
            // 이 대역은 IPlatformLobbyService 경로다. 화면이 실제로 해당 조작을 표시한 뒤 눌러야 한다.
            // 이전 프레임의 파티를 읽은 클릭을 거부하는 게임 쪽 보호 조건은 그대로 검사한다.
            var label = panel.Secondary.GetComponentInChildren<TMPro.TMP_Text>(true);
            IEnumerator WaitForAction(string text) => WaitUntil(() => panel.Secondary.IsInteractable() &&
                panel.Secondary.gameObject.activeInHierarchy && label.text == text);

            yield return WaitForAction("친구 초대");
            panel.Secondary.onClick.Invoke();
            Assert.That(login.Invites, Is.EqualTo(1));
            yield return WaitForAction("초대 취소");
            panel.Secondary.onClick.Invoke();
            Assert.That(login.CurrentLobby, Is.Null);
            yield return WaitForAction("친구 초대");
            panel.Secondary.onClick.Invoke();
            Assert.That(login.Invites, Is.EqualTo(2));
            yield return WaitForAction("초대 취소");
            // 새 목록이 화면에 반영되기 전에 클릭해도 기존 로비만 취소할 수 있습니다.
            login.CurrentLobby = new PlatformLobby("1", "test", new[] { "test", "guest" });
            panel.Secondary.onClick.Invoke();
            Assert.That(login.CurrentLobby, Is.Not.Null);
            login.CurrentLobby = new PlatformLobby("1", "test", new[] { "test" });
            yield return null;

            // 포인터를 누르고 있는 사이에 메뉴가 2인 로비로 갱신돼도 기존 클릭으로 나가지 않습니다.
            var button = panel.Secondary.gameObject;
            var pointer = new PointerEventData(EventSystem.current) { button = PointerEventData.InputButton.Left };
            ExecuteEvents.Execute(button, pointer, ExecuteEvents.pointerDownHandler);
            login.CurrentLobby = new PlatformLobby("1", "test", new[] { "test", "guest" });
            yield return WaitForAction("로비 나가기");
            ExecuteEvents.Execute(button, pointer, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(button, pointer, ExecuteEvents.pointerClickHandler);
            Assert.That(login.CurrentLobby, Is.Not.Null);
            yield return null;
            ExecuteEvents.Execute(button, pointer, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(button, pointer, ExecuteEvents.pointerUpHandler);
            ExecuteEvents.Execute(button, pointer, ExecuteEvents.pointerClickHandler);
            Assert.That(login.CurrentLobby, Is.Null);
            yield return WaitForAction("친구 초대");
            Assert.That(app.CurrentMatchId.IsEmpty, Is.True);
            Assert.That(app.GameFlow.Phase, Is.EqualTo(GameFlowPhase.Spaceship));
        }

        [UnityTest]
        public IEnumerator OpeningSettingsWhileSigningInCancelsTheOriginalStart([Values(false, true)] bool closeBeforeLogin)
        {
            yield return OpenScene("Assets/Scenes/Bootstrap/Startup.unity");
            var app = Object.FindAnyObjectByType<AppRoot>();
            var login = (Login)app.Platform;
            var menu = Object.FindAnyObjectByType<StartupControlsView>();
            yield return WaitUntil(() => menu.IsRevealed && menu.Start.IsInteractable() && menu.Settings.IsInteractable());
            menu.Start.onClick.Invoke();
            menu.Settings.onClick.Invoke();
            Assert.That(app.Screens.Top?.Kind, Is.EqualTo(ScreenKind.Settings));
            if (closeBeforeLogin) Assert.That(app.Screens.Back(), Is.True);
            var pending = app.RetryPlatformAsync();
            login.Succeed();
            yield return WaitUntil(() => pending.IsCompleted);
            yield return null;
            Assert.That(app.GameFlow.IsTransitioning, Is.False);
            Assert.That(app.GameFlow.Phase, Is.EqualTo(GameFlowPhase.MainMenu));
            if (!closeBeforeLogin)
            {
                Assert.That(app.Screens.Top?.Kind, Is.EqualTo(ScreenKind.Settings));
                Assert.That(app.Screens.Back(), Is.True);
            }
            Assert.That(app.Screens.Top, Is.Null);
            menu.Start.onClick.Invoke();
            yield return WaitUntil(() => app.GameFlow.Phase == GameFlowPhase.Spaceship && !app.GameFlow.IsTransitioning);
            Assert.That(login.Attempts, Is.EqualTo(1));
        }

        [UnityTest]
        public IEnumerator DirectEntryWaitsForSignInAndOnlyResumesAfterExplicitSuccessfulRetry()
        {
            yield return OpenScene(AppRoot.DefaultStage1Scene);
            var app = Object.FindAnyObjectByType<AppRoot>();
            var binding = Object.FindAnyObjectByType<InitialStageNetworkBinding>();
            var login = (Login)app.Platform;
            for (int i = 0; i < 5; i++) yield return null;
            Assert.That(binding.LastFailure, Is.Empty);
            Assert.That(app.Screens.Top, Is.Null);
            Assert.That(binding.Connection.State, Is.EqualTo(NetworkConnectionState.Disconnected));

            login.Fail();
            yield return WaitUntil(() => app.Screens.Top?.Kind == ScreenKind.PlatformFailure);
            for (int i = 0; i < 120; i++) yield return null;
            Assert.That(login.Attempts, Is.EqualTo(1));
            Assert.That(binding.LastFailure, Does.Contain(login.LastError));
            Assert.That(app.CurrentMatchId.IsEmpty, Is.True);
            Assert.That(app.LocalInput.IsBlocked, Is.True);
            Assert.That(app.Screens.Back(), Is.False);
            var panel = FailurePanel();
            panel.Primary.onClick.Invoke();
            panel.Primary.onClick.Invoke();
            Assert.That(app.RetryPlatformAsync(), Is.SameAs(app.RetryPlatformAsync()));
            Assert.That(login.Attempts, Is.EqualTo(2));
            login.Fail();
            yield return WaitUntil(() => app.Screens.Top?.Kind == ScreenKind.PlatformFailure);
            Assert.That(app.Screens.Count, Is.EqualTo(1));
            Assert.That(binding.Connection.State, Is.EqualTo(NetworkConnectionState.Disconnected));

            FailurePanel().Primary.onClick.Invoke();
            login.Succeed();
            yield return WaitUntil(() => !app.CurrentMatchId.IsEmpty);
            Assert.That(login.Attempts, Is.EqualTo(3));
            Assert.That(binding.Connection.State, Is.EqualTo(NetworkConnectionState.Hosting));
            Assert.That(binding.LastFailure, Is.Empty);
            Assert.That(app.Screens.Top, Is.Null);
        }

        [UnityTest]
        public IEnumerator CancelReturnsToStartupWithoutSigningInOrStartingMatch()
        {
            yield return OpenScene(AppRoot.DefaultStage1Scene);
            var app = Object.FindAnyObjectByType<AppRoot>();
            var login = (Login)app.Platform;
            login.Fail();
            yield return WaitUntil(() => app.Screens.Top?.Kind == ScreenKind.PlatformFailure);
            FailurePanel().Secondary.onClick.Invoke();
            yield return WaitUntil(() => app.GameFlow?.Phase == GameFlowPhase.MainMenu &&
                !app.SceneTransitions.IsTransitioning && app.Screens.Top == null && !app.LocalInput.IsBlocked);
            Assert.That(login.Attempts, Is.EqualTo(1));
            Assert.That(app.CurrentMatchId.IsEmpty, Is.True);
            Assert.That(Object.FindAnyObjectByType<InitialStageNetworkBinding>(), Is.Null);

            // 메인 화면에서 다시 시작해도 플랫폼 확인 전에는 우주선으로 이동할 수 없다.
            var menu = Object.FindAnyObjectByType<StartupControlsView>();
            yield return WaitUntil(() => menu.IsRevealed && menu.Start.IsInteractable());
            menu.Start.onClick.Invoke();
            yield return WaitUntil(() => app.Screens.Top?.Kind == ScreenKind.PlatformFailure);
            Assert.That(login.Attempts, Is.EqualTo(1));
            FailurePanel().Primary.onClick.Invoke();
            login.Succeed();
            yield return WaitUntil(() => app.GameFlow.Phase == GameFlowPhase.Spaceship &&
                !app.SceneTransitions.IsTransitioning && app.Screens.Top == null);
            Assert.That(login.Attempts, Is.EqualTo(2));
        }
    }
}
