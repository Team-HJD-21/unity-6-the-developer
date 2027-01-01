using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Contracts
{
    /// <summary>Player가 개인 저장에서 출격 정보를 읽고 게스트 캐릭터에 적용합니다.</summary>
    public interface IMatchSkillLoadout
    {
        MatchSkillLoadout ReadForDeparture(CheckpointData growth, ICheckpointPayloadCodec codec, PlayerId localPlayer, IInputBlocker input);
        bool IsValidForDeparture(MatchSkillLoadout skills);
        void ApplyForMatch(MatchSkillLoadout skills);
    }
}
