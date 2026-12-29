using System;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>기본 스탯과 레벨 보상 원본입니다. 현재는 로컬/Host 쓰기만 허용하며 Client 명령 전송은 Core 연결 대상으로 남깁니다.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerExperience))]
public sealed partial class PlayerBaseStats : MonoBehaviour, IPlayerMatchBinding, IPlayerNetworkMatchBinding
{
    [SerializeField] private PlayerBaseStatsSettings _settings;
    private PlayerBaseStatsState _state;
    private PlayerExperience _experience;
    private PlayerControlState _controls;
    private PlayerSkillResearch _research;
    private MatchSession _session;
    private MatchId _matchId;
    private bool _matchBound, _authority;
    private IRandomSource _criticalRandom;
    private IDisposable _randomLease;
    private PlayerBaseStatsState State => _state ??= new PlayerBaseStatsState(_experience.MaximumLevel,
        _settings.CriticalPointLimit, _settings.PointsPerLevelReward);
    public event Action Changed;
    public event Action LevelRewardsClaimed;
    public bool IsConfigured => _settings != null && _settings.IsValid && _experience != null;
    public bool CanModify => isActiveAndEnabled && IsConfigured && (_controls == null || !_controls.IsBlocked) &&
        (!_matchBound || (_authority && _session != null && _session.IsGameplayRunning));
    public int AvailablePoints => _research != null ? _research.Tokens : IsConfigured ? State.AvailablePoints : 0;
    internal int LegacyTokenCost => IsConfigured ? Mathf.CeilToInt((State.EarnedPoints - State.AvailablePoints) / (float)PointsPerLevelReward) : 0;
    public int PointsPerLevelReward => _settings != null ? _settings.PointsPerLevelReward : 0;
    public int ClaimableRewardPoints => IsConfigured ? State.CountClaimableRewards(_experience.Level) * PointsPerLevelReward : 0;
    public bool CanClaimAllRewards => CanModify && ClaimableRewardPoints > 0;
    public float AttackMultiplier => 1 + BonusAtRank(PlayerBaseStat.Attack, Invested(PlayerBaseStat.Attack));
    public float MovementMultiplier => 1 + BonusAtRank(PlayerBaseStat.Movement, Invested(PlayerBaseStat.Movement));
    public float CriticalChance => BonusAtRank(PlayerBaseStat.CriticalChance, Invested(PlayerBaseStat.CriticalChance));
    internal bool CanIncreaseCriticalChance => IsConfigured && Invested(PlayerBaseStat.CriticalChance) < _settings.CriticalPointLimit;
    public bool HasCriticalRandom => _criticalRandom != null && _criticalRandom.IsAvailable;

    private void Awake()
    {
        _experience = GetComponent<PlayerExperience>(); _controls = GetComponent<PlayerControlState>();
        _research = GetComponent<PlayerSkillResearch>();
        if (!IsConfigured) Debug.LogWarning("[PlayerBaseStats] Connect the authored base stats settings.", this);
    }
    public int Invested(PlayerBaseStat stat) => IsConfigured && (uint)stat <= (uint)PlayerBaseStat.CriticalChance
        ? State.Invested(stat) + (_research?.PassiveRank((PlayerPassiveSkill)stat) ?? 0) : 0;
    internal float BonusAtRank(PlayerBaseStat stat, int rank) => !IsConfigured ? 0 : stat switch
    {
        PlayerBaseStat.Attack => rank * _settings.AttackPerPoint,
        PlayerBaseStat.Movement => rank * _settings.MovementPerPoint,
        PlayerBaseStat.CriticalChance => Mathf.Min(_settings.CriticalChanceCap, rank * _settings.CriticalChancePerPoint),
        _ => 0
    };
    public bool IsRewardClaimed(int level) => IsConfigured && State.IsClaimed(level);
    public bool CanClaimReward(int level) => CanModify && State.CanClaim(level, _experience.Level);
    public bool CanInvest(PlayerBaseStat stat) => CanModify && (uint)stat <= (uint)PlayerBaseStat.CriticalChance &&
        (_research != null ? _research.CanUpgradePassive((PlayerPassiveSkill)stat) : State.CanInvest(stat));
    public bool CanRefund(PlayerBaseStat stat) => CanModify && (uint)stat <= (uint)PlayerBaseStat.CriticalChance && Invested(stat) > 0 &&
        (_research == null || _research.CanModify);
    public bool TryClaimReward(int level) => PublishReward(CanModify && State.TryClaim(level, _experience.Level));
    public bool TryClaimAllRewards() => PublishReward(CanModify && State.TryClaimAll(_experience.Level));
    private bool PublishReward(bool changed)
    {
        if (changed) LevelRewardsClaimed?.Invoke();
        return Publish(changed);
    }
    public bool TryInvest(PlayerBaseStat stat) => CanInvest(stat) &&
        (_research != null ? _research.TryUpgradePassive((PlayerPassiveSkill)stat) : Publish(State.TryInvest(stat)));
    public bool TryRefund(PlayerBaseStat stat) => CanRefund(stat) &&
        (_research?.RefundPassive((PlayerPassiveSkill)stat) == true || Publish(State.TryRefund(stat)));
    public bool TryResetInvestments()
    {
        if (!CanModify || _research != null && !_research.CanModify) return false;
        bool changed = State.ResetInvestments();
        if (_research != null)
            for (int i = 0; i <= (int)PlayerPassiveSkill.CriticalChance; i++)
                changed |= _research.RefundPassive((PlayerPassiveSkill)i, all: true);
        return Publish(changed);
    }
    internal bool HasGrowthSink => GrowthChanged != null;

