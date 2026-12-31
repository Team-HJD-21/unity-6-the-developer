// 실제 적용 전에 Feature가 목표 자료와 현재 실행을 검증하고 백업을 준비하는 입력입니다.
using System;
using TeamHJD.Game.Domain;
namespace TeamHJD.Game.Contracts
{
    /// <summary>복원 담당자가 현재 매치와 원본 저장 자료를 검증하고, 재진입 시 이전 날씨를 구분하는 데 사용합니다.</summary>
    public sealed class CheckpointRestoreContext
    {
        public CheckpointCaptureContext Current { get; }
        public CheckpointData Target { get; }
        public CheckpointRestorePolicy Policy { get; }
        /// <summary>안전장치로 씬에 재진입할 때만 이전 매치의 날씨와 난수를 전달합니다. 동일 씬 복귀와 일반 이어하기에서는 비어 있습니다.</summary>
        public RecoveryWeatherSnapshot RecoveryWeather { get; }

        public CheckpointRestoreContext(CheckpointCaptureContext current, CheckpointData target, CheckpointRestorePolicy policy)
            : this(current, target, policy, null) { }

        /// <summary>씬 재진입 자료를 일반 이어하기나 다른 시드의 매치에 잘못 적용하지 않도록 준비 단계에서 검사합니다.</summary>
        /// <param name="current">복원 직전의 현재 매치와 시각입니다.</param>
        /// <param name="target">디스크에서 읽은 원본 체크포인트입니다.</param>
        /// <param name="policy">호출자가 선택한 복원 목적과 재화 처리 기준입니다.</param>
        /// <param name="recoveryWeather">같은 실패를 재시도할 때 이전 씬에서 보관한 날씨입니다.</param>
        /// <exception cref="ArgumentException">복원 목적이나 매치의 시드가 이전 씬의 날씨와 호환되지 않으면 발생합니다.</exception>
        public CheckpointRestoreContext(CheckpointCaptureContext current, CheckpointData target, CheckpointRestorePolicy policy,
            RecoveryWeatherSnapshot recoveryWeather)
        {
            Current = current ?? throw new ArgumentNullException(nameof(current)); Target = target ?? throw new ArgumentNullException(nameof(target));
            Policy = policy ?? throw new ArgumentNullException(nameof(policy));
            if (recoveryWeather != null && (!policy.PreservesWeather || recoveryWeather.Random.Seed != current.Config.RandomSeed))
                throw new ArgumentException("Weather handoff requires safety recovery with the original seed.", nameof(recoveryWeather));
            RecoveryWeather = recoveryWeather;
        }
    }
}
