// 일반 편성은 Collector → Processor → Planner → Executor 순서로 처리합니다.
// 이벤트는 정규 Wave 또는 독립 Tick에서 계획한 뒤 각 편성을 공통 요청 서비스에 제출합니다.
// Match/Host 검증 전에는 조회·예산·난수를 사용하지 않으며 실제 결과만 이력에 반영합니다.
// 게임·디버그 요청은 공통 요청 서비스를 거쳐 이 진입점에 도착합니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Enemies.Encounter
{
    public sealed class EncounterPipeline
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

        public EncounterPipeline(MatchId matchId, EnemySpawnExecutor executor, EnemySquadPresetCatalog squads,
            EncounterBudgetSettings settings, Func<RegionGridSnapshot> currentRegion = null)
            : this(matchId, executor, squads, settings, currentRegion, null) { }

        internal EncounterPipeline(MatchId matchId, EnemySpawnExecutor executor, EnemySquadPresetCatalog squads,
            EncounterBudgetSettings settings, Func<RegionGridSnapshot> currentRegion, IEncounterDeferredSpawnSink deferred,
            Func<BattlefieldSpatialSnapshot> snapshot = null)
        {
            if (matchId.IsEmpty) throw new ArgumentException("A Match ID is required.", nameof(matchId));
            _matchId = matchId;
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _deferred = deferred;
            _executor = executor != null ? executor : throw new ArgumentNullException(nameof(executor));
            _currentRegion = currentRegion;
            _collector = new EncounterCollector(executor, matchId, squads, snapshot);
            _planner = new EncounterPlanner(matchId, squads, executor.Catalog, settings);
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
        internal CheckpointSection[] CaptureEvents(double now, ICheckpointPayloadCodec codec)
            => Events.Capture(now, _collector, codec);

        /// <summary>이벤트별 저장 내용을 검증하고 필드 시계와 적 개체가 복원된 뒤 호출할 함수를 반환합니다.</summary>
        internal Action<double> PrepareEventRestore(CheckpointSection[] states, ICheckpointPayloadCodec codec)
            => Events.PrepareRestore(states, _collector, codec);

        /// <summary>정규 Wave 사이에도 검사 시각이 된 Tick 정책이 있으면 필요한 정보만 수집하고 스폰을 요청합니다.</summary>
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

        /// <summary>이벤트 편성을 지정 위치에 요청하고 마지막으로 확정된 실행 결과를 정책에 한 번 전달합니다.</summary>
        /// <param name="plan">프리셋과 세트 수, 최초 위치 및 대체 위치 탐색 방법을 담은 계획입니다.</param>
        /// <param name="cause">최초 요청과 대체 위치 요청이 공유하는 원인 ID입니다. 요청 ID는 매번 새로 발급합니다.</param>
        internal void SubmitEvent(EncounterEventSpawnPlan plan, Guid cause)
        {
            if (!_canSubmitEvent()) return;
            EncounterRequestResult Submit(EncounterSpawnOrigin origin)
            {
                var request = EncounterRequest.ForEvent(new MatchRequestContext(_matchId, Guid.NewGuid(), _issuer),
                    plan.PresetId, plan.SetCount, origin, cause);
                return _eventRequests.Submit(request, _issuer);
            }

            var response = Submit(plan.Origin);
            try
            {
                // 일부라도 생성됐거나 생성 수가 불명확한 경우 같은 편성을 다시 요청하지 않습니다.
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
            => Run(battlefield, region, null, maximumEnemyCount, settings, random, context, environmentProfile, out result, out summary);

        /// <summary>지정 편성의 게임 사건·디버그 요청을 같은 네 Step으로 처리합니다.</summary>
        public bool SpawnRequest(BattlefieldSpatialSnapshot battlefield, RegionGridSnapshot region,
            string squadOrder, int maximumEnemyCount, EncounterExecutionContext context,
            out string result, out EncounterExecutionSummary summary, bool logBudgetDecisions = false,
            EncounterEnvironmentProfile environmentProfile = null)
            => Run(battlefield, region, squadOrder, maximumEnemyCount,
                new SquadSelectionSettings { logSelectionDecisions = logBudgetDecisions }, null,
                context, environmentProfile, out result, out summary);

        /// <summary>Host 이벤트가 확정한 편성을 공통 수집·계획·실행 경로에 전달합니다.</summary>
        internal bool SpawnEventPreset(BattlefieldSpatialSnapshot battlefield, RegionGridSnapshot region, string preset, int sets,
            EncounterExecutionContext context, out string result, out EncounterExecutionSummary summary)
            => Run(battlefield, region, preset, 0, new SquadSelectionSettings(), null, context, null, out result, out summary, sets);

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

        /// <summary>요청 권한과 자료를 검증한 뒤 수집·가공·계획·실행을 순서대로 연결한다.</summary>
        private bool Run(BattlefieldSpatialSnapshot battlefield, RegionGridSnapshot region, string preset, int maximum,
            SquadSelectionSettings settings, IRandomSource random, EncounterExecutionContext context,
            EncounterEnvironmentProfile environmentProfile, out string result, out EncounterExecutionSummary summary,
            int eventPresetSetCount = 0)
        {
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
            EncounterCollection collected;
            collected = _collector.Collect(battlefield, region, CapturedSpawnMargin,
                collectInternal, _settings.additionalSpawns?.minimumPlayerDistance ?? 8);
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
                environmentProfile, out plan, out result, canDefer, eventPresetSetCount);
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

            IReadOnlyList<SpawnDecisionSnapshot.Actual> actuals = Array.Empty<SpawnDecisionSnapshot.Actual>();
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
            SubmitEvents(plan.EventSpawns, context.RequestGuid);
            return spawned;
        }
    }
}