    internal void OnResearchInvestment(bool baseStat)
    {
        if (baseStat) Changed?.Invoke();
        GrowthChanged?.Invoke(GrowthSaveUrgency.Immediate);
    }

    private bool Publish(bool changed)
    {
        if (changed) { Changed?.Invoke(); GrowthChanged?.Invoke(GrowthSaveUrgency.Immediate); }
        return changed;
    }

    /// <summary>일반 피해는 표시/계산 공통, 치명타는 실제 공격에서만 권위 Match 난수를 사용합니다.</summary>
    public float ScaleWeaponDamage(float damage) => Mathf.Max(0, damage) * AttackMultiplier;
    internal float CriticalDamageMultiplier => IsConfigured ? _settings.CriticalDamageMultiplier : 1f;
    internal float GuaranteedCriticalDamage(float damage) => ScaleWeaponDamage(damage) * CriticalDamageMultiplier;
    public float ResolveWeaponDamage(float damage)
    {
        float scaled = ScaleWeaponDamage(damage);
        // 비주입 시험 Scene/Client에서 임의의 전역 난수로 게임 판정을 대신하지 않습니다.
        if (CriticalChance > 0 && (!_matchBound || _authority) && HasCriticalRandom && _criticalRandom.Chance(CriticalChance))
            scaled *= _settings.CriticalDamageMultiplier;
        return scaled;
    }

    // 연습장은 매치를 만들지 않으므로 동일한 치명타 판정에 사용할 전용 스트림을 연결합니다.
    internal void BindPracticeRandom(IRandomStreams random)
    {
        if (_matchBound || _research == null || !_research.PracticeEnabled) return;
        ReleaseRandom();
        if (random != null) _randomLease = RandomBinding.Bind(random, "combat/player-critical", ref _criticalRandom);
    }

    public void BindMatch(MatchSession session)
    {
        ReleaseRandom();
        _session = session ?? throw new ArgumentNullException(nameof(session));
        _matchBound = _authority = true; _matchId = session.Config.MatchId;
        // Player는 Scene 난수 자동 수집 이후 생성되므로 자신의 명시적 Match 바인딩에서 연결합니다.
        if (session.Random != null) _randomLease = RandomBinding.Bind(session.Random, "combat/player-critical", ref _criticalRandom);
    }
    public void BindNetworkMatch(NetworkMatchCoordinator match, PlayerId localPlayerId)
    {
        if (match?.Descriptor == null || localPlayerId.IsEmpty) throw new ArgumentException("Bind the prepared Player match.");
        ReleaseRandom(); _session = null; _matchBound = true; _authority = false;
        _matchId = match.Descriptor.Config.MatchId;
    }
    public void UnbindMatch() { ReleaseRandom(); _session = null; _matchBound = true; _authority = false; }
    public void UnbindNetworkMatch() => UnbindMatch();
    private void ReleaseRandom() { _randomLease?.Dispose(); _randomLease = null; _criticalRandom = null; }
    private void OnDestroy() => ReleaseRandom();
}
