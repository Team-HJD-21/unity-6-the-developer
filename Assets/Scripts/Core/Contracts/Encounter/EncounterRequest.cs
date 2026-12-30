// Encounter 생성 의도를 식별자와 함께 전달합니다.
// Snapshot은 Client 입력에 넣지 않고 실행 권한 측의 최신 자료를 조회합니다.
using System;
using TeamHJD.Game.Domain;
namespace TeamHJD.Game.Contracts
{
    public sealed class EncounterRequest
    {
        public MatchRequestContext Context { get; }
        public DefinitionId PresetId { get; }
        /// <summary>자동 편성이면 Planner가 현재 상황에서 편성을 선택합니다. PresetId는 사용하지 않습니다.</summary>
        public bool UsesAutomaticComposition { get; }
        /// <summary>Host 이벤트가 확정한 세트 수입니다. 일반 요청은 0입니다.</summary>
        public int EventPresetSetCount { get; }
        /// <summary>일반 요청의 마릿수 상한입니다. 이벤트 편성 요청은 세트 수를 사용합니다.</summary>
        public int MaximumEnemyCount { get; }
        public EncounterRequestSource Source { get; }
        public EncounterSpawnOrigin Origin { get; }
        public Guid CauseEventId { get; }
        public EncounterRequest(MatchRequestContext context, DefinitionId presetId, int maximumEnemyCount, EncounterRequestSource source,
            EncounterSpawnOrigin origin = null, Guid causeEventId = default)
            : this(context, presetId, maximumEnemyCount, source, origin, causeEventId, false) { }

        /// <summary>Match의 정규 생산/자동 편성 요청입니다. 고정 프리셋 요청과 같은 권한·중복 검증을 받습니다.</summary>
        public static EncounterRequest Automatic(MatchRequestContext context, int maximumEnemyCount, EncounterRequestSource source,
            EncounterSpawnOrigin origin = null, Guid causeEventId = default)
            => new EncounterRequest(context, new DefinitionId(string.Empty), maximumEnemyCount, source, origin, causeEventId, true);

        /// <summary>Host가 이벤트 발생 시 확정한 분대를 지정 위치 또는 자동 선정할 일반 스폰 지점에 즉시 요청합니다.</summary>
        /// <param name="context">권한과 중복을 검사할 매치, 요청 및 발행자 정보입니다.</param>
        /// <param name="presetId">위치 선정 방식과 관계없이 사용할 분대 프리셋 ID입니다.</param>
        /// <param name="setCount">해당 분대를 생성할 세트 수입니다.</param>
        /// <param name="origin">즉시 생성할 위치입니다. Automatic이면 Encounter가 일반 스폰 지점을 선택합니다.</param>
        /// <param name="causeEventId">생성 요청의 원인이 된 이벤트 ID입니다.</param>
        /// <param name="source">기본값은 상황 이벤트이며, 스테이지 진행에 따른 요청은 StageProgression을 지정합니다.</param>
        /// <returns>자동 편성을 사용하지 않고 지정한 분대와 세트 수를 유지하는 요청입니다.</returns>
        /// <exception cref="ArgumentNullException">요청 문맥이 없을 때 발생합니다.</exception>
        /// <exception cref="ArgumentOutOfRangeException">세트 수가 양수가 아니거나 출처가 이벤트에 해당하지 않을 때 발생합니다.</exception>
        /// <exception cref="ArgumentException">프리셋이나 이벤트 ID가 유효하지 않거나 즉시 생성할 위치 정보가 없을 때 발생합니다.</exception>
        public static EncounterRequest ForEvent(MatchRequestContext context, DefinitionId presetId, int setCount,
            EncounterSpawnOrigin origin, Guid causeEventId, EncounterRequestSource source = EncounterRequestSource.SituationEvent)
        {
            if (setCount <= 0) throw new ArgumentOutOfRangeException(nameof(setCount));
            if (source != EncounterRequestSource.SituationEvent && source != EncounterRequestSource.StageProgression)
                throw new ArgumentOutOfRangeException(nameof(source));
            if (origin == null || origin.Delivery != SpawnDeliveryMode.Immediate)
                throw new ArgumentException("An immediate spawn origin is required.", nameof(origin));
            if (causeEventId == Guid.Empty) throw new ArgumentException("A cause event ID is required.", nameof(causeEventId));
            return new EncounterRequest(context, presetId, 0, source, origin, causeEventId, false, setCount);
        }

        private EncounterRequest(MatchRequestContext context, DefinitionId presetId, int maximumEnemyCount, EncounterRequestSource source,
            EncounterSpawnOrigin origin, Guid causeEventId, bool automatic, int eventPresetSetCount = 0)
        {
            Context = context ?? throw new ArgumentNullException(nameof(context));
            if (!automatic && (presetId.IsEmpty || presetId.Value.Length > 128))
                throw new ArgumentException("A valid preset id is required.", nameof(presetId));
            if (eventPresetSetCount == 0 && maximumEnemyCount < 1) throw new ArgumentOutOfRangeException(nameof(maximumEnemyCount));
            if (!Enum.IsDefined(typeof(EncounterRequestSource), source)) throw new ArgumentOutOfRangeException(nameof(source));
            PresetId = presetId;
            UsesAutomaticComposition = automatic;
            EventPresetSetCount = eventPresetSetCount;
            MaximumEnemyCount = maximumEnemyCount;
            Source = source;
            Origin = origin ?? EncounterSpawnOrigin.Automatic; CauseEventId = causeEventId;
        }
        public string GetPayloadKey() => (EventPresetSetCount > 0 ? "event:" + EventPresetSetCount + ":" : UsesAutomaticComposition ? "automatic:" : "preset:") +
            PresetId.Value.Length + ":" + PresetId.Value + ":" + MaximumEnemyCount + ":" + (int)Source +
            ":" + CauseEventId.ToString("N") + ":" + Origin.GetPayloadKey();
    }
}
