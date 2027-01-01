using System;
using Unity.Behavior;
using Unity.Properties;
using BehaviorAction = Unity.Behavior.Action;

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "판단 정보 갱신",
    description: "Stage에 연결된 Actor를 관측하고 Decision의 행동 가능 판정을 갱신합니다.",
    category: "Ally Player", id: "2a3b5dd0d9f65a459fce7ecb0ab9dbd2")]
public partial class PrepareAllyGraphAction : BehaviorAction
{
    private AllyPlayerActor _actor;

    protected override Status OnStart()
    {
        // 테스트 스포너는 GraphAgent의 초기화 이후에 Actor를 추가합니다.
        if (_actor == null) _actor = GameObject.GetComponent<AllyPlayerActor>();
        if (_actor == null) return Status.Failure;
        _actor.ClearGraphDecision();
        if (_actor.TryObserveAvailability(out var life, out bool canAct))
        {
            _actor.GraphAvailability = AllyPlayerDecision.EvaluateAvailability(life, canAct);
            if (GameObject.GetComponent<BehaviorGraphAgent>().BlackboardReference.SetVariableValue("Availability", _actor.GraphAvailability.Value))
                return Status.Success;
        }
        GameObject.GetComponent<AllyPlayerBrain>().StopStageAction();
        return Status.Failure;
    }
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "행동 불가 판정",
    description: "Suspended, AwaitRescue, Dead에서 성공하고 Normal에서는 실패를 반환합니다.",
    category: "Ally Player", id: "0cfa5d55e6085bd9b12319a345c5ae03")]
public partial class CheckAllyUnavailableAction : BehaviorAction
{
    private AllyPlayerActor _actor;

    protected override Status OnStart()
    {
        if (_actor == null) _actor = GameObject.GetComponent<AllyPlayerActor>();
        var availability = _actor != null ? _actor.GraphAvailability : null;
        return availability.HasValue && availability != AllyPlayerDecision.Availability.Normal
            ? Status.Success : Status.Failure;
    }
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "일반 행동 가능 판정",
    description: "Decision이 Normal을 반환한 경우에만 위험 평가와 행동 후보 비교를 진행합니다.",
    category: "Ally Player", id: "04030201080706050c0b0a09100f0e0d")]
public partial class CheckAllyNormalAction : BehaviorAction
{
    private AllyPlayerActor _actor;

    protected override Status OnStart()
    {
        if (_actor == null) _actor = GameObject.GetComponent<AllyPlayerActor>();
        return _actor != null && _actor.GraphAvailability == AllyPlayerDecision.Availability.Normal
            ? Status.Success : Status.Failure;
    }
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "일반 행동 결정",
    description: "현재 관측과 후보를 Decision에서 한 번 평가하고 선택한 행동과 접근 필요 여부를 전달합니다.",
    category: "Ally Player", id: "cf7459f27aab546b888926a31b27eb44")]
public partial class DecideAllyAction : BehaviorAction
{
    private AllyPlayerActor _actor;

    protected override Status OnStart()
    {
        if (_actor == null) _actor = GameObject.GetComponent<AllyPlayerActor>();
        if (_actor != null && _actor.Decision != null && _actor.TryObserveAction(out var observation))
        {
            _actor.GraphDecision = _actor.Decision.Evaluate(observation, _actor.ObserveActionCandidates(observation));
            // 좌표만 있는 이동은 Action Switch를 거치지 않고 접근 분기로 전달합니다.
            if (_actor.GraphDecision.IsPointMove) return Status.Success;
            if (_actor.GraphDecision.Action.HasValue &&
                GameObject.GetComponent<BehaviorGraphAgent>().BlackboardReference.SetVariableValue("Action", _actor.GraphDecision.Action.Value))
                return Status.Success;
        }
        GameObject.GetComponent<AllyPlayerBrain>().StopStageAction();
        return Status.Failure;
    }
}

[Serializable]
public abstract class RequestAllyAvailabilityAction : BehaviorAction
{
    protected abstract AllyPlayerDecision.Availability Expected { get; }

    protected override Status OnStart()
    {
        var actor = GameObject.GetComponent<AllyPlayerActor>();
        if (actor == null || actor.GraphAvailability != Expected) return Status.Failure;
        GameObject.GetComponent<AllyPlayerBrain>().StopStageAction();
        return Status.Success;
    }
}

[Serializable]
public abstract class RequestAllyStateAction : BehaviorAction
{
    protected abstract AllyPlayerDecision.State Expected { get; }

    protected override Status OnStart()
    {
        var actor = GameObject.GetComponent<AllyPlayerActor>();
        if (actor == null || actor.GraphAvailability != AllyPlayerDecision.Availability.Normal ||
            actor.GraphDecision.NeedsApproach || actor.GraphDecision.Action != Expected) return Status.Failure;
        return GameObject.GetComponent<AllyPlayerBrain>().RequestStageAction(actor.GraphDecision)
            ? Status.Success : Status.Failure;
    }
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Dead 요청",
    description: "선택된 Dead에서 Brain의 행동과 입력을 중단합니다.",
    category: "Ally Player", id: "6ddf2f8f5e9b59fea71b0665d20a47c2")]
