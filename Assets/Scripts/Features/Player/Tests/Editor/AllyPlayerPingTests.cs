#if UNITY_INCLUDE_TESTS
using NUnit.Framework;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEngine;
using Decision = AllyPlayerDecision;
using Progress = AllyPlayerActionIntent.Progress;

public sealed class AllyPlayerPingTests
{
    private GameObject _human;
    private GameObject _enemy;
    private readonly Decision _decision = new(new Decision.Settings(
        20f, 1f, 0f, 4f, 0f, 2f, 1f, .3f, 6f, .5f));

    [SetUp]
    public void SetUp()
    {
        _human = new GameObject("Player");
        _enemy = new GameObject("Enemy");
        _enemy.transform.position = Vector2.right;
    }

    [TearDown]
    public void TearDown()
    {
        Object.DestroyImmediate(_human);
        Object.DestroyImmediate(_enemy);
    }

    private Decision.Result Evaluate(AllyPingHint ping, bool damaged = false, bool canAct = true)
    {
        var observation = new Decision.Observation(Decision.LifeState.Alive, canAct, Vector2.zero, 1f,
            damaged, _human.transform, null, null, ping);
        var enemy = new Decision.Candidate(Decision.State.Combat, _enemy.transform, true, false, canAttackNow: true);
        return _decision.Evaluate(observation, new[] { enemy });
    }

    [TestCase(AllyPingKind.Attack)]
    [TestCase(AllyPingKind.Defend)]
    public void OnlyAttackUsesTheVisibleEnemyWhileMovingToThePoint(AllyPingKind kind)
    {
        var point = new Vector2(12f, 15f);
        var result = Evaluate(new AllyPingHint(1, kind, new BattlefieldPoint(point.x, point.y)));
        Assert.That(result.IsPointMove, Is.True);
        Assert.That(result.IsAttackPing, Is.EqualTo(kind == AllyPingKind.Attack));
        Assert.That(result.Target, Is.EqualTo(kind == AllyPingKind.Attack ? _enemy.transform : null));
        Assert.That(result.Action, Is.EqualTo(kind == AllyPingKind.Attack ? Decision.State.Combat : (Decision.State?)null),
            "공격 핑 이동 중 사격할 대상이 있으면 조준 표시도 같은 전투 상태를 읽어야 합니다.");
        Assert.That(result.ApproachPosition, Is.EqualTo(point));
        Assert.That(result.PingRevision, Is.EqualTo(1));

        var move = new AllyPlayerMoveToTarget(new AllyPlayerNavigation(.18f, 1.2f, .4f, _ => true));
        Assert.That(move.Tick(result, point, point, 6d).Status, Is.EqualTo(Progress.Completed));
        var resumed = Evaluate(default);
        Assert.That(resumed.Action, Is.EqualTo(Decision.State.Combat));
        Assert.That(resumed.Target, Is.EqualTo(_enemy.transform));
    }

    [Test]
    public void AttackSkipsBlockedAndApproachOnlyEnemiesAndKeepsThePointWhenTargetsAreLost()
    {
        var near = new GameObject("Near");
        var far = new GameObject("Far");
        try
        {
            near.transform.position = Vector2.right * 3;
            far.transform.position = Vector2.right * 7;
            var ping = new AllyPingHint(12, AllyPingKind.Attack, new BattlefieldPoint(-10, 0));
            var observation = new Decision.Observation(Decision.LifeState.Alive, true, Vector2.zero, 1f,
                false, _human.transform, null, null, ping);
            var candidates = new[]
            {
                new Decision.Candidate(Decision.State.Combat, far.transform, true, false, canAttackNow: true),
                new Decision.Candidate(Decision.State.Combat, _enemy.transform, true, true, canAvoid: true),
                new Decision.Candidate(Decision.State.Combat, near.transform, true, false, canAttackNow: true)
            };
            Assert.That(_decision.Evaluate(observation, candidates).Target, Is.EqualTo(near.transform));
            near.SetActive(false);
            Assert.That(_decision.Evaluate(observation, candidates).Target, Is.EqualTo(far.transform));
            far.SetActive(false);
            var result = _decision.Evaluate(observation, candidates);
            Assert.That(result.Target, Is.Null);
            Assert.That(result.Action, Is.Null);
            Assert.That(result.IsPointMove && result.IsAttackPing, Is.True);
            Assert.That(result.ApproachPosition, Is.EqualTo(new Vector2(-10, 0)));
            Assert.That(result.PingRevision, Is.EqualTo(12));
        }
        finally
        {
            Object.DestroyImmediate(near);
            Object.DestroyImmediate(far);
        }
    }

    [TestCase(AllyPingKind.Attack)]
    [TestCase(AllyPingKind.Defend)]
    [TestCase(AllyPingKind.Retreat)]
    public void SuspensionAndImmediateDangerTakePriorityOverBothMoves(AllyPingKind kind)
    {
        var ping = new AllyPingHint(2, kind, new BattlefieldPoint(1, 1));
        Assert.That(Evaluate(ping, canAct: false).AvailabilityState, Is.EqualTo(Decision.Availability.Suspended));
        var result = Evaluate(ping, damaged: true);
        Assert.That(result.Action, Is.EqualTo(Decision.State.Combat));
        Assert.That(result.IsAttackPing, Is.EqualTo(kind == AllyPingKind.Attack));
        Assert.That(result.PingRevision, Is.Zero);
    }

    [Test]
    public void AttackDoesNotDivertToAnAvoidOnlyOrUnloadedEnemyAfterDamage()
    {
        var ping = new AllyPingHint(7, AllyPingKind.Attack, new BattlefieldPoint(15, 0));
        var observation = new Decision.Observation(Decision.LifeState.Alive, true, Vector2.zero, 1f,
            true, _human.transform, null, null, ping);
        var candidate = new Decision.Candidate(Decision.State.Combat, _enemy.transform, true, false,
            canAttackNow: false, canAvoid: true);
        var result = _decision.Evaluate(observation, new[] { candidate });
        Assert.That(result.IsAtRisk, Is.True);
        Assert.That(result.IsPointMove && result.IsAttackPing, Is.True);
        Assert.That(result.Target, Is.Null);
        Assert.That(result.PingRevision, Is.EqualTo(7));
    }

    [Test]
    public void RetreatEndsAtTheHumanWhileOrdinaryFollowKeepsRunning()
    {
        var follow = new AllyPlayerFollow(new AllyPlayerNavigation(.18f, 1.2f, .4f, _ => true));
        var retreat = Evaluate(new AllyPingHint(3, AllyPingKind.Retreat, new BattlefieldPoint(15, 20)));
        Assert.That(retreat.Action, Is.EqualTo(Decision.State.Follow));
        Assert.That(retreat.Target, Is.EqualTo(_human.transform));
        Assert.That(follow.Tick(retreat, Vector2.right, Vector2.right, 1d).Status, Is.EqualTo(Progress.Completed));

        var ordinary = new Decision.Result(Decision.Availability.Normal, Decision.State.Follow, _human.transform, 0f, false);
        Assert.That(follow.Tick(ordinary, Vector2.right, Vector2.right, 2d).Status, Is.EqualTo(Progress.Running));
        _human.SetActive(false);
        Assert.That(follow.Tick(retreat, Vector2.zero, Vector2.zero, 3d).Status, Is.EqualTo(Progress.Failed));
        Assert.That(Evaluate(new AllyPingHint(4, AllyPingKind.Retreat, default)).Action, Is.EqualTo(Decision.State.Combat));
    }
}
#endif
