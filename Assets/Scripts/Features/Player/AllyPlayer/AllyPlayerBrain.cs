using TeamHJD.Game.Presentation.Scene;
using Unity.Behavior;
using UnityEngine;

/// <summary>Graph가 선택한 행동을 유지하고 실행부의 의도를 Player 입력으로 전달합니다.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerInputHandler), typeof(BehaviorGraphAgent))]
public sealed class AllyPlayerBrain : MonoBehaviour
{
    [Header("Combat Weapons (Near / Middle / Far)")]
    [SerializeField] private AllyPlayerCombat.WeaponBands _combatWeapons = AllyPlayerCombat.WeaponBands.SpannerCryoDefault;
    [SerializeField, Tooltip("기본총 사격 시 적의 이동 속도와 탄속으로 예상 적중 위치를 조준합니다.")]
    private bool _useDefaultGunLead;

    private AllyPlayerInputController _inputController;

    public AllyPlayerDecision.State? CurrentGoal => StageAction.Action;

    /// <summary>Ally 전용 입력 컨트롤러에 조작권을 연결합니다.</summary>
    private void Awake()
    {
        var input = GetComponent<PlayerInputHandler>();
        _inputController = new AllyPlayerInputController(input);
        input.Possess(_inputController);
    }

    private AllyPlayerActor _stageActor;
    private AllyPlayerFollow _follow;
    private AllyPlayerMoveToTarget _moveToTarget;
    private AllyPlayerMovement _movement;
    private AllyPlayerCombat _combat;
    private AllyPlayerTurretService _turretService;
    private PlayerDirectionalColliders _colliders;
    private Vector2 _lastPingPosition;
    private double _lastPingMotionAt = double.NegativeInfinity;
    internal AllyPlayerDecision.Result StageAction { get; private set; }
    internal AllyPlayerCombat Combat => _combat;
    internal AllyPlayerTurretService TurretService => _turretService;

    private void OnValidate()
    {
        if (_combat != null) _combat.UseDefaultGunLead = _useDefaultGunLead;
    }

    /// <summary>Stage에서 사용할 추종·접근·전투 실행부를 준비합니다.</summary>
    internal void BindStageActions(AllyPlayerActor actor)
    {
        _combat?.Unbind();
        _stageActor = actor;
        _colliders = GetComponent<PlayerDirectionalColliders>();
        var navigation = new AllyPlayerNavigation(gameObject, _colliders);
        _follow = new AllyPlayerFollow(navigation);
        _moveToTarget = new AllyPlayerMoveToTarget(navigation);
        _movement = new AllyPlayerMovement(gameObject, navigation);
        _combat = new AllyPlayerCombat(gameObject, navigation, _inputController.Shots,
            actor.FieldTime, actor.CombatRandom, _combatWeapons)
        {
            UseDefaultGunLead = _useDefaultGunLead
        };
        _turretService = new AllyPlayerTurretService(gameObject, navigation, _combat, actor.FieldTime);
    }

    /// <summary>Stage에서 사용한 Actor와 실행부 참조를 해제합니다.</summary>
    internal void UnbindStageActions()
    {
        _movement?.Release();
        _combat?.Unbind();
        _movement = null;
        _stageActor = null;
        _follow = null;
        _moveToTarget = null;
        _combat = null;
        _turretService = null;
        _colliders = null;
    }

    /// <summary>Graph의 요청을 검증하고 행동, 목표, 접근 여부가 바뀌면 이전 행동을 정리합니다.</summary>
    internal bool RequestStageAction(in AllyPlayerDecision.Result decision)
    {
        if (_stageActor == null || decision.AvailabilityState != AllyPlayerDecision.Availability.Normal ||
            !CanExecuteStageAction(decision))
        {
            if (decision.PingRevision != 0) _stageActor?.FinishPing(decision.PingRevision);
            StopStageAction();
            return false;
        }
        // 이동 사격 중 표적 획득·상실로 Combat 표시가 바뀌어도 같은 핑의 경로와 정체 판정은 유지합니다.
        bool continuingMove = StageAction.IsPointMove && decision.IsPointMove &&
            StageAction.PingRevision == decision.PingRevision;
        if (!continuingMove && (StageAction.Target != decision.Target || StageAction.Action != decision.Action ||
            StageAction.NeedsApproach != decision.NeedsApproach || StageAction.PingRevision != decision.PingRevision ||
            StageAction.IsAttackPing != decision.IsAttackPing))
            StopStageAction();
        StageAction = decision;
        return true;
    }

    /// <summary>현재 실행부를 취소하고 행동 상태와 입력을 초기화합니다.</summary>
    internal void StopStageAction()
    {
        _movement?.Release();
        // 이동이나 합류가 끝나면 도착 위치에서 교전 후보를 새로 확인합니다.
        if (StageAction.NeedsApproach || StageAction.Action == AllyPlayerDecision.State.Follow)
            _combat?.InvalidateCandidates();
        if (StageAction.NeedsApproach) _moveToTarget?.Cancel();
        if (StageAction.IsAttackPing || (!StageAction.NeedsApproach && StageAction.Action == AllyPlayerDecision.State.Combat))
            _combat?.Cancel();
        else if (StageAction.Action == AllyPlayerDecision.State.Follow) _follow?.Cancel();
        if (IsTurretService(StageAction.Action)) _turretService?.InvalidateCandidates();
        _lastPingMotionAt = double.NegativeInfinity;
        StageAction = default;
        ApplyIntent(Vector2.zero, transform.position, false);
    }

