// 원거리 공격의 발사 단계와 정지 중 도착한 이벤트를 저장한다.
// 복원한 공격은 투사체를 다시 만들지 않고 원래 발사 이벤트나 보류한 이벤트를 기다린다.
using System.IO;
using UnityEngine;

/// <summary>
/// 이벤트 발사 공격의 진행 상태를 검사하고 복원한다.
/// </summary>
public partial class EnemyProjectileAbility
{
    // 공격 상태 저장과 복원
    /// <summary>발사와 애니메이션 이벤트의 진행 상태를 저장한다.</summary>
    internal virtual AttackState CaptureAttackState() => CaptureAttackState(0, false, null);

    /// <summary>공통 발사 상태에 단발 횟수와 연속 발사 단계를 함께 저장한다.</summary>
    private protected AttackState CaptureAttackState(int completedSingleShots, bool isSingleShotAttack,
        ProjectileVolleyState? volley) => new(fireOnAnimationEvent, _isExecuting, _shotPending,
        _pendingDirection, _fireEventDeferred, _finishEventDeferred, completedSingleShots, isSingleShotAttack, volley);

    /// <summary>저장된 발사 방식과 공격 패턴이 현재 프리팹에 맞는지 확인한다.</summary>
    internal virtual void ValidateAttackState(AttackState state)
    {
        if (state == null || state.UsesAnimationEvents != fireOnAnimationEvent)
            throw new InvalidDataException("Saved ranged attack timing differs from its prefab.");

        ValidatePatternState(state);
    }

    /// <summary>일반 원거리 공격에 보스 전용 탄막 상태가 섞였는지 검사한다.</summary>
    private protected virtual void ValidatePatternState(AttackState state)
    {
        if (state.CompletedSingleShots != 0 || state.IsSingleShotAttack || state.Volley.HasValue)
            throw new InvalidDataException("Saved ranged attack cycle differs from its prefab.");
    }

    /// <summary>투사체를 다시 생성하지 않고 중단된 발사 단계부터 복원한다.</summary>
    internal virtual void RestoreAttackState(AttackState state)
    {
        ValidateAttackState(state);
        _isExecuting = state.Executing;
        _shotPending = state.ShotPending;
        _pendingDirection = state.Direction;
        _fireEventDeferred = state.FireDeferred;
        _finishEventDeferred = state.FinishDeferred;
    }

    /// <summary>공격 도중 저장한 조준 방향과 발사 대기 상태를 보관한다.</summary>
    internal sealed class AttackState
    {
        public readonly bool UsesAnimationEvents, Executing, ShotPending, FireDeferred, FinishDeferred;
        public readonly Vector2 Direction;
        public readonly int CompletedSingleShots;
        public readonly bool IsSingleShotAttack;
        public readonly ProjectileVolleyState? Volley;

        /// <summary>발사 대기와 지연된 이벤트의 조합을 확인하고 공격 상태를 구성한다.</summary>
        public AttackState(bool usesAnimationEvents, bool executing, bool shotPending, Vector2 direction,
            bool fireDeferred, bool finishDeferred, int completedSingleShots = 0, bool isSingleShotAttack = false,
            ProjectileVolleyState? volley = null)
        {
            if (!float.IsFinite(direction.x) || !float.IsFinite(direction.y) ||
                (!executing && (shotPending || fireDeferred || finishDeferred || isSingleShotAttack)) ||
                completedSingleShots < 0 ||
                (executing && !usesAnimationEvents) || (fireDeferred && !shotPending) ||
                (shotPending && direction.sqrMagnitude < .0001f))
                throw new InvalidDataException("Invalid saved ranged attack phase.");
            UsesAnimationEvents = usesAnimationEvents;
            Executing = executing;
            ShotPending = shotPending;
            Direction = direction;
            FireDeferred = fireDeferred;
            FinishDeferred = finishDeferred;
            CompletedSingleShots = completedSingleShots;
            IsSingleShotAttack = isSingleShotAttack;
            Volley = volley;
        }

