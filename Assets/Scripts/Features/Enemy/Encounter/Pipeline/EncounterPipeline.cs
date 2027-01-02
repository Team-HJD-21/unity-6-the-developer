// 정규 Wave는 전장 상황을 가공한 뒤 이벤트를 먼저 계획하고 일반 편성을 처리한 다음 이벤트를 제출합니다.
// 독립 Tick은 검사 시각이 된 정책에 필요한 자료만 수집합니다. 스폰 계획이 없으면 여기서 끝납니다.
// Wave와 Tick은 상황 이벤트로, Core가 승인한 중간보스는 스테이지 진행 이벤트로 ForEvent 요청을 보냅니다.
// Host 검증을 통과한 요청은 고정 편성으로 이 Pipeline에 다시 들어옵니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEngine;

namespace TeamHJD.Game.Enemies.Encounter
{
    /// <summary>매치별로 일반 편성과 이벤트 스폰의 계획·실행 순서를 조율하고 실제로 생성한 수량을 이력에 반영합니다.</summary>
    public sealed partial class EncounterPipeline
    {
        private readonly MatchId _matchId;
        private readonly EnemySpawnExecutor _executor;
        private readonly EncounterCollector _collector;
        private readonly EncounterProcessor _processor = new EncounterProcessor();
        private readonly EncounterPlanner _planner;
        private readonly EncounterExecutorStep _execution;
        /// <summary>이벤트를 계획할 때와 실제 생성 직전에 현재 매치의 점유 격자를 조회합니다.</summary>
        private readonly Func<RegionGridSnapshot> _currentRegion;
        /// <summary>이벤트 요청의 권한과 중복 여부를 검사하고 실제 생성 결과를 반환하는 서비스입니다.</summary>
        private IEncounterRequestService _eventRequests;
        /// <summary>Host에서 이벤트 스폰을 요청하는 권한자의 플레이어 ID입니다.</summary>
        private PlayerId _issuer;
        /// <summary>검사와 요청 제출 시점에 매치가 유지되고 적을 생성할 수 있는지 확인합니다.</summary>
        private Func<bool> _canSubmitEvent;
        /// <summary>현재 매치의 Planner가 조건 검사와 저장·복원에 사용하는 정책 목록입니다.</summary>
        internal EncounterEventRegistry Events => _planner.Events;
        private double _capturedSpawnMargin;
        private readonly IEncounterDeferredSpawnSink _deferred;
        private readonly EncounterBudgetSettings _settings;

        public bool HasCatalog => _planner.HasCatalog;

        public bool HasExecutor => _executor != null;

        public bool CanExecute => HasExecutor && _executor.CanSpawn;

        public EnemySpawnExecutor Executor => _executor;

        /// <summary>점유 셀에서 일반 스폰을 떨어뜨리는 추가 거리입니다. 월드 XY 단위입니다.</summary>
        public double CapturedSpawnMargin
        {
            get => _capturedSpawnMargin;
            set
            {
                if (double.IsNaN(value) || double.IsInfinity(value) || value < 0) throw new ArgumentOutOfRangeException(nameof(value));
                _capturedSpawnMargin = value;
            }
        }

        internal int CapturedBudget => _planner.CapturedBudget;

