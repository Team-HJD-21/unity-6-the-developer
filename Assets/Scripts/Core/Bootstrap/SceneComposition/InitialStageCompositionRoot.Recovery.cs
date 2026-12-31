// 실제 Host Player를 구조 원본으로 등록하고 전멸 후 월드 복귀를 조율합니다.
// CU 패배는 기존 Coordinator가 먼저 확정합니다. 비환급 기록은 월드 rollback과 분리합니다.
// 저장이 없으면 같은 실행의 시작 상태를 다시 열며 기술 실패는 정지 상태에서 재시도합니다.
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEngine;
namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    public sealed partial class InitialStageCompositionRoot
    {
        [SerializeField] private MissionRecoverySettings rescueSettings = new();
        private MissionRecoveryLedger _recoveryLedger;
        private IDisposable _recoveryPause;
        private bool _recoveryBusy;
        private Guid _observedFieldCheckpoint;
        public MatchRecovery Recovery => _coordinator?.Recovery;
        public string RecoveryError { get; private set; }
        public bool IsRecovering => _recoveryBusy;

        private IDisposable RegisterRescueActor(PlayerId player, GameObject actor, bool localInput)
        {
            var service = Recovery ?? throw new InvalidOperationException("Configure recovery before actor registration.");
            var sources = actor.GetComponentsInChildren<MonoBehaviour>(true).OfType<IPlayerRescueActor>().ToArray();
            if (sources.Length != 1) throw new InvalidOperationException("Each authority Player requires one rescue source.");
            service.Register(player, sources[0]);
            var consumers = localInput ? actor.GetComponentsInChildren<MonoBehaviour>(true).OfType<IPlayerRescueConsumer>().ToArray()
                : Array.Empty<IPlayerRescueConsumer>();
            try { foreach (var consumer in consumers) consumer.BindRescue(player, service); }
            catch { service.Unregister(player); throw; }
            return new RescueActorLease(service, player, consumers);
        }
        private readonly List<IDisposable> _rescueActorLeases = new();
        private void BindRecoveryActors(PlayerId local)
        {
            foreach (var pair in _playerActors.Actors)
                _rescueActorLeases.Add(RegisterRescueActor(pair.Key, pair.Value, pair.Key == local));
            Recovery.Failure += OnRecoveryFailure;
        }
        private void FinishRecoveryArrival()
        {
            if (_recoveryLedger.PendingFailure == Guid.Empty) return;
            Guid failure = _recoveryLedger.PendingFailure;
            Recovery.AdoptPendingRecovery(failure);
            ResetSafetyExperience(failure);
            Recovery.CompleteRecovery(failure);
            FlushGrowthSaves();
            (_matchHost as AppRoot)?.CompleteMissionRecovery();
        }
        private void PumpRecovery()
        {
            var service = Recovery;
            if (service == null) return;
            // 이전 필드 저장이 매 프레임 보스전 직전의 새 저장을 덮지 않게 한다.
            var saved = Checkpoints?.LastSavedData;
            if (saved != null && saved.CheckpointId != _observedFieldCheckpoint && !service.IsRecoveryPending)
            {
                _observedFieldCheckpoint = saved.CheckpointId;
                // 중간보스 저장은 별도 큐에서 늦게 끝날 수 있다. 최종전 복귀 지점을 과거 단계로 되돌리지 않는다.
                var slot = Checkpoints.LastSavedSlot;
                if (BossStartCheckpoint?.LastSavedData == null || _stageCheckpoints?.IsFieldBossSlot(slot) != true)
                    _recoveryLedger.RecordCheckpoint(slot, saved.CheckpointId);
            }
            service.Pump();
        }
        private void OnRecoveryFailure(Guid failure, bool allowed, string reason)
        {
            if (!allowed)
            {
                _coordinator.CompleteMatch(MatchOutcome.Defeat, reason == "RescueBudgetExhausted"
                    ? MatchEndReason.RescueBudgetExhausted : MatchEndReason.AllPlayersDown);
                return;
            }
            _recoveryPause ??= _matchTime.AcquirePause("MissionRecoveryChoice");
        }
        /// <summary>Game Debugger/실패 UI가 기술 실패 후 같은 복귀를 재시도합니다. 안전장치를 추가 차감하지 않습니다.</summary>
        public async Task UseSafetyAsync()
        {
            if (_recoveryBusy || Recovery?.IsAwaitingSafetyChoice != true || !Recovery.AcceptSafety())
                throw new InvalidOperationException("No authority safety choice is available.");
            await RetryRecoveryAsync();
        }
        public async Task RetryRecoveryAsync()
        {
            if (_recoveryBusy || Recovery?.IsRecoveryPending != true) return;
            var service = Recovery;
            if (service.IsAwaitingSafetyChoice)
                throw new InvalidOperationException("Confirm safety use before retrying recovery.");
            var app = _matchHost as AppRoot;
            Guid run = service.Ledger.RunId, failure = service.Ledger.PendingFailure;
            app?.RememberMissionRecovery(gameObject.scene.path, service.Ledger);
            _recoveryBusy = true; RecoveryError = null;
            _recoveryPause ??= _matchTime.AcquirePause("MissionRecovery");
            try
            {
                FlushGrowthSaves();
                bool fromBoss = BossBattlePhase == StageBossBattlePhase.Battle;
                var ledger = service.Ledger;
                bool beforeFinal = BossStartCheckpoint?.LastSavedData?.CheckpointId == ledger.LastCheckpointId &&
                    BossStartCheckpoint.LastSavedSlot.Equals(ledger.LastCheckpoint);
                if (fromBoss && (!beforeFinal || StageProgress.FinalBoss != _preparedBossId || StageProgress.FinalBossDefeated))
                    throw new InvalidOperationException("현재 보스전의 전장 저장과 일치하지 않습니다.");
                if (!ledger.LastCheckpoint.IsEmpty)
                {
                    if (app == null) throw new InvalidOperationException("Checkpoint recovery requires its App store owner.");
                    var checkpoints = beforeFinal ? BossStartCheckpoint : Checkpoints;
                    var gameplay = _coordinator.GameplayCancellation;
                    var data = await app.ReadCheckpointAsync(ledger.LastCheckpoint, gameplay);
                    gameplay.ThrowIfCancellationRequested();
                    if (this == null || !HasCurrentMatch || (beforeFinal ? BossStartCheckpoint : Checkpoints) != checkpoints)
                        throw new OperationCanceledException("The recovery Scene ended while reading its checkpoint.");
                    if (data == null || data.CheckpointId != ledger.LastCheckpointId)
                        throw new InvalidOperationException("The committed safety checkpoint is missing or was replaced.");
                    // 저장 ID를 확인한 뒤에만 방을 정리한다. 복원 대상은 입장 전 Field이므로 보스를 재생성하지 않는다.
                    await LeaveFinalBattleForRecoveryAsync(abandonAttempt: fromBoss);
                    gameplay.ThrowIfCancellationRequested();
                    var result = checkpoints.Restore(data, cancellation: gameplay);
                    if (result.Status != CheckpointOperationStatus.Restored)
                        throw new InvalidOperationException("Recovery restore failed: " + result.Reason, result.Error);
                    if (fromBoss) FinishBossReturn();
                    ResetSafetyExperience(failure);
                    service.CompleteRecovery(failure);
                    FlushGrowthSaves();
                    app?.CompleteMissionRecovery();
                    _recoveryPause.Dispose(); _recoveryPause = null;
                    if (fromBoss) GameAlerts.Show("보스전에 다시 도전하려면 입구에서 Enter", AlertTone.Info);
                }
                else
                {
                    if (app == null) throw new InvalidOperationException("Scene retry requires its App owner.");
                    await LeaveFinalBattleForRecoveryAsync();
                    await app.RetryMissionForRecoveryAsync(gameObject.scene.path, run, failure);
                }
            }
            catch (Exception error)
            {
                // 기술 오류를 새 전멸이나 성공으로 바꾸지 않습니다. 원본과 정지를 유지하고 재시도 이유를 노출합니다.
                if (this != null) RecoveryError = error.Message;
                app?.ReportMissionRecoveryError(failure, error);
                Debug.LogError("안전장치 복귀 중단: " + error.Message);
            }
            finally { if (this != null) _recoveryBusy = false; }
        }
        private void ReleaseRecovery()
        {
            if (Recovery != null) Recovery.Failure -= OnRecoveryFailure;
            foreach (var lease in _rescueActorLeases) lease.Dispose();
            _rescueActorLeases.Clear();
            _recoveryPause?.Dispose(); _recoveryPause = null;
            if (_matchHost is AppRoot app) app.UnbindMissionRecovery(this);
        }
        private sealed class RescueActorLease : IDisposable
        {
            private MatchRecovery _service;
            private readonly PlayerId _player;
            private readonly IPlayerRescueConsumer[] _consumers;
            public RescueActorLease(MatchRecovery service, PlayerId player, IPlayerRescueConsumer[] consumers)
            { _service = service; _player = player; _consumers = consumers; }
            public void Dispose()
            {
                if (_service == null) return;
                foreach (var consumer in _consumers) consumer.UnbindRescue();
                _service.Unregister(_player); _service = null;
            }
        }
    }
}
