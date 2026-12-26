namespace TeamHJD.Game.Enemy.Contracts
{
    /// <summary>Host에서 확정한 영역 감속과 적중 속박을 받는다.</summary>
    public interface IMovementEffectReceiver
    {
        /// <summary>같은 Host 런타임의 출처 ID는 기존 영역 감속을 갱신한다. 배율 0.85는 15% 감속이다.</summary>
        void SetAreaSlow(int sourceId, float speedMultiplier);

        /// <summary>사망·전장 이탈 중에도 지정한 출처의 감속을 제거한다. 중복 해제를 허용한다.</summary>
        void ClearAreaSlow(int sourceId);

        /// <summary>필드 시각 기준으로 속박을 적용하고, 종료 뒤 재속박 면역을 시작한다.</summary>
        /// <returns>실제로 속박을 적용했으면 true. 이미 속박 중이거나 면역이면 false.</returns>
        bool TryApplyRoot(float durationSeconds, float immunityAfterRootSeconds);
    }
}
