// Scene의 출입문이 Core에 요청하는 로컬 우주선 이동 경계입니다.
// 출격과 필드 도중 방문을 전달하며, 문은 Scene·Match 수명을 직접 관리하지 않습니다.
using System.Threading.Tasks;
using UnityEngine;

namespace TeamHJD.Game.Presentation.Scene
{
    public interface ISpaceshipTravel
    {
        bool IsTransitioning { get; }
        /// <summary>진행 중 우주선을 방문하고, 돌아갈 때 사용할 필드 출입구를 전달합니다.</summary>
        Task EnterAsync(Transform player, Collider2D entrance);
        /// <summary>시작 허브에서는 출격하고, 방문 중에는 같은 매치의 출입구로 돌아갑니다.</summary>
        Task ExitAsync(Transform player, string fieldScene);
    }
}
