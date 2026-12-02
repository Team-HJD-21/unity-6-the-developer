// Match Host가 점유 경계 이탈과 늑대 기습의 유예·재발동 시간을 관리합니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Serialization;

public sealed partial class EncounterSceneBinding
{
    /// <summary>살아 있는 BlackWolf를 조회할 때 사용하는 EnemyDefinition ID입니다.</summary>
    private const string AssassinEnemyId = "BlackWolf";
    /// <summary>야간 기습이 요청하는 프리셋의 카탈로그 ID입니다.</summary>
    private const string AssassinPresetId = "AssassinSquad";
    /// <summary>Host가 플레이어 위치와 늑대 생존 여부를 확인하는 간격입니다. 단위는 필드 게임초입니다.</summary>
    private const double PlayerLocationPollIntervalSeconds = 0.2;

    /// <summary>점유 경계를 벗어난 뒤 스폰을 요청하기까지의 유예 시간입니다. 단위는 필드 게임초입니다.</summary>
    [Header("야간 암살자 스폰")]
    [SerializeField, Min(0f), FormerlySerializedAs("wolfAmbushDelaySeconds"), FormerlySerializedAs("ambushSpawnDelaySeconds")]
    private float assassinSpawnDelaySeconds = 5f;
    /// <summary>마지막 BlackWolf가 사라진 뒤 새 기습 유예를 시작하기까지의 필드 게임초입니다.</summary>
    [SerializeField, Min(0f), FormerlySerializedAs("wolfAmbushCooldownSeconds"), FormerlySerializedAs("ambushCooldownSeconds")]
    private float assassinSpawnCooldownSeconds = 60f;
    /// <summary>조회된 각 플레이어와 후보의 스폰 반경 가장자리 사이에 남겨야 하는 최소 월드 거리입니다.</summary>
    [SerializeField, Min(0f), FormerlySerializedAs("wolfAmbushMinimumDistance"), FormerlySerializedAs("ambushMinSpawnDistance")]
    private float assassinSpawnMinDistance = 8f;
    /// <summary>경계를 넘은 플레이어부터 후보 스폰 지점의 중심까지 허용하는 최대 월드 거리입니다.</summary>
    [SerializeField, Min(0f), FormerlySerializedAs("wolfAmbushMaximumDistance"), FormerlySerializedAs("wolfAmbuㅋshMaximumDistance"), FormerlySerializedAs("ambushMaxSpawnDistance")]
    private float assassinSpawnMaxDistance = 32f;

    /// <summary>경계 이탈 비교에 사용하는 직전 위치 기록입니다. 키는 플레이어 ID입니다.</summary>
    private Dictionary<PlayerId, PlayerLocationSnapshot> _previousPlayerLocations = new();
    /// <summary>이번 확인에서 수집한 위치 기록입니다. 확인이 끝나면 직전 기록으로 교환합니다.</summary>
    private Dictionary<PlayerId, PlayerLocationSnapshot> _currentPlayerLocations = new();
    /// <summary>대기 중인 기습을 일으킨 플레이어 ID입니다. 비어 있으면 예약이 없습니다.</summary>
    private PlayerId _triggeringPlayerId;
    /// <summary>예약 당시 플레이어의 캐릭터 참조입니다. 같은 ID의 새 캐릭터로 예약을 넘기지 않습니다.</summary>
    private PlayerMatchPresence _triggeringPlayerPresence;
    /// <summary>예약된 기습의 스폰 요청 시각입니다. 필드 시계의 경과 초를 기준으로 합니다.</summary>
    private double _assassinSpawnAtSeconds;
    /// <summary>현재 예약의 출현 예고를 전송했는지 나타냅니다.</summary>
    private bool _assassinSpawnWarningSent;
    /// <summary>플레이어 위치를 다시 확인할 수 있는 다음 필드 시각입니다.</summary>
    private double _nextPlayerLocationPollAtSeconds;
    /// <summary>재발동 대기가 끝나 새 기습 유예를 시작할 수 있는 필드 시각입니다.</summary>
    private double _assassinSpawnCooldownEndsAtSeconds;
    /// <summary>마지막 생존 확인 또는 스폰 직후에 살아 있는 BlackWolf가 있었는지 나타냅니다.</summary>
    private bool _assassinsWereAlive;
    /// <summary>현재 위치 기록의 셀 번호를 해석하는 점유 격자의 ID입니다.</summary>
    private Guid _playerLocationGridId;

