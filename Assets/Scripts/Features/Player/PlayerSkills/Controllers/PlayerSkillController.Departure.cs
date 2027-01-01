using System.IO;
using System.Linq;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;

public sealed partial class PlayerSkillController : IMatchSkillLoadout
{
    /// <summary>개인 저장에서 이번 매치에 필요한 액티브 스킬 정보만 읽습니다.</summary>
    MatchSkillLoadout IMatchSkillLoadout.ReadForDeparture(CheckpointData growth, ICheckpointPayloadCodec codec,
        PlayerId localPlayer, IInputBlocker input)
    {
        SessionStates.TryGetValue(input, out var session);
        var section = growth?.Sections.SingleOrDefault(item => item.Key == "base-stats");
        var saved = section != null
            ? GetComponent<PlayerBaseStats>().ReadDepartureResearch(section, codec, localPlayer)
            : null;
        // 해금·강화는 출격 계정에서만 가져오고, 세션은 현재 후보와 대조할 Q/E만 제공합니다.
        return PlayerSkillResearch.BuildDepartureLoadout(saved,
            session?.Q ?? PlayerSkillId.None, session?.E ?? PlayerSkillId.None);
    }

    bool IMatchSkillLoadout.IsValidForDeparture(MatchSkillLoadout skills) => PlayerSkillResearch.IsValidDeparture(skills);

    void IMatchSkillLoadout.ApplyForMatch(MatchSkillLoadout skills)
    {
        if (!PlayerSkillResearch.IsValidDeparture(skills) || Research == null)
            throw new InvalidDataException("게스트 출격 스킬 구성이 올바르지 않습니다.");
        Research.ApplyDepartureLoadout(skills);
        Loadout.Restore((PlayerSkillId)skills.Q, (PlayerSkillId)skills.E);
    }
}
