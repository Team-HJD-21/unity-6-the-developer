using System.Threading;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;
using UnityEngine;

namespace TeamHJD.Game.Presentation.Scene
{
    /// <summary>동행 개체의 전장 준비와 상태 복원 후 행동 시작을 구분합니다.</summary>
    public interface IMissionCompanion
    {
        Transform HubLeader { get; }
        bool IsStageBound { get; }
        void BindStage(MatchSession session, IMatchTime fieldTime, CancellationToken gameplay,
            GameObject localPlayer, IInputBlocker input);
        void StartStageGraph();
        void UnbindStage();
        void RestoreHub();
    }
}
