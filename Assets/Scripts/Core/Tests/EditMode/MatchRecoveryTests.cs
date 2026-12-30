// 실제 Host 원본 port로 구조 유지·입력 취소·팀 예산·실패 차감 경계를 검사합니다.
using System;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
namespace TeamHJD.Game.Tests.EditMode
{
    public sealed class MatchRecoveryTests
    {
        private static readonly PlayerId A = new("a"), B = new("b"), C = new("c");
        private sealed class Clock : IMatchClock { public double Now; public double ElapsedSeconds => Now; }
        private sealed class Actor : IPlayerRescueActor, ISafetyRecoveryParticipant
        {
            public int Recoveries;
            public void OnSafetyRecoveryCompleted() => Recoveries++;
            public bool Alive = true, Available = true, Interact = true;
            public double X, Ratio; public int Revived;
            public bool TryCaptureRescue(out PlayerInteractionSnapshot snapshot)
            { snapshot = new PlayerInteractionSnapshot(new BattlefieldPoint(X, 0), Alive, Interact); return Available; }
            public bool TryRevive(double ratio) { if (Alive) return false; Alive = true; Ratio = ratio; Revived++; return true; }
        }
        private static MatchRecovery Create(MissionRecoveryLedger ledger, Clock clock, params PlayerId[] roster)
            => new(ledger, clock, () => true, roster, new MissionRecoverySettings());

        [Test]
        public void LateHeldPacketAndReplacedTargetCannotResumePreviousHold()
        {
            var clock = new Clock();
            using var recovery = Create(new MissionRecoveryLedger(), clock, A, B);
            var down = new Actor { Alive = false };
            recovery.Register(A, down);
            recovery.Register(B, new Actor());
            Assert.That(recovery.SetRescueHeld(B, A, true), Is.True);
            clock.Now = 4;
            // 같은 프레임에서 입력이 Pump보다 먼저 처리되어도 유실된 4초를 누적하지 않는다.
            recovery.SetRescueHeld(B, A, true);
            recovery.Pump();
            Assert.That(down.Revived, Is.Zero);
            clock.Now += .2;
            Assert.That(recovery.HoldProgress(B), Is.GreaterThan(0));
            recovery.Unregister(A);
            recovery.Register(A, new Actor { Alive = false });
            Assert.That(recovery.HoldProgress(B), Is.Zero);
        }

        [Test]
        public void ContinuousValidHoldRevivesOnceAtThirtyPercentWithoutRefundingTeamTime()
        {
            var ledger = new MissionRecoveryLedger(); var clock = new Clock(); var living = new Actor(); var down = new Actor { Alive = false };
            using var recovery = Create(ledger, clock, A, B); recovery.Register(A, living); recovery.Register(B, down);
            Assert.That(recovery.CanCaptureWorld, Is.False);
            recovery.SetRescueHeld(A, B, true); recovery.Pump();
            for (int i = 1; i <= 30; i++)
            { clock.Now = i / 10d; recovery.SetRescueHeld(A, B, true); recovery.Pump(); }
            Assert.That(down.Revived, Is.EqualTo(1)); Assert.That(down.Ratio, Is.EqualTo(.3));
            Assert.That(down.Recoveries, Is.Zero);
            Assert.That(recovery.CanCaptureWorld, Is.True);
            Assert.That(ledger.RescueSeconds, Is.EqualTo(57).Within(.00001));
            clock.Now = 10; recovery.Pump(); Assert.That(down.Revived, Is.EqualTo(1));
            Assert.That(ledger.RescueSeconds, Is.EqualTo(57).Within(.00001));
        }

        [TestCase("release")]
        [TestCase("distance")]
        [TestCase("expired")]
        public void InvalidatedHoldDoesNotFinishAnOldChannel(string cause)
        {
            var ledger = new MissionRecoveryLedger(); var clock = new Clock(); var living = new Actor(); var down = new Actor { Alive = false };
            using var recovery = Create(ledger, clock, A, B); recovery.Register(A, living); recovery.Register(B, down);
            recovery.SetRescueHeld(A, B, true); recovery.Pump();
            clock.Now = 2.9;
            if (cause == "release") recovery.SetRescueHeld(A, B, false);
            else if (cause == "distance") living.X = 20;
            recovery.Pump();
            living.X = 0; clock.Now = 3.1; recovery.Pump();
            Assert.That(down.Revived, Is.Zero); Assert.That(recovery.HoldProgress(A), Is.Zero);
        }

