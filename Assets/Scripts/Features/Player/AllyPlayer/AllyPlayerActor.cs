using System;
using System.Collections.Generic;
using System.Threading;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Presentation.Scene;
using Unity.Behavior;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>같은 Ally 인스턴스의 우주선 추종과 Stage 매치 연결을 관리합니다.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(AllyPlayerBrain), typeof(PlayerSceneAdapter), typeof(PlayerControlState))]
public sealed class AllyPlayerActor : MonoBehaviour, IMissionCompanion
{
    private static readonly List<AllyPlayerActor> BoundStageCompanions = new();
    private PlayerControlState _hubLeader;
    private IInputBlocker _hubInput;
    private bool _hubFollowing;
    private MatchSession _session;
    private FieldSimulationActor _fieldBinding;
    private IDisposable _randomBinding;
    private IRandomSource _combatRandom;
    private BehaviorGraphAgent _stageGraph;
    private PlayerInfo _health;
    private PlayerControlState _controls;
    private AllyPlayerBrain _brain;
    private AllyPlayerDecision _decision;
    private readonly List<AllyPlayerDecision.Candidate> _actionCandidates = new();
    private PlayerControlState _stagePlayerControls;
    private PlayerInfo _stagePlayerHealth;
    private double _lastDamageAt = double.NegativeInfinity;

    public Transform HubLeader => _hubLeader != null ? _hubLeader.transform : null;
    public bool IsStageBound => _session != null;
    internal static IReadOnlyList<AllyPlayerActor> StageCompanions => BoundStageCompanions;
    internal MatchSession Session => _session;
    internal IMatchTime FieldTime { get; private set; }
    internal IRandomSource CombatRandom => _combatRandom;
    internal GameObject StagePlayer { get; private set; }
    internal PlayerInstallationHealthHud InstallationHealthHud { get; private set; }
    internal AllyPlayerDecision.Availability? GraphAvailability { get; set; }
    internal AllyPlayerDecision Decision => _decision;
    internal AllyPlayerDecision.Result GraphDecision { get; set; }
    internal bool IsStageGraphActive => _stageGraph != null && _stageGraph.isActiveAndEnabled;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    private static void ResetStageCompanions() => BoundStageCompanions.Clear();

    /// <summary>필요한 컴포넌트를 캐싱하고 Graph 자동 실행을 막습니다.</summary>
    private void Awake()
    {
        _health = GetComponent<PlayerInfo>();
        _controls = GetComponent<PlayerControlState>();
        _brain = GetComponent<AllyPlayerBrain>();
        InstallationHealthHud = GetComponent<PlayerInstallationHealthHud>();
        GetComponent<BehaviorGraphAgent>().enabled = false;
    }

    internal Transform FollowTarget =>
        StagePlayer != null && StagePlayer.scene == gameObject.scene &&
        StagePlayer.activeInHierarchy && _stagePlayerHealth != null && !_stagePlayerHealth.IsDestroyed &&
        _stagePlayerControls != null && _stagePlayerControls.CanMove ? StagePlayer.transform : null;

    /// <summary>행동 선택에 필요한 Ally와 목표의 현재 상태를 수집합니다.</summary>
    internal bool TryObserveAction(out AllyPlayerDecision.Observation observation)
    {
        observation = default;
        if (GraphAvailability != AllyPlayerDecision.Availability.Normal ||
            !TryObserveAvailability(out var life, out bool canAct)) return false;

        observation = new AllyPlayerDecision.Observation(life, canAct, transform.position,
            Mathf.Clamp01((float)_health.CurrentHealth / Mathf.Max(1, _health.MaxHealth)),
            _fieldBinding.Seconds - _lastDamageAt <= 2d, FollowTarget,
            _brain.StageAction.Action, _brain.StageAction.Target);
        return true;
    }

    /// <summary>이번 판단에서 사용할 Graph 결과를 초기화합니다.</summary>
    internal void ClearGraphDecision()
    {
        GraphAvailability = null;
        GraphDecision = default;
    }

