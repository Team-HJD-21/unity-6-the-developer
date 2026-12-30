namespace TeamHJD.Game.Enemy.Contracts
{
    /// <summary>
    /// 일반 투사체의 시간제 감속과 함께 Host가 확정한 영역 감속과 적중 속박을 받습니다.
    /// 일반 메이지와 중간보스가 같은 컴포넌트에 효과를 전달하도록 시간제 감속 계약을 상속합니다.
    /// </summary>
    public interface IMovementEffectReceiver : ISlowEffectReceiver
    {
        /// <summary>같은 Host 런타임의 출처 ID는 기존 영역 감속을 갱신합니다. 배율 0.85는 15% 감속입니다.</summary>
        void SetAreaSlow(int sourceId, float speedMultiplier);

        /// <summary>사망·전장 이탈 중에도 지정한 출처의 감속을 제거합니다. 중복 해제를 허용합니다.</summary>
        void ClearAreaSlow(int sourceId);

        /// <summary>필드 시각 기준으로 속박을 적용하고, 종료 뒤 재속박 면역을 시작합니다.</summary>
        /// <returns>실제로 속박을 적용했으면 true. 이미 속박 중이거나 면역이면 false를 반환합니다.</returns>
        bool TryApplyRoot(float durationSeconds, float immunityAfterRootSeconds);
    }
}
