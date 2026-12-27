// 이벤트가 언제 어떤 정보를 확인하고 어떤 편성을 요청할지 정의합니다.
// GetRequirements에서 필요한 항목을 요청하고, Collector가 자료를 채우면 Plan에서 출현 여부를 결정합니다.
// 실제 생성 여부는 요청이 끝난 뒤 계획의 OnExecuted로 전달됩니다.
// 경고 취소나 체크포인트 저장이 필요한 정책만 해당 계약을 함께 구현합니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;

#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Assembly-CSharp-Editor")]
#endif

namespace TeamHJD.Game.Enemies.Encounter
{
    /// <summary>정규 자동 편성 요청에 맞춰 검사하는 Wave와 필드 시계에 맞춰 검사하는 Tick을 구분합니다.</summary>
    internal enum EncounterEventTrigger { Wave, Tick }

    /// <summary>이번 검사에서 Collector가 수집할 정보입니다. 여러 항목을 함께 요청할 수 있습니다.</summary>
    [Flags]
    internal enum EncounterEventData
    {
        /// <summary>이번 검사에서는 이 정책의 스폰 계획을 만들지 않습니다.</summary>
        None = 0,
        /// <summary>위치를 보고할 수 있는 생존 플레이어의 전장 좌표와 점유 여부입니다.</summary>
        Players = 1,
        /// <summary>플레이어와 터렛의 점유 정보를 포함한 현재 매치의 전장 스냅샷입니다.</summary>
        Battlefield = 2
    }

    /// <summary>한 매치에서 이벤트 발동 조건을 확인하고 출현할 편성과 위치를 결정합니다.</summary>
    internal interface IEncounterEventPolicy
    {
        /// <summary>이벤트의 발동 조건을 확인할 시점입니다.</summary>
        EncounterEventTrigger Trigger { get; }
        /// <summary>Tick 검사 사이에 기다릴 필드 게임초입니다. Wave에서는 사용하지 않습니다.</summary>
        double IntervalSeconds { get; }
        /// <summary>추가 정보를 수집하기 전에 현재 시각과 지역, 환경으로 발동 조건을 먼저 확인합니다.</summary>
        /// <param name="context">이번 검사에 참여하는 정책이 공유하는 관측 자료입니다.</param>
        /// <returns>계획에 필요한 정보입니다. <see cref="EncounterEventData.None"/>이면 이번 검사를 건너뜁니다.</returns>
        EncounterEventData GetRequirements(EncounterEventContext context);
        /// <summary>요청한 정보를 바탕으로 이번에 제출할 스폰 계획을 만듭니다.</summary>
        /// <param name="context">Collector가 요청받은 정보를 채운 검사 자료입니다.</param>
        /// <returns>스폰을 요청할 계획입니다. 조건이 맞지 않거나 유예 중이면 <see langword="null"/>입니다.</returns>
        EncounterEventSpawnPlan Plan(EncounterEventContext context);
    }

    /// <summary>매치 해제나 복원 시 기습 예고처럼 진행 중인 대기를 정리해야 하는 정책이 구현합니다.</summary>
    internal interface IEncounterEventLifecycle
    {
        /// <summary>씬 비활성화, 매치 해제 또는 상태 복원 전에 진행 중인 예고와 예약을 취소합니다.</summary>
        void CancelPending();
    }

    /// <summary>이벤트별로 체크포인트에 저장할 상태와 복원 방법을 정의합니다.</summary>
    internal interface IEncounterEventState
    {
        /// <summary>등록 순서와 관계없이 저장된 상태를 찾는 고유 ID입니다.</summary>
        string StateId { get; }
        /// <summary>현재 필드 시각과 적의 상태를 기준으로 정책별 저장 데이터를 작성합니다.</summary>
        /// <param name="now">저장 시점의 필드 게임초입니다.</param>
        /// <param name="source">마지막 검사 이후 달라진 생존 상태를 확인할 때 사용합니다.</param>
        /// <param name="codec">정책이 정한 형식으로 상태를 기록할 코덱입니다.</param>
        /// <returns>정책의 고유 ID와 저장 버전을 포함한 월드 섹션입니다.</returns>
        CheckpointSection Capture(double now, IEncounterEventSource source, ICheckpointPayloadCodec codec);
        /// <summary>현재 상태를 변경하기 전에 저장 데이터의 버전과 내용을 검증합니다.</summary>
        /// <param name="section">해당 정책의 저장 데이터입니다. 이전 저장에 없으면 <see langword="null"/>이며 초기 상태를 준비합니다.</param>
        /// <param name="codec">정책별 버전에 맞춰 저장 데이터를 읽는 코덱입니다.</param>
        /// <returns>필드 시계와 적 개체가 복원된 뒤 호출할 적용 함수입니다.</returns>
        Action<double, IEncounterEventSource> PrepareRestore(CheckpointSection section, ICheckpointPayloadCodec codec);
    }