    /// <summary>한 번의 확인에서 기록한 플레이어의 캐릭터 참조, 월드 위치와 점유 셀 상태입니다.</summary>
    private readonly struct PlayerLocationSnapshot
    {
        /// <summary>이 위치를 기록한 실제 캐릭터의 매치 참가 정보입니다.</summary>
        public readonly PlayerMatchPresence Presence;
        /// <summary>거리 계산에 사용하는 전장 XY 좌표입니다.</summary>
        public readonly BattlefieldPoint Position;
        /// <summary>점유 격자에서의 셀 번호입니다. 격자 밖이나 점유 불가 위치의 경우 -1입니다.</summary>
        public readonly int CellIndex;
        /// <summary>기록 당시 플레이어가 점유된 셀에 있었는지 나타냅니다.</summary>
        public readonly bool IsInCapturedCell;

        /// <summary>한 플레이어의 위치와 점유 상태를 한 시점의 값으로 보관합니다.</summary>
        /// <param name="presence">위치를 보고하는 캐릭터의 매치 참가 정보입니다.</param>
        /// <param name="position">플레이어의 전장 XY 좌표입니다.</param>
        /// <param name="cellIndex">점유 격자의 셀 번호입니다. 유효한 점유 대상 셀이 없으면 -1입니다.</param>
        /// <param name="isInCapturedCell">기록 당시 셀이 점유돼 있으면 <see langword="true"/>입니다.</param>
        public PlayerLocationSnapshot(PlayerMatchPresence presence, BattlefieldPoint position, int cellIndex, bool isInCapturedCell)
        {
            Presence = presence;
            Position = position;
            CellIndex = cellIndex;
            IsInCapturedCell = isInCapturedCell;
        }
    }

    /// <summary>
    /// Host에서 필드 시계 간격에 맞춰 늑대 생존과 플레이어 위치를 확인합니다.
    /// 밤에는 기존 예약을 재검사하고, 새 경계 이탈을 감지하면 기습을 예약합니다.
    /// </summary>
    private void UpdateNightAssassinSpawn()
    {
        var executor = _sceneExecutor;
        if (!IsServer || _snapshotProvider == null || _spawnClock == null || !FieldCanAdvance ||
            _spawnGameplay.IsCancellationRequested || executor == null || !executor.CanSpawn)
            return;

        double nowSeconds = _spawnClock.ElapsedSeconds;
        if (nowSeconds < _nextPlayerLocationPollAtSeconds) return;
        _nextPlayerLocationPollAtSeconds = nowSeconds + PlayerLocationPollIntervalSeconds;

        bool hasLivingAssassins = executor.HasLivingEnemy(_boundMatchId, AssassinEnemyId);
        // 살아 있는 늑대가 0마리가 된 순간에만 대기 시간을 시작합니다.
        if (_assassinsWereAlive && !hasLivingAssassins)
            _assassinSpawnCooldownEndsAtSeconds = nowSeconds + assassinSpawnCooldownSeconds;
        _assassinsWereAlive = hasLivingAssassins;

        var environmentSnapshot = _environmentProvider?.Invoke();
        var regionSnapshot = regionBinding?.Source?.Snapshot;
        if (environmentSnapshot == null || environmentSnapshot.MatchId != _boundMatchId ||
            environmentSnapshot.TimeOfDayId.Value != "night" ||
            regionSnapshot == null || regionSnapshot.MatchId != _boundMatchId)
        {
            ResetAssassinSpawnTracking();
            return;
        }

        if (_playerLocationGridId != regionSnapshot.GridId)
        {
            // 격자가 바뀌면 같은 셀 번호도 다른 위치를 가리킬 수 있습니다.
            ResetAssassinSpawnTracking();
            _playerLocationGridId = regionSnapshot.GridId;
        }

        CapturePlayerLocations(executor, regionSnapshot);

        if (!_triggeringPlayerId.IsEmpty)
        {
            // 유예 중 복귀하거나 사망한 플레이어를 기준으로 늑대를 생성하지 않습니다.
            if (hasLivingAssassins ||
                !_currentPlayerLocations.TryGetValue(_triggeringPlayerId, out var triggeringPlayerLocation) ||
                triggeringPlayerLocation.Presence != _triggeringPlayerPresence ||
                triggeringPlayerLocation.CellIndex < 0 || triggeringPlayerLocation.IsInCapturedCell)
            {
                ClearPendingAssassinSpawn();
            }
            else if (nowSeconds >= _assassinSpawnCooldownEndsAtSeconds)
            {
                UpdatePendingAssassinSpawn(executor, regionSnapshot, triggeringPlayerLocation.Position, nowSeconds);
            }
        }
        else if (!hasLivingAssassins)
        {
            ScheduleAssassinSpawnOnBoundaryExit();
        }

        // 이번 기록은 다음 확인의 비교 기준으로 쓰고, 이전 딕셔너리는 비워서 재사용합니다.
        (_previousPlayerLocations, _currentPlayerLocations) = (_currentPlayerLocations, _previousPlayerLocations);
    }

