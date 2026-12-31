namespace TeamHJD.Game.Domain
{
    /// <summary>같은 체크포인트를 불러올 때 호출자가 선택하는 복원 목적입니다. 저장할 항목은 변경하지 않습니다.</summary>
    public enum CheckpointRestoreMode
    {
        /// <summary>일반 이어하기에서 저장 당시의 날씨를 포함한 전장 상태를 복원합니다.</summary>
        Resume,

        /// <summary>사망 후 안전장치로 복귀할 때 저장 당시의 날씨를 적용하지 않습니다.</summary>
        SafetyRecovery
    }
}
