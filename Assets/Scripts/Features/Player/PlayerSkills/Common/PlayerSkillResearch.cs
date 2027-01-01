using System;
using System.IO;
using TeamHJD.Game.Contracts;
using UnityEngine;

public enum PlayerPassiveSkill
{
    Attack, Movement, CriticalChance, SpannerRepair, ChainDetonation, CryoShatter, EmergencyRepair,
    DefaultGunTrait, SniperTrait, CryoTrait, ProjectionTime, LaserAmplifier, BlastRadius
}

/// <summary>개인 성장에 기록할 토큰 지급 이력, 해금, 강화와 하단 후보 네 칸을 관리합니다.</summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(PlayerExperience))]
public sealed partial class PlayerSkillResearch : MonoBehaviour
{
    private PlayerExperience _experience;
    private PlayerBaseStats _baseStats;
    private PlayerSkillController _controller;
    private PlayerControlState _controls;
    private int _rewardedLevel = 1, _tokens, _unlocked = 1 << (int)PlayerSkillId.Bomb;
    private PlayerLevelTokenRewards.Ledger _rewardHistory = new();
    private int _legacyUnlocks;
    private bool _levelRewardsPending;
    private readonly PlayerSkillId[] _candidates = { PlayerSkillId.Bomb, PlayerSkillId.None, PlayerSkillId.None, PlayerSkillId.None };
    private const int SkillCount = (int)PlayerSkillId.OrbitalStrike + 1;
    private readonly int[] _upgrades = new int[SkillCount];
    private MatchSkillLoadout _departureSkills;
    internal MatchSkillLoadout DepartureSkills => _departureSkills;
    private const int OriginalPassiveCount = (int)PlayerPassiveSkill.SpannerRepair + 1;
    private const int BasicStatCount = (int)PlayerPassiveSkill.CriticalChance + 1;
    private const int StoredRepeatedCount = (int)PlayerPassiveSkill.EmergencyRepair + 1;
    private const int LegacyPassiveCount = (int)PlayerPassiveSkill.CryoTrait + 1;
    private const int PassiveCount = (int)PlayerPassiveSkill.BlastRadius + 1;
    internal const int SupportSaveVersion = 15;
    private const int RepeatedPassiveTierCount = 3;
    internal const int MaximumPassiveNodeLevel = 5;
    internal const int PassiveNodeSaveVersion = 14;
    // v14·v15 저장 배열의 폭은 유지합니다. 전투 특성의 예전 2·3단계 칸은 복원 후 비워 둡니다.
    private const int PassiveNodeCount = PassiveCount + (RepeatedPassiveTierCount - 1) * StoredRepeatedCount;
    private readonly int[] _passiveLevels = new int[PassiveNodeCount];
    [SerializeField, Min(0)] private float _spannerRepairPerRank = .10f;
    public const int MaximumLevel = 3;
    internal float SpannerRepairBonusAtRank(int rank) => Mathf.Max(0, _spannerRepairPerRank) * rank;
    public static float MultiplierAtLevel(int level) => 1f + .15f * Mathf.Clamp(level - 1, 0, MaximumLevel - 1);
    public int Level(PlayerSkillId id) => _departureSkills?.Level((int)id) ?? (IsUnlocked(id) ? 1 + _upgrades[(int)id] : 0);
    public float Multiplier(PlayerSkillId id) => MultiplierAtLevel(Level(id));
    public bool CanUpgrade(PlayerSkillId id) => CanModify && IsUnlocked(id) && Level(id) < MaximumLevel &&
        (PracticeEnabled || Tokens > 0) && _controller.IsConfiguredSkill(id);
    public bool TryUpgrade(PlayerSkillId id)
    {
        if (!CanUpgrade(id)) return false;
        if (!PracticeEnabled) _tokens--;
        _upgrades[(int)id]++;
        PublishInvestment();
        return true;
    }

    // 연습 중에는 장착한 스킬을 그대로 두고 이전 레벨의 위력을 비교할 수 있습니다.
    internal void LowerPracticeLevel(PlayerSkillId id)
    {
        if (!PracticeEnabled || !CanModify || Level(id) <= 1) return;
        _upgrades[(int)id]--;
        Changed?.Invoke();
    }
    public event Action Changed;