        [Test]
        public void TwoDownPlayersSpendOneSharedSecondPerGameSecond()
        {
            var ledger = new MissionRecoveryLedger(); var clock = new Clock();
            using var recovery = Create(ledger, clock, A, B, C);
            recovery.Register(A, new Actor()); recovery.Register(B, new Actor { Alive = false }); recovery.Register(C, new Actor { Alive = false });
            recovery.Pump(); clock.Now = 10; recovery.Pump();
            Assert.That(ledger.RescueSeconds, Is.EqualTo(50));
        }

        [Test]
        public void AllDownEmitsOneFailureAndTechnicalRetriesCannotSpendAnotherUse()
        {
            var ledger = new MissionRecoveryLedger(); var clock = new Clock(); var down = new Actor { Alive = false };
            using var recovery = Create(ledger, clock, A); recovery.Register(A, down);
            int failures = 0; Guid pending = Guid.Empty;
            recovery.Failure += (id, allowed, reason) => { failures++; pending = id; Assert.That(allowed, Is.True); };
            recovery.Pump(); clock.Now = 100; recovery.Pump();
            Assert.That(failures, Is.EqualTo(1)); Assert.That(ledger.SafetyUses, Is.Zero);
            Assert.That(recovery.IsAwaitingSafetyChoice, Is.True);
            Assert.That(recovery.RemainingSafetyUses, Is.EqualTo(3));
            Assert.That(ledger.PendingFailure, Is.EqualTo(Guid.Empty));
            Assert.That(recovery.AcceptSafety(), Is.True);
            Assert.That(recovery.IsAwaitingSafetyChoice, Is.False);
            Assert.That(recovery.FailureReason, Is.EqualTo("AllPlayersDown"));
            Assert.That(ledger.TryBeginFailure(pending), Is.True); Assert.That(ledger.SafetyUses, Is.EqualTo(1));
            down.Alive = true; recovery.CompleteRecovery(pending);
            Assert.That(ledger.SafetyUses, Is.EqualTo(1)); Assert.That(ledger.RescueSeconds, Is.EqualTo(60));
        }

        [Test]
        public void FourthFailureEndsTheRunAndOnlyExplicitNewMissionResetsIt()
        {
            var ledger = new MissionRecoveryLedger(); Guid run = ledger.RunId;
            for (int i = 0; i < 3; i++) { var id = Guid.NewGuid(); Assert.That(ledger.TryBeginFailure(id), Is.True); ledger.CompleteRecovery(id); }
            Assert.That(ledger.TryBeginFailure(Guid.NewGuid()), Is.False); Assert.That(ledger.IsEnded, Is.True);
            Assert.That(ledger.SafetyUses, Is.EqualTo(3));
            ledger.BeginNewMission(); Assert.That(ledger.IsEnded, Is.False); Assert.That(ledger.SafetyUses, Is.Zero); Assert.That(ledger.RunId, Is.Not.EqualTo(run));
        }

        [Test]
        public void MissingAuthorityActorCannotBeAssumedDeadOrSpendTheTeamBudget()
        {
            var ledger = new MissionRecoveryLedger(); var clock = new Clock();
            using var recovery = Create(ledger, clock, A, B); recovery.Register(A, new Actor { Alive = false });
            recovery.Pump(); clock.Now = 30; recovery.Pump();
            Assert.That(recovery.IsReady, Is.False); Assert.That(ledger.SafetyUses, Is.Zero); Assert.That(ledger.RescueSeconds, Is.EqualTo(60));
            Assert.That(recovery.CanCaptureWorld, Is.False);
            Assert.Throws<InvalidOperationException>(() => recovery.Register(C, new Actor()));
        }

