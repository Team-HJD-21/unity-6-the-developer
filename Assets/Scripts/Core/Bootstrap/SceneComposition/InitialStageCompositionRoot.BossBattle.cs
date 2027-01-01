// Stage1의 100% 점유부터 컷씬·보스전·안전장치·승리 귀환까지 조율합니다.
// 보스 전투는 기존 Enemy 원본, 표시는 IStageBossBattlePresentation에 위임합니다.
// 보스방을 열기 직전의 전장을 저장합니다. 실패한 보스전의 개체는 이어받지 않습니다.
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation;
using UnityEngine;
using EntityId = TeamHJD.Game.Domain.EntityId;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    public enum StageBossBattlePhase { Field, Entrance, Preparing, Intro, Battle, Victory, Returning, Faulted }

    public sealed partial class InitialStageCompositionRoot
    {
        [SerializeField] private bool enableStage1BossFlow;
        internal const string FinalBossName = "감염된 트리언트";
        private Task _bossBattleTask;
        private IStageBossBattlePresentation _bossPresentation;
        private MatchCheckpointScope _bossCheckpointScope;
        private EntityId _preparedBossId;
        private GameObject _bossActor;
        public StageBossBattlePhase BossBattlePhase { get; private set; }
        public string BossBattleError { get; private set; }
        public bool IsBossMusicActive => BossBattlePhase is StageBossBattlePhase.Intro or StageBossBattlePhase.Battle or StageBossBattlePhase.Victory;
        public CheckpointService BossStartCheckpoint => _bossCheckpointScope?.Service;

        // 이 Stage의 연출이 완료 결과를 대신 표시할 때만 App의 일반 결과 화면을 생략합니다.
        internal bool PresentsBossVictory(MatchCompletion completion) => enableStage1BossFlow &&
            BossBattlePhase == StageBossBattlePhase.Returning && completion.Result.MatchId == _ownedMatchId &&
            completion.Result.Outcome == MatchOutcome.Victory;

        // 씬 전환만 검사하는 테스트용 Stage에는 최종전 연출이 없다.
        internal IStageBossBattlePresentation ResolveGuestBattlePresentation() =>
            enableStage1BossFlow ? ResolveBattlePresentation() : null;

        private IStageBossBattlePresentation ResolveBattlePresentation() =>
            FindSceneBehaviours().OfType<IStageBossBattlePresentation>().SingleOrDefault()
            ?? throw new InvalidOperationException("Stage1 보스 연출 연결이 필요합니다.");

        internal bool TryReadFinalBoss(out ulong networkId, out int current, out int maximum)
        {
            networkId = 0;
            current = maximum = 0;
            if (_bossActor == null || _bossPresentation == null ||
                BossBattlePhase is not (StageBossBattlePhase.Intro or StageBossBattlePhase.Battle) ||
                !_bossActor.TryGetComponent<Unity.Netcode.NetworkObject>(out var network) || !network.IsSpawned ||
                !_bossPresentation.TryReadBattleHealth(_bossActor, out current, out maximum)) return false;
            networkId = network.NetworkObjectId;
            return true;
        }

        private void PumpStageBossBattle()
        {
            if (!enableStage1BossFlow || !HasCurrentMatch || _bossBattleTask is { IsCompleted: false }) return;
            if (_waitingForBossRetry && BossBattlePhase == StageBossBattlePhase.Field)
            {
                if (_bossPresentation is IStageBossRetryInput input && input.RetryPressed) TryRequestBossRetry();
                return;
            }
            if (BossBattlePhase == StageBossBattlePhase.Field && StageProgress?.CanEnterFinalBattle == true && CanPrepareFinalBattle())
                _bossBattleTask = EnterStageBossBattleAsync();
            else if (BossBattlePhase == StageBossBattlePhase.Battle && StageProgress?.FinalBossDefeated == true)
                _bossBattleTask = FinishStageBossBattleAsync();
        }

        private async Task EnterStageBossBattleAsync()
        {
            var app = _matchHost as AppRoot;
            var match = _ownedMatchId;
            var cancellation = _coordinator.GameplayCancellation;
            BossBattlePhase = StageBossBattlePhase.Entrance; BossBattleError = null;
            try
            {
                _bossPresentation = ResolveBattlePresentation();
                using var pause = _matchTime.AcquirePause("BossEntrance");
                using var input = app.LocalInput.Acquire("BossEntrance");
                if (_waitingForBossRetry && _bossPresentation is IStageBossRetryInput retry) retry.PrepareRetry();
                else await _bossPresentation.PlayEntranceAsync(cancellation);
                Task intro = null;
                await app.FadeSceneTravelAsync(async () =>
                {
                    BossBattlePhase = StageBossBattlePhase.Preparing;
                    await EnterFinalBattleSceneAsync(match, cancellation);
                    _bossActor = FindPreparedBoss(_finalSceneOperation.Scene, _preparedBossId).gameObject;
                    BossBattlePhase = StageBossBattlePhase.Intro;
                    // UI는 암전 중 마지막 컷씬 화면을 해제한 뒤 기존 HUD 등장 연출을 시작합니다.
                    intro = _bossPresentation.ShowBattleIntroAsync(_bossActor, FinalBossName, cancellation);
                }, cancellation);
                await intro;
                cancellation.ThrowIfCancellationRequested();
                // 도입 연출 중 같은 슬롯의 실제 참가자가 교체되면 전투를 확정하지 않는다.
                var operation = _finalSceneOperation;
                if (operation == null || _fieldScope?.MatchesArrival(operation.Party, operation.Scene) != true)
                    throw new InvalidOperationException("보스방 도착 이후 참가자 등록이 바뀌었습니다.");
                ConfirmFinalBossReady(match, _preparedBossId);
                _waitingForBossRetry = false;
                BossBattlePhase = StageBossBattlePhase.Battle;
            }
            catch (Exception error)
            {
                if (cancellation.IsCancellationRequested) return;
                try { await LeaveFinalBattleForRecoveryAsync(); }
                catch (Exception cleanup) { error = new AggregateException(error, cleanup); }
                _bossPresentation?.ResetBattle();
                BossBattleError = error.Message; BossBattlePhase = StageBossBattlePhase.Faulted;
                Debug.LogError("보스전 진입 중단: " + error.Message, this);
                GameAlerts.Show("보스전 진입에 실패했습니다. Game Debugger에서 원인을 확인하세요.");
            }
        }

        // 플레이어와 Field가 같은 Scene에 있는 마지막 시점이다. 보스방의 Enemy writer는 참여하지 않는다.
        private async Task<CheckpointOperationResult> SaveBossStartAsync(CheckpointSlot slot, CancellationToken cancellation)
        {
            if (_matchHost is not AppRoot app || Checkpoints == null || Checkpoints.IsBusy)
                throw new InvalidOperationException("전장 저장이 준비되지 않았습니다.");
            // 안전장치는 보스방 로드 전의 전장에 속한다. 저장 중 참가자가 바뀌면 복귀 지점을 교체하지 않는다.
            var party = AuthorityActors;
            var scope = CreateFieldCheckpointScope(app, forBossRetry: true);
            try
            {
                if (scope.Service.MissingParticipantKeys.Count > 0)
                    throw new InvalidOperationException("보스전 직전 필수 저장 항목 누락 " + string.Join(", ", scope.Service.MissingParticipantKeys));
                var result = await scope.Service.SaveAsync(slot, cancellation);
                if (result.Status != CheckpointOperationStatus.Saved || !result.IsCurrentScope)
                    return result;

                if (_fieldScope?.MatchesArrival(party, gameObject.scene) != true)
                    throw new InvalidOperationException("전장 저장 중 참가자 등록이 바뀌었습니다.");

                // 성공한 저장만 교체한다. 복귀 후 다음 전장 사망에도 같은 체크포인트가 필요하다.
                _bossCheckpointScope?.Dispose();
                _bossCheckpointScope = scope;
                _observedFieldCheckpoint = Checkpoints.LastSavedData?.CheckpointId ?? Guid.Empty;
                _recoveryLedger.RecordCheckpoint(slot, scope.Service.LastSavedData.CheckpointId);
                return result;
            }
            finally
            {
                if (_bossCheckpointScope != scope) scope.Dispose();
            }
        }

        private async Task FinishStageBossBattleAsync()
        {
            var app = _matchHost as AppRoot;
            var cancellation = _coordinator.IsGameplayRunning ? _coordinator.GameplayCancellation : app.destroyCancellationToken;
            BossBattlePhase = StageBossBattlePhase.Victory;
            try
            {
                using var pause = _matchTime.AcquirePause("BossVictory");
                using var input = app.LocalInput.Acquire("BossVictory");
                await _bossPresentation.PlayVictoryAsync("보스 처치", 5, cancellation);
                BossBattlePhase = StageBossBattlePhase.Returning;
                // 귀환은 Match를 종료하므로 그 Match의 취소 토큰으로 귀환 자체를 취소하지 않습니다.
                await app.FadeSceneTravelAsync(async () =>
                {
                    if (_coordinator.IsGameplayRunning) _coordinator.CompleteMatch(MatchOutcome.Victory);
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(app.destroyCancellationToken);
                    deadline.CancelAfter(TimeSpan.FromSeconds(30));
                    while (app.NetworkMatches?.HasPendingCompletion == true)
                    { deadline.Token.ThrowIfCancellationRequested(); await Task.Yield(); }
                    if (app.GameFlow != null) await app.GameFlow.ReturnToSpaceshipAsync(deadline.Token);
                    else await app.ReplaceGameplaySceneAsync(AppRoot.DefaultHubScene, deadline.Token);
                }, app.destroyCancellationToken);
            }
            catch (Exception error)
            {
                if (app == null || app.destroyCancellationToken.IsCancellationRequested) return;
                BossBattleError = error.Message; BossBattlePhase = StageBossBattlePhase.Faulted;
                Debug.LogError("보스전 귀환 중단: " + error.Message, this);
            }
        }

        private static Unity.Netcode.NetworkObject FindPreparedBoss(UnityEngine.SceneManagement.Scene scene, EntityId id)
        {
            // 이번 입장에서 생성한 네트워크 개체만 연출에 연결합니다.
            return scene.GetRootGameObjects()
                .SelectMany(r => r.GetComponentsInChildren<MonoBehaviour>(true))
                .Single(b => b is IEntityIdentity identified && identified.EntityId == id &&
                    b.TryGetComponent<Unity.Netcode.NetworkObject>(out var network) && network.IsSpawned)
                .GetComponent<Unity.Netcode.NetworkObject>();
        }

        /// <summary>수정된 제작 연결을 다시 적용한 뒤 Debugger가 명시적으로 재시도합니다. 자동 재시도 루프는 만들지 않습니다.</summary>
        public void RetryBossBattle()
        {
            if (BossBattlePhase != StageBossBattlePhase.Faulted || _bossBattleTask is { IsCompleted: false }) return;
            BossBattleError = null;
            BossBattlePhase = StageProgress?.FinalBossDefeated == true ? StageBossBattlePhase.Battle : StageBossBattlePhase.Field;
        }

        private void ReleaseBossBattle()
        {
            _waitingForBossRetry = false;
            _bossPresentation?.ResetBattle(); _bossPresentation = null;
            _bossCheckpointScope?.Dispose(); _bossCheckpointScope = null;
            _bossActor = null; _preparedBossId = default; BossBattlePhase = StageBossBattlePhase.Field;
        }
    }
}
