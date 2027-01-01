// EditMode에서 임시 분대와 타깃을 구성해 거리 감지, 목표 전환과 공격 인원 반환을 검증합니다.
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using UnityEngine;

/// <summary>
/// 분대의 타깃 유지·무효화 후 재검색과 타깃 규칙을 검사합니다.
/// </summary>
public sealed class EnemyAutoRetargetTests
{
    private readonly List<GameObject> _objects = new();
    private readonly List<(TargetableComponent Target, int Count)> _occupiedTargets = new();
    private Vector3 _origin;

    /// <summary>현재 씬의 타깃과 테스트 후보를 분리하고 임시 생성 위치를 준비한다.</summary>
    [SetUp]
    public void SetUp()
    {
        float maxX = 0f;
        foreach (TargetableComponent target in Object.FindObjectsByType<TargetableComponent>(FindObjectsSortMode.None))
        {
            maxX = Mathf.Max(maxX, target.transform.position.x);

            // 열려 있는 씬의 타깃이 테스트 검색 후보에 섞이지 않게 남은 인원만 채운다.
            int remaining = target.MaxAttackers - target.AssignedAttackerCount;
            if (remaining > 0 && target.TryAssignAttackers(remaining))
                _occupiedTargets.Add((target, remaining));
        }

        _origin = new Vector3(maxX + 1000f, 0f, 0f);
    }

    /// <summary>분대 배정과 임시 오브젝트를 정리하고 기존 타깃의 인원을 되돌린다.</summary>
    [TearDown]
    public void TearDown()
    {
        // 타깃을 파괴하기 전에 테스트 분대의 구독과 배정을 먼저 정리한다.
        foreach (GameObject created in _objects)
        {
            if (created != null && created.TryGetComponent(out EnemyAutoRetargetTestController controller))
                controller.LeaveSquad();
        }

        for (int i = _objects.Count - 1; i >= 0; i--)
        {
            // EditMode에서는 파괴 전에 등록한 플레이어를 명시적으로 해제합니다.
            if (_objects[i] != null && _objects[i].TryGetComponent(out TargetableComponent target) &&
                target.TargetType == TargetType.Player && target.enabled)
                DisableTarget(target);

            if (_objects[i] != null)
                Object.DestroyImmediate(_objects[i]);
        }
        _objects.Clear();

        foreach (var occupied in _occupiedTargets)
            if (occupied.Target != null)
                occupied.Target.UnassignAttackers(occupied.Count);
        _occupiedTargets.Clear();
    }

