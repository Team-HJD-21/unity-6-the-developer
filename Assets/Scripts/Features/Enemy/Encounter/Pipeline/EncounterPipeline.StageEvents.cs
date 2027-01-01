// Core가 점유율 사건을 결정하면 사용할 분대 설정과 매치별 실행 결과를 관리합니다.
// 1. 씬에서 지정한 프리셋이 실제 카탈로그와 일치하는지 확인합니다.
// 2. 승인된 스테이지 요청은 기존 이벤트 경로에서 일반 지점 하나에 분대 전원을 생성합니다.
// 3. 같은 사건은 최초 성공 결과를 재사용하고, Core가 전달한 사망으로 마지막 구성원의 처치 여부를 판정합니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Enemies.Encounter
{
    /// <summary>하나의 중간보스 사건에서 실제로 확정된 분대의 생성 결과입니다. 이후 처치로 목록을 변경하지 않습니다.</summary>
    internal sealed class FieldBossSpawnResult
    {
        /// <summary>요청을 다시 제출해도 유지되는 스테이지 사건 ID입니다.</summary>
        public Guid EventId { get; }
        public string PresetId { get; }
        /// <summary>대체 시도를 마친 뒤 실제로 전원을 생성한 지점입니다. 실패하면 null입니다.</summary>
        public string SpawnPointId { get; }
        /// <summary>최초 성공 시점의 개체 ID입니다. 실패한 시도에서 회수한 개체는 포함하지 않습니다.</summary>
        public IReadOnlyList<EntityId> ActorIds { get; }
        public string FailureReason { get; }
        public bool Succeeded => ActorIds.Count > 0;

        // 최초 생성 목록은 재응답에 필요하므로 사망이 확인되지 않은 ID만 별도로 관리합니다.
        private readonly HashSet<EntityId> _remainingMembers;

        internal FieldBossSpawnResult(Guid eventId, string presetId, string failureReason)
        {
            EventId = eventId;
            PresetId = presetId;
            FailureReason = failureReason;
            ActorIds = Array.Empty<EntityId>();
        }

        /// <summary>전원 생성 후 실행기가 확정한 지점과 개체 ID만 복사해 진단용 전장 자료를 장기 보관하지 않습니다.</summary>
        internal FieldBossSpawnResult(Guid eventId, string presetId, IReadOnlyList<SpawnDecisionSnapshot.Actual> actuals)
        {
            EventId = eventId;
            PresetId = presetId;
            SpawnPointId = actuals[0].PointId;
            var ids = new EntityId[actuals.Count];
            for (int i = 0; i < ids.Length; i++) ids[i] = new EntityId(actuals[i].EntityId);
            ActorIds = Array.AsReadOnly(ids);
            _remainingMembers = new HashSet<EntityId>(ids);
        }

        /// <summary>해당 사건 소속의 사망만 한 번 반영합니다. 단순 비활성화와 네트워크 해제는 처치로 계산하지 않습니다.</summary>
        /// <param name="actor">Core가 전달한 실제 사망 개체 ID입니다.</param>
        /// <returns>이번 사망으로 생존 목록이 처음 비었을 때만 true입니다.</returns>
        internal bool RecordDeath(EntityId actor)
            => Succeeded && _remainingMembers.Remove(actor) && _remainingMembers.Count == 0;
    }

    public sealed partial class EncounterPipeline
    {
        private readonly EnemySquadPresetCatalog _squads;
        private (EncounterEventSpawnPlan Plan, string Error) _fieldBoss33, _fieldBoss66;

        // 매치마다 새로 만들며 재도전 시 교체합니다. 생성 콜백에서 같은 사건이 다시 들어오면 실행 중 표시로 차단합니다.
        private Dictionary<Guid, FieldBossSpawnResult> _fieldBossResults = new();
        private readonly HashSet<Guid> _spawningFieldBosses = new();

        /// <summary>SceneBinding이 매치 연결 시 점유율별 프리셋을 전달합니다. 미지정 단계는 다른 분대로 대체하지 않습니다.</summary>
        internal void BindFieldBossSquads(EnemySquadPreset squad33, EnemySquadPreset squad66)
        {
            _fieldBoss33 = CreatePlan(squad33, 33);
            _fieldBoss66 = CreatePlan(squad66, 66);

            // ID만 같은 다른 에셋을 지정하면 카탈로그에서 의도와 다른 분대를 가져오므로 참조도 확인합니다.
            (EncounterEventSpawnPlan, string) CreatePlan(EnemySquadPreset squad, int threshold)
            {
                if (squad == null) return (null, "FieldBossSquadNotAssigned/" + threshold);
                if (_squads == null || !_squads.TryGetPreset(squad.SquadOrder, out var registered) || registered != squad)
                    return (null, "FieldBossSquadNotInCatalog/" + threshold);
                return (new EncounterEventSpawnPlan(new DefinitionId(squad.SquadOrder), 1, EncounterSpawnOrigin.Automatic,
                    completionPolicy: SpawnCompletionPolicy.RequireAll), null);
            }
        }

        /// <summary>스테이지에서 지정한 단계의 분대 한 세트를 조회합니다. 점유율을 재검사하거나 생성을 시작하지 않습니다.</summary>
        /// <param name="thresholdPercent">스테이지가 확정한 점유율 단계입니다. 33 또는 66을 받습니다.</param>
        /// <param name="plan">일반 스폰 지점에서 전원을 함께 생성할 계획입니다. 설정 오류가 있으면 null입니다.</param>
        /// <param name="reason">미지원 단계, 프리셋 누락 또는 카탈로그 불일치 사유입니다.</param>
        /// <returns>해당 단계에 지정한 에셋이 현재 카탈로그에 등록돼 있으면 true입니다.</returns>
        internal bool TryGetFieldBossPlan(int thresholdPercent, out EncounterEventSpawnPlan plan, out string reason)
        {
            (plan, reason) = thresholdPercent switch
            {
                33 => _fieldBoss33,
                66 => _fieldBoss66,
                _ => (null, "FieldBossUnsupportedThreshold/" + thresholdPercent)
            };
            reason ??= plan == null ? "FieldBossSquadNotAssigned/" + thresholdPercent : null;
            return plan != null;
        }

        /// <summary>호스트가 승인한 점유율 단계의 분대를 요청하고 전원 생성이 확정되면 최초 대표 ID를 Core에 전달합니다.</summary>
        /// <param name="eventId">Core에서 재시도할 때도 유지하는 사건 ID입니다.</param>
        /// <param name="thresholdPercent">스테이지 설정에서 분대를 조회할 점유율 단계입니다. 단위는 퍼센트입니다.</param>
        /// <param name="actor">최초 생성 순서의 첫 번째 ID입니다. 이미 사망한 경우에도 대표 ID는 유지됩니다.</param>
        /// <param name="reason">분대 설정 오류나 생성 결과를 확인할 수 없는 이유입니다.</param>
        /// <returns>공통 서비스 응답과 실제 생성 기록이 같은 분대의 전원 생성을 확인하면 true입니다.</returns>
        internal bool TrySubmitFieldBoss(Guid eventId, int thresholdPercent, out EntityId actor, out string reason)
        {
            actor = default;
            if (!TryGetFieldBossPlan(thresholdPercent, out var plan, out reason)) return false;

            var response = SubmitEventRequest(plan, plan.Origin, eventId, EncounterRequestSource.StageProgression);
            if (response.Status != EncounterRequestStatus.Spawned)
            {
                reason = string.IsNullOrEmpty(response.Reason) ? response.Status.ToString() : response.Reason;
                return false;
            }

            // 공통 응답에는 수량만 있습니다. 같은 사건의 실제 생성 기록이 없으면 대표 ID를 추정하지 않습니다.
            if (!TryGetFieldBossResult(eventId, out var result) || result.PresetId != plan.PresetId.Value ||
                !result.Succeeded || result.ActorIds.Count != response.SpawnedCount || result.ActorIds[0].IsEmpty)
            {
                reason = "FieldBossSpawnUnconfirmed/" + thresholdPercent;
                return false;
            }
            actor = result.ActorIds[0];
            return true;
        }

        /// <summary>현재 시도에서 전원 생성이 확정된 사건의 최초 결과를 조회합니다.</summary>
        /// <param name="eventId">Core가 발급한 사건 ID입니다.</param>
        /// <param name="result">처치 후에도 유지되는 최초 생성 결과입니다. 기록이 없으면 null입니다.</param>
        /// <returns>복원 또는 매치 종료로 초기화되지 않은 성공 기록이 있으면 true입니다.</returns>
        internal bool TryGetFieldBossResult(Guid eventId, out FieldBossSpawnResult result)
            => _fieldBossResults.TryGetValue(eventId, out result);

        /// <summary>Core가 사망을 알린 사건에서만 구성원을 제거하고 다른 사건이나 중복 사망은 무시합니다.</summary>
        /// <param name="eventId">현재 전투 중인 사건 ID입니다.</param>
        /// <param name="actor">실제 사망한 개체 ID입니다.</param>
        /// <returns>이 사망이 해당 사건의 마지막 처치일 때만 true입니다.</returns>
        internal bool RecordFieldBossDeath(Guid eventId, EntityId actor)
            => TryGetFieldBossResult(eventId, out var result) && result.RecordDeath(actor);

        /// <summary>
        /// SpawnEventPreset이 스테이지의 승인된 요청을 전달합니다. 실패한 위치는 실행기가 순서대로 재시도합니다.
        /// 생성이 확정된 사건은 이후 일부 개체가 사라져도 다시 생성하지 않습니다.
        /// </summary>
        /// <returns>한 지점에서 전원이 생성됐거나 같은 사건의 기존 성공 결과를 찾으면 true입니다.</returns>
        private bool SpawnFieldBossPreset(BattlefieldSpatialSnapshot battlefield, RegionGridSnapshot region, string preset,
            int sets, EncounterExecutionContext context, out string result, out EncounterExecutionSummary summary,
            out FieldBossSpawnResult spawnResult)
        {
            var eventId = context.CauseEventId;
            summary = new EncounterExecutionSummary(0, 0, "PlanRejected");
            // 실행 요청에는 점유율 대신 승인된 프리셋 ID가 들어옵니다. 이 매치에 지정한 두 분대만 허용합니다.
            var plan = _fieldBoss33.Plan?.PresetId.Value == preset ? _fieldBoss33.Plan : _fieldBoss66.Plan;
            if (eventId == Guid.Empty || context.RequestGuid == Guid.Empty || context.MatchId != _matchId ||
                battlefield?.MatchId != _matchId || region?.MatchId != _matchId || context.SquadOrder != preset ||
                context.Placement != null || context.SpawnCancellation.IsCancellationRequested || !CanExecute ||
                plan == null || plan.PresetId.Value != preset ||
                sets != plan.SetCount || context.Origin.Kind != plan.Origin.Kind)
            {
                result = "InvalidFieldBossRequest";
                spawnResult = new FieldBossSpawnResult(eventId, preset, result);
                return false;
            }

            // 하나의 사건에 다른 분대를 끼워 넣을 수 없습니다. 재응답은 생성 이력과 수량에 다시 더하지 않습니다.
            if (TryGetFieldBossResult(eventId, out spawnResult))
            {
                if (spawnResult.PresetId != preset)
                {
                    result = "FieldBossEventConflict";
                    spawnResult = new FieldBossSpawnResult(eventId, preset, result);
                    return false;
                }
                result = "FieldBossAlreadySpawned";
                summary = new EncounterExecutionSummary(0, 0, result);
                return true;
            }
            if (!_spawningFieldBosses.Add(eventId))
            {
                result = "FieldBossSpawnInProgress";
                spawnResult = new FieldBossSpawnResult(eventId, preset, result);
                return false;
            }

            try
            {
                if (!Run(battlefield, region, preset, 0, new SquadSelectionSettings(), null, context, null,
                    out result, out summary, out var actuals, plan.SetCount, plan.CompletionPolicy))
                {
                    // 0마리로 끝난 요청은 저장하지 않아 다음 요청에서 바뀐 전장 상태로 다시 시도할 수 있습니다.
                    var attempts = summary.SpawnDecision?.Plans;
                    if (attempts is { Count: > 0 } && !string.IsNullOrEmpty(attempts[0].ExecutionReason))
                        result = attempts[0].ExecutionReason;
                    spawnResult = new FieldBossSpawnResult(eventId, preset, result);
                    return false;
                }
                spawnResult = new FieldBossSpawnResult(eventId, preset, actuals);
                _fieldBossResults.Add(eventId, spawnResult);
                return true;
            }
            finally
            {
                _spawningFieldBosses.Remove(eventId);
            }
        }
    }
}
