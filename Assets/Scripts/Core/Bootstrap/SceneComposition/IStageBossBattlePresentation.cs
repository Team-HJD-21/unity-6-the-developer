// Stage1 진행 소유자가 로컬 컷씬·보스 HUD·승리 연출을 요청하는 표시 경계입니다.
// Scene 로드·보스 생성·피해 판정·안전장치 저장은 이 구현이 소유하지 않습니다.
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    public interface IStageBossRetryInput
    {
        bool CanRetry { get; }
        bool RetryPressed { get; }
        void PrepareRetry();
    }

    public interface IStageBossBattlePresentation
    {
        Task PlayEntranceAsync(CancellationToken cancellation);
        Task ShowBattleIntroAsync(GameObject boss, string displayName, CancellationToken cancellation);
        // Host가 이미 연결한 보스의 체력만 읽는다. Guest에서는 전투 판정에 쓰지 않는 표시값이다.
        bool TryReadBattleHealth(GameObject boss, out int current, out int maximum);
        void BeginReplicaBattle(GameObject localActor);
        void ShowReplicaHealth(GameObject boss, string displayName, int current, int maximum);
        Task PlayVictoryAsync(string message, float holdSeconds, CancellationToken cancellation);
        void ResetBattle();
    }
}