    // 구매·환불과 후보 변경은 개인 성장에 저장하고 연습장의 변경은 저장하지 않습니다.
    private void PublishInvestment(bool baseStat = false)
    {
        Changed?.Invoke();
        if (PracticeEnabled || _baseStats == null) return;
        if (_baseStats.HasGrowthSink) HasPersonalResearch = true;
        _baseStats.OnResearchInvestment(baseStat);
    }
    public int Tokens => (int)Math.Max(0L, (long)_tokens - (_baseStats?.LegacyTokenCost ?? 0) - _campaignTokenSpent);
    internal static int PassiveTierCount(PlayerPassiveSkill passive) => (uint)passive < BasicStatCount
        ? RepeatedPassiveTierCount : (uint)passive < PassiveCount ? 1 : 0;
    internal static int MaximumPassiveRank(PlayerPassiveSkill passive) => PassiveTierCount(passive) * MaximumPassiveNodeLevel;

    private static int PassiveNodeIndex(PlayerPassiveSkill passive, int tier) => (int)passive +
        (tier == 1 ? 0 : PassiveCount + (tier - 2) * StoredRepeatedCount);

    internal int PassiveNodeLevel(PlayerPassiveSkill passive, int tier) => tier > 0 && tier <= PassiveTierCount(passive)
        ? _passiveLevels[PassiveNodeIndex(passive, tier)] : 0;

    public int PassiveRank(PlayerPassiveSkill passive)
    {
        int total = 0;
        for (int tier = 1, count = PassiveTierCount(passive); tier <= count; tier++)
            total += _passiveLevels[PassiveNodeIndex(passive, tier)];
        return total;
    }

    public bool CanUpgradePassive(PlayerPassiveSkill passive) => FirstUpgradeableTier(passive) != 0;

    internal bool CanUpgradePassiveNode(PlayerPassiveSkill passive, int tier) =>
        tier > 0 && tier <= PassiveTierCount(passive) && PassiveNodeLevel(passive, tier) < MaximumPassiveNodeLevel &&
        CanModify && (PracticeEnabled || Tokens > 0) && HasPassivePrerequisite(passive, tier) && (passive >= PlayerPassiveSkill.SpannerRepair ||
            _baseStats != null && _baseStats.IsConfigured &&
            (passive != PlayerPassiveSkill.CriticalChance || _baseStats.CanIncreaseCriticalChance));

    public bool TryUpgradePassive(PlayerPassiveSkill passive) => TryUpgradePassiveNode(passive, FirstUpgradeableTier(passive));

    private int FirstUpgradeableTier(PlayerPassiveSkill passive)
    {
        for (int tier = 1; tier <= PassiveTierCount(passive); tier++)
            if (CanUpgradePassiveNode(passive, tier)) return tier;
        return 0;
    }

    /// <summary>선택한 노드의 레벨을 한 번에 하나 올립니다.</summary>
    internal bool TryUpgradePassiveNode(PlayerPassiveSkill passive, int tier)
    {
        if (!TryApplyPassiveLevel(passive, tier)) return false;
        PublishInvestment((int)passive < BasicStatCount);
        return true;
    }

    // 연습장에서도 단계마다 선행 조건과 치명타 한도를 검사하되, 화면과 능력치는 마지막에 한 번만 갱신합니다.
    internal bool MaximizePracticePassive(PlayerPassiveSkill passive)
    {
        if (!PracticeEnabled) return false;
        bool changed = false;
        for (int tier = 1; tier <= PassiveTierCount(passive); tier++)
            while (TryApplyPassiveLevel(passive, tier)) changed = true;
        if (!changed) return false;
        Changed?.Invoke();
        return true;
    }

    private bool TryApplyPassiveLevel(PlayerPassiveSkill passive, int tier)
    {
        if (!CanUpgradePassiveNode(passive, tier)) return false;
        if (!PracticeEnabled) _tokens--;
        _passiveLevels[PassiveNodeIndex(passive, tier)]++;
        return true;
    }

    internal bool RefundPassive(PlayerPassiveSkill passive, bool all = false)
    {
        int rank = PassiveRank(passive);
        if (!CanModify || rank == 0 || !PracticeEnabled && passive == PlayerPassiveSkill.SpannerRepair &&
            (all || rank == 1) && PassiveRank(PlayerPassiveSkill.EmergencyRepair) > 0) return false;
        int amount = all ? rank : 1;
        int remaining = amount;
        for (int tier = PassiveTierCount(passive); tier > 0 && remaining > 0; tier--)
        {
            int index = PassiveNodeIndex(passive, tier);
            int refunded = Math.Min(_passiveLevels[index], remaining);
            _passiveLevels[index] -= refunded;
            remaining -= refunded;
        }
        if (!PracticeEnabled) _tokens += amount;
        if (all) Changed?.Invoke(); // 전체 초기화는 PlayerBaseStats에서 한 번만 저장합니다.
        else PublishInvestment((int)passive < BasicStatCount);
        return true;
    }

