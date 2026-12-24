using System.Collections;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.Presentation;
using TeamHJD.Game.Presentation.Scene;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UI;

/// <summary>실제 훈련장에서 대화 진행, 건너뛰기와 실습 입력 복귀를 확인합니다.</summary>
public sealed class PlayerFieldTutorialCinematicTests
{
    private const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;
    private SceneAsset _previousScene;
    private PlayerFieldTutorial _tutorial;
    private CameraManager _camera;
    private PlayerControlState _controls;
    private Keyboard _keyboard;
    private InputSettings.BackgroundBehavior _previousBackground;
    private InputSettings.EditorInputBehaviorInPlayMode _previousEditor;
    private Transform _screen;

    [UnityTest]
    public IEnumerator WideShotStaysInsideTrainingMap()
    {
        var camera = _camera.OutputCamera;
        var tactical = Field<InitialStagePlayerHUD>("_stageHud").Tactical;
        Assert.That(tactical.TryGetAuthoredCameraBounds(out Rect map), Is.True);
        try
        {
            camera.aspect = 21f / 9f;
            yield return new WaitForSecondsRealtime(1.5f);
            float halfHeight = camera.orthographicSize;
            Vector2 half = new(halfHeight * camera.aspect, halfHeight);
            Vector2 center = camera.transform.position;
            Assert.That(center.x + half.x, Is.LessThanOrEqualTo(map.xMax + .01f));
            Assert.That(center.x - half.x, Is.GreaterThanOrEqualTo(map.xMin - .01f));
            Assert.That(center.y + half.y, Is.LessThanOrEqualTo(map.yMax + .01f));
            Assert.That(center.y - half.y, Is.GreaterThanOrEqualTo(map.yMin - .01f));
        }
        finally { camera.ResetAspect(); }
    }

    [UnityTest]
    public IEnumerator EnlargedPanelsAndArrowsStayOnScreen()
    {
        yield return Press(Key.Escape);
        yield return CheckReturn("이동");
        var hud = Field<InitialStagePlayerHUD>("_stageHud");
        var skills = Field<PlayerSkillHudSceneBinding>("_skillHud");
        var settings = new UiDisplaySettings(false);
        settings.SetHudScale(UiDisplaySettings.MaximumScale);
        hud.GetComponent<CombatHudScaleBinding>().BindUiDisplaySettings(settings);
        skills.GetComponent<CombatHudScaleBinding>().BindUiDisplaySettings(settings);
        var player = Field<CombatVitalsGroup>("_playerVitals").Slide;
        var control = Field<CombatVitalsGroup>("_controlUnitVitals").Slide;
        var weapon = Field<CombatWeaponStack>("_weaponHud");
        var timer = Field<CombatHudHeader>("_header");
        var dash = Field<RectTransform>("_dashHud");
        var focus = Field<PlayerFieldTutorialHudFocus>("_hudFocus");
        var corners = new Vector3[4];
        Call("NextHudPage");
        foreach (var (target, panel) in new[]
        {
            (player, player), (control, control), ((RectTransform)timer.transform, timer.HeaderBackplate),
            ((RectTransform)weapon.transform, weapon.PanelRect), (dash, dash)
        })
        {
            var scale = target.localScale;
            var position = target.anchoredPosition;
            Call("NextHudPage");
            yield return new WaitForSecondsRealtime(.5f);
            Assert.That(focus.isActiveAndEnabled, Is.True, panel.name);
            panel.GetWorldCorners(corners);
            foreach (var corner in corners) CheckInside(corner, panel.name);
            if (panel == timer.HeaderBackplate)
            {
                float bottom = corners[0].y;
                ((RectTransform)Field<TMP_Text>("_title").transform.parent).GetWorldCorners(corners);
                Assert.That(bottom, Is.GreaterThan(corners[1].y));
            }
            var mesh = focus.canvasRenderer.GetMesh();
            Assert.That(mesh.vertexCount, Is.GreaterThan(16));
            foreach (var vertex in mesh.vertices) CheckInside(focus.transform.TransformPoint(vertex), panel.name);
            if (panel == dash) Assert.That(dash.GetComponent<CanvasGroup>().alpha, Is.GreaterThan(.9f));
            focus.enabled = false;
            Assert.That(Vector2.Distance(target.anchoredPosition, position), Is.LessThan(.1f), panel.name);
            Assert.That(Vector3.Distance(target.localScale, scale), Is.LessThan(.001f), panel.name);
        }

        static void CheckInside(Vector3 point, string label)
        {
            Assert.That(point.x, Is.InRange(0f, (float)Screen.width), label);
            Assert.That(point.y, Is.InRange(0f, (float)Screen.height), label);
        }
    }

