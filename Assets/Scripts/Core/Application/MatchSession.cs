// Match 하나의 수명과 명령 흐름을 관리합니다.

using System;
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Application
{
    public sealed class MatchSession : IDisposable
    {
        private readonly IModeRules _modeRules;
        private readonly MatchEventBus _eventBus;
        private readonly BattlefieldSpatialRuntime _battlefield;
        private RegionRuntime _regions;
        private MatchEnvironmentRuntime _environment;
        private EncounterSpawnSourceRegistry _spawnSources;
        private RandomService _random;
        private bool _isDisposed;
        private bool _isCompleting;
        public bool IsDisposed => _isDisposed;
        public MatchCompletion Completion { get; private set; }
        public bool IsGameplayRunning => !_isDisposed && State.Phase == MatchPhase.Running && Completion == null;
        public event Action Disposing;

        public MatchConfig Config { get; }
        public MatchState State { get; }
        public BattlefieldSpatialSnapshot Battlefield => _battlefield.Snapshot;
        public IMatchEventStream Events => _eventBus;
        public IRegionGridSource Regions => _regions;
        public IMatchEnvironmentSource Environment => _environment;
        public IEncounterSpawnSourceRegistry SpawnSources => _spawnSources;
        /// <summary>조립된 권위 Match의 공용 난수입니다. Client와 조립 전에는 null입니다.</summary>
        public IRandomStreams Random => _random;

        /// <summary>Core Scene 조립부가 실제 Host 권한과 Match 수명에 난수 서비스를 한 번 연결합니다.</summary>
        public IRandomStreams InitializeRandom(Func<bool> mayUse)
        {
            ThrowIfDisposed();
            if (mayUse == null) throw new ArgumentNullException(nameof(mayUse));
            if (_random != null) throw new InvalidOperationException("Random is already initialized.");
            _random = new RandomService(Config.RandomSeed, () => !_isDisposed && Completion == null && mayUse());
            return _random;
        }

        /// <summary>저장 조립부가 기존 writer 목록과 필수 목록에 core/random을 추가할 때 사용합니다.</summary>
        public ICheckpointParticipant CreateRandomCheckpointParticipant()
        {
            ThrowIfDisposed();
            return new RandomCheckpointParticipant(Config.MatchId, _random ??
                throw new InvalidOperationException("Initialize the authority random service first."));
        }

        /// <summary>씬 조립부가 안전장치 복귀를 시작할 때 현재 매치의 날씨와 다음 추첨에 필요한 난수만 연결합니다.</summary>
        /// <param name="weather">날씨 담당자가 같은 프레임에 캡처한 예고와 타이머를 포함한 자료입니다.</param>
        /// <returns>새 씬에서 같은 복귀를 재시도할 때 앱이 전달할 임시 자료입니다.</returns>
        public RecoveryWeatherSnapshot CaptureRecoveryWeather(CheckpointSection weather)
        {
            ThrowIfDisposed();
            if (_random == null) throw new InvalidOperationException("Initialize the authority random service first.");
            return new RecoveryWeatherSnapshot(weather, _random.Capture());
        }

        public IEncounterSpawnSourceRegistry InitializeSpawnSources(Func<bool> mayWrite, System.Threading.CancellationToken gameplay)
        {
            ThrowIfDisposed();
            if (_spawnSources != null) throw new InvalidOperationException("Spawn sources are already initialized.");
            _spawnSources = new EncounterSpawnSourceRegistry(Config.MatchId, mayWrite, gameplay);
            return _spawnSources;
        }

        public IMatchEnvironmentSource InitializeEnvironment(IMatchClock clock, Func<bool> mayWrite)
        {
            ThrowIfDisposed();
            if (_environment != null) throw new InvalidOperationException("Environment is already initialized.");
            _environment = new MatchEnvironmentRuntime(Config.MatchId, clock, mayWrite);
            return _environment;
        }

        public bool UpdateEnvironment(DefinitionId weather, DefinitionId timeOfDay, IEnumerable<DefinitionId> forecast) =>
            UpdateEnvironment(weather, timeOfDay, forecast, null);

        /// <summary>Scene의 권위 환경 projection이 실제 source와 현재 낮밤 구간 기준을 함께 전달합니다.</summary>
        public bool UpdateEnvironment(DefinitionId weather, DefinitionId timeOfDay, IEnumerable<DefinitionId> forecast,
            DayNightCycle phaseAnchor)
        {
            ThrowIfDisposed();
            if (_environment == null) throw new InvalidOperationException("Initialize environment before updating it.");
            return _environment.TryUpdate(weather, timeOfDay, forecast, phaseAnchor);
        }

        /// <summary>Scene 조립부가 실제 지역 정의를 한 번 연결합니다. RegionRuntime은 Match가 정리합니다.</summary>
        public IRegionGridSource InitializeRegions(RegionGridDefinition definition, RegionPolicyMode mode)
        {
            ThrowIfDisposed();
            if (_regions != null) throw new InvalidOperationException("Regions are already initialized.");
            _regions = new RegionRuntime(Config.MatchId, definition, mode);
            return _regions;
        }

        /// <summary>공간 갱신/Encounter 수집이 호출합니다. 현재 점유를 변경하지 않고 최근 변화만 읽습니다.</summary>
        public RegionCaptureTrend ObserveRegionCapture(Guid epoch, double fieldSeconds)
        {
            ThrowIfDisposed();
            if (_regions == null) return default;
            return _regions.CaptureHistory.Observe(_regions.Snapshot, epoch, fieldSeconds);
        }
        public RegionCaptureTrend CaptureTrend => _regions?.CaptureHistory.Current ?? default;

        internal StageProgression StageProgression { get; set; }
        /// <summary>중간보스가 살아 있는 동안 신규 점유만 막습니다. 기존 셀은 계속 상실할 수 있습니다.</summary>
        public bool IsExpansionSuspended => StageProgression?.IsFieldBossActive == true;

        public RegionUpdateStatus UpdateRegionCapture(RegionGridSnapshot basis, IEnumerable<int> cells,
            RegionCaptureUpdateMode updateMode, RegionChangeKind reason = RegionChangeKind.StateChanged,
            IEnumerable<int> securedRegionIds = null)
        {
            ThrowIfDisposed();
            if (_regions == null) throw new InvalidOperationException("Regions are not initialized.");
            return _regions.TryApply(basis, cells, updateMode, reason, securedRegionIds, IsExpansionSuspended);
        }

        /// <summary>권한을 가진 Scene 조립부가 정적 구역을 엽니다. 확보 진행/점유 셀은 바꾸지 않습니다.</summary>
        public RegionUpdateStatus UnlockRegionsThrough(RegionGridSnapshot basis, int zone)
        {
            ThrowIfDisposed();
            if (_regions == null) throw new InvalidOperationException("Regions are not initialized.");
            return _regions.TryUnlockThrough(basis, zone);
        }

        public void ResetRegions(RegionGridDefinition definition, RegionPolicyMode mode, IEnumerable<int> initialCells,
            IEnumerable<int> unlockedRegionIds = null)
        {
            ThrowIfDisposed();
            if (_regions == null) throw new InvalidOperationException("Regions are not initialized.");
            _regions.Reset(definition, mode, initialCells, unlockedRegionIds);
        }

        internal MatchSession(
            MatchConfig config,
            MatchState state,
            IModeRules modeRules,
            BattlefieldSpatialInput battlefieldInput,
            BattlefieldDynamicSpatialInput dynamicBattlefieldInput,
            BattlefieldGridConfiguration battlefieldGridConfiguration)
        {
            Config = config ?? throw new ArgumentNullException(nameof(config));
            State = state ?? throw new ArgumentNullException(nameof(state));
            if (Config.MatchId != State.MatchId) throw new ArgumentException("Match config and initial state must belong to the same match.", nameof(state));
            _modeRules = modeRules ?? throw new ArgumentNullException(nameof(modeRules));
            _battlefield = new BattlefieldSpatialRuntime(
                State.MatchId,
                battlefieldInput,
                dynamicBattlefieldInput,
                battlefieldGridConfiguration);
            _eventBus = new MatchEventBus();
        }

        public void UpdateBattlefieldParticipants(BattlefieldDynamicSpatialInput dynamicInput)
        {
            ThrowIfDisposed();
            _battlefield.UpdateDynamicInput(dynamicInput);
        }

        public void ReconfigureBattlefieldGrid(BattlefieldGridConfiguration configuration)
        {
            ThrowIfDisposed();
            _battlefield.ReconfigureGrid(configuration);
        }

        public void UpdateBattlefieldTurretLayout(BattlefieldSpatialInput staticInput)
        {
            ThrowIfDisposed();
            _battlefield.UpdateTurretLayout(staticInput);
        }

        public void Start()
        {
            ThrowIfDisposed();
            State.Start();
        }

        public MatchCompletion Complete(MatchOutcome outcome, long eventSequence, MatchEndReason reason = MatchEndReason.None)
        {
            ThrowIfDisposed();
            if (eventSequence < 0) throw new ArgumentOutOfRangeException(nameof(eventSequence));
            if (Completion != null)
            {
                if (Completion.Result.Outcome != outcome) throw new InvalidOperationException("A different final outcome is already committed.");
                return Completion;
            }
            if (_isCompleting || State.Phase != MatchPhase.Running)
                throw new InvalidOperationException("Only a running Match can complete, without reentering completion.");
            _isCompleting = true;
            try
            {
                var result = _modeRules.CreateResult(State, outcome);
                if (result == null) throw new InvalidOperationException("Mode rules must provide a match result.");
                if (result.MatchId != State.MatchId) throw new InvalidOperationException("Mode rules returned a result for another match.");
                if (result.Outcome != outcome) throw new InvalidOperationException("Mode rules changed the requested final outcome.");
                if (reason != MatchEndReason.None)
                    result = new MatchResult(result.MatchId, result.Outcome, result.CompletedWave, result.CompletedAt, reason);
                var rewardReceipt = _modeRules.CreateRewardReceipt(result);
                if (rewardReceipt == null) throw new InvalidOperationException("Mode rules must provide a reward receipt.");
                var completion = new MatchCompletion(result, rewardReceipt);
                State.Complete(result);
                // 관측 실패/재진입에도 동일한 최종 결과를 반환하도록 먼저 보존합니다.
                Completion = completion;
                _eventBus.Publish(new MatchCompleted(State.MatchId, eventSequence, completion));
                return completion;
            }
            finally { _isCompleting = false; }
        }

        public MatchOutcome? EvaluateProgress(MatchProgressSnapshot progress)
        {
            ThrowIfDisposed();
            if (progress == null || progress.MatchId != Config.MatchId)
                throw new ArgumentException("Progress must belong to this Match.", nameof(progress));
            return IsGameplayRunning && _modeRules is IMatchProgressRules rules ? rules.Evaluate(progress) : null;
        }

        public MatchSnapshot CreateSnapshot(long sequence)
        {
            ThrowIfDisposed();
            return State.CreateSnapshot(sequence);
        }

        public void Dispose()
        {
            if (_isDisposed) return;
            _isDisposed = true;
            var errors = new List<Exception>();
            Action handlers = Disposing;
            Disposing = null;
            if (handlers != null)
            {
                // Feature가 먼저 연결을 해제한 뒤 Match 소유 자료를 폐기합니다.
                foreach (Action handler in handlers.GetInvocationList())
                    try { handler(); }
                    catch (Exception exception) { errors.Add(exception); }
            }
            DisposeOwned(() => State.MarkDisposed(), errors);
            DisposeOwned(_eventBus.Dispose, errors);
            DisposeOwned(_battlefield.Dispose, errors);
            if (_environment != null) DisposeOwned(_environment.Dispose, errors);
            if (_spawnSources != null) DisposeOwned(_spawnSources.Dispose, errors);
            if (_random != null) DisposeOwned(_random.Dispose, errors);
            if (_regions != null) DisposeOwned(_regions.Dispose, errors);
            if (errors.Count > 0) throw new AggregateException("Match cleanup failed after releasing all owned resources.", errors);
        }

        private static void DisposeOwned(Action cleanup, List<Exception> errors)
        {
            try { cleanup(); }
            catch (Exception exception) { errors.Add(exception); }
        }

        private void ThrowIfDisposed()
        {
            if (_isDisposed) throw new ObjectDisposedException(nameof(MatchSession));
        }
    }
}