    internal void ResetPracticePassives()
    {
        if (!PracticeEnabled || !CanModify) return;
        Array.Clear(_passiveLevels, 0, _passiveLevels.Length);
        ResetCombatPassives();
        Changed?.Invoke();
    }
    public PlayerSkillId Candidate(int slot) => slot >= 0 && slot < _candidates.Length
        ? (_departureSkills != null ? (PlayerSkillId)_departureSkills.Candidates[slot] : _candidates[slot])
        : PlayerSkillId.None;
    public bool IsUnlocked(PlayerSkillId id) => IsKnown(id) && (_departureSkills != null
        ? _departureSkills.Level((int)id) > 0 : PracticeEnabled || (_unlocked & (1 << (int)id)) != 0);
    public bool Contains(PlayerSkillId id)
    {
        if (!IsKnown(id)) return false;
        for (int slot = 0; slot < _candidates.Length; slot++)
            if (Candidate(slot) == id) return true;
        return false;
    }

    internal static MatchSkillLoadout BuildDepartureLoadout(Snapshot saved, PlayerSkillId q, PlayerSkillId e)
    {
        var levels = new byte[SkillCount];
        var candidates = new byte[MatchSkillLoadout.CandidateCount];
        if (saved == null)
        {
            levels[(int)PlayerSkillId.Bomb] = 1;
            candidates[0] = (byte)PlayerSkillId.Bomb;
        }
        else
        {
            for (int i = 1; i < SkillCount; i++)
                if ((saved.Unlocked & (1 << i)) != 0) levels[i] = (byte)(1 + saved.Upgrades[i]);
            for (int slot = 0; slot < candidates.Length; slot++) candidates[slot] = (byte)saved.Candidates[slot];
        }
        return new MatchSkillLoadout(levels, candidates,
            Array.IndexOf(candidates, (byte)q) >= 0 ? (byte)q : (byte)0,
            Array.IndexOf(candidates, (byte)e) >= 0 ? (byte)e : (byte)0);
    }

    internal static bool IsValidDeparture(MatchSkillLoadout skills)
    {
        if (skills == null || skills.Levels.Count != SkillCount || skills.Level((int)PlayerSkillId.Bomb) == 0) return false;
        int unlocked = 0;
        for (int i = 1; i < SkillCount; i++)
        {
            int level = skills.Level(i);
            if (level > MaximumLevel) return false;
            if (level == 0) continue;
            unlocked |= 1 << i;
            if (i != (int)PlayerSkillId.Bomb && skills.Level((int)Prerequisite((PlayerSkillId)i)) == 0) return false;
        }
        return skills.Level((int)PlayerSkillId.OrbitalStrike) == 0 || HasWeaponUltimate(unlocked);
    }

    // 출격 정보는 이번 매치의 조회에만 사용하며 개인 성장이나 토큰 원본에 쓰지 않습니다.
    internal void ApplyDepartureLoadout(MatchSkillLoadout skills)
    {
        _departureSkills = skills;
        _controller?.OnCandidatesChanged();
        Changed?.Invoke();
    }
    public static bool IsKnown(PlayerSkillId id) => id >= PlayerSkillId.Bomb && id <= PlayerSkillId.OrbitalStrike;
    public static PlayerSkillId Prerequisite(PlayerSkillId id) => id switch
    {
        PlayerSkillId.DualWield or PlayerSkillId.PlayerTurret => PlayerSkillId.Bomb,
        PlayerSkillId.PrecisionShot or PlayerSkillId.FocusedBarrage or PlayerSkillId.CryoBurst => PlayerSkillId.DualWield,
        PlayerSkillId.Hologram or PlayerSkillId.OrbitalStrike => PlayerSkillId.DualWield,
        PlayerSkillId.AttackDrone or PlayerSkillId.EnergyBarrier => PlayerSkillId.PlayerTurret,
        PlayerSkillId.LureBeacon => PlayerSkillId.EnergyBarrier,
        PlayerSkillId.Portal => PlayerSkillId.LureBeacon,
        _ => PlayerSkillId.None
    };
    internal static PlayerPassiveSkill? WeaponTraitPrerequisite(PlayerSkillId skill) => skill switch
    {
        PlayerSkillId.FocusedBarrage => PlayerPassiveSkill.DefaultGunTrait,
        PlayerSkillId.PrecisionShot => PlayerPassiveSkill.SniperTrait,
        PlayerSkillId.CryoBurst => PlayerPassiveSkill.CryoTrait,
        _ => null
    };

