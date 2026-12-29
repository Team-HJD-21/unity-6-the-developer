using System.Collections;
using System.Linq;
using NUnit.Framework;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;

public sealed class FieldEntryAnnouncementTests
{
    [UnityTearDown]
    public IEnumerator TearDown()
    {
        Object.FindAnyObjectByType<AppRoot>()?.EndCurrentMatch();
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator ReturningDuringEntryClearsBothTheAnnouncementAndTheInputLock()
    {
        EditorSceneManager.OpenScene(AppRoot.DefaultStage1Scene);
        yield return new EnterPlayMode();

        var app = Object.FindAnyObjectByType<AppRoot>();
        var vitals = Object.FindAnyObjectByType<StagePlayerVitalsView>();
        yield return Until(() => vitals.Player != null && app.IsInitialized && !app.LocalInput.IsBlocked);
        var player = vitals.Player;
        var presence = player.GetComponent<PlayerMatchPresence>();
        var body = player.GetComponentsInChildren<Collider2D>().First(c => c.enabled && !c.isTrigger);
        if (presence.Location == MatchPlayerLocation.Spaceship)
            yield return Travel(Object.FindAnyObjectByType<SpaceshipExit>().ExitAsync(body));

        var intro = Object.FindAnyObjectByType<PlayerSkillHud>().GetComponent<CombatHudIntro>();
        var message = Object.FindAnyObjectByType<FieldEntryAnnouncement>();
        yield return Until(() => message.Group.alpha > .9f && !app.LocalInput.IsBlocked);
        Assert.That(intro.Completed, Is.False);
        Assert.That(message.Group.alpha, Is.GreaterThan(.9f));
        yield return Travel(Object.FindAnyObjectByType<SpaceshipEnter>().EnterAsync(body));
        Assert.That(presence.Location, Is.EqualTo(MatchPlayerLocation.Spaceship));
        Assert.That(message.Group.alpha, Is.Zero);
        Assert.That(message.ScanGraphic.enabled, Is.False);
        Assert.That(message.Backdrop.enabled, Is.False);
        Assert.That(app.LocalInput.IsBlocked, Is.False);

        var ship = SceneManager.GetSceneByPath(AppRoot.DefaultHubScene);
        var exit = ship.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<SpaceshipExit>()).First();
        yield return Travel(exit.ExitAsync(body));
        Assert.That(presence.Location, Is.EqualTo(MatchPlayerLocation.Field));
        yield return new WaitForSecondsRealtime(.4f);
        Assert.That(intro.Completed, Is.True);
        Assert.That(message.Group.alpha, Is.Zero);
        Assert.That(app.LocalInput.IsBlocked, Is.False);
    }

    private static IEnumerator Travel(System.Threading.Tasks.Task operation)
    {
        yield return Until(() => operation.IsCompleted);
        operation.GetAwaiter().GetResult();
        yield return null; // 위치 보고 다음 HUD LateUpdate까지 기다린다.
    }

    private static IEnumerator Until(System.Func<bool> ready)
    {
        float deadline = Time.realtimeSinceStartup + 15;
        while (!ready() && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(ready(), Is.True, "Stage_1 출입 또는 안내 표시 대기 시간 초과");
    }
}
