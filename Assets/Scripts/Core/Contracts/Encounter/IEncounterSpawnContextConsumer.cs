// 매치 시작 시 Core가 Encounter에 스폰 원본, 시간과 진행 상태 조회 함수를 연결하고 종료 시 해제합니다.
using System;
using System.Threading;
using TeamHJD.Game.Domain;
namespace TeamHJD.Game.Contracts
{
    /// <summary>호스트가 관리하는 현재 매치의 데이터만 스폰 계획에서 사용하도록 연결합니다.</summary>
    public interface IEncounterSpawnContextConsumer
    {
        /// <summary>매치 연결 전에 조회 함수를 등록합니다. 중간보스 처치 상태는 복원 후에도 최신 값을 읽도록 자동 편성 시 조회합니다.</summary>
        /// <param name="match">연결할 매치의 식별자입니다.</param>
        /// <param name="sources">추가 스폰 원본을 확인하는 레지스트리입니다.</param>
        /// <param name="clock">스폰 예약에 사용하는 매치 시계입니다.</param>
        /// <param name="seed">매치의 난수 시드입니다.</param>
        /// <param name="gameplay">게임 종료 시 예약을 취소하는 토큰입니다.</param>
        /// <param name="captureTrend">점유 추세를 조회하는 함수입니다.</param>
        /// <param name="stageProgress">현재 스테이지 진행 상태를 조회합니다. 값이 없으면 해금 설정의 시작 분대만 사용합니다.</param>
        void BindSpawnContext(MatchId match, IEncounterSpawnSourceRegistry sources, IMatchClock clock, int seed, CancellationToken gameplay, Func<RegionCaptureTrend> captureTrend = null,
            Func<StageProgressSnapshot> stageProgress = null);
        void UnbindSpawnContext(MatchId match);
    }
}