    /// <summary>한 번의 검사에서 확인한 플레이어의 캐릭터 참조, 월드 위치와 점유 상태입니다.</summary>
    internal readonly struct EventPlayer
    {
        /// <summary>위치를 보고한 캐릭터의 매치 참가 정보입니다.</summary>
        public readonly PlayerMatchPresence Presence;
        /// <summary>스폰 거리 계산에 사용하는 전장 XY 좌표입니다.</summary>
        public readonly BattlefieldPoint Position;
        /// <summary>점유 가능한 미점유 셀 안에 있는지 나타냅니다.</summary>
        public readonly bool IsInUncapturedCell;

        public EventPlayer(PlayerMatchPresence presence, BattlefieldPoint position, bool isInUncapturedCell)
        {
            Presence = presence;
            Position = position;
            IsInUncapturedCell = isInUncapturedCell;
        }
    }

    /// <summary>정책에서 적의 생존 여부와 출현 가능한 위치를 필요할 때 조회합니다.</summary>
    internal interface IEncounterEventSource
    {
        /// <summary>현재 매치에서 지정한 종류의 적이 한 마리 이상 살아 있는지 확인합니다.</summary>
        bool HasLivingEnemy(string enemyId);
        /// <summary>대상 주변에서 거리와 점유, 이동 가능 조건을 만족하는 출현 위치를 찾습니다.</summary>
        /// <param name="context">같은 검사에서 공유하는 지역과 전장, 플레이어 정보입니다.</param>
        /// <param name="enemyId">이동 가능한 NavMesh 영역을 결정할 적의 ID입니다.</param>
        /// <param name="presetId">출현할 분대의 프리셋 ID입니다.</param>
        /// <param name="target">출현 위치를 고를 기준 플레이어의 전장 XY 좌표입니다.</param>
        /// <param name="minDistance">모든 관측 플레이어와 출현 영역 가장자리 사이의 최소 거리입니다.</param>
        /// <param name="maxDistance">대상부터 출현 영역 중심까지의 최대 거리입니다.</param>
        /// <param name="excluded">직전 요청에서 실패한 위치입니다. 최초 탐색에서는 비어 있습니다.</param>
        /// <returns>조건을 만족하는 지정 지점이나 월드 영역입니다. 후보가 없으면 <see langword="null"/>입니다.</returns>
        EncounterSpawnOrigin FindOrigin(EncounterEventContext context, string enemyId, string presetId,
            BattlefieldPoint target, double minDistance, double maxDistance, EncounterSpawnOrigin excluded);
    }

    /// <summary>같은 Wave 또는 Tick 검사에 참여하는 정책이 공유하는 자료입니다. 다음 검사에서는 새로 수집합니다.</summary>
    internal sealed class EncounterEventContext
    {
        /// <summary>검사 시점의 필드 시계 경과 초입니다.</summary>
        public readonly double Now;
        /// <summary>플레이어와 출현 위치의 점유 여부를 판정할 격자입니다. 유효한 격자가 없으면 비어 있습니다.</summary>
        public readonly RegionGridSnapshot Region;
        /// <summary>이벤트 조건을 확인할 때의 낮밤과 날씨입니다. 현재 매치의 환경을 읽지 못하면 비어 있습니다.</summary>
        public readonly MatchEnvironmentSnapshot Environment;
        /// <summary>정책이 필요한 시점에 적 생존 여부와 출현 위치를 조회할 수 있도록 연결한 Collector입니다.</summary>
        public readonly IEncounterEventSource Source;
        /// <summary>점유 지역 경계에서 스폰 영역까지 추가로 확보할 월드 거리입니다.</summary>
        public double CapturedSpawnMargin;
        /// <summary>Wave에서 전달받거나 이번 검사에서 처음 조회한 전장 스냅샷입니다.</summary>
        public BattlefieldSpatialSnapshot Battlefield;
        /// <summary>플레이어 ID별 위치와 점유 상태입니다. 수집 전에는 <see langword="null"/>입니다.</summary>
        public IReadOnlyDictionary<PlayerId, EventPlayer> Players;

        public EncounterEventContext(double now, RegionGridSnapshot region, MatchEnvironmentSnapshot environment,
            IEncounterEventSource source, BattlefieldSpatialSnapshot battlefield = null)
        {
            Now = now;
            Region = region;
            Environment = environment;
            Source = source;
            Battlefield = battlefield;
        }
    }
}