        /// <summary>한 매치의 수집, 후보 선정, 편성 계획과 생성을 연결합니다. 시야는 자동 편성 요청을 처리할 때만 읽습니다.</summary>
        /// <param name="matchId">스폰을 허용할 매치의 식별자입니다.</param>
        /// <param name="executor">해당 매치의 스폰 지점과 실제 적 생성을 관리하는 실행기입니다.</param>
        /// <param name="squads">편성 계획에 사용할 분대 프리셋 목록입니다.</param>
        /// <param name="settings">요청별 생성 비용과 추가 출현을 결정할 설정입니다.</param>
        /// <param name="currentRegion">배치 직전에 점유 조건을 다시 검사할 때 사용할 최신 지역 조회 함수입니다.</param>
        /// <param name="getPlayerViewBounds">매치별 필드 시야를 월드 XY 사각형으로 돌려주는 함수입니다. 생략하면 시야 제한을 적용하지 않습니다.</param>
        /// <exception cref="ArgumentException">매치 식별자가 비어 있습니다.</exception>
        /// <exception cref="ArgumentNullException">실행기 또는 예산 설정이 없습니다.</exception>
        public EncounterPipeline(MatchId matchId, EnemySpawnExecutor executor, EnemySquadPresetCatalog squads,
            EncounterBudgetSettings settings, Func<RegionGridSnapshot> currentRegion = null,
            Func<MatchId, IReadOnlyList<Rect>> getPlayerViewBounds = null)
            : this(matchId, executor, squads, settings, currentRegion, deferred: null, getPlayerViewBounds: getPlayerViewBounds) { }

        internal EncounterPipeline(MatchId matchId, EnemySpawnExecutor executor, EnemySquadPresetCatalog squads,
            EncounterBudgetSettings settings, Func<RegionGridSnapshot> currentRegion, IEncounterDeferredSpawnSink deferred,
            Func<BattlefieldSpatialSnapshot> snapshot = null,
            Func<MatchId, IReadOnlyList<Rect>> getPlayerViewBounds = null,
            Func<IReadOnlyCollection<EnemySquadPreset>> getUnlockedSquads = null)
        {
            if (matchId.IsEmpty) throw new ArgumentException("A Match ID is required.", nameof(matchId));
            _matchId = matchId;
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _deferred = deferred;
            _executor = executor != null ? executor : throw new ArgumentNullException(nameof(executor));
            _currentRegion = currentRegion;
            _squads = squads;
            _collector = new EncounterCollector(executor, matchId, squads, snapshot, getPlayerViewBounds);
            _planner = new EncounterPlanner(matchId, squads, executor.Catalog, settings, getUnlockedSquads);
            _execution = new EncounterExecutorStep(executor, currentRegion);
        }

        /// <summary>매치의 요청 서비스와 실행 권한을 연결하고 Inspector 설정을 기본 정책에 전달합니다.</summary>
        /// <param name="requests">일반 스폰과 이벤트 스폰이 함께 사용하는 요청 서비스입니다.</param>
        /// <param name="issuer">요청을 제출할 Host의 플레이어 ID입니다.</param>
        /// <param name="canSubmit">현재 매치에서 스폰 요청을 제출할 수 있는지 확인하는 함수입니다.</param>
        /// <param name="settings">기본 정책에 전달할 설정입니다. 생략하면 기본 정책을 등록하지 않습니다.</param>
        internal void BindEvents(IEncounterRequestService requests, PlayerId issuer, Func<bool> canSubmit,
            EncounterEventSettings settings = null)
        {
            _eventRequests = requests;
            _issuer = issuer;
            _canSubmitEvent = canSubmit;
            if (settings != null) Events.RegisterDefaults(settings, _executor);
        }

        /// <summary>현재 필드 시각을 기준으로 저장에 참여하는 이벤트의 상태를 수집합니다.</summary>
        /// <param name="now">저장 시점의 필드 시계 경과 초입니다.</param>
        /// <param name="codec">각 정책이 자신의 상태를 기록할 때 사용하는 코덱입니다.</param>
        /// <returns>현재 매치의 정책별 ID와 버전이 포함된 저장 데이터입니다.</returns>
        internal CheckpointSection[] CaptureEvents(double now, ICheckpointPayloadCodec codec)
            => Events.Capture(now, _collector, codec);

