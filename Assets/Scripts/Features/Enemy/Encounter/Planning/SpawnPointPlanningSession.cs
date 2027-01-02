// Planner가 한 요청에서 사용할 후보와 셀별 부하를 준비합니다.
// 일반 편성은 세트마다 남은 용량을 다시 확인하고, 자동 위치 이벤트는 같은 분대를 시도할 지점 순서를 한 번에 정합니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;

/// <summary>Planner가 한 요청에서 비교할 셀과 지점의 부하를 보관합니다. 예정 병력은 실제 생성 이력에 더하지 않습니다.</summary>
public sealed class SpawnPointPlanningSession
{
    private sealed class CellState
    {
        public int Key, X, Y, EnemyCount;
        public long Service, AssignedEnemies;
        public long Score => Service + EnemyCount + AssignedEnemies;
    }

    private sealed class AreaBaseline
    {
        public long Enemies;
        public int PlayerCount;
    }

    private sealed class PointState
    {
        public SpatialSpawnCandidate Input;
        public CellState Cell;
        public long Service, AssignedEnemies;
        public int AssignedSets;
        // 자동 위치 이벤트가 이 지점을 시도할 순서입니다. 0이면 아직 순위를 부여하지 않은 지점입니다.
        public int EventPriority;
        public double FrontlineDistanceSquared;
    }

    // 셀 부하와 전선 거리가 같아도 고유 ID까지 비교해야 SortedSet에서 서로 다른 후보가 사라지지 않습니다.
    private static readonly IComparer<PointState> EventCellOrder = Comparer<PointState>.Create(CompareCell);
    private readonly List<PointState> _points = new();
    private readonly Dictionary<string, PointState> _byId = new(StringComparer.Ordinal);
    private readonly Dictionary<int, CellState> _cells = new();
    private readonly List<SpawnDecisionSnapshot.Candidate> _rejected = new();
    private readonly int _cellLimit;
    private readonly BattlefieldGridSnapshot _grid;
    private readonly int _nearbyCellRadius;
    private readonly EncounterStrategySettings _strategySettings;
    private readonly Dictionary<int, AreaBaseline> _targetAreas = new();

    internal SpawnPointPlanningSession(BattlefieldSpatialSnapshot snapshot,
        IReadOnlyList<SpatialSpawnCandidate> candidates, SpawnDistributionHistory history,
        SquadSelectionSettings settings)
    {
        if (snapshot?.Grid == null) throw new ArgumentNullException(nameof(snapshot));
        if (candidates == null) throw new ArgumentNullException(nameof(candidates));
        _grid = snapshot.Grid;
        _nearbyCellRadius = settings?.nearbyCellRadius ?? 0;
        _strategySettings = settings?.strategy;
        _cellLimit = settings == null ? int.MaxValue : settings.maxEnemiesPerCell;
        var vertices = new Dictionary<EntityId, BattlefieldPoint>();
        foreach (BattlefieldVertex vertex in snapshot.Vertices)
            vertices[vertex.EntityId] = vertex.Position;

        var pointCells = new Dictionary<string, int>(StringComparer.Ordinal);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (SpatialSpawnCandidate point in candidates)
        {
            bool mapped = snapshot.Grid.TryGetCellAt(point.Position, out BattlefieldGridCellSnapshot cell);
            string reason = string.IsNullOrWhiteSpace(point.Id) ? "Missing ID" :
                !seen.Add(point.Id) ? "Duplicate ID" : !mapped ? "Outside grid" :
                cell.TurretCount > 0 ? "Turret occupied cell" :
                cell.PlayerCount > 0 ? "Player occupied cell" : "";
            if (reason.Length > 0)
            {
                _rejected.Add(new SpawnDecisionSnapshot.Candidate(point.Id, point.Position,
                    cell?.X ?? -1, cell?.Y ?? -1, cell?.EnemyCount ?? 0, 0, 0, false, reason));
                continue;
            }

            int key = cell.CellId;
            if (!_cells.TryGetValue(key, out CellState state))
            {
                state = new CellState { Key = key, X = cell.X, Y = cell.Y, EnemyCount = cell.EnemyCount };
                _cells.Add(key, state);
            }
            var candidate = new PointState
            {
                Input = point, Cell = state,
                FrontlineDistanceSquared = SpawnPointSpatialPolicy.DistanceToFrontlineSquared(
                    point.Position, snapshot.FrontlineEdges, vertices)
            };
            _points.Add(candidate);
            _byId.Add(point.Id, candidate);
            pointCells.Add(point.Id, key);
        }

        history.Prepare(snapshot, pointCells);
        foreach (CellState cell in _cells.Values) cell.Service = history.CellService(cell.Key);
        foreach (PointState point in _points) point.Service = history.PointService(point.Input.Id);
        _points.Sort((left, right) => StringComparer.Ordinal.Compare(left.Input.Id, right.Input.Id));
    }

