using System;
using System.Collections;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.FieldTurrets;
using Unity.Behavior;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

/// <summary>제작된 아군 Behavior 그래프가 실제 전투 입력과 수리로 이어지는지 검사합니다.</summary>
public sealed class AllyPlayerBehaviorTests
{
    private SceneSetup[] _previousScenes;

    [UnityTest]
    public IEnumerator GraphChoosesCombatBeforeRepairAndReleasesInputWhenDisabled()
    {
        _previousScenes = EditorSceneManager.GetSceneManagerSetup();
        EditorSceneManager.OpenScene("Assets/Scenes/Tests/AllyPlayerTest.unity");
        yield return new EnterPlayMode();

        var ally = Object.FindAnyObjectByType<AllyPlayerBrain>();
        Assert.That(ally, Is.Not.Null);
        var agent = ally.GetComponent<BehaviorGraphAgent>();
        Assert.That(agent.Graph, Is.Not.Null);
        Assert.That(agent.Graph.IsRunning, Is.True);

        var turret = Object.FindAnyObjectByType<FieldTurretBase>();
        Assert.That(turret, Is.Not.Null);
        var initialHealth = turret.CurrentHealth;
        yield return Until(() => ally.CurrentGoal == AllyPlayerBrain.Goal.DefendControlUnit, "교전");
        Assert.That(turret.CurrentHealth, Is.EqualTo(initialHealth));

        foreach (var threat in Object.FindObjectsByType<EnemyHealth>(FindObjectsSortMode.None))
            if (threat.gameObject.scene == ally.gameObject.scene) threat.gameObject.SetActive(false);
        yield return Until(() => ally.CurrentGoal == AllyPlayerBrain.Goal.RepairTurret, "수리 목표 선택");
        yield return Until(() => turret.CurrentHealth > initialHealth, "실제 스패너 타격 수리");

        var input = ally.GetComponent<PlayerInputHandler>();
        yield return Until(() => input.ResolvePrimaryAttack(true), "수리 중 공격 입력 유지");
        agent.enabled = false;
        yield return Until(() => input.MoveInput == Vector2.zero && !input.ResolvePrimaryAttack(true), "이동·공격 입력 해제");

        // 그래프를 꺼도 같은 씬의 키보드 입력은 사람 캐릭터에만 전달합니다.
        var human = Object.FindObjectsByType<PlayerInputHandler>(FindObjectsSortMode.None)
            .Single(actor => actor.gameObject.scene == ally.gameObject.scene && actor.name == "Human Player");
        var keyboard = InputSystem.AddDevice<Keyboard>();
        try
        {
            keyboard.MakeCurrent();
            InputSystem.QueueStateEvent(keyboard, new KeyboardState(Key.D));
            InputSystem.Update();
            var update = typeof(PlayerInputHandler).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic);
            update.Invoke(human, null);
            update.Invoke(input, null);
            Assert.That(human.MoveInput, Is.EqualTo(Vector2.right));
            Assert.That(input.MoveInput, Is.EqualTo(Vector2.zero));
        }
        finally { InputSystem.RemoveDevice(keyboard); }
    }

    private static IEnumerator Until(Func<bool> condition, string action)
    {
        float deadline = Time.realtimeSinceStartup + 10f;
        while (!condition() && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(condition(), Is.True, action);
    }

    [UnityTearDown]
    public IEnumerator RestoreEditorScene()
    {
        if (EditorApplication.isPlaying) yield return new ExitPlayMode();
        if (_previousScenes == null) yield break;
        if (_previousScenes.Any(scene => scene.isLoaded && scene.isActive) &&
            _previousScenes.All(scene => !string.IsNullOrEmpty(scene.path)))
            EditorSceneManager.RestoreSceneManagerSetup(_previousScenes);
        else
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene);
    }
}
