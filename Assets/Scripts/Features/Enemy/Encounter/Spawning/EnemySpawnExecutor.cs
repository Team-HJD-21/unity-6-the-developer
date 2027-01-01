// 확정된 분대 명령을 서버에서 실행하고 실제 생성/제거 사실을 발행합니다.
// 자동 위치 이벤트는 Planner가 정한 후보만 순서대로 시도합니다. 지점 문제로 생성한 적이 남지 않았을 때만 다음 후보로 이동합니다.
// 부분 생성은 적마다 배치와 생성을 마치고, 전원 생성은 모든 자리를 확보한 뒤 한 명령 단위로 성공을 확정합니다.
// 취소 또는 예외로 전원 생성에 실패하면 EnemySpawnExecutor.Creation.cs에서 이번 시도만 회수합니다.

using System.Collections.Generic;
using TeamHJD.Game.Presentation.Scene;
using System;
using System.Threading;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using Unity.Netcode;
using UnityEngine;
using UnityEngine.AI;
using Random = UnityEngine.Random;
using TeamHJD.Game.Application;

/// <summary>
/// Planner가 확정한 SpawnInstruction을 서버에서 생성하고 분대에 등록한다.
/// 적 정의에 따라 공동 분대 또는 한 마리씩 독립 분대를 구성한다.
/// 스폰 지점과 적 프리팹을 확인하고, 생성된 적을 분대에 등록한 뒤 NGO로 동기화한다.
/// 생성 수와 프리셋 구성은 다시 결정하지 않는다.
/// </summary>
public partial class EnemySpawnExecutor : NetworkBehaviour, IBattlefieldEnemyPositionSource
{
    /// <summary>
    /// 생성된 적의 네트워크 객체와 분대 소속을 함께 보관한다.
    /// Despawn 시 두 목록을 같은 식별자로 정리하기 위한 서버 측 기록이다.
    /// </summary>
    private readonly struct TrackedEnemy
    {
        public readonly NetworkObject NetworkObject;
        public readonly EnemyController Controller;
        public readonly EnemyNetworkController NetworkController;
        public readonly EnemySquad Squad;
        public readonly EncounterExecutionContext Context;
        public readonly string EnemyType;
        public readonly string SpawnPointId;
        public readonly string EntityId;
        public readonly EnemyHealth Health;

        public TrackedEnemy(
            NetworkObject networkObject,
            EnemyController controller,
            EnemyNetworkController networkController,
            EnemySquad squad, EncounterExecutionContext context, string enemyType, string spawnPointId)
        {
            NetworkObject = networkObject;
            Controller = controller;
            NetworkController = networkController;
            Squad = squad;
            Context = context;
            EnemyType = enemyType;
            SpawnPointId = spawnPointId;
            EntityId = networkObject.GetComponent<SceneEntityIdentity>().EntityId.Value;
            Health = networkObject.GetComponent<EnemyHealth>();
        }
    }

    [SerializeField] private EnemyCatalog enemyList;
    private SpawnPointRegistry _spawnPointList = new();
    private readonly List<GameObject> _spawnSceneRoots = new();
    private readonly List<SpawnPoint> _discoveredSpawnPoints = new();
    private readonly List<EnemySquad> _squads = new();
    private readonly Dictionary<ulong, TrackedEnemy> _spawnedEnemies = new();
    public event Action<EnemyLifecycleObservation> LifecycleObserved;

    /// <summary>기습 유예 시작을 현재 연결된 플레이어에게 알립니다.</summary>
    internal void BroadcastAssassinSpawnWarning()
    {
        if (CanSpawn)
            PlayAssassinSpawnWarningRpc();
    }

    /// <summary>Host와 Client에서 받는 쪽의 로컬 오디오 설정으로 경고음을 재생합니다.</summary>
    [Rpc(SendTo.ClientsAndHost, InvokePermission = RpcInvokePermission.Server)]
    private void PlayAssassinSpawnWarningRpc() => TeamHJD.Game.Presentation.GameAudioManager.Play(
        TeamHJD.Game.Presentation.GameSound.WolfComing, this);

