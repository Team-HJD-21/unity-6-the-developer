using System;
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using UnityEngine;

/// <summary>
/// 관측값과 목표 후보를 평가해 다음 상태와 목표를 반환합니다. 상태 변경이나 Player 입력은 수행하지 않습니다.
/// 후보의 필드 소속·생존·수리/복구 자격·도달 가능 여부는 호출 측이 최신 정보로 제공해야 합니다.
/// </summary>
public sealed class AllyPlayerDecision
{
    [Unity.Behavior.BlackboardEnum]
    public enum Availability { Normal, Suspended, AwaitRescue, Dead }
    // 기존 Blackboard의 행동별 숫자 값을 유지합니다.
    [Unity.Behavior.BlackboardEnum]
    public enum State { Follow = 0, Combat = 2, Repair = 3, Restore = 4, UseEquippedSkill = 5 }
    internal enum LifeState { Alive, AwaitRescue, Dead }

    /// <summary>정책 수치는 아직 확정되지 않았으므로 호출 측에서 모두 지정합니다.</summary>
    internal sealed class Settings
    {
        internal readonly float BaseScore, DistanceWeight, TurretDamageWeight, CombatRiskBonus;
        internal readonly float ServiceRiskPenalty, CurrentActionBonus, SwitchScoreMargin;
        internal readonly float DangerHealthRatio, NearbyEnemyDistance, RepairStartHealthRatio;

        /// <summary>거리, 위험도, 행동 유지 등에 쓰는 판단 수치를 저장합니다.</summary>
        internal Settings(float baseScore, float distanceWeight, float turretDamageWeight,
            float combatRiskBonus, float serviceRiskPenalty, float currentActionBonus,
            float switchScoreMargin, float dangerHealthRatio, float nearbyEnemyDistance,
            float repairStartHealthRatio)
        {
            BaseScore = baseScore;
            DistanceWeight = distanceWeight;
            TurretDamageWeight = turretDamageWeight;
            CombatRiskBonus = combatRiskBonus;
            ServiceRiskPenalty = serviceRiskPenalty;
            CurrentActionBonus = currentActionBonus;
            SwitchScoreMargin = switchScoreMargin;
            DangerHealthRatio = dangerHealthRatio;
            NearbyEnemyDistance = nearbyEnemyDistance;
            RepairStartHealthRatio = repairStartHealthRatio;
        }
    }

    /// <summary>시간·구조·탄약 원본을 소유하지 않고 판단 시점의 값을 전달받습니다.</summary>
    internal readonly struct Observation
    {
        internal readonly LifeState Life;
        internal readonly bool CanAct;
        internal readonly Vector2 Position;
        internal readonly float HealthRatio;
        internal readonly bool RecentlyDamaged;
        // 같은 필드에서 추종 가능한 사람만 전달합니다. 부재·행동 불가 시 null입니다.
        internal readonly Transform Human;
        // MoveToTarget 중에도 도착 후 행동을 전달합니다. Decision이 상태를 별도로 보관하지 않습니다.
        internal readonly State? CurrentAction;
        internal readonly Transform CurrentTarget;
        internal readonly AllyPingHint Ping;
        internal bool HasAttackPing => Ping.Revision != 0 && Ping.Kind == AllyPingKind.Attack;

        /// <summary>판단 시점의 생존 상태, 위치, 체력, 추종 대상과 현재 행동을 저장합니다.</summary>
        internal Observation(LifeState life, bool canAct, Vector2 position, float healthRatio,
            bool recentlyDamaged, Transform human, State? currentAction, Transform currentTarget,
            AllyPingHint ping = default)
        {
            Life = life;
            CanAct = canAct;
            Position = position;
            HealthRatio = healthRatio;
            RecentlyDamaged = recentlyDamaged;
            Human = human;
            CurrentAction = currentAction;
            CurrentTarget = currentTarget;
            Ping = ping;
        }
    }

