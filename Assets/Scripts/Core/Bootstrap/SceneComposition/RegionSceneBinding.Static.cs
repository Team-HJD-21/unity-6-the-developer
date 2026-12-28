// 실제 전투 관측을 정적 확보 규칙에 넣고 확정 셀·해금만 Match 원본에 반영합니다.
// 게임 규칙은 StaticRegionCapture, Scene 조회/피해 구독은 이 조립 계층이 맡습니다.
using System;
using System.Collections.Generic;
using System.Linq;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEngine;
using UnityEngine.AI;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    public sealed partial class RegionSceneBinding
    {
        [SerializeField, Min(1)] private float captureHoldSeconds = 30;
        [SerializeField, Min(1)] private float captureAbandonSeconds = 180;
        [SerializeField, Min(1)] private float captureLossSeconds = 30;
        [SerializeField, Min(1)] private float captureMinimumDamage = 20;
        [SerializeField, Min(0)] private int captureEnemiesPerParticipant = 2;
        private readonly SortedDictionary<int, StaticRegionCapture> _staticCapture = new();
        private readonly List<IEnemyCombatSource> _combatSources = new();
        private RegionGridChange _lastStaticLoss;
        private IReadOnlyList<int> _lastStaticLostRegions = Array.Empty<int>();
        public IReadOnlyList<StaticRegionCaptureSnapshot> StaticCaptureProgress =>
            _staticCapture.Values.Select(state => state.Snapshot).ToArray();

        /// <summary>Host 진단에서 같은 표본에 포함된 확보와 상실을 함께 표시할 때 사용합니다.</summary>
        public IReadOnlyList<int> GetStaticLostRegions(RegionGridSnapshot snapshot) =>
            snapshot != null && ReferenceEquals(snapshot.Change, _lastStaticLoss)
                ? _lastStaticLostRegions : Array.Empty<int>();

        public StaticRegionCaptureSettings CaptureSettings => new StaticRegionCaptureSettings(captureHoldSeconds,
            captureAbandonSeconds, captureLossSeconds, captureMinimumDamage, captureEnemiesPerParticipant);

        /// <summary>Game Debugger가 시험값을 명시 적용합니다. 현재 진행 초는 보존하고 다음 관측부터 판정합니다.</summary>
        public void ConfigureCapture(StaticRegionCaptureSettings settings)
        {
            if (!HasWriteAuthority || settings == null) throw new InvalidOperationException("Only the current Host may tune capture.");
            if (new[] { settings.HoldSeconds, settings.AbandonSeconds, settings.LossSeconds, settings.MinimumTeamDamage }
                    .Any(value => value > float.MaxValue)) throw new ArgumentOutOfRangeException(nameof(settings));
            captureHoldSeconds = (float)settings.HoldSeconds; captureAbandonSeconds = (float)settings.AbandonSeconds;
            captureLossSeconds = (float)settings.LossSeconds; captureMinimumDamage = (float)settings.MinimumTeamDamage;
            captureEnemiesPerParticipant = settings.EnemiesPerParticipant;
        }

        public void BindCombatSources(IEnumerable<IEnemyCombatSource> sources)
        {
            ReleaseCombatSources();
            if (sources == null) throw new ArgumentNullException(nameof(sources));
            foreach (var source in sources.Distinct())
                if (source != null) { source.DamageObserved += OnEnemyDamage; _combatSources.Add(source); }
        }

        private void ReleaseCombatSources()
        {
            foreach (var source in _combatSources) source.DamageObserved -= OnEnemyDamage;
            _combatSources.Clear();
        }

        private void OnEnemyDamage(EnemyDamageObservation damage)
        {
            if (_cellCapture != null || !HasWriteAuthority || _source.Snapshot.Mode != RegionPolicyMode.Static ||
                damage.MatchId != _source.Snapshot.MatchId ||
                (damage.Contributor != EnemyDamageContributor.Player && damage.Contributor != EnemyDamageContributor.Turret) ||
                !_definition.TryGetCellIndex(damage.Position, out int cell)) return;
            int region = _definition.RegionIds[cell];
            if (_source.Snapshot.IsRegionUnlocked(region) && _staticCapture.TryGetValue(region, out var progress))
                progress.RecordDamage(damage.Damage);
        }

        private void ResetStaticCapture(RegionGridDefinition definition)
        {
            _lastStaticLoss = null;
            _lastStaticLostRegions = Array.Empty<int>();
            _staticCapture.Clear();
            _cellCapture = UsesConnectedCellCapture
                ? new AdjacentCellCapture(definition, InitialControlUnitCells(definition)[0]) : null;
            if (_cellCapture != null) return;
            foreach (int id in definition.RegionIds.Distinct().Where(id => id > 0))
                if (Enumerable.Range(0, definition.RegionIds.Count).Any(i => definition.RegionIds[i] == id && definition.CapturableCells[i]))
                    _staticCapture.Add(id, new StaticRegionCapture(id));
        }

        private IReadOnlyList<int> InitialControlUnitCells(RegionGridDefinition definition)
        {
            bool hasCenterCell = definition.TryGetCellIndex(ControlUnitPosition(), out int centerCell);
            var cells = new List<int>();
            var selected = new HashSet<int>();
            if (hasCenterCell && definition.CapturableCells[centerCell])
            {
                cells.Add(centerCell);
                selected.Add(centerCell);
            }

            var grid = definition.Geometry;
            foreach (var footprint in _controlUnit.GetComponentsInChildren<CompositeCollider2D>())
            {
                if (!footprint || !footprint.enabled || footprint.isTrigger) continue;
                Bounds bounds = footprint.bounds;
                int minX = Math.Max(0, (int)Math.Floor((bounds.min.x - grid.MinimumX) / grid.CellWidth));
                int maxX = Math.Min(grid.CellsX - 1, (int)Math.Floor((bounds.max.x - grid.MinimumX) / grid.CellWidth));
                int minY = Math.Max(0, (int)Math.Floor((bounds.min.y - grid.MinimumY) / grid.CellHeight));
                int maxY = Math.Min(grid.CellsY - 1, (int)Math.Floor((bounds.max.y - grid.MinimumY) / grid.CellHeight));
                for (int y = minY; y <= maxY; y++)
                for (int x = minX; x <= maxX; x++)
                {
                    int index = definition.GetCellIndex(x, y);
                    if (!definition.CapturableCells[index]) continue;
                    double left = grid.MinimumX + x * grid.CellWidth;
                    double bottom = grid.MinimumY + y * grid.CellHeight;
                    if (bounds.max.x <= left || bounds.min.x >= left + grid.CellWidth ||
                        bounds.max.y <= bottom || bounds.min.y >= bottom + grid.CellHeight || !selected.Add(index))
                        continue;
                    cells.Add(index);
                }
            }
            if (cells.Count == 0)
                throw new InvalidOperationException("CU footprint must overlap at least one capturable land cell.");
            return cells;
        }

        private void InitializeStaticCapture()
        {
            _session.UnlockRegionsThrough(_source.Snapshot, 1);
            _session.UpdateRegionCapture(_source.Snapshot, InitialControlUnitCells(_definition), RegionCaptureUpdateMode.Replace);
            ResetStaticCapture(_definition);
        }

        /// <summary>Scene의 실제 생존 위치 표본 후 호출합니다. 참가자 수는 타이머 배속으로 사용하지 않습니다.</summary>
        public void TickStaticCapture(double gameSeconds, IReadOnlyList<PlayerSpatialInput> livingPlayers,
            IReadOnlyList<EnemySpatialInput> livingEnemies)
        {
            if (!HasWriteAuthority || _source.Snapshot.Mode != RegionPolicyMode.Static) return;
            if (_source.Snapshot.UnlockedRegionIds.Count == 0) InitializeStaticCapture();
            if (_cellCapture != null)
            {
                TickConnectedCells(gameSeconds, livingEnemies);
                return;
            }
            var participants = new Dictionary<int, int>();
            var enemies = new Dictionary<int, int>();
            foreach (var player in livingPlayers) CountRegion(player.Position, participants);
            foreach (var enemy in livingEnemies) CountRegion(enemy.Position, enemies);
            var settings = CaptureSettings;
            var basis = _source.Snapshot;
            var cells = new HashSet<int>(Enumerable.Range(0, basis.CapturedCells.Count).Where(i => basis.CapturedCells[i]));
            var secured = new List<int>();
            List<int> lost = null;
            bool captureChanged = false;
            int unlockThrough = 0;
            foreach (var progress in _staticCapture.Values)
            {
                participants.TryGetValue(progress.RegionId, out int allies);
                enemies.TryGetValue(progress.RegionId, out int pressure);
                bool changed = progress.Tick(gameSeconds, _source.Snapshot.IsRegionUnlocked(progress.RegionId), allies, pressure, settings);
                if (changed)
                {
                    captureChanged = true;
                    if (progress.IsSecured) secured.Add(progress.RegionId);
                    else (lost ??= new List<int>()).Add(progress.RegionId);
                    for (int i = 0; i < _definition.RegionIds.Count; i++)
                        if (_definition.RegionIds[i] == progress.RegionId && _definition.CapturableCells[i])
                        {
                            if (progress.IsSecured) cells.Add(i);
                            else cells.Remove(i);
                        }
                }
                if (progress.IsSecured)
                {
                    // 물만 있는 빈 구역은 건너뛰고 다음 실제 점유 대상 구역을 엽니다.
                    int next = _staticCapture.Keys.FirstOrDefault(id => id > progress.RegionId);
                    if (next > 0 && !basis.IsRegionUnlocked(next)) unlockThrough = Math.Max(unlockThrough, next);
                }
            }
            if (captureChanged)
            {
                foreach (int cu in InitialControlUnitCells(_definition)) cells.Add(cu);
                // 같은 표본의 여러 구역을 한 번에 확정해 UI/전송이 중간 상태를 소비하지 않습니다.
                var result = _session.UpdateRegionCapture(basis, cells, RegionCaptureUpdateMode.Replace,
                    secured.Count > 0 ? RegionChangeKind.StaticSecured : RegionChangeKind.StaticLost, secured);
                if (result != RegionUpdateStatus.Applied)
                    throw new InvalidOperationException("The capture observation no longer belongs to this Region revision.");
                if (lost != null)
                {
                    _lastStaticLoss = _source.Snapshot.Change;
                    _lastStaticLostRegions = lost.AsReadOnly();
                }
            }
            if (unlockThrough > 0) _session.UnlockRegionsThrough(_source.Snapshot, unlockThrough);
        }

        private void CountRegion(BattlefieldPoint position, Dictionary<int, int> counts)
        {
            if (!_definition.TryGetCellIndex(position, out int cell)) return;
            int region = _definition.RegionIds[cell];
            if (region <= 0) return;
            counts.TryGetValue(region, out int count); counts[region] = count + 1;
        }

        private RegionGridDefinition WithWalkableMask(RegionGridDefinition definition)
        {
            // 편집기 단위 구성 검사는 NavMesh 없이도 값을 만들 수 있습니다. 실제 Match는 지형을 반드시 확인합니다.
            if (!UnityEngine.Application.isPlaying) return WithControlUnitFootprint(WithCaptureExclusions(definition));
            var mesh = NavMesh.CalculateTriangulation();
            if (mesh.indices.Length == 0) throw new InvalidOperationException("Load the Stage NavMesh before preparing its capture grid.");
            var mask = new bool[definition.Geometry.TotalCellCount];
            var rasterizer = new TriangleGridRasterizer();
            for (int i = 0; i < mesh.indices.Length; i += 3)
            {
                var a = mesh.vertices[mesh.indices[i]]; var b = mesh.vertices[mesh.indices[i + 1]];
                var c = mesh.vertices[mesh.indices[i + 2]];
                foreach (int cell in rasterizer.Rasterize(new BattlefieldPoint(a.x, a.y),
                        new BattlefieldPoint(b.x, b.y), new BattlefieldPoint(c.x, c.y), definition.Geometry)) mask[cell] = true;
            }
            if (!mask.Any(value => value)) throw new InvalidOperationException("The Stage has no capturable land inside its grid.");
            return WithControlUnitFootprint(WithCaptureExclusions(new RegionGridDefinition(definition.Geometry, definition.RegionIds, mask)));
        }


        private RegionGridDefinition WithControlUnitFootprint(RegionGridDefinition definition)
        {
            if (_controlUnit == null) return definition;
            var grid = definition.Geometry;
            var mask = definition.CapturableCells.ToArray();
            bool changed = false;
            foreach (var footprint in _controlUnit.GetComponentsInChildren<CompositeCollider2D>())
            {
                if (!footprint || !footprint.enabled || footprint.isTrigger) continue;
                Bounds bounds = footprint.bounds;
                int minX = Math.Max(0, (int)Math.Floor((bounds.min.x - grid.MinimumX) / grid.CellWidth));
                int maxX = Math.Min(grid.CellsX - 1, (int)Math.Floor((bounds.max.x - grid.MinimumX) / grid.CellWidth));
                int minY = Math.Max(0, (int)Math.Floor((bounds.min.y - grid.MinimumY) / grid.CellHeight));
                int maxY = Math.Min(grid.CellsY - 1, (int)Math.Floor((bounds.max.y - grid.MinimumY) / grid.CellHeight));
                for (int y = minY; y <= maxY; y++)
                for (int x = minX; x <= maxX; x++)
                {
                    double left = grid.MinimumX + x * grid.CellWidth;
                    double bottom = grid.MinimumY + y * grid.CellHeight;
                    if (bounds.max.x <= left || bounds.min.x >= left + grid.CellWidth ||
                        bounds.max.y <= bottom || bounds.min.y >= bottom + grid.CellHeight)
                        continue;
                    int index = definition.GetCellIndex(x, y);
                    if (mask[index]) continue;
                    mask[index] = true;
                    changed = true;
                }
            }
            return changed ? new RegionGridDefinition(grid, definition.RegionIds, mask) : definition;
        }
        // 지형의 통행 가능성과 별도로 지정 진입로 등을 점유 분모에서 뺍니다. 선/점 접촉만으로 이웃 셀을 제외하지 않습니다.
        private RegionGridDefinition WithCaptureExclusions(RegionGridDefinition definition)
        {
            if (_captureExcludedAreas == null || _captureExcludedAreas.Length == 0) return definition;
            var mask = definition.CapturableCells.ToArray();
            var grid = definition.Geometry;
            foreach (var area in _captureExcludedAreas)
            {
                if (!float.IsFinite(area.center.x) || !float.IsFinite(area.center.y) ||
                    !float.IsFinite(area.size.x) || !float.IsFinite(area.size.y) || area.size.x <= 0 || area.size.y <= 0)
                    throw new InvalidOperationException("Capture exclusion requires a finite positive world XY rectangle.");
                for (int y = 0; y < grid.CellsY; y++)
                    for (int x = 0; x < grid.CellsX; x++)
                    {
                        double left = grid.MinimumX + x * grid.CellWidth, bottom = grid.MinimumY + y * grid.CellHeight;
                        if (area.max.x > left && area.min.x < left + grid.CellWidth &&
                            area.max.y > bottom && area.min.y < bottom + grid.CellHeight) mask[y * grid.CellsX + x] = false;
                    }
            }
            if (!mask.Any(value => value)) throw new InvalidOperationException("Capture exclusions removed every eligible cell.");
            return new RegionGridDefinition(grid, definition.RegionIds, mask);
        }
    }
}
