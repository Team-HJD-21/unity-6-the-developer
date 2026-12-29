using System;
using System.IO;

/// <summary>플레이 세션에서 이어지는 무기 레벨·장착·레벨 보상입니다. 디스크/백엔드 저장은 하지 않습니다.</summary>
public sealed class PlayerArmoryState
{
    // 체크포인트에는 기본총, 냉각 스프레이, 스나이퍼, 스패너 순서로 저장합니다.
    private readonly int[] _weaponUpgradeLevels = { 1, 1, 1, 1 };
    private PlayerLevelTokenRewards.Ledger _rewards = new();
    public WeaponType First { get; private set; } = WeaponType.DefaultGun;
    public WeaponType Second { get; private set; } = WeaponType.CryoBlaster;
    public int RewardedLevel { get; private set; }
    public int Tokens { get; private set; }
    public static bool IsGun(WeaponType weapon) => weapon == WeaponType.DefaultGun || weapon == WeaponType.CryoBlaster || weapon == WeaponType.Sniper;
    public static bool IsUpgradeable(WeaponType weapon) => IsGun(weapon) || weapon == WeaponType.Spanner;
    private static int Index(WeaponType weapon) => weapon == WeaponType.Spanner ? 3 : weapon == WeaponType.Sniper ? 2 : (int)weapon;
    public int Level(WeaponType weapon) => IsUpgradeable(weapon) ? _weaponUpgradeLevels[Index(weapon)] : 1;
    public bool IsEquipped(WeaponType weapon) => weapon == WeaponType.Spanner || weapon == First || weapon == Second;
    public bool Equip(int slot, WeaponType weapon)
    {
        if ((slot != 0 && slot != 1) || !IsGun(weapon)) return false;
        if ((slot == 0 ? First : Second) == weapon) return true;
        // 이미 다른 슬롯에 장착한 무기는 두 슬롯을 교환합니다.
        if (slot == 0) { if (Second == weapon) Second = First; First = weapon; }
        else { if (First == weapon) First = Second; Second = weapon; }
        return true;
    }
    public bool GrantClaimedRewards(int achievedLevel, Func<int, bool> claimed)
    {
        if (achievedLevel < 1 || achievedLevel > 1000 || claimed == null) return false;
        RewardedLevel = Math.Max(RewardedLevel, achievedLevel);
        int amount = _rewards.Grant(achievedLevel, claimed, false);
        Tokens = checked(Tokens + amount);
        return amount > 0;
    }
    public bool CanUpgrade(WeaponType weapon) => IsUpgradeable(weapon) && Tokens > 0 && Level(weapon) < PlayerArmorySettings.MaximumLevel;
    public bool Upgrade(WeaponType weapon)
    {
        if (!CanUpgrade(weapon)) return false;
        if (!UpgradeForPractice(weapon)) return false;
        Tokens--;
        return true;
    }
    internal bool UpgradeForPractice(WeaponType weapon)
    {
        if (!IsUpgradeable(weapon) || Level(weapon) >= PlayerArmorySettings.MaximumLevel) return false;
        _weaponUpgradeLevels[Index(weapon)]++;
        return true;
    }
    internal void Write(BinaryWriter writer)
    {
        writer.Write((int)First); writer.Write((int)Second); writer.Write(RewardedLevel); writer.Write(Tokens);
        foreach (int level in _weaponUpgradeLevels) writer.Write(level);
        _rewards.Write(writer);
    }
    internal PlayerArmoryState Clone()
    {
        var copy = new PlayerArmoryState { First = First, Second = Second, RewardedLevel = RewardedLevel, Tokens = Tokens };
        Array.Copy(_weaponUpgradeLevels, copy._weaponUpgradeLevels, _weaponUpgradeLevels.Length); copy._rewards = _rewards.Clone(); return copy;
    }
    internal static PlayerArmoryState Read(BinaryReader reader, int tokensPerLevel, bool legacy = false, bool hasClaimHistory = true)
    {
        var state = new PlayerArmoryState { First = (WeaponType)reader.ReadInt32(), Second = (WeaponType)reader.ReadInt32(),
            RewardedLevel = reader.ReadInt32(), Tokens = reader.ReadInt32() };
        int spent = 0;
        for (int i = 0; i < (hasClaimHistory ? 4 : 3); i++)
        {
            int level = reader.ReadInt32();
            if (level < 1 || level > PlayerArmorySettings.MaximumLevel) throw new InvalidDataException("Invalid weapon level.");
            state._weaponUpgradeLevels[i] = level; spent += level - 1;
        }
        if (!IsGun(state.First) || !IsGun(state.Second) || state.First == state.Second || state.RewardedLevel < 1 || state.RewardedLevel > 1000 ||
            tokensPerLevel < 1 || tokensPerLevel > 100 || state.Tokens < 0 ||
            (!hasClaimHistory && (long)state.Tokens + spent != (state.RewardedLevel - (legacy ? 1 : 0)) * tokensPerLevel))
            throw new InvalidDataException("Invalid armory loadout or token accounting.");
        if (legacy) state.Tokens += tokensPerLevel;
        state._rewards = hasClaimHistory ? PlayerLevelTokenRewards.Ledger.Read(reader, state.RewardedLevel, false)
            : PlayerLevelTokenRewards.Ledger.Legacy(state.RewardedLevel, state.RewardedLevel * tokensPerLevel);
        if ((long)state.Tokens + spent != state._rewards.Total) throw new InvalidDataException("Invalid claimed weapon token accounting.");
        return state;
    }
}