    /// <summary>전투와 터렛 수리·복구 후보를 같은 판단 목록으로 수집합니다.</summary>
    internal IReadOnlyList<AllyPlayerDecision.Candidate> ObserveActionCandidates(in AllyPlayerDecision.Observation observation)
    {
        double now = _fieldBinding.Seconds;
        _actionCandidates.Clear();
        _actionCandidates.AddRange(_brain.Combat.ObserveCandidates(now, _decision.IsAtRisk(observation)));
        _brain.TurretService.ObserveCandidates(_actionCandidates, _brain.StageAction, now);
        return _actionCandidates;
    }

    /// <summary>실제 피해를 받은 시각을 필드 시계 기준으로 기록합니다.</summary>
    private void OnDamaged(int damage) => _lastDamageAt = _fieldBinding.Seconds;

    /// <summary>생존 상태와 매치·입력·필드 시계 기준의 행동 가능 여부를 확인합니다.</summary>
    internal bool TryObserveAvailability(out AllyPlayerDecision.LifeState life, out bool canAct)
    {
        life = default;
        canAct = false;
        if (!IsStageBound || _fieldBinding == null || _health == null || _controls == null) return false;

        life = _health.IsDestroyed ? AllyPlayerDecision.LifeState.Dead : AllyPlayerDecision.LifeState.Alive;
        canAct = _session.IsGameplayRunning && _controls.CanAct && _fieldBinding.CanAdvance;
        return true;
    }

    /// <summary>Hub에서 따라갈 Player와 입력 잠금을 연결합니다.</summary>
    internal void BindHub(PlayerControlState human, IInputBlocker input)
    {
        _hubLeader = human;
        _hubInput = input;
        _controls.BindHub(input);
        _hubFollowing = true;
        GetComponent<BehaviorGraphAgent>().enabled = false;
    }

    /// <summary>Hub 추종을 종료하고 이동 입력을 해제합니다.</summary>
    private void EndHubFollow()
    {
        if (_hubFollowing) _controls.UnbindHub();
        _hubFollowing = false;
        _brain.ApplyIntent(Vector2.zero, transform.position, false);
    }

    /// <summary>같은 씬에서 지정한 Player를 따라가는 Ally를 찾습니다.</summary>
    internal static AllyPlayerActor FindHubFollower(Scene scene, Transform human)
    {
        foreach (var root in scene.GetRootGameObjects())
            if (root.TryGetComponent<AllyPlayerActor>(out var ally) &&
                ally._hubFollowing && ally.HubLeader == human)
                return ally;
        return null;
    }

    /// <summary>Ally를 목적지 씬과 위치로 옮기고 기존 이동 입력을 해제합니다.</summary>
    internal void MoveHubFollower(Scene destination, Vector2 position)
    {
        SceneManager.MoveGameObjectToScene(gameObject, destination);
        var body = GetComponent<Rigidbody2D>();
        body.position = position;
        body.linearVelocity = Vector2.zero;
        _brain.ApplyIntent(Vector2.zero, position, false);
    }

    /// <summary>Hub 추종에 필요한 이동 입력을 매 프레임 전달합니다.</summary>
    private void Update()
    {
        if (!_hubFollowing || !_brain.isActiveAndEnabled) return;
        bool canMove = _hubLeader != null && _hubLeader.gameObject.scene == gameObject.scene && _hubLeader.CanMove;
        var intent = AllyPlayerFollow.TickHub(transform.position, HubLeader, canMove);
        _brain.ApplyIntent(intent.Move, intent.AimPoint, false);
    }