    /// <summary>이 실행기가 추적하는 적 중 지정한 종류의 살아 있는 개체가 있는지 확인합니다.</summary>
    /// <param name="matchId">조회 대상 Match의 ID입니다.</param>
    /// <param name="enemyType">조회할 EnemyDefinition의 ID입니다.</param>
    /// <returns>지정한 Match와 종류에 해당하며, 실제 스폰돼 있고 체력이 양수인 적이 있으면 <see langword="true"/>입니다.</returns>
    internal bool HasLivingEnemy(MatchId matchId, string enemyType)
    {
        foreach (TrackedEnemy enemy in _spawnedEnemies.Values)
            if (enemy.Context?.MatchId == matchId && enemy.EnemyType == enemyType &&
                enemy.NetworkObject != null && enemy.NetworkObject.IsSpawned &&
                enemy.Health != null && enemy.Health.CurrentHealth > 0)
                return true;
        return false;
    }

    /// <summary>
    /// 이 실행기가 추적하는 해당 Match의 적 수를 반환한다. 소환 적도 같은 생성 기록에 포함한다.
    /// </summary>
    public int CountForMatch(MatchId matchId)
    {
        int count = 0;
        foreach (TrackedEnemy enemy in _spawnedEnemies.Values)
            if (enemy.Context != null && enemy.Context.MatchId == matchId &&
                (enemy.Health == null || enemy.Health.CurrentHealth > 0))
                count++;
        return count;
    }

    /// <summary>App 연결은 유지한 채 이 Match가 생성한 적만 서버에서 정리합니다.</summary>
    public int DespawnForMatch(MatchId matchId)
    {
        if (!IsServer || matchId.IsEmpty)
            return 0;
        var selected = new List<ulong>();
        foreach (KeyValuePair<ulong, TrackedEnemy> item in _spawnedEnemies)
            if (item.Value.Context != null && item.Value.Context.MatchId == matchId)
                selected.Add(item.Key);
        List<Exception> errors = null;
        foreach (ulong id in selected)
        {
            try
            {
                if (_spawnedEnemies.TryGetValue(id, out TrackedEnemy enemy) &&
                    enemy.NetworkObject != null && enemy.NetworkObject.IsSpawned)
                    enemy.NetworkObject.Despawn(true);
            }
            catch (Exception error) { (errors ??= new List<Exception>()).Add(error); }
            finally { UntrackEnemy(id); }
        }
        if (errors != null)
            throw new AggregateException("Match Enemy cleanup failed.", errors);
        return selected.Count;
    }

    /// <summary>
    /// Planner와 Executor가 함께 사용하는 스폰 지점 및 점령 상태 목록을 반환한다.
    /// </summary>
    public SpawnPointRegistry SpawnPointList
    {
        get
        {
            // Update마다 전장을 검색하지 않고 계획 요청 직전에 추가/복제/제거를 반영합니다.
            RefreshSpawnPoints();
            return _spawnPointList;
        }
    }

    /// <summary>스폰에 사용하는 몬스터 정의 카탈로그를 반환한다.</summary>
    public EnemyCatalog Catalog => enemyList;

    /// <summary>현재 네트워크 서버 권한으로 실제 생성을 수행할 수 있는지 반환합니다.</summary>
    public bool CanSpawn => IsSpawned && IsServer;

    /// <summary>Executor가 추적 중인 현재 네트워크 적 수를 반환합니다.</summary>
    public int SpawnedEnemyCount => _spawnedEnemies.Count;

    /// <summary>
    /// 현재 네트워크에 생성되어 있는 적의 식별자와 XY 위치만 복사해 반환한다.
    /// </summary>
    public IReadOnlyList<EnemySpatialInput> CaptureEnemyPositions()
    {
        var positions = new List<EnemySpatialInput>(_spawnedEnemies.Count);
        var staleIds = new List<ulong>();
        foreach (KeyValuePair<ulong, TrackedEnemy> enemy in _spawnedEnemies)
        {
            NetworkObject networkObject = enemy.Value.NetworkObject;
            if (networkObject == null || !networkObject.IsSpawned)
            {
                staleIds.Add(enemy.Key);
                continue;
            }
            // 사망 연출 객체는 저장/제거까지 추적하지만 살아있는 적 밀도에는 넣지 않습니다.
            if (enemy.Value.Health != null && enemy.Value.Health.CurrentHealth <= 0) continue;

            Vector3 position = networkObject.transform.position;
            positions.Add(new EnemySpatialInput(
                networkObject.GetComponent<SceneEntityIdentity>().EntityId,
                new BattlefieldPoint(position.x, position.y)));
        }

        foreach (ulong staleId in staleIds)
            UntrackEnemy(staleId);
        return positions.AsReadOnly();
    }

