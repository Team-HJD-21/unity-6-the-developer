using System;
using System.Collections.Generic;

namespace TeamHJD.Game.Domain
{
    public readonly struct AdjacentCellCaptureProgress
    {
        public int Cell { get; }
        public double HoldSeconds { get; }
        public bool IsContested { get; }

        internal AdjacentCellCaptureProgress(int cell, double holdSeconds, bool isContested)
        {
            Cell = cell;
            HoldSeconds = holdSeconds;
            IsContested = isContested;
        }
    }

    public readonly struct AdjacentCellLossProgress
    {
        public int Cell { get; }
        public double ElapsedSeconds { get; }

        internal AdjacentCellLossProgress(int cell, double elapsedSeconds)
        {
            Cell = cell;
            ElapsedSeconds = elapsedSeconds;
        }
    }

    /// <summary>CU에 이어진 전선의 인접 셀을 게임 시각으로 확보합니다.</summary>
    public sealed class AdjacentCellCapture
    {
        public const double EnemyContestSeconds = 2;
        public const int EnemiesRequiredToLose = 2;

        private readonly RegionGridDefinition _definition;
        private readonly int _seed;
        private readonly double[] _held, _enemyTime, _lossTime;
        private readonly int[] _enemies, _previousEnemies;
        private readonly bool[] _connected, _previousCandidate;
        private readonly List<AdjacentCellCaptureProgress> _progress = new();
        private readonly List<AdjacentCellLossProgress> _lossProgress = new();
        private readonly HashSet<int> _pressuredCells = new();
        private readonly HashSet<(int ThreatenedCell, int OutsideCell, int InsideCell)> _pressureEntries = new();
        private Dictionary<EntityId, EnemyPosition> _previousPositions = new();
        private Dictionary<EntityId, EnemyPosition> _currentPositions = new();
        private double? _lastTime;

        /// <summary>다음 표본에서 확보 시간만 건너뜁니다. 적의 연속 침입 시간은 끊지 않습니다.</summary>
        public void PauseExpansion() => Array.Clear(_previousCandidate, 0, _previousCandidate.Length);

        public IReadOnlyList<AdjacentCellCaptureProgress> Progress => _progress;
        public IReadOnlyList<AdjacentCellLossProgress> LossProgress => _lossProgress;
        /// <summary>상실 위험에 기여하는 생존 적이 점유지에 들어온 변입니다.</summary>
        public IReadOnlyCollection<(int ThreatenedCell, int OutsideCell, int InsideCell)> PressureEntries => _pressureEntries;

        private readonly struct EnemyPosition
        {
            public readonly int Cell;
            public readonly BattlefieldPoint Point;
            public readonly (int OutsideCell, int InsideCell)? Entry;

            public EnemyPosition(int cell, BattlefieldPoint point, (int OutsideCell, int InsideCell)? entry)
            { Cell = cell; Point = point; Entry = entry; }
        }

        public AdjacentCellCapture(RegionGridDefinition definition, int seed)
        {
            _definition = definition ?? throw new ArgumentNullException(nameof(definition));
            int cells = definition.Geometry.TotalCellCount;
            if (seed < 0 || seed >= cells || !definition.CapturableCells[seed])
                throw new ArgumentOutOfRangeException(nameof(seed));
            _seed = seed;
            _held = new double[cells];
            _enemyTime = new double[cells];
            _lossTime = new double[cells];
            _enemies = new int[cells];
            _previousEnemies = new int[cells];
            _connected = new bool[cells];
            _previousCandidate = new bool[cells];
        }