        /// <summary>적용할 데이터와 롤백용 백업을 각각 같은 절차로 검증합니다.</summary>
        /// <param name="states">복원할 체크포인트 또는 복원 직전 백업에서 읽은 정책별 상태입니다.</param>
        /// <param name="codec">각 정책의 저장 버전과 내용을 확인할 코덱입니다.</param>
        /// <param name="rollback">복원 실패에 대비한 백업이면 현재 시도의 중간보스 생성 결과도 함께 보존합니다.</param>
        /// <returns>적 개체의 복구가 끝난 뒤 해당 시점의 필드 시각을 받아 정책 상태를 적용하는 함수입니다.</returns>
        internal Action<double> PrepareEventRestore(CheckpointSection[] states, ICheckpointPayloadCodec codec, bool rollback = false)
        {
            var restore = Events.PrepareRestore(states, _collector, codec);
            // 재도전은 새 시도이므로 이전 개체 ID를 재사용하지 않습니다. 준비 단계에서는 현재 장부를 바꾸지 않습니다.
            var previousResults = rollback ? _fieldBossResults : null;
            return now =>
            {
                _fieldBossResults = previousResults ?? new Dictionary<Guid, FieldBossSpawnResult>();
                restore(now);
            };
        }

        /// <summary>
        /// Host가 매 프레임 전달한 시각을 가장 빠른 다음 검사 시각과 비교합니다.
        /// 검사할 정책이 없거나 제출 권한이 없으면 지역과 환경을 조회하기 전에 종료합니다.
        /// </summary>
        /// <param name="now">현재 필드 시계의 경과 초입니다.</param>
        /// <param name="environment">검사 시점의 낮밤과 날씨를 조회하는 함수입니다.</param>
        internal void TickEvents(double now, Func<MatchEnvironmentSnapshot> environment)
        {
            if (!Events.IsCheckDue(now) || !_canSubmitEvent()) return;
            var region = _currentRegion?.Invoke();
            var current = environment?.Invoke();
            var context = new EncounterEventContext(now, region?.MatchId == _matchId ? region : null,
                current?.MatchId == _matchId ? current : null, _collector);
            SubmitEvents(PlanEvents(EncounterEventTrigger.Tick, context));
        }

        /// <summary>Planner가 요청한 정보를 한 번 수집한 뒤 같은 검사 자료로 각 정책의 계획을 만듭니다.</summary>
        /// <param name="trigger">이번에 검사할 Wave 또는 Tick입니다.</param>
        /// <param name="context">현재 매치의 시각과 지역, 환경을 담은 검사 자료입니다.</param>
        /// <returns>이번 검사에서 발동한 이벤트의 스폰 계획입니다.</returns>
        private IReadOnlyList<EncounterEventSpawnPlan> PlanEvents(EncounterEventTrigger trigger, EncounterEventContext context)
        {
            var requirements = _planner.GetRequirements(trigger, context);
            if (requirements == EncounterEventData.None) return Array.Empty<EncounterEventSpawnPlan>();
            _collector.CollectEvents(context, requirements, CapturedSpawnMargin);
            return _planner.PlanEvents(context);
        }

        /// <summary>이벤트를 등록 순서대로 제출합니다. 한 계획에서 예외가 발생해도 다음 계획을 처리합니다.</summary>
        /// <param name="plans">Planner가 이번 검사에서 확정한 이벤트 목록입니다.</param>
        /// <param name="waveId">같은 Wave의 이벤트가 공유하는 부모 요청 ID입니다. Tick은 이벤트마다 새 원인 ID를 발급합니다.</param>
        private void SubmitEvents(IReadOnlyList<EncounterEventSpawnPlan> plans, Guid waveId = default)
        {
            foreach (var plan in plans)
            {
                try { SubmitEvent(plan, waveId == Guid.Empty ? Guid.NewGuid() : waveId); }
                catch (Exception error) { UnityEngine.Debug.LogException(error); }
            }
        }

