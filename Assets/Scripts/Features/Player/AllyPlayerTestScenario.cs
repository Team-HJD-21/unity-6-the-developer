using TeamHJD.Game.Application;
using TeamHJD.Game.Domain;
using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>작은 테스트 씬에서 사람 플레이어와 아군 AI를 각자의 프리팹으로 생성합니다.</summary>
public sealed class AllyPlayerTestScenario : MonoBehaviour
{
    [SerializeField] private GameObject _playerPrefab;
    [SerializeField] private AllyPlayerBrain _allyPrefab;
    [SerializeField] private PlayerStart _humanStart;
    [SerializeField] private PlayerStart _allyStart;
    [SerializeField] private ControlUnitHealth _controlUnit;
    [SerializeField] private EnemyHealth[] _threats;
    [SerializeField] private FieldTurretBase _turret;
    [SerializeField] private Transform _repairPosition;
    [SerializeField] private Transform _guardPosition;
    [SerializeField] private Camera _camera;

    private LocalPlayerActorSpawner _humanSpawner;
    private LocalPlayerActorSpawner _allySpawner;
    private GameObject _human;
    private AllyPlayerBrain _ally;

    private void Start()
    {
        if (_playerPrefab == null || _allyPrefab == null)
        {
            Debug.LogError("테스트에 사람 플레이어와 아군 AI 프리팹을 연결하세요.", this);
            return;
        }

        var power = FieldTurretController.GetOrCreateForScene(gameObject.scene);
        _turret.PrepareInitialization(new FieldTurretInitializationData(_turret.Definition,
            Mathf.RoundToInt(_turret.Definition.MaxHealth * .7f)), power);
        _turret.gameObject.SetActive(true);

        var presentationRandom = new RandomService(1);
        _humanSpawner = new LocalPlayerActorSpawner(_playerPrefab, transform, presentationRandom);
        _allySpawner = new LocalPlayerActorSpawner(_allyPrefab.gameObject, transform, presentationRandom);
        _human = _humanSpawner.Spawn(new PlayerId("ally-test-human"), _humanStart);
        _human.name = "Human Player";
        GameObject allyActor = _allySpawner.Spawn(new PlayerId("ally-test-ai"), _allyStart);
        allyActor.name = "Ally Player";
        _ally = allyActor.GetComponent<AllyPlayerBrain>();
        _ally.Bind(_controlUnit, _threats, _turret, _repairPosition, _guardPosition);
    }

    private void OnGUI()
    {
        if (_ally == null) return;
        string task = _ally.CurrentGoal switch
        {
            AllyPlayerBrain.Goal.DefendControlUnit => "Defend control unit",
            AllyPlayerBrain.Goal.RepairTurret => "Repair turret",
            _ => "Guard"
        };
        GUI.Box(new Rect(12, 12, 250, 82), "Ally AI Test");
        GUI.Label(new Rect(22, 36, 228, 20), $"AI  {task}");
        GUI.Label(new Rect(22, 58, 228, 20), $"Turret HP  {_turret.CurrentHealth} / {_turret.MaxHealth}");
        LabelActor(_human.transform, "YOU");
        LabelActor(_ally.transform, "ALLY AI");
    }

    private void LabelActor(Transform actor, string text)
    {
        Vector3 point = _camera.WorldToScreenPoint(actor.position + Vector3.up * 1.35f);
        GUI.Box(new Rect(point.x - 31, Screen.height - point.y - 20, 62, 20), text);
    }

    private void OnDestroy()
    {
        _allySpawner?.Dispose();
        _humanSpawner?.Dispose();
    }
}