    /// <summary>
    /// Combat·Repair·Restore 목표의 관측 정보입니다. IsValid에는 도달 가능 여부도 포함합니다.
    /// NeedsApproach가 참이면 Planner가 확인한 접근 위치를 ApproachPosition으로 제공합니다.
    /// CanAttackNow는 사용 가능한 무기·탄약·재장전·거리·사선을 반영하고,
    /// CanAvoid는 보유 대시·쿨다운·안전한 도착 위치를 확인한 결과입니다. 실제 실행은 하지 않습니다.
    /// </summary>
    internal readonly struct Candidate
    {
        internal readonly State Action;
        internal readonly Transform Target;
        internal readonly bool IsValid;
        internal readonly bool NeedsApproach;
        internal readonly Vector2? ApproachPosition;
        internal readonly float TurretHealthRatio;
        internal readonly bool CanAttackNow;
        internal readonly bool CanAvoid;
        internal readonly bool ResumeRestore;

        /// <summary>후보 행동의 목표, 접근 필요 여부와 공격·회피 가능 여부를 저장합니다.</summary>
        internal Candidate(State action, Transform target, bool isValid, bool needsApproach,
            float turretHealthRatio = 1f, bool canAttackNow = false, bool canAvoid = false,
            Vector2? approachPosition = null, bool resumeRestore = false)
        {
            Action = action;
            Target = target;
            IsValid = isValid;
            NeedsApproach = needsApproach;
            ApproachPosition = approachPosition;
            TurretHealthRatio = turretHealthRatio;
            CanAttackNow = canAttackNow;
            CanAvoid = canAvoid;
            ResumeRestore = resumeRestore;
        }
    }

    internal readonly struct Result
    {
        internal readonly Availability AvailabilityState;
        internal readonly State? Action;
        internal readonly Transform Target;
        internal readonly bool NeedsApproach;
        internal readonly Vector2? ApproachPosition;
        internal readonly float Score;
        internal readonly bool IsAtRisk;
        internal readonly ulong PingRevision;
        internal readonly bool IsAttackPing;
        // 이동 목적지는 핑 좌표로 유지합니다. 이동 중에도 조준 중인 적과 전투 상태는 표시할 수 있습니다.
        internal bool IsPointMove => PingRevision != 0 && NeedsApproach;

        /// <summary>선택한 행동과 목표, 접근 여부 및 위치, 점수와 위험 여부를 저장합니다.</summary>
        internal Result(Availability availability, State? action, Transform target, float score, bool isAtRisk,
            bool needsApproach = false, Vector2? approachPosition = null, ulong pingRevision = 0,
            bool isAttackPing = false)
        {
            AvailabilityState = availability;
            Action = action;
            Target = target;
            NeedsApproach = needsApproach;
            ApproachPosition = approachPosition;
            Score = score;
            IsAtRisk = isAtRisk;
            PingRevision = pingRevision;
            IsAttackPing = isAttackPing;
        }
    }

    private readonly float _baseScore, _distanceWeight, _turretDamageWeight, _combatRiskBonus;
    private readonly float _serviceRiskPenalty, _currentActionBonus, _switchScoreMargin;
    private readonly float _dangerHealthRatio, _nearbyEnemyDistance, _repairStartHealthRatio;

    /// <summary>판단 설정을 검증하고 평가에 사용할 값을 복사합니다.</summary>
    internal AllyPlayerDecision(Settings settings)
    {
        if (settings == null) throw new ArgumentNullException(nameof(settings));
        // 설정은 복사해 평가 중 외부 변경의 영향을 받지 않게 합니다.
        _baseScore = RequireNonNegative(settings.BaseScore, nameof(settings.BaseScore));
        _distanceWeight = RequireNonNegative(settings.DistanceWeight, nameof(settings.DistanceWeight));
        _turretDamageWeight = RequireNonNegative(settings.TurretDamageWeight, nameof(settings.TurretDamageWeight));
        _combatRiskBonus = RequireNonNegative(settings.CombatRiskBonus, nameof(settings.CombatRiskBonus));
        _serviceRiskPenalty = RequireNonNegative(settings.ServiceRiskPenalty, nameof(settings.ServiceRiskPenalty));
        _currentActionBonus = RequireNonNegative(settings.CurrentActionBonus, nameof(settings.CurrentActionBonus));
        _switchScoreMargin = RequireNonNegative(settings.SwitchScoreMargin, nameof(settings.SwitchScoreMargin));
        _dangerHealthRatio = RequireRatio(settings.DangerHealthRatio, nameof(settings.DangerHealthRatio));
        _nearbyEnemyDistance = RequireNonNegative(settings.NearbyEnemyDistance, nameof(settings.NearbyEnemyDistance));
        _repairStartHealthRatio = RequireRatio(settings.RepairStartHealthRatio, nameof(settings.RepairStartHealthRatio));
    }

    /// <summary>생존 상태와 조작 가능 여부를 판정합니다. 행동 가능하면 Normal을 반환합니다.</summary>
    internal static Availability EvaluateAvailability(LifeState life, bool canAct)
    {
        if (life == LifeState.Dead) return Availability.Dead;
        if (life == LifeState.AwaitRescue) return Availability.AwaitRescue;
        return canAct ? Availability.Normal : Availability.Suspended;
    }