        /// <summary>
        /// 제출 직전에 권한을 잃으면 요청과 결과 통지를 모두 생략합니다.
        /// 첫 응답을 받으면 대체 위치 재시도까지 마친 뒤 마지막으로 확정된 응답을 정책에 한 번 전달합니다.
        /// </summary>
        /// <param name="plan">프리셋과 세트 수, 최초 위치 및 대체 위치 탐색 방법을 담은 계획입니다.</param>
        /// <param name="cause">최초 요청과 대체 위치 요청이 공유하는 원인 ID입니다. 요청 ID는 매번 새로 발급합니다.</param>
        internal void SubmitEvent(EncounterEventSpawnPlan plan, Guid cause)
        {
            if (!_canSubmitEvent()) return;
            EncounterRequestResult Submit(EncounterSpawnOrigin origin)
                => SubmitEventRequest(plan, origin, cause, EncounterRequestSource.SituationEvent);

            var response = Submit(plan.Origin);
            try
            {
                // 위치 불가 또는 생성 실패로 0마리가 확정된 새 요청만 재시도합니다.
                // 이미 처리한 요청이거나 일부라도 생성됐거나 생성 수를 알 수 없으면 중복 방지를 위해 첫 결과만 전달합니다.
                if (!response.HasSpawned && !response.IsReplay &&
                    (response.Status is EncounterRequestStatus.OriginUnavailable or EncounterRequestStatus.SpawnFailed) &&
                    _canSubmitEvent())
                {
                    var alternative = plan.FindAlternative?.Invoke();
                    if (alternative != null) response = Submit(alternative);
                }
            }
            finally
            {
                // 대체 위치 탐색이나 재요청 생성에 실패해도 첫 응답은 정책에 전달합니다.
                plan.OnExecuted?.Invoke(response);
            }
        }

        /// <summary>상황 이벤트와 스테이지 진행 이벤트를 동일한 Host 권한 및 중복 검사 경로로 제출합니다.</summary>
        /// <param name="plan">이벤트에서 확정한 분대와 세트 수입니다.</param>
        /// <param name="origin">이번 시도에 사용할 지정 위치 또는 자동 선정 방식입니다.</param>
        /// <param name="cause">재시도해도 유지하는 사건 ID입니다. 요청 ID는 매 시도마다 새로 발급합니다.</param>
        /// <param name="source">실행 시 상황 이벤트와 스테이지 진행 이벤트를 구분하는 출처입니다.</param>
        /// <returns>공통 요청 서비스에서 확정한 생성 상태와 수량입니다.</returns>
        private EncounterRequestResult SubmitEventRequest(EncounterEventSpawnPlan plan, EncounterSpawnOrigin origin,
            Guid cause, EncounterRequestSource source)
        {
            var request = EncounterRequest.ForEvent(new MatchRequestContext(_matchId, Guid.NewGuid(), _issuer),
                plan.PresetId, plan.SetCount, origin, cause, source);
            return _eventRequests.Submit(request, _issuer);
        }

        // 외부 호출과 상태 변경

        internal double AdditionalCooldownRemaining(double now) => _planner.AdditionalCooldownRemaining(now);

        internal void RestoreAdditionalCooldown(double now, double remaining, Guid epoch, Guid grid)
            => _planner.RestoreAdditionalCooldown(now, remaining, epoch, grid);

        internal void RestoreBudget(int budget) => _planner.RestoreBudget(budget);

        internal SpawnDistributionHistory.State CaptureCheckpoint() => _planner.CaptureCheckpoint();

        internal void RestoreCheckpoint(SpawnDistributionHistory.State state, MatchId match)
            => _planner.RestoreCheckpoint(state, match);

        /// <summary>Core 요청 서비스가 승인한 자동 편성 요청을 현재 전장·공용 난수로 처리합니다.</summary>
        public bool SpawnRequest(BattlefieldSpatialSnapshot battlefield, RegionGridSnapshot region,
            int maximumEnemyCount, SquadSelectionSettings settings, IRandomSource random,
            EncounterExecutionContext context, out string result, out EncounterExecutionSummary summary,
            EncounterEnvironmentProfile environmentProfile = null)
            => Run(battlefield, region, null, maximumEnemyCount, settings, random, context, environmentProfile, out result, out summary, out _);

