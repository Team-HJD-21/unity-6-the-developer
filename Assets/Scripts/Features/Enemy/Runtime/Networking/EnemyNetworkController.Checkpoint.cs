// 생성기가 소유한 적의 HP·물리·능력·경로·애니메이션 원본을 캡처합니다.
// NGO 실행 ID는 저장하지 않고 논리 개체 ID를 다음 실행에 이전합니다.
using System;
using System.IO;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>
/// 몬스터의 공통 상태를 저장하고 복원 후 타깃 참조를 다시 연결한다.
/// </summary>
public partial class EnemyNetworkController
{
    internal string CheckpointEnemyType
    {
        get; set;
    }

    /// <summary>
    /// 생성기가 파일 또는 복원 전 백업에 사용할 현재 적의 공통 상태를 수집합니다.
    /// </summary>
    /// <param name="includeAttackState">공격과 애니메이션을 함께 복구할지 결정합니다. 전투 상태를 별도로 백업하는 페어에서는 끕니다.</param>
    /// <returns>체력, 물리, 이동과 선택한 공격 상태가 포함된 복원 자료입니다.</returns>
    internal State CaptureCheckpoint(bool includeAttackState = true)
    {
        if (!IsSpawned || !IsServer || enemyHealth.CurrentHealth <= 0)
            throw new InvalidOperationException("Capture a living authority enemy.");
        // 안전장치 복원은 필드가 정지된 상태이므로 슬라임의 공격 종료를 기다릴 수 없습니다.
        // 롤백 시 미완료 모션은 취소하고, 이미 발사된 탄과 예약된 후속탄만 이어갑니다.
        if (includeAttackState && GetComponent<BossEnemyController>()?.IsExecutingAbility == true)
            throw new InvalidOperationException("Retry after the boss ability animation finishes.");
        var ability = GetComponent<EnemyAbility>();
        var movement = GetComponent<EnemyMovement>();
        var body = GetComponent<Rigidbody2D>();
        if (_explosionAbility?.CheckpointExploded == true && !_explosionAbility.CheckpointRemovalPending)
        {
            // 피해 적용 직후 아직 Attack trigger가 소비되지 않은 프레임은 일관된 애니메이션 snapshot이 아닙니다.
            var animation = GetComponent<Animator>();
            bool hasCompletion = false;
            if (animation != null)
                foreach (var clip in animation.GetCurrentAnimatorClipInfo(0))
                    foreach (var entry in clip.clip.events)
                        hasCompletion |= entry.functionName == nameof(EnemyExplosionAbility.OnExplosionAnimationFinished);
            if (!hasCompletion)
                throw new InvalidOperationException("Retry after the enemy explosion animation starts.");
        }
        var ranged = includeAttackState ? GetComponent<EnemyProjectileAbility>()?.CaptureAttackState() : null;
        if (ranged?.Executing == true && !ranged.FireDeferred && !ranged.FinishDeferred)
        {
            bool hasCompletion = false;
            var animation = GetComponent<Animator>();
            if (animation != null)
                foreach (var clip in animation.GetCurrentAnimatorClipInfo(0))
                    foreach (var entry in clip.clip.events)
                        hasCompletion |= entry.functionName == nameof(EnemyProjectileAbility.OnProjectileAttackAnimationFinished);
            if (!hasCompletion)
                throw new InvalidOperationException("Retry after the ranged attack animation starts.");
        }
        var simulation = GetComponent<FieldSimulationActor>() ?? throw new InvalidOperationException("Bind enemy simulation before capture.");
        return new State(CheckpointTransformState.Capture(transform), simulation.CaptureBody(body), enemyHealth.MaxHealth, enemyHealth.CurrentHealth,
            enemyHealth.CheckpointDamageActive, ability?.CheckpointCooldown ?? 0, _explosionAbility?.CheckpointExploded ?? false,
            movement?.CaptureCheckpoint(), CheckpointAnimatorState.Capture(includeAttackState ? GetComponent<Animator>() : null),
            ranged, _explosionAbility?.CheckpointRemovalPending ?? false);
    }