        /// <summary>현재 확정 셀과 살아 있는 적 표본으로 이번 Tick의 확정 셀·해금 범위를 계산합니다.</summary>
        public bool Tick(double gameSeconds, RegionGridSnapshot snapshot, IReadOnlyList<EnemySpatialInput> enemies,
            double holdSeconds, double lossSeconds, List<int> captured, out int unlockThrough, out int[] securedRegions,
            bool suspendExpansion = false)
        {
            if (snapshot == null || !ReferenceEquals(snapshot.Definition, _definition))
                throw new ArgumentException("Capture requires the active Grid definition.", nameof(snapshot));
            if (!double.IsFinite(gameSeconds) || gameSeconds < 0) throw new ArgumentOutOfRangeException(nameof(gameSeconds));
            if (!double.IsFinite(holdSeconds) || holdSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(holdSeconds));
            if (!double.IsFinite(lossSeconds) || lossSeconds <= 0) throw new ArgumentOutOfRangeException(nameof(lossSeconds));
            if (enemies == null) throw new ArgumentNullException(nameof(enemies));
            if (captured == null) throw new ArgumentNullException(nameof(captured));

            if (_lastTime.HasValue && gameSeconds < _lastTime.Value)
            {
                Array.Clear(_held, 0, _held.Length);
                Array.Clear(_enemyTime, 0, _enemyTime.Length);
                Array.Clear(_lossTime, 0, _lossTime.Length);
                Array.Clear(_previousEnemies, 0, _previousEnemies.Length);
                Array.Clear(_previousCandidate, 0, _previousCandidate.Length);
                _previousPositions.Clear();
            }
            double elapsed = _lastTime.HasValue ? Math.Max(0, gameSeconds - _lastTime.Value) : 0;
            _lastTime = gameSeconds;
            ObserveEnemies(snapshot, enemies);

            bool changed = false;
            captured.Clear();
            _progress.Clear();
            _lossProgress.Clear();
            _pressuredCells.Clear();
            unlockThrough = 0;

            // 먼저 상실을 확정해 연결이 끊긴 영역이 같은 표본에서 추가 확보하지 않게 합니다.
            for (int cell = 0; cell < _enemies.Length; cell++)
            {
                bool owned = snapshot.CapturedCells[cell];
                bool underPressure = cell != _seed && owned && _enemies[cell] >= EnemiesRequiredToLose;
                _lossTime[cell] = underPressure && _previousEnemies[cell] >= EnemiesRequiredToLose
                    ? _lossTime[cell] + elapsed : 0;
                if (cell == _seed || owned && _lossTime[cell] < lossSeconds)
                {
                    captured.Add(cell);
                    if (underPressure)
                    {
                        _lossProgress.Add(new AdjacentCellLossProgress(cell, _lossTime[cell]));
                        _pressuredCells.Add(cell);
                    }
                }
                else if (owned)
                {
                    _lossTime[cell] = 0;
                    _held[cell] = 0;
                    changed = true;
                }
            }
            changed |= !snapshot.CapturedCells[_seed];

            Array.Clear(_connected, 0, _connected.Length);
            foreach (int cell in RegionGridConnectivity.RetainConnected(_definition, captured, _seed))
            {
                _connected[cell] = true;
                unlockThrough = Math.Max(unlockThrough, _definition.RegionIds[cell]);
            }

            for (int cell = 0; cell < _enemies.Length; cell++)
            {
                if (!_definition.CapturableCells[cell]) continue;
                double priorEnemyTime = _enemyTime[cell];
                bool occupied = _enemies[cell] != 0;
                bool previouslyOccupied = _previousEnemies[cell] != 0;
                _enemyTime[cell] = occupied && previouslyOccupied ? priorEnemyTime + elapsed : 0;
                _previousEnemies[cell] = _enemies[cell];

                bool candidate = !snapshot.CapturedCells[cell] && HasConnectedNeighbor(cell);
                if (candidate)
                {
                    // 새 셀은 다음 표본부터 시간을 누적합니다. 끊긴 전선의 기존 진행은 연결 복구 때 이어집니다.
                    unlockThrough = Math.Max(unlockThrough, _definition.RegionIds[cell]);
                    if (!suspendExpansion && _previousCandidate[cell])
                    {
                        if (!occupied && !previouslyOccupied) _held[cell] += elapsed;
                        else if (occupied && previouslyOccupied)
                            _held[cell] += Math.Clamp(EnemyContestSeconds - priorEnemyTime, 0, elapsed);
                    }

                    if (!suspendExpansion && _held[cell] >= holdSeconds)
                    {
                        captured.Add(cell);
                        changed = true;
                        _held[cell] = 0;
                        candidate = false;
                    }
                    else
                        _progress.Add(new AdjacentCellCaptureProgress(cell, _held[cell], _enemyTime[cell] >= EnemyContestSeconds));
                }
                // 마지막 사망 직후의 첫 표본에 전투 시간을 소급해서 더하지 않는다.
                _previousCandidate[cell] = candidate && !suspendExpansion;
            }

            _pressureEntries.Clear();
            if (_pressuredCells.Count > 0)
                foreach (var position in _previousPositions.Values)
                    if (_pressuredCells.Contains(position.Cell) && position.Entry is { } entry)
                        _pressureEntries.Add((position.Cell, entry.OutsideCell, entry.InsideCell));
            if (suspendExpansion) unlockThrough = 0;
            securedRegions = changed ? FindNewlySecuredRegions(snapshot, captured) : Array.Empty<int>();
            return changed;
        }