    /// <summary>요청된 행동의 실행부와 목표 조건을 확인합니다.</summary>
    private bool CanExecuteStageAction(in AllyPlayerDecision.Result decision)
    {
        if (decision.IsPointMove)
            return _moveToTarget != null && decision.ApproachPosition is Vector2 point && AllyPlayerMath.IsFinite(point);
        if (!decision.Action.HasValue || !IsStageTargetValid(decision.Target)) return false;
        bool turretService = IsTurretService(decision.Action);
        if (turretService && _turretService?.IsTargetValid(decision.Action.Value, decision.Target) != true)
            return false;
        if (decision.NeedsApproach)
            return _moveToTarget != null && decision.Action != AllyPlayerDecision.State.Follow &&
                decision.ApproachPosition.HasValue && AllyPlayerMath.IsFinite(decision.ApproachPosition.Value) &&
                (decision.Action != AllyPlayerDecision.State.Combat || _combat?.IsTargetValid(decision.Target) == true);
        if (decision.Action == AllyPlayerDecision.State.Combat)
            return _combat?.IsTargetValid(decision.Target) == true;
        if (turretService) return true;
        return _follow != null && decision.Action == AllyPlayerDecision.State.Follow &&
            decision.Target == _stageActor.FollowTarget;
    }

    /// <summary>목표가 활성 상태이며 Ally와 같은 씬에 있는지 확인합니다.</summary>
    private bool IsStageTargetValid(Transform target) =>
        target != null && target.gameObject.activeInHierarchy && target.gameObject.scene == gameObject.scene;

    /// <summary>현재 행동을 검증한 뒤 해당 실행부를 갱신하고 입력을 전달합니다.</summary>
    private void TickStageAction()
    {
        if (_stageActor == null || (!StageAction.Action.HasValue && !StageAction.IsPointMove)) return;
        if (!_stageActor.IsStageGraphActive || !_stageActor.TryObserveAvailability(out var life, out bool canAct) ||
            life != AllyPlayerDecision.LifeState.Alive || !canAct)
        {
            StopStageAction();
            return;
        }
        if (!CanExecuteStageAction(StageAction))
        {
            if (StageAction.PingRevision != 0) _stageActor.FinishPing(StageAction.PingRevision);
            StopStageAction();
            return;
        }

        Vector2 position = transform.position;
        Vector2 feet = _colliders != null ? _colliders.GroundPosition : position;
        double now = FieldSimulationTime.Seconds(this);
        AllyPlayerActionIntent intent;
        if (StageAction.NeedsApproach)
        {
            intent = _moveToTarget.Tick(StageAction, position, feet, now);
            if (intent.Status == AllyPlayerActionIntent.Progress.Running && _moveToTarget.CurrentWaypoint is Vector2 waypoint)
                _movement.SteerTowards(waypoint);
            else
                _movement.Release();
            // 경로와 종료 여부는 이동이 소유합니다. 사격할 수 없는 프레임에도 이동을 계속합니다.
            if (StageAction.IsAttackPing && intent.Status == AllyPlayerActionIntent.Progress.Running)
            {
                var attack = _combat.Tick(StageAction, position, feet, now);
                intent = new AllyPlayerActionIntent(intent.Status, aimPoint: attack.HasAimTarget ? attack.AimPoint : null,
                    weapon: attack.Weapon, attack: attack.Attack, reload: attack.Reload);
            }
            else
                intent = new AllyPlayerActionIntent(intent.Status, aimPoint: intent.HasAimTarget ? intent.AimPoint : null);
        }
        else if (StageAction.Action == AllyPlayerDecision.State.Combat) intent = _combat.Tick(StageAction, position, feet, now);
        else if (IsTurretService(StageAction.Action)) intent = _turretService.Tick(StageAction);
        else intent = _follow.Tick(StageAction, position, feet, now);
        if (StageAction.PingRevision != 0 &&
            (intent.Status != AllyPlayerActionIntent.Progress.Running || IsPingMoveStalled(position, now)))
        {
            _stageActor.FinishPing(StageAction.PingRevision);
            StopStageAction();
            return;
        }
        // 접근점 도착 후에도 Decision이 실제 행동 가능 여부를 다음 회차에 다시 평가합니다.
        _inputController.SetIntent(intent,
            easeMovement: StageAction.Action == AllyPlayerDecision.State.Follow);
    }

    // 경로 계산에 성공해도 실제 발 크기나 충돌 때문에 이동하지 못할 수 있습니다.
    private bool IsPingMoveStalled(Vector2 position, double now)
    {
        if (double.IsNegativeInfinity(_lastPingMotionAt) || (position - _lastPingPosition).sqrMagnitude >= .01f)
        {
            _lastPingPosition = position;
            _lastPingMotionAt = now;
        }
        return now - _lastPingMotionAt >= 2d;
    }

    /// <summary>이동·조준·공격 의도를 Ally 입력 컨트롤러에 전달합니다.</summary>
    internal void ApplyIntent(Vector2 move, Vector2 aim, bool attackHeld)
    {
        _inputController?.SetIntent(move, aim, attackHeld);
    }

    /// <summary>프레임 후반에 현재 Stage 행동을 갱신합니다.</summary>
    private void LateUpdate()
    {
        TickStageAction();
    }

    private void FixedUpdate() => _movement?.FixedTick();

    /// <summary>Brain이 비활성화되면 현재 행동과 입력을 멈춥니다.</summary>
    private void OnDisable()
    {
        StopStageAction();
    }

    private static bool IsTurretService(AllyPlayerDecision.State? action) =>
        action == AllyPlayerDecision.State.Repair || action == AllyPlayerDecision.State.Restore;
}
