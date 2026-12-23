using System;
using NUnit.Framework;
using TeamHJD.Game.FieldTurrets;
using UnityEngine;

public sealed class FieldTurretResearchSessionTests
{
    [Test]
    public void SameEffectKeepsIndependentIdsAndPrerequisitesOnRestore()
    {
        var catalog = FieldTurretResearchCatalog.Default;
        Assert.That(catalog.Find("CU_H2").Effect, Is.EqualTo(catalog.Find("CU_H1").Effect));
        var initial = FieldTurretResearchProgress.Empty;
        Assert.That(initial.GetPurchaseStatus("CU_H2", 7, 100), Is.EqualTo(FieldTurretResearchPurchaseResult.MissingPrerequisite));
        Assert.That(initial.TryPurchase("CU_H1", 7, 100, out var first, out var left),
            Is.EqualTo(FieldTurretResearchPurchaseResult.Purchased));
        Assert.That(first.GetRank("CU_H2"), Is.Zero);
        Assert.That(first.TryPurchase("CU_H2", 7, left, out var second, out var balance),
            Is.EqualTo(FieldTurretResearchPurchaseResult.Purchased));
        var saved = FieldTurretResearchSnapshot.Create(7, balance, second);
        var restored = saved.RestoreProgress();
        Assert.That(restored.GetRank("CU_H1"), Is.EqualTo(1));
        Assert.That(restored.GetRank("CU_H2"), Is.EqualTo(1));
        Assert.That(restored.GetRank("CU_H3"), Is.Zero);
        Assert.That(restored.GetPurchaseStatus("cu_h1", 7, 100), Is.EqualTo(FieldTurretResearchPurchaseResult.UnknownNode));
    }

    private static FieldTurretResearchSnapshot Start() =>
        FieldTurretResearchSnapshot.Create(1, 3, FieldTurretResearchProgress.Empty);

    [Test]
    public void HostPurchaseRequiresShipAndSuccessfulCommit()
    {
        bool host = false, ship = true, accept = false;
        int calls = 0, changes = 0;
        string saved = null;
        FieldTurretResearchSession session = null;
        session = new FieldTurretResearchSession(Start(), () => host, () => ship, snapshot =>
        {
            calls++;
            Assert.That(session.TryPurchase("CAN_R"), Is.False);
            Assert.That(session.TryAdvanceStage(2, 1), Is.False);
            if (!accept) return false;
            saved = JsonUtility.ToJson(snapshot);
            return true;
        });
        session.Changed += () => changes++;
        Assert.That(session.TryPurchase("CAN_R"), Is.False);
        Assert.That(session.TryAdvanceStage(2, 1), Is.False);
        host = true;
        ship = false;
        Assert.That(session.TryPurchase("CAN_R"), Is.False);
        Assert.That(calls, Is.Zero);
        ship = true;
        Assert.That(session.TryPurchase("CAN_R"), Is.False);
        Assert.That(session.Tokens, Is.EqualTo(3));
        Assert.That(session.Progress.GetRank("CAN_R"), Is.Zero);
        Assert.That(changes, Is.Zero);
        accept = true;
        Assert.That(session.TryPurchase("CAN_R"), Is.True);
        Assert.That(session.TryPurchase("CAN_R"), Is.False);
        Assert.That(changes, Is.EqualTo(1));
        Assert.That(calls, Is.EqualTo(2));
        var snapshot = JsonUtility.FromJson<FieldTurretResearchSnapshot>(saved);
        Assert.That(snapshot.tokens, Is.EqualTo(2));
        Assert.That(snapshot.ranks[0].nodeId, Is.EqualTo("CAN_R"));
        Assert.That(snapshot.RestoreProgress().GetRank("CAN_R"), Is.EqualTo(1));
        host = false;
        Assert.That(session.TryPurchase("ALL_H"), Is.False);
        Assert.That(session.Tokens, Is.EqualTo(2));
    }

    [Test]
    public void StageAwardIsAtomicAndOnlyGrantedOnce()
    {
        bool accept = false;
        var session = new FieldTurretResearchSession(Start(), () => true, () => false, _ => accept);
        Assert.That(session.TryAdvanceStage(2, 5), Is.False);
        Assert.That(session.UnlockedStage, Is.EqualTo(1));
        accept = true;
        Assert.That(session.TryAdvanceStage(3, 5), Is.False);
        Assert.That(session.TryAdvanceStage(2, 5), Is.True);
        Assert.That(session.TryAdvanceStage(2, 5), Is.False);
        Assert.That(session.Tokens, Is.EqualTo(8));
    }

    [Test]
    public void RejectsInvalidRanksAndMissingPrerequisites()
    {
        var state = Start();
        var item = new FieldTurretResearchSnapshot.Entry { nodeId = "CAN_R", rank = 1 };
        state.ranks = new[] { item, item };
        Assert.Throws<ArgumentException>(() => state.RestoreProgress());
        item.rank = 2;
        state.ranks = new[] { item };
        Assert.Throws<ArgumentException>(() => state.RestoreProgress());
        state.unlockedStage = 8;
        state.ranks = new[] { new FieldTurretResearchSnapshot.Entry { nodeId = "CU_E1", rank = 1 } };
        Assert.Throws<ArgumentException>(() => state.RestoreProgress());
    }

    [Test]
    public void ShipPanelOpensWithoutFieldOrTestController()
    {
        var obj = new GameObject("Research panel");
        try
        {
            var session = new FieldTurretResearchSession(Start(), () => true, () => true, _ => true);
            var panel = obj.AddComponent<FieldTurretResearchPanel>();
            int closed = 0;
            panel.Closed += () => closed++;
            panel.Open(session);
            Assert.That(panel.IsOpen, Is.True);
            Assert.That(session.TryPurchase("CU_C1"), Is.True);
            panel.Close();
            panel.Close();
            Assert.That(closed, Is.EqualTo(1));
            Assert.That(session.Capture().tokens, Is.EqualTo(1));
        }
        finally { UnityEngine.Object.DestroyImmediate(obj); }
    }
}