    internal bool IsAtRisk(in Observation observation) =>
        observation.RecentlyDamaged || observation.HealthRatio <= _dangerHealthRatio;

    /// <summary>행동 가능 여부와 후보 점수를 평가해 다음 상태와 목표를 선택합니다.</summary>
    internal Result Evaluate(in Observation observation, IReadOnlyList<Candidate> candidates)
    {
        Availability availability = EvaluateAvailability(observation.Life, observation.CanAct);
        if (availability != Availability.Normal)
            return new Result(availability, null, null, 0f, false);
        if (candidates == null) throw new ArgumentNullException(nameof(candidates));
        RequireRatio(observation.HealthRatio, nameof(observation.HealthRatio));
        if (!AllyPlayerMath.IsFinite(observation.Position))
            throw new ArgumentException("판단 위치는 유한한 XY 좌표여야 합니다.", nameof(observation));

        bool atRisk = IsAtRisk(observation);
        bool nearbyResponse = atRisk && HasNearbyResponse(observation, candidates);
        if (observation.HasAttackPing)
        {
            var point = new Vector2((float)observation.Ping.Position.X, (float)observation.Ping.Position.Y);
            if (AllyPlayerMath.IsFinite(point))
                return EvaluateAttackPing(observation, candidates, point, atRisk);
        }

        if (!nearbyResponse && observation.Ping.Revision != 0)
        {
            var ping = observation.Ping;
            if (ping.Kind == AllyPingKind.Defend)
            {
                var point = new Vector2((float)ping.Position.X, (float)ping.Position.Y);
                if (AllyPlayerMath.IsFinite(point))
                    return new Result(availability, null, null, 0f, atRisk, true, point, ping.Revision);
            }
            if (ping.Kind == AllyPingKind.Retreat && observation.Human != null && observation.Human.gameObject.activeInHierarchy)
                return new Result(availability, State.Follow, observation.Human, 0f, atRisk,
                    pingRevision: ping.Revision);
        }

        int best = -1, current = -1, resumeRestore = -1;
        float bestScore = float.NegativeInfinity, currentScore = float.NegativeInfinity, resumeScore = float.NegativeInfinity;
        for (int i = 0; i < candidates.Count; i++)
        {
            Candidate candidate = candidates[i];
            if (!CanConsider(candidate, observation)) continue;
            // 가까운 위협에 대응할 수 있다면 지금은 포탑 작업보다 생존을 우선합니다.
            if (nearbyResponse && IsTurretService(candidate.Action)) continue;
            float score = Score(candidate, observation, atRisk, nearbyResponse);
            if (!IsFinite(score)) continue;
            if (IsCurrent(candidate, observation) && (current < 0 || score > currentScore))
            {
                current = i;
                currentScore = score;
            }
            if (candidate.Action == State.Restore && candidate.ResumeRestore &&
                (resumeRestore < 0 || score > resumeScore))
            {
                resumeRestore = i;
                resumeScore = score;
            }
            if (best >= 0 && score <= bestScore) continue;
            best = i;
            bestScore = score;
        }

        // 가까운 위협이 없으면 진행 중인 작업을 완료하고 중단된 복구를 재개합니다.
        if (!nearbyResponse && current >= 0 && IsTurretService(candidates[current].Action))
        {
            best = current;
            bestScore = currentScore;
        }
        else if (!nearbyResponse && resumeRestore >= 0)
        {
            best = resumeRestore;
            bestScore = resumeScore;
        }
        else if (!atRisk && current >= 0 && bestScore - currentScore <= _switchScoreMargin)
        {
            best = current;
            bestScore = currentScore;
        }
        if (best < 0)
        {
            bool canFollow = observation.Human != null && observation.Human.gameObject.activeInHierarchy;
            State? fallback = canFollow ? State.Follow : null;
            return new Result(availability, fallback, canFollow ? observation.Human : null, 0f, atRisk);
        }

        Candidate selected = candidates[best];
        return new Result(availability, selected.Action, selected.Target, bestScore, atRisk,
            selected.NeedsApproach, selected.ApproachPosition);
    }

