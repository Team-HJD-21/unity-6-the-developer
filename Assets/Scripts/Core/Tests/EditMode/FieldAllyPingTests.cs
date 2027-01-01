using System;
using NUnit.Framework;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEngine;

namespace TeamHJD.Game.Tests.EditMode
{
    public sealed class FieldAllyPingTests
    {
        private sealed class Clock : IMatchTime
        {
            public Guid Epoch = Guid.NewGuid();
            public bool Paused;
            public double ElapsedSeconds { get; set; }
            public bool IsAvailable { get; set; } = true;
            public MatchTimeSnapshot Snapshot => new(new MatchId("ally-ping"), Epoch, 1,
                ElapsedSeconds, 0, 1, Paused, IsAvailable);
        }

        [TestCase(TeamPingKind.Attack, AllyPingKind.Attack)]
        [TestCase(TeamPingKind.Defend, AllyPingKind.Defend)]
        [TestCase(TeamPingKind.Retreat, AllyPingKind.Retreat)]
        public void OnlyValidatedLocalRequestsReachTheCompanion(TeamPingKind kind, AllyPingKind expected)
        {
            var grid = new RegionGridDefinition(BattlefieldGridConfiguration.Default);
            using var pings = new MatchTeamPings(grid);
            using var source = new FieldAllyPingSource(new Clock(), () => true);
            pings.LocalIntentAccepted += source.Offer;
            Vector2 point = new((float)((grid.Geometry.MinimumX + grid.Geometry.MaximumX) * .5),
                (float)((grid.Geometry.MinimumY + grid.Geometry.MaximumY) * .5));

            Assert.That(pings.TrySend(new Vector2(float.NaN, 0), kind), Is.False);
            Assert.That(pings.TrySend(point, (TeamPingKind)255), Is.False);
            Assert.That(pings.TrySend(point, kind), Is.True);
            Assert.That(pings.TrySend(point, kind), Is.False);
            Assert.That(source.TryRead(out var hint), Is.True);
            Assert.That(hint.Revision, Is.EqualTo(1));
            Assert.That(hint.Kind, Is.EqualTo(expected));
            Assert.That(hint.Position, Is.EqualTo(new BattlefieldPoint(point.x, point.y)));
        }

        [TestCase(TeamPingKind.Location)]
        [TestCase(TeamPingKind.OnMyWay)]
        public void CommunicationDoesNotReplaceAnEarlierRequest(TeamPingKind social)
        {
            var grid = new RegionGridDefinition(BattlefieldGridConfiguration.Default);
            using var pings = new MatchTeamPings(grid);
            using var source = new FieldAllyPingSource(new Clock(), () => true);
            pings.LocalIntentAccepted += source.Offer;
            source.Offer(AllyPingKind.Attack, new BattlefieldPoint(1, 2));
            var point = new Vector2((float)grid.Geometry.MinimumX, (float)grid.Geometry.MinimumY);
            Assert.That(pings.TrySend(point, social), Is.True);
            Assert.That(pings.TryLatest(false, out _, out _, out var visible), Is.True);
            Assert.That(visible, Is.EqualTo(social));
            Assert.That(source.TryRead(out var hint), Is.True);
            Assert.That(hint.Kind, Is.EqualTo(AllyPingKind.Attack));
            Assert.That(source.Revision, Is.EqualTo(1));
        }

        [Test]
        public void MapPauseHoldsOnlyTheLastRequestAndReadingDoesNotRefreshIt()
        {
            var time = new Clock { Paused = true };
            using var source = new FieldAllyPingSource(time, () => true);
            source.Offer(AllyPingKind.Attack, default);
            source.Offer(AllyPingKind.Defend, default);
            source.Pump();
            Assert.That(source.TryRead(out _), Is.False);
            time.Paused = false;
            Assert.That(source.TryRead(out var hint), Is.True);
            Assert.That(hint.Kind, Is.EqualTo(AllyPingKind.Defend));
            Assert.That(hint.Revision, Is.EqualTo(2));
            time.ElapsedSeconds = 4.9;
            Assert.That(source.TryRead(out _), Is.True);
            time.ElapsedSeconds = 5;
            Assert.That(source.TryRead(out _), Is.False);
            source.Offer(AllyPingKind.Defend, default);
            Assert.That(source.Revision, Is.EqualTo(3));
        }

        [Test]
        public void RecoveryClockLossOrRollbackCannotReviveARequest()
        {
            var time = new Clock();
            using var source = new FieldAllyPingSource(time, () => true);
            source.Offer(AllyPingKind.Defend, default);
            time.ElapsedSeconds = 2;
            source.Pump();
            time.ElapsedSeconds = 1;
            Assert.That(source.TryRead(out _), Is.False);
            source.Offer(AllyPingKind.Defend, default);
            time.Epoch = Guid.NewGuid();
            Assert.That(source.TryRead(out _), Is.False);
            source.Offer(AllyPingKind.Defend, default);
            time.IsAvailable = false;
            source.Pump();
            time.IsAvailable = true;
            Assert.That(source.TryRead(out _), Is.False);
        }

        [Test]
        public void HandoffMustFinishAndAnOldBindingNeverReceivesAnotherRequest()
        {
            bool ready = false;
            using var source = new FieldAllyPingSource(new Clock(), () => ready);
            source.Offer(AllyPingKind.Attack, default);
            ready = true;
            Assert.That(source.Revision, Is.Zero);
            Assert.That(source.TryRead(out _), Is.False);
            source.Offer(AllyPingKind.Retreat, default);
            Assert.That(source.TryRead(out _), Is.True);
            ready = false;
            source.Pump();
            ready = true;
            Assert.That(source.TryRead(out _), Is.False);
            source.Dispose();
            source.Offer(AllyPingKind.Defend, default);
            Assert.That(source.Revision, Is.EqualTo(1));
            Assert.That(source.TryRead(out _), Is.False);
        }
    }
}
