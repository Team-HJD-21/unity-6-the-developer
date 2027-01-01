// 안전장치 복귀가 실패해 기존 씬이 해제될 때를 대비해 앱이 보관하는 임시 자료입니다.
// 날씨 담당자가 기록한 예고와 타이머, 다음 예고를 결정하는 난수만 새 매치로 전달합니다.
using System;
using System.Linq;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Contracts
{
    /// <summary>이전 씬의 객체를 참조하지 않고 같은 안전장치 복귀를 재시도할 때까지 날씨 진행 상태를 유지합니다.</summary>
    public sealed class RecoveryWeatherSnapshot
    {
        /// <summary>복귀 직전의 현재 날씨, 예고와 생성 시간대, 독립 타이머가 있다면 남은 시간을 담습니다.</summary>
        public CheckpointSection Section { get; }

        /// <summary>기존 매치의 시드와 날씨 난수 흐름만 보관합니다. 흐름이 아직 없으면 빈 상태를 유지합니다.</summary>
        public RandomStateSnapshot Random { get; }

        /// <summary>안전장치 선택으로 정지된 같은 프레임에서 읽은 날씨와 난수 상태를 묶습니다.</summary>
        /// <param name="section">날씨 담당자가 기존 체크포인트 형식으로 캡처한 전장 항목입니다.</param>
        /// <param name="random">같은 매치에서 추첨 없이 읽은 난수 상태입니다.</param>
        public RecoveryWeatherSnapshot(CheckpointSection section, RandomStateSnapshot random)
        {
            if (section == null || section.Key != WeatherStateKeys.CheckpointSection || section.Kind != CheckpointSectionKind.World)
                throw new ArgumentException("Expected a world weather section.", nameof(section));
            if (random == null) throw new ArgumentNullException(nameof(random));
            Section = section;
            Random = new RandomStateSnapshot(random.AlgorithmVersion, random.Seed,
                random.Streams.Where(stream => stream.StreamId == WeatherStateKeys.RandomStream));
        }
    }
}