    /// <summary>Stage의 매치 정보를 연결하고 판단과 행동 실행부를 준비합니다.</summary>
    public void BindStage(MatchSession session, IMatchTime fieldTime, CancellationToken gameplay,
        GameObject localPlayer, IInputBlocker input)
    {
        if (session == null || session.IsDisposed) throw new ArgumentException("An active Match is required.", nameof(session));
        if (fieldTime == null) throw new ArgumentNullException(nameof(fieldTime));
        if (localPlayer == null || localPlayer.scene != gameObject.scene)
            throw new ArgumentException("The Stage Player must be in the companion's Scene.", nameof(localPlayer));
        if (IsStageBound) throw new InvalidOperationException("The companion already has a Match.");

        EndHubFollow();
        _session = session;
        FieldTime = fieldTime;
        StagePlayer = localPlayer;
        session.Disposing += UnbindStage;
        try
        {
            _controls.BindInputBlocker(input);
            _randomBinding = RandomBinding.Bind(session.Random, "player/ally-strafe", ref _combatRandom);
            _fieldBinding = FieldSimulationActor.Attach(gameObject, fieldTime, gameplay);
            _stagePlayerControls = localPlayer.GetComponent<PlayerControlState>();
            _stagePlayerHealth = localPlayer.GetComponent<PlayerInfo>();
            // Stage 테스트용 판단 점수입니다.
            _decision = new AllyPlayerDecision(new AllyPlayerDecision.Settings(
                20f, 1f, 0f, 4f, 0f, 2f, 1f, .3f, 6f, AllyPlayerTurretService.RepairStartHealthRatio));
            _brain.BindStageActions(this);
            _health.Damaged += OnDamaged;
            BoundStageCompanions.Add(this);
        }
        catch
        {
            UnbindStage();
            throw;
        }
    }

    /// <summary>Stage 연결을 해제하고 기존 Hub 추종을 복구합니다.</summary>
    public void RestoreHub()
    {
        UnbindStage();
        if (_hubLeader != null) BindHub(_hubLeader, _hubInput);
    }

    /// <summary>Stage 바인딩이 끝난 Ally의 Behavior Graph를 시작합니다.</summary>
    public void StartStageGraph()
    {
        if (!IsStageBound) throw new InvalidOperationException("Bind the Stage Match before starting the Graph.");
        if (_stageGraph != null) return;

        var graph = GetComponent<BehaviorGraphAgent>();
        if (graph.Graph == null) throw new InvalidOperationException("The companion requires a Behavior Graph.");
        _stageGraph = graph;
        graph.enabled = true;
        graph.Start();
    }

    /// <summary>Stage 행동을 멈추고 Graph와 매치 연결을 해제합니다.</summary>
    public void UnbindStage()
    {
        if (_session == null) return;
        _session.Disposing -= UnbindStage;
        _session = null;
        BoundStageCompanions.Remove(this);
        ClearGraphDecision();
        _actionCandidates.Clear();
        _brain.StopStageAction();
        _brain.UnbindStageActions();
        if (_health != null) _health.Damaged -= OnDamaged;
        _lastDamageAt = double.NegativeInfinity;
        _decision = null;
        _stagePlayerControls = null;
        _stagePlayerHealth = null;
        if (_stageGraph != null)
        {
            _stageGraph.enabled = false;
            _stageGraph.End();
            _stageGraph = null;
        }
        _randomBinding?.Dispose();
        _randomBinding = null;
        _combatRandom = null;
        if (_fieldBinding != null) _fieldBinding.Unbind(FieldTime);
        _fieldBinding = null;
        FieldTime = null;
        StagePlayer = null;
    }

    /// <summary>Actor가 파괴될 때 Stage 연결을 정리합니다.</summary>
    private void OnDestroy()
    {
        try { UnbindStage(); }
        catch (Exception error) { Debug.LogException(error, this); }
    }

    /// <summary>Actor가 비활성화되면 Hub 추종의 이동 입력을 해제합니다.</summary>
    private void OnDisable()
    {
        if (_hubFollowing && _brain != null)
            _brain.ApplyIntent(Vector2.zero, transform.position, false);
    }
}
