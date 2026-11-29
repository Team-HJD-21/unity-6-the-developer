using System;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.SceneManagement;

[RequireComponent(typeof(BoxCollider2D))]
public class SpaceshipReturnDoor : MonoBehaviour
{
    [SerializeField] private string spaceshipSceneName = "SpaceShipGrayBox";
    [SerializeField] private bool roomOnRight;
    [SerializeField, Range(0.01f, 0.5f)] private float blackoutSeconds = 0.25f;

    private static bool isReturning;
    public static bool IsReturning => isReturning;

    private async void OnTriggerEnter2D(Collider2D other)
    {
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
        Scene spaceshipBeforeReturn = SceneManager.GetSceneByName(spaceshipSceneName);
        bool spaceshipWasLoaded = spaceshipBeforeReturn.isLoaded;
        Vector2 playerStartPosition = playerBody.position;
        string doorName = roomOnRight ? "RightDoor" : "LeftDoor";
        try
        {
            app.PrepareRoomHubReturn(hub.gameObject, spaceshipSceneName, doorName);
            // 암전 중 우주선을 먼저 로드하고, 복귀 위치를 정한 뒤 현재 방을 언로드합니다.
            await app.FadeRoomScreenAsync(async () =>
            {
                bool roomUnloaded = false;
                try
                {
                    await SpaceshipRoomDoor.LoadRoomAsync(spaceshipSceneName);
                    Scene spaceship = SceneManager.GetSceneByName(spaceshipSceneName);
                    if (!spaceship.isLoaded)
                        throw new InvalidOperationException("우주선 Scene 로드가 완료되지 않았습니다: " + spaceshipSceneName);
                    if (hub.gameObject.scene != spaceship)
                        throw new InvalidOperationException("복귀 요청의 Hub가 우주선 Scene으로 이동되지 않았습니다.");

                    Transform destinationDoor = FindDoor(spaceship, doorName);
                    if (destinationDoor == null)
                        throw new InvalidOperationException("우주선 목적지 문을 찾을 수 없습니다: " + doorName);

                    // 문의 안쪽에 배치한 뒤 방을 해제합니다.
                    float arrivalX = destinationDoor.position.x + (roomOnRight ? -0.3f : 0.3f);
                    playerBody.position = new Vector2(arrivalX, destinationDoor.position.y);
                    Physics2D.SyncTransforms();
                    await SpaceshipRoomDoor.UnLoadRoomAsync(room.name);
                    roomUnloaded = true;
                }
                catch
                {
                    app.CancelRoomHubReturn(hub.gameObject);
                    if (room.isLoaded)
                    {
                        if (hub.gameObject.scene != room)
                            SceneManager.MoveGameObjectToScene(hub.gameObject, room);
                        playerBody.position = playerStartPosition;
                        Physics2D.SyncTransforms();
                    }
                    Scene loadedSpaceship = SceneManager.GetSceneByName(spaceshipSceneName);
                    if (!spaceshipWasLoaded && loadedSpaceship.isLoaded && !roomUnloaded)
                        await SpaceshipRoomDoor.UnLoadRoomAsync(spaceshipSceneName);
                    throw;
                }
            }, blackoutSeconds);
        }
        catch (Exception error)
        {
            app.CancelRoomHubReturn(hub.gameObject);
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

    private static Transform FindDoor(Scene scene, string doorName)
    {
        foreach (GameObject root in scene.GetRootGameObjects())
        {
            foreach (Transform child in root.GetComponentsInChildren<Transform>(true))
            {
                if (child.name == doorName) return child;
            }
        }
        return null;
    }
}