    /// <summary>현재 씬과 매치에서 위치를 보고할 수 있는 살아 있는 필드 플레이어의 위치와 점유 상태를 수집합니다.</summary>
    /// <param name="executor">기습을 실행할 씬의 적 생성기입니다. 플레이어의 씬을 비교하는 기준입니다.</param>
    /// <param name="regionSnapshot">월드 좌표를 셀로 바꾸고 점유 여부를 읽는 현재 매치의 격자입니다.</param>
    private void CapturePlayerLocations(EnemySpawnExecutor executor, RegionGridSnapshot regionSnapshot)
    {
        _currentPlayerLocations.Clear();
        foreach (var presence in UnityEngine.Object.FindObjectsByType<PlayerMatchPresence>(FindObjectsSortMode.None))
        {
            if (!presence.isActiveAndEnabled || presence.gameObject.scene != executor.gameObject.scene ||
                presence.MatchId != _boundMatchId || !presence.CanReport || presence.Location != MatchPlayerLocation.Field ||
                !presence.TryGetComponent<TargetableComponent>(out var playerTarget) ||
                playerTarget.TargetType != TargetType.Player || !playerTarget.CanBeTargeted)
                continue;

            Vector3 worldPosition = playerTarget.TargetTransform.position;
            if (!float.IsFinite(worldPosition.x) || !float.IsFinite(worldPosition.y)) continue;
            var battlefieldPosition = new BattlefieldPoint(worldPosition.x, worldPosition.y);
            bool hasCapturableCell = regionSnapshot.Definition.TryGetCellIndex(battlefieldPosition, out int cellIndex) &&
                regionSnapshot.Definition.CapturableCells[cellIndex];
            // 격자 밖이나 점유할 수 없는 셀은 -1로 기록해 미점유 셀과 구분합니다.
            _currentPlayerLocations[presence.PlayerId] = new PlayerLocationSnapshot(presence, battlefieldPosition,
                hasCapturableCell ? cellIndex : -1, hasCapturableCell && regionSnapshot.CapturedCells[cellIndex]);
        }
    }