    /// <summary>
    /// 같은 Scene의 SpawnPoint를 수집해 Planner의 계획에 사용할 목록을 초기화한다.
    /// </summary>
    void Awake()
    {
        RefreshSpawnPoints();
    }

    /// <summary>
    /// 부모 이름/Executor 계층과 관계없이 같은 Scene의 모든 지점을 등록합니다.
    /// 다른 Scene의 지점은 포함하지 않습니다.
    /// 비활성 지점도 보관하며, 실제 생성 가능 여부와 공간 배정은 기존 정책이 판단합니다.
    /// </summary>
    public void RefreshSpawnPoints()
    {
        _discoveredSpawnPoints.Clear();
        var scene = gameObject.scene;
        if (!scene.IsValid() || !scene.isLoaded)
        {
            _spawnPointList.Initialize(_discoveredSpawnPoints);
            return;
        }

        _spawnSceneRoots.Clear();
        scene.GetRootGameObjects(_spawnSceneRoots);
        foreach (GameObject root in _spawnSceneRoots)
            foreach (SpawnPoint point in root.GetComponentsInChildren<SpawnPoint>(true))
                _discoveredSpawnPoints.Add(point);
        _spawnPointList.Initialize(_discoveredSpawnPoints);
    }

    /// <summary>
    /// Executor의 네트워크 수명이 끝나면 보관 중인 분대 참조를 비운다.
    /// </summary>
    public override void OnNetworkDespawn()
    {
        foreach (TrackedEnemy enemy in _spawnedEnemies.Values)
        {
            Observe(enemy, GameDiagnosticKind.EnemyRemoved, "Executor shutdown");
            if (enemy.Health != null) enemy.Health.DamageApplied -= OnEnemyDamaged;
            if (enemy.NetworkController != null)
            {
                enemy.NetworkController.Despawned -= OnEnemyDespawned;
                enemy.NetworkController.DeathConfirmed -= OnEnemyDied;
            }
        }

        if (_replicaClockBinding != null) StopCoroutine(_replicaClockBinding);
        _replicaClockBinding = null;
        _replicaClockLease?.Dispose();
        _replicaClockLease = null;
        _squads.Clear();
        _spawnedEnemies.Clear();
        base.OnNetworkDespawn();
    }

    /// <summary>
    /// 적이 NGO에서 제거되면 생성 기록과 분대 소속을 함께 정리한다.
    /// </summary>
    /// <param name="networkObjectId">Despawn된 적의 NGO 식별자.</param>
    private void OnEnemyDespawned(ulong networkObjectId)
    {
        UntrackEnemy(networkObjectId);
    }

    private void OnEnemyDied(ulong networkObjectId)
    {
        if (_spawnedEnemies.TryGetValue(networkObjectId, out TrackedEnemy enemy))
        {
            ReportConfirmedDeath(enemy);
            Observe(enemy, GameDiagnosticKind.EnemyDied, "EnemyHealth confirmed death");
        }
    }

    /// <summary>
    /// 생성 기록을 해제하고 마지막 분대원이 사라졌다면 빈 분대도 제거합니다.
    /// </summary>
    /// <param name="networkObjectId">해제할 적의 NGO 식별자입니다.</param>
    /// <param name="notifyRemoval">성공을 알리기 전에 회수한 개체는 제거 통지도 생략합니다.</param>
    private void UntrackEnemy(ulong networkObjectId, bool notifyRemoval = true)
    {
        if (!_spawnedEnemies.TryGetValue(networkObjectId, out TrackedEnemy enemy))
            return;

        _spawnedEnemies.Remove(networkObjectId);
        if (enemy.Health != null) enemy.Health.DamageApplied -= OnEnemyDamaged;
        if (notifyRemoval) Observe(enemy, GameDiagnosticKind.EnemyRemoved, "Despawn / untracked (not a kill)");
        if (enemy.NetworkController != null)
        {
            enemy.NetworkController.Despawned -= OnEnemyDespawned;
            enemy.NetworkController.DeathConfirmed -= OnEnemyDied;
        }

        enemy.Squad.RemoveMember(enemy.Controller);
        if (enemy.Squad.IsEmpty)
            _squads.Remove(enemy.Squad);
    }