public partial class RequestDeadAllyAction : RequestAllyAvailabilityAction
{
    protected override AllyPlayerDecision.Availability Expected => AllyPlayerDecision.Availability.Dead;
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "AwaitRescue 요청",
    description: "선택된 AwaitRescue에서 Brain의 행동과 입력을 중단합니다.",
    category: "Ally Player", id: "e78f3d0a64b45cd08168a3b51a9470bb")]
public partial class RequestAwaitRescueAllyAction : RequestAllyAvailabilityAction
{
    protected override AllyPlayerDecision.Availability Expected => AllyPlayerDecision.Availability.AwaitRescue;
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Suspended 요청",
    description: "선택된 Suspended에서 Brain의 행동과 입력을 중단합니다.",
    category: "Ally Player", id: "8f2283b92c5c57ba8203e2eceeb45d32")]
public partial class RequestSuspendedAllyAction : RequestAllyAvailabilityAction
{
    protected override AllyPlayerDecision.Availability Expected => AllyPlayerDecision.Availability.Suspended;
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Follow 요청",
    description: "선택한 사람과 Follow 상태를 Brain에 전달합니다.",
    category: "Ally Player", id: "31af6f9b9a18542d8be3349f1fd8fc5f")]
public partial class RequestFollowAllyAction : RequestAllyStateAction
{
    protected override AllyPlayerDecision.State Expected => AllyPlayerDecision.State.Follow;
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "목표 접근 필요 판정",
    description: "선택한 행동을 실행하기 전에 목표 접근이 필요한지 확인합니다.",
    category: "Ally Player", id: "58ac30c4d2f041c9af24c31d1ac75901")]
public partial class CheckAllyApproachAction : BehaviorAction
{
    protected override Status OnStart()
    {
        var actor = GameObject.GetComponent<AllyPlayerActor>();
        return actor != null && actor.GraphAvailability == AllyPlayerDecision.Availability.Normal &&
            actor.GraphDecision.NeedsApproach ? Status.Success : Status.Failure;
    }
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "목표 접근 불필요 판정",
    description: "접근 없이 선택한 행동을 실행할 수 있을 때만 Switch를 허용합니다.",
    category: "Ally Player", id: "58ac30c4d2f041c9af24c31d1ac75902")]
public partial class CheckAllyDirectAction : BehaviorAction
{
    protected override Status OnStart()
    {
        var actor = GameObject.GetComponent<AllyPlayerActor>();
        return actor != null && actor.GraphAvailability == AllyPlayerDecision.Availability.Normal &&
            actor.GraphDecision.Action.HasValue && !actor.GraphDecision.NeedsApproach ? Status.Success : Status.Failure;
    }
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "MoveToTarget 요청",
    description: "선택한 행동과 목표 및 접근 위치를 Brain에 전달합니다.",
    category: "Ally Player", id: "6ab603652be65ea98c52013492895d6d")]
public partial class RequestMoveToTargetAllyAction : BehaviorAction
{
    protected override Status OnStart()
    {
        var actor = GameObject.GetComponent<AllyPlayerActor>();
        if (actor == null || actor.GraphAvailability != AllyPlayerDecision.Availability.Normal ||
            !actor.GraphDecision.NeedsApproach) return Status.Failure;
        return GameObject.GetComponent<AllyPlayerBrain>().RequestStageAction(actor.GraphDecision)
            ? Status.Success : Status.Failure;
    }
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Combat 요청",
    description: "선택한 전투 결과를 Brain에 전달하고 교전 실행을 요청합니다.",
    category: "Ally Player", id: "c7feb89af21d5402a0506f26af8e74a9")]
public partial class RequestCombatAllyAction : RequestAllyStateAction
{
    protected override AllyPlayerDecision.State Expected => AllyPlayerDecision.State.Combat;
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Repair 요청",
    description: "선택한 포탑 수리 결과를 Brain에 전달하고 수리 실행을 요청합니다.",
    category: "Ally Player", id: "19767d49c23b52d7b530fb84059fb765")]
public partial class RequestRepairAllyAction : RequestAllyStateAction
{
    protected override AllyPlayerDecision.State Expected => AllyPlayerDecision.State.Repair;
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "Restore 요청",
    description: "선택한 포탑 복구 결과를 Brain에 전달하고 복구 실행을 요청합니다.",
    category: "Ally Player", id: "0d659f68505b53ac93365b659bbd4d7c")]
public partial class RequestRestoreAllyAction : RequestAllyStateAction
{
    protected override AllyPlayerDecision.State Expected => AllyPlayerDecision.State.Restore;
}

[Serializable, GeneratePropertyBag]
[NodeDescription(name: "UseEquippedSkill 요청 (연결 대기)",
    description: "선택한 보유 스킬 결과를 Brain에 전달합니다. 스킬 결정과 실행부의 연결은 대기 중입니다.",
    category: "Ally Player/설계 연결 대기", id: "af43706982f2515aa60934a1660b890e")]
public partial class RequestEquippedSkillAllyAction : RequestAllyStateAction
{
    protected override AllyPlayerDecision.State Expected => AllyPlayerDecision.State.UseEquippedSkill;
}
