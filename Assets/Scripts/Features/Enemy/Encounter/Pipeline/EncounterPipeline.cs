// Collector → Processor → Planner → Executor의 호출 순서만 조율합니다.
// Match/Host 검증 전에는 조회·예산·난수를 사용하지 않으며 실제 결과만 이력에 반영합니다.
// 게임·디버그 요청은 공통 요청 서비스를 거쳐 이 진입점에 도착합니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEngine;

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
            : this(matchId, executor, squads, settings, currentRegion, null, getPlayerViewBounds) { }

        internal EncounterPipeline(MatchId matchId, EnemySpawnExecutor executor, EnemySquadPresetCatalog squads,
            EncounterBudgetSettings settings, Func<RegionGridSnapshot> currentRegion, IEncounterDeferredSpawnSink deferred,
            Func<MatchId, IReadOnlyList<Rect>> getPlayerViewBounds = null)
        {
            if (matchId.IsEmpty) throw new ArgumentException("A Match ID is required.", nameof(matchId));
            _matchId = matchId;
            _settings = settings ?? throw new ArgumentNullException(nameof(settings));
            _deferred = deferred;
            _executor = executor != null ? executor : throw new ArgumentNullException(nameof(executor));
            _collector = new EncounterCollector(executor, getPlayerViewBounds);
            _planner = new EncounterPlanner(matchId, squads, executor.Catalog, settings);
            _execution = new EncounterExecutorStep(executor, currentRegion);
        }

        // 외부 호출과 상태 변경

        internal double AdditionalCooldownRemaining(double now) => _planner.AdditionalCooldownRemaining(now);

        internal void RestoreAdditionalCooldown(double now, double remaining, Guid epoch, Guid grid)
            => _planner.RestoreAdditionalCooldown(now, remaining, epoch, grid);

        internal void RestoreBudget(int budget) => _planner.RestoreBudget(budget);

        internal SpawnDistributionHistory.State CaptureCheckpoint() => _planner.CaptureCheckpoint();

        internal void RestoreCheckpoint(SpawnDistributionHistory.State state, MatchId match) => _planner.RestoreCheckpoint(state, match);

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
            // 일반 자동 편성에만 시야 제한을 요청합니다. 0은 화면 경계까지 차단하고 null은 조회 자체를 생략합니다.
            float? visibilityMargin = preset == null ? settings.visibilityMargin : null;
            EncounterCollection collected = _collector.Collect(battlefield, region, CapturedSpawnMargin,
                collectInternal, _settings.additionalSpawns?.minimumPlayerDistance ?? 8, visibilityMargin);
            EncounterSituation situation = _processor.Process(collected);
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
                return false;
            }

            IReadOnlyList<SpawnDecisionSnapshot.Actual> actuals = Array.Empty<SpawnDecisionSnapshot.Actual>();
            try
            {
                bool spawned = _execution.Execute(collected, plan, context, CapturedSpawnMargin, out result, out summary, out actuals);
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
                return spawned;
            }
            finally { _planner.RecordExecuted(battlefield, actuals); }
        }
    }
}