    /// <summary>예산에 맞는 최소 편성이 들어갈 수 있는 지점 중 부하가 낮은 곳을 선택한다.</summary>
    public bool TryGetNextPoint(Func<SpatialSpawnCandidate, int> getMinimumCount, out SpatialSpawnCandidate point)
    {
        point = default;
        if (getMinimumCount == null) return false;
        var bestPerCell = new Dictionary<int, PointState>();
        foreach (PointState candidate in _points)
        {
            int minimum = getMinimumCount(candidate.Input);
            if (minimum <= 0 || minimum > (long)_cellLimit - candidate.Cell.EnemyCount - candidate.Cell.AssignedEnemies)
                continue;
            if (!bestPerCell.TryGetValue(candidate.Cell.Key, out PointState current) ||
                ComparePoint(candidate, current) < 0)
                bestPerCell[candidate.Cell.Key] = candidate;
        }
        PointState best = null;
        foreach (PointState candidate in bestPerCell.Values)
            if (best == null || CompareCell(candidate, best) < 0) best = candidate;
        if (best == null) return false;
        point = best.Input;
        return true;
    }

    /// <summary>
    /// SpawnCompositionPlanner가 자동 위치 이벤트의 분대와 수량을 확정한 뒤 호출합니다.
    /// 셀마다 지점 순서를 한 번만 정하고 각 셀의 최우선 지점끼리 비교해 실행기가 시도할 전체 순서를 만듭니다.
    /// </summary>
    /// <param name="sets">같은 지점에 배치할 세트 수입니다.</param>
    /// <param name="enemiesPerSet">한 세트의 적 수입니다.</param>
    /// <returns>첫 지점에만 예정 수량을 배정한 뒤 반환하는 시도 순서입니다. 배치할 수 없으면 빈 목록입니다.</returns>
    internal IReadOnlyList<string> PlanEventSpawnPoints(int sets, int enemiesPerSet)
    {
        int totalCount = checked(sets * enemiesPerSet);
        var orderedIds = new List<string>(_points.Count);
        if (totalCount <= 0 || _points.Count == 0) return orderedIds;

        // [셀별 후보 정렬]
        // 같은 분대를 어느 지점에서든 한 번만 생성하므로 모든 후보에 동일한 수량으로 수용 가능 여부를 검사합니다.
        var pointsByCell = new Dictionary<int, List<PointState>>(_cells.Count);
        foreach (var point in _points)
        {
            var cell = point.Cell;
            if (point.EventPriority != 0 || totalCount > (long)_cellLimit - cell.EnemyCount - cell.AssignedEnemies)
                continue;
            if (!pointsByCell.TryGetValue(cell.Key, out var points))
            {
                points = new List<PointState>();
                pointsByCell.Add(cell.Key, points);
            }
            points.Add(point);
        }

        var bestPerCell = new SortedSet<PointState>(EventCellOrder);
        foreach (var points in pointsByCell.Values)
        {
            // 우선순위가 높은 지점을 끝에 두면 꺼낼 때 나머지 지점을 이동하지 않아도 됩니다.
            if (points.Count > 1) points.Sort((left, right) => ComparePoint(right, left));
            bestPerCell.Add(points[points.Count - 1]);
        }

        // [셀 간 우선순위 결정]
        // 선택된 셀만 다음 후보로 교체합니다. 나머지 셀은 부하가 그대로여서 다시 탐색할 필요가 없습니다.
        while (bestPerCell.Count > 0)
        {
            var point = bestPerCell.Min;
            bestPerCell.Remove(point);
            orderedIds.Add(point.Input.Id);
            point.EventPriority = orderedIds.Count;

            var points = pointsByCell[point.Cell.Key];
            points.RemoveAt(points.Count - 1);
            if (points.Count > 0) bestPerCell.Add(points[points.Count - 1]);
        }

        // 예약은 셀 비교 기준을 바꿉니다. 정렬 중에는 부하를 유지하고, 대체 지점에 수량이 중복되지 않도록 첫 지점에만 예약합니다.
        if (orderedIds.Count > 0)
            Reserve(_byId[orderedIds[0]], totalCount, sets);
        return orderedIds;
    }