    internal static PlayerSkillId ActivePrerequisite(PlayerPassiveSkill passive, int tier) => (passive, tier) switch
    {
        (PlayerPassiveSkill.ProjectionTime, _) => PlayerSkillId.Hologram,
        (PlayerPassiveSkill.LaserAmplifier, _) => PlayerSkillId.AttackDrone,
        (PlayerPassiveSkill.BlastRadius, _) => PlayerSkillId.OrbitalStrike,
        (PlayerPassiveSkill.Attack, > 1) => PlayerSkillId.DualWield,
        _ => PlayerSkillId.Bomb
    };

    internal static PlayerPassiveSkill? PassivePrerequisite(PlayerPassiveSkill passive) =>
        passive switch
        {
            PlayerPassiveSkill.EmergencyRepair => PlayerPassiveSkill.SpannerRepair,
            PlayerPassiveSkill.CryoShatter => PlayerPassiveSkill.CryoTrait,
            _ => null
        };

    internal static bool IsWeaponTrait(PlayerPassiveSkill passive) =>
        passive is PlayerPassiveSkill.DefaultGunTrait or PlayerPassiveSkill.CryoTrait or PlayerPassiveSkill.SniperTrait;

    // 총기 특성은 한 노드의 5개 누적 랭크입니다. 다음 랭크를 구매할 때만 플레이어 레벨을 검사합니다.
    internal static int WeaponRankRequiredLevel(PlayerPassiveSkill weapon, int rank) => (weapon, rank) switch
    {
        (PlayerPassiveSkill.DefaultGunTrait, 1) => 3,
        (PlayerPassiveSkill.DefaultGunTrait, 2) => 7,
        (PlayerPassiveSkill.DefaultGunTrait, 3) => 15,
        (PlayerPassiveSkill.DefaultGunTrait, 4) => 27,
        (PlayerPassiveSkill.DefaultGunTrait, 5) => 40,
        (PlayerPassiveSkill.CryoTrait, 1) => 5,
        (PlayerPassiveSkill.CryoTrait, 2) => 10,
        (PlayerPassiveSkill.CryoTrait, 3) => 18,
        (PlayerPassiveSkill.CryoTrait, 4) => 30,
        (PlayerPassiveSkill.CryoTrait, 5) => 45,
        (PlayerPassiveSkill.SniperTrait, 1) => 9,
        (PlayerPassiveSkill.SniperTrait, 2) => 12,
        (PlayerPassiveSkill.SniperTrait, 3) => 25,
        (PlayerPassiveSkill.SniperTrait, 4) => 35,
        (PlayerPassiveSkill.SniperTrait, 5) => 50,
        _ => throw new ArgumentOutOfRangeException(nameof(rank))
    };

    internal bool HasPassivePrerequisite(PlayerPassiveSkill passive, int tier)
    {
        if (tier > 1 && PassiveNodeLevel(passive, tier - 1) == 0) return false;
        if (PracticeEnabled) return true;
        if (IsWeaponTrait(passive))
        {
            int next = PassiveRank(passive) + 1;
            return next <= MaximumPassiveNodeLevel && PlayerLevel >= WeaponRankRequiredLevel(passive, next);
        }
        return MeetsPassivePrerequisite(passive, _unlocked, _passiveLevels, tier);
    }

    private static bool MeetsPassivePrerequisite(PlayerPassiveSkill passive, int unlocked, int[] levels, int tier)
    {
        // 저장 복원 중에는 경험치 적용 순서와 무관하게 이미 구매한 총기 특성을 유지합니다.
        if (IsWeaponTrait(passive)) return true;
        // 예전 저장에서 냉기 폭발을 해금한 플레이어는 이미 가진 파쇄 랭크를 이어갑니다.
        if (passive == PlayerPassiveSkill.CryoShatter && (unlocked & (1 << (int)PlayerSkillId.CryoBurst)) != 0) return true;
        return PassivePrerequisite(passive) is PlayerPassiveSkill required
            ? levels[PassiveNodeIndex(required, 1)] > 0
            : (unlocked & (1 << (int)ActivePrerequisite(passive, tier))) != 0;
    }