    /// <summary>
    /// 서버에서 분대 생성 명령의 지점·수량·프리팹을 검증하고 적을 생성한다.
    /// 적 정의의 분대 설정에 따라 등록한 뒤 네트워크에 스폰하고 목표를 지정한다.
    /// 계획 후 지점이 점령되어 생성할 수 없게 되었다면 명령을 실행하지 않는다.
    /// </summary>
    /// <param name="spawnInstruction">분대의 스폰 지점과 적별 수량이 담긴 명령.</param>
    public int Execute(SpawnInstruction spawnInstruction)
        => Execute(spawnInstruction, null);

    /// <summary>정책은 그대로 실행하며 관측용 요청 식별자만 생성 기록에 연결합니다.</summary>
    public int Execute(SpawnInstruction spawnInstruction, EncounterExecutionContext context)
        => Execute(spawnInstruction, context, null);

    /// <summary>
    /// EncounterExecutorStep이 전달한 명령을 서버에서 실행하고 실제 생성·실패 결과를 관측자에게 전달합니다.
    /// 부분 생성은 위치를 찾지 못한 적만 건너뜁니다. 전원 생성은 모든 좌표를 먼저 확보하고 최종 성공 시에만 생성 사실을 알립니다.
    /// 자동 위치 이벤트는 분대 구성을 한 번만 검사하고 각 지점을 최대 한 번씩 시도합니다. 지정 위치는 다른 지점으로 바꾸지 않습니다.
    /// </summary>
    /// <param name="spawnInstruction">지점 또는 월드 영역에 배치할 적의 종류와 수량입니다.</param>
    /// <param name="context">현재 매치와 스폰 요청의 실행 정보입니다.</param>
    /// <param name="observeSpawn">실제로 생성한 적의 좌표와 식별자를 전달할 콜백입니다.</param>
    /// <param name="observeFailure">배치 또는 생성 실패 사유를 기록합니다. 대체 지점에서 해결된 실패는 전달하지 않습니다.</param>
    /// <param name="battlefield">좌표가 유효한 전장 범위에 속하는지 검사할 자료입니다.</param>
    /// <param name="currentRegion">각 적을 배치하기 직전에 점유 상태를 다시 조회할 함수입니다.</param>
    /// <param name="captureMargin">점유 영역에서 추가로 확보할 월드 거리입니다.</param>
    /// <param name="preferredTarget">지점별 타깃 목록이 없을 때 첫 지점에만 사용할 우선 타깃입니다.</param>
    /// <param name="targetCandidates">우선 타깃을 배정할 수 없을 때 다시 검색할 후보입니다.</param>
    /// <param name="visibility">일반 자동 편성에서 사용할 시야 제한입니다. 그 외 요청은 기본값으로 실행합니다.</param>
    /// <param name="targetsByPoint">Processor가 수집한 지점별 첫 공격 대상입니다. 지점을 바꾸면 해당 지점의 대상을 사용합니다.</param>
    /// <returns>생성을 확정한 적의 수입니다. 전원 생성 조건을 충족하지 못하면 이번 시도를 회수하고 0을 반환합니다.</returns>
    /// <exception cref="Exception">생성 중 예외가 발생하면 전원 생성 시도에서 준비한 적을 회수한 뒤 예외를 전달합니다.</exception>
    public int Execute(SpawnInstruction spawnInstruction, EncounterExecutionContext context,
        Action<SpawnDecisionSnapshot.Actual> observeSpawn, Action<string> observeFailure = null, BattlefieldSpatialSnapshot battlefield = null,
        Func<RegionGridSnapshot> currentRegion = null, double captureMargin = 0,
        ITargetable preferredTarget = null, IReadOnlyList<TargetableComponent> targetCandidates = null,
        SpawnVisibilityPolicy visibility = default, IReadOnlyDictionary<string, ITargetable> targetsByPoint = null)
    {
        // NGO 스폰은 서버에서만 수행하며, 적 구성 항목이 없는 명령은 무시합니다.
        if (!IsServer || !CanSimulateField || spawnInstruction.Enemies == null ||
            spawnInstruction.Enemies.Count == 0)
            return Fail("Not server / empty composition", observeFailure);

        if (enemyList == null || _spawnPointList == null)
        {
            Debug.LogError("Spawner dependencies are not assigned.");
            return Fail("Enemy catalog / registry missing", observeFailure);
        }

        bool world = spawnInstruction.Placement?.Area != null;
        var spawnRandom = _placement.Source;
        if (world && (battlefield == null || context == null || spawnRandom?.IsAvailable != true ||
            spawnInstruction.Placement.Origin.Delivery != SpawnDeliveryMode.Immediate))
            return Fail("World placement requires the current Match snapshot/seed and a supported delivery adapter.", observeFailure);
        // 잘못된 프리셋은 지점을 바꿔도 복구할 수 없어 후보 순회 전에 검사합니다.
        List<EnemyDefinition> definitions = new(spawnInstruction.Enemies.Count);
        foreach (EnemySpawnEntry entry in spawnInstruction.Enemies)
        {
            if (string.IsNullOrWhiteSpace(entry.EnemyId) || entry.Count <= 0 ||
                !enemyList.TryGetDefinition(entry.EnemyId, out EnemyDefinition enemy))
            {
                Debug.LogError($"Invalid enemy spawn entry: {entry.EnemyId}");
                return Fail("Invalid catalog entry: " + entry.EnemyId, observeFailure);
            }

            if (enemy.Prefab == null ||
                !enemy.Prefab.TryGetComponent<NetworkObject>(out _) ||
                !enemy.Prefab.TryGetComponent<EnemyController>(out _) ||
                !enemy.Prefab.TryGetComponent<EnemyNetworkController>(out _))
            {
                Debug.LogError(
                    $"Enemy prefab requires NetworkObject, EnemyController, and EnemyNetworkController: {enemy.EnemyId}");
                return Fail("Enemy prefab missing required components: " + enemy.EnemyId, observeFailure);
            }

            definitions.Add(enemy);
        }

        if (spawnRandom != null && !spawnRandom.IsAvailable)
            return Fail("The Match random binding is no longer available.", observeFailure);

        // [계획된 지점 순회]
        // 일반 명령과 지정 위치는 한 번만 실행합니다. 후보가 있으면 실패를 보류하고 최종 시도의 결과만 보고합니다.
        var candidates = spawnInstruction.SpawnPointCandidates;
        bool hasCandidates = candidates.Count > 0;
        var attempted = hasCandidates ? new HashSet<string>(StringComparer.Ordinal) : null;
        string lastFailure = null;
        string lastPointId = null;
        Action<string> reportFailure = hasCandidates ? reason => lastFailure = reason : observeFailure;
        int pointCount = hasCandidates ? candidates.Count : 1;
        // 한 명령의 대체 지점들도 같은 레지스트리를 사용합니다. 최신 점유 정보는 매번 읽되 같은 스냅샷은 한 번만 적용합니다.
        RegionGridSnapshot checkedRegion = null;
        for (int index = 0; index < pointCount; index++)
        {
            string pointId = hasCandidates ? candidates[index] : spawnInstruction.SpawnPointId;
            if (hasCandidates && !attempted.Add(pointId)) continue;
            if (hasCandidates && (!CanSpawn || !CanSimulateField || _gameplay.IsCancellationRequested ||
                context?.SpawnCancellation.IsCancellationRequested == true || spawnRandom?.IsAvailable == false))
                return Fail("Match/source unavailable before trying a spawn point.", observeFailure);

            lastPointId = pointId;
            lastFailure = null;
            SpawnPoint point = null;
            if (!world && !_spawnPointList.TryGetSpawnPoint(pointId, out point))
            {
                if (!hasCandidates)
                {
                    Debug.LogError($"SpawnPoint not found: {pointId}");
                    return Fail("Spawn point missing at execution", observeFailure);
                }
                lastFailure = "Spawn point missing at execution";
                continue;
            }
            if (!hasCandidates && !world && !point.CanSpawnEnemies)
                return Fail("Spawn point disabled / captured after planning", observeFailure);

            ITargetable target = index == 0 ? preferredTarget : null;
            if (targetsByPoint != null && !string.IsNullOrEmpty(pointId))
                targetsByPoint.TryGetValue(pointId, out target);
            var attempt = ExecuteAtPoint(spawnInstruction, definitions, point, context, observeSpawn,
                reportFailure, battlefield, currentRegion, ref checkedRegion, captureMargin, target, targetCandidates, visibility);
            if (!hasCandidates) return attempt.SpawnedCount;
            if (attempt.CanTryNextPoint) continue;
            if (lastFailure != null) Fail(lastFailure, observeFailure);
            return attempt.SpawnedCount;
        }

        return Fail($"No available spawn point. Last attempt at {lastPointId}: {lastFailure}", observeFailure);
    }

