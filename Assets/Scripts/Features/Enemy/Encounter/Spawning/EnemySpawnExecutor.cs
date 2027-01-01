// 확정된 분대 명령을 서버에서 실행하고 실제 생성/제거 사실을 발행합니다.
// 요청 context는 관측 상관관계에만 쓰며 생성 정책을 바꾸지 않습니다.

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
    /// 생성 기록을 해제하고 마지막 분대원이 사라졌다면 빈 분대도 제거한다.
    /// </summary>
    /// <param name="networkObjectId">해제할 적의 NGO 식별자.</param>
    private void UntrackEnemy(ulong networkObjectId)
    {
        if (!_spawnedEnemies.TryGetValue(networkObjectId, out TrackedEnemy enemy))
            return;

        _spawnedEnemies.Remove(networkObjectId);
        if (enemy.Health != null) enemy.Health.DamageApplied -= OnEnemyDamaged;
        Observe(enemy, GameDiagnosticKind.EnemyRemoved, "Despawn / untracked (not a kill)");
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
    /// 한 적의 위치를 찾지 못하면 그 적만 건너뛰고 나머지 구성을 계속 처리합니다.
    /// </summary>
    /// <param name="spawnInstruction">지점 또는 월드 영역에 배치할 적의 종류와 수량입니다.</param>
    /// <param name="context">현재 매치와 스폰 요청의 실행 정보입니다.</param>
    /// <param name="observeSpawn">실제로 생성한 적의 좌표와 식별자를 전달할 콜백입니다.</param>
    /// <param name="observeFailure">배치 또는 생성에 실패한 이유를 기록할 콜백입니다.</param>
    /// <param name="battlefield">좌표가 유효한 전장 범위에 속하는지 검사할 자료입니다.</param>
    /// <param name="currentRegion">각 적을 배치하기 직전에 점유 상태를 다시 조회할 함수입니다.</param>
    /// <param name="captureMargin">점유 영역에서 추가로 확보할 월드 거리입니다.</param>
    /// <param name="preferredTarget">편성 단계에서 선정한 우선 타깃입니다.</param>
    /// <param name="targetCandidates">우선 타깃을 배정할 수 없을 때 다시 검색할 후보입니다.</param>
    /// <param name="visibility">일반 자동 편성에서 사용할 시야 제한입니다. 그 외 요청은 기본값으로 실행합니다.</param>
    /// <returns>명령에서 실제로 생성한 적의 수입니다. 한 마리도 생성하지 못하면 0입니다.</returns>
    public int Execute(SpawnInstruction spawnInstruction, EncounterExecutionContext context,
        Action<SpawnDecisionSnapshot.Actual> observeSpawn, Action<string> observeFailure = null, BattlefieldSpatialSnapshot battlefield = null,
        Func<RegionGridSnapshot> currentRegion = null, double captureMargin = 0,
        ITargetable preferredTarget = null, IReadOnlyList<TargetableComponent> targetCandidates = null,
        SpawnVisibilityPolicy visibility = default)
    {
        // NGO 스폰은 서버에서만 수행하며, 적 구성 항목이 없는 명령은 무시한다.
        if (!IsServer || !CanSimulateField || spawnInstruction.Enemies == null ||
            spawnInstruction.Enemies.Count == 0)
            return Fail("Not server / empty composition", observeFailure);

        if (enemyList == null || _spawnPointList == null)
        {
            Debug.LogError("Spawner dependencies are not assigned.");
            return Fail("Enemy catalog / registry missing", observeFailure);
        }

        bool world = spawnInstruction.Placement?.Area != null;
        SpawnPoint spawnPoint = null;
        var spawnRandom = _placement.Source;
        if (world && (battlefield == null || context == null || spawnRandom?.IsAvailable != true ||
            spawnInstruction.Placement.Origin.Delivery != SpawnDeliveryMode.Immediate))
            return Fail("World placement requires the current Match snapshot/seed and a supported delivery adapter.", observeFailure);
        // World origin은 제작 지점 조회를 거치지 않으며 같은 공통 생성/추적 경로를 사용합니다.
        if (!world && !_spawnPointList.TryGetSpawnPoint(
                spawnInstruction.SpawnPointId,
                out spawnPoint))
        {
            Debug.LogError($"SpawnPoint not found: {spawnInstruction.SpawnPointId}");
            return Fail("Spawn point missing at execution", observeFailure);
        }

        // 계획 이후 점령 상태가 바뀐 지점에서는 적을 생성하지 않는다.
        if (!world && !spawnPoint.CanSpawnEnemies)
            return Fail("Spawn point disabled / captured after planning", observeFailure);

        // 생성 전에 모든 적 정의와 필수 컴포넌트를 확인해 일부 종류만 스폰되는 일을 막는다.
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

        // 개별 분대로 행동해도 같은 세트의 킹과 퀸만 연결한다. 생성 실패 시 해당 자리만 비운다.
        var slimePairs = spawnInstruction.SquadOrder == "MidbossSlimePair"
            ? new Dictionary<int, SlimeMidbossEnrage>() : null;
        EnemySquad sharedSquad = null;
        List<EnemySquad> createdSquads = new();

        if (spawnRandom != null && !spawnRandom.IsAvailable)
            return Fail("The Match random binding is no longer available.", observeFailure);
        RegionGridSnapshot checkedRegion = null;
        int spawnedCount = 0;
        for (int entryIndex = 0; entryIndex < spawnInstruction.Enemies.Count; entryIndex++)
        {
            EnemyDefinition enemy = definitions[entryIndex];
            int count = spawnInstruction.Enemies[entryIndex].Count;
            var movement = enemy.Prefab.GetComponent<EnemyMovement>();
            var filter = movement != null
                ? movement.GetNavigationFilter(gameObject.scene)
                : new NavMeshQueryFilter { agentTypeID = 0, areaMask = NavMesh.AllAreas };

            for (int i = 0; i < count; i++)
            {
                if (context != null && context.SpawnCancellation.IsCancellationRequested)
                {
                    Fail("Match/source cancelled before the next enemy.", observeFailure);
                    break;
                }
                if (currentRegion != null && context != null)
                {
                    var latest = currentRegion();
                    if (latest == null || latest.MatchId != context.MatchId)
                    { Fail("Current Match region is unavailable before the next enemy.", observeFailure); break; }
                    if (!ReferenceEquals(latest, checkedRegion))
                    {
                        _spawnPointList.ApplyRegionSnapshot(latest, captureMargin);
                        checkedRegion = latest;
                    }
                }
                if (!world && !spawnPoint.CanSpawnEnemies)
                { Fail(spawnPoint.SpawnExclusionReason, observeFailure); break; }
                Vector3 spawnPosition;
                if (world)
                {
                    if (!EnemySpawnPlacementPolicy.TryResolve(spawnInstruction.Placement.Area, battlefield, spawnRandom,
                            out spawnPosition, out string reason, filter.agentTypeID, filter.areaMask))
                    {
                        Fail(reason, observeFailure);
                        continue;
                    }
                }
                else
                {
                    if (!EnemySpawnPlacementPolicy.TryResolvePoint(spawnPoint, spawnRandom, battlefield,
                            out spawnPosition, out string reason, filter.agentTypeID, filter.areaMask, visibility))
                    {
                        Fail(reason, observeFailure);
                        continue;
                    }
                }

                EnemySquad memberSquad;
                if (enemy.SquadMode == EnemySquadMode.Individual)
                {
                    memberSquad = new EnemySquad(enemy.SquadMode, spawnInstruction.TargetRule);
                    createdSquads.Add(memberSquad);
                }
                else
                {
                    if (sharedSquad == null)
                    {
                        sharedSquad = new EnemySquad(EnemySquadMode.Shared, spawnInstruction.TargetRule);
                        createdSquads.Add(sharedSquad);
                    }
                    memberSquad = sharedSquad;
                }

                // 같은 편성 안에서도 소환 세트가 같은 킹과 퀸만 서로 연결한다.
                Action<EnemyNetworkController> bindSlime = null;
                if (slimePairs != null)
                {
                    int setIndex = i;
                    bindSlime = actor =>
                    {
                        if (!actor.TryGetComponent<SlimeMidbossEnrage>(out var slime)) return;
                        if (slimePairs.TryGetValue(setIndex, out var partner))
                            slime.BindPartner(partner);
                        else
                            slimePairs.Add(setIndex, slime);
                    };
                }
                if (!TrySpawnActor(enemy, spawnPosition, world ? Quaternion.identity : spawnPoint.Rotation,
                        memberSquad, context, spawnInstruction.SpawnPointId, observeSpawn, observeFailure,
                        onSpawned: bindSlime))
                    continue;
                spawnedCount++;
            }
        }

        foreach (EnemySquad createdSquad in createdSquads)
        {
            if (createdSquad.IsEmpty)
                continue;

            // 실제 구성원 등록 후 분대가 기존 후보의 수용 인원을 검사하고 필요할 때만 재검색한다.
            bool hasTarget = createdSquad.SetTarget(preferredTarget, targetCandidates);
            _squads.Add(createdSquad);
            if (!hasTarget)
                Debug.LogWarning($"No eligible target found for squad at {spawnInstruction.SpawnPointId}.");
        }
        return spawnedCount;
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
