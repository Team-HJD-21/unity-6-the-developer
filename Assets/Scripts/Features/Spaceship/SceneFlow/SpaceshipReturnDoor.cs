using System;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.SceneManagement;

[RequireComponent(typeof(BoxCollider2D))]
public class SpaceshipReturnDoor : MonoBehaviour
{
    [SerializeField] private string spaceshipSceneName = "Spaceship";
    [SerializeField] private bool roomOnRight;
    [SerializeField, Range(0.01f, 0.5f)] private float blackoutSeconds = 0.25f;

    private static bool isReturning;
    public static bool IsReturning => isReturning;

    private async void OnTriggerEnter2D(Collider2D other)
    {
        if (other.GetComponentInParent<AllyPlayerBrain>() != null) return;
        // 이동 중 중복 요청과 Player가 아닌 Collider의 접촉을 무시합니다.
        if (isReturning || SpaceshipRoomDoor.IsTransitioning || !IsPlayerBody(other)) return;
        Rigidbody2D playerBody = other.attachedRigidbody;
        if (playerBody == null) return;
        SpaceshipHubCompositionRoot hub = playerBody.GetComponentInParent<SpaceshipHubCompositionRoot>();
        if (hub == null || hub.transform.parent != null) return;
        AppRoot app = FindFirstObjectByType<AppRoot>();
        if (app == null) return;

        isReturning = true;
        Scene room = gameObject.scene;
        string doorName = roomOnRight ? "RightDoor" : "LeftDoor";
        bool spaceshipWasLoaded = SceneManager.GetSceneByName(spaceshipSceneName).isLoaded;
        try
        {
            app.PrepareRoomHubReturn(hub.gameObject, spaceshipSceneName, doorName);
            // 암전 중 우주선을 먼저 로드하고, 복귀 위치를 정한 뒤 현재 방을 언로드합니다.
            await app.FadeRoomScreenAsync(async () =>
            {
                await SpaceshipRoomDoor.LoadRoomAsync(spaceshipSceneName);
                Scene spaceship = SceneManager.GetSceneByName(spaceshipSceneName);
                if (!spaceship.isLoaded)
                    throw new InvalidOperationException("우주선 Scene 로드가 완료되지 않았습니다: " + spaceshipSceneName);
                if (hub.gameObject.scene != spaceship)
                    throw new InvalidOperationException("복귀 요청의 Hub가 우주선 Scene으로 이동되지 않았습니다.");

                Transform destinationDoor = app.TakeRoomReturnDoor(hub.gameObject);

                // 문의 우주선 안쪽으로 0.3 이동시키고 문 높이에 맞춥니다.
                float arrivalX = destinationDoor.position.x + (roomOnRight ? -0.3f : 0.3f);
                playerBody.position = new Vector2(arrivalX, destinationDoor.position.y);
                var ally = AllyPlayerActor.FindHubFollower(room, playerBody.transform);
                if (ally != null)
                {
                    ally.MoveHubFollower(spaceship, playerBody.position + Vector2.right * (roomOnRight ? -1f : 1f));
                    // Core는 우주선에 도착한 루트만 받으며, 같은 개체의 재등록은 허용합니다.
                    if (!app.TryRegisterHubAlly(ally.gameObject))
                    {
                        Debug.LogWarning("동행 Ally를 우주선에 등록할 수 없어 소환을 해제합니다.", ally);
                        Destroy(ally.gameObject);
                    }
                }
                Physics2D.SyncTransforms();
                await SpaceshipRoomDoor.UnLoadRoomAsync(room.name);
            }, blackoutSeconds);
        }
        catch (Exception error)
        {
            app.CancelRoomHubReturn(hub.gameObject);
            if (!spaceshipWasLoaded && hub.gameObject.scene == room &&
                SceneManager.GetSceneByName(spaceshipSceneName).isLoaded)
            {
                try { await SpaceshipRoomDoor.UnLoadRoomAsync(spaceshipSceneName); }
                catch (Exception cleanupError) { Debug.LogException(cleanupError, this); }
            }
            if (this != null)
            {
                Debug.LogException(error, this);
            }
        }
        finally
        {
            isReturning = false;
        }
    }

    private static bool IsPlayerBody(Collider2D other) => !other.isTrigger &&
        other.gameObject.layer == LayerMask.NameToLayer("PlayerFeetBox") &&
        other.GetComponentInParent<PlayerActorIdentity>() != null;
}