    /// <summary>
    /// 저장된 공통 상태를 적용하고 타깃과 이동 참조는 개체 생성이 끝난 뒤 연결합니다.
    /// </summary>
    /// <param name="state">생성기가 검증한 개체의 공통 상태입니다.</param>
    /// <param name="restoreAttackState">별도 백업에서 후속 공격을 연결할 경우에는 공통 발사 상태를 적용하지 않습니다.</param>
    internal void RestoreCheckpoint(State state, bool restoreAttackState = true)
    {
        state.Pose.Apply(transform);
        enemyHealth.RestoreCheckpoint(state.MaximumHealth, state.Health, state.DamageActive);
        GetComponent<EnemyAbility>()?.RestoreCheckpointCooldown(state.Cooldown);
        if (_explosionAbility != null)
            _explosionAbility.RestoreCheckpointExplosion(state.Exploded, state.RemovalPending);
        else if (state.Exploded)
            throw new InvalidDataException("Saved explosion does not match enemy abilities.");
        if (restoreAttackState && TryGetComponent<EnemyProjectileAbility>(out var ranged))
            ranged.RestoreAttackState(state.Ranged ?? new EnemyProjectileAbility.AttackState(false, false, false, Vector2.zero, false, false));
        var body = GetComponent<Rigidbody2D>();
        var simulation = GetComponent<FieldSimulationActor>();
        if (simulation != null)
            simulation.RestoreBody(body, state.Body);
        else
            state.Body.Apply(body);
    }

    internal void RestoreCheckpointReferences(State state)
    {
        if (state.Movement != null)
            GetComponent<EnemyMovement>().RestoreCheckpoint(state.Movement);

        state.Animation.Apply(GetComponent<Animator>());

        var enemyAnimation = GetComponent<EnemyAnimation>();
        if (enemyAnimation != null)
            enemyAnimation.RefreshStateCache();
    }

    internal sealed class State
    {
        public readonly CheckpointTransformState Pose;
        public readonly CheckpointRigidbody2DState Body;
        public readonly int MaximumHealth, Health;
        public readonly bool DamageActive, Exploded;
        public readonly double Cooldown;
        public readonly EnemyProjectileAbility.AttackState Ranged;
        public readonly bool RemovalPending;
        public readonly EnemyMovement.State Movement;
        public readonly CheckpointAnimatorState Animation;
        public State(CheckpointTransformState pose, CheckpointRigidbody2DState body, int maximum, int health, bool active,
            double cooldown, bool exploded, EnemyMovement.State movement, CheckpointAnimatorState animation,
            EnemyProjectileAbility.AttackState ranged, bool removalPending)
        {
            if (maximum <= 0 || health <= 0 || health > maximum || !double.IsFinite(cooldown) || cooldown < 0 || (exploded && active) || (removalPending && !exploded))
                throw new InvalidDataException("Invalid saved enemy state.");
            Pose = pose;
            Body = body;
            MaximumHealth = maximum;
            Health = health;
            DamageActive = active;
            Cooldown = cooldown;
            Exploded = exploded;
            Movement = movement;
            Animation = animation;
            Ranged = ranged;
            RemovalPending = removalPending;
        }
        public void Write(BinaryWriter w)
        {
            Pose.Write(w);
            Body.Write(w);
            w.Write(MaximumHealth);
            w.Write(Health);
            w.Write(DamageActive);
            w.Write(Cooldown);
            w.Write(Exploded);
            w.Write(Movement != null);
            Movement?.Write(w);
            Animation.Write(w);
            w.Write(Ranged != null);
            Ranged?.Write(w);
            w.Write(RemovalPending);
        }
        public static State Read(BinaryReader r, ICheckpointPayloadCodec codec, int version) => new(CheckpointTransformState.Read(r), CheckpointRigidbody2DState.Read(r),
            r.ReadInt32(), r.ReadInt32(), r.ReadBoolean(), r.ReadDouble(), r.ReadBoolean(), r.ReadBoolean() ? EnemyMovement.State.Read(r, codec, version >= 4) : null,
            CheckpointAnimatorState.Read(r, codec),
            version >= 2 && r.ReadBoolean() ? EnemyProjectileAbility.AttackState.Read(r, version) : null,
            version >= 2 && r.ReadBoolean());
    }
}