    /// <summary>밤에 새 미점유 셀로 이동한 플레이어 중 기습 예약 대상 한 명을 고릅니다.</summary>
    private void ScheduleAssassinSpawnOnBoundaryExit()
    {
        foreach (var (playerId, currentLocation) in _currentPlayerLocations)
        {
            // 밤이 될 때 이미 바깥에 있던 플레이어도 다른 미점유 셀로 이동하면 후보가 됩니다.
            // 첫 관측이나 제자리에서의 점유 변경은 이동으로 세지 않습니다.
            if (currentLocation.CellIndex < 0 || currentLocation.IsInCapturedCell ||
                !_previousPlayerLocations.TryGetValue(playerId, out var previousLocation) ||
                previousLocation.Presence != currentLocation.Presence || previousLocation.CellIndex < 0 ||
                previousLocation.CellIndex == currentLocation.CellIndex)
                continue;

            // 동시에 이탈한 경우 한 사람만 예약하고 동일한 순서로 선택합니다.
            if (!_triggeringPlayerId.IsEmpty &&
                string.CompareOrdinal(playerId.Value, _triggeringPlayerId.Value) >= 0)
                continue;

            _triggeringPlayerId = playerId;
            _triggeringPlayerPresence = currentLocation.Presence;
        }
    }

    /// <summary>경고 전과 생성 직전에 위치를 검사하고, 생성에 실패하면 대체 위치 한 곳을 시도합니다.</summary>
    /// <param name="executor">현재 매치의 스폰 지점 목록과 적 생존 정보를 제공합니다.</param>
    /// <param name="regionSnapshot">현재 매치의 점유 격자입니다.</param>
    /// <param name="playerPosition">기습을 일으킨 플레이어의 현재 위치입니다.</param>
    /// <param name="nowSeconds">필드 시계의 경과 초입니다.</param>
    private void UpdatePendingAssassinSpawn(EnemySpawnExecutor executor, RegionGridSnapshot regionSnapshot,
        BattlefieldPoint playerPosition, double nowSeconds)
    {
        if (_assassinSpawnWarningSent && nowSeconds < _assassinSpawnAtSeconds) return;

        if (_pipeline?.Executor != executor || _squadCatalog == null || _spawnSources == null || _requests == null ||
            _authorityIssuer.IsEmpty || executor.Catalog == null ||
            !_squadCatalog.TryGetPreset(AssassinPresetId, out var assassinPreset) || assassinPreset.TotalWeight <= 0 ||
            !executor.Catalog.TryGetDefinition(AssassinEnemyId, out var definition) || definition.Prefab == null)
        {
            ClearPendingAssassinSpawn();
            return;
        }

        var battlefield = _snapshotProvider?.Invoke();
        if (battlefield == null || battlefield.MatchId != regionSnapshot.MatchId)
        {
            ClearPendingAssassinSpawn();
            return;
        }

        var movement = definition.Prefab.GetComponent<EnemyMovement>();
        var filter = movement != null ? movement.GetNavigationFilter(executor.gameObject.scene)
            : new NavMeshQueryFilter { agentTypeID = 0, areaMask = NavMesh.AllAreas };
        var origin = FindAssassinSpawnOrigin(executor, regionSnapshot, battlefield, playerPosition, filter);
        if (origin == null)
        {
            ClearPendingAssassinSpawn();
            return;
        }

        if (!_assassinSpawnWarningSent)
        {
            _assassinSpawnWarningSent = true;
            _assassinSpawnAtSeconds = nowSeconds + assassinSpawnDelaySeconds;
            executor.BroadcastAssassinSpawnWarning();
        }
        if (nowSeconds < _assassinSpawnAtSeconds) return;

        ClearPendingAssassinSpawn();
        Guid cause = Guid.NewGuid();
        var result = SubmitAssassinSpawn(origin, cause);
        // 실행 결과가 불명확하거나 이미 일부가 생성됐으면 편성을 중복 생성하지 않습니다.
        if (!result.HasSpawned &&
            (result.Status == EncounterRequestStatus.OriginUnavailable || result.Status == EncounterRequestStatus.SpawnFailed))
        {
            var alternateOrigin = FindAssassinSpawnOrigin(executor, regionSnapshot, battlefield, playerPosition, filter, origin);
            if (alternateOrigin != null)
                SubmitAssassinSpawn(alternateOrigin, cause);
        }
        _assassinsWereAlive = executor.HasLivingEnemy(_boundMatchId, AssassinEnemyId);
    }

