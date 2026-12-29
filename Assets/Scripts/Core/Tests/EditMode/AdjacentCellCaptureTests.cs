using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Tests.EditMode
{
    public sealed class AdjacentCellCaptureTests
    {
        private static readonly EnemySpatialInput[] NoEnemies = Array.Empty<EnemySpatialInput>();

        [Test]
        public void FrontierUnlocksNextRegionBeforeHoldingAndSeedsExpansionOnlyOnTheNextSample()
        {
            var grid = MakeGrid(new[] { 1, 2, 3 }, new[] { 0 });
            var rule = new AdjacentCellCapture(grid.Snapshot.Definition, 0);
            var result = new List<int>();

            Assert.That(rule.Tick(0, grid.Snapshot, NoEnemies, 30, 30, result, out int unlock, out _), Is.False);
            Assert.That(unlock, Is.EqualTo(2));
            Assert.That(rule.Progress.Select(p => p.Cell), Is.EqualTo(new[] { 1 }));
            Assert.That(rule.Tick(29, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _), Is.False);
            Assert.That(rule.Tick(30, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _), Is.True);
            Assert.That(result, Is.EqualTo(new[] { 0, 1 }));
            grid.Apply(result, RegionCaptureUpdateMode.Replace, RegionChangeKind.AdjacentCapture);

            Assert.That(rule.Tick(30.1, grid.Snapshot, NoEnemies, 30, 30, result, out unlock, out _), Is.False);
            Assert.That(unlock, Is.EqualTo(3));
            Assert.That(rule.Progress.Single().HoldSeconds, Is.Zero);
        }

        [Test]
        public void FieldBossPauseKeepsEarnedSecondsAndExcludesBattleDuration()
        {
            var grid = MakeGrid(new[] { 1, 2 }, new[] { 0 });
            var rule = new AdjacentCellCapture(grid.Snapshot.Definition, 0);
            var result = new List<int>();
            rule.Tick(0, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _);
            rule.Tick(10, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _);
            rule.PauseExpansion();
            Assert.That(rule.Tick(150, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _, suspendExpansion: true), Is.False);
            Assert.That(rule.Tick(190, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _, suspendExpansion: true), Is.False);
            Assert.That(rule.Tick(200, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _), Is.False);
            Assert.That(rule.Progress.Single().HoldSeconds, Is.EqualTo(10));
            Assert.That(rule.Tick(220, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _), Is.True);
        }

        [Test]
        public void FieldBossBlocksOnlyExpansionAndKeepsPressureAcrossSpawn()
        {
            var grid = MakeGrid(new[] { 1, 1, 2, 3 }, new[] { 0, 1, 2 });
            var rule = new AdjacentCellCapture(grid.Snapshot.Definition, 0);
            var result = new List<int>();
            var pressure = new[] { At(0, "cu-a"), At(0, "cu-b"), At(2, "a"), At(2, "b") };

            rule.Tick(0, grid.Snapshot, pressure, 30, 30, result, out _, out _);
            rule.Tick(29, grid.Snapshot, pressure, 30, 30, result, out _, out _);
            rule.PauseExpansion();
            Assert.That(rule.Tick(30, grid.Snapshot, pressure, 30, 30, result, out var unlock, out var secured,
                suspendExpansion: true), Is.True);
            Assert.That(result, Is.EqualTo(new[] { 0, 1 }), "CU는 남고 압박받던 셀만 상실한다.");
            Assert.That(unlock, Is.Zero);
            Assert.That(secured, Is.Empty);
            grid.Apply(result, RegionCaptureUpdateMode.Replace, RegionChangeKind.AdjacentCapture);

            // 기존에 잃은 셀도 전투가 끝나기 전에는 재확보할 수 없다.
            rule.Tick(31, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _, suspendExpansion: true);
            Assert.That(rule.Tick(90, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _, suspendExpansion: true), Is.False);
            Assert.That(rule.Progress.Single().HoldSeconds, Is.Zero);
            Assert.That(rule.Tick(91, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _), Is.False);
            Assert.That(rule.Tick(121, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _), Is.True);
            Assert.That(result, Is.EquivalentTo(new[] { 0, 1, 2 }));
        }

        [Test]
        public void OneEnemyPausesAndClearedCellResumesButSingleEnemyCannotTakeAnOwnedCell()
        {
            var grid = MakeGrid(new[] { 1, 2 }, new[] { 0 });
            var rule = new AdjacentCellCapture(grid.Snapshot.Definition, 0);
            var result = new List<int>();
            var pressure = new[] { At(1, "one") };

            rule.Tick(0, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _);
            rule.Tick(10, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _);
            rule.Tick(11, grid.Snapshot, pressure, 30, 30, result, out _, out _);
            rule.Tick(110, grid.Snapshot, pressure, 30, 30, result, out _, out _);
            Assert.That(rule.Progress.Single().HoldSeconds, Is.EqualTo(12));
            Assert.That(rule.Progress.Single().IsContested, Is.True);
            rule.Tick(111, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _);
            Assert.That(rule.Tick(129, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _), Is.True);
            grid.Apply(result, RegionCaptureUpdateMode.Replace);
            rule.Tick(130, grid.Snapshot, pressure, 30, 30, result, out _, out _);
            Assert.That(rule.Tick(190, grid.Snapshot, pressure, 30, 30, result, out _, out _), Is.False);
            Assert.That(result, Is.EqualTo(new[] { 0, 1 }));
        }

        [Test]
        public void LostBridgeStopsExpansionOnTheSameTickAndPreservesTheIslandAndCu()
        {
            var grid = MakeGrid(new[] { 1, 1, 2, 3 }, new[] { 0, 1, 2 });
            grid.UnlockThrough(3);
            var rule = new AdjacentCellCapture(grid.Snapshot.Definition, 0);
            var result = new List<int>();
            var enemies = new[] { At(0, "s1"), At(0, "s2"), At(1, "b1"), At(1, "b2") };

            rule.Tick(0, grid.Snapshot, enemies, 30, 30, result, out _, out _);
            Assert.That(rule.Tick(30, grid.Snapshot, enemies, 30, 30, result, out int unlock, out _), Is.True);
            Assert.That(result, Is.EqualTo(new[] { 0, 2 }));
            Assert.That(unlock, Is.EqualTo(1));
            Assert.That(rule.Progress, Is.Empty);
            grid.Apply(result, RegionCaptureUpdateMode.Replace, RegionChangeKind.AdjacentCapture);
            Assert.That(grid.Snapshot.UnlockedRegionIds, Is.EqualTo(new[] { 1, 2, 3 }));

            rule.Tick(31, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _);
            Assert.That(rule.Progress.Select(p => p.Cell), Is.EqualTo(new[] { 1 }));
            Assert.That(rule.Tick(61, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _), Is.True);
            Assert.That(result, Is.EquivalentTo(new[] { 0, 1, 2 }));
            grid.Apply(result, RegionCaptureUpdateMode.Replace);
            rule.Tick(61.1, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _);
            Assert.That(rule.Progress.Select(p => p.Cell), Is.EqualTo(new[] { 3 }));
        }

        [Test]
        public void OnlyTheLastEligibleCellCompletesARegionAndReacquisitionCanCompleteItAgain()
        {
            var grid = MakeGrid(new[] { 1, 1, 1, 2 }, new[] { 0 });
            var rule = new AdjacentCellCapture(grid.Snapshot.Definition, 0);
            var result = new List<int>();

            rule.Tick(0, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _);
            Assert.That(rule.Tick(30, grid.Snapshot, NoEnemies, 30, 30, result, out _, out var secured), Is.True);
            Assert.That(secured, Is.Empty);
            grid.Apply(result, RegionCaptureUpdateMode.Replace, RegionChangeKind.AdjacentCapture);

            rule.Tick(31, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _);
            Assert.That(rule.Tick(61, grid.Snapshot, NoEnemies, 30, 30, result, out _, out secured), Is.True);
            Assert.That(secured, Is.EqualTo(new[] { 1 }));
            grid.Apply(result, RegionCaptureUpdateMode.Replace, RegionChangeKind.StaticSecured, secured);
            Assert.That(grid.Snapshot.Change.SecuredRegionIds, Is.EqualTo(new[] { 1 }));

            var pressure = new[] { At(1, "loss-a"), At(1, "loss-b"), At(3, "contest") };
            rule.Tick(62, grid.Snapshot, pressure, 30, 30, result, out _, out _);
            Assert.That(rule.Tick(92, grid.Snapshot, pressure, 30, 30, result, out _, out secured), Is.True);
            Assert.That(secured, Is.Empty);
            Assert.That(result, Is.EquivalentTo(new[] { 0, 2 }));
            grid.Apply(result, RegionCaptureUpdateMode.Replace, RegionChangeKind.AdjacentCapture);

            rule.Tick(93, grid.Snapshot, NoEnemies, 30, 30, result, out _, out _);
            Assert.That(rule.Tick(123, grid.Snapshot, NoEnemies, 30, 30, result, out _, out secured), Is.True);
            Assert.That(secured, Is.EqualTo(new[] { 1 }));
            grid.Apply(result, RegionCaptureUpdateMode.Replace, RegionChangeKind.StaticSecured, secured);
            Assert.That(rule.Tick(123, grid.Snapshot, NoEnemies, 30, 30, result, out _, out secured), Is.False);
            Assert.That(secured, Is.Empty);
        }

        [Test]
        public void SimultaneousCompletionsIgnoreSeedRegionAndNonCapturableCells()
        {
            var grid = MakeGrid(new[] { 2, 2, 1, 3, 3 }, new[] { 2 },
                new[] { false, true, true, true, false });
            var rule = new AdjacentCellCapture(grid.Snapshot.Definition, 2);
            var result = new List<int>();

            rule.Tick(0, grid.Snapshot, NoEnemies, 30, 30, result, out _, out var secured);
            Assert.That(secured, Is.Empty);
            Assert.That(rule.Tick(30, grid.Snapshot, NoEnemies, 30, 30, result, out _, out secured), Is.True);
            Assert.That(secured, Is.EqualTo(new[] { 2, 3 }));
            grid.Apply(result, RegionCaptureUpdateMode.Replace, RegionChangeKind.StaticSecured, secured);
            Assert.That(grid.Snapshot.CaptureRatio, Is.EqualTo(1));
        }

        private static RegionGridState MakeGrid(int[] ids, int[] owned, bool[] capturable = null)
        {
            var geometry = new BattlefieldGridConfiguration(new BattlefieldPoint(ids.Length * .5, .5),
                0, ids.Length, 1, ids.Length, 1);
            var state = new RegionGridState(new MatchId("connected-capture"), Guid.NewGuid(),
                new RegionGridDefinition(geometry, ids, capturable));
            state.Apply(owned, RegionCaptureUpdateMode.Replace);
            return state;
        }

        private static EnemySpatialInput At(int cell, string id) =>
            new(new EntityId(id), new BattlefieldPoint(cell + .5, .5));
    }
}