    /// <summary>같은 목표 셀의 인원 집계는 재사용하고 시설별 체력과 지원 화력은 해당 지점의 값을 사용합니다.</summary>
    /// <param name="point">출현 예정 병력을 확인할 스폰 지점입니다.</param>
    /// <param name="targetPosition">주변 셀 집계의 중심이 되는 시설의 월드 위치입니다.</param>
    /// <param name="totalEnemyCount">매치의 전체 등록 병력 수입니다.</param>
    /// <param name="playerPositions">현재 타깃이 될 수 있는 플레이어의 월드 위치입니다.</param>
    /// <param name="attackType">목표 시설 고유의 공격 유형입니다.</param>
    /// <param name="targetDefenses">스폰 지점 ID에 대응하는 목표별 방어 정보입니다.</param>
    /// <returns>예산 계산과 분대 선택에서 사용할 현재 상황입니다.</returns>
    /// <exception cref="ArgumentException">목표가 전장 격자 밖에 있습니다.</exception>
    public SpawnAreaContext GetAreaContext(SpatialSpawnCandidate point, BattlefieldPoint targetPosition,
        int totalEnemyCount, IReadOnlyList<BattlefieldPoint> playerPositions,
        TargetAttackType attackType = TargetAttackType.Unknown,
        IReadOnlyDictionary<string, SpawnTargetDefense> targetDefenses = null)
    {
        PointState state = _byId[point.Id];
        if (!_grid.TryGetCellAt(targetPosition, out BattlefieldGridCellSnapshot targetCell))
            throw new ArgumentException("집계 대상이 Battlefield Grid 밖에 있습니다.", nameof(targetPosition));

        // 같은 타깃 셀을 향하는 스폰 지점은 요청 안에서 주변 집계 결과를 재사용합니다.
        if (!_targetAreas.TryGetValue(targetCell.CellId, out AreaBaseline area))
        {
            area = ReadArea(_grid, targetCell.X, targetCell.Y, _nearbyCellRadius, playerPositions);
            _targetAreas.Add(targetCell.CellId, area);
        }

        SpawnTargetDefense defense = default;
        targetDefenses?.TryGetValue(point.Id, out defense);
        return new SpawnAreaContext(
            ToCount(state.Cell.EnemyCount + state.Cell.AssignedEnemies),
            ToCount(area.Enemies), totalEnemyCount, area.PlayerCount, attackType, defense);
    }