        /// <summary>공통 공격 상태와 선택적인 탄막 정보를 기록한다.</summary>
        public void Write(BinaryWriter writer)
        {
            writer.Write(UsesAnimationEvents);
            writer.Write(Executing);
            writer.Write(ShotPending);
            writer.Write(Direction.x);
            writer.Write(Direction.y);
            writer.Write(FireDeferred);
            writer.Write(FinishDeferred);
            writer.Write(CompletedSingleShots);
            writer.Write(IsSingleShotAttack);
            writer.Write(Volley.HasValue);
            if (Volley is { } volley)
                volley.Write(writer);
        }

        /// <summary>저장 버전에 맞춰 원거리 공격 상태를 읽는다.</summary>
        public static AttackState Read(BinaryReader reader, int version) => new(
            reader.ReadBoolean(), reader.ReadBoolean(), reader.ReadBoolean(),
            new Vector2(reader.ReadSingle(), reader.ReadSingle()), reader.ReadBoolean(), reader.ReadBoolean(),
            version >= 6 ? reader.ReadInt32() : 0, version >= 6 && reader.ReadBoolean(),
            version >= 7 && reader.ReadBoolean() ? ProjectileVolleyState.Read(reader) : null);
    }
}

/// <summary>탄막의 준비와 재조준, 후딜과 분열탄 비행 단계를 구분한다.</summary>
internal enum ProjectileVolleyPhase : byte
{
    FirstWindup = 0, WaitingToRetarget = 1, FollowUpWindup = 2, Recovery = 3,
    // 분열탄은 발사점에서 분열점까지의 변위를 Direction에 저장한다.
    SplitGelFlight = 4
}

/// <summary>탄막을 이어갈 발사점과 방향, 현재 단계의 남은 시간을 보관한다.</summary>
internal readonly struct ProjectileVolleyState
{
    public readonly ProjectileVolleyPhase Phase;
    public readonly Vector3 Origin;
    public readonly Vector2 Direction;
    public readonly double Remaining;

    /// <summary>단계별 방향과 남은 시간이 유효한지 검사하고 탄막 상태를 구성한다.</summary>
    public ProjectileVolleyState(ProjectileVolleyPhase phase, Vector3 origin, Vector2 direction, double remaining)
    {
        bool isWindup = phase is ProjectileVolleyPhase.FirstWindup or ProjectileVolleyPhase.FollowUpWindup;
        if (!System.Enum.IsDefined(typeof(ProjectileVolleyPhase), phase) ||
            !float.IsFinite(origin.x) || !float.IsFinite(origin.y) || !float.IsFinite(origin.z) ||
            !float.IsFinite(direction.x) || !float.IsFinite(direction.y) ||
            (isWindup && Mathf.Abs(direction.sqrMagnitude - 1f) > 0.01f) ||
            !double.IsFinite(remaining) || remaining < 0d)
            throw new InvalidDataException("Invalid saved projectile volley.");

        Phase = phase;
        Origin = origin;
        Direction = direction;
        Remaining = remaining;
    }

    /// <summary>탄막의 진행 단계와 조준 정보, 남은 시간을 기록한다.</summary>
    public void Write(BinaryWriter writer)
    {
        writer.Write((byte)Phase);
        writer.Write(Origin.x);
        writer.Write(Origin.y);
        writer.Write(Origin.z);
        writer.Write(Direction.x);
        writer.Write(Direction.y);
        writer.Write(Remaining);
    }

    /// <summary>저장된 탄막 상태를 읽어 복원한다.</summary>
    public static ProjectileVolleyState Read(BinaryReader reader) => new((ProjectileVolleyPhase)reader.ReadByte(),
        new Vector3(reader.ReadSingle(), reader.ReadSingle(), reader.ReadSingle()),
        new Vector2(reader.ReadSingle(), reader.ReadSingle()), reader.ReadDouble());
}
