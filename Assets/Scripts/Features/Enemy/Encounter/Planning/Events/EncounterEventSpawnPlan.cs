// Planner가 결정한 이벤트 편성과 최초 위치, 재시도 및 실행 결과 처리 방법을 Pipeline에 전달합니다.
using System;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Enemies.Encounter
{
    /// <summary>하나의 이벤트가 지정한 위치에 요청할 고정 편성입니다.</summary>
    internal sealed class EncounterEventSpawnPlan
    {
        /// <summary>출현할 분대 프리셋의 카탈로그 ID입니다.</summary>
        public DefinitionId PresetId { get; }
        /// <summary>프리셋의 전체 편성을 몇 세트 요청할지 나타냅니다.</summary>
        public int SetCount { get; }
        /// <summary>최초 요청에 사용할 지정 지점 또는 월드 영역입니다.</summary>
        public EncounterSpawnOrigin Origin { get; }
        /// <summary>첫 요청이 위치 불가 또는 생성 실패로 0마리를 반환한 경우에만 대체 위치를 한 번 찾습니다.</summary>
        public Func<EncounterSpawnOrigin> FindAlternative { get; }
        /// <summary>마지막으로 확정된 응답을 한 번 받습니다. 대체 위치를 찾지 못하면 첫 응답을 받습니다.</summary>
        public Action<EncounterRequestResult> OnExecuted { get; }

        public EncounterEventSpawnPlan(DefinitionId presetId, int setCount, EncounterSpawnOrigin origin,
            Func<EncounterSpawnOrigin> findAlternative = null, Action<EncounterRequestResult> onExecuted = null)
        {
            PresetId = presetId;
            SetCount = setCount;
            Origin = origin;
            FindAlternative = findAlternative;
            OnExecuted = onExecuted;
        }
    }
}
