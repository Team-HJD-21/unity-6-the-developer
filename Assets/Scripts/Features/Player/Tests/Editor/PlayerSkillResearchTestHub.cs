using System;
using System.Reflection;

/// <summary>독립 전투 fixture의 후보 준비만 우주선 위치에서 수행하고 기존 위치를 복구합니다.</summary>
internal sealed class PlayerSkillResearchTestHub : IDisposable
{
    private static readonly FieldInfo Hub = typeof(PlayerControlState).GetField("_hubOnly", BindingFlags.Instance | BindingFlags.NonPublic);
    private PlayerControlState _controls;
    private readonly bool _previous;
    public PlayerSkillResearchTestHub(PlayerSkillResearch research)
    {
        _controls = research.GetComponent<PlayerControlState>();
        _previous = (bool)Hub.GetValue(_controls);
        Hub.SetValue(_controls, true);
    }
    public static bool Assign(PlayerSkillResearch research, int slot, PlayerSkillId skill)
    {
        using var hub = new PlayerSkillResearchTestHub(research);
        return research.TrySetCandidate(slot, skill);
    }
    // 전투 시험은 진도와 보상 수령을 분리해 필요한 토큰만 수령합니다.
    public static void Reach(PlayerSkillResearch research, int stage, int level)
    {
        var xp = research.GetComponent<PlayerExperience>();
        xp.RecordStageEntry($"Assets/Scenes/Gameplay/Stage_{stage}.unity");
        if (xp.Level < level)
            NUnit.Framework.Assert.That(xp.AddExperience((int)xp.RemainingToLevel(level)), NUnit.Framework.Is.True);
    }
    public static void GrantCombatTokens(PlayerSkillResearch research, int count)
    {
        Reach(research, 8, 40);
        GrantTokens(research, count);
    }
    public static void GrantTokens(PlayerSkillResearch research, int count)
    {
        var xp = research.GetComponent<PlayerExperience>(); var stats = research.GetComponent<PlayerBaseStats>();
        int target = research.Tokens + count;
        for (int level = 2; research.Tokens < target && level <= xp.MaximumLevel; level++)
        {
            if (level > xp.Level)
                NUnit.Framework.Assert.That(xp.AddExperience((int)xp.RemainingToNextLevel), NUnit.Framework.Is.True);
            if (!stats.IsRewardClaimed(level))
                NUnit.Framework.Assert.That(stats.TryClaimReward(level), NUnit.Framework.Is.True);
        }
        NUnit.Framework.Assert.That(research.Tokens, NUnit.Framework.Is.EqualTo(target), "수령한 레벨마다 스킬 토큰을 한 개 지급합니다.");
    }
    public void Dispose()
    {
        if (_controls == null) return;
        Hub.SetValue(_controls, _previous); _controls = null;
    }
}
