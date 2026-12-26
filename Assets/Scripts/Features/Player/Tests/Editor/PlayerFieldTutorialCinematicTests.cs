using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using NUnit.Framework;
using TeamHJD.Game.FieldTurrets;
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
    public IEnumerator ObjectiveMarkerStaysOverTargetAndArrowPointsOffscreen()
    {
        yield return Press(Key.Escape);
        yield return CheckReturn("이동");

        var marker = Field<RectTransform>("_marker");
        var arrow = Field<TacticalGoalArrow>("_objectiveArrow");
        var goal = Field<Transform>("_goal");
        var player = Field<GameObject>("_player").transform;
        var follow = Field<MatchCameraFollow>("_cameraFollow");
        var camera = _camera.OutputCamera;
        Vector3 target = goal.position + Vector3.up * 1.6f;
        Vector3 original = player.position;
        try
        {
            // 화면 위·아래 가장자리 근처에서도 마름모는 같은 월드 지점에 표시됩니다.
            foreach (var offset in new[] { new Vector2(-.6f, .8f), new Vector2(.6f, -.8f) })
            {
                MovePlayer(offset);
                Assert.That(marker.gameObject.activeInHierarchy, Is.True);
                Assert.That(arrow.gameObject.activeSelf, Is.False);
                Vector2 expected = camera.WorldToScreenPoint(target);
                Vector2 actual = RectTransformUtility.WorldToScreenPoint(null, marker.position);
                Assert.That(Vector2.Distance(actual, expected), Is.LessThan(1f));
            }

            foreach (var offset in new[] { new Vector2(1.4f, 0), new Vector2(-1.4f, .6f), new Vector2(0, 1.4f), new Vector2(0, -1.4f) })
            {
                MovePlayer(offset);
                Assert.That(marker.gameObject.activeSelf, Is.False);
                Assert.That(arrow.gameObject.activeInHierarchy, Is.True);
                Vector2 actual = RectTransformUtility.WorldToScreenPoint(null, arrow.rectTransform.position);
                Assert.That(camera.pixelRect.Contains(actual), Is.True);
                Vector2 direction = ((Vector2)camera.WorldToScreenPoint(target) - actual).normalized;
                Assert.That(Vector2.Dot(arrow.rectTransform.up, direction), Is.GreaterThan(.999f));
            }

            MovePlayer(new Vector2(.2f, .2f));
            Assert.That(marker.gameObject.activeInHierarchy, Is.True);
            Assert.That(arrow.gameObject.activeSelf, Is.False);
        }
        finally
        {
            player.position = original;
            follow.SnapToTarget();
        }

        void MovePlayer(Vector2 offset)
        {
            player.position = new Vector3(target.x - offset.x * camera.orthographicSize * camera.aspect,
                target.y - offset.y * camera.orthographicSize, original.z);
            follow.SnapToTarget();
            Canvas.ForceUpdateCanvases();
        }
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
        var dash = skills.GetComponentInChildren<PlayerDashHud>(true);
        Assert.That(dash.GetComponent<CanvasGroup>().alpha, Is.Zero);
        Assert.That(timer.OccupancyLabel.text, Is.EqualTo("33%"));
        var minimap = hud.Tactical.GetComponentInChildren<LocalMinimapGraphic>(true);
        Assert.That(minimap, Is.Not.Null);
        var mini = minimap.rectTransform;
        var picker = Field<CombatSkillPicker>("_bombPicker");
        var slots = picker.CompactRect;
        var qSlot = picker.Hud.SlotRect(0);
        var eSlot = picker.Hud.SlotRect(1);
        var focus = Field<PlayerFieldTutorialHudFocus>("_hudFocus");
        var corners = new Vector3[4];
        Call("NextHudPage");
        foreach (var (target, panel) in new[]
        {
            (player, player), (control, control), ((RectTransform)timer.transform, timer.HeaderBackplate),
            (mini, mini), ((RectTransform)weapon.transform, weapon.PanelRect), (slots, qSlot)
        })
        {
            var scale = target.localScale;
            var position = target.anchoredPosition;
            Call("NextHudPage");
            yield return new WaitForSecondsRealtime(.5f);
            if (panel == mini && !mini.gameObject.activeInHierarchy)
            {
                Assert.That(focus.isActiveAndEnabled, Is.False);
                Assert.That(Field<TMP_Text>("_hudDetails").text, Does.Contain("설정"));
                continue;
            }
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
            CheckBorderMatches(focus, target == slots ? new[] { qSlot, eSlot } : new[] { panel });
            if (target == slots)
            {
                // Q/E의 좌·중·우 배치를 바꿔도 실제 슬롯 두 개를 함께 둘러싸야 합니다.
                foreach (var dock in new[] { SkillDockPosition.Center, SkillDockPosition.Right, SkillDockPosition.Left })
                {
                    settings.SkillDock = dock;
                    yield return null;
                    yield return new WaitForSecondsRealtime(.1f);
                    CheckBorderMatches(focus, new[] { qSlot, eSlot });
                }
            }
            Assert.That(dash.GetComponent<CanvasGroup>().alpha, Is.Zero);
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

    private static void CheckBorderMatches(PlayerFieldTutorialHudFocus focus, RectTransform[] panels)
    {
        var corners = new Vector3[4];
        Vector2 expectedMin = Vector2.positiveInfinity, expectedMax = Vector2.negativeInfinity;
        foreach (var panel in panels)
        {
            panel.GetWorldCorners(corners);
            foreach (var corner in corners)
            {
                Vector2 point = focus.rectTransform.InverseTransformPoint(corner);
                expectedMin = Vector2.Min(expectedMin, point);
                expectedMax = Vector2.Max(expectedMax, point);
            }
        }
        var mesh = focus.canvasRenderer.GetMesh();
        var vertices = mesh.vertices;
        Assert.That(vertices.Length, Is.GreaterThan(16));
        Vector2 actualMin = Vector2.positiveInfinity, actualMax = Vector2.negativeInfinity;
        // 테두리는 네 개의 사각형(16 정점)으로 구성되고 그 뒤에 화살표가 이어집니다.
        for (int i = 0; i < 16; i++)
        {
            actualMin = Vector2.Min(actualMin, vertices[i]);
            actualMax = Vector2.Max(actualMax, vertices[i]);
        }
        const float borderMargin = 7f;
        Assert.That(Vector2.Distance(actualMin, expectedMin - Vector2.one * borderMargin), Is.LessThan(.5f), panels[0].name);
        Assert.That(Vector2.Distance(actualMax, expectedMax + Vector2.one * borderMargin), Is.LessThan(.5f), panels[0].name);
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
        CheckLine("전역한 지가 오래돼서요");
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
        for (int i = 0; i < 7; i++) Call("NextHudPage");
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

        var turret = Field<FieldTurretBase>("_turret");
        turret.RequestActivation(true);
        yield return null;
        Assert.That(turret.IsActivated, Is.True);
        Assert.That(turret.Repair(turret.MaxHealth), Is.True);
        yield return null;
        CheckLine("입자");
        var power = Field<FieldTurretController>("_power");
        Assert.That(power.Regions.Snapshot.CapturedCellCount, Is.EqualTo(1));
        Assert.That(turret.IsActivated, Is.True);
        yield return Press(Key.Enter);
        CheckLine("2초");
        yield return Press(Key.Enter);
        CheckLine("30초");
        CheckLine("10초");
        var attackers = Field<List<EnemyHealth>>("_attackers");
        Assert.That(attackers, Is.Empty);
        yield return Press(Key.Enter);
        yield return CheckReturn("점유 모의전");
        float deadline = Time.realtimeSinceStartup + 40f;
        double startedAt = Time.timeAsDouble;
        var instruction = Field<TMP_Text>("_instruction");
        var center = Field<ControlUnitHealth>("_controlUnit").transform.position;
        center.z = 0;
        Assert.That(NavMesh.SamplePosition(center, out var hit, 10f, NavMesh.AllAreas), Is.True);
        var path = new NavMeshPath();
        for (int wave = 1; wave <= 3; wave++)
        {
            while (attackers.Count < wave * 3 && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(attackers, Has.Count.EqualTo(wave * 3));
            Assert.That(power.Regions.Snapshot.CapturedCellCount, Is.EqualTo(wave == 3 ? 2 : 1));
            if (wave == 2) Assert.That(Time.timeAsDouble - startedAt, Is.GreaterThan(5.5));
            if (wave == 3) Assert.That(Time.timeAsDouble - startedAt, Is.GreaterThan(9.5));
            // 3번째 공세도 포탑 왼쪽에서 제어장치까지 실제 이동 경로가 있어야 합니다.
            yield return null;
            for (int i = (wave - 1) * 3; i < wave * 3; i++)
            {
                var enemy = attackers[i];
                if (wave == 3) Assert.That(enemy.transform.position.x, Is.LessThan(turret.transform.position.x));
                Assert.That(enemy.GetComponent<NavMeshAgent>().isOnNavMesh, Is.True, enemy.name);
                Assert.That(NavMesh.CalculatePath(enemy.transform.position, hit.position, NavMesh.AllAreas, path), Is.True);
                Assert.That(path.status, Is.EqualTo(NavMeshPathStatus.PathComplete), enemy.name);
                enemy.TakeDamage(100000);
                Assert.That(enemy.IsDead, Is.True, enemy.name);
            }
            while (attackers[wave * 3 - 1].gameObject.activeSelf && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(attackers.TrueForAll(enemy => !enemy.gameObject.activeSelf), Is.True);
            Assert.That(_screen.gameObject.activeSelf, Is.False, "적 처치만으로 점유를 건너뛸 수 없습니다.");
            Assert.That(instruction.text, Does.Contain("칸 밖에서도"));
            Assert.That(instruction.preferredWidth, Is.LessThanOrEqualTo(instruction.rectTransform.rect.width));
        }
        while (!_screen.gameObject.activeSelf && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(Time.timeAsDouble - startedAt, Is.GreaterThan(19.5));
        Assert.That(attackers, Has.Count.EqualTo(9));
        Assert.That(power.Regions.Snapshot.CapturedCellCount, Is.EqualTo(3));
        var tactical = Field<InitialStagePlayerHUD>("_stageHud").Tactical;
        Assert.That(tactical.Regions?.CapturedCellCount, Is.EqualTo(3));
        Assert.That(tactical.DisplayedRegions?.CapturedCellCount, Is.EqualTo(3));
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
    public IEnumerator TrainingSlimesReachTheControlUnitPerimeterAndContestTheNextCell()
    {
        yield return Press(Key.Escape);
        yield return CheckReturn("이동");
        Call("BeginCaptureBriefing");
        yield return Press(Key.Escape);
        yield return CheckReturn("점유 모의전");
        var wave = Field<List<EnemyHealth>>("_attackers");
        Assert.That(wave, Has.Count.EqualTo(3));
        var controlUnit = Field<ControlUnitHealth>("_controlUnit");
        Vector3 center = controlUnit.transform.position;
        center.z = 0;
        Assert.That(NavMesh.SamplePosition(center, out var hit, 10f, NavMesh.AllAreas), Is.True);
        Assert.That(hit.distance, Is.GreaterThan(4f).And.LessThanOrEqualTo(10f));
        // 실제 필드에서 적이 다음 칸을 2초간 막은 뒤 제어장치 외곽에 도달해 공격할 수 있어야 합니다.
        var instruction = Field<TMP_Text>("_instruction");
        float deadline = Time.realtimeSinceStartup + 15f;
        while (!instruction.text.Contains("점유 중단") && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(instruction.text, Does.Contain("점유 중단"));
        foreach (var slime in wave)
        {
            var agent = slime.GetComponent<NavMeshAgent>();
            Assert.That(agent.hasPath, Is.True, slime.name);
            Assert.That(agent.isStopped, Is.False, slime.name);
        }
        while (controlUnit.CurrentHealth == controlUnit.MaxHealth && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(controlUnit.CurrentHealth, Is.LessThan(controlUnit.MaxHealth));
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
