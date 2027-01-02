// Scene의 실제 Enemy 구성과 Core Match·요청·진단·저장 연결을 조립합니다.
// 매치 연결 전에 받은 Core의 시야 조회 함수를 파이프라인에 전달하고, 매치를 해제할 때 참조를 정리합니다.
// Core가 예약한 정규 Wave는 요청 서비스로 들어오고, 독립 Tick은 Update에서 필드 시각을 전달해 검사합니다.
// 두 경로에서 확정한 이벤트는 같은 요청 서비스의 Host 검증을 거쳐 지정한 편성으로 실행합니다.
// App 소유 연결을 직접 개설·종료하지 않으며 Match 해제 때 구독과 요청을 정리합니다.

using TeamHJD.Game.Enemies.Encounter;
using System;
using System.Collections.Generic;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Application;
using TeamHJD.Game.Bootstrap.SceneComposition;
using UnityEngine;
using UnityEngine.Serialization;

/// <summary>
/// 현재 매치의 전장과 시야 조회 함수를 연결하고 검증된 요청을 EncounterPipeline에 전달합니다.
/// 네트워크 연결과 자동 생산은 Core에서 시작하며 이 어댑터는 테스트 UI를 열지 않습니다.
/// </summary>
[DisallowMultipleComponent]
public sealed partial class EncounterSceneBinding : MonoBehaviour, IEncounterDebugCommandTarget, IAppOwnedEncounterMatchConsumer,
    IEncounterPlayerViewConsumer, IGameDiagnosticsSource, IOriginAwareEncounterExecutor, IEncounterRequestService, IRandomConsumer
{
    [SerializeField, Min(1), FormerlySerializedAs("initialEnemyLimit")]
    [Tooltip("수동 진단 요청의 마릿수 상한입니다. 정규 생산은 Core의 encounterProduction 설정을 사용합니다.")]
    private int manualEnemyLimit = 500;

    [Header("전체 스폰 예산")]
    [SerializeField] private RegionSceneBinding regionBinding;
    [Tooltip("점유율 0%일 때 사용하는 요청당 예산입니다.")]
    [SerializeField, Min(1), InspectorName("기본 예산")] private int spawnBudget = 20;
    [SerializeField, Min(1), InspectorName("최대 예산")] private int maximumSpawnBudget = 100;
    [SerializeField, Min(1)]
    [Tooltip("Static 모드에서 스폰 요청 1회당 증가할 수 있는 최대 예산")]
    private int staticBudgetIncreasePerRequest = 5;

    [Header("편성 선택 규칙")]
    [SerializeField] private SquadSelectionSettings selectionSettings = new();
    public SquadSelectionSettings SelectionSettings => selectionSettings;
    [SerializeField] private EncounterAdditionalSpawnSettings additionalSpawns = new EncounterAdditionalSpawnSettings();

    private INetworkConnectionStatus _network;
    private EncounterPipeline _pipeline;
    private MatchId _boundMatchId;
    private Func<BattlefieldSpatialSnapshot> _snapshotProvider;
    // 화면은 이동하거나 바뀔 수 있으므로 매치 동안 조회 함수만 보관하고 자동 편성 요청마다 Collector가 호출합니다.
    private Func<MatchId, IReadOnlyList<Rect>> _getPlayerViewBounds;
    private EncounterRequestService _requests;
    private IRandomSource _squadRandom;
    private readonly EncounterBudgetSettings _runtimeBudgetSettings = new();
    private EnemySpawnExecutor _spawnExecutor;
    private EnemySquadPresetCatalog _squadCatalog;
    private static readonly PlayerId LocalIssuer = new PlayerId("local-player");
    private PlayerId _authorityIssuer = LocalIssuer;
    private bool _appOwnedNetwork;
    private readonly Queue<GameDiagnosticEvent> _diagnostics = new Queue<GameDiagnosticEvent>();
    private int _retainedDecisionCount;
    private long _diagnosticSequence;
    private long _requestSequence;
    private double _gameStartTime;
    private double _realStartTime;
    public event Action<GameDiagnosticEvent> DiagnosticEmitted;
    public IReadOnlyList<GameDiagnosticEvent> RecentDiagnostics => _diagnostics.ToArray();
    public long DroppedDiagnosticCount { get; private set; }
    public MatchId BoundMatchId => _boundMatchId;
    public double GameSeconds => _snapshotProvider == null ? 0d : _spawnClock?.ElapsedSeconds ?? Math.Max(0d, Time.timeAsDouble - _gameStartTime);
    public double RealSeconds => _snapshotProvider == null ? 0d : Math.Max(0d, Time.realtimeSinceStartupAsDouble - _realStartTime);
    public int ActiveEnemyCount => _pipeline?.Executor != null ? _pipeline.Executor.CountForMatch(_boundMatchId) : 0;
    public int UnattributedEnemyCount => _pipeline?.Executor != null ? _pipeline.Executor.SpawnedEnemyCount - ActiveEnemyCount : 0;
    /// <summary>명시 테스트 도구가 App의 연결 소유권을 침범하지 않도록 조회합니다.</summary>
    public bool IsAppNetworkOwned => _appOwnedNetwork;
    public bool IsServer => _network != null && _network.IsServer;
    public bool IsClient => _network != null && _network.IsClient;
    public bool IsListening => _network != null && _network.IsListening;

    /// <summary>편성 선택에 사용할 Match 난수를 연결한다.</summary>
    public IDisposable BindRandom(IRandomStreams random)
    {
        return RandomBinding.Bind(random, "enemy/squad-selection", ref _squadRandom);
    }

    /// <summary>Host에서 필드 시간이 흐르는 동안 현재 시각을 전달합니다. 실제 검사 간격은 이벤트 정책마다 다릅니다.</summary>
    private void Update()
    {
        if (IsServer && _spawnClock != null && FieldCanAdvance)
            _pipeline?.TickEvents(_spawnClock.ElapsedSeconds, _environmentProvider);
    }

    /// <summary>이벤트를 검사하거나 요청하기 전에 Host 권한과 현재 씬의 적 생성기 연결을 확인합니다.</summary>
    /// <returns>매치가 진행 중이고 현재 씬에서 적을 생성할 수 있으면 <see langword="true"/>입니다.</returns>
    private bool CanSubmitEvent() => isActiveAndEnabled && IsServer && FieldCanAdvance &&
        !_spawnGameplay.IsCancellationRequested && _requests != null && _spawnSources != null &&
        _sceneExecutor != null && _pipeline?.Executor == _sceneExecutor && _sceneExecutor.CanSpawn;

    /// <summary>바인딩이 비활성화되면 이벤트별 예고와 대기 중인 스폰 요청을 취소합니다.</summary>
    private void OnDisable()
    {
        _pipeline?.Events.CancelPending();
        CancelScheduledEncounters();
    }

    /// <summary>Core가 매치 연결 전에 시야 조회 함수를 전달하고, 매치를 해제한 뒤 연결을 정리합니다.</summary>
    /// <param name="source">플레이어별 필드 화면을 월드 XY 사각형으로 반환하는 함수입니다. null이면 시야 제한을 적용하지 않습니다.</param>
    public void SetPlayerViewSource(Func<MatchId, IReadOnlyList<Rect>> source)
    {
        _getPlayerViewBounds = source;
    }

    /// <summary>호출자가 소유한 Match의 최신 전장 조회 경로를 연결합니다. 연결만으로 스폰하지 않습니다.</summary>
    public void BindMatch(MatchId matchId, Func<BattlefieldSpatialSnapshot> snapshotProvider)
        => BindAuthorityMatch(matchId, LocalIssuer, snapshotProvider);

    /// <summary>
    /// Core 조립부가 연결 소유권을 명시합니다. 이 어댑터는 연결을 열거나 닫지 않습니다.
    /// </summary>
    public void UseAppNetworkOwnership(INetworkConnectionStatus connection)
    {
        if (connection == null) throw new ArgumentNullException(nameof(connection));
        if (_snapshotProvider != null && (!_appOwnedNetwork || !ReferenceEquals(_network, connection)))
            throw new InvalidOperationException("Transfer connection ownership before binding a Match.");
        _network = connection;
        _appOwnedNetwork = true;
    }

    /// <summary>조립부 또는 명시 시험 도구가 읽기 상태만 전달합니다. 연결의 생성·종료·Dispose는 하지 않습니다.</summary>
    public void SetNetworkConnection(INetworkConnectionStatus connection)
    {
        if (connection == null) throw new ArgumentNullException(nameof(connection));
        if (_snapshotProvider != null && !ReferenceEquals(_network, connection))
            throw new InvalidOperationException("Unbind the Match before replacing its network connection.");
        if (_appOwnedNetwork && !ReferenceEquals(_network, connection))
            throw new InvalidOperationException("The App-owned connection cannot be replaced by a Scene or test tool.");
        _network = connection;
    }

    /// <summary>
    /// Core에서 전달한 권위 Match와 최신 전장 조회 경로를 연결한다.
    /// </summary>
    public void BindAuthorityMatch(MatchId matchId, PlayerId authorityPlayerId,
        Func<BattlefieldSpatialSnapshot> snapshotProvider)
    {
        if (matchId.IsEmpty) throw new ArgumentException("Encounter requires a Match ID.", nameof(matchId));
        if (authorityPlayerId.IsEmpty) throw new ArgumentException("An authority participant is required.", nameof(authorityPlayerId));
        if (snapshotProvider == null) throw new ArgumentNullException(nameof(snapshotProvider));
        if (_snapshotProvider != null) throw new InvalidOperationException("Encounter is already bound to a Match.");
        if (_environmentProvider != null && _environmentMatch != matchId)
            throw new InvalidOperationException("Environment and Encounter must belong to the same Match.");
        if (!_spawnContextMatch.IsEmpty && _spawnContextMatch != matchId)
            throw new InvalidOperationException("Spawn sources and Encounter must belong to the same Match.");

        _boundMatchId = matchId;
        _authorityIssuer = authorityPlayerId;
        _snapshotProvider = snapshotProvider;
        // 자동 Encounter는 Host 시스템 요청입니다. Client의 임의 적 생성 권한은 부여하지 않습니다.
        _requests = new EncounterRequestService(matchId, snapshotProvider,
            () => IsServer,
            issuer => issuer == _authorityIssuer, this, environment: _environmentProvider,
            resolveOrigin: origin => _spawnSources?.Resolve(origin));
        _gameStartTime = Time.timeAsDouble;
        _realStartTime = Time.realtimeSinceStartupAsDouble;
        _requestSequence = 0;
        EnsurePipeline();
        Emit(GameDiagnosticKind.MatchStarted, null, message: "Match bound");
    }

    /// <summary>현재 매치를 해제할 때 이벤트 예고와 지연 요청을 취소하고 생성한 적과 정책 인스턴스를 정리합니다.</summary>
    public void UnbindMatch(MatchId matchId)
    {
        if (_snapshotProvider == null || _boundMatchId != matchId) return;
        _pipeline?.Events.CancelPending();
        CancelScheduledEncounters();
        _requests?.Dispose();
        _requests = null;
        try
        {
            // Match가 소유한 적만 정리합니다. NGO 연결의 종료는 Core 또는 명시 테스트 소유자가 결정합니다.
            _pipeline?.Executor?.DespawnForMatch(matchId);
            Emit(GameDiagnosticKind.MatchEnded, null, message: "Match unbound; Feature actors released");
        }
        finally
        {
            if (_pipeline?.Executor != null)
            {
                _pipeline.Executor.LifecycleObserved -= OnEnemyLifecycleObserved;
                if (ReferenceEquals(_pipeline.Executor.SummonRequests, this)) _pipeline.Executor.SummonRequests = null;
                _pipeline.Executor.SpawnPointList.ResetRegionGroups();
            }
            _pipeline = null;
            _snapshotProvider = null;
            _getPlayerViewBounds = null;
            UnbindEnvironment(matchId);
            UnbindSpawnContext(matchId);
            _boundMatchId = default;
        }
    }

    private void OnDestroy()
    {
        if (_snapshotProvider != null) UnbindMatch(_boundMatchId);
        if (_pipeline?.Executor != null)
            _pipeline.Executor.LifecycleObserved -= OnEnemyLifecycleObserved;
    }

    /// <summary>Debug Window가 현재 Match snapshot을 전달하고 Encounter 요청을 시작합니다.</summary>
    public bool CanRequestEncounter(out string reason)
    {
        if (!FieldCanAdvance) { reason = "필드 정지 중에는 새 Encounter를 실행하지 않습니다."; return false; }
        if (_network == null)
        {
            reason = "Core 네트워크 상태가 연결되지 않았습니다.";
            return false;
        }

        if (!ResolveSpawnSetup())
        {
            reason = "EnemySpawnExecutor 또는 EnemySquadPresetCatalog가 없습니다.";
            return false;
        }
        EnsurePipeline();

        if (!IsListening || !IsServer)
        {
            reason = "Host/Server를 명시적으로 시작한 뒤 Encounter를 요청하세요.";
            return false;
        }

        reason = "Host 준비됨. 현재 Match의 최신 Snapshot으로 요청합니다.";
        return true;
    }

    /// <summary>수동 UI·테스트 호출이 공통 자동 계획을 한 번 요청합니다. 정규 생산 예약은 변경하지 않습니다.</summary>
    public bool RequestSpawn(out string result)
    {
        if (!CanRequestEncounter(out result)) return false;
        if (_requests == null || _boundMatchId.IsEmpty || _authorityIssuer.IsEmpty)
        { result = "현재 Match 요청 서비스가 준비되지 않았습니다."; return false; }
        var request = EncounterRequest.Automatic(
            new MatchRequestContext(_boundMatchId, Guid.NewGuid(), _authorityIssuer),
            manualEnemyLimit, EncounterRequestSource.RuntimeUI);
        EncounterRequestResult response = Submit(request, _authorityIssuer);
        result = response.Reason;
        return response.HasSpawned;
    }

    /// <summary>
    /// 현재 Region Binding에서 읽은 자료가 권위 Match에 속하는지 확인한다.
    /// </summary>
    private bool TryReadRegion(out RegionGridSnapshot region, out string reason)
    {
        region = null;
        try
        {
            region = regionBinding != null ? regionBinding.Source?.Snapshot : null;
        }
        catch (ObjectDisposedException)
        {
            reason = "지역 정보의 Match가 종료되었습니다.";
            return false;
        }

        if (region == null)
        {
            reason = "현재 Match의 지역 정보가 연결되지 않았습니다.";
            return false;
        }

        // Registry가 지점 갱신을 처리하고, 새 Region 정의가 오면 그룹을 재구성한다.
        if (_pipeline?.Executor != null &&
            region.MatchId == _boundMatchId)
        {
            var registry = _pipeline.Executor.SpawnPointList;
            if (region.Mode == RegionPolicyMode.Static)
            {
                registry.InitializeRegionGroups(region);
            }
            else if (registry.IsRegionGroupsInitialized)
            {
                // Dynamic 전환 시 이전 Static Region의 그룹과 제한을 해제한다.
                registry.ResetRegionGroups();
            }
        }

        reason = null;
        return true;
    }

    /// <summary>Host 권한을 확보한 뒤 Match 공간 snapshot과 고정 프리셋 요청을 전달합니다.</summary>
    public bool TryRequestEncounter(
        BattlefieldSpatialSnapshot snapshot,
        string squadOrder,
        int maxEnemyCount,
        out string result)
        => TryRequestEncounter(snapshot, squadOrder, maxEnemyCount, EncounterRequestSource.DebugWindow, out result);

    /// <summary>
    /// 현재 Match의 최신 전장 자료로 지정된 편성 요청을 공통 서비스에 전달한다.
    /// </summary>
    public bool TryRequestCurrentEncounter(string squadOrder, int maxEnemyCount,
        EncounterRequestSource source, out string result)
    {
        BattlefieldSpatialSnapshot snapshot = null;
        try { snapshot = _snapshotProvider?.Invoke(); }
        catch (ObjectDisposedException) { /* 종료된 provider는 snapshot 없는 요청으로 명확히 거부합니다. */ }
        return TryRequestEncounter(snapshot, squadOrder, maxEnemyCount, source, out result);
    }

    public bool TryRequestEncounter(BattlefieldSpatialSnapshot snapshot, string squadOrder,
        int maxEnemyCount, EncounterRequestSource source, out string result)
    {
        if (snapshot == null || _requests == null || snapshot.MatchId != _boundMatchId)
        {
            result = "현재 바인딩된 Match가 아닙니다.";
            ReportRejectedRequest(source, squadOrder, result, Guid.NewGuid(), snapshot: snapshot);
            return false;
        }
        if (string.IsNullOrWhiteSpace(squadOrder) || squadOrder.Trim().Length > 128 || maxEnemyCount < 1 || !Enum.IsDefined(typeof(EncounterRequestSource), source))
        {
            result = "Preset·생성 예산·출처를 확인하세요.";
            ReportRejectedRequest(source, squadOrder, result, Guid.NewGuid(), snapshot: snapshot);
            return false;
        }
        var request = new EncounterRequest(new MatchRequestContext(_boundMatchId, Guid.NewGuid(), _authorityIssuer),
            new DefinitionId(squadOrder.Trim()), maxEnemyCount, source);
        EncounterRequestResult response = Submit(request, _authorityIssuer);
        result = response.Reason;
        return response.HasSpawned;
    }

    /// <summary>
    /// 검증된 요청자를 공통 Encounter 서비스에 전달하고 요청 결과를 반환한다.
    /// </summary>
    public EncounterRequestResult Submit(EncounterRequest request, PlayerId verifiedIssuer)
    {
        if (request == null) throw new ArgumentNullException(nameof(request));
        var response = _requests != null ? _requests.Submit(request, verifiedIssuer) :
            new EncounterRequestResult(request.Context.RequestId, 0, 0, EncounterRequestStatus.MatchUnavailable);
        if (!response.IsReplay && response.Status != EncounterRequestStatus.InProgress &&
            response.Status != EncounterRequestStatus.Spawned && response.Status != EncounterRequestStatus.PartialSpawn &&
            (response.ExecutionSequence == 0 || response.ExecutionSequence > _requestSequence || response.Status == EncounterRequestStatus.ExecutionFailed))
        {
            _requestSequence = Math.Max(_requestSequence, response.ExecutionSequence);
            ReportRejectedRequest(request.Source, request.PresetId.Value, response.Status + ": " + response.Reason,
                request.Context.RequestId, request.CauseEventId, request.Origin, response.ExecutionSequence, response.SnapshotRevision,
                countsUnknown: !response.HasKnownExecutionCounts);
        }
        return response;
    }
    /// <summary>
    /// 실행 전 거부된 요청을 실제 생성과 구분해 진단 자료로 전달한다.
    /// </summary>
    private void ReportRejectedRequest(EncounterRequestSource source, string preset, string reason, Guid request,
        Guid cause = default, EncounterSpawnOrigin origin = null, long executionSequence = 0, long revision = 0,
        BattlefieldSpatialSnapshot snapshot = null, bool countsUnknown = false)
    {
        // 실행 전 거부에는 가짜 실행 번호를 배정하지 않습니다. 닫힌 Match 기록도 다시 열지 않습니다.
        if (_requests == null || _snapshotProvider == null || _boundMatchId.IsEmpty) return;
        if (snapshot != null && snapshot.MatchId == _boundMatchId) revision = snapshot.Revision;
        if (!Enum.IsDefined(typeof(EncounterRequestSource), source)) source = EncounterRequestSource.Unspecified;
        var context = new EncounterExecutionContext(_boundMatchId, executionSequence, revision, source, preset ?? "",
            requestGuid: request, causeEventId: cause, origin: origin);
        Emit(GameDiagnosticKind.RequestFailed, context, message: reason, countsUnknown: countsUnknown);
    }

    EncounterRequestResult IEncounterExecutor.Execute(EncounterRequest request, BattlefieldSpatialSnapshot snapshot, long executionSequence)
        => Execute(request, snapshot, null, executionSequence);

    public EncounterRequestResult Execute(EncounterRequest request, BattlefieldSpatialSnapshot snapshot,
        MatchEnvironmentSnapshot environment, long executionSequence)
        => Execute(request, snapshot, environment, null, executionSequence);

    /// <summary>
    /// 승인된 요청과 환경·배치 정보를 묶어 Pipeline에 전달합니다. 프리셋 세트 수가 양수이면 이벤트 편성으로 실행합니다.
    /// 정규 자동 요청과 이벤트 요청은 각각의 생성 결과를 기록합니다.
    /// </summary>
    /// <param name="request">Host가 확인한 요청자와 출현할 편성, 원인 ID를 담은 요청입니다.</param>
    /// <param name="snapshot">요청 시점의 전장 상태입니다.</param>
    /// <param name="environment">편성 선택에 사용할 낮밤과 날씨입니다.</param>
    /// <param name="placement">요청 서비스가 확인한 출현 위치입니다. 자동 편성에서는 비어 있습니다.</param>
    /// <param name="executionSequence">요청 서비스가 이번 실행에 부여한 순번입니다.</param>
    /// <returns>이번 요청의 상태와 생성 수량입니다. 실행할 수 없는 경우에는 거절 사유를 포함합니다.</returns>
    public EncounterRequestResult Execute(EncounterRequest request, BattlefieldSpatialSnapshot snapshot,
        MatchEnvironmentSnapshot environment, EncounterSpawnPlacement placement, long executionSequence)
    {
        if (request.EventPresetSetCount > 0 && (_authorityIssuer.IsEmpty || request.Context.IssuerId != _authorityIssuer))
            return new EncounterRequestResult(request.Context.RequestId, executionSequence, snapshot.Revision,
                EncounterRequestStatus.Unauthorized, environmentRevision: environment?.Revision ?? 0);
        if (!FieldCanAdvance) return new EncounterRequestResult(request.Context.RequestId, executionSequence,
            snapshot.Revision, EncounterRequestStatus.NotReady, reason: "FieldPaused");
        var cancellation = request.Origin.Kind == SpawnOriginKind.DynamicSource
            ? _spawnSources.GetSourceCancellation(request.Origin.Source) : _spawnGameplay;
        var context = new EncounterExecutionContext(_boundMatchId, checked(++_requestSequence), snapshot.Revision,
            request.Source, request.PresetId.Value, environment, request.Context.RequestId, request.CauseEventId,
            placement, _spawnSeed, cancellation, request.Origin, _captureTrend?.Invoke() ?? default);
        string spawnLimit = request.EventPresetSetCount > 0
            ? $"eventSets={request.EventPresetSetCount}"
            : $"maxCount={request.MaximumEnemyCount}, baseBudget={spawnBudget}";
        Emit(GameDiagnosticKind.RequestStarted, context,
            message: $"request={request.Context.RequestId:N}, preset={request.PresetId}, {spawnLimit}");
        EnsurePipeline();
        if (!TryReadRegion(out RegionGridSnapshot region, out string reason) || _pipeline == null)
        {
            if (_pipeline == null) reason = "현재 Match의 Enemy 실행 구성이 준비되지 않았습니다.";
            Emit(GameDiagnosticKind.RequestFailed, context, message: reason);
            return new EncounterRequestResult(request.Context.RequestId, executionSequence, snapshot.Revision,
                EncounterRequestStatus.NotReady, reason: reason);
        }
        string result;
        EncounterExecutionSummary summary;
        FieldBossSpawnResult fieldBossResult = null;
        bool prepared = _pendingSpawns.TryGetValue(request.Context.RequestId, out var pending) && pending.Prepared != null;
        bool succeeded = prepared
            ? _pipeline.ExecutePrepared(snapshot, region, pending.Prepared, context, out result, out summary)
            : request.EventPresetSetCount > 0
            ? _pipeline.SpawnEventPreset(snapshot, region, request.PresetId.Value, request.EventPresetSetCount,
                context, out result, out summary, out fieldBossResult)
            : request.UsesAutomaticComposition
            ? _pipeline.SpawnRequest(snapshot, region, request.MaximumEnemyCount, selectionSettings,
                _squadRandom, context, out result, out summary, environmentProfile)
            : _pipeline.SpawnRequest(snapshot, region, request.PresetId.Value, request.MaximumEnemyCount,
                context, out result, out summary, selectionSettings.logSelectionDecisions, environmentProfile);
        Emit(succeeded ? GameDiagnosticKind.RequestCompleted : GameDiagnosticKind.RequestFailed, context,
            planned: summary.PlannedCount, actual: summary.SpawnedCount, message: summary.ResultCode + ": " + result,
            spawnDecision: summary.SpawnDecision);
        // 재응답에는 최초 생성 수를 돌려주되, 위 진단에는 이번 요청으로 새로 생성한 수만 기록합니다.
        if (fieldBossResult?.Succeeded == true && summary.SpawnedCount == 0)
            return new EncounterRequestResult(request.Context.RequestId, executionSequence, snapshot.Revision,
                EncounterRequestStatus.Spawned, fieldBossResult.ActorIds.Count, fieldBossResult.ActorIds.Count,
                result, isReplay: true, environmentRevision: environment?.Revision ?? 0);
        EncounterRequestStatus status = summary.PlannedCount > 0 && summary.SpawnedCount == summary.PlannedCount
            ? EncounterRequestStatus.Spawned : summary.SpawnedCount > 0 ? EncounterRequestStatus.PartialSpawn :
            summary.ResultCode == "UnsupportedDelivery" ? EncounterRequestStatus.UnsupportedDelivery :
            summary.ResultCode == "UnsupportedOrigin" ? EncounterRequestStatus.UnsupportedOrigin :
            summary.ResultCode == "OriginUnavailable" ? EncounterRequestStatus.OriginUnavailable :
            summary.ResultCode == "PlanRejected" ? EncounterRequestStatus.PlanRejected : EncounterRequestStatus.SpawnFailed;
        return new EncounterRequestResult(request.Context.RequestId, executionSequence, snapshot.Revision,
            status, summary.PlannedCount, summary.SpawnedCount, result, environmentRevision: environment?.Revision ?? 0);
    }

    /// <summary>
    /// 요청마다 일반 편성 설정을 갱신합니다. 정책과 요청 서비스는 Pipeline을 처음 만들 때 연결해 검사 사이의 대기 상태를 유지합니다.
    /// </summary>
    private void EnsurePipeline()
    {
        // Inspector 설정은 유지하고 Runtime에 전달할 데이터만 갱신한다.
        _runtimeBudgetSettings.baseBudget = spawnBudget;
        _runtimeBudgetSettings.maximumBudget = maximumSpawnBudget;
        _runtimeBudgetSettings.staticIncreasePerRequest = staticBudgetIncreasePerRequest;
        _runtimeBudgetSettings.additionalSpawns = additionalSpawns;
        if (_boundMatchId.IsEmpty || _snapshotProvider == null) return;
        if (_pipeline != null && _pipeline.HasExecutor) return;
        if (!ResolveSpawnSetup()) return;
        if (_pipeline?.Executor != null)
        {
            _pipeline.Executor.LifecycleObserved -= OnEnemyLifecycleObserved;
            if (ReferenceEquals(_pipeline.Executor.SummonRequests, this)) _pipeline.Executor.SummonRequests = null;
        }
        _pipeline = new EncounterPipeline(_boundMatchId, _spawnExecutor, _squadCatalog, _runtimeBudgetSettings,
            currentRegion: () => regionBinding?.Source?.Snapshot, deferred: this,
            snapshot: _snapshotProvider, getPlayerViewBounds: _getPlayerViewBounds, getUnlockedSquads: GetUnlockedSquads);
        // 이벤트도 일반 요청과 같은 Host 권한과 요청 장부를 사용하도록 현재 매치의 연결을 전달합니다.
        _pipeline.BindEvents(this, _authorityIssuer, CanSubmitEvent, EventSettings);
        _pipeline.BindFieldBossSquads(_stageSettings?.FieldBossSquad33, _stageSettings?.FieldBossSquad66);
        _pipeline.Executor?.SpawnPointList.ResetRegionGroups();
        TryReadRegion(out _, out _);
        if (_pipeline.Executor != null)
        {
            _pipeline.Executor.LifecycleObserved += OnEnemyLifecycleObserved;
            _pipeline.Executor.SummonRequests = this;
        }
    }

    internal bool ResolveSpawnSetup()
    {
        if (_sceneExecutor != null) _spawnExecutor = _sceneExecutor;
        if (_spawnExecutor == null) _spawnExecutor = UnityEngine.Object.FindAnyObjectByType<EnemySpawnExecutor>();
        if (_squadCatalog == null) _squadCatalog = EnemySquadPresetCatalog.Load();
        return _spawnExecutor != null && _spawnExecutor.Catalog != null && _squadCatalog != null;
    }

    private void OnEnemyLifecycleObserved(EnemyLifecycleObservation observation)
    {
        if (observation.Context == null || observation.Context.MatchId != _boundMatchId || _snapshotProvider == null) return;
        Emit(observation.Kind, observation.Context, actual: 1, enemyType: observation.EnemyType,
            point: observation.SpawnPointId, entity: observation.EntityId, message: observation.Reason);
    }

    /// <summary>
    /// 요청 Context와 계획·실제 생성 결과를 공통 진단 사건으로 전달한다.
    /// </summary>
    private void Emit(GameDiagnosticKind kind, EncounterExecutionContext context, int planned = 0, int actual = 0,
        string enemyType = "", string point = "", string entity = "", string message = "", SpawnDecisionSnapshot spawnDecision = null,
        bool countsUnknown = false)
    {
        var observation = new GameDiagnosticEvent(++_diagnosticSequence, _boundMatchId,
            context?.Revision ?? 0, context?.RequestId ?? 0, context?.Source ?? EncounterRequestSource.Unspecified,
            kind, GameSeconds, RealSeconds, enemyType, point, entity, planned, actual, message, context?.SquadOrder ?? "",spawnDecision,
            hasDeathEvents: true, environment: context?.Environment, executionContext: context, isExecutionCountUnknown: countsUnknown);
        if (_diagnostics.Count >= 4096)
        {
            if(_diagnostics.Dequeue().SpawnDecision!=null)_retainedDecisionCount--;
            DroppedDiagnosticCount++;
        }
        if(spawnDecision!=null)
        {
            // 오래된 이벤트 수량은 유지하되 무거운 공간 payload만 제한합니다.
            if(_retainedDecisionCount>=SpawnDecisionSnapshot.MaximumRecordedDecisions)
            {
                var buffered=_diagnostics.ToArray();_diagnostics.Clear();bool removed=false;
                foreach(var item in buffered)
                {
                    if(!removed&&item.SpawnDecision!=null)
                    {_diagnostics.Enqueue(item.WithoutSpawnDecision());removed=true;_retainedDecisionCount--;}
                    else _diagnostics.Enqueue(item);
                }
            }
            _retainedDecisionCount++;
        }
        _diagnostics.Enqueue(observation);
        if (DiagnosticEmitted == null) return;
        foreach (Action<GameDiagnosticEvent> observer in DiagnosticEmitted.GetInvocationList())
            try { observer(observation); } catch (Exception exception) { Debug.LogException(exception, this); }
    }

}
