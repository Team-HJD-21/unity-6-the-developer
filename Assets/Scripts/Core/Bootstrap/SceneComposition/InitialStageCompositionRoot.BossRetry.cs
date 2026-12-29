using System;
using System.Linq;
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
        private bool _waitingForBossRetry;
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

        // 보스방은 이미 해제됐고, 전장 저장이 점유·Field 시계·참가자와 전투 직전의 진행을 복원했다.
        private void FinishBossReturn()
        {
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
            _bossPresentation.ResetBattle();
            _bossActor = null;
            _preparedBossId = default;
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
