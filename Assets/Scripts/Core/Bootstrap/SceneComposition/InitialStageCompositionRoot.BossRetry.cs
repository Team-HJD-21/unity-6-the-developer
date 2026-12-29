using System;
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
        [Tooltip("Field 보스방 입구 앞의 안전한 위치입니다. 지정하지 않은 슬롯은 입장 직전 위치로 돌아갑니다.")]
        [SerializeField] private Transform[] bossRetryPoints = Array.Empty<Transform>();
        [SerializeField, Min(.1f)] private float bossRetryDistance = 3;
        private bool _waitingForBossRetry, _bossRestoreApplied;
        private CheckpointSlot _priorFieldSlot;
        private Guid _priorFieldId;
        private Vector2 _retryOrigin;

        public bool WaitingForBossRetry => _waitingForBossRetry;

        /// <summary>Host의 명시적인 재입장 요청만 처리한다. 복귀 직후 남은 100%로 자동 재진입하지 않는다.</summary>
        public bool TryRequestBossRetry()
        {
            if (!_waitingForBossRetry || _bossPresentation is not IStageBossRetryInput { CanRetry: true } ||
                BossBattlePhase != StageBossBattlePhase.Field ||
                _bossBattleTask is { IsCompleted: false } || _matchTime.Clock.Snapshot.IsPaused ||
                _matchHost is not AppRoot app || app.LocalInput.IsBlocked || !CanPrepareFinalBattle()) return false;
            if (Vector2.Distance(_retryOrigin, _playerActors.Actors.Values.First().transform.position) > bossRetryDistance)
            {
                GameAlerts.Show("보스방 입구로 이동하세요.", AlertTone.Info);
                return false;
            }
            _bossBattleTask = EnterStageBossBattleAsync();
            return true;
        }

        private async Task ReturnFromBossFailureAsync(AppRoot app, MatchRecovery service, Guid failure)
        {
            var gameplay = _coordinator.GameplayCancellation;
            var stage = _coordinator.StageProgression;
            if (stage.Snapshot.FinalBoss != _preparedBossId || stage.Snapshot.FinalBossDefeated)
                throw new InvalidOperationException("복귀할 보스전이 현재 시도와 다릅니다.");

            // 참가자 상태는 기존 보스전 writer가 검증하고 복원한다. 제거한 시도의 저장은 Field에서 읽지 않는다.
            if (!_bossRestoreApplied)
            {
                var data = await app.ReadCheckpointAsync(service.Ledger.LastCheckpoint, gameplay);
                gameplay.ThrowIfCancellationRequested();
                if (data == null || data.CheckpointId != service.Ledger.LastCheckpointId)
                    throw new InvalidOperationException("보스전 시작 안전장치가 없거나 교체되었습니다.");
                _finalSceneOperation.Scene.GetRootGameObjects()
                    .SelectMany(r => r.GetComponentsInChildren<MonoBehaviour>(true))
                    .OfType<IFinalBattleBossSource>().Single().AbandonAttemptForRecovery();
                var restored = BossStartCheckpoint.Restore(data, cancellation: gameplay);
                if (restored.Status != CheckpointOperationStatus.Restored)
                    throw new InvalidOperationException("보스전 복원 실패 " + restored.Reason, restored.Error);
                _bossRestoreApplied = true;
            }

            await LeaveFinalBattleForRecoveryAsync();
            gameplay.ThrowIfCancellationRequested();
            foreach (var pair in AuthorityActors)
            {
                var actor = pair.Value;
                if (actor == null || actor.scene != gameObject.scene)
                    throw new InvalidOperationException("참가자가 전장으로 돌아오지 못했습니다.");
                int slot = _matchSession.Config.Players.ToList().FindIndex(p => p.PlayerId == pair.Key);
                if (slot >= 0 && slot < bossRetryPoints.Length && bossRetryPoints[slot] != null &&
                    bossRetryPoints[slot].gameObject.scene == gameObject.scene)
                    actor.transform.position = bossRetryPoints[slot].position;
                if (!actor.TryGetComponent<Rigidbody2D>(out var body)) continue;
                body.position = actor.transform.position;
                body.linearVelocity = Vector2.zero;
                body.angularVelocity = 0;
            }
            _retryOrigin = _playerActors.Actors.Values.First().transform.position;
            ResetSafetyExperience(failure);
            _bossPresentation.ResetBattle();
            service.Ledger.ReturnToFieldCheckpoint(failure, _priorFieldSlot, _priorFieldId);
            stage.ReleaseFinalAttempt(_preparedBossId);
            _bossCheckpointScope.Dispose();
            _bossCheckpointScope = null;
            _bossActor = null;
            _preparedBossId = default;
            _bossRestoreApplied = false;
            _waitingForBossRetry = true;
            BossBattlePhase = StageBossBattlePhase.Field;
        }

        private void ResetSafetyExperience(Guid failure)
        {
            foreach (var actor in AuthorityActors.Values)
                foreach (var owner in actor.GetComponentsInChildren<ISafetyExperienceOwner>(true))
                    owner.ClearInLevelExperience(failure);
        }
    }
}
