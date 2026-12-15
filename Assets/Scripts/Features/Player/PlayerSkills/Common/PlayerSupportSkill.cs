using System;
using System.IO;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>지원 스킬의 시전자, 필드 시계, 장면 이탈과 체크포인트 복원을 관리합니다.</summary>
public abstract class PlayerSupportSkill : PlayerSkillBase
{
    protected PlayerInputHandler InputOwner;
    protected PlayerSkillResearch Research;
    private PlayerMatchPresence _presence;
    private PlayerInfo _health;
    private double _readyAt, _until;
    private int _scene;
    private bool _running;
    protected Vector3 Center { get; private set; }
    protected double Now => FieldSimulationTime.Seconds(this);
    protected float Remaining => Mathf.Max(0, (float)(_until - Now));
    public abstract float Duration { get; }
    protected abstract float MaximumDuration { get; }
    public sealed override bool HasPrefab => InputOwner != null;
    public sealed override int AvailableCount => RemainingCooldown <= 0 ? 1 : 0;
    public sealed override float RemainingCooldown => Mathf.Max(0, (float)(_readyAt - Now));
    internal bool Active => _running && Remaining > 0 && isActiveAndEnabled && CanSimulate;
    protected int Rank(PlayerPassiveSkill passive) => Research != null ? Research.PassiveRank(passive) : 0;

    protected override void Awake()
    {
        base.Awake();
        InputOwner = GetComponent<PlayerInputHandler>();
        Research = GetComponent<PlayerSkillResearch>();
        _presence = GetComponent<PlayerMatchPresence>();
        _health = GetComponent<PlayerInfo>();
    }

    private bool CanSimulate
    {
        get
        {
            var net = Unity.Netcode.NetworkManager.Singleton;
            return (net == null || !net.IsListening || net.IsServer) &&
                (_presence == null || _presence.TimeSource == null || _presence.CanReport) &&
                (_health == null || !_health.IsDestroyed && _health.curHp > 0) &&
                (_scene == gameObject.scene.handle) && Controller != null && Controller.isActiveAndEnabled;
        }
    }

    protected sealed override bool TryActivate()
    {
        _scene = gameObject.scene.handle;
        if (!CanSimulate || Controller.IsPrecisionAiming) return false;
        Vector3 point = transform.position;
        if (Id != PlayerSkillId.AttackDrone)
        {
            if (!InputOwner.HasAimTarget) return false;
            point = InputOwner.MouseWorldPosition;
            point.z = transform.position.z;
            if (!PlayerSkillPlacementUtility.IsFinite(point) || !ValidPoint(point)) return false;
        }
        Restore(new State(CooldownDuration, Duration, point, InitialProgress));
        Controller.NotifyCastPerformed(Id, point);
        return true;
    }

    protected virtual bool ValidPoint(Vector3 point) => true;
    protected virtual int InitialProgress => 0;
    protected virtual int Progress => 0;
    protected virtual int MaxProgress => 0;
    // 월드 위치에 남는 연출이 플레이어의 이동이나 반전, 프리팹 배율을 상속하지 않도록 합니다.
    protected Transform CreateRoot(string label)
    {
        var root = new GameObject(label);
        UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(root, gameObject.scene);
        root.transform.position = Center;
        return root.transform;
    }

    protected abstract void Begin(int progress);
    protected abstract void Tick();
    protected abstract void End();

    protected void LateUpdate()
    {
        if (!_running) return;
        if (!CanSimulate) { StopEffect(); return; }
        if (!FieldSimulationTime.CanAdvance(this)) return;
        // 최종 프레임이 폭격 시각을 지나도 남은 타격을 처리합니다.
        Tick();
        if (Remaining <= 0) StopEffect();
    }

    internal void StopEffect()
    {
        if (!_running) return;
        _running = false;
        End();
    }

    protected void OnDisable() => StopEffect();
    internal override void ResetPracticeCooldown() => Restore(default);

    internal readonly struct State
    {
        public readonly float Cooldown, Left;
        public readonly Vector3 Point;
        public readonly int Step;
        public State(float cooldown, float left, Vector3 point, int step)
        { Cooldown = cooldown; Left = left; Point = point; Step = step; }
        public void Write(BinaryWriter writer)
        {
            writer.Write(Cooldown); writer.Write(Left);
            writer.Write(Point.x); writer.Write(Point.y); writer.Write(Point.z); writer.Write(Step);
        }
    }

    internal static State Read(BinaryReader reader, PlayerSupportSkill skill)
    {
        var state = new State(reader.ReadSingle(), reader.ReadSingle(),
            new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()), reader.ReadInt32());
        if (skill == null)
        {
            if (!state.Equals(default(State))) throw new InvalidDataException("Missing support skill.");
            return state;
        }
        if (!float.IsFinite(state.Cooldown) || state.Cooldown < 0 || state.Cooldown > skill.CooldownDuration ||
            !float.IsFinite(state.Left) || state.Left < 0 || state.Left > skill.MaximumDuration || state.Left > state.Cooldown ||
            !PlayerSkillPlacementUtility.IsFinite(state.Point) || state.Step < 0 || state.Step > skill.MaxProgress)
            throw new InvalidDataException("Invalid support skill state.");
        return state;
    }

    internal State CaptureState() => new(RemainingCooldown, _running ? Remaining : 0,
        _running ? Center : Vector3.zero, _running ? Progress : 0);
    internal void Restore(State state)
    {
        StopEffect();
        _scene = gameObject.scene.handle;
        _readyAt = Now + state.Cooldown;
        _until = Now + state.Left;
        Center = state.Point;
        if (state.Left <= 0) return;
        _running = true;
        Begin(state.Step);
    }
}
