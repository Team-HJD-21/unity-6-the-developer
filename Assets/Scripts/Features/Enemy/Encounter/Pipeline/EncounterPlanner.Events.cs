// 검사 시점에 필요한 정보를 먼저 정하고 Collector가 수집한 자료로 이벤트별 스폰 계획을 만듭니다.
using System;
using System.Collections.Generic;

namespace TeamHJD.Game.Enemies.Encounter
{
    public sealed partial class EncounterPlanner
    {
        /// <summary>매치 시작 시 등록한 정책을 보관합니다. 같은 인스턴스가 검사 사이의 대기 상태와 실행 결과를 유지합니다.</summary>
        internal EncounterEventRegistry Events { get; } = new();
        /// <summary>이번 검사에서 정보를 요청한 정책입니다. 다음 검사에서 목록을 다시 채웁니다.</summary>
        private readonly List<IEncounterEventPolicy> _eligible = new();

        /// <summary>검사 시점이 된 정책을 추리고 Collector에 요청할 항목을 합칩니다.</summary>
        /// <param name="trigger">조건을 확인할 Wave 또는 Tick입니다.</param>
        /// <param name="context">이번 검사에서 정책들이 공유할 관측 자료입니다.</param>
        /// <returns>정책들이 요청한 수집 항목입니다. 계획을 만들 정책이 없으면 <see cref="EncounterEventData.None"/>입니다.</returns>
        internal EncounterEventData GetRequirements(EncounterEventTrigger trigger, EncounterEventContext context)
            => Events.CollectRequirements(trigger, context, _eligible);

        /// <summary>
        /// 이번 검사에 참여한 정책의 계획을 모두 모은 뒤 Pipeline에 전달합니다.
        /// 대기 중인 정책은 목록에서 빼고, 계획을 만들다가 예외가 발생하면 해당 오류를 기록한 뒤 다음 정책을 검사합니다.
        /// </summary>
        /// <param name="context">검사에 필요한 플레이어와 전장 정보를 수집한 자료입니다.</param>
        /// <returns>등록 순서대로 제출할 계획입니다. 발동한 이벤트가 없으면 빈 목록입니다.</returns>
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