    /// <summary>생성 가능한 지점을 타깃 셀로 묶고 최소 편성 비용과 기존 생성 이력을 집계합니다.</summary>
    /// <param name="targetPositions">스폰 지점별 목표의 월드 위치입니다.</param>
    /// <param name="totalEnemyCount">매치에 등록된 전체 적 수입니다.</param>
    /// <param name="playerPositions">유효한 플레이어의 월드 위치입니다.</param>
    /// <param name="getMinimumCost">남은 수용량으로 배치할 수 있는 분대의 최소 비용을 계산합니다.</param>
    /// <param name="targetDefenses">같은 셀에 여러 목표가 있으면 파괴 직전 여부, 낮은 지원 화력, 낮은 체력, 지점 ID 순으로 대표 시설을 정합니다.</param>
    /// <returns>하나 이상의 분대를 배치할 수 있는 지역별 상황과 예산 제약입니다.</returns>
    public IReadOnlyList<SpawnBudgetPolicy.Area> GetBudgetAreas(
        IReadOnlyDictionary<string, BattlefieldPoint> targetPositions, int totalEnemyCount,
        IReadOnlyList<BattlefieldPoint> playerPositions, Func<int, int> getMinimumCost,
        IReadOnlyDictionary<string, SpawnTargetDefense> targetDefenses = null)
    {
        var groups = new Dictionary<int, List<string>>();
        var minimumCosts = new Dictionary<int, int>();
        var previousCounts = new Dictionary<int, long>();
        foreach (PointState point in _points)
        {
            if (!targetPositions.TryGetValue(point.Input.Id, out BattlefieldPoint target) ||
                !_grid.TryGetCellAt(target, out BattlefieldGridCellSnapshot targetCell))
                continue;

            long capacity = (long)_cellLimit - point.Cell.EnemyCount - point.Cell.AssignedEnemies;
            if (capacity <= 0) continue;
            int minimumCost = getMinimumCost((int)capacity);
            if (minimumCost <= 0) continue;

            int key = targetCell.CellId;
            if (!groups.TryGetValue(key, out List<string> ids))
            {
                groups.Add(key, ids = new List<string>());
                minimumCosts.Add(key, minimumCost);
                previousCounts.Add(key, 0);
            }
            ids.Add(point.Input.Id);
            minimumCosts[key] = Math.Min(minimumCosts[key], minimumCost);
            previousCounts[key] = checked(previousCounts[key] + point.Service);
        }

        var areas = new List<SpawnBudgetPolicy.Area>(groups.Count);
        foreach (var group in groups)
        {
            // 유효한 방어 정보가 없으면 기존 ID 순서로 주변 병력만 집계하고 기본 압박 후보로 남깁니다.
            string representative = EncounterStrategyPolicy.SelectRepresentativePoint(group.Value, targetDefenses, _strategySettings)
                ?? group.Value[0];
            SpawnAreaContext situation = GetAreaContext(_byId[representative].Input, targetPositions[representative],
                totalEnemyCount, playerPositions, targetDefenses: targetDefenses);
            areas.Add(new SpawnBudgetPolicy.Area($"target-cell-{group.Key}", group.Value,
                situation, minimumCosts[group.Key], previousCounts[group.Key]));
        }
        return areas.AsReadOnly();
    }

    /// <summary>집중 돌파의 두 번째 분대를 다른 출현 셀에 둘 수 있는지 첫 추첨 직전에 확인합니다.</summary>
    /// <param name="point">첫 분대를 배치할 지점입니다.</param>
    /// <param name="pointIds">같은 지역 예산을 공유하는 지점 ID입니다.</param>
    /// <returns>첫 지점과 셀이 다른 지점 중 가장 많이 받을 수 있는 잔여 마릿수입니다. 다른 셀이 없으면 0입니다.</returns>
    internal int GetOtherCellCapacity(SpatialSpawnCandidate point, IReadOnlyList<string> pointIds)
    {
        CellState current = _byId[point.Id].Cell;
        long maximum = 0;
        foreach (string id in pointIds)
        {
            if (!_byId.TryGetValue(id, out var other) || other.Cell == current) continue;
            maximum = Math.Max(maximum, (long)_cellLimit - other.Cell.EnemyCount - other.Cell.AssignedEnemies);
        }
        return (int)maximum;
    }

    /// <summary>출현 셀을 공유하는 모든 지점의 용량 검사에 한 세트의 예정 수량을 반영합니다.</summary>
    public void Reserve(SpatialSpawnCandidate point, int count) => Reserve(_byId[point.Id], count, 1);

    private void Reserve(PointState state, int count, int sets)
    {
        if (count <= 0 || count > (long)_cellLimit - state.Cell.EnemyCount - state.Cell.AssignedEnemies)
            throw new ArgumentOutOfRangeException(nameof(count));
        state.AssignedSets += sets;
        state.AssignedEnemies += count;
        state.Cell.AssignedEnemies += count;
    }

