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
                capturable: new[] { false, true, true, true, false });
            var rule = new AdjacentCellCapture(grid.Snapshot.Definition, 2);
            var result = new List<int>();

            rule.Tick(0, grid.Snapshot, NoEnemies, 30, 30, result, out _, out var secured);
            Assert.That(secured, Is.Empty);
            Assert.That(rule.Tick(30, grid.Snapshot, NoEnemies, 30, 30, result, out _, out secured), Is.True);
            Assert.That(secured, Is.EqualTo(new[] { 2, 3 }));
            grid.Apply(result, RegionCaptureUpdateMode.Replace, RegionChangeKind.StaticSecured, secured);
            Assert.That(grid.Snapshot.CaptureRatio, Is.EqualTo(1));
        }

        [Test]
        public void LossProgressReadsTheOwnedCellTimerAndClearsOnReliefOrLoss()
        {
            var grid = MakeGrid(new[] { 1, 1, 2 }, new[] { 0, 1 });
            var rule = new AdjacentCellCapture(grid.Snapshot.Definition, 0);
            var result = new List<int>();
            var pressure = new[] { At(0, "cu-1"), At(0, "cu-2"), At(1, "owned-1"), At(1, "owned-2"), At(2, "outside") };

            rule.Tick(0, grid.Snapshot, pressure, 30, 30, result, out _, out _);
            rule.Tick(10, grid.Snapshot, pressure, 30, 30, result, out _, out _);
            Assert.That(rule.LossProgress.Single().Cell, Is.EqualTo(1));
            Assert.That(rule.LossProgress.Single().ElapsedSeconds, Is.EqualTo(10));
            rule.Tick(10, grid.Snapshot, pressure, 30, 30, result, out _, out _);
            Assert.That(rule.LossProgress.Single().ElapsedSeconds, Is.EqualTo(10));

            rule.Tick(11, grid.Snapshot, new[] { At(1, "owned-1") }, 30, 30, result, out _, out _);
            Assert.That(rule.LossProgress, Is.Empty);
            rule.Tick(12, grid.Snapshot, pressure, 30, 30, result, out _, out _);
            Assert.That(rule.LossProgress.Single().ElapsedSeconds, Is.Zero);
            Assert.That(rule.Tick(42, grid.Snapshot, pressure, 30, 30, result, out _, out _), Is.True);
            Assert.That(rule.LossProgress, Is.Empty);
            Assert.That(result, Is.EqualTo(new[] { 0 }));
        }

        [Test]
        public void PressureExposesEachObservedEntryAndKeepsItOnlyWhileEnemiesRemain()
        {
            var grid = MakeGrid(Enumerable.Repeat(1, 9).ToArray(), new[] { 3, 4 }, 3);
            var rule = new AdjacentCellCapture(grid.Snapshot.Definition, 3);
            var result = new List<int>();
            rule.Tick(0, grid.Snapshot, new[] { At("north-1", 1.5, 2.5), At("north-2", 1.6, 2.6), At("east", 2.5, 1.5) },
                30, 30, result, out _, out _);
            var inside = new[] { At("north-1", 1.5, 1.5), At("north-2", 1.6, 1.6), At("east", 1.8, 1.5) };
            rule.Tick(1, grid.Snapshot, inside, 30, 30, result, out _, out _);
            rule.Tick(3, grid.Snapshot, inside, 30, 30, result, out _, out _);
            Assert.That(rule.LossProgress.Single().ElapsedSeconds, Is.EqualTo(2));
            Assert.That(rule.PressureEntries, Is.EquivalentTo(new[] { (4, 7, 4), (4, 5, 4) }));

            var eastAndSpawnedInside = new[] { inside[2], At("spawned-inside", 1.4, 1.7) };
            rule.Tick(4, grid.Snapshot, eastAndSpawnedInside, 30, 30, result, out _, out _);
            Assert.That(rule.PressureEntries.Single(), Is.EqualTo((4, 5, 4)));
            grid.Apply(new[] { 3, 4, 5 }, RegionCaptureUpdateMode.Replace);
            rule.Tick(5, grid.Snapshot, eastAndSpawnedInside, 30, 30, result, out _, out _);
            Assert.That(rule.LossProgress.Single().Cell, Is.EqualTo(4));
            Assert.That(rule.PressureEntries, Is.Empty);
        }

        [Test]
        public void EnemiesMovingDeeperKeepTheirDifferentFrontlineEntrances()
        {
            var grid = MakeGrid(Enumerable.Repeat(1, 9).ToArray(), new[] { 3, 4, 5 }, 3);
            var rule = new AdjacentCellCapture(grid.Snapshot.Definition, 3);
            var result = new List<int>();
            rule.Tick(0, grid.Snapshot, new[] { At("north", 1.5, 2.5), At("south", 2.5, .5) }, 30, 30, result, out _, out _);
            rule.Tick(1, grid.Snapshot, new[] { At("north", 1.5, 1.5), At("south", 2.5, 1.5) }, 30, 30, result, out _, out _);
            rule.Tick(2, grid.Snapshot, new[] { At("north", 2.2, 1.5), At("south", 2.5, 1.5) }, 30, 30, result, out _, out _);
            Assert.That(rule.LossProgress.Single().Cell, Is.EqualTo(5));
            Assert.That(rule.PressureEntries, Is.EquivalentTo(new[] { (5, 7, 4), (5, 2, 5) }));
        }

        [Test]
        public void DiagonalSamplesUseTheSideCrossedLastToEnterTheThreatenedCell()
        {
            var grid = MakeGrid(Enumerable.Repeat(1, 9).ToArray(), new[] { 3, 4 }, 3);
            var rule = new AdjacentCellCapture(grid.Snapshot.Definition, 3);
            var result = new List<int>();
            rule.Tick(0, grid.Snapshot, new[] { At("north", 2.01, 2.6), At("east", 2.5, 2.05) }, 30, 30, result, out _, out _);
            rule.Tick(1, grid.Snapshot, new[] { At("north", 1.8, 1.9), At("east", 1.95, 1.8) }, 30, 30, result, out _, out _);
            Assert.That(rule.PressureEntries, Is.EquivalentTo(new[] { (4, 7, 4), (4, 5, 4) }));
        }

        [Test]
        public void SpawningInsideAndUnobservedCrossingsStillReportLossWithoutAnEntrySide()
        {
            var grid = MakeGrid(Enumerable.Repeat(1, 12).ToArray(), new[] { 5, 6 }, 3);
            var rule = new AdjacentCellCapture(grid.Snapshot.Definition, 5);
            var result = new List<int>();
            rule.Tick(0, grid.Snapshot, new[] { At("jump", .5, .5), At("corner", 3.5, 2.5) }, 30, 30, result, out _, out _);
            rule.Tick(1, grid.Snapshot, new[] { At("jump", 2.5, 1.5), At("corner", 2.5, 1.5), At("spawn", 2.3, 1.4) },
                30, 30, result, out _, out _);
            Assert.That(rule.LossProgress.Single().Cell, Is.EqualTo(6));
            Assert.That(rule.PressureEntries, Is.Empty);
        }

        private static RegionGridState MakeGrid(int[] ids, int[] owned, int rows = 1, bool[] capturable = null)
        {
            int columns = ids.Length / rows;
            var geometry = new BattlefieldGridConfiguration(new BattlefieldPoint(columns * .5, rows * .5),
                0, columns, rows, columns, rows);
            var state = new RegionGridState(new MatchId("connected-capture"), Guid.NewGuid(),
                new RegionGridDefinition(geometry, ids, capturable));
            state.Apply(owned, RegionCaptureUpdateMode.Replace);
            return state;
        }

        private static EnemySpatialInput At(int cell, string id) =>
            new(new EntityId(id), new BattlefieldPoint(cell + .5, .5));

        private static EnemySpatialInput At(string id, double x, double y) =>
            new(new EntityId(id), new BattlefieldPoint(x, y));
    }
}
