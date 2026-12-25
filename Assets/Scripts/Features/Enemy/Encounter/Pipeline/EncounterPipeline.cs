// Collector → Processor → Planner → Executor의 호출 순서만 조율합니다.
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
        private readonly Func<RegionGridSnapshot> _currentRegion;
        private IEncounterRequestService _eventRequests;
        private PlayerId _issuer;
        private Func<bool> _canSubmitEvent;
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

        internal void BindEvents(IEncounterRequestService requests, PlayerId issuer, Func<bool> canSubmit,
            EncounterEventSettings settings = null)
        {
            _eventRequests = requests;
            _issuer = issuer;
            _canSubmitEvent = canSubmit;
            if (settings != null) Events.RegisterDefaults(settings, _executor);
        }

        internal CheckpointSection[] CaptureEvents(double now, ICheckpointPayloadCodec codec)
            => Events.Capture(now, _collector, codec);

        internal Action<double> PrepareEventRestore(CheckpointSection[] states, ICheckpointPayloadCodec codec)
            => Events.PrepareRestore(states, _collector, codec);

        internal void TickEvents(double now, Func<MatchEnvironmentSnapshot> environment)
        {
            if (!Events.IsCheckDue(now) || !_canSubmitEvent()) return;
            var region = _currentRegion?.Invoke();
            var current = environment?.Invoke();
            var context = new EncounterEventContext(now, region?.MatchId == _matchId ? region : null,
                current?.MatchId == _matchId ? current : null, _collector);
            SubmitEvents(PlanEvents(EncounterEventTrigger.Tick, context));
        }

        private IReadOnlyList<EncounterEventSpawnPlan> PlanEvents(EncounterEventTrigger trigger, EncounterEventContext context)
        {
            var requirements = _planner.GetRequirements(trigger, context);
            if (requirements == EncounterEventData.None) return Array.Empty<EncounterEventSpawnPlan>();
            _collector.CollectEvents(context, requirements, CapturedSpawnMargin);
            return _planner.PlanEvents(context);
        }

        private void SubmitEvents(IReadOnlyList<EncounterEventSpawnPlan> plans, Guid waveId = default)
        {
            foreach (var plan in plans)
            {
                // Wave는 부모 요청을 공유하고 독립 Tick 사건은 각각 별도의 원인을 갖는다.
                try { SubmitEvent(plan, waveId == Guid.Empty ? Guid.NewGuid() : waveId); }
                catch (Exception error) { UnityEngine.Debug.LogException(error); }
            }
        }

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
                // 대체 위치 탐색이나 재요청 생성에 실패해도 첫 응답은 정책에 전달한다.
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
            // 정규 자동 요청에만 추가 계획을 붙인다. 자식 ForEvent 요청은 이 분기에 진입하지 않는다.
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
