using System.Collections;
using NUnit.Framework;
using TeamHJD.Game.Application;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

public sealed class GuestBossHudTests
{
    private Scene _stageScene, _bossScene;
    private GameObject _actor, _cameraObject, _skillsObject, _stageObject, _presenterObject;
    private InitialStagePlayerHUD _stage;
    private PlayerSkillHud _skills;
    private StageBossBattlePresentation _presentation;
    private InputLockService _input;
    private Camera _camera;
    [UnitySetUp]
    public IEnumerator SetUp()
    {
        yield return new EnterPlayMode();
        yield return null;
        _stageScene = SceneManager.CreateScene("Stage boss UI fixture");
        _bossScene = SceneManager.CreateScene("Additive boss UI fixture");
        _input = new InputLockService();
        _actor = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/Player.prefab"));
        SceneManager.MoveGameObjectToScene(_actor, _stageScene); _actor.transform.position = new Vector3(70000, 70000);
        _actor.GetComponent<PlayerInputHandler>().enabled = false; _actor.GetComponent<PlayerAttack>().enabled = false;
        var id = new PlayerId("local-player");
        (_actor.GetComponent<PlayerActorIdentity>() ?? _actor.AddComponent<PlayerActorIdentity>()).Bind(id);
        _actor.GetComponent<PlayerControlState>().BindInputBlocker(_input);
        _cameraObject = new GameObject("Boss UI camera", typeof(Camera)); SceneManager.MoveGameObjectToScene(_cameraObject, _stageScene);
        _camera = _cameraObject.GetComponent<Camera>(); _camera.orthographic = true; _camera.orthographicSize = 10;
        _cameraObject.transform.position = _actor.transform.position + Vector3.back * 10;
        _cameraObject.AddComponent<MatchCameraFollow>().Bind(_actor.transform);
        _skillsObject = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/PlayerSkillHUD.prefab"));
        SceneManager.MoveGameObjectToScene(_skillsObject, _stageScene); _skills = _skillsObject.GetComponent<PlayerSkillHud>();
        Assert.That(_actor.GetComponent<PlayerSkillController>().BindHud(_skills), Is.True);
        _stageObject = Object.Instantiate(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/InitialStagePlayerHUD.prefab"));
        SceneManager.MoveGameObjectToScene(_stageObject, _stageScene); _stage = _stageObject.GetComponent<InitialStagePlayerHUD>();
        _stage.BindLocalActor(new MatchId("boss-ui"), id, _actor);
        _presenterObject = new GameObject("Boss UI request adapter"); SceneManager.MoveGameObjectToScene(_presenterObject, _stageScene);
        _presentation = _presenterObject.AddComponent<StageBossBattlePresentation>();
        _presentation.StageHud = _stage; _presentation.SkillHud = _skills; _presentation.BindInputBlocker(_input);
        yield return null;
    }
    [UnityTearDown]
    public IEnumerator TearDown()
    {
        if (_presenterObject != null) Object.Destroy(_presenterObject);
        if (_skillsObject != null) Object.Destroy(_skillsObject);
        if (_stageObject != null) Object.Destroy(_stageObject);
        if (_actor != null) Object.Destroy(_actor);
        if (_cameraObject != null) Object.Destroy(_cameraObject);
        yield return null; _input?.Dispose();
        if (_bossScene.isLoaded) yield return SceneManager.UnloadSceneAsync(_bossScene);
        if (_stageScene.isLoaded) yield return SceneManager.UnloadSceneAsync(_stageScene);
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    // 로컬 EnemyHealth가 20으로 고정돼 있어도 Guest HUD에는 Host가 확정한 비율만 보여야 한다.
    [UnityTest]
    public IEnumerator GuestUsesHostHealthAndReleasesThePreviousBattleOnReturn()
    {
        var bar = _skills.GetComponentInChildren<CombatBossView>(true);
        var header = _skills.GetComponentInChildren<CombatHudHeader>(true);
        for (int attempt = 0; attempt < 2; attempt++)
        {
            var boss = new GameObject("Replicated final boss", typeof(EnemyHealth));
            SceneManager.MoveGameObjectToScene(boss, _bossScene);
            var health = boss.GetComponent<EnemyHealth>();
            health.Initialize();
            SceneManager.MoveGameObjectToScene(_actor, _bossScene);
            _presentation.BeginReplicaBattle(_actor);
            header.SetConfirmedOccupancy(100, 100);
            Assert.That(_input.Count, Is.Zero);
            Assert.That(bar.Source, Is.Null);
            Assert.That(header.OccupancyLabel.gameObject.activeSelf, Is.False);
            Assert.That(header.ClockLabel.gameObject.activeSelf, Is.False);
            Assert.That(_stage.Tactical == null || !_stage.Tactical.enabled, Is.True);

            foreach (int current in new[] { 6000, 4500, 3000 })
            {
                _presentation.ShowReplicaHealth(boss, "감염된 트리언트", current, 6000);
                double deadline = Time.realtimeSinceStartupAsDouble + 2;
                do { yield return null; }
                while (bar.Group.alpha < .9f && Time.realtimeSinceStartupAsDouble < deadline);
                Assert.That(bar.Source, Is.SameAs(health));
                Assert.That(bar.Name.text, Is.EqualTo("감염된 트리언트"));
                Assert.That(bar.Group.alpha, Is.GreaterThan(.89f));
                Assert.That(bar.Health.fillAmount, Is.EqualTo(current / 6000f).Within(.001f));
                Assert.That(health.CurrentHealth, Is.EqualTo(health.MaxHealth));
            }

            _presentation.ResetBattle();
            _presentation.ShowReplicaHealth(boss, "지난 전투", 1, 1);
            Assert.That(bar.Source, Is.Null);
            SceneManager.MoveGameObjectToScene(_actor, _stageScene);
            Object.Destroy(boss);
            yield return null;
        }
    }
}