    /// <summary>대표가 멀어도 분대원의 원에 발만 닿으면 목표를 공유하고 두 배 범위를 벗어나면 해제합니다.</summary>
    [Test]
    public void PlayerDetection_FollowerAtBodyEdgeTransfersSquadAndRetainsDoubleRadius()
    {
        var turret = CreateTarget("Turret", 2f);
        var leader = CreateSensingEnemy();
        leader.transform.position = _origin + Vector3.left * 20f;
        var follower = CreateSensingEnemy();
        var squad = new EnemySquad(EnemySquadMode.Shared, EnemyTargetRule.PlayerOrTurret, turret.transform);
        leader.JoinSquad(squad);
        follower.JoinSquad(squad);

        // 월드 중심은 +1, 반경은 4입니다. 폭 1인 발의 왼쪽 끝만 감지 원의 +5 경계에 닿습니다.
        var player = CreatePlayer(5.5f);
        Physics2D.SyncTransforms();
        follower.RefreshTarget();
        Assert.That(leader.AssignedTarget, Is.SameAs(turret.transform));
        leader.RefreshTarget();
        Assert.That(leader.AssignedTarget, Is.SameAs(player.transform));
        Assert.That(follower.AssignedTarget, Is.SameAs(player.transform));
        Assert.That(player.AssignedAttackerCount, Is.EqualTo(2));
        Assert.That(turret.AssignedAttackerCount, Is.Zero);

        player.transform.position = _origin + Vector3.right * 9f;
        leader.RefreshTarget();
        Assert.That(leader.AssignedTarget, Is.SameAs(player.transform));
        player.transform.position += Vector3.right * 0.1f;
        typeof(EnemySquad).GetField("_nextAggroCheckTime", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(squad, 0d);
        leader.RefreshTarget();
        Assert.That(leader.AssignedTarget, Is.SameAs(turret.transform));
        Assert.That(player.AssignedAttackerCount, Is.Zero);
    }

    /// <summary>은신 탐지 영역이나 비활성 몸체는 제외하며 포화 후보 다음의 유효한 플레이어를 찾습니다.</summary>
    [Test]
    public void PlayerDetection_IgnoresTriggersDisabledBodiesAndFullPlayers()
    {
        var member = CreateSensingEnemy();
        member.JoinSquad(new EnemySquad());
        var distant = CreatePlayer(5.6f);
        var trigger = distant.gameObject.AddComponent<CircleCollider2D>();
        trigger.isTrigger = true;
        trigger.radius = 10f;
        DisableTarget(distant);
        EnablePlayer(distant);
        CreatePlayer(1f).GetComponent<BoxCollider2D>().enabled = false;
        var full = CreatePlayer(2f);
        Assert.That(full.TryAssignAttackers(10), Is.True);
        var available = CreatePlayer(3f);
        Physics2D.SyncTransforms();

        member.RefreshTarget();
        Assert.That(member.AssignedTarget, Is.SameAs(available.transform));
        Assert.That(full.AssignedAttackerCount, Is.EqualTo(10));
    }

    /// <summary>위치가 같아도 행동 권한이 없거나 시설 전용인 분대는 플레이어로 전환하지 않습니다.</summary>
    [TestCase(EnemyTargetRule.TurretOnly, true)]
    [TestCase(EnemyTargetRule.PlayerOrTurret, false)]
    public void PlayerDetection_RespectsAuthorityAndRule(EnemyTargetRule rule, bool runOffline)
    {
        var turret = CreateTarget("Turret", 2f);
        var member = CreateSensingEnemy(runOffline);
        member.JoinSquad(new EnemySquad(EnemySquadMode.Shared, rule, turret.transform));
        CreatePlayer(1f);
        Physics2D.SyncTransforms();

        member.RefreshTarget();
        Assert.That(member.AssignedTarget, Is.SameAs(turret.transform));
    }

    /// <summary>실제 감지용 컴포넌트를 초기화하고 물리 접촉용 원이 꺼지는지 검사합니다.</summary>
    private EnemyAutoRetargetTestController CreateSensingEnemy(bool runOffline = true)
    {
        var member = CreateEnemy();
        var network = member.gameObject.AddComponent<EnemyNetworkController>();
        typeof(EnemyNetworkController).GetField("runOffline", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(network, runOffline);
        var child = Create("EnemySensor");
        child.layer = LayerMask.NameToLayer("EnemySensor");
        child.transform.SetParent(member.transform, true);
        child.transform.localScale = new Vector3(2f, 1f, 1f);
        var circle = child.AddComponent<CircleCollider2D>();
        circle.offset = Vector2.right * 0.5f;
        circle.radius = 2f;
        var sensor = child.AddComponent<EnemyPlayerSensor>();
        circle.enabled = true;
        typeof(EnemyPlayerSensor).GetMethod("Awake", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(sensor, null);
        Assert.That(circle.enabled, Is.False);
        member.InitializeReferences();
        return member;
    }

    /// <summary>발의 중심이 원점에서 지정한 월드 거리만큼 떨어진 플레이어를 등록합니다.</summary>
    private TargetableComponent CreatePlayer(float distance)
    {
        var player = CreateTarget("Player", distance);
        player.gameObject.layer = LayerMask.NameToLayer("PlayerFeetBox");
        player.SetTargetType(TargetType.Player);
        EnablePlayer(player);
        return player;
    }

    /// <summary>EditMode에서 플레이어 감지 후보 등록을 위해 활성화 콜백을 재현합니다.</summary>
    private static void EnablePlayer(TargetableComponent player)
    {
        player.enabled = true;
        typeof(TargetableComponent).GetMethod("OnEnable", BindingFlags.Instance | BindingFlags.NonPublic)
            .Invoke(player, null);
    }

    /// <summary>분대 미등록 몬스터는 외부에서 지정한 목표를 임의로 재검색하지 않는다.</summary>
    [Test]
    public void UnboundController_DoesNotOverrideExternallyAssignedTarget()
    {
        var controller = CreateEnemy();
        TargetableComponent target = CreateTarget("Assigned", 1f);
        controller.AssignTarget(target.transform);
        target.SetHealth(0, 100);

        controller.RefreshTarget();

        Assert.That(controller.AssignedTarget, Is.EqualTo(target.transform));
        Assert.That(controller.TargetChanges, Is.EqualTo(1));
    }

    /// <summary>타깃 불가 이벤트에서 전체 구성원의 목표와 배정 인원이 함께 전환된다.</summary>
    [Test]
    public void SharedSquad_TargetabilityLossImmediatelyReassignsAllMembers()
    {
        TargetableComponent first = CreateTarget("First", 4f);
        TargetableComponent second = CreateTarget("Second", 1f);
        TargetableComponent third = CreateTarget("Third", 2f);
        var leader = CreateEnemy();
        var follower = CreateEnemy();
        var squad = new EnemySquad(EnemySquadMode.Shared, EnemyTargetRule.PlayerOrTurret, first.transform);
        Assert.That(leader.JoinSquad(squad), Is.True);
        Assert.That(follower.JoinSquad(squad), Is.True);
        Assert.That(first.AssignedAttackerCount, Is.EqualTo(2));

        leader.RefreshTarget();
        Assert.That(leader.AssignedTarget, Is.EqualTo(first.transform));
        Assert.That(leader.TargetChanges, Is.EqualTo(1));

        first.SetHealth(0, 100);
        Assert.That(first.AssignedAttackerCount, Is.Zero);
        Assert.That(second.AssignedAttackerCount, Is.EqualTo(2));
        Assert.That(leader.AssignedTarget, Is.EqualTo(second.transform), "타깃 불가 이벤트에서 즉시 재검색한다.");
        Assert.That(follower.AssignedTarget, Is.EqualTo(second.transform));

        int targetChanges = leader.TargetChanges;
        follower.RefreshTarget();
        leader.RefreshTarget();
        Assert.That(leader.TargetChanges, Is.EqualTo(targetChanges), "타깃이 있으면 반복 갱신으로 재배정하지 않는다.");

        DisableTarget(second);
        Assert.That(leader.AssignedTarget, Is.SameAs(third.transform));
        Assert.That(follower.AssignedTarget, Is.SameAs(third.transform));
        Object.DestroyImmediate(second.gameObject);
        Assert.That(third.AssignedAttackerCount, Is.EqualTo(2));

        leader.LeaveSquad();
        Assert.That(third.AssignedAttackerCount, Is.EqualTo(1));
        TargetableComponent fourth = CreateTarget("Fourth", 3f);
        third.SetHealth(0, 100);
        Assert.That(follower.AssignedTarget, Is.EqualTo(fourth.transform), "구성원 제거 후에도 남은 분대에 이벤트를 전달한다.");
        Assert.That(third.AssignedAttackerCount, Is.Zero);
        Assert.That(fourth.AssignedAttackerCount, Is.EqualTo(1));

        follower.LeaveSquad();
        Assert.That(squad.IsEmpty, Is.True);
        Assert.That(fourth.AssignedAttackerCount, Is.Zero);
    }

    /// <summary>플레이어가 포화 상태면 터렛을 유지하고 여유가 생기면 분대 전체를 전환한다.</summary>
    [Test]
    public void PlayerPriority_WhenFullKeepsTurretAndTransfersOnlyWhenWholeSquadFits()
    {
        TargetableComponent turret = CreateTarget("CurrentTurret", 1f);
        TargetableComponent player = CreateTarget("DetectedPlayer", 2f);
        player.SetTargetType(TargetType.Player);
        Assert.That(player.TryAssignAttackers(9), Is.True);

        var leader = CreateEnemy();
        var follower = CreateEnemy();
        var squad = new EnemySquad(EnemySquadMode.Shared,
            EnemyTargetRule.PlayerOrTurret, turret.transform);
        Assert.That(leader.JoinSquad(squad), Is.True);
        Assert.That(follower.JoinSquad(squad), Is.True);

        Assert.That(squad.TryPrioritizePlayer(leader, player), Is.False);
        Assert.That(leader.AssignedTarget, Is.EqualTo(turret.transform));
        Assert.That(follower.AssignedTarget, Is.EqualTo(turret.transform));
        Assert.That(turret.AssignedAttackerCount, Is.EqualTo(2));
        Assert.That(player.AssignedAttackerCount, Is.EqualTo(9));

        player.UnassignAttackers(1);
        Assert.That(squad.TryPrioritizePlayer(leader, player), Is.True);
        Assert.That(turret.AssignedAttackerCount, Is.Zero);
        Assert.That(player.AssignedAttackerCount, Is.EqualTo(10));
        Assert.That(leader.AssignedTarget, Is.EqualTo(player.transform));
        Assert.That(follower.AssignedTarget, Is.EqualTo(player.transform));

        Assert.That(squad.TryPrioritizePlayer(follower, player), Is.False);
        Assert.That(player.AssignedAttackerCount, Is.EqualTo(10));
        leader.LeaveSquad();
        leader.LeaveSquad();
        Assert.That(player.AssignedAttackerCount, Is.EqualTo(9));
        follower.LeaveSquad();
        Assert.That(player.AssignedAttackerCount, Is.EqualTo(8));
    }

    /// <summary>합류 인원을 수용하지 못하면 이전 배정을 정확히 반환하고 공동 목표를 다시 찾는다.</summary>
    [Test]
    public void NewMember_WhenTargetCannotFit_ClearsPreviousAssignmentsBeforeJoining()
    {
        TargetableComponent fullTarget = CreateTarget("FullTarget", 1f);
        TargetableComponent replacement = CreateTarget("Replacement", 2f);
        Assert.That(fullTarget.TryAssignAttackers(9), Is.True);

        var leader = CreateEnemy();
        var follower = CreateEnemy();
        var squad = new EnemySquad(EnemySquadMode.Shared,
            EnemyTargetRule.PlayerOrTurret, fullTarget.transform);
        Assert.That(leader.JoinSquad(squad), Is.True);
        Assert.That(fullTarget.AssignedAttackerCount, Is.EqualTo(10));

        Assert.That(follower.JoinSquad(squad), Is.True);
        Assert.That(fullTarget.AssignedAttackerCount, Is.EqualTo(9));
        Assert.That(leader.AssignedTarget, Is.Null);
        Assert.That(follower.AssignedTarget, Is.Null);

        Assert.That(squad.SetTarget(), Is.True);
        Assert.That(leader.AssignedTarget, Is.EqualTo(replacement.transform));
        Assert.That(follower.AssignedTarget, Is.EqualTo(replacement.transform));
        Assert.That(replacement.AssignedAttackerCount, Is.EqualTo(2));

        leader.LeaveSquad();
        follower.LeaveSquad();
        Assert.That(replacement.AssignedAttackerCount, Is.Zero);
        Assert.That(fullTarget.AssignedAttackerCount, Is.EqualTo(9));
    }

    /// <summary>집계 제외 구성원은 포화 타깃에 합류하거나 제거되어도 기존 인원을 바꾸지 않는다.</summary>
    [Test]
    public void ExcludedMembers_JoinFullTargetWithoutChangingItsAssignments()
    {
        TargetableComponent target = CreateTarget("FullTarget", 1f);
        Assert.That(target.TryAssignAttackers(10), Is.True);
        var first = CreateEnemy();
        var second = CreateEnemy();
        var squad = new EnemySquad(EnemySquadMode.Shared,
            EnemyTargetRule.PlayerOrTurret, target.transform);

        Assert.That(first.JoinSquad(squad, false), Is.True);
        Assert.That(second.JoinSquad(squad, false), Is.True);
        Assert.That(first.AssignedTarget, Is.SameAs(target.transform));
        Assert.That(second.AssignedTarget, Is.SameAs(target.transform));
        Assert.That(target.AssignedAttackerCount, Is.EqualTo(10));

        first.LeaveSquad();
        second.LeaveSquad();
        Assert.That(target.AssignedAttackerCount, Is.EqualTo(10));
    }

    /// <summary>혼합 분대는 집계 대상만 배정하고 제외 구성원에게도 같은 목표를 전달한다.</summary>
    [Test]
    public void MixedSquad_TransfersOnlyIncludedMembersAndSharesTargetWithExcludedMembers()
    {
        TargetableComponent turret = CreateTarget("Turret", 1f);
        TargetableComponent player = CreateTarget("Player", 2f);
        player.SetTargetType(TargetType.Player);
        Assert.That(player.TryAssignAttackers(8), Is.True);
        var first = CreateEnemy();
        var excluded = CreateEnemy();
        var second = CreateEnemy();
        var squad = new EnemySquad(EnemySquadMode.Shared,
            EnemyTargetRule.PlayerOrTurret, turret.transform);
        Assert.That(first.JoinSquad(squad), Is.True);
        Assert.That(excluded.JoinSquad(squad, false), Is.True);
        Assert.That(second.JoinSquad(squad), Is.True);
        Assert.That(turret.AssignedAttackerCount, Is.EqualTo(2));

        Assert.That(squad.TryPrioritizePlayer(first, player), Is.True);
        Assert.That(turret.AssignedAttackerCount, Is.Zero);
        Assert.That(player.AssignedAttackerCount, Is.EqualTo(10));
        Assert.That(first.AssignedTarget, Is.SameAs(player.transform));
        Assert.That(excluded.AssignedTarget, Is.SameAs(player.transform));
        Assert.That(second.AssignedTarget, Is.SameAs(player.transform));

        excluded.LeaveSquad();
        Assert.That(player.AssignedAttackerCount, Is.EqualTo(10));
        first.LeaveSquad();
        second.LeaveSquad();
        Assert.That(player.AssignedAttackerCount, Is.EqualTo(8));
    }

    /// <summary>집계 제외 분대도 포화 타깃을 검색하고 목표를 잃으면 다시 선택한다.</summary>
    [Test]
    public void ExcludedSquad_SearchesAndRetargetsWithoutCapacityRestriction()
    {
        TargetableComponent first = CreateTarget("NearestFullTarget", 1f);
        TargetableComponent second = CreateTarget("NextFullTarget", 2f);
        Assert.That(first.TryAssignAttackers(10), Is.True);
        Assert.That(second.TryAssignAttackers(10), Is.True);
        var member = CreateEnemy();
        var squad = new EnemySquad(EnemySquadMode.Shared, EnemyTargetRule.PlayerOrTurret);
        Assert.That(member.JoinSquad(squad, false), Is.True);

        Assert.That(squad.SetTarget(), Is.True);
        Assert.That(member.AssignedTarget, Is.SameAs(first.transform));
        Assert.That(first.AssignedAttackerCount, Is.EqualTo(10));

        first.SetHealth(0, 100);
        Assert.That(member.AssignedTarget, Is.SameAs(second.transform));
        Assert.That(first.AssignedAttackerCount, Is.EqualTo(10));
        Assert.That(second.AssignedAttackerCount, Is.EqualTo(10));
        member.LeaveSquad();
        Assert.That(second.AssignedAttackerCount, Is.EqualTo(10));
    }

    /// <summary>혼합 분대 복원은 집계 대상만 반영하고 같은 목표의 반복 복원은 중복 배정하지 않는다.</summary>
    [Test]
    public void MixedSquad_RestoreUsesOnlyIncludedMembersWithoutDoubleAssignment()
    {
        TargetableComponent current = CreateTarget("Current", 1f);
        TargetableComponent replacement = CreateTarget("Replacement", 2f);
        Assert.That(replacement.TryAssignAttackers(9), Is.True);
        var included = CreateEnemy();
        var excluded = CreateEnemy();
        var squad = new EnemySquad(EnemySquadMode.Shared,
            EnemyTargetRule.PlayerOrTurret, current.transform);
        Assert.That(included.JoinSquad(squad), Is.True);
        Assert.That(excluded.JoinSquad(squad, false), Is.True);

        MethodInfo restore = typeof(EnemySquad).GetMethod(
            "RestoreCheckpointTarget", BindingFlags.Instance | BindingFlags.NonPublic);
        restore.Invoke(squad, new object[] { replacement.transform });
        restore.Invoke(squad, new object[] { replacement.transform });
        Assert.That(current.AssignedAttackerCount, Is.Zero);
        Assert.That(replacement.AssignedAttackerCount, Is.EqualTo(10));
        Assert.That(included.AssignedTarget, Is.SameAs(replacement.transform));
        Assert.That(excluded.AssignedTarget, Is.SameAs(replacement.transform));

        excluded.LeaveSquad();
        included.LeaveSquad();
        Assert.That(replacement.AssignedAttackerCount, Is.EqualTo(9));
    }

    /// <summary>소속 중인 몬스터는 다른 분대로 자동 이동하거나 집계 설정을 바꾸지 않는다.</summary>
    [Test]
    public void RegisteredMember_RejectsAnotherSquadAndKeepsOriginalInclusionSetting()
    {
        TargetableComponent firstTarget = CreateTarget("FirstTarget", 1f);
        TargetableComponent secondTarget = CreateTarget("SecondTarget", 2f);
        var member = CreateEnemy();
        var firstSquad = new EnemySquad(EnemySquadMode.Shared,
            EnemyTargetRule.PlayerOrTurret, firstTarget.transform);
        var secondSquad = new EnemySquad(EnemySquadMode.Shared,
            EnemyTargetRule.PlayerOrTurret, secondTarget.transform);
        Assert.That(member.JoinSquad(firstSquad), Is.True);

        Assert.That(member.JoinSquad(firstSquad, false), Is.True);
        Assert.That(member.JoinSquad(secondSquad, false), Is.False);
        Assert.That(member.IsIncludedInAttackerLimit, Is.True);
        Assert.That(member.AssignedTarget, Is.SameAs(firstTarget.transform));
        Assert.That(firstTarget.AssignedAttackerCount, Is.EqualTo(1));
        Assert.That(secondTarget.AssignedAttackerCount, Is.Zero);

        member.LeaveSquad();
        Assert.That(firstTarget.AssignedAttackerCount, Is.Zero);
    }

    /// <summary>복원 대상이 같으면 배정을 유지하고 새 대상이 포화이면 이전 배정을 해제한다.</summary>
    [Test]
    public void RestoreTarget_DoesNotDoubleAssignAndClearsWhenReplacementIsFull()
    {
        TargetableComponent current = CreateTarget("Current", 1f);
        TargetableComponent fullTarget = CreateTarget("FullReplacement", 2f);
        Assert.That(fullTarget.TryAssignAttackers(10), Is.True);
        var member = CreateEnemy();
        var squad = new EnemySquad(EnemySquadMode.Shared,
            EnemyTargetRule.PlayerOrTurret, current.transform);
        Assert.That(member.JoinSquad(squad), Is.True);

        MethodInfo restore = typeof(EnemySquad).GetMethod(
            "RestoreCheckpointTarget", BindingFlags.Instance | BindingFlags.NonPublic);
        restore.Invoke(squad, new object[] { current.transform });
        Assert.That(current.AssignedAttackerCount, Is.EqualTo(1));

        restore.Invoke(squad, new object[] { fullTarget.transform });
        Assert.That(member.AssignedTarget, Is.Null);
        Assert.That(current.AssignedAttackerCount, Is.Zero);
        Assert.That(fullTarget.AssignedAttackerCount, Is.EqualTo(10));
        member.LeaveSquad();
    }

    /// <summary>후보가 없으면 전체 목적지를 비우고 분대 대표만 공유된 간격으로 재시도한다.</summary>
    [Test]
    public void RetryDelay_IsSharedAndClearsEveryMembersDestination()
    {
        TargetableComponent target = CreateTarget("Invalid", 1f);
        var leader = CreateEnemy();
        var follower = CreateEnemy();
        var squad = new EnemySquad(EnemySquadMode.Shared, EnemyTargetRule.PlayerOrTurret, target.transform);
        leader.JoinSquad(squad);
        follower.JoinSquad(squad);
        DisableTarget(target);
        SetSearchTime(squad, Time.time + 10f);

        leader.RefreshTarget();
        Assert.That(leader.AssignedTarget, Is.Null);
        Assert.That(follower.AssignedTarget, Is.Null);
        Assert.That(follower.GetComponent<EnemyTargeting>().TargetColliders, Is.Null);

        TargetableComponent replacement = CreateTarget("NewCandidate", 2f);
        leader.RefreshTarget();
        follower.RefreshTarget();
        Assert.That(leader.TargetChanges, Is.EqualTo(2));
        Assert.That(follower.TargetChanges, Is.EqualTo(2));

        SetSearchTime(squad, 0f);
        follower.RefreshTarget();
        Assert.That(follower.AssignedTarget, Is.Null);
        leader.RefreshTarget();
        Assert.That(leader.AssignedTarget, Is.EqualTo(replacement.transform));
        Assert.That(follower.AssignedTarget, Is.EqualTo(replacement.transform));
    }

    /// <summary>PlayerOnly 분대는 초기 터렛 목표를 받지 않고 플레이어만 선택한다.</summary>
    [Test]
    public void PlayerOnlySquad_RejectsInheritedTurretAndChoosesPlayer()
    {
        TargetableComponent turret = CreateTarget("Turret", 1f);
        TargetableComponent player = CreateTarget("Player", 2f);
        player.SetTargetType(TargetType.Player);
        var controller = CreateEnemy();
        var squad = new EnemySquad(EnemySquadMode.Shared, EnemyTargetRule.PlayerOnly, turret.transform);
        controller.JoinSquad(squad);

        controller.RefreshTarget();

        Assert.That(controller.AssignedTarget, Is.EqualTo(player.transform));
    }

    /// <summary>대표가 분대를 떠나면 남은 구성원이 갱신을 넘겨받고 배정도 한 번만 반환한다.</summary>
    [Test]
    public void Representative_LeavingTransfersOwnershipAndPreservesAssignments()
    {
        TargetableComponent target = CreateTarget("Assigned", 1f);
        var leader = CreateEnemy();
        var follower = CreateEnemy();
        var squad = new EnemySquad(
            EnemySquadMode.Shared, EnemyTargetRule.PlayerOrTurret, target.transform);
        leader.JoinSquad(squad);
        follower.JoinSquad(squad);

        Assert.That(leader.IsSquadRepresentative, Is.True);
        Assert.That(follower.IsSquadRepresentative, Is.False);

        leader.LeaveSquad();
        leader.LeaveSquad();

        Assert.That(leader.IsSquadRepresentative, Is.False);
        Assert.That(follower.IsSquadRepresentative, Is.True);
        Assert.That(follower.AssignedTarget, Is.SameAs(target.transform));
        Assert.That(target.AssignedAttackerCount, Is.EqualTo(1));

        follower.LeaveSquad();
        Assert.That(follower.IsSquadRepresentative, Is.False);
        Assert.That(target.AssignedAttackerCount, Is.Zero);
    }

    /// <summary>대표 비활성화와 재활성화에도 공유된 재검색 간격과 재시도 동작을 유지한다.</summary>
    [Test]
    public void Representative_DisableAndReenablePreserveSharedRetry()
    {
        var leader = CreateEnemy();
        var follower = CreateEnemy();
        var squad = new EnemySquad();
        leader.JoinSquad(squad);
        follower.JoinSquad(squad);
        SetSearchTime(squad, Time.time + 10f);
        TargetableComponent target = CreateTarget("RetryTarget", 1f);

        SetControllerEnabled(leader, false);
        Assert.That(leader.IsSquadRepresentative, Is.False);
        Assert.That(follower.IsSquadRepresentative, Is.True);

        // 대표 교체가 기존 재검색 대기 시간을 초기화하면 안 된다.
        follower.RefreshTarget();
        Assert.That(follower.AssignedTarget, Is.Null);

        SetControllerEnabled(follower, false);
        Assert.That(follower.IsSquadRepresentative, Is.False);
        SetControllerEnabled(leader, true);
        Assert.That(leader.IsSquadRepresentative, Is.True);
        SetControllerEnabled(follower, true);
        Assert.That(follower.IsSquadRepresentative, Is.False);

        SetSearchTime(squad, 0f);
        follower.RefreshTarget();
        Assert.That(follower.AssignedTarget, Is.Null);
        leader.RefreshTarget();

        Assert.That(leader.AssignedTarget, Is.SameAs(target.transform));
        Assert.That(follower.AssignedTarget, Is.SameAs(target.transform));
        Assert.That(target.AssignedAttackerCount, Is.EqualTo(2));
    }

    /// <summary>EditMode에서 행동 컴포넌트의 활성화 생명주기도 명시적으로 재현한다.</summary>
    private static void SetControllerEnabled(EnemyController controller, bool enabled)
    {
        controller.enabled = enabled;
        typeof(EnemyController).GetMethod(
            enabled ? "OnEnable" : "OnDisable",
            BindingFlags.Instance | BindingFlags.NonPublic).Invoke(controller, null);
    }

    private EnemyAutoRetargetTestController CreateEnemy()
    {
        GameObject enemy = Create("Enemy");
        enemy.AddComponent<EnemyTargeting>();
        var controller = enemy.AddComponent<EnemyAutoRetargetTestController>();
        controller.InitializeReferences();
        return controller;
    }

    private TargetableComponent CreateTarget(string name, float distance)
    {
        GameObject target = Create(name);
        target.transform.position = _origin + Vector3.right * distance;
        target.AddComponent<BoxCollider2D>();
        var targetable = target.AddComponent<TargetableComponent>();
        // 포화 테스트의 기준을 게임 밸런스 기본값과 분리한다.
        typeof(TargetableComponent).GetField(
            "maxAttackers", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(targetable, 10);
        targetable.SetTargetType(TargetType.Turret);
        targetable.SetHealth(100, 100);
        return targetable;
    }

    private GameObject Create(string name)
    {
        var gameObject = new GameObject(name);
        _objects.Add(gameObject);
        gameObject.transform.position = _origin;
        return gameObject;
    }

    /// <summary>EditMode에서 비활성 상태와 해당 생명주기 콜백을 함께 재현한다.</summary>
    private static void DisableTarget(TargetableComponent target)
    {
        target.enabled = false;

        // EditMode에서는 일반 MonoBehaviour의 비활성화 콜백을 명시적으로 호출한다.
        typeof(TargetableComponent).GetMethod(
            "OnDisable", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(target, null);
    }

    private static void SetSearchTime(EnemySquad squad, float time)
    {
        typeof(EnemySquad).GetField("_nextSearchTime", BindingFlags.Instance | BindingFlags.NonPublic)
            .SetValue(squad, time);
    }
}

/// <summary>실제 이동 대신 분대가 전달한 목표와 변경 횟수를 기록하는 시험용 컨트롤러다.</summary>
public sealed class EnemyAutoRetargetTestController : EnemyController
{
    public Transform AssignedTarget { get; private set; }
    public int TargetChanges { get; private set; }

    public void InitializeReferences() => base.Awake();
    public override void ExecuteBehavior() { }

    protected override void OnTargetChanged(Transform target)
    {
        AssignedTarget = target;
        TargetChanges++;
    }
}
