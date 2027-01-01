// 공용 시계를 되돌리면 모든 기존 예약이 취소됩니다. 현재 상태를 유지하는 전장 항목도 남은 시간은 다시 예약해야 합니다.
namespace TeamHJD.Game.Contracts
{
    /// <summary>저장 항목을 적용하지 않을 때도 독립 타이머를 이어가야 하는 담당자가 구현합니다.</summary>
    public interface ICheckpointTimerPreserver
    {
        /// <summary>체크포인트 서비스가 시계를 되돌리기 전에 호출합니다. 저장 파일을 읽거나 현재 예약을 바꾸지 않습니다.</summary>
        /// <param name="current">복귀 직전에 정지한 매치의 실행 정보입니다.</param>
        /// <returns>복귀 성공과 롤백 양쪽에서 같은 남은 시간을 다시 예약하는 작업입니다. 독립 타이머가 없으면 null입니다.</returns>
        ICheckpointRestoreStep PrepareTimerPreservation(CheckpointCaptureContext current);
    }
}
