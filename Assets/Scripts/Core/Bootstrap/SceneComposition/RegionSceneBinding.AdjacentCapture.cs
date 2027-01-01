using System;
using System.Collections.Generic;
using TeamHJD.Game.Application;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    public sealed partial class RegionSceneBinding
    {
        private AdjacentCellCapture _cellCapture;
        private readonly List<int> _cellCaptureResult = new();

        public bool UsesConnectedCellCapture => gameObject.scene.name == "Stage_1" &&
            _source?.Snapshot.Mode == RegionPolicyMode.Static;
        public IReadOnlyList<AdjacentCellCaptureProgress> CellCaptureProgress =>
            _cellCapture?.Progress ?? Array.Empty<AdjacentCellCaptureProgress>();
        public IReadOnlyList<AdjacentCellLossProgress> CellLossProgress =>
            _cellCapture?.LossProgress ?? Array.Empty<AdjacentCellLossProgress>();
        public IReadOnlyCollection<(int ThreatenedCell, int OutsideCell, int InsideCell)> CellPressureEntries =>
            _cellCapture?.PressureEntries ?? Array.Empty<(int, int, int)>();

        private void TickConnectedCells(double gameSeconds, IReadOnlyList<EnemySpatialInput> livingEnemies)
        {
            var basis = _source.Snapshot;
            if (_cellCapture.Tick(gameSeconds, basis, livingEnemies, captureHoldSeconds, captureLossSeconds,
                    _cellCaptureResult, out int unlockThrough, out int[] securedRegions, _session.IsExpansionSuspended))
            {
                var status = _session.UpdateRegionCapture(basis, _cellCaptureResult, RegionCaptureUpdateMode.Replace,
                    securedRegions.Length > 0 ? RegionChangeKind.StaticSecured : RegionChangeKind.AdjacentCapture,
                    securedRegions);
                if (status != RegionUpdateStatus.Applied)
                    throw new InvalidOperationException("Cell capture requires the current region snapshot.");
            }

            // 해금은 별도 원본입니다. 적이 리전을 탈취해도 이미 열린 터렛은 잠그지 않습니다.
            var current = _source.Snapshot;
            if (unlockThrough > 0 && !current.IsRegionUnlocked(unlockThrough))
                _session.UnlockRegionsThrough(current, unlockThrough);
        }
    }
}