        [Test]
        public void ExhaustedTeamBudgetRequestsRecoveryAndAClockRewindNeverRefillsIt()
        {
            var ledger = new MissionRecoveryLedger(); var clock = new Clock();
            using var recovery = Create(ledger, clock, A, B); recovery.Register(A, new Actor()); recovery.Register(B, new Actor { Alive = false });
            recovery.Pump(); clock.Now = 40; recovery.Pump(); clock.Now = 10; recovery.Pump();
            Assert.That(ledger.RescueSeconds, Is.EqualTo(20));
            clock.Now = 30; recovery.Pump(); Assert.That(recovery.IsRecoveryPending, Is.True); Assert.That(ledger.SafetyUses, Is.Zero);
            Assert.That(recovery.FailureReason, Is.EqualTo("RescueBudgetExhausted"));
            Assert.That(recovery.AcceptSafety(), Is.True); Assert.That(ledger.SafetyUses, Is.EqualTo(1));
        }

        [Test]
        public void ReplacementSceneAdoptsOnePendingFailureAndRejectsADeadRestoredActor()
        {
            var ledger = new MissionRecoveryLedger(); var failure = Guid.NewGuid();
            ledger.SpendRescueTime(15); ledger.TryBeginFailure(failure);
            var clock = new Clock(); var player = new Actor { Alive = false };
            using var recovery = Create(ledger, clock, A); recovery.Register(A, player);
            recovery.AdoptPendingRecovery(failure);
            Assert.Throws<InvalidOperationException>(() => recovery.CompleteRecovery(failure));
            Assert.That(player.Recoveries, Is.Zero);
            Assert.That(ledger.PendingFailure, Is.EqualTo(failure));
            Assert.That(ledger.SafetyUses, Is.EqualTo(1));
            Assert.That(recovery.AcceptSafety(), Is.True);
            Assert.That(ledger.SafetyUses, Is.EqualTo(1));
            player.Alive = true; recovery.CompleteRecovery(failure);
            Assert.That(player.Recoveries, Is.EqualTo(1));
            Assert.Throws<InvalidOperationException>(() => recovery.CompleteRecovery(failure));
            Assert.That(player.Recoveries, Is.EqualTo(1));
            Assert.That(ledger.RescueSeconds, Is.EqualTo(45));
            Assert.That(ledger.SafetyUses, Is.EqualTo(1));
            Assert.That(ledger.PendingFailure, Is.EqualTo(Guid.Empty));
        }

        [Test]
        public void ThreeExplicitUsesAreAllowedAndFourthFailureOffersNone()
        {
            var ledger = new MissionRecoveryLedger(); var clock = new Clock(); var player = new Actor();
            using var recovery = Create(ledger, clock, A); recovery.Register(A, player);
            int failures = 0; bool allowed = false;
            recovery.Failure += (_, available, _) => { failures++; allowed = available; };
            for (int i = 0; i < 3; i++)
            {
                player.Alive = false; recovery.Pump();
                Assert.That(allowed, Is.True); Assert.That(ledger.SafetyUses, Is.EqualTo(i));
                var id = recovery.FailureId;
                Assert.That(recovery.AcceptSafety(), Is.True); Assert.That(recovery.AcceptSafety(), Is.True);
                Assert.That(ledger.SafetyUses, Is.EqualTo(i + 1));
                player.Alive = true; recovery.CompleteRecovery(id);
            }
            player.Alive = false; recovery.Pump();
            Assert.That(failures, Is.EqualTo(4)); Assert.That(allowed, Is.False);
            Assert.That(recovery.AcceptSafety(), Is.False); Assert.That(ledger.SafetyUses, Is.EqualTo(3));
        }

        [Test]
        public void DisposalDoesNotCaptureAWaitingLedgerAfterFeatureAuthorityClosed()
        {
            var ledger = new MissionRecoveryLedger(); var clock = new Clock();
            var recovery = Create(ledger, clock, A, B);
            recovery.Register(A, new Actor()); recovery.Register(B, new Actor { Alive = false });
            recovery.Pump(); clock.Now = 1; recovery.Pump();
            int captures = 0; ledger.CriticalChanged += () => captures++;
            recovery.Dispose();
            Assert.That(captures, Is.Zero, "Scene/App must Flush before closing authority, not from Dispose callbacks.");
        }
    }
}