        // 마지막 유효 셀이 이번 관측에서 확보된 구역만 완료로 전달합니다.
        // 이미 확보된 구역, CU 시작 셀의 보정, 적의 점유 회수는 완료를 만들지 않습니다.
        private int[] FindNewlySecuredRegions(RegionGridSnapshot snapshot, List<int> captured)
        {
            var regions = new SortedSet<int>();
            foreach (int cell in captured)
            {
                int region = _definition.RegionIds[cell];
                if (cell != _seed && !snapshot.CapturedCells[cell] && region > 0)
                    regions.Add(region);
            }

            if (regions.Count == 0) return Array.Empty<int>();
            var ownedNow = new HashSet<int>(captured);
            for (int cell = 0; cell < _definition.RegionIds.Count && regions.Count > 0; cell++)
                if (_definition.CapturableCells[cell] && !ownedNow.Contains(cell))
                    regions.Remove(_definition.RegionIds[cell]);

            if (regions.Count == 0) return Array.Empty<int>();
            var result = new int[regions.Count];
            regions.CopyTo(result);
            return result;
        }

        private void ObserveEnemies(RegionGridSnapshot snapshot, IReadOnlyList<EnemySpatialInput> enemies)
        {
            Array.Clear(_enemies, 0, _enemies.Length);
            _currentPositions.Clear();
            foreach (var enemy in enemies)
            {
                if (enemy == null || !_definition.TryGetCellIndex(enemy.Position, out int cell)) continue;
                _enemies[cell]++;
                var entry = snapshot.CapturedCells[cell] && _previousPositions.TryGetValue(enemy.EntityId, out var previous)
                    ? FindEntry(snapshot, previous, cell, enemy.Position) : null;
                if (entry is { } edge && (!snapshot.CapturedCells[edge.InsideCell] || snapshot.CapturedCells[edge.OutsideCell]))
                    entry = null;
                _currentPositions[enemy.EntityId] = new EnemyPosition(cell, enemy.Position, entry);
            }
            (_previousPositions, _currentPositions) = (_currentPositions, _previousPositions);
        }

        private (int OutsideCell, int InsideCell)? FindEntry(RegionGridSnapshot snapshot, EnemyPosition previous,
            int cell, BattlefieldPoint point)
        {
            if (previous.Cell == cell) return previous.Entry;
            var grid = _definition.Geometry;
            int width = grid.CellsX;
            int x = cell % width, y = cell / width;
            int previousX = previous.Cell % width, previousY = previous.Cell / width;
            int dx = x - previousX, dy = y - previousY;
            if (Math.Abs(dx) > 1 || Math.Abs(dy) > 1) return null;
            if (dx == 0 || dy == 0) return CrossEdge(snapshot, previous.Cell, cell, previous.Entry);

            // 대각 표본은 두 격자선을 통과한 순서로 해석합니다. 모서리를 정확히 밟으면 방향을 표시하지 않습니다.
            double boundaryX = grid.MinimumX + Math.Max(x, previousX) * grid.CellWidth;
            double boundaryY = grid.MinimumY + Math.Max(y, previousY) * grid.CellHeight;
            double crossedX = (boundaryX - previous.Point.X) / (point.X - previous.Point.X);
            double crossedY = (boundaryY - previous.Point.Y) / (point.Y - previous.Point.Y);
            if (Math.Abs(crossedX - crossedY) < .000001) return null;

            int middle = crossedX < crossedY ? previousY * width + x : y * width + previousX;
            return CrossEdge(snapshot, middle, cell, CrossEdge(snapshot, previous.Cell, middle, previous.Entry));
        }

        private (int OutsideCell, int InsideCell)? CrossEdge(RegionGridSnapshot snapshot, int from, int to,
            (int OutsideCell, int InsideCell)? previousEntry)
        {
            if (!snapshot.CapturedCells[to]) return null;
            if (snapshot.CapturedCells[from]) return previousEntry;
            return _definition.CapturableCells[from] ? (from, to) : null;
        }

        private bool HasConnectedNeighbor(int cell)
        {
            int width = _definition.Geometry.CellsX;
            int x = cell % width;
            return (x > 0 && _connected[cell - 1]) || (x < width - 1 && _connected[cell + 1]) ||
                (cell >= width && _connected[cell - width]) || (cell + width < _connected.Length && _connected[cell + width]);
        }
    }
}