    /// <summary>현재 야간 예약으로 늑대 한 세트를 지정 위치에 요청합니다.</summary>
    private EncounterRequestResult SubmitAssassinSpawn(EncounterSpawnOrigin origin, Guid cause)
        => Submit(EncounterRequest.ForEvent(new MatchRequestContext(_boundMatchId, Guid.NewGuid(), _authorityIssuer),
            new DefinitionId(AssassinPresetId), 1, origin, cause), _authorityIssuer);

    /// <summary>거리, 현재 점유, NavMesh를 확인해 가장 가까운 지정 지점을 고르고, 없으면 월드 영역을 찾습니다.</summary>
    /// <param name="executor">지정 스폰 지점 목록을 제공합니다.</param>
    /// <param name="regionSnapshot">현재 매치의 점유 격자입니다.</param>
    /// <param name="battlefield">전장 격자의 플레이어와 터렛 점유를 확인할 스냅샷입니다.</param>
    /// <param name="playerPosition">스폰 거리의 기준인 플레이어 위치입니다.</param>
    /// <param name="filter">늑대와 같은 NavMesh 에이전트 및 영역 설정입니다.</param>
    /// <param name="excludedOrigin">실제 생성이 실패한 위치입니다. 첫 탐색에서는 비어 있습니다.</param>
    /// <returns>사용 가능한 위치입니다. 후보가 없으면 <see langword="null"/>입니다.</returns>
    private EncounterSpawnOrigin FindAssassinSpawnOrigin(EnemySpawnExecutor executor, RegionGridSnapshot regionSnapshot,
        BattlefieldSpatialSnapshot battlefield, BattlefieldPoint playerPosition, NavMeshQueryFilter filter,
        EncounterSpawnOrigin excludedOrigin = null)
    {
        var spawnPointRegistry = executor.SpawnPointList;
        // 유예 중 새로 점유된 지점은 후보에서 빠지도록 현재 점유 상태를 반영합니다.
        spawnPointRegistry.ApplyRegionSnapshot(regionSnapshot, _pipeline.CapturedSpawnMargin);
        SpawnPoint nearestSpawnPoint = null;
        double nearestDistanceSquared = double.PositiveInfinity;
        double maximumDistanceSquared = (double)assassinSpawnMaxDistance * assassinSpawnMaxDistance;

        foreach (var spawnPoint in spawnPointRegistry.GetAvailableSpawnPoints())
        {
            string pointId = spawnPoint.SpawnPointId;
            var spawnCenter = new BattlefieldPoint(spawnPoint.Position.x, spawnPoint.Position.y);
            if (string.IsNullOrWhiteSpace(pointId) || pointId.Length > 128 || excludedOrigin?.PointId.Value == pointId ||
                !battlefield.Grid.TryGetCellAt(spawnCenter, out var cell) || cell.PlayerCount > 0 || cell.TurretCount > 0)
                continue;
            double distanceSquared = DistanceSquared(spawnCenter, playerPosition);
            if (distanceSquared > maximumDistanceSquared || distanceSquared > nearestDistanceSquared ||
                (nearestSpawnPoint != null && distanceSquared == nearestDistanceSquared &&
                    string.CompareOrdinal(pointId, nearestSpawnPoint.SpawnPointId) >= 0))
                continue;

            if (!HasAssassinSpawnClearance(spawnCenter, spawnPoint.SpawnRadius) ||
                !EnemySpawnPlacementPolicy.HasPointPlacement(spawnPoint, battlefield, filter))
                continue;
            nearestSpawnPoint = spawnPoint;
            nearestDistanceSquared = distanceSquared;
        }

        return nearestSpawnPoint != null
            ? EncounterSpawnOrigin.AtPoint(new DefinitionId(nearestSpawnPoint.SpawnPointId))
            : FindAssassinWorldSpawnOrigin(regionSnapshot, battlefield, playerPosition, maximumDistanceSquared, filter,
                excludedOrigin?.Area);
    }