    public bool CanModify => _departureSkills == null && isActiveAndEnabled && Time.timeScale > 0 && _controller != null &&
        (_controls == null || !_controls.IsBlocked) &&
        (_controls == null || _controls.CanPrepare || _controls.IsInSpaceship) &&
        GetComponent<PlayerInfo>() is PlayerInfo health && !health.IsDestroyed && health.curHp > 0 &&
        (Unity.Netcode.NetworkManager.Singleton == null || !Unity.Netcode.NetworkManager.Singleton.IsListening ||
            Unity.Netcode.NetworkManager.Singleton.IsServer);
    internal bool AllowPracticeResearch { private get; set; }
    internal bool PracticeEnabled => AllowPracticeResearch && _controls != null && !_controls.HasMatchBinding &&
        (Unity.Netcode.NetworkManager.Singleton == null || !Unity.Netcode.NetworkManager.Singleton.IsListening);
    public bool CanChangeCandidates => CanModify && (PracticeEnabled || _controls != null && _controls.IsInSpaceship);
    private void Awake()
    { _experience = GetComponent<PlayerExperience>(); _baseStats = GetComponent<PlayerBaseStats>(); _controller = GetComponent<PlayerSkillController>(); _controls = GetComponent<PlayerControlState>(); }
    private void OnEnable()
    {
        if (_experience == null) return;
        _experience.LevelChanged += OnLevelChanged; _experience.Changed += QueueLevelRewards;
        if (_baseStats != null) { _baseStats.LevelRewardsClaimed += ReconcileLevelRewards; _baseStats.Changed += QueueLevelRewards; }
        ReconcileLevelRewards();
    }
    private void OnDisable()
    {
        ResetCombatPassives();
        if (_experience == null) return;
        _experience.LevelChanged -= OnLevelChanged; _experience.Changed -= QueueLevelRewards;
        if (_baseStats != null) { _baseStats.LevelRewardsClaimed -= ReconcileLevelRewards; _baseStats.Changed -= QueueLevelRewards; }
    }
    private void OnLevelChanged(int before, int after) => ReconcileLevelRewards();
    private void QueueLevelRewards() => _levelRewardsPending = true;
    // 복원은 LevelChanged를 발생시키지 않습니다. 같은 프레임의 Apply/Rollback이
    // 모두 끝난 실제 레벨을 정산해 중간 복원 상태에 토큰을 지급하지 않습니다.
    private void LateUpdate()
    {
        if (_levelRewardsPending) ReconcileLevelRewards();
        PruneCryoShatterMarks();
    }
    private void ReconcileLevelRewards()
    {
        _levelRewardsPending = false;
        if (_experience == null || _baseStats == null || (Unity.Netcode.NetworkManager.Singleton != null &&
            Unity.Netcode.NetworkManager.Singleton.IsListening && !Unity.Netcode.NetworkManager.Singleton.IsServer)) return;
        int after = _experience.Level;
        _rewardedLevel = Math.Max(_rewardedLevel, after);
        int amount = _rewardHistory.Grant(after, _baseStats.IsRewardClaimed, true, allSkillLevels: true);
        if (amount == 0) return;
        _tokens += amount; Changed?.Invoke();
    }
    // 기존 무기 궁극기 중 하나를 익히면 마지막 합류 지점이 열립니다.
    private static bool HasWeaponUltimate(int unlocked) =>
        (unlocked & ((1 << (int)PlayerSkillId.FocusedBarrage) | (1 << (int)PlayerSkillId.PrecisionShot) |
                     (1 << (int)PlayerSkillId.CryoBurst))) != 0;
    internal bool HasSkillPrerequisites(PlayerSkillId id) => IsUnlocked(Prerequisite(id)) &&
        (id != PlayerSkillId.OrbitalStrike || HasWeaponUltimate(_unlocked)) &&
        (WeaponTraitPrerequisite(id) is not PlayerPassiveSkill trait || PassiveRank(trait) > 0);

    // 이미 해금한 스킬은 유지하고, 신규 해금에만 도달 스테이지와 플레이어 레벨을 함께 적용합니다.
    public static (int Stage, int Level) UnlockRequirement(PlayerSkillId id) => id switch
    {
        PlayerSkillId.Bomb => (1, 1),
        PlayerSkillId.PlayerTurret => (1, 4),
        PlayerSkillId.DualWield => (2, 12),
        PlayerSkillId.EnergyBarrier => (2, 14),
        PlayerSkillId.LureBeacon => (3, 16),
        PlayerSkillId.AttackDrone => (3, 18),
        PlayerSkillId.Portal => (4, 21),
        PlayerSkillId.Hologram => (5, 25),
        PlayerSkillId.FocusedBarrage or PlayerSkillId.CryoBurst or PlayerSkillId.PrecisionShot => (6, 30),
        PlayerSkillId.OrbitalStrike => (8, 40),
        _ => throw new ArgumentOutOfRangeException(nameof(id))
    };

