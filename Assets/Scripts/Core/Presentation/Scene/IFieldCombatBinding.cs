using System;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Presentation.Scene
{
    /// <summary>Player가 입력과 실제 수행을 구분해 연결합니다. 이동 전용 캐릭터도 기존 바인딩을 유지할 수 있습니다.</summary>
    public interface IFieldCombatBinding
    {
        /// <summary>Guest의 로컬 조작이 요청한 무기 교체, 사격 또는 스킬입니다.</summary>
        event Action<FieldCombatAction> Requested;
        /// <summary>Host의 해당 캐릭터가 탄약·쿨다운 등을 검사해 실제 수행했을 때만 알립니다.</summary>
        event Action<FieldCombatAction> Performed;
        void QueueRemoteRequest(FieldCombatAction action);
        /// <summary>Guest에서 Host의 수행 결과를 표시합니다. 피해나 소모를 다시 적용하지 않습니다.</summary>
        void PresentConfirmed(PlayerId actor, FieldCombatAction action);
        void ApplyRemoteAim(float x, float y);
        void CancelRemoteActions();
        FieldCombatStatus CaptureCombatStatus();
        FieldActorPose CapturePose();
        void ApplyCombatStatus(FieldCombatStatus status);
        void ShowPartner(FieldPartnerState? partner, FieldActorPose pose);
        void UnbindFieldCombat();
    }
}
