using System;
using Unity.Behavior;
using Unity.Properties;
using BehaviorAction = Unity.Behavior.Action;

/// <summary>그래프가 선택한 행동을 해당 아군의 기존 코드에 전달합니다.</summary>
[Serializable]
public abstract class AllyPlayerBehaviorAction : BehaviorAction
{
    private AllyPlayerBrain _brain;

    protected override void OnSetup() => _brain = GameObject.GetComponent<AllyPlayerBrain>();

    protected override Status OnStart() =>
        _brain != null && _brain.isActiveAndEnabled && TryPerform(_brain) ? Status.Success : Status.Failure;

    protected abstract bool TryPerform(AllyPlayerBrain brain);
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "판단 준비", description: "조작과 필드 시간을 확인하고 필요한 감지 정보를 갱신합니다.",
    category: "Ally Player", id: "58dfe33bd6fe4adfb8075753379f0e5a")]
public partial class PrepareAllyDecisionAction : AllyPlayerBehaviorAction
{
    protected override bool TryPerform(AllyPlayerBrain brain) => brain.TryBeginDecision();
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "후퇴", description: "체력이 낮으면 시작 지점으로 물러납니다.",
    category: "Ally Player", id: "4a3838d04e6249258cb8dde9c9690492")]
public partial class RetreatAllyAction : AllyPlayerBehaviorAction
{
    protected override bool TryPerform(AllyPlayerBrain brain) => brain.TryRetreat();
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "반격", description: "자신에게 최근 피해를 준 적과 교전합니다.",
    category: "Ally Player", id: "d3b8369d39924f1a8faa853b90119879")]
public partial class RetaliateAllyAction : AllyPlayerBehaviorAction
{
    protected override bool TryPerform(AllyPlayerBrain brain) => brain.TryRetaliate();
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "사거리 안 교전", description: "사거리 안에서 제어장치에 가장 가까운 교전 가능한 적을 겨냥합니다.",
    category: "Ally Player", id: "a7a2210954304c0d9f8cc820990352b3")]
public partial class EngageNearbyEnemyAllyAction : AllyPlayerBehaviorAction
{
    protected override bool TryPerform(AllyPlayerBrain brain) => brain.TryEngageEnemy(withinFireRange: true);
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "포탑 수리", description: "손상되거나 파괴된 포탑을 스패너로 수리하고 복구합니다.",
    category: "Ally Player", id: "c01647dfd3de4782a662b3941a6b6e3a")]
public partial class RepairTurretAllyAction : AllyPlayerBehaviorAction
{
    protected override bool TryPerform(AllyPlayerBrain brain) => brain.TryRepairTurret();
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "먼 적 추격", description: "사거리 밖에서 제어장치에 가장 가까운 접근 가능한 적을 추격합니다.",
    category: "Ally Player", id: "36f405b038c74c1f967c93207e0d9db9")]
public partial class PursueDistantEnemyAllyAction : AllyPlayerBehaviorAction
{
    protected override bool TryPerform(AllyPlayerBrain brain) => brain.TryEngageEnemy(withinFireRange: false);
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "순찰과 경계", description: "기존 점유 구역과 다음 확보 구역에서 목적지를 고르고, 도달할 순찰점이 없으면 경계합니다.",
    category: "Ally Player", id: "81d6d2d533934ff9b8f79d79c973638d")]
public partial class PatrolAllyAction : AllyPlayerBehaviorAction
{
    protected override bool TryPerform(AllyPlayerBrain brain) => brain.PatrolOrGuard();
}