    [UnitySetUp]
    public IEnumerator EnterTutorial()
    {
        _previousScene = EditorSceneManager.playModeStartScene;
        var scene = AssetDatabase.LoadAssetAtPath<SceneAsset>("Assets/Scenes/Gameplay/Stage_1_Tutorial.unity");
        Assert.That(scene, Is.Not.Null);
        EditorSceneManager.playModeStartScene = scene;
        yield return new EnterPlayMode();
        yield return null;
        _tutorial = Object.FindFirstObjectByType<PlayerFieldTutorial>();
        _camera = CameraManager.Current;
        _controls = Field<GameObject>("_player").GetComponent<PlayerControlState>();
        _previousBackground = InputSystem.settings.backgroundBehavior;
        _previousEditor = InputSystem.settings.editorInputBehaviorInPlayMode;
        InputSystem.settings.backgroundBehavior = InputSettings.BackgroundBehavior.IgnoreFocus;
        InputSystem.settings.editorInputBehaviorInPlayMode = InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        _keyboard = InputSystem.AddDevice<Keyboard>();
        _screen = _tutorial.transform.Find("Tutorial Transmission");
    }

    [UnityTearDown]
    public IEnumerator LeaveTutorial()
    {
        if (_keyboard != null)
        {
            if (_keyboard.added) InputSystem.RemoveDevice(_keyboard);
            InputSystem.settings.backgroundBehavior = _previousBackground;
            InputSystem.settings.editorInputBehaviorInPlayMode = _previousEditor;
        }
        EditorSceneManager.playModeStartScene = _previousScene;
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator StoryReturnsToMovementBombTurretAndCompletion()
    {
        Assert.That(Field<InitialStagePlayerHUD>("_stageHud").Tactical.IsHudEntryComplete, Is.True);
        CheckLine("시뮬레이터");
        yield return Press(Key.Enter);
        CheckLine("관측기");
        yield return new WaitForSecondsRealtime(1.4f);
        Assert.That(_camera.OutputCamera.orthographicSize, Is.LessThan(_camera.FieldOrthographicSize));
        yield return Press(Key.Enter);
        CheckLine("대피소");
        yield return Press(Key.Enter);
        CheckLine("특전사");
        yield return Press(Key.Enter);
        CheckLine("통신");
        var mouse = InputSystem.AddDevice<Mouse>();
        try
        {
            InputSystem.QueueStateEvent(mouse, new MouseState { buttons = 1 });
            yield return new WaitForSecondsRealtime(1.4f);
            Assert.That(_camera.HasOverride, Is.False);
            Assert.That(_controls.CanAct, Is.False, "대사를 넘긴 클릭이 사격으로 이어지면 안 됩니다.");
            InputSystem.QueueStateEvent(mouse, new MouseState());
            yield return null;
        }
        finally { if (mouse.added) InputSystem.RemoveDevice(mouse); }
        yield return CheckReturn("이동");

        // 조작 실습 자체는 건너뛰고 실제 HUD의 마지막 버튼과 각 완료 조건을 통과시킵니다.
        for (int i = 0; i < 6; i++) Call("NextHudPage");
        Field<Button>("_hudNext").onClick.Invoke();
        CheckLine("개발이나");
        yield return Press(Key.Enter);
        CheckLine("시한폭탄");
        yield return Press(Key.Escape);
        yield return CheckReturn("폭탄");
        var target = Field<EnemyHealth>("_target");
        // 장착과 위치 입력만 건너뛰고, 실습용 표적 세 마리와 실제 폭탄의 처치·퇴장 경로를 거칩니다.
        Call("SpawnBombTargets");
        var practice = (EnemyHealth[])Field<EnemyHealth[]>("_bombTargets").Clone();
        var bomb = Field<PlayerBomb>("_bomb");
        var place = typeof(PlayerBomb).GetMethod("TryPlace", Private);
        Assert.That(place.Invoke(bomb, new object[] { target.transform.position, false }), Is.True);
        foreach (var slime in practice)
        {
            Assert.That(slime.GetComponent<NavMeshAgent>().enabled, Is.False);
            Assert.That(slime.GetComponent<Rigidbody2D>().constraints, Is.EqualTo(RigidbodyConstraints2D.FreezeAll));
        }
        float bombDeadline = Time.realtimeSinceStartup + 9f;
        while (!target.gameObject.activeSelf && Time.realtimeSinceStartup < bombDeadline) yield return null;
        Assert.That(Field<bool>("_bombPracticeComplete"), Is.True);
        Assert.That(target.gameObject.activeSelf, Is.True);
        Assert.That(System.Array.TrueForAll(practice, slime => slime == null || !slime.gameObject.activeSelf), Is.True);
        yield return null;
        var template = AssetDatabase.LoadAssetAtPath<EnemyDefinition>("Assets/Data/Enemies/Spawning/Definitions/Slime.asset");
        Assert.That(target.MaxHealth, Is.EqualTo(template.Prefab.GetComponent<EnemyHealth>().MaxHealth));
        var startPosition = target.transform.position;
        yield return Shoot(target, 10);
        Assert.That(target.CurrentHealth, Is.EqualTo(target.MaxHealth - 10));
        Assert.That(target.GetComponent<NavMeshAgent>().enabled, Is.False);
        Assert.That(target.transform.position, Is.EqualTo(startPosition));
        yield return Shoot(target, target.MaxHealth);
        Assert.That(target.IsDead, Is.True);
        foreach (var hitbox in target.GetComponentsInChildren<Collider2D>())
            Assert.That(hitbox.enabled, Is.False);
        float fadeDeadline = Time.realtimeSinceStartup + 3;
        while (target.gameObject.activeSelf && Time.realtimeSinceStartup < fadeDeadline) yield return null;
        Assert.That(target.gameObject.activeSelf, Is.False);
        yield return null;
        CheckLine("선발대");
        yield return Press(Key.Enter);
        CheckLine("스패너");
        yield return Press(Key.Escape);
        yield return CheckReturn("포탑 가동");

        Call("StartDefense");
        // 오프라인 슬라임은 활성화 다음 프레임의 Start에서 체력을 초기화합니다.
        yield return null;
        foreach (var enemy in Field<EnemyHealth[]>("_defenseWave"))
        {
            enemy.TakeDamage(100000);
            Assert.That(enemy.IsDead, Is.True, enemy.name);
        }
        yield return null;
        CheckLine("훈련 끝");
        yield return Press(Key.Enter);
        CheckLine("풍향계");
        yield return Press(Key.Enter);
        CheckLine("내일");
        yield return Press(Key.Enter);
        CheckLine("여섯 번째");
        yield return Press(Key.Enter);
        yield return CheckReturn("실습 완료");
    }

    private static IEnumerator Shoot(EnemyHealth target, int damage)
    {
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/Player/PlayerBullet.prefab");
        var hitbox = System.Array.Find(target.GetComponentsInChildren<Collider2D>(),
            hit => hit.gameObject.layer == LayerMask.NameToLayer("EnemyHurtbox"));
        var start = hitbox.bounds.center - Vector3.right * (hitbox.bounds.extents.x + 1);
        var bullet = Object.Instantiate(prefab, start, Quaternion.identity).GetComponent<PlayerBullet>();
        Assert.That(bullet.Initialize(Color.white, damage, Vector2.right), Is.True);
        int initial = target.CurrentHealth;
        float deadline = Time.realtimeSinceStartup + 2f;
        while (target.CurrentHealth == initial && Time.realtimeSinceStartup < deadline) yield return null;
    }

    [UnityTest]
    public IEnumerator DisablingTutorialReleasesOnlyItsOwnLocks()
    {
        CheckLine("시뮬레이터");
        using (HudPresentationVisibility.Suppress())
        {
            _tutorial.enabled = false;
            Assert.That(_screen.gameObject.activeSelf, Is.False);
            Assert.That(_camera.HasOverride, Is.False);
            Assert.That(_controls.CanAct, Is.True);
            Assert.That(HudPresentationVisibility.IsSuppressed, Is.True);
        }
        yield return null;
        Assert.That(HudPresentationVisibility.IsSuppressed, Is.False);
    }

    private void CheckLine(string phrase)
    {
        Assert.That(_screen.gameObject.activeInHierarchy, Is.True, phrase);
        Assert.That(_camera.HasOverride, Is.True);
        Assert.That(_controls.CanAct || _controls.CanMove, Is.False);
        Assert.That(HudPresentationVisibility.IsSuppressed, Is.True);
        var dialogue = _screen.Find("Letterbox/Dialogue").GetComponent<TMP_Text>();
        Assert.That(dialogue.text, Does.Contain(phrase));
        Canvas.ForceUpdateCanvases();
        dialogue.ForceMeshUpdate();
        Assert.That(dialogue.isTextOverflowing, Is.False, dialogue.text);
        Assert.That(dialogue.textInfo.lineCount, Is.InRange(1, 2), dialogue.text);
        Assert.That(dialogue.textBounds.size.x, Is.LessThanOrEqualTo(dialogue.rectTransform.rect.width + 1), dialogue.text);
    }

    private IEnumerator CheckReturn(string title)
    {
        float deadline = Time.realtimeSinceStartup + 4;
        while (_screen.gameObject.activeSelf && Time.realtimeSinceStartup < deadline) yield return null;
        yield return null;
        Assert.That(_screen.gameObject.activeSelf, Is.False);
        Assert.That(HudPresentationVisibility.IsSuppressed || _camera.HasOverride, Is.False);
        Assert.That(_camera.OutputCamera.orthographicSize, Is.EqualTo(_camera.FieldOrthographicSize).Within(.01f));
        var app = Object.FindFirstObjectByType<TeamHJD.Game.Bootstrap.AppRoot>();
        Assert.That(_controls.CanMove && _controls.CanAct, Is.True,
            $"{title} 복귀 시 이동 {_controls.CanMove}, 행동 {_controls.CanAct}, 메뉴 {app?.Screens.IsMenuOpen}, " +
            $"차단 {_controls.IsBlocked}, 전술지도 {_controls.IsInTacticalView}, 배속 {Time.timeScale}");
        Assert.That(Field<Canvas>("_guide").enabled, Is.True);
        Assert.That(Field<TMP_Text>("_title").text, Does.Contain(title));
    }

    private IEnumerator Press(Key key)
    {
        InputSystem.QueueStateEvent(_keyboard, new KeyboardState(key));
        yield return null;
        InputSystem.QueueStateEvent(_keyboard, new KeyboardState());
        yield return null;
    }

    private T Field<T>(string name) => (T)typeof(PlayerFieldTutorial).GetField(name, Private).GetValue(_tutorial);
    private void Call(string name) => typeof(PlayerFieldTutorial).GetMethod(name, Private).Invoke(_tutorial, null);
}