    /// <summary>가까운 미점유 셀의 NavMesh에서 이미 시도한 위치를 제외하고 스폰 영역을 찾습니다.</summary>
    /// <param name="regionSnapshot">후보가 확보 지역에 닿는지 판단할 최신 점유 격자입니다.</param>
    /// <param name="battlefield">후보 영역에서 플레이어와 터렛 점유를 확인할 전장 스냅샷입니다.</param>
    /// <param name="playerPosition">스폰 영역을 찾는 기준인 이탈자의 전장 좌표입니다.</param>
    /// <param name="maxDistanceSquared">스폰 영역 중심까지 허용하는 최대 거리의 제곱입니다.</param>
    /// <param name="filter">늑대와 같은 NavMesh 에이전트 및 영역 설정입니다.</param>
    /// <param name="excludedArea">이미 시도한 월드 스폰 영역입니다. 첫 탐색에서는 비어 있습니다.</param>
    /// <returns>유효한 월드 스폰 영역이 있으면 이를 나타내는 origin, 없으면 <see langword="null"/>입니다.</returns>
    private EncounterSpawnOrigin FindAssassinWorldSpawnOrigin(RegionGridSnapshot regionSnapshot, BattlefieldSpatialSnapshot battlefield,
        BattlefieldPoint playerPosition, double maxDistanceSquared, NavMeshQueryFilter filter, SpawnArea excludedArea)
    {
        var geometry = regionSnapshot.Definition.Geometry;
        var regionPolicy = new RegionSpawnPolicy(regionSnapshot, _pipeline.CapturedSpawnMargin);
        const double halfAreaSize = 0.4;
        const double areaRadius = 0.57; // 정사각형 반대각선과 기존 배치 허용 오차를 포함합니다.
        double nearestDistanceSquared = maxDistanceSquared;
        SpawnArea nearestArea = null;
        int excludedCellIndex = -1;
        if (excludedArea != null && regionSnapshot.Definition.TryGetCellIndex(excludedArea.Center, out int previousCellIndex))
            excludedCellIndex = previousCellIndex;
        for (int cellIndex = 0; cellIndex < geometry.TotalCellCount; cellIndex++)
        {
            if (cellIndex == excludedCellIndex || !regionSnapshot.Definition.CapturableCells[cellIndex] || regionSnapshot.CapturedCells[cellIndex])
                continue;

            int cellX = cellIndex % geometry.CellsX;
            int cellY = cellIndex / geometry.CellsX;
            double left = geometry.MinimumX + cellX * geometry.CellWidth;
            double bottom = geometry.MinimumY + cellY * geometry.CellHeight;
            var cellCenter = new Vector3((float)(left + geometry.CellWidth / 2), (float)(bottom + geometry.CellHeight / 2), 0);
            const float navMeshSearchRadius = 3;
            var center = new BattlefieldPoint(cellCenter.x, cellCenter.y);
            double searchRange = Math.Sqrt(nearestDistanceSquared) + navMeshSearchRadius;
            if (DistanceSquared(center, playerPosition) > searchRange * searchRange ||
                !NavMesh.SamplePosition(cellCenter, out var hit, navMeshSearchRadius, filter))
                continue;

            var spawnCenter = new BattlefieldPoint(hit.position.x, hit.position.y);
            double distanceSquared = DistanceSquared(spawnCenter, playerPosition);
            // 점령 격자와 전장 격자의 크기가 다를 수 있어 같은 월드 좌표로 점유를 조회합니다.
            if (distanceSquared > nearestDistanceSquared ||
                spawnCenter.X - areaRadius <= left || spawnCenter.X + areaRadius >= left + geometry.CellWidth ||
                spawnCenter.Y - areaRadius <= bottom || spawnCenter.Y + areaRadius >= bottom + geometry.CellHeight ||
                !battlefield.Grid.TryGetCellAt(spawnCenter, out var battlefieldCell) ||
                battlefieldCell.PlayerCount > 0 || battlefieldCell.TurretCount > 0 ||
                !HasAssassinSpawnClearance(spawnCenter, areaRadius) ||
                regionPolicy.GetExclusionReason(spawnCenter, areaRadius).Length != 0)
                continue;

            nearestDistanceSquared = distanceSquared;
            nearestArea = new SpawnArea(spawnCenter, halfAreaSize * 2, halfAreaSize * 2, geometry.OriginZ);
        }

        return nearestArea != null ? EncounterSpawnOrigin.AtWorld(nearestArea) : null;
    }

