using System.Collections.Generic;
using System.IO;
using System.Reflection;
using NUnit.Framework;

public sealed class PlayerLevelTokenRewardsTests
{
    [TestCase(1, false, false)] [TestCase(2, true, false)] [TestCase(4, true, false)] [TestCase(5, true, true)]
    [TestCase(10, true, true)] [TestCase(15, true, false)] [TestCase(20, true, true)]
    [TestCase(25, true, true)] [TestCase(35, true, false)] [TestCase(95, true, false)]
    [TestCase(100, true, true)] [TestCase(105, true, true)] [TestCase(115, true, false)]
    public void SkillTokensStartAtLevelTwoWhileWeaponTokensUseMilestones(int level, bool skill, bool weapon)
    {
        Assert.That(PlayerLevelTokenRewards.HasSkill(level), Is.EqualTo(skill));
        Assert.That(PlayerLevelTokenRewards.HasWeapon(level), Is.EqualTo(weapon));
    }
    [Test]
    public void OutOfOrderClaimsCannotDuplicateOrSkipWeaponTokens()
    {
        var state = new PlayerArmoryState(); var claimed = new HashSet<int>();
        Assert.That(state.GrantClaimedRewards(20, claimed.Contains), Is.False);
        foreach (int level in new[] {20, 5, 10})
        { claimed.Add(level); Assert.That(state.GrantClaimedRewards(20, claimed.Contains), Is.True); }
        Assert.That(state.Tokens, Is.EqualTo(3));
        Assert.That(state.GrantClaimedRewards(20, claimed.Contains), Is.False);
        claimed.Add(15); Assert.That(state.GrantClaimedRewards(20, claimed.Contains), Is.False);
        Assert.That(state.Upgrade(WeaponType.Spanner), Is.True);
        Assert.That(state.Upgrade(WeaponType.Spanner), Is.True);
        Assert.That(state.Upgrade(WeaponType.Spanner), Is.False);
        Assert.That(state.Level(WeaponType.Spanner), Is.EqualTo(3));
        Assert.That(state.Tokens, Is.EqualTo(1));
        Assert.That(state.Equip(0, WeaponType.Spanner), Is.False);
    }
    [Test]
    public void ClaimHistoryAndSpannerLevelRoundTripWithoutRefundingSpentTokens()
    {
        var state = new PlayerArmoryState(); state.GrantClaimedRewards(20, _ => true); state.Upgrade(WeaponType.Spanner);
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
            typeof(PlayerArmoryState).GetMethod("Write", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(state, new object[]{writer});
        stream.Position = 0; using var reader = new BinaryReader(stream);
        var restored = Read(reader, true);
        Assert.That(restored.Level(WeaponType.Spanner), Is.EqualTo(2));
        Assert.That(restored.Tokens, Is.EqualTo(2));
        Assert.That(restored.GrantClaimedRewards(20, _ => true), Is.False);
    }
    [Test]
    public void OldArmoryKeepsBalanceAndOnlyPaysUncreditedFutureMilestones()
    {
        using var stream = new MemoryStream();
        using (var writer = new BinaryWriter(stream, System.Text.Encoding.UTF8, true))
        { writer.Write(0); writer.Write(1); writer.Write(10); writer.Write(9); writer.Write(2); writer.Write(1); writer.Write(1); }
        stream.Position = 0; using var reader = new BinaryReader(stream);
        var restored = Read(reader, false);
        Assert.That(restored.Tokens, Is.EqualTo(9));
        Assert.That(restored.Level(WeaponType.DefaultGun), Is.EqualTo(2));
        Assert.That(restored.Level(WeaponType.Spanner), Is.EqualTo(1));
        Assert.That(restored.GrantClaimedRewards(20, level => level == 5 || level == 20), Is.True);
        Assert.That(restored.Tokens, Is.EqualTo(10));
        Assert.That(restored.GrantClaimedRewards(20, level => level == 5 || level == 20), Is.False);
    }
    private static PlayerArmoryState Read(BinaryReader reader, bool current) => (PlayerArmoryState)
        typeof(PlayerArmoryState).GetMethod("Read", BindingFlags.Static | BindingFlags.NonPublic)
            .Invoke(null, new object[]{reader, 1, false, current});
}
