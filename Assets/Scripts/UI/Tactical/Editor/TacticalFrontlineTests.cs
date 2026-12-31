using System;
using System.Linq;
using NUnit.Framework;
using TeamHJD.Game.Domain;
using UnityEngine;

public sealed class TacticalFrontlineTests
{
    [TestCase(0f)]
    [TestCase(.5f)]
    [TestCase(1f)]
    public void ZoomKeepsTheFrontClosedAndUsesOnlyTheCuComponent(float blend)
    {
        var grid = new BattlefieldGridConfiguration(new BattlefieldPoint(0, 0), 0, 50, 30, 5, 3);
        var definition = new RegionGridDefinition(grid, Enumerable.Repeat(1, 15).ToArray(),
            Enumerable.Repeat(true, 15).ToArray());
        var snapshot = RegionGridSnapshot.FromCapturedCells(new MatchId("front"), Guid.NewGuid(), 1,
            RegionPolicyMode.Static, definition, new[] { 6, 8 }, new[] { 1 });
        var boundary = RegionBoundaryGeometry.Build(snapshot);
        var front = TacticalFrontlineGeometry.Build(snapshot, 6, boundary);
        Assert.That(front.OwnedCells.Count(cell => cell == 6), Is.EqualTo(4));
        Assert.That(front.OwnedCells.Contains(8), Is.False, "단절된 셀의 경계는 기존 직선을 유지합니다.");
        Assert.That(front.Strokes.Count, Is.GreaterThan(4));
        for (int i = 0; i < front.Strokes.Count; i++)
        {
            var next = front.Strokes[(i + 1) % front.Strokes.Count];
            Assert.That(Vector2.Distance(front.Strokes[i].EndAt(blend), next.StartAt(blend)), Is.LessThan(.001f));
        }
    }

    [Test]
    public void ArrowsPointInwardTogetherAndReducedMotionStopsTheirPulse()
    {
        var start = new Vector2(10, 10);
        var end = new Vector2(90, 10);
        var outline = new[] { (start, end) };
        float Reach(float phase, bool reduceMotion)
        {
            var arrows = new TacticalFrontlineGeometry.PressureArrow[3];
            int count = TacticalFrontlineGeometry.PlacePressureArrows(start, end, new Vector2(50, 50),
                new Rect(0, 0, 100, 100), 1, phase, reduceMotion, outline, arrows);
            Assert.That(count, Is.EqualTo(3));
            foreach (var arrow in arrows)
            {
                Assert.That(arrow.Tip.y, Is.GreaterThan(arrow.Tail.y));
                Assert.That(arrow.Tip.y, Is.EqualTo(arrows[0].Tip.y).Within(.001f));
            }
            return arrows[0].Tip.y;
        }
        Assert.That(Reach(.25f, false), Is.GreaterThan(Reach(.75f, false)));
        Assert.That(Reach(.25f, true), Is.EqualTo(Reach(.75f, true)));
    }
}
