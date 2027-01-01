namespace TeamHJD.Game.Contracts
{
    /// <summary>이동이 확정된 참가자의 설치형 터렛을 남은 체력 그대로 원래 슬롯에 돌려보냅니다.</summary>
    public interface IPlayerTurretRecall
    {
        void RecallForSceneTravel();
    }
}
