// Core가 점유율 사건을 결정하면 사용할 분대 설정과 매치별 실행 결과를 관리합니다.
// 1. 씬에서 지정한 프리셋이 실제 카탈로그와 일치하는지 확인합니다.
// 2. 승인된 스테이지 요청은 기존 이벤트 경로에서 일반 지점 하나에 분대 전원을 생성합니다.
// 3. 요청 ID가 달라져도 같은 사건이면 최초 성공 결과를 반환합니다. 생존 및 처치 판정은 하지 않습니다.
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
        }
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
            if (_fieldBossResults.TryGetValue(eventId, out spawnResult))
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
