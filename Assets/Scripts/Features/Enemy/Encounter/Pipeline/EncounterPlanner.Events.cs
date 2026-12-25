using System;
using System.Collections.Generic;

namespace TeamHJD.Game.Enemies.Encounter
{
    public sealed partial class EncounterPlanner
    {
        internal EncounterEventRegistry Events { get; } = new();
        private readonly List<IEncounterEventPolicy> _eligible = new();

        internal EncounterEventData GetRequirements(EncounterEventTrigger trigger, EncounterEventContext context)
            => Events.CollectRequirements(trigger, context, _eligible);

        // 같은 관측값으로 모든 계획을 확정한 뒤 제출한다. 자식 요청과 목록을 공유하지 않는다.
        internal IReadOnlyList<EncounterEventSpawnPlan> PlanEvents(EncounterEventContext context)
        {
            List<EncounterEventSpawnPlan> plans = null;
            foreach (var policy in _eligible)
            {
                try
                {
                    var plan = policy.Plan(context);
                    if (plan != null) (plans ??= new List<EncounterEventSpawnPlan>()).Add(plan);
                }
                catch (Exception error) { UnityEngine.Debug.LogException(error); }
            }
            return plans == null ? Array.Empty<EncounterEventSpawnPlan>() : plans;
        }
    }
}