    /// <summary>
    /// 한 지점에서만 사용할 위치 예약과 분대를 준비합니다. 지점 변경 시 이전 시도의 예약이나 파트너를 재사용하지 않습니다.
    /// </summary>
    /// <param name="spawnInstruction">시도 중에도 유지할 분대 구성과 생성 완료 조건입니다.</param>
    /// <param name="definitions">명령의 적 종류 순서대로 검증한 정의입니다.</param>
    /// <param name="spawnPoint">이번에 시도할 지점입니다. 월드 영역을 지정한 명령이면 null입니다.</param>
    /// <param name="context">매치와 요청의 취소를 확인할 실행 정보입니다.</param>
    /// <param name="observeSpawn">실제 생성 지점과 개체 ID를 받을 콜백입니다.</param>
    /// <param name="observeFailure">이번 시도에서 발생한 실패 사유를 받을 콜백입니다.</param>
    /// <param name="battlefield">위치 검사에 사용할 요청 시점의 전장입니다.</param>
    /// <param name="currentRegion">생성 직전에 최신 점유 상태를 제공하는 함수입니다.</param>
    /// <param name="checkedRegion">이번 명령에서 마지막으로 전체 지점에 적용한 점유 정보입니다. 다음 후보도 갱신된 참조를 사용합니다.</param>
    /// <param name="captureMargin">점유 영역에서 추가로 확보할 월드 거리입니다.</param>
    /// <param name="preferredTarget">이번 지점에서 먼저 배정할 타깃입니다.</param>
    /// <param name="targetCandidates">우선 타깃을 사용할 수 없을 때 검색할 공통 후보입니다.</param>
    /// <param name="visibility">모든 시도에서 공유하는 요청 시점의 시야 제한입니다.</param>
    /// <returns>확정한 생성 수와 다음 지점을 시도할 수 있는지 반환합니다. 부분 성공, 생성 오류, 매치 중단은 재시도하지 않습니다.</returns>
    private (int SpawnedCount, bool CanTryNextPoint) ExecuteAtPoint(SpawnInstruction spawnInstruction,
        IReadOnlyList<EnemyDefinition> definitions, SpawnPoint spawnPoint, EncounterExecutionContext context,
        Action<SpawnDecisionSnapshot.Actual> observeSpawn, Action<string> observeFailure,
        BattlefieldSpatialSnapshot battlefield, Func<RegionGridSnapshot> currentRegion, ref RegionGridSnapshot checkedRegion, double captureMargin,
        ITargetable preferredTarget, IReadOnlyList<TargetableComponent> targetCandidates, SpawnVisibilityPolicy visibility)
    {
        bool world = spawnInstruction.Placement?.Area != null;
        string pointId = world ? spawnInstruction.SpawnPointId : spawnPoint.SpawnPointId;
        var spawnRandom = _placement.Source;
        bool hasCandidates = spawnInstruction.SpawnPointCandidates.Count > 0;
        bool requireAll = spawnInstruction.CompletionPolicy == SpawnCompletionPolicy.RequireAll;
        var reserved = requireAll ? new List<(EnemyDefinition Enemy, int Index, Vector3 Position, float Radius)>() : null;
        var pending = requireAll ? new List<TrackedEnemy>() : null;
        var slimePairs = spawnInstruction.SquadOrder == "MidbossSlimePair"
            ? new Dictionary<int, SlimeMidbossEnrage>() : null;
        EnemySquad sharedSquad = null;
        List<EnemySquad> createdSquads = new();
        int spawnedCount = 0;

        // [위치 확보]
        // 부분 생성은 기존 난수 소비 순서를 유지하도록 각 좌표를 찾는 즉시 생성합니다.
        // 전원 생성은 보정된 XY 좌표와 에이전트 반경을 기억해 다음 구성원이 같은 자리를 사용하지 않도록 합니다.
        for (int entryIndex = 0; entryIndex < definitions.Count; entryIndex++)
        {
            EnemyDefinition enemy = definitions[entryIndex];
            var movement = enemy.Prefab.GetComponent<EnemyMovement>();
            var filter = movement != null
                ? movement.GetNavigationFilter(gameObject.scene)
                : new NavMeshQueryFilter { agentTypeID = 0, areaMask = NavMesh.AllAreas };
            float radius = requireAll && enemy.Prefab.TryGetComponent<NavMeshAgent>(out var agent) ? agent.radius : 0f;
            Func<Vector3, bool> isAvailable = requireAll ? position => HasRoom(position, radius) : null;
            for (int i = 0; i < spawnInstruction.Enemies[entryIndex].Count; i++)
            {
                if (!CanContinue(ref checkedRegion, out bool pointUnavailable))
                {
                    if (requireAll) return (0, pointUnavailable);
                    if (hasCandidates) return FinishPartialSpawn(pointUnavailable);
                    break;
                }

                Vector3 position;
                string reason;
                bool resolved = world
                    ? EnemySpawnPlacementPolicy.TryResolve(spawnInstruction.Placement.Area, battlefield, spawnRandom,
                        out position, out reason, filter.agentTypeID, filter.areaMask, isAvailable)
                    : EnemySpawnPlacementPolicy.TryResolvePoint(spawnPoint, spawnRandom, battlefield,
                        out position, out reason, filter.agentTypeID, filter.areaMask, visibility, isAvailable);
                if (!resolved)
                {
                    Fail(reason, observeFailure);
                    if (requireAll) return (0, !world && spawnRandom?.IsAvailable != false);
                    continue;
                }

                if (requireAll) reserved.Add((enemy, i, position, radius));
                else if (TrySpawnMember(enemy, i, position)) spawnedCount++;
                else if (hasCandidates) return FinishPartialSpawn(false);
            }
        }

        // 후보가 있는 명령에서 생성 오류는 위에서 즉시 종료됩니다. 여기까지 한 마리도 생성하지 못했다면 위치 탐색만 실패했습니다.
        if (!requireAll) return FinishPartialSpawn(hasCandidates && spawnRandom?.IsAvailable != false);

        // [전원 생성 확정]
        // NGO 생성 중에도 요청이 취소되거나 지점이 점령될 수 있어 각 생성 직전과 마지막 생성 직후에 다시 확인합니다.
        bool committed = false;
        try
        {
            foreach (var member in reserved)
            {
                if (!CanContinue(ref checkedRegion, out bool pointUnavailable)) return (0, pointUnavailable);
                if (!TrySpawnMember(member.Enemy, member.Index, member.Position)) return (0, false);
            }

            if (!CanContinue(ref checkedRegion, out bool pointLostAfterSpawn)) return (0, pointLostAfterSpawn);
            if (!CanSpawn || !CanSimulateField || _gameplay.IsCancellationRequested ||
                context?.SpawnCancellation.IsCancellationRequested == true)
                return (Fail("Match/source stopped before squad completion.", observeFailure), false);
            foreach (var enemy in pending)
                if (enemy.NetworkObject == null || !enemy.NetworkObject.IsSpawned ||
                    (enemy.Health != null && enemy.Health.IsDead))
                    return (Fail("Squad member unavailable before completion.", observeFailure), false);

            RegisterSquads();
            foreach (var enemy in pending) TrackEnemy(enemy);
            ShowSquadToClients(pending);
            committed = true;
        }
        finally
        {
            // 회수가 끝나야 호출자가 다음 지점을 시도합니다. 회수 예외는 전파해 중복 생성을 막습니다.
            if (!committed) RollbackPendingSpawns(pending);
        }

        foreach (var enemy in pending) PublishSpawn(enemy, observeSpawn);
        return (pending.Count, false);

        (int SpawnedCount, bool CanTryNextPoint) FinishPartialSpawn(bool pointUnavailable)
        {
            RegisterSquads();
            // 일부라도 유지한 분대를 다른 지점에 다시 생성하면 계획 수량을 초과합니다.
            return (spawnedCount, spawnedCount == 0 && pointUnavailable);
        }

        // 에이전트가 없는 적도 NavMesh 보정 후 같은 좌표에 겹치지 않도록 최소 오차를 적용합니다.
        bool HasRoom(Vector3 position, float radius)
        {
            foreach (var other in reserved)
            {
                float separation = Mathf.Max(.001f, radius + other.Radius);
                if (((Vector2)(position - other.Position)).sqrMagnitude < separation * separation) return false;
            }
            return true;
        }

        bool CanContinue(ref RegionGridSnapshot lastAppliedRegion, out bool pointUnavailable)
        {
            // 지점 자체가 닫힌 경우만 구분해 전달합니다. 매치 취소나 지역 조회 실패는 다른 지점에서도 복구할 수 없습니다.
            pointUnavailable = false;
            if (context?.SpawnCancellation.IsCancellationRequested == true)
            {
                Fail("Match/source cancelled before squad completion.", observeFailure);
                return false;
            }
            if (currentRegion != null && context != null)
            {
                var latest = currentRegion();
                if (latest == null || latest.MatchId != context.MatchId)
                {
                    Fail("Current Match region is unavailable before the next enemy.", observeFailure);
                    return false;
                }
                if (!ReferenceEquals(latest, lastAppliedRegion))
                {
                    _spawnPointList.ApplyRegionSnapshot(latest, captureMargin);
                    lastAppliedRegion = latest;
                }
            }
            if (world || (spawnPoint != null && spawnPoint.CanSpawnEnemies)) return true;
            pointUnavailable = true;
            Fail(spawnPoint == null ? "Spawn point missing at execution" : spawnPoint.SpawnExclusionReason, observeFailure);
            return false;
        }

        // 개별 행동 여부와 관계없이 같은 세트의 킹과 퀸만 연결합니다. 한쪽이 빠져도 다른 세트와 연결하지 않습니다.
        bool TrySpawnMember(EnemyDefinition enemy, int setIndex, Vector3 position)
        {
            EnemySquad squad = sharedSquad;
            if (enemy.SquadMode == EnemySquadMode.Individual || squad == null)
            {
                squad = new EnemySquad(enemy.SquadMode, spawnInstruction.TargetRule);
                createdSquads.Add(squad);
                if (enemy.SquadMode == EnemySquadMode.Shared) sharedSquad = squad;
            }

            Action<EnemyNetworkController> bindSlime = null;
            if (slimePairs != null)
            {
                int index = setIndex;
                bindSlime = actor =>
                {
                    if (!actor.TryGetComponent<SlimeMidbossEnrage>(out var slime)) return;
                    if (slimePairs.TryGetValue(index, out var partner)) slime.BindPartner(partner);
                    else slimePairs.Add(index, slime);
                };
            }

            return TrySpawnActor(enemy, position, world ? Quaternion.identity : spawnPoint.Rotation,
                squad, context, pointId, observeSpawn, observeFailure,
                onSpawned: bindSlime, pending: pending);
        }

        void RegisterSquads()
        {
            foreach (EnemySquad squad in createdSquads)
            {
                if (squad.IsEmpty) continue;
                bool hasTarget = squad.SetTarget(preferredTarget, targetCandidates);
                _squads.Add(squad);
                if (!hasTarget)
                    Debug.LogWarning($"No eligible target found for squad at {pointId}.");
            }
        }
    }

    /// <summary>
    /// 추적 중인 적의 생명주기 사건을 구독자 예외가 실행을 막지 않도록 전달한다.
    /// </summary>
    private void Observe(TrackedEnemy enemy, GameDiagnosticKind kind, string reason)
    {
        var observation = new EnemyLifecycleObservation(enemy.Context, kind, enemy.EnemyType, enemy.SpawnPointId,
            enemy.EntityId, reason);
        // 관측 구독 실패가 스폰이나 제거 처리를 중단하지 않도록 격리합니다.
        if (LifecycleObserved == null)
            return;
        foreach (Action<EnemyLifecycleObservation> observer in LifecycleObserved.GetInvocationList())
            try
            {
                observer(observation);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }
    }

    /// <summary>
    /// 실행 실패 이유를 관측자에게 전달하고 생성 수 0을 반환한다.
    /// </summary>
    private int Fail(string reason, Action<string> observer)
    {
        if (observer != null)
            try
            {
                observer(reason);
            }
            catch (Exception exception)
            {
                Debug.LogException(exception, this);
            }

        return 0;
    }
}
