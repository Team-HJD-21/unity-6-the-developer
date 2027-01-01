// 정책 또는 스테이지 설정이 지정한 이벤트 편성과 위치, 생성 완료 조건을 Pipeline에 전달합니다.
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
        /// <summary>정책은 지정 위치를 사용하고, 중간보스는 일반 스폰 지점을 자동으로 선택합니다.</summary>
        public EncounterSpawnOrigin Origin { get; }
        /// <summary>중간보스는 한 세트 전원이 생성돼야 성공하며 기존 이벤트는 부분 생성을 허용합니다.</summary>
        public SpawnCompletionPolicy CompletionPolicy { get; }
        /// <summary>첫 요청이 위치 불가 또는 생성 실패로 0마리를 반환한 경우에만 대체 위치를 한 번 찾습니다.</summary>
        public Func<EncounterSpawnOrigin> FindAlternative { get; }
        /// <summary>
        /// <para>대체 요청의 응답이 있으면 그 결과만, 대체 위치가 없거나 탐색 중 예외가 나면 첫 응답만 받습니다.</para>
        /// <para>첫 요청을 보내기 전에 권한이 사라지면 전달할 결과가 없어 호출하지 않습니다.</para>
        /// </summary>
        public Action<EncounterRequestResult> OnExecuted { get; }

        public EncounterEventSpawnPlan(DefinitionId presetId, int setCount, EncounterSpawnOrigin origin,
            Func<EncounterSpawnOrigin> findAlternative = null, Action<EncounterRequestResult> onExecuted = null,
            SpawnCompletionPolicy completionPolicy = SpawnCompletionPolicy.AllowPartial)
        {
            PresetId = presetId;
            SetCount = setCount;
            Origin = origin;
            CompletionPolicy = completionPolicy;
            FindAlternative = findAlternative;
            OnExecuted = onExecuted;
        }
    }
}
