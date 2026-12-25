using System;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Enemies.Encounter
{
    // 동일 사건의 대체 위치는 첫 요청에서 생성 수가 0으로 확정된 경우에만 구한다.
    internal sealed class EncounterEventSpawnPlan
    {
        public DefinitionId PresetId { get; }
        public int SetCount { get; }
        public EncounterSpawnOrigin Origin { get; }
        public Func<EncounterSpawnOrigin> FindAlternative { get; }
        // 대체 위치 재시도를 포함해 마지막으로 제출한 요청의 결과를 한 번 전달한다.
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
