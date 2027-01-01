// 첫 출격은 GameFlow에 전달합니다. 진행 중 방문은 같은 매치와 플레이어를 유지합니다.
using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using TeamHJD.Game.Application;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.SceneManagement;
namespace TeamHJD.Game.Bootstrap
{
    internal sealed class SpaceshipTravelService : ISpaceshipTravel
    {
        private readonly AppRoot _app;
        private Transform _visitor;
        private Vector3 _returnPosition;
        private string _loadedVisitScene;

        public bool IsTransitioning { get; private set; }
        internal bool IsLaunchingMission { get; private set; }

        public SpaceshipTravelService(AppRoot app) => _app = app;

        public async Task EnterAsync(Transform player, Collider2D entrance)
        {
            RequireIdle(player);
            var presence = player.GetComponent<PlayerMatchPresence>();
            var config = _app.NetworkMatches?.Descriptor?.Config ?? _app.CurrentMatchConfig;
            bool running = _app.IsCurrentMatchRunning || _app.NetworkMatches?.IsGameplayRunning == true;
            if (!running || config == null || config.Players.Count != 1 || presence == null ||
                !presence.CanReport || presence.Location != MatchPlayerLocation.Field)
            {
                GameAlerts.Show("우주선 방문은 정상 진행 중인 1인 출격에서 가능합니다.",
                    AlertTone.Info, "spaceship/visit-unavailable");
                return;
            }
            if (entrance == null || entrance.gameObject.scene != player.gameObject.scene ||
                _visitor != null || _app.LocalInput.IsBlocked) return;

            string hub = _app.GameFlow?.Routes.SpaceshipScene ?? AppRoot.DefaultHubScene;
            var scenes = _app.Services.SceneFlow;
            bool ownsScene = !scenes.IsLoaded(hub);
            Vector3 from = player.position;
            Vector3 returnPosition = GetReturnPosition(entrance, player);
            var lifetime = _app.destroyCancellationToken;
            using var input = _app.LocalInput.Acquire("SpaceshipTravel");
            IsTransitioning = true;
            try
            {
                await _app.FadeSpaceshipTravelAsync(async () =>
                {
                    try
                    {
                        await scenes.LoadAsync(hub, lifetime);
                        if (player == null || !presence.CanReport)
                        {
                            if (ownsScene) await scenes.UnloadAsync(hub, lifetime);
                            return;
                        }
                        var settings = Resources.Load<SpaceshipHubSettings>(SpaceshipHubSettings.ResourceKey);
                        var arrival = SceneManager.GetSceneByPath(hub).GetRootGameObjects()
                            .SelectMany(root => root.GetComponentsInChildren<Transform>(true))
                            .Single(marker => settings != null && marker.name == settings.spawnMarker);
                        MoveActor(player, arrival.position);
                        presence.Report(MatchPlayerLocation.Spaceship);
                        player.GetComponent<IPlayerTurretRecall>()?.RecallForSceneTravel();
                        _returnPosition = returnPosition;
                        _visitor = player;
                        _loadedVisitScene = ownsScene ? hub : null;
                    }
                    catch when (!lifetime.IsCancellationRequested)
                    {
                        if (player != null) MoveActor(player, from);
                        if (presence != null && presence.CanReport) presence.TryReportLocation(MatchPlayerLocation.Field);
                        if (ownsScene && scenes.IsLoaded(hub)) await scenes.UnloadAsync(hub, lifetime);
                        throw;
                    }
                });
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            finally { IsTransitioning = false; }
        }

        public async Task ExitAsync(Transform player, string fieldScene)
        {
            RequireIdle(player);
            if (player == _visitor)
            {
                await LeaveVisitAsync(player);
                return;
            }
            if (!_app.CurrentMatchId.IsEmpty || _app.NetworkMatches?.Descriptor != null)
                throw new InvalidOperationException("이미 출격한 Match에서 우주선 임시 방문 복귀를 실행할 수 없습니다.");
            if (_app.GameFlow == null) throw new InvalidOperationException("Startup에서 구성한 게임 진입 경로가 필요합니다.");
            string key = ResolveScene(fieldScene);
            // 준비 완료 후 확인창을 다시 열면 상대가 준비해도 전환 대기가 끝나지 않습니다.
            if (_app.IsSosReady) return;
            var displayedParty = _app.SosDoorParty;
            var lifetime = _app.destroyCancellationToken;
            IsTransitioning = true;
            try
            {
                if (!await _app.Screens.ConfirmDepartureAsync() || lifetime.IsCancellationRequested || player == null ||
                    _app.GameFlow.Phase != GameFlowPhase.Spaceship) return;
                if (_app.TryReadyFromDoor(displayedParty)) return;
                using var input = _app.LocalInput.Acquire("SpaceshipTravel");
                // 상대방의 확인을 기다리는 동안에는 우주선 화면을 유지합니다.
                IsLaunchingMission = true;
                try { await _app.LaunchFromHubAsync(key, lifetime, fade: true); }
                finally { IsLaunchingMission = false; }
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            finally { IsTransitioning = false; }
        }

        private async Task LeaveVisitAsync(Transform player)
        {
            var presence = player.GetComponent<PlayerMatchPresence>();
            if (presence == null || !presence.CanReport || presence.Location != MatchPlayerLocation.Spaceship) return;
            var lifetime = _app.destroyCancellationToken;
            using var input = _app.LocalInput.Acquire("SpaceshipTravel");
            IsTransitioning = true;
            try
            {
                await _app.FadeSpaceshipTravelAsync(async () =>
                {
                    MoveActor(player, _returnPosition);
                    presence.Report(MatchPlayerLocation.Field);
                    _visitor = null;
                    var loaded = _loadedVisitScene;
                    _loadedVisitScene = null;
                    if (loaded != null) await _app.Services.SceneFlow.UnloadAsync(loaded, lifetime);
                });
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            finally { IsTransitioning = false; }
        }

        private static Vector3 GetReturnPosition(Collider2D entrance, Transform player)
        {
            var bounds = entrance.bounds;
            float playerTop = 0;
            foreach (var body in player.GetComponentsInChildren<Collider2D>())
                if (body.enabled && !body.isTrigger)
                    playerTop = Mathf.Max(playerTop, body.bounds.max.y - player.position.y);
            return new Vector3(bounds.center.x, bounds.min.y - playerTop - .5f, player.position.z);
        }

        private static void MoveActor(Transform player, Vector3 position)
        {
            if (player.TryGetComponent<Rigidbody2D>(out var body))
            {
                body.linearVelocity = Vector2.zero;
                body.angularVelocity = 0;
                body.position = position;
            }
            player.position = position;
            Physics2D.SyncTransforms();
            foreach (var follow in UnityEngine.Object.FindObjectsByType<MatchCameraFollow>(FindObjectsSortMode.None))
                if (follow.Target == player) follow.SnapToTarget();
        }

        private void RequireIdle(Transform player)
        {
            if (player == null) throw new ArgumentNullException(nameof(player));
            if (IsTransitioning || _app.GameFlow?.IsTransitioning == true || _app.SceneTransitions.IsTransitioning)
                throw new InvalidOperationException("이미 Scene 이동 중입니다.");
        }

        private static string ResolveScene(string name)
        {
            string found = null;
            for (int i = 0; i < SceneManager.sceneCountInBuildSettings; i++)
            {
                string path = SceneUtility.GetScenePathByBuildIndex(i);
                if (path != name && Path.GetFileNameWithoutExtension(path) != name) continue;
                if (found != null) throw new InvalidOperationException("중복 Scene 이름입니다. 전체 경로를 사용하세요: " + name);
                found = path;
            }
            return found ?? throw new InvalidOperationException("Build Settings에 Scene이 없습니다: " + name);
        }

    }
}
