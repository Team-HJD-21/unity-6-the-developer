using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>플레이어의 소환 입력으로 현재 방에 독립 Ally를 생성합니다.</summary>
[DisallowMultipleComponent]
public sealed class SummonAlly : MonoBehaviour
{
    [SerializeField] private GameObject _allyPrefab;
    [SerializeField] private Transform _allySpawnPoint;
    [SerializeField, Min(0.1f)] private float _interactionDistance = 2.5f;

    private SpaceshipHubCompositionRoot _hub;

    private void Update()
    {
        // E를 누른 프레임에만 Hub와 플레이어를 확인합니다.
        if (!GameInput.WasPressedThisFrame(GameKey.E)) return;

        if (_hub == null) _hub = FindFirstObjectByType<SpaceshipHubCompositionRoot>();
        var human = _hub != null ? _hub.Player : null;

        // 같은 방에서 이동 가능한 플레이어가 소환 거리 안에 있고 동행 Ally가 없을 때만 소환합니다.
        if (human == null || human.scene != gameObject.scene ||
            !human.TryGetComponent<PlayerControlState>(out var controls) || !controls.CanMove ||
            Vector2.Distance(human.transform.position, transform.position) > _interactionDistance ||
            AllyPlayerActor.FindHubFollower(gameObject.scene, human.transform) != null)
            return;

        Summon(controls);
    }

    private void Summon(PlayerControlState human)
    {
        if (_allyPrefab == null || !_allyPrefab.TryGetComponent<AllyPlayerBrain>(out _) || _allySpawnPoint == null)
        {
            Debug.LogError("SummonAlly에 AllyPlayer 프리팹과 소환 위치를 연결하세요.", this);
            return;
        }

        var app = FindFirstObjectByType<AppRoot>();
        if (app == null) return;

        // 동행자에게 사람의 PlayerId와 저장 슬롯을 발급하지 않습니다. 출격 등록은 우주선 복귀 시 처리합니다.
        var ally = Instantiate(_allyPrefab, _allySpawnPoint.position, _allySpawnPoint.rotation);
        try
        {
            if (ally.scene != gameObject.scene)
                SceneManager.MoveGameObjectToScene(ally, gameObject.scene);
            foreach (var component in ally.GetComponents<MonoBehaviour>())
                if (component is IPlayerPresentationRandomBinding binding)
                    binding.BindPresentationRandom(app.PresentationRandom);
            var actor = ally.GetComponent<AllyPlayerActor>() ?? ally.AddComponent<AllyPlayerActor>();
            actor.BindHub(human, app.LocalInput);
        }
        catch
        {
            Destroy(ally);
            throw;
        }
    }
}