    private Result EvaluateAttackPing(in Observation observation, IReadOnlyList<Candidate> candidates,
        Vector2 point, bool atRisk)
    {
        Transform target = null;
        float nearest = float.PositiveInfinity;
        for (int i = 0; i < candidates.Count; i++)
        {
            var candidate = candidates[i];
            if (candidate.Action != State.Combat || candidate.NeedsApproach || !candidate.CanAttackNow ||
                !CanConsider(candidate, observation)) continue;
            float distance = ((Vector2)candidate.Target.position - observation.Position).sqrMagnitude;
            if (distance >= nearest) continue;
            nearest = distance;
            target = candidate.Target;
        }

        // 근접 생존 대응 중에는 핑을 종료하지 않고 제자리에서 공격합니다. 회피 대시는 사용하지 않습니다.
        if (atRisk && target != null && nearest <= _nearbyEnemyDistance * _nearbyEnemyDistance)
            return new Result(Availability.Normal, State.Combat, target, 0f, true, isAttackPing: true);
        return new Result(Availability.Normal, target != null ? State.Combat : null, target, 0f, atRisk, true, point,
            observation.Ping.Revision, isAttackPing: true);
    }

    /// <summary>목표와 행동 조건을 확인해 평가에 포함할 수 있는 후보인지 판단합니다.</summary>
    private bool CanConsider(in Candidate candidate, in Observation observation)
    {
        if (!candidate.IsValid || candidate.Target == null || !candidate.Target.gameObject.activeInHierarchy) return false;
        if (!AllyPlayerMath.IsFinite(candidate.Target.position)) return false;
        switch (candidate.Action)
        {
            case State.Combat:
                return true;
            case State.Repair:
                return IsFinite(candidate.TurretHealthRatio) && candidate.TurretHealthRatio > 0f &&
                    candidate.TurretHealthRatio < 1f &&
                    (IsCurrent(candidate, observation) || candidate.TurretHealthRatio <= _repairStartHealthRatio);
            case State.Restore:
                return candidate.TurretHealthRatio == 0f;
            default:
                // 스킬 간 우선순위는 미정입니다. 임의 점수로 선택하거나 실행하지 않습니다.
                return false;
        }
    }

    /// <summary>즉시 공격이나 회피가 가능한 가까운 전투 후보가 있는지 확인합니다.</summary>
    private bool HasNearbyResponse(in Observation observation, IReadOnlyList<Candidate> candidates)
    {
        foreach (Candidate candidate in candidates)
            if (candidate.Action == State.Combat && CanConsider(candidate, observation) &&
                (candidate.CanAttackNow || candidate.CanAvoid) &&
                Vector2.Distance(observation.Position, candidate.Target.position) <= _nearbyEnemyDistance)
                return true;
        return false;
    }

    /// <summary>거리, 포탑 손상도, 위험도와 현재 행동을 반영해 후보 점수를 계산합니다.</summary>
    private float Score(in Candidate candidate, in Observation observation, bool atRisk, bool nearbyResponse)
    {
        float distance = Vector2.Distance(observation.Position, candidate.Target.position);
        float score = _baseScore - distance * _distanceWeight;
        if (candidate.Action == State.Repair)
            score += (1f - candidate.TurretHealthRatio) * _turretDamageWeight;
        if (atRisk)
        {
            if (candidate.Action == State.Combat && nearbyResponse && distance <= _nearbyEnemyDistance &&
                (candidate.CanAttackNow || candidate.CanAvoid)) score += _combatRiskBonus;
            else if (candidate.Action == State.Repair || candidate.Action == State.Restore)
                score -= _serviceRiskPenalty;
        }
        else if (IsCurrent(candidate, observation)) score += _currentActionBonus;
        return score;
    }

    /// <summary>후보의 행동과 목표가 현재 행동 및 목표와 같은지 확인합니다.</summary>
    private static bool IsCurrent(in Candidate candidate, in Observation observation) =>
        candidate.Action == observation.CurrentAction && candidate.Target == observation.CurrentTarget;

    private static bool IsTurretService(State action) => action == State.Repair || action == State.Restore;

    /// <summary>값이 NaN이나 무한대인지 검사합니다.</summary>
    private static bool IsFinite(float value) => !float.IsNaN(value) && !float.IsInfinity(value);

    /// <summary>값이 유한하고 0 이상인지 검증합니다.</summary>
    private static float RequireNonNegative(float value, string name)
    {
        if (!IsFinite(value) || value < 0f) throw new ArgumentOutOfRangeException(name);
        return value;
    }

    /// <summary>값이 0 이상 1 이하의 유한한 비율인지 검증합니다.</summary>
    private static float RequireRatio(float value, string name)
    {
        RequireNonNegative(value, name);
        if (value > 1f) throw new ArgumentOutOfRangeException(name);
        return value;
    }
}