        /// <summary>지정 편성의 게임 사건·디버그 요청을 같은 네 Step으로 처리합니다.</summary>
        public bool SpawnRequest(BattlefieldSpatialSnapshot battlefield, RegionGridSnapshot region,
            string squadOrder, int maximumEnemyCount, EncounterExecutionContext context,
            out string result, out EncounterExecutionSummary summary, bool logBudgetDecisions = false,
            EncounterEnvironmentProfile environmentProfile = null)
            => Run(battlefield, region, squadOrder, maximumEnemyCount,
                new SquadSelectionSettings { logSelectionDecisions = logBudgetDecisions }, null,
                context, environmentProfile, out result, out summary, out _);

        /// <summary>Host가 승인한 이벤트를 일반 편성 예산과 무관하게 요청한 프리셋의 세트 단위로 배치합니다.</summary>
        /// <param name="battlefield">요청 서비스가 실행 직전에 확인한 전장 스냅샷입니다.</param>
        /// <param name="region">스폰 지점의 점유 여부를 다시 확인할 현재 매치의 격자입니다.</param>
        /// <param name="preset">정책이 선택한 분대 프리셋 ID입니다.</param>
        /// <param name="sets">프리셋에 정의된 전체 편성을 반복할 횟수입니다.</param>
        /// <param name="context">요청 ID와 원인 ID, Host가 확인한 출현 위치를 담은 실행 정보입니다.</param>
        /// <param name="result">생성 내역 또는 요청을 처리하지 못한 이유입니다.</param>
        /// <param name="summary">계획 수량과 실제 생성 수량을 구분한 이번 이벤트의 실행 기록입니다.</param>
        /// <param name="fieldBossResult">스테이지 이벤트의 실제 지점과 개체 ID 또는 실패 사유입니다. 일반 정책 이벤트는 null입니다.</param>
        /// <returns>스테이지 요청은 전원 생성 또는 같은 사건의 성공 결과 재사용 시, 기존 정책은 한 마리 이상 생성 시 true입니다.</returns>
        internal bool SpawnEventPreset(BattlefieldSpatialSnapshot battlefield, RegionGridSnapshot region, string preset, int sets,
            EncounterExecutionContext context, out string result, out EncounterExecutionSummary summary,
            out FieldBossSpawnResult fieldBossResult)
        {
            if (context?.Source == EncounterRequestSource.StageProgression)
                return SpawnFieldBossPreset(battlefield, region, preset, sets, context, out result, out summary, out fieldBossResult);

            fieldBossResult = null;
            return Run(battlefield, region, preset, 0, new SquadSelectionSettings(), null, context, null,
                out result, out summary, out _, sets);
        }

        /// <summary>예고한 편성의 비용과 실행 조건을 재확인하고 실제 생성 이력을 기록한다.</summary>
        internal bool ExecutePrepared(BattlefieldSpatialSnapshot battlefield, RegionGridSnapshot region,
            EncounterDeferredSpawn deferred, EncounterExecutionContext context, out string result, out EncounterExecutionSummary summary)
        {
            summary = new EncounterExecutionSummary(0, 0, "Rejected");
            result = "Prepared Encounter Match/authority is unavailable.";
            if (!CanExecute || battlefield == null || battlefield.MatchId != _matchId || region == null ||
                region.MatchId != _matchId || deferred == null || context.SpawnCancellation.IsCancellationRequested) return false;
            if (_planner.Cost(deferred.Instruction) != deferred.Cost)
            {
                result = "Prepared composition cost changed after its warning.";
                summary = new EncounterExecutionSummary(0, 0, "PlanRejected");
                return false;
            }
            var collected = _collector.Collect(battlefield, region, CapturedSpawnMargin);
            var plan = new EncounterPlan(battlefield, new[] { deferred.Instruction }, Array.Empty<SpawnDecisionSnapshot.Candidate>(),
                "공통 예산 내부 출현 / " + deferred.Reason, "prepared", 0);
            IReadOnlyList<SpawnDecisionSnapshot.Actual> actuals = Array.Empty<SpawnDecisionSnapshot.Actual>();
            try { return _execution.Execute(collected, plan, context, CapturedSpawnMargin, out result, out summary, out actuals); }
            finally { _planner.RecordExecuted(battlefield, actuals); }
        }