    internal int PlayerLevel => _experience.Level;
    internal int HighestStage => _experience.HighestStage;

    public bool MeetsUnlockProgress(PlayerSkillId id)
    {
        if (!IsKnown(id)) return false;
        if (IsUnlocked(id)) return true;
        var required = UnlockRequirement(id);
        return HighestStage >= required.Stage && PlayerLevel >= required.Level;
    }

    public bool CanUnlock(PlayerSkillId id) => CanModify && IsKnown(id) && !IsUnlocked(id) && Tokens > 0 &&
        MeetsUnlockProgress(id) &&
        HasSkillPrerequisites(id) && _controller.IsConfiguredSkill(id);
    public bool TryUnlock(PlayerSkillId id)
    {
        if (!CanUnlock(id)) return false;
        _tokens--;
        _unlocked |= 1 << (int)id;
        PublishInvestment();
        return true;
    }
    public bool TrySetCandidate(int slot, PlayerSkillId id)
    {
        if (!CanChangeCandidates || slot < 0 || slot >= 4 || !IsUnlocked(id) || !_controller.IsConfiguredSkill(id) || _candidates[slot] == id) return false;
        int previous = Array.IndexOf(_candidates, id);
        if (previous >= 0) _candidates[previous] = _candidates[slot];
        _candidates[slot] = id;
        _controller.OnCandidatesChanged();
        PublishInvestment();
        return true;
    }
    /// <summary>세션 전달과 체크포인트 저장·롤백에 쓸 연구 상태의 사본을 만듭니다.</summary>
    internal Snapshot Capture() => new(_tokens, _rewardedLevel, _unlocked, (PlayerSkillId[])_candidates.Clone(), _upgrades,
        legacyUnlocks: _legacyUnlocks, history: _rewardHistory, passiveLevels: _passiveLevels);

    /// <summary>Q/E만 저장한 v1 체크포인트에서 연구 상태를 구성합니다.</summary>
    /// <remarks>
    /// 장착 스킬과 선행 스킬은 무료 해금으로 기록하고, 기본 폭탄과 장착 스킬로 후보를 채웁니다.
    /// 현재 레벨과 보상 수령 기록을 기준으로 토큰을 산출합니다. 준비한 상태는 체크포인트 적용 단계에서 반영합니다.
    /// </remarks>
    internal Snapshot MigrateLegacyLoadout(PlayerSkillId q, PlayerSkillId e)
    {
        int unlocked = 1 << (int)PlayerSkillId.Bomb;
        var candidates = new[] { PlayerSkillId.Bomb, PlayerSkillId.None, PlayerSkillId.None, PlayerSkillId.None };
        int slot = 1;
        foreach (var selected in new[] { q, e })
        {
            if (selected == PlayerSkillId.None) continue;
            for (var id = selected; id != PlayerSkillId.None; id = Prerequisite(id)) unlocked |= 1 << (int)id;
            if (Array.IndexOf(candidates, selected) < 0) candidates[slot++] = selected;
        }
        int level = _experience != null ? _experience.Level : GetComponent<PlayerExperience>().Level;
        var history = new PlayerLevelTokenRewards.Ledger();
        return new Snapshot(0, level, unlocked, candidates, new int[SkillCount],
            legacyUnlocks: unlocked & ~(1 << (int)PlayerSkillId.Bomb), history: history);
    }
    internal bool HasPersonalResearch { get; private set; }

    // 개인 저장이 연결된 첫 월드에서만 예전 연구와 누락된 레벨 보상을 함께 확정합니다.
    internal void CommitImportedResearch()
    {
        if (HasPersonalResearch || PracticeEnabled || _baseStats == null || !_baseStats.HasGrowthSink) return;
        HasPersonalResearch = true;
        ReconcileLevelRewards();
        _baseStats.OnResearchInvestment(baseStat: true);
    }

    internal void RestorePersonalResearch(Snapshot state, bool hasPersonalResearch)
    {
        HasPersonalResearch = hasPersonalResearch;
        Restore(state);
        _controller?.OnCandidatesChanged();
    }

