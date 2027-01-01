// 정책 소유자가 명시적으로 요청한 Boss Scene 준비와 실패 원복을 조율하는 연결 API입니다.
// 콘텐츠 준비는 지정 driver가 맡고 Core는 현재 Match/도착 명단/실제 Scene 개체·사망 원본을 확인합니다.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEngine;
using UnityEngine.SceneManagement;
using EntityId = TeamHJD.Game.Domain.EntityId;
using Scene = UnityEngine.SceneManagement.Scene;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    public sealed partial class InitialStageCompositionRoot
    {
        [Tooltip("같은 Stage의 IFinalBattleSceneDriver 구현. 실제 Boss Scene 경로·보스·도착·연출을 제공해야 합니다.")]
        [SerializeField] private MonoBehaviour _finalBattleSceneDriver;
        [SerializeField, Min(1)] private float _finalBattlePreparationTimeout = 120;
        private Task _finalBattleFlow;
        private FinalSceneOperation _finalSceneOperation;
        // 비동기 완료가 늦게 도착해도 다음 Match의 필드/객체 목록을 정리하지 않도록 시도별 실제 참조를 보존합니다.
        private sealed class FinalSceneOperation
        {
            public AppRoot App;
            public IFinalBattleSceneDriver Driver;
            public IFinalBattleBossSource Attempt;
            public NetworkBossParty NetworkParty;
            public readonly Dictionary<PlayerId, FinalBattleActorSnapshot> Actors = new();
            public IReadOnlyDictionary<PlayerId, GameObject> Party => Actors.ToDictionary(p => p.Key, p => p.Value.Actor);
            public bool TransactionStarted, OwnsScene;
            public Scene Scene;
            public readonly List<IEnemyCombatSource> CombatSources = new();
        }
        public IReadOnlyDictionary<PlayerId, GameObject> AuthorityActors => _fieldScope?.CaptureActors();

        // 인원 순서는 이름 정렬과 무관합니다. Host와 각 Client가 같은 출격 슬롯을 씁니다.
        internal IEnumerable<KeyValuePair<PlayerId, GameObject>> FinalBattleParty =>
            _matchSession.Config.Players.Select(p => new KeyValuePair<PlayerId, GameObject>(
                p.PlayerId, _finalSceneOperation.Actors[p.PlayerId].Actor));

        // 이동 중에는 기존 도착 검증과 복귀를 먼저 끝낸 뒤 인계합니다.
        internal bool DeferGuestHandoff => IsRecovering || FinalBattleFlowBusy ||
            BossBattlePhase is StageBossBattlePhase.Preparing or StageBossBattlePhase.Intro or
                StageBossBattlePhase.Victory or StageBossBattlePhase.Returning;

        internal bool IsCurrentBossActor(PlayerId player, GameObject actor) =>
            BossBattlePhase == StageBossBattlePhase.Battle && _finalSceneOperation != null &&
            _finalSceneOperation.Scene.isLoaded && actor != null && actor.scene == _finalSceneOperation.Scene &&
            _finalSceneOperation.Actors.TryGetValue(player, out var snapshot) && snapshot.Actor == actor;

        internal void HandOffBossSlot(PlayerId player, GameObject previous, GameObject ally, Action activate)
        {
            if (previous.scene == gameObject.scene && _finalSceneOperation == null)
            {
                activate();
                return;
            }
            if (!IsCurrentBossActor(player, previous) || ally == null || ally.scene != previous.scene)
                throw new InvalidOperationException("현재 보스방의 참가자만 같은 슬롯의 Ally로 교체할 수 있습니다.");
            var slot = _finalSceneOperation.Actors[player];
            slot.HandOffTo(ally);
            try { activate(); }
            catch
            {
                // 기존 게스트의 권위 등록을 복구할 수 있도록 보스방 슬롯도 함께 되돌립니다.
                slot.HandOffTo(previous);
                throw;
            }
        }
        public bool FinalBattleFlowBusy => _finalBattleFlow != null && !_finalBattleFlow.IsCompleted;
        private bool AllowsFieldCheckpointWorld => _finalSceneOperation?.TransactionStarted != true && _finalBossTransition?.IsPrepared != true;

        /// <summary>Host의 진행 소유자가 호출합니다. Stage1은100% 입장 흐름에서 호출하고 다른 Scene은 명시적으로 연결합니다.</summary>
        /// <remarks>실제 Scene·도착·보스 준비를 기다립니다. 전장 저장 후 Scene을 열고, Stage1의 HUD 완료는 상위 보스 진행이 책임집니다.</remarks>
        public Task EnterFinalBattleSceneAsync(MatchId match, CancellationToken cancellation = default)
        {
            cancellation.ThrowIfCancellationRequested();
            if (match != _ownedMatchId || !CanPrepareFinalBattle())
                throw new InvalidOperationException("현재 Host의 준비된 Stage에서만 명시적으로 요청할 수 있습니다.");
            if (FinalBattleFlowBusy || FinalBossTransitionPending)
                throw new InvalidOperationException("최종 Scene 준비가 이미 진행 중입니다.");
            FinalBossTransitionError = null;
            _finalBattleFlow = RunFinalBattleSceneAsync(cancellation);
            return _finalBattleFlow;
        }

        private async Task RunFinalBattleSceneAsync(CancellationToken cancellation)
        {
            var app = _matchHost as AppRoot;
            var match = _ownedMatchId;
            try
            {
                if (app == null || _finalBattleSceneDriver == null || !_finalBattleSceneDriver.isActiveAndEnabled ||
                    _finalBattleSceneDriver.gameObject.scene != gameObject.scene || !(_finalBattleSceneDriver is IFinalBattleSceneDriver driver))
                    throw new InvalidOperationException("실제 IFinalBattleSceneDriver가 지정되지 않았습니다.");
                string path = driver.ScenePath;
                if (path == gameObject.scene.path || !app.Services.SceneFlow.CanLoad(path))
                    throw new InvalidOperationException("실제 Boss Scene 경로를 Build Settings에 등록해야 합니다.");
                if (_finalSceneOperation != null) await ReleaseFinalBattleSceneAsync(_finalSceneOperation);
                using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                deadline.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, _finalBattlePreparationTimeout)));
                var party = AuthorityActors;
                if (party == null || party.Count != _matchSession.Config.Players.Count ||
                    !_matchSession.Config.Players.All(p => party.TryGetValue(p.PlayerId, out var actor) &&
                        actor != null && actor.activeInHierarchy && actor.scene == gameObject.scene) ||
                    party.Values.Distinct().Count() != party.Count)
                    throw new InvalidOperationException("현재 출격 명단의 실제 참가자 등록을 확인해야 합니다.");
                var transition = await PrepareFinalBossTransitionAsync(match, deadline.Token);
                var operation = new FinalSceneOperation
                {
                    App = app, Driver = driver, OwnsScene = !app.Services.SceneFlow.IsLoaded(path), TransactionStarted = true,
                    NetworkParty = _networkBinding != null ? _networkBinding.BossParty : null
                };
                foreach (var pair in party) operation.Actors.Add(pair.Key, new FinalBattleActorSnapshot(pair.Value));
                _finalSceneOperation = operation;
                try
                {
                    await app.SceneTransitions.LoadAsync(path, transition.Cancellation);
                    operation.Scene = SceneManager.GetSceneByPath(path);
                    if (!transition.IsCurrent || !HasCurrentMatch || _ownedMatchId != match)
                        throw new OperationCanceledException("이전 Match의 Scene 준비는 새 Match를 조작할 수 없습니다.", transition.Cancellation);
                    var ready = await AwaitFinalPreparation(driver.PrepareAsync(this, transition.Cancellation), transition.Cancellation);
                    if (operation.NetworkParty != null)
                    {
                        if (ready == null || ready.MatchId != match || !operation.Scene.isLoaded)
                            throw new InvalidOperationException("현재 전장의 보스 생성 결과가 없습니다.");
                        var boss = FindPreparedBoss(operation.Scene, ready.Boss);
                        await operation.NetworkParty.EnterAsync(boss.NetworkObjectId, transition.Cancellation);
                    }
                    transition.Cancellation.ThrowIfCancellationRequested();
                    if (!HasCurrentMatch || _ownedMatchId != match || !operation.Scene.isLoaded || ready == null || ready.MatchId != match ||
                        !new HashSet<PlayerId>(_matchSession.Config.Players.Select(p => p.PlayerId)).SetEquals(ready.ArrivedPlayers) ||
                        _fieldScope?.MatchesArrival(party, operation.Scene) != true)
                        throw new InvalidOperationException("현재 Match의 모든 실제 참가자가 Boss Scene에 도착해야 합니다.");
                    var components = operation.Scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<MonoBehaviour>(true)).ToArray();
                    if (!components.OfType<IEntityIdentity>().Any(a => a.EntityId == ready.Boss))
                        throw new InvalidOperationException("보고된 보스 ID의 실제 Scene 개체가 없습니다.");
                    if (!components.OfType<IBattlefieldEnemyPositionSource>().Any(s =>
                            s.CaptureEnemyPositions()?.Any(a => a.EntityId == ready.Boss) == true))
                        throw new InvalidOperationException("보고된 보스가 실제 살아있는 Enemy 원본에 등록되어 있지 않습니다.");
                    foreach (var source in components.OfType<IEnemyCombatSource>().Distinct())
                    {
                        source.DeathObserved += ReportStageEnemyDeath;
                        operation.CombatSources.Add(source);
                    }
                    if (operation.CombatSources.Count == 0) throw new InvalidOperationException("실제 Boss HP 사망 원본이 연결되지 않았습니다.");
                    if (enableStage1BossFlow)
                    {
                        // 보스방이 소유한 투사체까지 정리할 때 준비 단계에서 확인한 원본을 사용한다.
                        operation.Attempt = (IFinalBattleBossSource)components.OfType<FinalBattleSceneLayout>().Single().bossSource;
                        _preparedBossId = ready.Boss;
                    }
                    else ConfirmFinalBossReady(match, ready.Boss);
                }
                catch
                {
                    transition.Dispose();
                    if (!operation.Scene.IsValid()) operation.Scene = SceneManager.GetSceneByPath(path);
                    await ReleaseFinalBattleSceneAsync(operation);
                    throw;
                }
            }
            catch (Exception error)
            {
                if (this != null && HasCurrentMatch && _ownedMatchId == match) FinalBossTransitionError = error.Message;
                throw;
            }
        }

        private async Task ReleaseFinalBattleSceneAsync(FinalSceneOperation operation)
        {
            var errors = new List<Exception>();
            using var cleanup = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try { await AwaitFinalPreparation(StopAndRollback(), cleanup.Token); }
            catch (Exception error) { errors.Add(error); }
            async Task<bool> StopAndRollback()
            {
                operation.Driver.StopMatch();
                await operation.Driver.RollbackAsync(cleanup.Token);
                return true;
            }
            bool clientsReturned = true;
            if (operation.NetworkParty != null)
                try { await operation.NetworkParty.ReturnAsync(cleanup.Token); }
                catch (Exception error) { clientsReturned = false; errors.Add(error); }
            foreach (var actor in operation.Actors.Values) RunCleanup(actor.Restore, errors);
            foreach (var source in operation.CombatSources) RunCleanup(() => source.DeathObserved -= ReportStageEnemyDeath, errors);
            operation.CombatSources.Clear();
            bool actorsReturned = operation.Actors.Values.All(a => !a.IsInScene(operation.Scene));
            if (clientsReturned && actorsReturned && operation.OwnsScene && operation.Scene.IsValid() && operation.Scene.isLoaded && operation.App != null)
                try { await operation.App.SceneTransitions.UnloadAsync(operation.Scene.path, CancellationToken.None); }
                catch (Exception error) { errors.Add(error); }
            if (!actorsReturned) errors.Add(new InvalidOperationException("참가자 원위치 복구 전에는 Boss Scene을 해제하지 않습니다."));
            if (errors.Count > 0) throw new AggregateException("최종 Scene 준비를 원복하는 중 오류가 발생했습니다.", errors);
            if (ReferenceEquals(_finalSceneOperation, operation)) _finalSceneOperation = null;
        }

        private async Task LeaveFinalBattleForRecoveryAsync(bool abandonAttempt = false)
        {
            if (!FinalBattleFlowBusy) _finalBossTransition?.Dispose();
            else _finalBossTransition?.CancelPreparation();
            if (FinalBattleFlowBusy)
                try { await _finalBattleFlow; }
                catch (OperationCanceledException) { /* 복귀가 취소한 준비의 원복은 위 Task에서 완료합니다. */ }
            var operation = _finalSceneOperation;
            if (operation == null) return;
            if (abandonAttempt && operation.Attempt != null)
            {
                operation.Attempt.AbandonAttemptForRecovery();
                operation.Attempt = null;
            }
            await ReleaseFinalBattleSceneAsync(operation);
        }

        private static async Task<T> AwaitFinalPreparation<T>(Task<T> pending, CancellationToken cancellation)
        {
            var cancelled = new TaskCompletionSource<bool>();
            using var registration = cancellation.Register(() => cancelled.TrySetResult(true));
            if (await Task.WhenAny(pending, cancelled.Task) != pending)
            {
                _ = pending.ContinueWith(task => { _ = task.Exception; }, TaskContinuationOptions.OnlyOnFaulted);
                throw new OperationCanceledException("실제 Scene 준비/원복이 취소되거나 제한 시간을 넘었습니다.", cancellation);
            }
            return await pending;
        }

        private void StopFinalBattleBindings()
        {
            ReleaseBossBattle();
            var operation = _finalSceneOperation;
            _finalSceneOperation = null;
            if (operation == null) return;
            var errors = new List<Exception>();
            RunCleanup(operation.Driver.StopMatch, errors);
            foreach (var source in operation.CombatSources) RunCleanup(() => source.DeathObserved -= ReportStageEnemyDeath, errors);
            operation.CombatSources.Clear();
            if (errors.Count > 0) throw new AggregateException("최종 Scene 바인딩 종료 중 오류가 발생했습니다.", errors);
        }
    }
}
