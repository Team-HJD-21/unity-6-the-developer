using System;
using System.IO;
using UnityEngine;

/// <summary>현재 PlayerExperience 수명의 임시 해금 재화와 하단 후보 네 칸을 소유합니다.</summary>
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
    private const int SkillCount = (int)PlayerSkillId.PrecisionShot + 1;
    private readonly int[] _upgrades = new int[SkillCount];
    public const int MaximumLevel = 3;
    public static float MultiplierAtLevel(int level) => 1f + .15f * Mathf.Clamp(level - 1, 0, MaximumLevel - 1);
    public int Level(PlayerSkillId id) => IsUnlocked(id) ? 1 + _upgrades[(int)id] : 0;
    public float Multiplier(PlayerSkillId id) => MultiplierAtLevel(Level(id));
    public bool CanUpgrade(PlayerSkillId id) => CanModify && IsUnlocked(id) && Level(id) < MaximumLevel && Tokens > 0 && _controller.IsConfiguredSkill(id);
    public bool TryUpgrade(PlayerSkillId id)
    { if (!CanUpgrade(id)) return false; _tokens--; _upgrades[(int)id]++; Changed?.Invoke(); return true; }
    public event Action Changed;
    public int Tokens => Math.Max(0, _tokens - _campaignTokenSpent);
    public PlayerSkillId Candidate(int slot) => slot >= 0 && slot < 4 ? _candidates[slot] : PlayerSkillId.None;
    public bool IsUnlocked(PlayerSkillId id) => IsKnown(id) && (_unlocked & (1 << (int)id)) != 0;
    public bool Contains(PlayerSkillId id) => id != PlayerSkillId.None && Array.IndexOf(_candidates, id) >= 0;
    public static bool IsKnown(PlayerSkillId id) => id >= PlayerSkillId.Bomb && id <= PlayerSkillId.PrecisionShot;
    public static PlayerSkillId Prerequisite(PlayerSkillId id) => id switch
    {
        PlayerSkillId.DualWield or PlayerSkillId.PlayerTurret => PlayerSkillId.Bomb,
        PlayerSkillId.PrecisionShot => PlayerSkillId.DualWield,
        PlayerSkillId.EnergyBarrier => PlayerSkillId.PlayerTurret,
        PlayerSkillId.LureBeacon => PlayerSkillId.EnergyBarrier,
        PlayerSkillId.Portal => PlayerSkillId.LureBeacon,
        _ => PlayerSkillId.None
    };
    public bool CanModify => isActiveAndEnabled && Time.timeScale > 0 && _controller != null &&
        (_controls == null || !_controls.IsBlocked) &&
        (_controls == null || _controls.CanPrepare || _controls.IsInSpaceship) &&
        GetComponent<PlayerInfo>() is PlayerInfo health && !health.IsDestroyed && health.curHp > 0 &&
        (Unity.Netcode.NetworkManager.Singleton == null || !Unity.Netcode.NetworkManager.Singleton.IsListening ||
            Unity.Netcode.NetworkManager.Singleton.IsServer);
    public bool CanChangeCandidates => CanModify && _controls != null && _controls.IsInSpaceship;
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
        if (_campaignPanel != null) _campaignPanel.Close();
        ReleaseCampaignInput();
        if (_experience == null) return;
        _experience.LevelChanged -= OnLevelChanged; _experience.Changed -= QueueLevelRewards;
        if (_baseStats != null) { _baseStats.LevelRewardsClaimed -= ReconcileLevelRewards; _baseStats.Changed -= QueueLevelRewards; }
    }
    private void OnLevelChanged(int before, int after) => ReconcileLevelRewards();
    private void QueueLevelRewards() => _levelRewardsPending = true;
    // 복원은 LevelChanged를 발생시키지 않습니다. 같은 프레임의 Apply/Rollback이
    // 모두 끝난 실제 레벨을 정산해 중간 복원 상태에 토큰을 지급하지 않습니다.
    private void LateUpdate() { if (_levelRewardsPending) ReconcileLevelRewards(); }
    private void ReconcileLevelRewards()
    {
        _levelRewardsPending = false;
        if (_experience == null || _baseStats == null || (Unity.Netcode.NetworkManager.Singleton != null &&
            Unity.Netcode.NetworkManager.Singleton.IsListening && !Unity.Netcode.NetworkManager.Singleton.IsServer)) return;
        int after = _experience.Level;
        _rewardedLevel = Math.Max(_rewardedLevel, after);
        int amount = _rewardHistory.Grant(after, _baseStats.IsRewardClaimed, true);
        if (amount == 0) return;
        _tokens += amount; Changed?.Invoke();
    }
    public bool CanUnlock(PlayerSkillId id) => CanModify && IsKnown(id) && !IsUnlocked(id) && Tokens > 0 &&
        IsUnlocked(Prerequisite(id)) && _controller.IsConfiguredSkill(id);
    public bool TryUnlock(PlayerSkillId id)
    {
        if (!CanUnlock(id)) return false;
        _tokens--; _unlocked |= 1 << (int)id; Changed?.Invoke(); return true;
    }
    public bool TrySetCandidate(int slot, PlayerSkillId id)
    {
        if (!CanChangeCandidates || slot < 0 || slot >= 4 || !IsUnlocked(id) || !_controller.IsConfiguredSkill(id) || _candidates[slot] == id) return false;
        int previous = Array.IndexOf(_candidates, id);
        if (previous >= 0) _candidates[previous] = _candidates[slot];
        _candidates[slot] = id;
        _controller.OnCandidatesChanged(); Changed?.Invoke(); return true;
    }
    /// <summary>세션 전달과 체크포인트 저장·롤백에 쓸 연구 상태의 사본을 만듭니다.</summary>
    internal Snapshot Capture() => new(_tokens, _rewardedLevel, _unlocked, (PlayerSkillId[])_candidates.Clone(), _upgrades,
        legacyUnlocks: _legacyUnlocks, history: _rewardHistory);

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
        int tokens = history.Grant(level, claimed => _baseStats != null && _baseStats.IsRewardClaimed(claimed), true);
        return new Snapshot(tokens, level, unlocked, candidates, new int[SkillCount],
            legacyUnlocks: unlocked & ~(1 << (int)PlayerSkillId.Bomb), history: history);
    }
    internal void Restore(Snapshot state)
    {
        _tokens = state.Tokens; _rewardedLevel = state.RewardedLevel; _unlocked = state.Unlocked;
        _legacyUnlocks = state.LegacyUnlocks;
        _rewardHistory = state.History.Clone();
        Array.Copy(state.Candidates, _candidates, 4);
        Array.Copy(state.Upgrades, _upgrades, SkillCount);
        QueueLevelRewards();
        Changed?.Invoke();
    }
    internal sealed class Snapshot
    {
        public readonly int Tokens, RewardedLevel, Unlocked, LegacyUnlocks;
        public readonly PlayerSkillId[] Candidates;
        public readonly int[] Upgrades;
        public readonly PlayerLevelTokenRewards.Ledger History;
        public Snapshot(int tokens, int rewarded, int unlocked, PlayerSkillId[] candidates, int[] upgrades, bool legacy = false,
            int legacyUnlocks = 0, PlayerLevelTokenRewards.Ledger history = null)
        {
            int knownMask = (1 << SkillCount) - 2;
            int legacyMask = (1 << (int)PlayerSkillId.PlayerTurret) | (1 << (int)PlayerSkillId.EnergyBarrier) | (1 << (int)PlayerSkillId.LureBeacon);
            if (tokens < 0 || rewarded < 1 || rewarded > 1000 || (history == null && tokens > rewarded - (legacy ? 1 : 0)) ||
                (legacyUnlocks & ~legacyMask) != 0 || (legacyUnlocks & ~unlocked) != 0 ||
                (unlocked & ~knownMask) != 0 || (unlocked & (1 << (int)PlayerSkillId.Bomb)) == 0 || candidates == null || candidates.Length != 4 || upgrades == null || upgrades.Length != SkillCount || upgrades[0] != 0)
                throw new InvalidDataException("Invalid skill research state.");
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
        }
        public void Write(BinaryWriter writer)
        { writer.Write(Tokens); writer.Write(RewardedLevel); writer.Write(Unlocked); foreach(var id in Candidates)writer.Write((int)id); foreach(var value in Upgrades)writer.Write(value); writer.Write(LegacyUnlocks); History.Write(writer); }
        public static Snapshot Read(BinaryReader reader, bool legacy = false, bool hasLegacyUnlocks = false, bool hasClaimHistory = false, bool hasPrecisionShot = false)
        {
            int tokens = reader.ReadInt32(), rewarded = reader.ReadInt32(), unlocked = reader.ReadInt32();
            var candidates = new[]{(PlayerSkillId)reader.ReadInt32(),(PlayerSkillId)reader.ReadInt32(),(PlayerSkillId)reader.ReadInt32(),(PlayerSkillId)reader.ReadInt32()};
            var upgrades = new int[SkillCount];
            int storedSkillCount = hasPrecisionShot ? SkillCount : (int)PlayerSkillId.DualWield + 1;
            if (!hasPrecisionShot && ((unlocked & (1 << (int)PlayerSkillId.PrecisionShot)) != 0 ||
                Array.IndexOf(candidates, PlayerSkillId.PrecisionShot) >= 0)) throw new InvalidDataException("Unknown legacy skill.");
            for (int i = 0; i < storedSkillCount; i++) upgrades[i] = reader.ReadInt32();
            int legacyUnlocks = hasLegacyUnlocks ? reader.ReadInt32() : 0;
            return new Snapshot(tokens, rewarded, unlocked, candidates, upgrades, legacy, legacyUnlocks,
                hasClaimHistory ? PlayerLevelTokenRewards.Ledger.Read(reader, rewarded, true) : null);
        }
    }
}
