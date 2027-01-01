// 실제 HUD 버튼이 Host 명령을 정확히 한 번 실행하고 확정 투영을 표시하는지 검사합니다.
// 마우스/해상도 인수와 원격 B actor 이동 복제 검증을 대신하지 않습니다.
using System.Collections;
using System.Linq;
using NUnit.Framework;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.Presentation;
using TeamHJD.Game.Application;
using TMPro;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UI;
using EntityId = TeamHJD.Game.Domain.EntityId;
using Object = UnityEngine.Object;
public sealed class StageTurretCommandHudTests
{
    private readonly System.Collections.Generic.List<UnityEngine.InputSystem.InputDevice> _mutedPointers=new();
    private UnityEngine.InputSystem.Mouse _fixturePointer;
    private UnityEngine.Events.UnityAction<UnityEngine.SceneManagement.Scene,UnityEngine.SceneManagement.LoadSceneMode> _entrySetup;
    [UnityTearDown]
    public IEnumerator Cleanup()
    {
        if(_entrySetup!=null)UnityEngine.SceneManagement.SceneManager.sceneLoaded-=_entrySetup;
        _entrySetup=null;
        if(_fixturePointer!=null && _fixturePointer.added)UnityEngine.InputSystem.InputSystem.RemoveDevice(_fixturePointer);
        foreach(var device in _mutedPointers)if(device.added && !device.enabled)UnityEngine.InputSystem.InputSystem.EnableDevice(device);
        _mutedPointers.Clear();_fixturePointer=null;
        var app = Object.FindAnyObjectByType<AppRoot>(); if (app != null) app.EndCurrentMatch();
        if (Application.isPlaying) yield return new ExitPlayMode();
    }
    [UnityTest]
    public IEnumerator MapPingKeepsLeftClickWhenOtherButtonsArePressed()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode();
        yield return EnterFieldThroughTheSpaceshipExit();
        var tactical = Object.FindAnyObjectByType<InitialStagePlayerHUD>().Tactical;
        Assert.That(tactical.Open(), Is.True);
        yield return FinishTransition(tactical);
        var pointer = tactical.View.GetComponentsInChildren<TacticalMapPointer>(true).Single(p => !p.IsOverview);
        var keyboard = InputSystem.AddDevice<Keyboard>();
        try
        {
            InputSystem.QueueStateEvent(keyboard, new UnityEngine.InputSystem.LowLevel.KeyboardState(Key.LeftAlt));
            InputSystem.Update();
            Assert.That(GameInput.TeamPingModifierPressed, Is.True);
            var center = tactical.OutputCamera.pixelRect.center;
            var left = new PointerEventData(null)
            {
                button = PointerEventData.InputButton.Left, pressPosition = center, position = center,
                clickCount = 1, eligibleForClick = true
            };
            pointer.OnPointerDown(left);
            pointer.OnPointerDown(new PointerEventData(null) { button = PointerEventData.InputButton.Right });
            pointer.OnPointerDown(new PointerEventData(null) { button = PointerEventData.InputButton.Middle });
            pointer.OnPointerClick(left);
            Assert.That(left.used, Is.True, "다른 버튼을 눌러도 핑 클릭을 터렛 선택으로 전달하면 안 됩니다.");
            Assert.That(left.clickCount, Is.Zero);
            var session = Object.FindAnyObjectByType<InitialStageCompositionRoot>().TeamPings;
            // 클릭이 소비된 뒤 다음 게임 Update에서 실제 전송까지 완료됐는지 확인합니다.
            double deadline = EditorApplication.timeSinceStartup + 2;
            while (!session.TryLatest(false, out _, out _) && EditorApplication.timeSinceStartup < deadline)
                yield return null;
            Assert.That(session.TryLatest(false, out _, out _), Is.True);
        }
        finally
        {
            InputSystem.RemoveDevice(keyboard);
        }
    }
    [UnityTest]
    public IEnumerator StageOneStartsWithConnectedCellsAndPublishesFrontierAndCapture()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode();
        yield return EnterFieldThroughTheSpaceshipExit();
        var stage = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
        var regions = stage.RegionBinding;
        var tactical = Object.FindAnyObjectByType<InitialStagePlayerHUD>().Tactical;
        var start = regions.Source.Snapshot;
        Assert.That(regions.UsesConnectedCellCapture, Is.True);
        Assert.That(regions.CaptureSettings.HoldSeconds, Is.EqualTo(30));
        Assert.That(start.CapturedCellCount, Is.EqualTo(1));
        int seed = Enumerable.Range(0, start.CapturedCells.Count).Single(i => start.CapturedCells[i]);
        int[] eligible = Enumerable.Range(0, start.CapturedCells.Count).Where(i => start.Definition.CapturableCells[i]).ToArray();
        Assert.That(RegionGridConnectivity.RetainConnected(start.Definition, eligible, seed).Count,
            Is.EqualTo(start.Definition.CapturableCellCount), "Every Stage_1 objective cell is connected to CU.");

        float deadline = Time.realtimeSinceStartup + 5;
        while (tactical.CaptureMarkers.Count == 0 && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(tactical.CaptureMarkers, Is.Not.Empty);
        var settings = regions.CaptureSettings;
        regions.ConfigureCapture(new StaticRegionCaptureSettings(.45, settings.AbandonSeconds,
            settings.LossSeconds, settings.MinimumTeamDamage, settings.EnemiesPerParticipant));
        deadline = Time.realtimeSinceStartup + 5;
        while (regions.Source.Snapshot.CapturedCellCount <= 1 && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(regions.Source.Snapshot.CapturedCellCount, Is.GreaterThan(1));
        var expanded = regions.Source.Snapshot;
        var previousPolicy = new RegionSpawnPolicy(start);
        var currentPolicy = new RegionSpawnPolicy(expanded);
        int[] newlySecured = expanded.Definition.RegionIds.Distinct().Where(id =>
            !previousPolicy.IsRegionCaptured(id) && currentPolicy.IsRegionCaptured(id)).OrderBy(id => id).ToArray();
        Assert.That(expanded.Change.Kind, Is.EqualTo(newlySecured.Length > 0
            ? RegionChangeKind.StaticSecured : RegionChangeKind.AdjacentCapture));
        Assert.That(expanded.Change.SecuredRegionIds, Is.EqualTo(newlySecured));
        Assert.That(regions.Source.Snapshot.UnlockedRegionIds, Does.Contain(1));
        yield return new ExitPlayMode();
    }

    // Editor 입력 버퍼에서만 키가 눌리지 않도록 게임 Update가 읽는 두 프레임에 눌림·해제를 전달합니다.
    private static IEnumerator TapMapKey(Keyboard keyboard, Key key)
    {
        int frames = 0;
        void SetKey()
        {
            if (InputState.currentUpdateType != InputUpdateType.Dynamic || frames >= 2) return;
            keyboard.MakeCurrent();
            InputState.Change(keyboard, frames == 0 ? new KeyboardState(key) : new KeyboardState());
            frames++;
        }
        InputSystem.onAfterUpdate += SetKey;
        try
        {
            float deadline = Time.realtimeSinceStartup + 2;
            while (frames < 2 && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(frames, Is.EqualTo(2), "게임 입력 프레임이 진행되지 않았습니다.");
        }
        finally { InputSystem.onAfterUpdate -= SetKey; }
    }

    [UnityTest]
    public IEnumerator FieldEntryBlocksMapButtonMAndDirectOpenUntilTheHudScanFinishes()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        // Scene 준비가 느린 Editor에서도 입력 검수 전에 연출이 끝나지 않게 런타임 인스턴스만 대기시킵니다.
        _entrySetup=(scene,mode)=>
        {
            foreach(var entry in Object.FindObjectsByType<CombatHudIntro>(FindObjectsSortMode.None))
            {
                if(entry.gameObject.scene!=scene)continue;
                entry.enabled=false;entry.MessageFadeSeconds=entry.MessageHoldSeconds=0;
                entry.MessageEraseSeconds=.1f;entry.Duration=2;
            }
        };
        UnityEngine.SceneManagement.SceneManager.sceneLoaded+=_entrySetup;
        yield return new EnterPlayMode();yield return EnterFieldThroughTheSpaceshipExit(false);
        UnityEngine.SceneManagement.SceneManager.sceneLoaded-=_entrySetup;_entrySetup=null;
        var hud=Object.FindAnyObjectByType<InitialStagePlayerHUD>();var t=hud.Tactical;
        var intro=hud.GetComponent<CombatHudIntro>();var control=hud.LocalPlayer.GetComponent<PlayerControlState>();
        hud.LocalPlayer.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        Object.FindAnyObjectByType<ControlUnitHealth>().gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        var keyboard=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
        try
        {
            Assert.That(intro.Completed,Is.False,"미완료 진입 연출의 실제 입력을 검사해야 합니다.");
            Assert.That(t.IsHudEntryComplete,Is.False);Assert.That(t.View.ToggleMap.gameObject.activeSelf,Is.False);
            t.View.ToggleMap.onClick.Invoke();Assert.That(t.Open(),Is.False);
            yield return TapMapKey(keyboard, Key.M);
            Assert.That(t.IsOpen||t.IsTransitioning,Is.False);Assert.That(control.IsInTacticalView,Is.False);
            Assert.That(control.CanMove,Is.True,"지도만 막고 전장 진입 연출이 게임 조작을 잠그지는 않습니다.");
            foreach(var entry in Object.FindObjectsByType<CombatHudIntro>(FindObjectsSortMode.None))entry.enabled=true;
            float deadline=Time.realtimeSinceStartup+intro.AnnouncementSeconds+intro.Duration+3;
            while(intro.Progress<=0 && !intro.Completed && Time.realtimeSinceStartup<deadline)yield return null;
            Assert.That(intro.Completed,Is.False,"HUD scan 도중에도 지도 입력을 막아야 합니다.");
            Assert.That(t.Open(),Is.False);
            while(!intro.Completed && Time.realtimeSinceStartup<deadline)yield return null;
            Assert.That(intro.Completed,Is.True);yield return new WaitForSecondsRealtime(.1f);
            Assert.That(t.View.ToggleMap.gameObject.activeSelf,Is.False,"전술지도는 M과 미니맵 더블클릭에서 엽니다.");
            yield return TapMapKey(keyboard, Key.M);
            Assert.That(t.IsOpen,Is.True,"연출 뒤에는 동일한 M 입력이 실제 지도를 열어야 합니다.");
            yield return FinishTransition(t);t.Close();yield return FinishTransition(t);
        }
        finally{if(keyboard.added)UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);}
    }
    [UnityTest]
    public IEnumerator MapMarkersStayBelowCombatHudAndDoNotStealItsClicks()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode();yield return EnterFieldThroughTheSpaceshipExit();
        var hud=Object.FindAnyObjectByType<InitialStagePlayerHUD>();var t=hud.Tactical;
        hud.LocalPlayer.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        Object.FindAnyObjectByType<ControlUnitHealth>().gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        var skills=Object.FindObjectsByType<PlayerSkillHud>(FindObjectsSortMode.None).Single(s=>s.Owner!=null && s.Owner.gameObject==hud.LocalPlayer.gameObject);
        Assert.That(t.View.Canvas.overrideSorting,Is.True,"전술 Canvas가 부모 체력 HUD의 순서를 상속하지 않아야 합니다.");
        Assert.That(t.View.Canvas.sortingOrder,Is.LessThan(skills.GetComponent<Canvas>().sortingOrder));
        Assert.That(t.View.Canvas.sortingOrder,Is.LessThan(hud.GetComponent<Canvas>().sortingOrder));
        var events=UnityEngine.EventSystems.EventSystem.current;
        var hits=new System.Collections.Generic.List<UnityEngine.EventSystems.RaycastResult>();
        void Raycast(RectTransform rect)
        {
            hits.Clear();var position=RectTransformUtility.WorldToScreenPoint(null,rect.TransformPoint(rect.rect.center));
            events.RaycastAll(new UnityEngine.EventSystems.PointerEventData(events){position=position},hits);
        }
        var fieldVitals = hud.GetComponentsInChildren<CombatVitalsGroup>(true);
        Assert.That(fieldVitals.Any(v => !v.RightEdge), Is.True, "플레이어 체력 표시가 없습니다.");
        Assert.That(fieldVitals.Any(v => v.RightEdge && v.Secondary != null), Is.True, "CU 체력·전력 표시가 없습니다.");
        float deadline = Time.realtimeSinceStartup + 2;
        while (fieldVitals.Any(vitals => !vitals.Group.blocksRaycasts) && Time.realtimeSinceStartup < deadline)
            yield return null;
        foreach (var vitals in fieldVitals)
        {
            var backing = (RectTransform)vitals.Slide.Find("Vitals backing");
            Raycast(backing);
            Assert.That(hits.Count, Is.GreaterThan(0));
            Assert.That(hits[0].gameObject, Is.SameAs(backing.gameObject),
                "미터와 수치는 월드 선택을 막고 고정 상태를 바꾸는 행동은 보내지 않습니다.");
            var clickHandler = UnityEngine.EventSystems.ExecuteEvents.GetEventHandler<UnityEngine.EventSystems.IPointerClickHandler>(hits[0].gameObject);
            Assert.That(clickHandler, Is.Null);

            // CU는 상시 표시되고 고정 버튼이 없습니다. 숨겨진 버튼 좌표는 배경이 받습니다.
            if (vitals.RightEdge && vitals.Secondary != null)
            {
                Assert.That(vitals.Pin.activeInHierarchy, Is.False);
                continue;
            }
            Assert.That(vitals.Pin.activeInHierarchy, Is.True);
            Raycast((RectTransform)vitals.Pin.transform);
            Assert.That(hits.Count, Is.GreaterThan(0));
            Assert.That(hits[0].gameObject, Is.SameAs(vitals.Pin));
            bool pinned = vitals.IsPinned;
            var click = new UnityEngine.EventSystems.PointerEventData(events)
                { button = UnityEngine.EventSystems.PointerEventData.InputButton.Left };
            UnityEngine.EventSystems.ExecuteEvents.Execute(vitals.Pin, click, UnityEngine.EventSystems.ExecuteEvents.pointerClickHandler);
            Assert.That(vitals.IsPinned, Is.EqualTo(!pinned));
            UnityEngine.EventSystems.ExecuteEvents.Execute(vitals.Pin, click, UnityEngine.EventSystems.ExecuteEvents.pointerClickHandler);
        }
        Assert.That(t.Open(),Is.True);
        Assert.That(t.View.ModeEffect.GetComponent<Canvas>().sortingOrder,Is.GreaterThan(hud.GetComponent<Canvas>().sortingOrder));
        yield return FinishTransition(t);yield return new WaitForSecondsRealtime(.06f);
        foreach(var graphic in t.View.TurretGlyphs.Cast<Graphic>().Concat(t.View.EnemyIcons).Append(t.View.WorldGraphic).Append(t.View.PlayerMarker).Append(t.View.ControlMarker))
            Assert.That(graphic.canvas.sortingOrder,Is.LessThan(skills.GetComponent<Canvas>().sortingOrder),graphic.name);
        Assert.That(fieldVitals.All(vitals => !vitals.Group.blocksRaycasts), Is.True);
        var mapVitals = (RectTransform)t.View.CommandRoot.Find("Tactical vitals");
        Raycast(mapVitals);
        Assert.That(hits.Count, Is.GreaterThan(0));
        Assert.That(hits[0].gameObject, Is.SameAs(mapVitals.gameObject));
        Assert.That(UnityEngine.EventSystems.ExecuteEvents.GetEventHandler<UnityEngine.EventSystems.IPointerClickHandler>(hits[0].gameObject), Is.Null);
        Raycast((RectTransform)t.View.Close.transform);
        Assert.That(hits.Count,Is.GreaterThan(0));
        Assert.That(hits[0].gameObject.GetComponentInParent<Button>(),Is.SameAs(t.View.Close),"지도 버튼은 같은 지도 표식보다 위에서 조작돼야 합니다.");
        t.Close();yield return FinishTransition(t);
        Assert.That(HudPresentationVisibility.IsSuppressed,Is.False);
    }
    [UnityTest]
    public IEnumerator MapTransitionsHideAllHudLayersThenRestoreTheirExistingState()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode();yield return EnterFieldThroughTheSpaceshipExit();
        var hud=Object.FindAnyObjectByType<InitialStagePlayerHUD>();var t=hud.Tactical;
        hud.LocalPlayer.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        Object.FindAnyObjectByType<ControlUnitHealth>().gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        var skills=Object.FindObjectsByType<PlayerSkillHud>(FindObjectsSortMode.None).Single(s=>s.Owner!=null && s.Owner.gameObject==hud.LocalPlayer.gameObject);
        var vitals=Object.FindObjectsByType<CombatVitalsGroup>(FindObjectsSortMode.None);
        var pins=vitals.Select(v=>v.IsPinned).ToArray();
        var alert=Object.FindAnyObjectByType<AlertStripView>();
        var popup=Object.FindObjectsByType<CombatExperiencePopup>(FindObjectsInactive.Include,FindObjectsSortMode.None).First();
        GameAlerts.Show("지도 전환 표시 검수",TeamHJD.Game.Application.AlertTone.Info);
        popup.Show(hud.LocalPlayer.transform,t.OutputCamera,10);
        yield return new WaitForSecondsRealtime(.16f);
        Assert.That(alert.Group.alpha,Is.GreaterThan(0));Assert.That(popup.Group.alpha,Is.GreaterThan(0));
        Assert.That(vitals.Length,Is.EqualTo(2));
        for(int direction=0;direction<2;direction++)
        {
            popup.Show(hud.LocalPlayer.transform,t.OutputCamera,10);
            if(direction==0)Assert.That(t.Open(),Is.True);else t.Close();
            Assert.That(t.View.ModeEffect.Cover,Is.EqualTo(1),"첫 전환 프레임부터 배경을 차단합니다.");
            Assert.That(HudPresentationVisibility.IsSuppressed,Is.True);
            int samples=0;float deadline=Time.realtimeSinceStartup+2;
            while(t.IsTransitioning && Time.realtimeSinceStartup<deadline)
            {
                // EditMode runner의 coroutine 재개 시점과 LateUpdate의 표시 반영을 구분합니다.
                yield return new WaitForSecondsRealtime(.03f);
                if(!t.IsTransitioning)break;
                samples++;
                Assert.That(skills.GetComponent<Canvas>().enabled,Is.False,$"HUD canvas: frame={Time.frameCount}, suppressed={HudPresentationVisibility.IsSuppressed}, direction={direction}");
                Assert.That(skills.GetComponent<GraphicRaycaster>().enabled,Is.False);
                Assert.That(skills.AreCombatControlsVisible,Is.False);
                foreach(var v in vitals){Assert.That(v.Group.alpha,Is.Zero);Assert.That(v.Pin.activeSelf,Is.False);}
                Assert.That(alert.Group.alpha,Is.Zero);Assert.That(popup.Group.alpha,Is.Zero);
                Assert.That(t.View.CommandGroup.alpha,Is.Zero);Assert.That(t.View.ToggleMap.gameObject.activeSelf,Is.False);
                Assert.That(t.View.FieldStatusGroup.alpha,Is.Zero);Assert.That(t.View.Goal.gameObject.activeSelf,Is.False);
                Assert.That(t.View.Tooltip.gameObject.activeSelf||t.View.Prompt.gameObject.activeSelf,Is.False);
                foreach(var cursor in Object.FindObjectsByType<CombatFieldCursor>(FindObjectsSortMode.None))Assert.That(cursor.IsAiming,Is.False);
                Assert.That(t.View.ModeEffect.Surface.enabled,Is.True,"전환 육각막 자체를 숨기지 않습니다.");
            }
            Assert.That(samples,Is.GreaterThan(1));Assert.That(t.IsTransitioning,Is.False);
            yield return new WaitForSecondsRealtime(.03f);
            Assert.That(HudPresentationVisibility.IsSuppressed,Is.False);
            Assert.That(skills.GetComponent<Canvas>().enabled,Is.True);
            for (int i = 0; i < vitals.Length; i++)
            {
                Assert.That(vitals[i].IsPinned, Is.EqualTo(pins[i]));
                if (direction == 0) Assert.That(vitals[i].Group.alpha, Is.Zero);
                else Assert.That(vitals[i].Group.alpha, Is.GreaterThan(0));
            }
            var tacticalVitals = t.View.CommandRoot.Find("Tactical vitals");
            Assert.That(tacticalVitals.gameObject.activeInHierarchy, Is.EqualTo(direction == 0));
            Assert.That(alert.Group.alpha,Is.GreaterThan(0),"HUD 숨김은 알림 큐를 비우지 않습니다.");
            Assert.That(t.View.CommandGroup.alpha,Is.EqualTo(direction==0?1:0));
        }
    }
    [UnityTest]
    public IEnumerator ClosingMapFillsFromTheRimBeforeReleasingCameraThenFadesTheMembrane()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode();yield return EnterFieldThroughTheSpaceshipExit();
        var hud=Object.FindAnyObjectByType<InitialStagePlayerHUD>();var t=hud.Tactical;
        hud.LocalPlayer.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        Object.FindAnyObjectByType<ControlUnitHealth>().gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        Assert.That(t.Open(),Is.True);yield return FinishTransition(t);
        var effect=t.View.ModeEffect;var camera=TeamHJD.Game.Presentation.Scene.CameraManager.Current;var mapTarget=camera.ActiveTarget;
        t.Close();Assert.That(effect.Cover,Is.EqualTo(1));Assert.That(effect.Reveal,Is.EqualTo(1));
        float previous=1;bool inward=false;float deadline=Time.realtimeSinceStartup+2;
        while(t.IsTransitioning && Time.realtimeSinceStartup<deadline)
        {
            if(effect.Reveal>0)
            {
                Assert.That(effect.Reveal,Is.LessThanOrEqualTo(previous+.0001f));previous=effect.Reveal;
                if(effect.Reveal<.95f)inward=true;
                Assert.That(camera.ActiveTarget,Is.SameAs(mapTarget),"중앙이 완전히 채워지기 전에 카메라를 돌리지 않습니다.");
            }
            Assert.That(t.View.CommandGroup.alpha,Is.Zero);yield return null;
        }
        Assert.That(inward,Is.True);Assert.That(t.IsTransitioning,Is.False);
        Assert.That(camera.ActiveTarget,Is.Not.SameAs(mapTarget));Assert.That(effect.Surface.enabled,Is.False);
        yield return new WaitForSecondsRealtime(.06f);
        Assert.That(hud.LocalPlayer.GetComponent<PlayerControlState>().CanMove,Is.True);
    }
    [UnityTest]
    public IEnumerator MapLocksNearbyUnoccupiedTurretsAndAllowsRemoteCommandsAfterCapture()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode();yield return EnterFieldThroughTheSpaceshipExit();
        var hud=Object.FindAnyObjectByType<InitialStagePlayerHUD>();var t=hud.Tactical;
        hud.LocalPlayer.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        Object.FindAnyObjectByType<ControlUnitHealth>().gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        var turret=FindInactive(hud.Turrets,default);turret.TryGetEntityId(out var id);
        hud.LocalPlayer.transform.position=turret.transform.position;yield return new WaitForSecondsRealtime(.2f);
        Assert.That(t.Open(),Is.True);yield return FinishTransition(t);Assert.That(t.Select(id),Is.True);
        Assert.That(t.CanOperate(t.Selected),Is.False);Assert.That(t.View.ToggleLabel.text,Is.EqualTo("잠김"));
        Assert.That(t.View.ToggleTurret.interactable,Is.False);Assert.That(t.View.DockState.Shape,Is.EqualTo(TacticalSymbolGraphic.Symbol.Off),"원격 잠금이 실제 해금/전원 상태를 덮지 않습니다.");
        Assert.That(t.View.ToggleTurret.GetComponent<TeamHJD.Game.Presentation.UiButtonFeedback>().Icon,Is.InstanceOf<TacticalSymbolGraphic>());
        Assert.That(((TacticalSymbolGraphic)t.View.ToggleTurret.GetComponent<TeamHJD.Game.Presentation.UiButtonFeedback>().Icon).Shape,Is.EqualTo(TacticalSymbolGraphic.Symbol.Locked));
        t.View.ToggleTurret.onClick.Invoke();Assert.That(turret.IsActivated,Is.False,"오래된 UI 이벤트도 미점유 조작을 통과시키지 않습니다.");
        CaptureCellForMap(Object.FindAnyObjectByType<RegionSceneBinding>(),turret);
        // 근접 조작이 허용되는 거리를 벗어나야 Host의 점유 기반 원격 명령 허용을 검증할 수 있습니다.
        var target = (Vector2)turret.transform.position;
        var farTurret = t.Turrets.First(row => Vector2.Distance(TacticalCommandController.Point(row), target) > hud.InteractionDistance + 5);
        var farPosition = TacticalCommandController.Point(farTurret);
        hud.LocalPlayer.transform.position = new Vector3(farPosition.x, farPosition.y, hud.LocalPlayer.transform.position.z);
        yield return new WaitForSecondsRealtime(.25f);
        Assert.That(Vector2.Distance(hud.LocalPlayer.transform.position, target), Is.GreaterThan(hud.InteractionDistance));
        Assert.That(t.FieldVisibilityAt(target), Is.EqualTo(FieldVisibilityState.Current), "The captured outpost remains in team sight.");
        Assert.That(t.Select(id), Is.True);
        Assert.That(t.CanOperate(t.Selected),Is.True);Assert.That(t.View.ToggleLabel.text,Is.EqualTo("켜기"));
        Click(t.View.ToggleTurret);yield return new WaitForSecondsRealtime(.2f);
        Assert.That(turret.IsActivated,Is.True);Assert.That(t.View.ToggleLabel.text,Is.EqualTo("끄기"));
        Click(t.View.ToggleTurret);yield return new WaitForSecondsRealtime(.2f);
        Assert.That(turret.IsActivated,Is.False);Assert.That(t.View.ToggleLabel.text,Is.EqualTo("켜기"));
        t.Close();yield return FinishTransition(t);yield return new ExitPlayMode();
    }
    [UnityTest]
    public IEnumerator FullMembraneHandsOffUiOnlyAfterTheCenterWaveAndCancelsWithoutLeakingInput()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode();yield return EnterFieldThroughTheSpaceshipExit();
        var hud=Object.FindAnyObjectByType<InitialStagePlayerHUD>();var t=hud.Tactical;
        hud.LocalPlayer.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        Object.FindAnyObjectByType<ControlUnitHealth>().gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        var control=hud.LocalPlayer.GetComponent<PlayerControlState>();
        Assert.That(t.Open(),Is.True);Assert.That(t.IsTransitioning,Is.True);
        Assert.That(t.View.CommandGroup.alpha,Is.Zero);Assert.That(t.IsMapPresented,Is.False);
        Assert.That(control.CanMove||control.CanAct,Is.False);
        bool covered=false;float deadline=Time.realtimeSinceStartup+2;
        while(t.IsTransitioning && Time.realtimeSinceStartup<deadline)
        {
            if(t.View.ModeEffect.Cover>.99f && t.View.ModeEffect.Reveal<.01f)covered=true;
            Assert.That(t.View.CommandGroup.alpha,Is.Zero);Assert.That(t.IsMapPresented,Is.False);
            yield return null;
        }
        Assert.That(covered,Is.True);Assert.That(t.IsMapPresented,Is.True);Assert.That(t.View.CommandGroup.alpha,Is.EqualTo(1));
        t.Close();yield return new WaitForSecondsRealtime(.04f);
        float reversingRadius=t.View.ModeEffect.Reveal;
        Assert.That(t.Open(),Is.True,"닫는 도중 재요청은 현재 막에서 이어집니다.");
        Assert.That(t.View.ModeEffect.Reveal,Is.EqualTo(reversingRadius).Within(.0001f));
        Assert.That(t.View.ModeEffect.ContentIsMap,Is.True);
        yield return FinishTransition(t);Assert.That(t.IsOpen,Is.True);
        using(var blocked=Object.FindAnyObjectByType<AppRoot>().LocalInput.Acquire("Tactical test menu"))
        {
            float closeDeadline=Time.realtimeSinceStartup+.5f;
            while((t.IsOpen || t.IsTransitioning) && Time.realtimeSinceStartup<closeDeadline)yield return null;
            Assert.That(t.IsOpen||t.IsTransitioning,Is.False);Assert.That(t.View.ModeEffect.Surface.enabled,Is.False);
        }
        yield return new WaitForSecondsRealtime(.06f);
        Assert.That(control.CanMove,Is.True,$"종료 프레임 뒤 이동 복구: tactical={control.IsInTacticalView}, blocked={control.IsBlocked}, act={control.CanAct}, frame={Time.frameCount}");
        yield return new ExitPlayMode();
    }
    [UnityTest]
    public IEnumerator OffscreenKnownTurretWarnsOnceForLossAndDoesNotCaptureInput()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode();
        yield return EnterFieldThroughTheSpaceshipExit();

        var hud = Object.FindAnyObjectByType<InitialStagePlayerHUD>();
        var tactical = hud.Tactical;
        var player = hud.LocalPlayer;
        var regions = Object.FindAnyObjectByType<RegionSceneBinding>();
        var turrets = Object.FindAnyObjectByType<FieldTurretController>();
        var initial = regions.Source.Snapshot;
        var control = player.GetComponent<PlayerControlState>();
        player.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        Object.FindAnyObjectByType<ControlUnitHealth>().gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        var style = Object.Instantiate(tactical.Style);
        style.HitHoldSeconds = 1.5f;
        tactical.Style = style;

        var outside = FieldTurretInstanceRegistry.GetAll()
            .Where(t => turrets.OwnsTurret(t) && !t.IsDestroyed && t.TryGetEntityId(out _) &&
                !tactical.CurrentCameraRect.Contains(t.transform.position))
            .Where(t => initial.Definition.TryGetCellIndex(new BattlefieldPoint(t.transform.position.x, t.transform.position.y), out int cell) &&
                initial.Definition.CapturableCells[cell] && !initial.CapturedCells[cell])
            .OrderByDescending(t => ((Vector2)t.transform.position - tactical.PlayerPosition).sqrMagnitude)
            .FirstOrDefault();
        Assert.That(outside, Is.Not.Null, "The real stage must provide an offscreen turret on an eligible cell.");
        regions.RestoreCheckpoint(initial.Definition, RegionPolicyMode.Static,
            initial.CapturedCells.Select((captured, index) => (captured, index)).Where(cell => cell.captured)
                .Select(cell => cell.index).ToArray(),
            initial.Definition.RegionIds.Where(id => id > 0).Distinct().ToArray());
        outside.TryGetEntityId(out var id);
        var follow = tactical.OutputCamera.GetComponent<TeamHJD.Game.Presentation.Scene.MatchCameraFollow>();
        Vector3 formerPosition = player.transform.position;
        var playerBody = player.GetComponent<Rigidbody2D>();

        void MovePlayer(Vector3 position)
        {
            playerBody.position = position;
            player.transform.position = position;
            Physics2D.SyncTransforms();
            follow.SnapToTarget();
        }

        Transform layer = null;
        try
        {
            yield return new WaitForSecondsRealtime(.55f);
            Assert.That(outside.IsLocked, Is.False);
            Assert.That(tactical.IsOpen, Is.False);
            var turretPoint = new BattlefieldPoint(outside.transform.position.x, outside.transform.position.y);
            Assert.That(tactical.Regions.TryIsCapturedAt(turretPoint, out bool captured) && captured, Is.False);
            Assert.That(tactical.View.transform.Find("Field turret warnings"), Is.Null, "해금 자체는 피격으로 표시하지 않습니다.");
            // 플레이어가 발견한 뒤 떠난 미점유 터렛도 첫 공격을 알립니다.
            MovePlayer(outside.transform.position + Vector3.down * 3f);
            // 즉시 움직이는 원형 시야와 별개로 탐사 기록은 0.15초 표본에서 남습니다.
            yield return new WaitForSecondsRealtime(.24f);
            Assert.That(tactical.FieldVisibilityAt(outside.transform.position), Is.EqualTo(FieldVisibilityState.Current));
            MovePlayer(formerPosition);
            yield return new WaitForSecondsRealtime(.18f);
            Assert.That(tactical.FieldVisibilityAt(outside.transform.position), Is.EqualTo(FieldVisibilityState.Remembered),
                $"Player {tactical.PlayerPosition}, test turret {outside.transform.position}");

            Assert.That(outside.ApplyDamage(outside.MaxHealth / 4), Is.True);
            float deadline = Time.realtimeSinceStartup + 2f;
            while ((layer = tactical.View.transform.Find("Field turret warnings")) == null && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(layer != null && layer.gameObject.activeInHierarchy, Is.True);
            var badge = layer.GetComponentInChildren<TacticalSymbolGraphic>();
            Assert.That(badge.Shape, Is.EqualTo(TacticalSymbolGraphic.Symbol.Impact));
            Assert.That(layer.Find("Turret warning/Warning caption"), Is.Null);
            Assert.That(layer.GetComponentsInChildren<Graphic>().All(g => !g.raycastTarget), Is.True);
            Assert.That(control.CanAct && control.CanMove, Is.True);
            var arrow = layer.GetComponentInChildren<TacticalGoalArrow>();
            var direction = ((Vector2)outside.transform.position - tactical.PlayerPosition).normalized;
            Assert.That(Vector2.Dot((Vector2)arrow.rectTransform.up, direction), Is.GreaterThan(.98f));

            // 실제 카메라에서 대상이 보이면 가장자리 표시가 빠지는지 확인합니다.
            MovePlayer(outside.transform.position + Vector3.down * 3f);
            yield return null;
            yield return null;
            Assert.That(layer.gameObject.activeInHierarchy, Is.False);
            MovePlayer(formerPosition);
            yield return null;

            // Grid 세대를 교체하는 로드가 아니라, 실제 Match에서 기존 Grid의 확보만 해제합니다.
            CaptureCellForMap(regions, outside);
            yield return new WaitForSecondsRealtime(.3f);
            var stage = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
            var session = (MatchSession)typeof(InitialStageCompositionRoot)
                .GetField("_matchSession", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                .GetValue(stage);
            var current = regions.Source.Snapshot;
            Assert.That(session.UpdateRegionCapture(current, initial.CapturedCells
                .Select((value, index) => (value, index)).Where(cell => cell.value).Select(cell => cell.index),
                RegionCaptureUpdateMode.Replace), Is.EqualTo(RegionUpdateStatus.Applied));
            deadline = Time.realtimeSinceStartup + 2f;
            while ((!layer.gameObject.activeInHierarchy || badge.Shape != TacticalSymbolGraphic.Symbol.RegionExit) &&
                Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(layer.gameObject.activeInHierarchy && badge.Shape == TacticalSymbolGraphic.Symbol.RegionExit, Is.True);
            yield return new WaitForSecondsRealtime(style.HitHoldSeconds + .35f);
            Assert.That(layer.gameObject.activeInHierarchy, Is.False, "A territory loss must expire without repeating.");
            CaptureCellForMap(regions, outside);
            yield return new WaitForSecondsRealtime(.55f);

            Assert.That(outside.ApplyDamage(outside.CurrentHealth), Is.True);
            deadline = Time.realtimeSinceStartup + 2f;
            while ((!layer.gameObject.activeInHierarchy || badge.Shape != TacticalSymbolGraphic.Symbol.Destroyed) &&
                Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(layer.gameObject.activeInHierarchy && badge.Shape == TacticalSymbolGraphic.Symbol.Destroyed, Is.True);
            Assert.That(tactical.Turrets.Single(row => row.EntityId == id).IsDestroyed, Is.True);
            Assert.That(layer.GetComponentsInChildren<TacticalGoalArrow>().Length, Is.EqualTo(1));

            yield return new WaitForSecondsRealtime(style.HitHoldSeconds + .35f);
            Assert.That(layer.gameObject.activeInHierarchy, Is.False, "A destroyed turret must not renew the one-shot warning on every snapshot.");
            Assert.That(tactical.Open(), Is.True);
            yield return FinishTransition(tactical);
            Assert.That(layer.gameObject.activeInHierarchy, Is.False);
            tactical.Close();
            yield return FinishTransition(tactical);
            Assert.That(control.CanAct && control.CanMove, Is.True);
        }
        finally
        {
            Object.Destroy(style);
        }
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator SimultaneousDamageUsesEdgeOnlyForFacilitiesOutsideTheCamera()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode();
        yield return EnterFieldThroughTheSpaceshipExit();

        var hud = Object.FindAnyObjectByType<InitialStagePlayerHUD>();
        var tactical = hud.Tactical;
        var player = hud.LocalPlayer;
        var control = player.GetComponent<PlayerControlState>();
        var regions = Object.FindAnyObjectByType<RegionSceneBinding>();
        var turrets = Object.FindAnyObjectByType<FieldTurretController>();
        var controlUnit = Object.FindAnyObjectByType<ControlUnitHealth>();
        player.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        var style = Object.Instantiate(tactical.Style);
        style.HitHoldSeconds = 2.2f;
        tactical.Style = style;
        var grid = regions.Source.Snapshot.Definition;
        var outside = FieldTurretInstanceRegistry.GetAll()
            .Where(t => turrets.OwnsTurret(t) && !t.IsDestroyed && t.TryGetEntityId(out _) &&
                !tactical.CurrentCameraRect.Contains(t.transform.position))
            .Where(t => grid.TryGetCellIndex(new BattlefieldPoint(t.transform.position.x, t.transform.position.y), out int cell) &&
                grid.CapturableCells[cell])
            .ToArray();
        Assert.That(outside.Length, Is.GreaterThanOrEqualTo(3));
        Vector2 Bearing(FieldTurretBase turret) => ((Vector2)turret.transform.position - tactical.PlayerPosition).normalized;
        var group = (from first in outside
                     from second in outside
                     where first != second
                     orderby Vector2.Dot(Bearing(first), Bearing(second)) descending
                     select (first, second)).First();
        var separated = outside.OrderBy(t => Vector2.Dot(Bearing(group.first), Bearing(t))).First();
        Assert.That(Vector2.Dot(Bearing(group.first), Bearing(group.second)), Is.GreaterThan(.999f));
        Assert.That(Vector2.Dot(Bearing(group.first), Bearing(separated)), Is.LessThan(.85f));
        foreach (var turret in new[] { group.first, group.second, separated }) CaptureCellForMap(regions, turret);

        try
        {
            yield return new WaitForSecondsRealtime(.55f);
            Assert.That(tactical.ControlVitality.Health, Is.EqualTo(controlUnit.CurrentHealth));
            Assert.That(tactical.View.transform.Find("Control unit warning"), Is.Null, "An initial CU baseline must be quiet.");
            Assert.That(group.first.ApplyDamage(Mathf.Max(1, group.first.MaxHealth / 5)), Is.True);
            Assert.That(group.second.ApplyDamage(group.second.CurrentHealth), Is.True);
            Assert.That(separated.ApplyDamage(Mathf.Max(1, separated.MaxHealth / 5)), Is.True);
            Assert.That(controlUnit.ApplyDamage(Mathf.Max(1, controlUnit.MaxHealth / 5)), Is.True);
            group.first.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
            separated.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();

            Transform controlNotice = null;
            Transform turretNotices = null;
            bool outsideCamera = !tactical.CurrentCameraRect.Contains(controlUnit.transform.position);
            float deadline = Time.realtimeSinceStartup + 1.5f;
            while (Time.realtimeSinceStartup < deadline)
            {
                controlNotice = tactical.View.transform.Find("Control unit warning");
                turretNotices = tactical.View.transform.Find("Field turret warnings");
                if (tactical.ControlVitality.Health == controlUnit.CurrentHealth &&
                    (!outsideCamera || (controlNotice != null && controlNotice.gameObject.activeInHierarchy)) &&
                    turretNotices != null && turretNotices.gameObject.activeInHierarchy) break;
                yield return null;
            }
            Assert.That(controlNotice != null && controlNotice.gameObject.activeInHierarchy, Is.EqualTo(outsideCamera));
            Assert.That(turretNotices != null && turretNotices.gameObject.activeInHierarchy, Is.True);
            if (outsideCamera)
            {
                var symbol = controlNotice.GetComponentInChildren<TacticalSymbolGraphic>();
                Assert.That(symbol.Shape, Is.EqualTo(TacticalSymbolGraphic.Symbol.Impact));
                Assert.That(controlNotice.GetComponentsInChildren<Graphic>().All(g => !g.raycastTarget), Is.True);
            }
            var turretLabels = turretNotices.GetComponentsInChildren<TMP_Text>().Where(label => label.enabled).Select(label => label.text);
            Assert.That(turretLabels, Is.EquivalentTo(new[] { "×2" }));
            var minimap = tactical.View.GetComponentInChildren<LocalMinimapGraphic>();
            Assert.That(minimap, Is.Not.Null);
            var mapWarnings = minimap.GetComponentsInChildren<TacticalSymbolGraphic>().Select(symbol => symbol.Shape);
            Assert.That(mapWarnings, Is.EquivalentTo(new[]
            {
                TacticalSymbolGraphic.Symbol.Impact, TacticalSymbolGraphic.Symbol.Impact,
                TacticalSymbolGraphic.Symbol.Destroyed, TacticalSymbolGraphic.Symbol.Impact
            }));
            Assert.That(control.CanAct && control.CanMove, Is.True);

            Assert.That(tactical.Open(), Is.True);
            yield return FinishTransition(tactical);
            int previous = tactical.ControlVitality.Health;
            Assert.That(controlUnit.ApplyDamage(Mathf.Max(1, controlUnit.MaxHealth / 10)), Is.False,
                "싱글 지도 정지 중에는 새 전장 피해가 생기지 않습니다.");
            controlUnit.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
            yield return null;
            Assert.That(tactical.ControlVitality.Health, Is.EqualTo(previous));
            Assert.That(tactical.IsMapPresented, Is.True);
            Assert.That(tactical.CurrentCameraRect.Contains(controlUnit.transform.position), Is.True);
            controlNotice = tactical.View.transform.Find("Control unit warning");
            Assert.That(controlNotice != null && controlNotice.gameObject.activeInHierarchy, Is.False);

            tactical.Close();
            yield return FinishTransition(tactical);
            Assert.That(control.CanAct && control.CanMove, Is.True);
            yield return new WaitForSecondsRealtime(style.HitHoldSeconds + .15f);
            Assert.That(controlNotice != null && controlNotice.gameObject.activeInHierarchy, Is.False);
            Assert.That(turretNotices.gameObject.activeInHierarchy, Is.False);
        }
        finally
        {
            Object.Destroy(style);
        }
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator RealTurretDamageShakesIconsAndLeavesAHealthTrailWithoutChangingTheCamera()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode();yield return EnterFieldThroughTheSpaceshipExit();
        var tactical=Object.FindAnyObjectByType<InitialStagePlayerHUD>().Tactical;
        tactical.Source.LocalPlayer.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        Object.FindAnyObjectByType<ControlUnitHealth>().gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        var turret=FindInactive(Object.FindAnyObjectByType<FieldTurretController>(),default);
        tactical.Source.LocalPlayer.transform.position=turret.transform.position+Vector3.down*2;
        yield return new WaitForSecondsRealtime(.2f);
        Assert.That(tactical.Open(), Is.True);
        // 정지가 걸리기 직전 실제 피격을 발생시켜, 열린 지도에서 기존 피격의 표시가 이어지는지 확인합니다.
        float deadline = Time.realtimeSinceStartup + 1.5f;
        while (tactical.IsTransitioning && tactical.View.ModeEffect.Reveal < .65f && Time.realtimeSinceStartup < deadline)
            yield return null;
        Assert.That(tactical.IsMapPresented, Is.False);
        Assert.That(turret.ApplyDamage(System.Math.Max(1, turret.CurrentHealth / 4)), Is.True);
        yield return FinishTransition(tactical);
        turret.TryGetEntityId(out var id);
        Assert.That(tactical.Select(id), Is.True);
        var center = tactical.CameraPosition;
        deadline=Time.realtimeSinceStartup+1;
        while(!tactical.WasHit(id) && Time.realtimeSinceStartup<deadline)yield return null;
        Assert.That(tactical.WasHit(id),Is.True,"실제 Host 피해가 presentation까지 전달되어야 합니다.");
        yield return null;tactical.RenderVisuals();
        Assert.That(tactical.View.DockHealth.Fraction,Is.LessThan(1));
        Assert.That(tactical.View.DockHealth.Trail,Is.GreaterThan(tactical.View.DockHealth.Fraction));
        Assert.That(tactical.View.Incidents.Any(b=>b.gameObject.activeSelf),Is.False,
            "The selected facility shows damage without a persistent incident list.");
        bool moved=false;deadline=Time.realtimeSinceStartup+.2f;
        while(Time.realtimeSinceStartup<deadline){yield return null;if(tactical.HitOffset(id).sqrMagnitude>.01f)moved=true;}
        Assert.That(moved,Is.True);Assert.That(Vector2.Distance(center,tactical.CameraPosition),Is.LessThan(.01f));
        yield return new WaitForSecondsRealtime(.75f);
        Assert.That(tactical.View.DockHealth.Trail,Is.EqualTo(tactical.View.DockHealth.Fraction).Within(.001f));
        Assert.That(tactical.HitOffset(id),Is.EqualTo(Vector2.zero));
        Canvas.ForceUpdateCanvases();
        Rect ScreenRect(RectTransform r){var c=new Vector3[4];r.GetWorldCorners(c);return Rect.MinMaxRect(c[0].x,c[0].y,c[2].x,c[2].y);}
        var navigator=ScreenRect((RectTransform)tactical.View.Overview.parent);
        Assert.That(navigator.Overlaps(ScreenRect((RectTransform)tactical.View.Close.transform)),Is.False);
        Assert.That(navigator.Overlaps(ScreenRect((RectTransform)tactical.View.MapSettings.transform)),Is.False);
        Assert.That(ScreenRect((RectTransform)tactical.View.FocusPlayer.transform).Overlaps(ScreenRect(tactical.View.Overview)),Is.False);
        tactical.Close();yield return FinishTransition(tactical);yield return new ExitPlayMode();
    }
    [UnityTest]
    public IEnumerator SceneCameraBoundsAndSmoothMotionNeverExposeOutsideTheMap()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode();yield return EnterFieldThroughTheSpaceshipExit();
        var tactical=Object.FindAnyObjectByType<InitialStagePlayerHUD>().Tactical;
        Object.FindAnyObjectByType<AppRoot>().DisplaySettings.SetMapViews(true, true);
        tactical.Source.LocalPlayer.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        Object.FindAnyObjectByType<ControlUnitHealth>().gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        var definition = tactical.Regions.Definition;
        var grid = definition.Geometry;
        var gridBounds = Rect.MinMaxRect((float)grid.MinimumX, (float)grid.MinimumY, (float)grid.MaximumX, (float)grid.MaximumY);
        bool hasAuthoredBounds = tactical.TryGetAuthoredCameraBounds(out var expectedBounds);
        if (!hasAuthoredBounds)
            expectedBounds = gridBounds;
        Assert.That(tactical.Open(),Is.True);yield return FinishTransition(tactical);yield return null;
        Assert.That(tactical.WorldBounds,Is.EqualTo(expectedBounds));
        Assert.That(tactical.View.ModeEffect.Surface.raycastTarget,Is.False);
        float firstReveal=tactical.View.ModeEffect.Progress;
        Assert.That(firstReveal,Is.EqualTo(1));
        yield return null;
        Assert.That(tactical.View.ModeEffect.Progress,Is.EqualTo(1).Within(.001f));
        tactical.Zoom(1);yield return new WaitForSecondsRealtime(tactical.Style.CameraZoomSeconds+.12f);
        var initial=tactical.CameraPosition;
        var desired=initial.y>=expectedBounds.center.y?expectedBounds.min:expectedBounds.max;
        var local=TacticalMapMath.Project(desired,expectedBounds,tactical.View.Overview.rect);
        var screen=RectTransformUtility.WorldToScreenPoint(null,tactical.View.Overview.TransformPoint(local));
        tactical.PointerClick(screen,true,false);
        Assert.That(Vector2.Distance(tactical.CameraPosition,initial),Is.LessThan(.001f),"선택한 위치로 같은 프레임에 순간이동하지 않습니다.");
        int intermediates=0;var samples=new System.Collections.Generic.List<Vector2>();
        float deadline=Time.realtimeSinceStartup+tactical.Style.CameraMoveSeconds+.12f;
        while(Time.realtimeSinceStartup<deadline)
        {
            yield return null;samples.Add(tactical.CameraPosition);AssertInside();
        }
        var final=tactical.CameraPosition;
        Assert.That(Vector2.Distance(initial,final),Is.GreaterThan(5));
        foreach(var sample in samples)if(Vector2.Distance(sample,initial)>.01f&&Vector2.Distance(sample,final)>.01f)intermediates++;
        Assert.That(intermediates,Is.GreaterThan(0),"정상 렌더 프레임에서 보간 중간 위치를 실제 관측합니다.");
        float remaining=Vector2.Distance(initial,final);
        foreach(var sample in samples)
        {
            float distance=Vector2.Distance(sample,final);
            Assert.That(distance,Is.LessThanOrEqualTo(remaining+.02f),"한 번의 이동은 목적지를 넘어 튀거나 뒤로 되돌아가지 않습니다.");remaining=distance;
        }
        var zoomStart=tactical.CameraPosition;var zoomPositions=new System.Collections.Generic.List<Vector2>();
        tactical.Zoom(-1);deadline=Time.realtimeSinceStartup+Mathf.Max(tactical.Style.CameraMoveSeconds,tactical.Style.CameraZoomSeconds)+.12f;
        while(Time.realtimeSinceStartup<deadline){yield return null;zoomPositions.Add(tactical.CameraPosition);AssertInside();}
        var zoomEnd=tactical.CameraPosition;
        Assert.That(Vector2.Distance(zoomStart,zoomEnd),Is.GreaterThan(1),"모서리에서 축소하면 viewport를 유지할 새 중심이 필요합니다.");
        Assert.That(zoomPositions.Any(p=>Vector2.Distance(p,zoomStart)>.01f&&Vector2.Distance(p,zoomEnd)>.01f),Is.True,
            "zoom의 FOV뿐 아니라 모서리 재중앙화도 중간 위치를 거칩니다.");
        for(int i=0;i<24;i++)tactical.Zoom(-1);
        deadline=Time.realtimeSinceStartup+tactical.Style.CameraZoomSeconds+.12f;
        while(Time.realtimeSinceStartup<deadline){yield return null;AssertInside();}
        Assert.That(tactical.Regions.Definition,Is.SameAs(definition),"카메라 marker가 점유/명령 권한 원본을 변경하지 않습니다.");
        tactical.Close();yield return FinishTransition(tactical);
        Assert.That(tactical.IsOpen,Is.False);
        yield return new WaitForSecondsRealtime(.2f);
        Assert.That(tactical.View.ModeEffect.Surface.enabled,Is.False);
        Assert.That(tactical.View.ModeEffect.Progress,Is.Zero);
        if (!hasAuthoredBounds)
        {
            // 제작 마커가 비어 있는 Stage에서도 명시 경계의 우선순위를 검사합니다. Play 인스턴스만 바꿉니다.
            var leftTop = new GameObject("QA Camera LeftTop").transform;
            var rightBottom = new GameObject("QA Camera RightBottom").transform;
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(leftTop.gameObject, tactical.gameObject.scene);
            UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(rightBottom.gameObject, tactical.gameObject.scene);
            leftTop.position = new Vector3(gridBounds.xMin - 5, gridBounds.yMax + 5, 0);
            rightBottom.position = new Vector3(gridBounds.xMax + 5, gridBounds.yMin - 5, 0);
            tactical.CameraLeftTop = leftTop;
            tactical.CameraRightBottom = rightBottom;
            expectedBounds = Rect.MinMaxRect(leftTop.position.x, rightBottom.position.y, rightBottom.position.x, leftTop.position.y);
            Assert.That(tactical.Open(), Is.True);
            yield return FinishTransition(tactical);
            Assert.That(tactical.WorldBounds, Is.EqualTo(expectedBounds));
            Assert.That(tactical.Regions.Definition, Is.SameAs(definition));
            AssertInside();
            tactical.Close();
            yield return FinishTransition(tactical);
        }
        yield return new ExitPlayMode();
        void AssertInside()
        {
            var view=tactical.CurrentCameraRect;
            Assert.That(view.xMin,Is.GreaterThanOrEqualTo(expectedBounds.xMin-.02f));
            Assert.That(view.xMax,Is.LessThanOrEqualTo(expectedBounds.xMax+.02f));
            Assert.That(view.yMin,Is.GreaterThanOrEqualTo(expectedBounds.yMin-.02f));
            Assert.That(view.yMax,Is.LessThanOrEqualTo(expectedBounds.yMax+.02f));
        }
    }
    [UnityTest]
    public IEnumerator FieldHoverWaitsForPlayerAttackQuietAndFUsesTheHostCommand()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode();yield return EnterFieldThroughTheSpaceshipExit();
        var hud=Object.FindAnyObjectByType<InitialStagePlayerHUD>();
        var tactical=hud.Tactical;
        var turret=FindInactive(Object.FindAnyObjectByType<FieldTurretController>(),default);
        var player=hud.LocalPlayer;
        var display = Object.FindAnyObjectByType<AppRoot>().DisplaySettings;
        display.TurretInfo = FieldTurretInfoMode.Hover;
        player.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        Object.FindAnyObjectByType<ControlUnitHealth>().gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        var playerStart = turret.transform.position + new Vector3(3.5f, -4.3f, 0);
        player.GetComponent<Rigidbody2D>().position = playerStart;
        player.transform.position = playerStart;
        Physics2D.SyncTransforms();
        tactical.OutputCamera.GetComponent<TeamHJD.Game.Presentation.Scene.MatchCameraFollow>().SnapToTarget();
        yield return new WaitForSecondsRealtime(.3f);
        var mouse=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
        var keyboard=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
        var attack=player.GetComponent<PlayerAttack>();int fired=0;
        System.Action shot=()=>fired++;
        attack.AttackPerformed+=shot;
        void Point(bool down = false)
        {
            mouse.MakeCurrent();
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse, new UnityEngine.InputSystem.LowLevel.MouseState
            {
                position = tactical.OutputCamera.WorldToScreenPoint(turret.transform.position), buttons = (ushort)(down ? 1 : 0)
            });
        }
        IEnumerator HoverFor(float seconds,bool down=false)
        {
            float end=Time.realtimeSinceStartup+seconds;
            while(Time.realtimeSinceStartup<end){Point(down);yield return null;}
        }
        try
        {
            yield return HoverFor(.8f);
            Assert.That(tactical.View.Tooltip.gameObject.activeSelf,Is.True,"호버 포인터는 이동 중인 실제 카메라의 터렛 화면 위치를 계속 따라갑니다.");
            Assert.That(tactical.View.TooltipPower.text, Is.EqualTo(turret.EffectivePower.ToString()));
            var corners = (RectTransform)tactical.View.transform.Find("Field turret selection");
            Assert.That(corners.gameObject.activeSelf, Is.True);
            var body = turret.transform.Find("Base").GetComponent<SpriteRenderer>().bounds;
            var low = tactical.CanvasPoint(tactical.OutputCamera.WorldToScreenPoint(body.min));
            var high = tactical.CanvasPoint(tactical.OutputCamera.WorldToScreenPoint(body.max));
            Assert.That(corners.rect.width, Is.EqualTo(high.x - low.x + 4).Within(1f));
            Assert.That(corners.rect.height, Is.EqualTo(high.y - low.y + 4).Within(1f));
            Assert.That(tactical.View.Tooltip.GetComponentsInChildren<Graphic>().All(graphic => !graphic.raycastTarget), Is.True);
            Assert.That(GameInput.IsPointerOverUi(), Is.False);
            var pointed = tactical.CanvasPoint(tactical.OutputCamera.WorldToScreenPoint(turret.transform.position));
            Assert.That(Mathf.Abs(tactical.View.Tooltip.anchoredPosition.y - pointed.y), Is.GreaterThan(34));
            yield return HoverFor(.25f);
            Assert.That(tactical.View.Tooltip.gameObject.activeSelf, Is.True);
            Assert.That(tactical.View.Prompt.gameObject.activeSelf,Is.False);
            var action = tactical.View.Tooltip.Find("Turret action");
            Assert.That(action.gameObject.activeInHierarchy, Is.True);
            Assert.That(action.Find("Activation key").GetComponent<TMPro.TMP_Text>().text, Is.EqualTo("F"));
            Assert.That(tactical.View.Tooltip.Find("Turret health").GetComponent<MissionMeter>(), Is.Not.Null);
            var cardBounds = tactical.View.Tooltip.rect;
            foreach (var text in tactical.View.Tooltip.GetComponentsInChildren<TMPro.TMP_Text>())
            {
                var bounds = RectTransformUtility.CalculateRelativeRectTransformBounds(tactical.View.Tooltip, text.rectTransform);
                Assert.That(cardBounds.Contains(bounds.min) && cardBounds.Contains(bounds.max), Is.True, text.name);
            }
            yield return HoverFor(.06f,true);
            yield return HoverFor(.06f);
            Assert.That(fired,Is.GreaterThan(0),"실제 PlayerAttack 성공 이벤트를 기준으로 호버 대기를 검사합니다.");
            Assert.That(hud.IsTurretPanelOpen,Is.False,"필드의 일반 클릭으로 폐기한 터렛 패널을 열지 않습니다.");
            yield return HoverFor(1);
            Assert.That(tactical.View.Tooltip.gameObject.activeSelf,Is.False,"플레이어 공격 뒤 2초 동안 정보 카드를 감춥니다.");
            yield return HoverFor(1.1f);
            Assert.That(tactical.View.Tooltip.gameObject.activeSelf,Is.True);
            bool before=turret.IsActivated;
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.F));
            yield return new WaitForSecondsRealtime(.06f);
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,new UnityEngine.InputSystem.LowLevel.KeyboardState());
            yield return new WaitForSecondsRealtime(.15f);
            Assert.That(turret.IsActivated,Is.EqualTo(!before),"근접 F도 실제 Host 명령 경로로 실행합니다.");
            Assert.That(tactical.IsOpen||hud.IsTurretPanelOpen,Is.False);

            display.TurretInfo = FieldTurretInfoMode.Hidden;
            yield return HoverFor(.35f);
            Assert.That(tactical.View.Tooltip.gameObject.activeSelf || tactical.View.Prompt.gameObject.activeSelf, Is.False);
            display.TurretInfo = FieldTurretInfoMode.OnScreen;
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse,
                new UnityEngine.InputSystem.LowLevel.MouseState { position = tactical.OutputCamera.pixelRect.min + Vector2.one * 5 });
            yield return new WaitForSecondsRealtime(.35f);
            Assert.That(tactical.View.Tooltip.gameObject.activeSelf, Is.True);
            Assert.That(tactical.View.Prompt.gameObject.activeSelf, Is.False);

            var repair = player.GetComponent<PlayerInstallationHealthHud>();
            repair.ShowRepairTarget(turret.transform);
            yield return new WaitForSecondsRealtime(.25f);
            Assert.That(repair.View.IsVisible, Is.False, "수리 중에도 Field 카드만 표시합니다.");
            Assert.That(action.Find("Activation action").GetComponent<TMPro.TMP_Text>().text, Is.EqualTo("수리 중"));
            Assert.That(action.Find("Activation key").gameObject.activeInHierarchy, Is.False);
        }
        finally
        {
            attack.AttackPerformed-=shot;
            if(mouse.added)UnityEngine.InputSystem.InputSystem.RemoveDevice(mouse);
            if(keyboard.added)UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);
        }
        yield return new ExitPlayMode();
    }
    [UnityTest]
    public IEnumerator PauseMainMenuConfirmationCancelsWithoutLeavingAndConfirmsOnce()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode();
        yield return EnterFieldThroughTheSpaceshipExit();
        var app = Object.FindAnyObjectByType<AppRoot>();
        var stage = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
        var match = app.Screens.BoundMatchId;
        Assert.That(match.IsEmpty, Is.False);
        app.Screens.ShowMenu();
        var menu = Object.FindObjectsByType<AppPanelView>(FindObjectsSortMode.None).Single(view => view.name == "Screen:Menu");
        Click(menu.MainMenu);
        var dialog = Object.FindObjectsByType<AppPanelView>(FindObjectsSortMode.None)
            .Single(view => view.name == "Screen:MainMenuConfirmation");
        Assert.That(app.Screens.Top.Kind, Is.EqualTo(ScreenKind.MainMenuConfirmation));
        Assert.That(stage.MatchTime.Snapshot.IsPaused, Is.True);
        Assert.That(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject, Is.SameAs(dialog.Secondary.gameObject));
        Assert.That(dialog.Title.text, Is.EqualTo("현재 임무에서 나갈까요?"));
        Assert.That(dialog.Panel.anchoredPosition.x, Is.Zero);
        Assert.That(dialog.Panel.anchorMin, Is.EqualTo(Vector2.one * .5f));
        Assert.That(dialog.Panel.sizeDelta.x, Is.LessThan(menu.Panel.sizeDelta.x * .5f));
        Assert.That(menu.gameObject.activeInHierarchy, Is.True);
        Assert.That(menu.MainMenu.IsInteractable() || menu.Group.blocksRaycasts, Is.False);

        Click(dialog.Secondary);
        Assert.That(app.Screens.Top.Kind, Is.EqualTo(ScreenKind.Menu));
        Assert.That(menu.MainMenu.IsInteractable() && menu.Group.blocksRaycasts, Is.True);
        Assert.That(app.Screens.BoundMatchId, Is.EqualTo(match));
        Assert.That(stage.MatchTime.Snapshot.IsPaused, Is.True);
        Assert.That(app.LocalInput.IsBlocked, Is.True);

        Click(menu.MainMenu);
        var keyboard = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
        try
        {
            keyboard.MakeCurrent();
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,
                new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.Escape));
            float escDeadline = Time.realtimeSinceStartup + 1;
            while (app.Screens.Top.Kind == ScreenKind.MainMenuConfirmation && Time.realtimeSinceStartup < escDeadline)
                yield return null;
        }
        finally { UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard); }
        Assert.That(app.Screens.Top.Kind, Is.EqualTo(ScreenKind.Menu));
        Assert.That(app.Screens.BoundMatchId, Is.EqualTo(match));

        Click(menu.MainMenu);
        dialog = Object.FindObjectsByType<AppPanelView>(FindObjectsSortMode.None)
            .Single(view => view.name == "Screen:MainMenuConfirmation" && view.Group.interactable);
        Click(dialog.Primary);
        const string startup = "Assets/Scenes/Bootstrap/Startup.unity";
        float deadline = Time.realtimeSinceStartup + 10;
        while (UnityEngine.SceneManagement.SceneManager.GetActiveScene().path != startup && Time.realtimeSinceStartup < deadline)
            yield return null;
        Assert.That(UnityEngine.SceneManagement.SceneManager.GetActiveScene().path, Is.EqualTo(startup));
        Assert.That(app.Screens.BoundMatchId, Is.Not.EqualTo(match));
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator ExperiencePopupMovesClearOfTheVisibleFieldTurretCard()
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            Assert.Ignore("Requires a graphics device for camera and pointer hit testing.");

        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode();
        yield return EnterFieldThroughTheSpaceshipExit();
        var hud = Object.FindAnyObjectByType<InitialStagePlayerHUD>();
        var tactical = hud.Tactical;
        var player = hud.LocalPlayer;
        player.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        Object.FindAnyObjectByType<ControlUnitHealth>().gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        var turret = FindInactive(Object.FindAnyObjectByType<FieldTurretController>(), default);
        var indicators = Object.FindAnyObjectByType<CombatPlayerIndicators>();
        var display = Object.FindAnyObjectByType<AppRoot>().DisplaySettings;
        display.TurretInfo = FieldTurretInfoMode.Hover;
        var camera = tactical.OutputCamera;
        SetPlayerPosition(turret.transform.position + new Vector3(3.5f, -4.3f, 0));
        yield return Hover(.8f);
        Assert.That(tactical.View.Tooltip.gameObject.activeInHierarchy, Is.True);

        float scale = indicators.GetComponentInParent<Canvas>().scaleFactor * indicators.SkillHud.DisplayScale;
        Vector2 popupOffset = new Vector2(-65, 90) * scale;
        Rect card = ScreenRect(tactical.View.Tooltip, null);
        Vector2 playerScreen = card.center - popupOffset;
        float depth = camera.WorldToScreenPoint(player.transform.position).z;
        Vector3 next = camera.ScreenToWorldPoint(new Vector3(playerScreen.x, playerScreen.y, depth));
        SetPlayerPosition(next);
        yield return Hover(.55f);
        Assert.That(tactical.View.Tooltip.gameObject.activeInHierarchy, Is.True);
        card = ScreenRect(tactical.View.Tooltip, null);
        Vector2 preferred = (Vector2)camera.WorldToScreenPoint(player.transform.position) + popupOffset;
        Vector2 size = indicators.PopupPrefab.Label.rectTransform.rect.size * scale;
        Assert.That(card.Overlaps(new Rect(preferred - size * .5f, size)), Is.True, "The original XP position must overlap the card.");

        Assert.That(player.GetComponent<PlayerExperience>().AddExperience(10), Is.True);
        yield return Hover(.18f);
        var popup = Object.FindObjectsByType<CombatExperiencePopup>(FindObjectsSortMode.None)
            .Single(view => view.Group.alpha > .01f);
        Assert.That(popup.Label.text, Is.EqualTo("+10 XP"));
        Assert.That(tactical.View.Tooltip.gameObject.activeInHierarchy, Is.True);
        Assert.That(ScreenRect(popup.Label.rectTransform, camera).Overlaps(ScreenRect(tactical.View.Tooltip, null)), Is.False);

        yield return new ExitPlayMode();

        void SetPlayerPosition(Vector3 position)
        {
            position.z = player.transform.position.z;
            player.GetComponent<Rigidbody2D>().position = position;
            player.transform.position = position;
            Physics2D.SyncTransforms();
            camera.GetComponent<TeamHJD.Game.Presentation.Scene.MatchCameraFollow>().SnapToTarget();
        }

        IEnumerator Hover(float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end)
            {
                UnityEngine.InputSystem.InputSystem.QueueDeltaStateEvent(_fixturePointer.position,
                    (Vector2)camera.WorldToScreenPoint(turret.transform.position));
                yield return null;
            }
        }

        static Rect ScreenRect(RectTransform element, Camera view)
        {
            var corners = new Vector3[4];
            element.GetWorldCorners(corners);
            Vector2 min = RectTransformUtility.WorldToScreenPoint(view, corners[0]);
            Vector2 max = RectTransformUtility.WorldToScreenPoint(view, corners[2]);
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }
    }

    [UnityTest]
    public IEnumerator SkillCarouselThroughStartupCommitsAndClearsOnlyTheSelectedSlot()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Bootstrap/Startup.unity");
        yield return new EnterPlayMode();
        var app = Object.FindAnyObjectByType<AppRoot>();
        float readyBy = Time.realtimeSinceStartup + 15;
        while (app?.GameFlow?.Phase != GameFlowPhase.MainMenu && Time.realtimeSinceStartup < readyBy)
        { yield return null; app = Object.FindAnyObjectByType<AppRoot>(); }
        Assert.That(app?.GameFlow?.Phase, Is.EqualTo(GameFlowPhase.MainMenu));
        yield return WaitForTravel(app.GameFlow.EnterSpaceshipAsync());
        readyBy = Time.realtimeSinceStartup + 6;
        while (app.LocalInput.IsBlocked && Time.realtimeSinceStartup < readyBy)
            yield return null;
        var research = Object.FindObjectsByType<PlayerSkillResearch>(FindObjectsSortMode.None)
            .Single(item => item.CanChangeCandidates);
        const int candidateSlot = 2;
        // Editor Play의 임시 성장 저장에서 이 검사에 필요한 후보를 준비합니다.
        if (!research.IsUnlocked(PlayerSkillId.PlayerTurret))
        {
            var experience = research.GetComponent<PlayerExperience>();
            var rewards = research.GetComponent<PlayerBaseStats>();
            while ((research.Tokens == 0 || !research.MeetsUnlockProgress(PlayerSkillId.PlayerTurret)) && experience.Level < experience.MaximumLevel)
            {
                if (rewards.CanClaimAllRewards) Assert.That(rewards.TryClaimAllRewards(), Is.True);
                if (research.Tokens != 0 && research.MeetsUnlockProgress(PlayerSkillId.PlayerTurret)) break;
                Assert.That(experience.AddExperience((int)experience.RemainingToNextLevel), Is.True);
            }
            if (research.Tokens == 0 && rewards.CanClaimAllRewards)
                Assert.That(rewards.TryClaimAllRewards(), Is.True);
            Assert.That(research.TryUnlock(PlayerSkillId.PlayerTurret), Is.True, "The fixture must claim a skill token before unlocking.");
        }
        if (research.Candidate(candidateSlot) != PlayerSkillId.PlayerTurret)
            Assert.That(research.TrySetCandidate(candidateSlot, PlayerSkillId.PlayerTurret), Is.True);
        yield return WaitForTravel(app.GameFlow.LaunchMissionAsync(AppRoot.DefaultStage1Scene));
        yield return EnterFieldThroughTheSpaceshipExit();
        var hud=Object.FindAnyObjectByType<PlayerSkillHud>();
        var picker=hud.CombatPicker;
        Assert.That(hud.Owner.Research.Candidate(candidateSlot), Is.EqualTo(PlayerSkillId.PlayerTurret));
        app.DisplaySettings.SkillDock = SkillDockPosition.Left;
        app.DisplaySettings.SkillInput = SkillPickerInput.Scroll;
        hud.Owner.Loadout.Clear();
        var mouse = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
        void Send(Vector2 position, ushort buttons = 0, float wheel = 0)
        {
            mouse.MakeCurrent();
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse,
                new UnityEngine.InputSystem.LowLevel.MouseState { position = position, buttons = buttons, scroll = new Vector2(0, wheel) });
        }
        try
        {
            yield return new WaitForSecondsRealtime(.35f);
            var face = hud.SlotRect(0).Find("Skill Card Face");
            var emptyMark = face.Find("V6 Empty/Empty skill mark")?.GetComponent<Image>();
            var count = face.Find("V6 Count").GetComponent<TMP_Text>();
            var key = face.Find("V6 Key").GetComponent<TMP_Text>();
            Assert.That(emptyMark != null && emptyMark.isActiveAndEnabled && emptyMark.sprite == MissionUiArt.EmptySkill, Is.True);
            var q = RectTransformUtility.WorldToScreenPoint(null, hud.SlotRect(0).position);
            Send(q);
            yield return new WaitForSecondsRealtime(.22f);
            Assert.That(picker.EditingSlot, Is.EqualTo(0));
            Assert.That(picker.FocusedSkill, Is.EqualTo(PlayerSkillId.Bomb));
            var weapons = hud.Owner.GetComponent<PlayerWeaponSelection>();
            var weaponBeforeWheel = weapons.CurrentWeapon;
            Send(q, wheel: -120);
            yield return new WaitForSecondsRealtime(.12f);
            Assert.That(picker.FocusedSkill, Is.EqualTo(PlayerSkillId.PlayerTurret));
            Assert.That(weapons.CurrentWeapon, Is.EqualTo(weaponBeforeWheel));
            Send(q, buttons: 1);
            yield return new WaitForSecondsRealtime(.14f);
            Assert.That(hud.Owner.Loadout.Q, Is.EqualTo(PlayerSkillId.PlayerTurret));
            Assert.That(emptyMark.gameObject.activeInHierarchy, Is.False);
            Assert.That(count.font, Is.Not.SameAs(key.font));
            Assert.That(count.fontSizeMax, Is.LessThan(key.fontSize));
            Assert.That(hud.Owner.TryEquip(1, PlayerSkillId.Bomb), Is.True);
            Send(q);
            yield return null;
            Send(q, buttons: 2);
            yield return new WaitForSecondsRealtime(.14f);
            Assert.That(hud.Owner.Loadout.Q, Is.EqualTo(PlayerSkillId.None));
            Assert.That(hud.Owner.Loadout.E, Is.EqualTo(PlayerSkillId.Bomb));
            Assert.That(emptyMark.isActiveAndEnabled, Is.True);
        }
        finally{if(mouse.added)UnityEngine.InputSystem.InputSystem.RemoveDevice(mouse);}
        yield return new ExitPlayMode();

        static IEnumerator WaitForTravel(System.Threading.Tasks.Task travel)
        {
            float deadline = Time.realtimeSinceStartup + 20;
            while (!travel.IsCompleted && Time.realtimeSinceStartup < deadline)
                yield return null;
            Assert.That(travel.IsCompleted, Is.True, "Startup/출격 이동 시간 초과");
            travel.GetAwaiter().GetResult();
        }
    }
    [UnityTest]
    public IEnumerator TacticalCameraPanZoomGoalAndClosePreservePlayerAndWorldTime()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode(); yield return null;
        yield return EnterFieldThroughTheSpaceshipExit();
        var hud=Object.FindAnyObjectByType<InitialStagePlayerHUD>(); var t=hud.Tactical;
        Object.FindAnyObjectByType<AppRoot>().DisplaySettings.SetMapViews(true, true);
        hud.LocalPlayer.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        Object.FindAnyObjectByType<ControlUnitHealth>().gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        var control=hud.LocalPlayer.GetComponent<PlayerControlState>();
        var player=t.PlayerPosition; float original=t.OutputCamera.orthographicSize;
        var stage=Object.FindAnyObjectByType<InitialStageCompositionRoot>();
        double originalRate=stage.MatchTime.Snapshot.Rate;
        var clock=Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None).OfType<IMatchDayNightCycle>().First();
        var keyboard=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
        try
        {
        yield return TapMapKey(keyboard, Key.M);
        Assert.That(t.IsOpen,Is.True,$"Field={hud.HasFieldActor}, HP={hud.LocalPlayer.curHp}, commands={control.CanIssueTurretCommands}, blocked={control.IsBlocked}");
        yield return FinishTransition(t);
        yield return null;
        Assert.That(stage.FieldTime.Snapshot.IsPaused && stage.MatchTime.Snapshot.IsPaused, Is.True);
        double time = clock.RemainingSeconds, fieldTime = stage.FieldTime.ElapsedSeconds;
        var status=hud.GetComponent<PlayerStatusPanel>();
        Assert.That(status.TryOpen(),Is.False,"전술 화면 위에 상태/스킬 트리 패널을 겹쳐 열지 않습니다.");
        Assert.That(t.CurrentCameraRect.Contains(player),Is.True,"맵 경계에서는 중심을 보정하되 플레이어를 계속 보여줍니다.");
        Assert.That(TeamHJD.Game.Presentation.Scene.CameraManager.Current.ActiveTarget.parent,Is.Null,"월드 카메라 target은 Canvas 배율과 독립적입니다.");
        Assert.That(control.CanMove||control.CanAct,Is.False); Assert.That(control.CanIssueTurretCommands,Is.True);
        var skills=Object.FindAnyObjectByType<PlayerSkillHud>();
        Assert.That(skills.IsFieldVisible && skills.GetComponent<Canvas>().enabled,Is.True,"전술 중에도 같은 Canvas의 타이머는 유지합니다.");
        Assert.That(skills.AreCombatControlsVisible,Is.False); Assert.That(skills.CombatPicker.CompactGroup.alpha,Is.Zero);
        var header=skills.GetComponentInChildren<CombatHudHeader>(true);
        float headerDeadline=Time.realtimeSinceStartup+1.5f;
        while(!header.OccupancyLabel.gameObject.activeSelf && Time.realtimeSinceStartup<headerDeadline)yield return null;
        Assert.That(header.OccupancyLabel.gameObject.activeSelf,Is.True,"확정된 점유 가능 분모가 있으면 점유율을 표시합니다.");
        double expectedPercent=100.0*t.Regions.CapturedCellCount/t.Regions.Definition.CapturableCellCount;
        string number=header.OccupancyLabel.text.TrimEnd('%');
        if(number.StartsWith("<"))Assert.That(expectedPercent,Is.GreaterThan(0).And.LessThan(.1));
        else
        {
            double displayed=double.Parse(number,System.Globalization.CultureInfo.InvariantCulture);
            Assert.That(displayed,Is.EqualTo(expectedPercent).Within(expectedPercent>0&&expectedPercent<1?.051:.501));
        }
        header.OccupancyLabel.ForceMeshUpdate(true);
        Assert.That(header.OccupancyLabel.isTextOverflowing,Is.False);
        Assert.That(((RectTransform)t.View.transform).rect.center.magnitude,Is.LessThan(.001f));
        float fit=t.OutputCamera.orthographicSize; t.Zoom(1); yield return new WaitForSecondsRealtime(.05f);
        Assert.That(t.OutputCamera.orthographicSize,Is.LessThan(fit));
        var corners=new Vector3[4]; t.View.Overview.GetWorldCorners(corners);
        var a=RectTransformUtility.WorldToScreenPoint(null,Vector3.Lerp(corners[0],corners[2],.45f));
        var b=RectTransformUtility.WorldToScreenPoint(null,Vector3.Lerp(corners[0],corners[2],.55f));
        var camera=t.CameraPosition; t.BeginPointerDrag(a,true); t.PointerDrag(a,b,b-a,true,true); t.EndPointerDrag(a,b,true);
        yield return new WaitForSecondsRealtime(t.Style.CameraMoveSeconds+.08f);
        Assert.That(Vector2.Distance(t.CameraPosition,camera),Is.GreaterThan(1));
        t.PointerClick(b,true,true); Assert.That(t.HasGoal,Is.True);
        yield return new WaitForSecondsRealtime(.2f);
        Assert.That(Vector2.Distance(t.PlayerPosition,player),Is.LessThan(.02f));
        Assert.That(clock.RemainingSeconds, Is.EqualTo(time).Within(1e-6));
        Assert.That(stage.FieldTime.ElapsedSeconds, Is.EqualTo(fieldTime).Within(1e-6));
        for(int zoom=0;zoom<24;zoom++)t.Zoom(-1);
        yield return new WaitForSecondsRealtime(t.Style.CameraZoomSeconds+.08f);
        var mapRect=t.CurrentCameraRect;
        Assert.That(mapRect.xMin,Is.GreaterThanOrEqualTo(t.WorldBounds.xMin-.02f));
        Assert.That(mapRect.xMax,Is.LessThanOrEqualTo(t.WorldBounds.xMax+.02f));
        Assert.That(mapRect.yMin,Is.GreaterThanOrEqualTo(t.WorldBounds.yMin-.02f));
        Assert.That(mapRect.yMax,Is.LessThanOrEqualTo(t.WorldBounds.yMax+.02f));
        Assert.That(t.View.WorldClip.GetComponent<RectMask2D>(),Is.Not.Null);
        yield return TapMapKey(keyboard, Key.Escape);
        yield return FinishTransition(t);
        Assert.That(t.IsOpen,Is.False); Assert.That(Object.FindAnyObjectByType<AppRoot>().Screens.Top,Is.Null,"전술 닫기의 Esc는 메뉴 열기로 다시 처리하지 않습니다.");
        Assert.That(stage.FieldTime.Snapshot.Rate,Is.EqualTo(originalRate),"Closing the map releases its temporary limit.");
        Assert.That(stage.FieldTime.Snapshot.IsPaused, Is.False);
        Assert.That(t.OutputCamera.orthographicSize,Is.EqualTo(original)); Assert.That(control.CanMove&&control.CanAct,Is.True,$"move={control.CanMove}, act={control.CanAct}, tactical={control.IsInTacticalView}, blocked={control.IsBlocked}, frame={Time.frameCount}");
        Assert.That(t.OutputCamera.rect,Is.EqualTo(new Rect(0,0,1,1)));
        Assert.That(t.View.Goal.gameObject.activeInHierarchy,Is.True);
        Assert.That(hud.IsTurretPanelOpen,Is.False);
        Assert.That(status.TryOpen(),Is.True);
        Assert.That(t.Open(),Is.False,"상태창을 확인 중에는 전술 화면을 겹쳐 열지 않습니다.");
        status.Close();
        }
        finally { if(keyboard.added) UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard); }
        yield return new ExitPlayMode();
    }
    [UnityTest]
    public IEnumerator RightDragSettingsAndFieldWaypointPreserveWorldAndRendererState()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode();yield return EnterFieldThroughTheSpaceshipExit();
        var t=Object.FindAnyObjectByType<InitialStagePlayerHUD>().Tactical;
        t.Source.LocalPlayer.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        Object.FindAnyObjectByType<ControlUnitHealth>().gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        Assert.That(t.Open(),Is.True);yield return FinishTransition(t);yield return null;
        var player=t.PlayerPosition;var original=t.SceneryRenderers.ToDictionary(r=>r,r=>r.forceRenderingOff);
        Assert.That(original.Count,Is.EqualTo(1));Assert.That(original.Keys.First().name,Is.EqualTo("Environment_Obj"));
        var physics=original.Keys.First().GetComponent<Collider2D>();bool collider=physics!=null && physics.enabled;
        bool ranges=t.ShowAllRanges,scenery=t.ShowScenery;
        try
        {
            t.View.MapSettings.onClick.Invoke();Assert.That(t.View.SettingsDrawer.gameObject.activeSelf,Is.True);
            t.SetMapVisibility(false,false,false);
            Assert.That(t.ShowAllRanges||t.ShowScenery,Is.False);
            Assert.That(original.Keys.All(r=>r.forceRenderingOff),Is.True);
            Assert.That(physics!=null && physics.enabled,Is.EqualTo(collider));
            t.View.MapSettings.onClick.Invoke();
            t.Zoom(1);
            yield return new WaitForSecondsRealtime(t.Style.CameraZoomSeconds+.1f);
            var start=(Vector2)t.OutputCamera.pixelRect.center;var delta=new Vector2(100,-50);var before=t.CameraPosition;
            var e=new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current)
            {button=UnityEngine.EventSystems.PointerEventData.InputButton.Right,position=start,pressPosition=start};
            var target=t.View.WorldGraphic.gameObject;
            UnityEngine.EventSystems.ExecuteEvents.Execute(target,e,UnityEngine.EventSystems.ExecuteEvents.pointerDownHandler);
            UnityEngine.EventSystems.ExecuteEvents.Execute(target,e,UnityEngine.EventSystems.ExecuteEvents.beginDragHandler);
            e.position=start+delta;e.delta=delta;
            UnityEngine.EventSystems.ExecuteEvents.Execute(target,e,UnityEngine.EventSystems.ExecuteEvents.dragHandler);
            UnityEngine.EventSystems.ExecuteEvents.Execute(target,e,UnityEngine.EventSystems.ExecuteEvents.endDragHandler);
            UnityEngine.EventSystems.ExecuteEvents.Execute(target,e,UnityEngine.EventSystems.ExecuteEvents.pointerClickHandler);
            yield return new WaitForSecondsRealtime(t.Style.CameraMoveSeconds+.15f);
            Assert.That(t.HasGoal,Is.False,"우클릭 드래그가 핑으로도 처리되지 않습니다.");
            Assert.That(Vector2.Distance(t.CameraPosition,before),Is.GreaterThan(.5f));
            Assert.That(Vector2.Distance(t.PlayerPosition,player),Is.LessThan(.01f));
            t.SetGoal(t.WorldBounds.max);t.Close();yield return FinishTransition(t);
            float goalDeadline=Time.realtimeSinceStartup+1;
            while(!t.View.Goal.gameObject.activeSelf && Time.realtimeSinceStartup<goalDeadline)yield return null;
            Assert.That(t.HasGoal,Is.True,$"field={t.Source.HasFieldActor}, goal={t.GoalPosition}, player={t.PlayerPosition}");
            Assert.That(t.View.Goal.gameObject.activeSelf,Is.True,$"field={t.Source.HasFieldActor}, open={t.IsOpen}");
            Assert.That(t.View.GoalPin.enabled||t.View.GoalArrow.enabled,Is.True);
            Assert.That(original.All(pair=>pair.Key.forceRenderingOff==pair.Value),Is.True,"필드 복귀 시 원래 장식 렌더 상태로 복원합니다.");
            Assert.That(t.Open(),Is.True);yield return FinishTransition(t);t.ClearGoal();Assert.That(t.HasGoal,Is.False);
        }
        finally{t.SetMapVisibility(ranges,scenery,false);t.Close();}
        yield return new ExitPlayMode();
    }
    [UnityTest]
    public IEnumerator ActiveSoloMissionCanVisitSpaceshipAndReturnWithoutReplacingPlayer()
    {
        EditorSceneManager.OpenScene(AppRoot.DefaultStage1Scene);
        yield return new EnterPlayMode();
        yield return EnterFieldThroughTheSpaceshipExit();
        var app = Object.FindAnyObjectByType<AppRoot>();
        var stageHud = Object.FindAnyObjectByType<InitialStagePlayerHUD>();
        var player = stageHud.LocalPlayer;
        var skillHud = Object.FindAnyObjectByType<PlayerSkillHud>();
        var header = skillHud.GetComponentInChildren<CombatHudHeader>(true);
        var tacticalCanvas = stageHud.Tactical.View.Canvas.transform;
        Assert.That(tacticalCanvas.Find("Spaceship Mission Status"), Is.Null);
        Assert.That(header.OccupancyLabel.text, Is.Not.Empty);
        string fieldOccupation = header.OccupancyLabel.text;
        var presence = player.GetComponent<TeamHJD.Game.Presentation.Scene.PlayerMatchPresence>();
        var match = presence.MatchId;
        var body = player.GetComponentsInChildren<Collider2D>().First(item => item.enabled && !item.isTrigger);
        var entrance = Object.FindAnyObjectByType<SpaceshipEnter>();
        var enter = entrance.EnterAsync(body);
        float deadline = Time.realtimeSinceStartup + 14;
        while (!enter.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(enter.IsCompleted, Is.True);
        enter.GetAwaiter().GetResult();
        Assert.That(presence.Location, Is.EqualTo(MatchPlayerLocation.Spaceship));
        Assert.That(presence.TimeSource.Snapshot.IsPaused, Is.True);
        Assert.That(player.gameObject.scene.path, Is.EqualTo(AppRoot.DefaultStage1Scene));
        var hub = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(AppRoot.DefaultHubScene);
        Assert.That(hub.isLoaded, Is.True);
        yield return null;
        var readout = tacticalCanvas.Find("Spaceship Mission Status");
        Assert.That(readout, Is.Not.Null);
        Assert.That(readout.gameObject.activeInHierarchy, Is.True);
        Assert.That(skillHud.GetComponent<Canvas>().enabled, Is.False);
        var clock = readout.Find("Clock").GetComponent<TMP_Text>();
        var occupancy = readout.Find("Occupancy").GetComponent<TMP_Text>();
        Assert.That(clock.text, Does.Match(@"^(DAY|NIGHT) \d{2}:\d{2}$"));
        Assert.That(clock.text, Is.EqualTo(header.ClockLabel.text));
        Assert.That(occupancy.text, Is.EqualTo(fieldOccupation));
        var fieldPlate = header.HeaderBackplate.GetComponent<CombatHudShape>();
        var shipPlate = readout.Find(header.HeaderBackplate.name).GetComponent<CombatHudShape>();
        Assert.That(shipPlate.Shape, Is.EqualTo(fieldPlate.Shape));
        Assert.That(shipPlate.Face, Is.EqualTo(fieldPlate.Face));
        Assert.That(clock.font, Is.SameAs(header.ClockLabel.font));
        Assert.That(occupancy.font, Is.SameAs(header.OccupancyLabel.font));
        Assert.That(clock.rectTransform.anchoredPosition, Is.EqualTo(header.ClockLabel.rectTransform.anchoredPosition));
        Assert.That(occupancy.rectTransform.anchoredPosition, Is.EqualTo(header.OccupancyLabel.rectTransform.anchoredPosition));
        Assert.That(((RectTransform)readout).anchoredPosition, Is.EqualTo(((RectTransform)header.transform).anchoredPosition));
        Assert.That(readout.localScale.x * stageHud.Tactical.View.Canvas.rootCanvas.scaleFactor,
            Is.EqualTo(header.transform.localScale.x * skillHud.GetComponent<Canvas>().rootCanvas.scaleFactor).Within(.001f));
        string clockAtArrival = clock.text;
        yield return new WaitForSecondsRealtime(1.1f);
        Assert.That(clock.text, Is.EqualTo(clockAtArrival), "우주선에서 기존 임무 타이머의 정지 값을 표시합니다.");
        var exit = hub.GetRootGameObjects().SelectMany(item => item.GetComponentsInChildren<SpaceshipExit>()).First();
        var leave = exit.ExitAsync(body);
        deadline = Time.realtimeSinceStartup + 14;
        while (!leave.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(leave.IsCompleted, Is.True);
        leave.GetAwaiter().GetResult();
        Assert.That(presence.MatchId, Is.EqualTo(match));
        Assert.That(presence.Location, Is.EqualTo(MatchPlayerLocation.Field));
        Assert.That(presence.TimeSource.Snapshot.IsPaused, Is.False);
        Assert.That(hub.isLoaded, Is.False);
        yield return null;
        Assert.That(readout.gameObject.activeInHierarchy, Is.False);
        Assert.That(player.transform.position.y, Is.LessThan(entrance.GetComponent<Collider2D>().bounds.min.y));
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator ActualButtonsUseTypedCommandsHostStateAndOneSubscriptionAfterReenable()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode(); yield return null;
        yield return EnterFieldThroughTheSpaceshipExit();
        var app = Object.FindAnyObjectByType<AppRoot>();
        var network = Object.FindAnyObjectByType<InitialStageNetworkBinding>();
        var hud = Object.FindAnyObjectByType<InitialStagePlayerHUD>();
        var player = Object.FindAnyObjectByType<PlayerInfo>();
        var controller = Object.FindAnyObjectByType<FieldTurretController>();
        var entities = Object.FindAnyObjectByType<TurretMatchBinding>();
        var regions = Object.FindAnyObjectByType<RegionSceneBinding>();
        var tactical = hud.Tactical;
        var view = tactical.View;
        player.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        Object.FindAnyObjectByType<ControlUnitHealth>().gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        Assert.That(tactical.Open(), Is.True);yield return FinishTransition(tactical);
        Assert.That(player.GetComponent<PlayerControlState>().CanAct, Is.False);
        Assert.That(hud.HasTurretCommandBinding, Is.True);
        hud.BindTurretCommands(hud.BoundMatchId, hud.BoundPlayerId, network.TurretCommands, network.TurretPresentation);
        Assert.That(network.TurretPresentation.Snapshot, Is.Not.Null);
        Assert.That(regions.ResetPolicy(RegionPolicyMode.Static, true), Is.True);
        FieldTurretBase turret = FindInactive(controller, default);
        CaptureCellForMap(regions,turret);
        Assert.That(turret.TryGetEntityId(out EntityId firstId), Is.True);
        player.transform.position = turret.transform.position;
        yield return new WaitForSecondsRealtime(.2f);
        Assert.That(hud.TrySelectTurret(firstId), Is.True);
        yield return AssertActivationColor(view, tactical.Style.Active);
        Click(view.ToggleTurret);
        Assert.That(turret.IsActivated, Is.True);
        Assert.That(network.TurretPresentation.Snapshot.TryGet(firstId, out var state), Is.True); Assert.That(state.IsActivated, Is.True);
        Assert.That(view.Restriction.text, Is.Not.EqualTo("적용했습니다."), "확정 결과는 공통 Alert로 전달합니다.");
        yield return new WaitForSecondsRealtime(.05f);
        var alert = Object.FindAnyObjectByType<TeamHJD.Game.Presentation.AlertStripView>();
        Assert.That(alert, Is.Not.Null);
        Assert.That(alert.Message.text, Is.EqualTo("적용했습니다."));
        yield return AssertActivationColor(view, tactical.Style.Common.Health);
        Assert.That(view.PowerValue.text, Does.Contain("회수"));
        var pause = player.GetComponent<TeamHJD.Game.Presentation.Scene.PlayerMatchPresence>().TimeSource;
        Assert.That(pause.Snapshot.IsPaused, Is.True);
        double stoppedAt = pause.ElapsedSeconds;
        Click(view.Upgrade);
        Assert.That(view.UpgradeDrawer.gameObject.activeInHierarchy, Is.True);
        yield return new WaitForSecondsRealtime(.2f);
        Assert.That(turret.IsActivated, Is.True);
        Assert.That(pause.ElapsedSeconds, Is.EqualTo(stoppedAt));
        Click(view.ToggleTurret); Assert.That(turret.IsActivated, Is.False); yield return new WaitForSecondsRealtime(.2f);

        turret = FindInactive(controller, firstId); Assert.That(turret.TryGetEntityId(out EntityId id), Is.True);
        CaptureCellForMap(regions,turret);
        player.transform.position = turret.transform.position;
        yield return new WaitForSecondsRealtime(.2f);
        Assert.That(hud.TrySelectTurret(id), Is.True);
        int level = turret.Definition.Level;
        Click(view.Upgrade); Assert.That(view.UpgradeDrawer.gameObject.activeInHierarchy, Is.True);
        Click(view.LevelUp); yield return new WaitForSecondsRealtime(.2f); turret = Resolve(entities, id);
        Assert.That(turret.Definition.Level, Is.EqualTo(level + 1));
        Assert.That(network.TurretPresentation.Snapshot.TryGet(id, out state), Is.True); Assert.That(state.Level, Is.EqualTo(level + 1));
        Click(view.LevelDown); yield return new WaitForSecondsRealtime(.2f); turret = Resolve(entities, id); Assert.That(turret.Definition.Level, Is.EqualTo(level));

        var controls = player.GetComponent<PlayerControlState>(); controls.SetInputBlocked(true);
        long sequence = network.TurretPresentation.Snapshot.ConfirmedCommandSequence;
        view.ToggleTurret.onClick.Invoke(); controls.SetInputBlocked(false);
        Assert.That(network.TurretPresentation.Snapshot.ConfirmedCommandSequence, Is.EqualTo(sequence));
        Assert.That(turret.IsActivated, Is.False);
        hud.gameObject.SetActive(false); hud.gameObject.SetActive(true);
        yield return new WaitForSecondsRealtime(.2f);
        Assert.That(hud.HasTurretCommandBinding, Is.True); Assert.That(tactical.Open(), Is.True);yield return FinishTransition(tactical); Assert.That(hud.TrySelectTurret(id), Is.True);
        sequence = network.TurretPresentation.Snapshot.ConfirmedCommandSequence;
        Click(view.ToggleTurret); Assert.That(turret.IsActivated, Is.True);
        Assert.That(network.TurretPresentation.Snapshot.ConfirmedCommandSequence, Is.EqualTo(sequence + 1));
        var controlUnit = Object.FindAnyObjectByType<ControlUnitHealth>();
        controlUnit.enabled = false;
        yield return new WaitForSecondsRealtime(.2f);
        Assert.That(network.TurretPresentation.Snapshot.Controller.IsControlUnitAvailable, Is.False);
        controlUnit.enabled = true;
        yield return new WaitForSecondsRealtime(.2f);
        Assert.That(network.TurretPresentation.Snapshot.Controller.IsControlUnitAvailable, Is.True);
        app.EndCurrentMatch(); Assert.That(hud.HasTurretCommandBinding, Is.False);
        yield return new ExitPlayMode();
    }
    [UnityTest]
    public IEnumerator CombatMenuPausesSoloWorldThroughSettingsAndShowsTheFinalHostAutoReply()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode();
        yield return ExerciseCombatMenu();
    }

    private static IEnumerator ExerciseCombatMenu()
    {
        var app = Object.FindAnyObjectByType<AppRoot>();
        var hud = Object.FindAnyObjectByType<InitialStagePlayerHUD>();
        var vitals = Object.FindAnyObjectByType<StagePlayerVitalsView>();
        var debug = Object.FindAnyObjectByType<CombatHudDebugPanel>();
        var network = Object.FindAnyObjectByType<InitialStageNetworkBinding>();
        var stage = Object.FindAnyObjectByType<InitialStageCompositionRoot>();
        float deadline = Time.realtimeSinceStartup + 3;
        while ((!hud.HasLocalActor || network.TurretPresentation.Snapshot?.Controller?.IsControlUnitAvailable != true)
            && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(hud.HasLocalActor, Is.True);
        var controlUnit = network.TurretPresentation.Snapshot.Controller;
        Assert.That(controlUnit.IsControlUnitAvailable, Is.True);
        // 직접 Stage 진입 시 시작 문에 닿아 우주선 방문이 먼저 진행될 수 있습니다.
        yield return new WaitForSecondsRealtime(.5f);
        deadline = Time.realtimeSinceStartup + 3;
        while (app.LocalInput.IsBlocked && Time.realtimeSinceStartup < deadline) yield return null;
        var skillHud = Object.FindAnyObjectByType<PlayerSkillHud>();
        var presence = vitals.Player.GetComponent<TeamHJD.Game.Presentation.Scene.PlayerMatchPresence>();
        if (presence.Location == MatchPlayerLocation.Spaceship)
        {
            Assert.That(skillHud.IsFieldVisible, Is.False);
            Assert.That(skillHud.GetComponent<Canvas>().enabled, Is.False);
            Assert.That(skillHud.Owner, Is.Not.Null, "Visibility must not detach the local actor.");
            foreach (var group in hud.GetComponentsInChildren<CombatVitalsGroup>(true)) Assert.That(group.Group.alpha, Is.Zero);
            Assert.That(debug.Panel.alpha + debug.Toast.alpha, Is.Zero);
            var exit = Object.FindAnyObjectByType<SpaceshipExit>();
            var body = vitals.Player.GetComponentsInChildren<Collider2D>().First(c => c.enabled && c.gameObject.activeInHierarchy);
            var travel = exit.ExitAsync(body);
            deadline = Time.realtimeSinceStartup + 3;
            while (!travel.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(travel.IsCompleted, Is.True);
            travel.GetAwaiter().GetResult();
            yield return null;
        }
        Assert.That(presence.Location, Is.EqualTo(MatchPlayerLocation.Field));
        Assert.That(skillHud.IsFieldVisible && skillHud.GetComponent<Canvas>().enabled, Is.True);
        deadline = Time.realtimeSinceStartup + 3;
        while (app.LocalInput.IsBlocked && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(app.LocalInput.IsBlocked, Is.False, "Field reveal must release its own input lock before Pause.");
        deadline = Time.realtimeSinceStartup + 6;
        while (!hud.Tactical.IsHudEntryComplete && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(hud.Tactical.IsHudEntryComplete, Is.True);
        var previousInput = UnityEngine.InputSystem.InputSystem.settings;
        var testInput = Object.Instantiate(previousInput);
        testInput.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
        testInput.editorInputBehaviorInPlayMode =
            UnityEngine.InputSystem.InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        UnityEngine.InputSystem.InputSystem.settings = testInput;
        var mouse = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
        var keyboard = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Keyboard>();
        keyboard.MakeCurrent();
        System.IDisposable otherLease = null;
        string feedback = null;
        System.Action<string> received = message => feedback = message;
        hud.AutoActivationFeedback += received;
        try
        {
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse, new UnityEngine.InputSystem.LowLevel.MouseState
                { position = new Vector2(Screen.width * .5f, Screen.height * .5f) });
            UnityEngine.InputSystem.InputSystem.Update();
            // 정식 Match의 CU는 로컬 호환 참조가 아니라 Host 확정 presentation에서 읽습니다.
            vitals.Player.transform.position = new Vector3((float)controlUnit.ControlUnitPosition.X + 5, (float)controlUnit.ControlUnitPosition.Y);
            var clock = Object.FindObjectsByType<MonoBehaviour>(FindObjectsSortMode.None).OfType<IMatchDayNightCycle>().First();
            var unitHealth = stage.RegionBinding.ControlUnit.GetComponent<ControlUnitHealth>();
            var unitSimulation = unitHealth.GetComponent<TeamHJD.Game.Presentation.Scene.FieldSimulationActor>();
            Assert.That(unitSimulation, Is.Not.Null, "The authored CU participates in the Stage field clock.");
            Assert.That(unitSimulation.TimeSource, Is.SameAs(stage.FieldTime));
            float unityTimeScale = Time.timeScale;
            float sceneMusicGain = app.Audio.SceneMusicGain;
            Assert.That(stage.MatchTime.Snapshot.IsPaused, Is.False);
            keyboard.MakeCurrent();
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,
                new UnityEngine.InputSystem.LowLevel.KeyboardState(UnityEngine.InputSystem.Key.Escape));
            yield return new WaitForSecondsRealtime(.08f);
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(keyboard,
                new UnityEngine.InputSystem.LowLevel.KeyboardState());
            yield return null;
            Assert.That(app.Screens.Top?.Kind, Is.EqualTo(ScreenKind.Menu));
            Assert.That(stage.MatchTime.Snapshot.IsPaused && stage.FieldTime.Snapshot.IsPaused, Is.True);
            double matchSeconds = stage.MatchTime.ElapsedSeconds;
            double fieldSeconds = stage.FieldTime.ElapsedSeconds;
            double time = clock.RemainingSeconds;
            int pausedHp = unitHealth.CurrentHealth;
            yield return new WaitForSecondsRealtime(.15f);
            Assert.That(debug.Panel.alpha, Is.Zero, "The old Pause Debug panel stays hidden.");
            Assert.That(Object.FindObjectsByType<AppPanelView>(FindObjectsSortMode.None)
                .Single(v => v.name == "Screen:Menu").Title.text, Is.EqualTo("일시정지"));
            Assert.That(Time.timeScale, Is.EqualTo(unityTimeScale), "Menu animations and Unity networking keep their time source.");
            Assert.That(unitHealth.ApplyDamage(1), Is.False);
            Assert.That(unitHealth.CurrentHealth, Is.EqualTo(pausedHp));

            long sequence = network.TurretPresentation.Snapshot.ConfirmedCommandSequence;
            var auto = OpenDebugAuto();
            yield return new WaitForSecondsRealtime(.15f);
            Assert.That(stage.MatchTime.ElapsedSeconds, Is.EqualTo(matchSeconds).Within(1e-6));
            Assert.That(stage.FieldTime.ElapsedSeconds, Is.EqualTo(fieldSeconds).Within(1e-6));
            Assert.That(clock.RemainingSeconds, Is.EqualTo(time).Within(1e-6), "The Settings child has not released the pause.");
            Assert.That(app.Audio.PauseMusicMix, Is.EqualTo(1).Within(.01f));
            Assert.That(app.Audio.SceneMusicGain, Is.EqualTo(sceneMusicGain));
            foreach (var source in app.Audio.GameplayMusic.Sources)
            {
                var filter = source.GetComponent<AudioLowPassFilter>();
                Assert.That(filter.enabled, Is.True);
                Assert.That(filter.cutoffFrequency, Is.EqualTo(3200).Within(30));
            }
            otherLease = app.LocalInput.Acquire("HUD v6 unrelated test lease");
            auto.onClick.Invoke();
            yield return new WaitForSecondsRealtime(.3f);
            Assert.That(app.Screens.Top, Is.Null);
            Assert.That(app.Audio.PauseMusicMix, Is.Zero.Within(.01f));
            Assert.That(app.Audio.GameplayMusic.Sources.All(source => !source.GetComponent<AudioLowPassFilter>().enabled), Is.True);
            Assert.That(app.LocalInput.IsBlocked, Is.True, "Closing this menu must preserve another owner's lease.");
            Assert.That(stage.MatchTime.Snapshot.IsPaused, Is.False, "An unrelated input-only lock does not keep the game paused.");
            Assert.That(stage.MatchTime.ElapsedSeconds, Is.GreaterThan(matchSeconds));
            Assert.That(stage.FieldTime.ElapsedSeconds, Is.GreaterThan(fieldSeconds));
            Assert.That(clock.RemainingSeconds, Is.LessThan(time));
            Assert.That(unitHealth.ApplyDamage(1), Is.True, "The actual CU damage path works again after resuming.");
            Assert.That(network.TurretPresentation.Snapshot.ConfirmedCommandSequence, Is.EqualTo(sequence));
            Assert.That(feedback, Does.Contain("현재는 요청할 수 없습니다"));
            otherLease.Dispose(); otherLease = null;
            yield return null;

            Assert.That(app.Screens.ShowMenu(), Is.Not.Null);
            yield return new WaitForSecondsRealtime(.35f);
            feedback = null;
            OpenDebugAuto().onClick.Invoke();
            yield return new WaitForSecondsRealtime(.2f);
            Assert.That(app.Screens.Top, Is.Null);
            Assert.That(app.LocalInput.IsBlocked, Is.False);
            Assert.That(feedback == "자동 활성화가 시작되었습니다." || feedback == "자동 활성화 요청이 거절되었습니다.",
                Is.True, "The synchronous Host reply must survive the submit handler: " + feedback);
            Assert.That(debug.ToastLabel.text, Is.Empty, "공통 Alert와 별도 디버그 토스트를 중복 표시하지 않습니다.");
            var previousSelection = UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject;
            app.Screens.ShowMenu();
            var menuView = Object.FindObjectsByType<TeamHJD.Game.Presentation.AppPanelView>(FindObjectsSortMode.None).First(v => v.name == "Screen:Menu");
            Assert.That(menuView.Secondary.gameObject.activeSelf, Is.False, "일반 Pause 메뉴에서는 우주선 귀환을 숨깁니다.");
            Assert.That(menuView.Secondary.interactable, Is.False);
            Assert.That(menuView.Settings.navigation.selectOnDown, Is.Not.SameAs(menuView.Secondary));
            menuView.Secondary.onClick.Invoke();
            Assert.That(app.Screens.Top.Kind, Is.EqualTo(ScreenKind.Menu), "숨겨진 버튼의 이벤트가 씬 이동을 시작하면 안 됩니다.");
            UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(menuView.Settings.gameObject);
            app.Screens.ShowSettings();
            // TestRunner can resume before this frame's LateUpdate, which projects the screen stack.
            yield return new WaitForSecondsRealtime(.05f);
            Assert.That(debug.Panel.alpha + debug.Toast.alpha, Is.Zero, "Settings covers both debug controls and their toast.");
            Assert.That(app.Screens.Back(), Is.True);
            Assert.That(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject, Is.SameAs(menuView.Settings.gameObject), "Back restores the selected menu action.");
            Assert.That(stage.MatchTime.Snapshot.IsPaused, Is.True);
            Assert.That(app.Screens.Back(), Is.True);
            Assert.That(stage.MatchTime.Snapshot.IsPaused, Is.False);
            Assert.That(UnityEngine.EventSystems.EventSystem.current.currentSelectedGameObject, Is.SameAs(previousSelection), "A covered menu must retain its original external selection.");
        }
        finally
        {
            hud.AutoActivationFeedback -= received;
            otherLease?.Dispose();
            if (mouse.added) UnityEngine.InputSystem.InputSystem.RemoveDevice(mouse);
            if (keyboard.added) UnityEngine.InputSystem.InputSystem.RemoveDevice(keyboard);
            UnityEngine.InputSystem.InputSystem.settings = previousInput;
            Object.DestroyImmediate(testInput);
        }

        Button OpenDebugAuto()
        {
            app.Screens.ShowSettings();
            var settings = Object.FindAnyObjectByType<AppSettingsView>();
            settings.GetComponentsInChildren<Button>().Single(b => b.name == "Debug").onClick.Invoke();
            return settings.GetComponentsInChildren<Button>().Single(b => b.name == "터렛 자동 활성화");
        }
    }

    [UnityTest]
    public IEnumerator MinimapOwnsHoverWheelAndDoubleClickWithoutSwitchingWeaponsOrFiring()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode();
        yield return EnterFieldThroughTheSpaceshipExit();
        var app = Object.FindAnyObjectByType<AppRoot>();
        var hud = Object.FindAnyObjectByType<InitialStagePlayerHUD>();
        var tactical = hud.Tactical;
        var player = hud.LocalPlayer;
        player.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        Object.FindAnyObjectByType<ControlUnitHealth>().gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        app.DisplaySettings.SetMapViews(true, false);
        yield return new WaitForSecondsRealtime(.35f);

        var map = tactical.View.GetComponentInChildren<LocalMinimapGraphic>();
        var aim = player.GetComponent<PlayerWeaponSelection>();
        var attack = player.GetComponent<PlayerAttack>();
        var originalWeapon = aim.CurrentWeapon;
        float originalRadius = map.Radius;
        var beforeInput = UnityEngine.InputSystem.InputSystem.settings;
        var testInput = Object.Instantiate(beforeInput);
        testInput.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
        testInput.editorInputBehaviorInPlayMode =
            UnityEngine.InputSystem.InputSettings.EditorInputBehaviorInPlayMode.AllDeviceInputAlwaysGoesToGameView;
        UnityEngine.InputSystem.InputSystem.settings = testInput;
        var mouse = UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
        int attacks = 0;
        void CountAttack() => attacks++;
        void Send(Vector2 position, float wheel = 0, bool down = false)
        {
            mouse.MakeCurrent();
            UnityEngine.InputSystem.InputSystem.QueueStateEvent(mouse,
                new UnityEngine.InputSystem.LowLevel.MouseState
                {
                    position = position,
                    scroll = Vector2.up * wheel,
                    buttons = (ushort)(down ? 1 : 0)
                });
        }

        IEnumerator HoldPointer(Vector2 position, float seconds, bool down = false)
        {
            float end = Time.realtimeSinceStartup + seconds;
            do
            {
                Send(position, down: down);
                yield return null;
            } while (Time.realtimeSinceStartup < end);
        }

        attack.AttackPerformed += CountAttack;
        try
        {
            Vector2 center = RectTransformUtility.WorldToScreenPoint(null, map.transform.position);
            yield return HoldPointer(center, .1f);
            Assert.That(map.IsHovered, Is.True, "실제 InputSystemUIInputModule이 원 내부의 hover를 처리합니다.");
            Assert.That(map.transform.Find("Map zoom help"), Is.Null);
            Assert.That(map.rectTransform.rect.width, Is.EqualTo(208 * 1.3f).Within(.01f));
            Send(center);
            UnityEngine.InputSystem.InputSystem.Update();
            Assert.That(GameInput.IsPointerOverUi(), Is.True,
                $"input={GameInput.PointerPosition}, expected={center}, device={UnityEngine.InputSystem.Mouse.current?.deviceId}, fixture={mouse.deviceId}");
            Send(center, wheel: 120);
            yield return null;
            yield return HoldPointer(center, .25f);
            Assert.That(map.Radius, Is.LessThan(originalRadius * .9f));
            Assert.That(aim.CurrentWeapon, Is.EqualTo(originalWeapon));

            Send(center, wheel: -120);
            yield return null;
            yield return HoldPointer(center, .25f);
            Assert.That(map.Radius, Is.EqualTo(originalRadius).Within(.2f));
            Send(center, wheel: 120);
            yield return null;
            yield return HoldPointer(center, .25f);
            Assert.That(map.Radius, Is.LessThan(originalRadius * .9f));
            yield return HoldPointer(center, .04f, down: true);
            yield return HoldPointer(center, .60f);
            Assert.That(map.Radius, Is.EqualTo(originalRadius).Within(.2f));
            Assert.That(attacks, Is.Zero, "미니맵 클릭은 실제 PlayerAttack까지 전달되지 않습니다.");

            Vector2 Edge(float factor) => RectTransformUtility.WorldToScreenPoint(null,
                map.rectTransform.TransformPoint(Vector2.right * map.rectTransform.rect.xMax * factor));
            yield return HoldPointer(Edge(.99f), .21f);
            Assert.That(map.IsHovered, Is.True);
            Assert.That(map.Focus, Is.EqualTo(1).Within(.01f));
            Assert.That(map.Raycast(Edge(1.01f), null), Is.False);
            yield return HoldPointer(Edge(1.01f), .21f);
            Assert.That(map.IsHovered, Is.False);
            Assert.That(map.Focus, Is.Zero.Within(.01f));

            Vector2 outside = RectTransformUtility.WorldToScreenPoint(null,
                map.rectTransform.TransformPoint(map.rectTransform.rect.max * .9f));
            Send(outside, wheel: 120);
            yield return null;
            yield return HoldPointer(outside, .25f);
            Assert.That(map.IsHovered, Is.False);
            Assert.That(map.Radius, Is.EqualTo(originalRadius).Within(.2f),
                "원형 표시 밖에서는 미니맵 줌을 가져가지 않습니다.");
            for (int click = 0; click < 2; click++)
            {
                yield return HoldPointer(center, .04f, down: true);
                yield return HoldPointer(center, .04f);
            }
            yield return FinishTransition(tactical);
            Assert.That(tactical.IsOpen, Is.True);
            tactical.Close();
            yield return FinishTransition(tactical);
        }
        finally
        {
            attack.AttackPerformed -= CountAttack;
            if (mouse.added) UnityEngine.InputSystem.InputSystem.RemoveDevice(mouse);
            UnityEngine.InputSystem.InputSystem.settings = beforeInput;
            Object.DestroyImmediate(testInput);
        }
        yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator SharedFieldSightSurvivesMapPanAndDebugNeverExplores()
    {
        EditorSceneManager.OpenScene("Assets/Scenes/Gameplay/Stage_1.unity");
        yield return new EnterPlayMode();
        yield return EnterFieldThroughTheSpaceshipExit();
        var app = Object.FindAnyObjectByType<AppRoot>();
        var tactical = Object.FindAnyObjectByType<InitialStagePlayerHUD>().Tactical;
        var actor = tactical.Source.LocalPlayer;
        actor.gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        Object.FindAnyObjectByType<ControlUnitHealth>().gameObject.AddComponent<TeamHJD.Game.Presentation.Scene.DebugDamageProtection>();
        app.DisplaySettings.SetMapViews(true, false);
        yield return new WaitForSecondsRealtime(.35f);

        Assert.That(tactical.UsesSharedFieldSight, Is.True);
        Assert.That(tactical.FieldVisibilityAt(tactical.PlayerPosition), Is.EqualTo(FieldVisibilityState.Current));
        var material = Resources.Load<Material>("Core/FieldMapMaterial");
        Assert.That(material, Is.Not.Null);
        Assert.That(ShaderUtil.ShaderHasError(material.shader), Is.False);
        var minimap = tactical.View.transform.Find("Local minimap");
        Assert.That(minimap != null && minimap.gameObject.activeInHierarchy, Is.True);
        var mapGraphic = minimap.GetComponent<LocalMinimapGraphic>();
        var mapCenter = RectTransformUtility.WorldToScreenPoint(null, minimap.position);
        Assert.That(mapGraphic.raycastTarget && mapGraphic.Raycast(mapCenter, null), Is.True);
        var outsideCircle = RectTransformUtility.WorldToScreenPoint(null,
            minimap.TransformPoint(mapGraphic.rectTransform.rect.max * .9f));
        Assert.That(mapGraphic.Raycast(outsideCircle, null), Is.False);
        Vector2 originalXY = tactical.PlayerPosition;
        Vector2 other = tactical.Turrets.Select(TacticalCommandController.Point)
            .Where(p => tactical.FieldVisibilityAt(p) == FieldVisibilityState.Unseen)
            .OrderByDescending(p => (p - originalXY).sqrMagnitude)
            .First();
        Assert.That(tactical.FieldVisibilityAt(other), Is.EqualTo(FieldVisibilityState.Unseen));

        Assert.That(tactical.Open(), Is.True);
        yield return FinishTransition(tactical);
        Assert.That(tactical.View.Overview.gameObject.activeSelf, Is.False);
        Assert.That(minimap.gameObject.activeSelf, Is.False);
        Assert.That(tactical.CurrentCameraRect.Contains(originalXY), Is.True);
        Assert.That(tactical.CurrentCameraRect.width, Is.LessThanOrEqualTo(tactical.WorldBounds.width + .1f));
        Assert.That(tactical.CurrentCameraRect.height, Is.LessThanOrEqualTo(tactical.WorldBounds.height + .1f));
        for (int step = 0; step < 4; step++) tactical.Zoom(1);
        yield return new WaitForSecondsRealtime(.25f);
        Vector2 pointer = tactical.OutputCamera.pixelRect.center;
        Vector2 beforePan = tactical.CameraPosition;
        Vector2 towardCenter = tactical.WorldBounds.center - beforePan;
        Vector2 drag = towardCenter.sqrMagnitude > .1f ? -towardCenter.normalized * 120f : new Vector2(70, 100);
        tactical.BeginPointerDrag(pointer, false);
        tactical.PointerDrag(pointer, pointer + drag, drag, false, false);
        yield return new WaitForSecondsRealtime(.3f);
        Assert.That(tactical.FieldVisibilityAt(other), Is.EqualTo(FieldVisibilityState.Unseen));
        Assert.That(Vector2.Distance(tactical.CameraPosition, beforePan), Is.GreaterThan(1f));
        tactical.Close();
        yield return FinishTransition(tactical);

        app.Screens.ShowMenu();
        app.Screens.ShowSettings();
        yield return new WaitForSecondsRealtime(.3f);
        var settings = Object.FindAnyObjectByType<AppSettingsView>();
        Assert.That(settings, Is.Not.Null);
        var miniOption = settings.GetComponentsInChildren<Button>()
            .Single(b => b.name == "Field minimap");
        miniOption.onClick.Invoke();
        Assert.That(app.DisplaySettings.ShowFieldMinimap, Is.False);
        Assert.That(app.DisplaySettings.ShowTacticalOverview, Is.False);
        settings.GetComponentsInChildren<Button>().Single(b => b.name == "Debug").onClick.Invoke();
        var reveal = settings.GetComponentsInChildren<Button>()
            .Single(b => b.name == "Reveal field");
        Assert.That(reveal.interactable, Is.True);
        reveal.onClick.Invoke();
        Assert.That(app.DisplaySettings.RevealFieldForDebug, Is.True);
        Assert.That(tactical.FieldVisibilityAt(other), Is.EqualTo(FieldVisibilityState.Unseen));
        reveal.onClick.Invoke();
        Assert.That(app.DisplaySettings.RevealFieldForDebug, Is.False);
        var cycle = Object.FindAnyObjectByType<MatchDayNightCycle>();
        var phase = cycle.Phase;
        var advance = settings.GetComponentsInChildren<Button>().Single(b => b.name == "낮·밤 전환");
        Assert.That(advance.interactable, Is.True, "Stage_1 provides the current Host time source.");
        advance.onClick.Invoke();
        Assert.That(cycle.Phase, Is.Not.EqualTo(phase));
        phase = cycle.Phase;
        var weather = cycle.GetComponent<Map.WeatherManager>();
        int weatherUpdates = 0;
        void OnWeather() => weatherUpdates++;
        weather.Changed += OnWeather;
        var reset = settings.GetComponentsInChildren<Button>().Single(b => b.name == "날씨와 시간 초기화");
        reset.onClick.Invoke();
        weather.Changed -= OnWeather;
        Assert.That(cycle.Phase, Is.EqualTo(phase));
        Assert.That(cycle.RemainingSeconds, Is.GreaterThan(299));
        Assert.That(weatherUpdates, Is.EqualTo(1));
        VerifyResetWithClockOnly(app, tactical.Source);
        settings.Back.onClick.Invoke();
        app.Screens.Back();
        Assert.That(app.DisplaySettings.ShowFieldMinimap, Is.True, "Cancel must restore the preview option.");

        Vector3 original = actor.transform.position;
        var body = actor.GetComponent<Rigidbody2D>();
        body.position = other;
        actor.transform.position = (Vector3)other + Vector3.forward * original.z;
        Physics2D.SyncTransforms();
        tactical.OutputCamera.GetComponent<TeamHJD.Game.Presentation.Scene.MatchCameraFollow>().SnapToTarget();
        yield return new WaitForSecondsRealtime(.45f);
        Assert.That(tactical.FieldVisibilityAt(other), Is.EqualTo(FieldVisibilityState.Current),
            $"실제 위치 {tactical.PlayerPosition}, Field {tactical.Source.HasFieldActor}, actor HP {actor.curHp}, target {other}");
        body.position = original;
        actor.transform.position = original;
        Physics2D.SyncTransforms();
        yield return new WaitForSecondsRealtime(.35f);
        Assert.That(tactical.FieldVisibilityAt(other), Is.EqualTo(FieldVisibilityState.Remembered));
        yield return new ExitPlayMode();
    }

    private static void VerifyResetWithClockOnly(AppRoot app, InitialStagePlayerHUD stage)
    {
        var fixture = new GameObject("Clock-only debug fixture");
        try
        {
            var cycle = fixture.AddComponent<MatchDayNightCycle>();
            var panel = fixture.AddComponent<CombatHudDebugPanel>();
            panel.Stage = stage;
            // 같은 Stage의 실제 설정 패널에서 날씨가 선택 의존성이 되는 경우만 재현합니다.
            const System.Reflection.BindingFlags fields = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            typeof(CombatHudDebugPanel).GetField("_app", fields).SetValue(panel, app);
            typeof(CombatHudDebugPanel).GetField("_dayNight", fields).SetValue(panel, cycle);
            var clock = new ManualDebugClock();
            using var authority = cycle.BindAuthority(stage.BoundMatchId, clock, 0, () => true, default);
            clock.ElapsedSeconds = 20;
            Assert.That(cycle.RemainingSeconds, Is.EqualTo(280).Within(.01));
            Assert.That(panel.CanChangeWeather, Is.True);
            panel.ResetWeather();
            Assert.That(cycle.RemainingSeconds, Is.EqualTo(300).Within(.01));
            Assert.That(cycle.Phase, Is.EqualTo(DayNightPhase.Day));
        }
        finally { Object.DestroyImmediate(fixture); }
    }

    private sealed class ManualDebugClock : IMatchClock
    {
        public double ElapsedSeconds { get; set; }
    }

    private static IEnumerator FinishTransition(TacticalCommandController t)
    {
        float deadline=Time.realtimeSinceStartup+2;
        while(t.IsTransitioning && Time.realtimeSinceStartup<deadline)yield return null;
        Assert.That(t.IsTransitioning,Is.False,"전체 막과 중앙 파동 뒤 UI 전환이 완료되어야 합니다.");
        // 닫기를 확정한 프레임의 입력 누출 방지까지 지난 정상 Player 업데이트를 기다립니다.
        yield return new WaitForSecondsRealtime(.06f);
    }

    private static void CaptureCellForMap(RegionSceneBinding regions,FieldTurretBase turret)
    {
        var snapshot=regions.Source.Snapshot;var p=turret.transform.position;
        Assert.That(snapshot.Definition.TryGetCellIndex(new BattlefieldPoint(p.x,p.y),out int cell),Is.True);
        // 점유 완료 뒤의 명령 경로를 검사하는 명시적 Host 복원 fixture입니다.
        regions.RestoreCheckpoint(snapshot.Definition,RegionPolicyMode.Static,
            snapshot.CapturedCells.Select((c,i)=>(c,i)).Where(x=>x.c).Select(x=>x.i).Append(cell).Distinct().ToArray(),
            snapshot.Definition.RegionIds.Where(x=>x>0).Distinct().ToArray());
    }

    private IEnumerator EnterFieldThroughTheSpaceshipExit(bool waitForHud = true)
    {
        // OS 포인터가 스킬 도크 위에 남아 있어도 Scene 검사의 준비 UI를 열지 않도록 격리합니다.
        foreach(var device in UnityEngine.InputSystem.InputSystem.devices.OfType<UnityEngine.InputSystem.Pointer>().ToArray())
            if(device.enabled){_mutedPointers.Add(device);UnityEngine.InputSystem.InputSystem.DisableDevice(device);}
        _fixturePointer=UnityEngine.InputSystem.InputSystem.AddDevice<UnityEngine.InputSystem.Mouse>();
        _fixturePointer.MakeCurrent();
        var vitals = Object.FindAnyObjectByType<StagePlayerVitalsView>();
        float deadline = Time.realtimeSinceStartup + 4;
        while ((vitals.Player == null || Object.FindAnyObjectByType<SpaceshipExit>() == null) && Time.realtimeSinceStartup < deadline)
            yield return null;
        Assert.That(vitals.Player, Is.Not.Null);
        yield return new WaitForSecondsRealtime(.5f);
        var app = Object.FindAnyObjectByType<AppRoot>();
        deadline = Time.realtimeSinceStartup + 4;
        while (app.LocalInput.IsBlocked && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(app.LocalInput.IsBlocked, Is.False, "Finish the automatic entrance fade before requesting the normal exit.");
        var presence = vitals.Player.GetComponent<TeamHJD.Game.Presentation.Scene.PlayerMatchPresence>();
        if (presence.Location == MatchPlayerLocation.Spaceship)
        {
            var exit = Object.FindAnyObjectByType<SpaceshipExit>();
            var body = vitals.Player.GetComponentsInChildren<Collider2D>().First(c => c.enabled && c.gameObject.activeInHierarchy);
            var travel = exit.ExitAsync(body);
            deadline = Time.realtimeSinceStartup + 4;
            while (!travel.IsCompleted && Time.realtimeSinceStartup < deadline) yield return null;
            Assert.That(travel.IsCompleted, Is.True); travel.GetAwaiter().GetResult();
            yield return null;
        }
        Assert.That(presence.Location, Is.EqualTo(MatchPlayerLocation.Field));
        // 앞선 검사/에디터의 포인터가 하단 스킬 열기 영역에 남으면 준비 UI가 정상적으로 조작을 막습니다.
        var mouse = _fixturePointer;
        if (mouse != null) UnityEngine.InputSystem.InputSystem.QueueDeltaStateEvent(mouse.position, new Vector2(Screen.width * .5f, Screen.height * .8f));
        vitals.Player.GetComponent<PlayerSkillController>()?.CloseSelection();
        yield return new WaitForSecondsRealtime(.4f);
        Assert.That(Object.FindAnyObjectByType<PlayerSkillHud>().IsOpen, Is.False);
        if(waitForHud)
        {
            var intro=Object.FindAnyObjectByType<InitialStagePlayerHUD>().GetComponent<CombatHudIntro>();
            deadline=Time.realtimeSinceStartup+6;
            while(!intro.Completed && Time.realtimeSinceStartup<deadline)yield return null;
            Assert.That(intro.Completed,Is.True,"전술 조작 검사는 HUD 진입 연출이 완료된 뒤 시작합니다.");
        }
    }
    private static FieldTurretBase FindInactive(FieldTurretController controller, EntityId exclude)
    {
        foreach (FieldTurretBase turret in FieldTurretInstanceRegistry.GetAll())
            if (controller.OwnsTurret(turret) && !turret.IsDestroyed && !turret.IsLocked && !turret.IsActivated && !turret.IsCoolingDown && turret.TryGetEntityId(out var id) && id != exclude && turret.Definition.Level == 1)
                return turret;
        Assert.Fail("No inactive level-one test turret."); return null;
    }
    private static FieldTurretBase Resolve(TurretMatchBinding entities, EntityId id)
    {
        Assert.That(entities.TryResolveLocalId(id, out int localId), Is.True);
        Assert.That(FieldTurretInstanceRegistry.TryGet(localId, out var turret), Is.True); return turret;
    }
    private static Button ButtonOf(Object view, string property) => (Button)new SerializedObject(view).FindProperty(property).objectReferenceValue;
    private static IEnumerator AssertActivationColor(TacticalHudView view, Color expected)
    {
        var label = view.ToggleLabel;
        var feedback = view.ToggleTurret.GetComponent<TeamHJD.Game.Presentation.UiButtonFeedback>();
        var pointer = new UnityEngine.EventSystems.PointerEventData(UnityEngine.EventSystems.EventSystem.current);
        feedback.OnPointerEnter(pointer);
        for (int i = 0; i < 8; i++) { yield return null; Assert.That(label.color, Is.EqualTo(expected), "Hover must preserve the activation state's text color."); }
        feedback.OnPointerExit(pointer);
        for (int i = 0; i < 4; i++) { yield return null; Assert.That(label.color, Is.EqualTo(expected)); }
    }
    private static void Click(Button button)
    { Assert.That(button.interactable, Is.True, button.name); button.onClick.Invoke(); }
    private static string Text(Object view, string property) => ((TMP_Text)new SerializedObject(view).FindProperty(property).objectReferenceValue).text;
}
