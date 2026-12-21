using System;
using NUnit.Framework;
using TeamHJD.Game.FieldTurrets;
using UnityEngine;
using Node = TeamHJD.Game.FieldTurrets.FieldTurretResearchNode;

public sealed class FieldTurretResearchSessionTests
{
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
            Assert.That(session.TryPurchase(Node.CanonDrive), Is.False);
            Assert.That(session.TryAdvanceStage(2, 1), Is.False);
            if (!accept) return false;
            saved = JsonUtility.ToJson(snapshot);
            return true;
        });
        session.Changed += () => changes++;
        Assert.That(session.TryPurchase(Node.CanonDrive), Is.False);
        Assert.That(session.TryAdvanceStage(2, 1), Is.False);
        host = true;
        ship = false;
        Assert.That(session.TryPurchase(Node.CanonDrive), Is.False);
        Assert.That(calls, Is.Zero);
        ship = true;
        Assert.That(session.TryPurchase(Node.CanonDrive), Is.False);
        Assert.That(session.Tokens, Is.EqualTo(3));
        Assert.That(session.Progress.GetRank(Node.CanonDrive), Is.Zero);
        Assert.That(changes, Is.Zero);
        accept = true;
        Assert.That(session.TryPurchase(Node.CanonDrive), Is.True);
        Assert.That(session.TryPurchase(Node.CanonDrive), Is.False);
        Assert.That(changes, Is.EqualTo(1));
        Assert.That(calls, Is.EqualTo(2));
        var snapshot = JsonUtility.FromJson<FieldTurretResearchSnapshot>(saved);
        Assert.That(snapshot.tokens, Is.EqualTo(2));
        Assert.That(snapshot.ranks[0].nodeId, Is.EqualTo("CAN_R"));
        Assert.That(snapshot.RestoreProgress().GetRank(Node.CanonDrive), Is.EqualTo(1));
        host = false;
        Assert.That(session.TryPurchase(Node.CommonFrame), Is.False);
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
            Assert.That(session.TryPurchase(Node.AuxiliaryCapacitor), Is.True);
            panel.Close();
            panel.Close();
            Assert.That(closed, Is.EqualTo(1));
            Assert.That(session.Capture().tokens, Is.EqualTo(1));
        }
        finally { UnityEngine.Object.DestroyImmediate(obj); }
    }
}