    internal void Restore(Snapshot state)
    {
        _tokens = state.Tokens; _rewardedLevel = state.RewardedLevel; _unlocked = state.Unlocked;
        _legacyUnlocks = state.LegacyUnlocks;
        _rewardHistory = state.History.Clone();
        Array.Copy(state.Candidates, _candidates, 4);
        Array.Copy(state.Upgrades, _upgrades, SkillCount);
        Array.Copy(state.PassiveLevels, _passiveLevels, PassiveNodeCount);
        QueueLevelRewards();
        Changed?.Invoke();
    }
    internal sealed class Snapshot
    {
        public readonly int Tokens, RewardedLevel, Unlocked, LegacyUnlocks;
        public readonly PlayerSkillId[] Candidates;
        public readonly int[] Upgrades;
        public readonly int[] PassiveLevels;
        public readonly PlayerLevelTokenRewards.Ledger History;
        public Snapshot(int tokens, int rewarded, int unlocked, PlayerSkillId[] candidates, int[] upgrades, bool legacy = false,
            int legacyUnlocks = 0, PlayerLevelTokenRewards.Ledger history = null, int[] passiveLevels = null)
        {
            int knownMask = (1 << SkillCount) - 2;
            int legacyMask = (1 << (int)PlayerSkillId.PlayerTurret) | (1 << (int)PlayerSkillId.EnergyBarrier) | (1 << (int)PlayerSkillId.LureBeacon);
            if (tokens < 0 || rewarded < 1 || rewarded > 1000 || (history == null && tokens > rewarded - (legacy ? 1 : 0)) ||
                (legacyUnlocks & ~legacyMask) != 0 || (legacyUnlocks & ~unlocked) != 0 ||
                (unlocked & ~knownMask) != 0 || (unlocked & (1 << (int)PlayerSkillId.Bomb)) == 0 || candidates == null || candidates.Length != 4 || upgrades == null || upgrades.Length != SkillCount || upgrades[0] != 0)
                throw new InvalidDataException("Invalid skill research state.");
            if ((unlocked & (1 << (int)PlayerSkillId.OrbitalStrike)) != 0 && !HasWeaponUltimate(unlocked))
                throw new InvalidDataException("Missing weapon ultimate.");
            int spent = 0;
            for (int i=2;i<SkillCount;i++)
                if ((unlocked & (1<<i)) != 0)
                {
                    var prerequisite = Prerequisite((PlayerSkillId)i);
                    if ((unlocked & (1 << (int)prerequisite)) == 0) throw new InvalidDataException("Missing skill prerequisite.");
                    if ((legacyUnlocks & (1 << i)) == 0) spent++;
                    else if (prerequisite != PlayerSkillId.Bomb && (legacyUnlocks & (1 << (int)prerequisite)) == 0)
                        throw new InvalidDataException("Missing legacy skill prerequisite.");
                }
            for(int i=1;i<SkillCount;i++)
            {
                if (upgrades[i] < 0 || upgrades[i] >= MaximumLevel || upgrades[i] > 0 && (unlocked & (1<<i)) == 0)
                    throw new InvalidDataException("Invalid skill upgrade level.");
                spent += upgrades[i];
            }
            passiveLevels ??= new int[PassiveNodeCount];
            if (passiveLevels.Length != PassiveNodeCount) throw new InvalidDataException("Invalid passive skill node count.");
            for (int i = 0; i < PassiveCount; i++)
            {
                var passive = (PlayerPassiveSkill)i;
                if (passiveLevels[i] > 0 && !MeetsPassivePrerequisite(passive, unlocked, passiveLevels, 1))
                    throw new InvalidDataException("Missing passive skill prerequisite.");
                int previous = 1;
                int storedTiers = i < StoredRepeatedCount ? RepeatedPassiveTierCount : 1;
                for (int tier = 1; tier <= storedTiers; tier++)
                {
                    int level = passiveLevels[PassiveNodeIndex(passive, tier)];
                    if (level < 0 || level > MaximumPassiveNodeLevel || level > 0 && previous == 0)
                        throw new InvalidDataException("Invalid passive skill node level.");
                    spent += level;
                    previous = level;
                }
            }
            if ((long)tokens + spent != (history != null ? history.Total : rewarded - (legacy ? 1 : 0)))
                throw new InvalidDataException("Invalid skill token accounting.");
            int seen = 0;
            foreach (var id in candidates)
            {
                if (id == PlayerSkillId.None) continue;
                if (!IsKnown(id) || (unlocked & (1 << (int)id)) == 0 || (seen & (1 << (int)id)) != 0)
                    throw new InvalidDataException("Invalid skill candidates.");
                seen |= 1 << (int)id;
            }
            Tokens=tokens+(legacy ? 1 : 0); RewardedLevel=rewarded; Unlocked=unlocked; LegacyUnlocks=legacyUnlocks; Candidates=(PlayerSkillId[])candidates.Clone();
            History = history?.Clone() ?? PlayerLevelTokenRewards.Ledger.Legacy(rewarded, rewarded);
            Upgrades=(int[])upgrades.Clone();
            PassiveLevels = (int[])passiveLevels.Clone();
            // 기존 투자 합계를 검증한 뒤 전투 특성만 합칩니다. 5레벨을 넘긴 만큼 한 번만 돌려줍니다.
            for (int i = BasicStatCount; i < StoredRepeatedCount; i++)
            {
                int rank = PassiveLevels[i];
                for (int tier = 2; tier <= RepeatedPassiveTierCount; tier++)
                {
                    int index = PassiveNodeIndex((PlayerPassiveSkill)i, tier);
                    rank += PassiveLevels[index];
                    PassiveLevels[index] = 0;
                }
                PassiveLevels[i] = Math.Min(rank, MaximumPassiveNodeLevel);
                Tokens += rank - PassiveLevels[i];
            }
        }
        public void Write(BinaryWriter writer)
        {
            writer.Write(Tokens); writer.Write(RewardedLevel); writer.Write(Unlocked);
            foreach (var id in Candidates) writer.Write((int)id);
            foreach (int rank in Upgrades) writer.Write(rank);
            writer.Write(LegacyUnlocks); History.Write(writer);
            foreach (int level in PassiveLevels) writer.Write(level);
        }
        public static Snapshot Read(BinaryReader reader, PlayerSkillId lastStoredSkill, bool legacy, bool hasLegacyUnlocks,
            bool hasClaimHistory, int version)
        {
            int tokens = reader.ReadInt32(), rewarded = reader.ReadInt32(), unlocked = reader.ReadInt32();
            var candidates = new[]{(PlayerSkillId)reader.ReadInt32(),(PlayerSkillId)reader.ReadInt32(),(PlayerSkillId)reader.ReadInt32(),(PlayerSkillId)reader.ReadInt32()};
            var upgrades = new int[SkillCount];
            int storedSkillCount = (int)lastStoredSkill + 1;
            if ((unlocked >> storedSkillCount) != 0 || Array.Exists(candidates, id => id > lastStoredSkill))
                throw new InvalidDataException("Unknown legacy skill.");
            for (int i = 0; i < storedSkillCount; i++) upgrades[i] = reader.ReadInt32();
            int legacyUnlocks = hasLegacyUnlocks ? reader.ReadInt32() : 0;
            var history = hasClaimHistory ? PlayerLevelTokenRewards.Ledger.Read(reader, rewarded, true, version >= 10) : null;
            var passiveLevels = new int[PassiveNodeCount];
            int storedPassiveCount = version switch
            {
                >= SupportSaveVersion => PassiveNodeCount,
                PassiveNodeSaveVersion => LegacyPassiveCount + (RepeatedPassiveTierCount - 1) * StoredRepeatedCount,
                >= 12 => LegacyPassiveCount,
                11 => StoredRepeatedCount,
                10 => OriginalPassiveCount,
                _ => 0
            };
            for (int i = 0; i < storedPassiveCount; i++)
            {
                int value = reader.ReadInt32();
                // v14의 반복 노드는 새 패시브 세 칸만큼 뒤로 옮깁니다.
                if (version == PassiveNodeSaveVersion && i >= LegacyPassiveCount)
                    passiveLevels[i + PassiveCount - LegacyPassiveCount] = value;
                else if (version >= PassiveNodeSaveVersion) passiveLevels[i] = value;
                else ReadLegacyPassiveRank(passiveLevels, (PlayerPassiveSkill)i, value, version);
            }
            // 이전 지급 구간과 개별 지급 레벨을 그대로 두고 아직 받지 않은 레벨만 정산합니다.
            return new Snapshot(tokens, rewarded, unlocked, candidates, upgrades, legacy, legacyUnlocks, history, passiveLevels);
        }

        private static void ReadLegacyPassiveRank(int[] levels, PlayerPassiveSkill passive, int rank, int version)
        {
            int tiers = PassiveTierCount(passive);
            int oldLimit = version >= 13 ? MaximumPassiveNodeLevel :
                (int)passive < StoredRepeatedCount ? RepeatedPassiveTierCount : 1;
            if (rank < 0 || rank > oldLimit)
                throw new InvalidDataException("Invalid legacy passive skill rank.");
            // 이전에 구매한 노드는 각각 1레벨로 열고 남은 랭크는 마지막 노드에 합칩니다.
            for (int tier = 1; tier <= tiers && rank > 0; tier++)
            {
                int level = tier == tiers ? rank : 1;
                levels[PassiveNodeIndex(passive, tier)] = level;
                rank -= level;
            }
        }
    }
}