        // 내부 처리

        /// <summary>
        /// 요청과 전장이 같은 매치에 속하는지 확인하고 수집한 상황에 맞춰 편성을 계획하고 실행합니다.
        /// 정규 Wave의 자식 이벤트는 각각 별도 요청으로 처리하므로 그 결과는 부모의 생성 수량에 합산하지 않습니다.
        /// </summary>
        /// <param name="battlefield">현재 요청의 편성 및 배치에 사용할 전장 스냅샷입니다.</param>
        /// <param name="region">요청을 시작할 때 확인한 점유 격자입니다. 실제 생성 직전에 최신 격자를 다시 확인합니다.</param>
        /// <param name="preset">지정할 분대 ID입니다. <see langword="null"/>이면 자동으로 편성합니다.</param>
        /// <param name="maximum">일반 요청의 마릿수 상한입니다. 이벤트는 대신 세트 수를 사용합니다.</param>
        /// <param name="settings">일반 편성 선택과 진단 기록에 사용할 설정입니다.</param>
        /// <param name="random">자동 편성에 필요한 매치 난수입니다.</param>
        /// <param name="context">정규 생산과 개별 이벤트를 구분할 요청 출처와 ID, 배치 및 취소 정보입니다.</param>
        /// <param name="environmentProfile">일반 편성에 적용할 환경별 선택 규칙입니다.</param>
        /// <param name="result">실행 내역 또는 거절 이유입니다.</param>
        /// <param name="summary">이번 요청의 계획 수량과 실제 생성 수량, 진단 기록입니다.</param>
        /// <param name="actuals">실행기가 확정한 전체 개체 목록입니다. 진단 기록의 표시 한도와 무관하게 생성 이력과 결과에 사용합니다.</param>
        /// <param name="eventPresetSetCount">이벤트에서 요청한 프리셋 세트 수입니다. 일반 요청은 0입니다.</param>
        /// <param name="completionPolicy">이벤트에서 모든 구성원을 함께 생성해야 하는지 나타냅니다.</param>
        /// <returns>현재 요청으로 적을 한 마리 이상 생성했는지 나타냅니다. 자식 이벤트의 성공 여부는 각 정책이 따로 받습니다.</returns>
        private bool Run(BattlefieldSpatialSnapshot battlefield, RegionGridSnapshot region, string preset, int maximum,
            SquadSelectionSettings settings, IRandomSource random, EncounterExecutionContext context,
            EncounterEnvironmentProfile environmentProfile, out string result, out EncounterExecutionSummary summary,
            out IReadOnlyList<SpawnDecisionSnapshot.Actual> actuals, int eventPresetSetCount = 0,
            SpawnCompletionPolicy completionPolicy = SpawnCompletionPolicy.AllowPartial)
        {
            actuals = Array.Empty<SpawnDecisionSnapshot.Actual>();
            summary = new EncounterExecutionSummary(0, 0, "Rejected");
            result = "현재 Host Match의 전장·지역·요청이 필요합니다.";
            if (battlefield == null || battlefield.MatchId != _matchId || region == null || region.MatchId != _matchId ||
                context == null || context.MatchId != _matchId || !CanExecute) return false;
            if ((maximum <= 0 && eventPresetSetCount <= 0) || settings == null || !settings.IsValid ||
                (preset == null && (random == null || !random.IsAvailable)) ||
                (preset != null && string.IsNullOrWhiteSpace(preset)))
            { result = "편성·생성 상한·Core 난수 설정을 확인하세요."; return false; }
            if (context.SpawnCancellation.IsCancellationRequested)
            {
                result = "The Match/source no longer accepts pending spawns.";
                summary = new EncounterExecutionSummary(0, 0, "OriginUnavailable");
                return false;
            }
            if (preset == null && context.Placement != null)
            {
                result = "Automatic composition currently requires automatic origins; explicit areas require a fixed or prepared composition.";
                summary = new EncounterExecutionSummary(0, 0, "UnsupportedOrigin");
                return false;
            }
            if (context.Placement != null && context.Placement.Origin.Delivery != SpawnDeliveryMode.Immediate)
            {
                result = "The requested delivery requires an Enemy delivery adapter.";
                summary = new EncounterExecutionSummary(0, 0, "UnsupportedDelivery");
                return false;
            }

            bool canDefer = preset == null && _deferred?.CanShowWarning == true;
            bool collectInternal = canDefer && _planner.ShouldCollectAdditional(region, context.CaptureTrend);
            // 일반 자동 편성에만 시야 제한을 요청합니다. 0은 화면 경계까지 차단하고 null은 조회 자체를 생략합니다.
            float? visibilityMargin = preset == null ? settings.visibilityMargin : null;
            EncounterCollection collected = _collector.Collect(battlefield, region, CapturedSpawnMargin,
                collectInternal, _settings.additionalSpawns?.minimumPlayerDistance ?? 8, visibilityMargin,
                collectTurrets: preset == null);
            EncounterSituation situation = _processor.Process(collected);
            // 정규 자동 편성에서만 Wave 조건을 검사해 자식 ForEvent 요청이 새 Wave를 일으키지 않도록 합니다.
            if (preset == null && context.Source == EncounterRequestSource.MatchProduction &&
                context.RequestGuid != Guid.Empty && _eventRequests != null)
            {
                var wave = new EncounterEventContext(context.CaptureTrend.GameSeconds, region, context.Environment,
                    _collector, battlefield);
                situation.EventSpawns = PlanEvents(EncounterEventTrigger.Wave, wave);
            }
            EncounterPlan plan;
            bool planned;
            planned = _planner.TryPlan(situation, preset, maximum, settings, random, context,
                environmentProfile, out plan, out result, canDefer, eventPresetSetCount, completionPolicy);
            if (!planned)
            {
                summary = new EncounterExecutionSummary(0, 0, "PlanRejected", plan == null ? null :
                    new SpawnDecisionSnapshot(battlefield, plan.Candidates, Array.Empty<SpawnDecisionSnapshot.Plan>(),
                        Array.Empty<SpawnDecisionSnapshot.Actual>(), result, plan.Policy, context.Environment,
                        plan.EnvironmentPolicy, context.Placement, plan.PlanningMilliseconds));
                // 일반 편성이 예산 부족 등으로 거절돼도 독립적으로 확정한 이벤트는 실행합니다.
                SubmitEvents(situation.EventSpawns, context.RequestGuid);
                return false;
            }

            bool spawned;
            try
            {
                spawned = _execution.Execute(collected, plan, context, CapturedSpawnMargin, out result, out summary, out actuals);
                if (plan.Deferred != null)
                {
                    bool queued = spawned && _deferred.TrySchedulePrepared(plan.Deferred, context);
                    if (queued)
                    {
                        _planner.RecordAdditionalQueued(context, region);
                        result += " / 추가 출현 예고: " + plan.Deferred.Reason;
                    }
                    else result += " / 내부 추가 출현은 예약되지 않았습니다. 자동 재생성하지 않습니다.";
                }
            }
            finally { _planner.RecordExecuted(battlefield, actuals); }
            // 자식 요청도 같은 Planner를 사용하므로 부모의 실제 생성 이력을 먼저 확정합니다.
            SubmitEvents(plan.EventSpawns, context.RequestGuid);
            return spawned;
        }
    }
}