    /// <summary>스폰 영역의 가장자리부터 모든 관측 플레이어까지 최소 거리가 확보되는지 검사합니다.</summary>
    /// <param name="center">스폰 영역의 중심 좌표입니다.</param>
    /// <param name="radius">중심에서 가장 먼 생성 가능 지점까지의 거리입니다.</param>
    /// <returns>스폰 영역이 모든 관측 플레이어로부터 안전 거리를 확보하면 <see langword="true"/>입니다.</returns>
    private bool HasAssassinSpawnClearance(BattlefieldPoint center, double radius)
    {
        double minimumDistance = assassinSpawnMinDistance + radius;
        foreach (var playerLocation in _currentPlayerLocations.Values)
            if (DistanceSquared(center, playerLocation.Position) < minimumDistance * minimumDistance)
                return false;
        return true;
    }

    /// <summary>제곱근 계산 없이 후보의 거리를 비교할 수 있도록 두 전장 좌표 간 거리의 제곱을 구합니다.</summary>
    /// <param name="from">거리 비교의 첫 번째 전장 좌표입니다.</param>
    /// <param name="to">거리 비교의 두 번째 전장 좌표입니다.</param>
    /// <returns>XY 평면에서의 거리 제곱입니다.</returns>
    private static double DistanceSquared(BattlefieldPoint from, BattlefieldPoint to)
    {
        double deltaX = from.X - to.X;
        double deltaY = from.Y - to.Y;
        return deltaX * deltaX + deltaY * deltaY;
    }

    /// <summary>취소되거나 실행 시각이 된 기습의 예약 대상과 예정 시각을 비웁니다.</summary>
    private void ClearPendingAssassinSpawn()
    {
        _triggeringPlayerId = default;
        _triggeringPlayerPresence = null;
        _assassinSpawnAtSeconds = 0;
        _assassinSpawnWarningSent = false;
    }

    /// <summary>예약과 위치 기록, 격자 ID를 초기화해 다음 확인부터 경계를 다시 추적합니다.</summary>
    private void ResetAssassinSpawnTracking()
    {
        ClearPendingAssassinSpawn();
        _previousPlayerLocations.Clear();
        _currentPlayerLocations.Clear();
        _playerLocationGridId = Guid.Empty;
    }

    /// <summary>체크포인트에 저장할 기습 재발동 대기 시간을 구합니다.</summary>
    /// <returns>남은 필드 게임초입니다. 대기 시간이 끝났으면 0입니다.</returns>
    private double CaptureAssassinSpawnCooldownRemainingSeconds()
    {
        // 마지막 늑대가 사라진 직후, 다음 확인 전에 저장해도 대기 시간은 전부 보존합니다.
        if (_assassinsWereAlive && _sceneExecutor != null &&
            !_sceneExecutor.HasLivingEnemy(_boundMatchId, AssassinEnemyId))
            return assassinSpawnCooldownSeconds;
        return Math.Max(0, _assassinSpawnCooldownEndsAtSeconds - GameSeconds);
    }

    /// <summary>예약과 위치 기록을 초기화하고, 남은 재발동 대기 시간과 현재 BlackWolf 생존 상태로 추적을 다시 시작합니다.</summary>
    /// <param name="cooldownRemainingSeconds">현재 필드 시각에 더할 재발동 대기 시간입니다. 매치 종료 시에는 0을 전달합니다.</param>
    private void RestoreNightAssassinSpawnState(double cooldownRemainingSeconds)
    {
        // 복원된 필드에서 위치를 다시 기록하고, 대기 종료 시각은 남은 시간으로 계산합니다.
        ResetAssassinSpawnTracking();
        _nextPlayerLocationPollAtSeconds = 0;
        _assassinSpawnCooldownEndsAtSeconds = GameSeconds + cooldownRemainingSeconds;
        _assassinsWereAlive = _sceneExecutor != null &&
            _sceneExecutor.HasLivingEnemy(_boundMatchId, AssassinEnemyId);
    }
}
