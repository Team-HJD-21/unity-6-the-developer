// 실제 최종 Boss Scene 소유자에게 현재 Match의 정지·입력 전환 범위를 제공합니다.
// Scene 교체나 콘텐츠를 임의 생성하지 않으며 같은 Match의 additive 준비·도착·연출은 호출자가 연결합니다.
using System;
using System.Threading;
using System.Threading.Tasks;
using TeamHJD.Game.Application;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    public sealed partial class InitialStageCompositionRoot
    {
        private FinalBossTransition _finalBossTransition;
        public bool FinalBossTransitionPending => _finalBossTransition != null && !_finalBossTransition.IsDisposed;
        public string FinalBossTransitionError { get; private set; }
        internal bool CanPrepareFinalBossScene => _finalBossTransition?.IsPrepared == true && _finalBossTransition.IsCurrent;

        /// <summary>Host의 실제 Scene 전환 소유자가 호출합니다. 반환 뒤 기존 SceneTransitions.LoadAsync로 같은 Match의 보스 Scene을 준비합니다.</summary>
        /// <remarks>완료/원복까지 범위를 유지합니다. Stage1은 전장 안전장치, 다른 호출자는 전체 저장이 완료된 뒤에만 보스방을 엽니다.</remarks>
        public async Task<FinalBossTransition> PrepareFinalBossTransitionAsync(MatchId match, CancellationToken cancellation = default)
        {
            if (match != _ownedMatchId || !CanPrepareFinalBattle() || !(_matchHost is AppRoot app))
                throw new InvalidOperationException("현재 Host의 생존·100% 점유·복귀 미진행 상태를 먼저 확인해야 합니다.");
            if (FinalBossTransitionPending) throw new InvalidOperationException("최종 보스 전환이 이미 준비 중입니다.");
            var transition = new FinalBossTransition(_coordinator.StageProgression, _matchTime, app.LocalInput,
                CanPrepareFinalBattle, _coordinator.GameplayCancellation, cancellation);
            // 전환 범위 자체가 두 취소 원본을 소유해 이 함수 반환 뒤에도 취소를 전달합니다.
            _finalBossTransition = transition;
            FinalBossTransitionError = null;
            try
            {
                var slot = new CheckpointSlot("stage-" + _recoveryLedger.RunId.ToString("N") + "-before-final");
                await transition.PrepareAsync(slot, enableStage1BossFlow ? SaveBossStartAsync : SaveStageCheckpointAsync);
                return transition;
            }
            catch (Exception error)
            {
                if (ReferenceEquals(_finalBossTransition, transition))
                {
                    _finalBossTransition = null;
                    if (HasCurrentMatch) FinalBossTransitionError = error.Message;
                }
                transition.Dispose();
                throw;
            }
        }

        private bool CanPrepareFinalBattle() => HasCurrentMatch && !_restoringCheckpoint &&
            _coordinator?.IsGameplayRunning == true && Recovery?.CanCaptureWorld == true &&
            Recovery.IsRecoveryPending != true && Checkpoints?.IsBusy != true &&
            _coordinator.StageProgression?.Snapshot.CanEnterFinalBattle == true;

        private void PumpFinalBossTransition()
        {
            // 자동 전환은 실제 참가자 원복/Scene 정리가 끝날 때까지 using 범위의 정지를 유지합니다.
            if (!FinalBattleFlowBusy) _finalBossTransition?.InvalidateIfStale();
            else if (_finalBossTransition != null && !_finalBossTransition.IsCurrent) _finalBossTransition.CancelPreparation();
            if (_finalBossTransition?.IsDisposed == true) _finalBossTransition = null;
        }
    }
}
