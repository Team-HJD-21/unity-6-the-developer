// 플레이어의 체력, 피해, 회복과 사망 통지를 관리합니다.
// 초기 체력은 Prefab 설정을 사용하며 구형 성장 Manager에는 의존하지 않습니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.FieldTurrets.Contracts;
using TeamHJD.Game.Presentation.Scene;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEngine;
using UnityEngine.Events;

public partial class PlayerInfo : MonoBehaviour, IDamageableTarget, IEnemyDamageReceiver, IPlayerMatchBinding, IPlayerNetworkMatchBinding
{
    public int curHp;
    public int maxHp = 400;
    
    public UnityEvent onDeath = new UnityEvent();
    public UnityEvent<int,int> onHpChange = new UnityEvent<int, int>();
    /// <summary>실제로 적용된 피해량만 알립니다. 초기 바인딩·회복·체크포인트 복원은 피격 연출을 만들지 않습니다.</summary>
    public event Action<int> Damaged;
    /// <summary>몬스터가 실제 체력을 깎았을 때 그 공격자를 알립니다.</summary>
    internal event Action<EnemyHealth> DamagedByEnemy;
    private bool _isDead;
    private const double RecoveryInterval = 0.02;
    private bool _recovering;
    private double _nextRecoveryAt;
    private bool _matchBound;
    private bool _healthAuthority;
    private bool _receivedAuthorityHealth;
    public int CurrentHealth => Mathf.Max(0, curHp);
    public int MaxHealth => maxHp;
    public bool IsDestroyed => _isDead || curHp <= 0;
    public int ShieldHealth => IsDestroyed ? 0 : (GetComponent<PlayerPortalSkill>()?.ShieldHealth ?? 0) +
        (GetComponent<PlayerSkillResearch>()?.RepairShield ?? 0);
    private bool CanWriteHealth => !_matchBound || _healthAuthority;

    private void Awake()
    {
        // Legacy 제거로 인해 로직 무효화: DataManager 기반 성장 체력 조회.
        // maxHp = DataManager.GetAttributeData(AttributeType.PlayerHealth);
        if (maxHp <= 0) maxHp = 400;
        curHp = maxHp;
    }

    private void FixedUpdate()
    {
        AdvanceHitProtection();
        PumpRescueInput();
        AdvanceRecovery();
        AdvanceAutomaticRecovery();
        onHpChange.Invoke(curHp, maxHp);
        if (curHp <= 0) Die();
    }

    private void AdvanceRecovery()
    {
        if (CanWriteHealth && _recovering && !_isDead && FieldSimulationTime.CanAdvance(this) &&
            FieldSimulationTime.Seconds(this) >= _nextRecoveryAt)
        {
            curHp = Mathf.Min(maxHp, curHp + 1);
            _recovering = curHp < maxHp;
            _nextRecoveryAt = FieldSimulationTime.Seconds(this) + RecoveryInterval;
        }

    }

    public void Die()
    {
        if (_isDead) return;
        _isDead = true;
        ClearHitProtection();
        GetComponent<PlayerPortalSkill>()?.ClearArrivalShield();
        GetComponent<PlayerSkillResearch>()?.ClearCombatPassiveEffects();
        _recovering = false;
        ClearAutomaticRecovery();
        GetComponent<PlayerControlState>()?.SetLifeBlocked(true);
        GetComponent<PlayerMovement>()?.StopImmediately();
        GetComponent<PlayerSkillController>()?.CloseSelection();
        onDeath.Invoke();
    }

    public void TakeDamage(int damage)
    {
        ApplyDamage(damage);
    }

    /// <summary>서버 전투가 터렛과 동일한 피해 계약으로 호출합니다. Client 원본 변경은 거부합니다.</summary>
    public bool ApplyDamage(int damage) => ApplyDamageFrom(damage, null);

    bool IEnemyDamageReceiver.ApplyEnemyDamage(int damage, EnemyHealth attacker) => ApplyDamageFrom(damage, attacker);

    private bool ApplyDamageFrom(int damage, EnemyHealth attacker)
    {
        AdvanceHitProtection();
        if (!CanWriteHealth || _isDead || damage <= 0 || !FieldSimulationTime.CanReceiveDamage(this)) return false;
        if (IsHitInvulnerable) return false;
        var portal = GetComponent<PlayerPortalSkill>();
        if (portal != null) damage = portal.AbsorbArrivalDamage(damage);
        if (damage > 0 && TryGetComponent<PlayerSkillResearch>(out var research)) damage = research.AbsorbRepairDamage(damage);
        // 보호막만 소모한 공격은 체력 피해/피격 연출/자동 회복 대기시간을 발생시키지 않습니다.
        if (damage == 0) return true;
        int previousHealth = curHp;
        curHp = (int)Math.Max(0L, (long)curHp - damage);
        int applied = previousHealth - curHp;
        if (applied > 0)
        {
            ScheduleAutomaticRecovery();
            if (curHp > 0) StartHitProtection();
        }
        NotifyDamage(applied);
        if (applied > 0 && attacker != null && DamagedByEnemy != null)
            foreach (Action<EnemyHealth> observer in DamagedByEnemy.GetInvocationList())
                try { observer(attacker); } catch (Exception error) { Debug.LogException(error); }
        if (curHp <= 0) Die();
        return true;
    }

    internal void ApplyAuthorityHealth(int health, int maximumHealth)
    {
        if (!_matchBound || _healthAuthority) return;
        int damage = _receivedAuthorityHealth && maximumHealth == maxHp ? curHp - health : 0;
        _receivedAuthorityHealth = true;
        maxHp = maximumHealth;
        curHp = health;
        NotifyDamage(damage);
        if (curHp == 0) Die();
        else if (_isDead)
        {
            _isDead = false;
            GetComponent<PlayerControlState>()?.SetLifeBlocked(false);
        }
    }

    private void NotifyDamage(int damage)
    {
        if (damage <= 0 || Damaged == null) return;
        foreach (Action<int> observer in Damaged.GetInvocationList())
            try { observer(damage); } catch (Exception error) { Debug.LogException(error); }
    }

    public void RecoverHp()
    {
        if (!CanWriteHealth || _isDead || _recovering || curHp >= maxHp || HasHeldRescueTarget) return;
        ClearAutomaticRecovery();
        _recovering = true;
        _nextRecoveryAt = FieldSimulationTime.Seconds(this);
        AdvanceRecovery();
    }

    public void BindMatch(MatchSession session)
    {
        if (session == null) throw new ArgumentNullException(nameof(session));
        _matchBound = true;
        _healthAuthority = true;
    }

    public void BindNetworkMatch(NetworkMatchCoordinator match, PlayerId localPlayerId)
    {
        if (match == null || localPlayerId.IsEmpty) throw new ArgumentException("A prepared Player binding is required.");
        _matchBound = true;
        _healthAuthority = false;
        _receivedAuthorityHealth = false;
    }

    public void UnbindMatch()
    {
        UnbindRescue();
        _healthAuthority = false;
        _recovering = false;
        ClearAutomaticRecovery();
        ClearHitProtection();
        GetComponent<PlayerPortalSkill>()?.ResetArrivalShield();
        GetComponent<PlayerSkillResearch>()?.ResetCombatPassives();
    }
    public void UnbindNetworkMatch() => UnbindMatch();
}