    /// <summary>
    /// 이번 계획에서 하나 이상의 편성 세트를 배정받은 지점과 세트 수를 반환한다.
    /// </summary>
    public IReadOnlyList<SpatialSpawnAllocation> GetAllocations()
    {
        var allocations = new List<SpatialSpawnAllocation>();
        foreach (PointState point in _points)
            if (point.AssignedSets > 0)
                allocations.Add(new SpatialSpawnAllocation(point.Input.Id, point.AssignedSets));
        return allocations.AsReadOnly();
    }

    /// <summary>
    /// 배정 결과와 후보 제외 이유를 실행 전 진단 자료로 반환합니다. 이벤트의 대체 지점에는 예산 부족 대신 시도 순서를 표시합니다.
    /// </summary>
    public IReadOnlyList<SpawnDecisionSnapshot.Candidate> GetObservations()
    {
        var result = new List<SpawnDecisionSnapshot.Candidate>(_rejected);
        foreach (PointState point in _points)
            result.Add(new SpawnDecisionSnapshot.Candidate(point.Input.Id, point.Input.Position,
                point.Cell.X, point.Cell.Y, point.Cell.EnemyCount, point.AssignedSets,
                double.IsInfinity(point.FrontlineDistanceSquared) ? 0d : Math.Sqrt(point.FrontlineDistanceSquared),
                !double.IsInfinity(point.FrontlineDistanceSquared),
                point.EventPriority > 0 ? $"Event spawn priority {point.EventPriority}" :
                point.AssignedSets > 0 ? "Allocated by cell pressure / point service / frontline" :
                "Eligible; no remaining budget, capacity or affordable preset",
                point.Cell.Service, point.Service, point.Cell.AssignedEnemies, point.Cell.Score, true));
        return result.AsReadOnly();
    }

    private static int ComparePoint(PointState left, PointState right)
    {
        int order = (left.Service + left.AssignedEnemies).CompareTo(right.Service + right.AssignedEnemies);
        if (order != 0) return order;
        order = left.FrontlineDistanceSquared.CompareTo(right.FrontlineDistanceSquared);
        return order != 0 ? order : StringComparer.Ordinal.Compare(left.Input.Id, right.Input.Id);
    }

    private static int CompareCell(PointState left, PointState right)
    {
        int order = left.Cell.Score.CompareTo(right.Cell.Score);
        if (order != 0) return order;
        order = (left.Cell.EnemyCount + left.Cell.AssignedEnemies).CompareTo(right.Cell.EnemyCount + right.Cell.AssignedEnemies);
        if (order != 0) return order;
        order = left.FrontlineDistanceSquared.CompareTo(right.FrontlineDistanceSquared);
        return order != 0 ? order : StringComparer.Ordinal.Compare(left.Input.Id, right.Input.Id);
    }

    /// <summary>
    /// 목표 주변의 유효한 셀에서 몬스터와 플레이어를 각각 집계합니다. 같은 셀의 여러 플레이어도 모두 셉니다.
    /// </summary>
    private static AreaBaseline ReadArea(BattlefieldGridSnapshot grid, int x, int y, int radius,
        IReadOnlyList<BattlefieldPoint> playerPositions)
    {
        var result = new AreaBaseline();
        int width = grid.Configuration.CellsX;
        int height = grid.Configuration.CellsY;
        int minX = (int)Math.Max(0L, (long)x - radius);
        int maxX = (int)Math.Min(width - 1L, (long)x + radius);
        int minY = (int)Math.Max(0L, (long)y - radius);
        int maxY = (int)Math.Min(height - 1L, (long)y + radius);
        for (int cellY = minY; cellY <= maxY; cellY++)
        for (int cellX = minX; cellX <= maxX; cellX++)
        {
            int key = cellY * width + cellX;
            BattlefieldGridCellSnapshot cell = grid.Cells[key];
            result.Enemies += cell.EnemyCount;
        }
        foreach (BattlefieldPoint position in playerPositions)
        {
            if (!grid.TryGetCellAt(position, out BattlefieldGridCellSnapshot playerCell))
                continue;
            if (playerCell.X < minX || playerCell.X > maxX ||
                playerCell.Y < minY || playerCell.Y > maxY)
                continue;

            result.PlayerCount++;
        }
        return result;
    }

    private static int ToCount(long value) => (int)Math.Min(int.MaxValue, value);
}
