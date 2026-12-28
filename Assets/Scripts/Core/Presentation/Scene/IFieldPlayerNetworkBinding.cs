using UnityEngine;

namespace TeamHJD.Game.Presentation.Scene
{
    /// <summary>Match가 생성한 Player의 이동 입력과 Host가 확정한 필드 상태를 연결합니다.</summary>
    public interface IFieldPlayerNetworkBinding
    {
        void BindRemoteAuthority();
        void BindLocalReplica();
        Vector2 ReadLocalMovement(out bool dashPressed);
        void ApplyRemoteMovement(Vector2 direction, bool dashPressed);
        float FieldSpeedMultiplier { get; }
        bool IsFieldMovementRooted { get; }
        void ApplyAuthorityState(Vector2 position, int health, int maximumHealth, float speedMultiplier, bool rooted);
    }
}
