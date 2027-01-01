using System.Collections;
using System.Linq;
using NUnit.Framework;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.Rendering;
using UnityEngine.TestTools;
using UnityEngine.Tilemaps;
using UnityEngine.UI;

public sealed class StageTerrainCaptureTests
{
    [UnityTearDown]
    public IEnumerator TearDown()
    {
        Object.FindAnyObjectByType<AppRoot>()?.EndCurrentMatch();
        if (Application.isPlaying) yield return new ExitPlayMode();
    }

    [UnityTest]
    public IEnumerator StageViewsShareTerrainAndZoomReusesItsOwnWindow()
    {
        if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            Assert.Ignore("실제 지형 렌더링에는 그래픽 장치가 필요합니다.");
        EditorSceneManager.OpenScene(AppRoot.DefaultStage1Scene);
        yield return new EnterPlayMode();

        var app = Object.FindAnyObjectByType<AppRoot>();
        var vitals = Object.FindAnyObjectByType<StagePlayerVitalsView>();
        yield return Until(() => app.IsInitialized && vitals.Player != null && !app.LocalInput.IsBlocked);
        var actor = vitals.Player;
        if (actor.GetComponent<PlayerMatchPresence>().Location == MatchPlayerLocation.Spaceship)
        {
            var body = actor.GetComponentsInChildren<Collider2D>().First(c => c.enabled && !c.isTrigger);
            var task = Object.FindAnyObjectByType<SpaceshipExit>().ExitAsync(body);
            yield return Until(() => task.IsCompleted);
            task.GetAwaiter().GetResult();
        }
        var map = Object.FindAnyObjectByType<InitialStagePlayerHUD>().Tactical;
        yield return Until(() => map.IsHudEntryComplete && map.UsesSharedFieldSight);
        yield return CheckTerrainAndCamera(app, actor, map);
    }

    private static IEnumerator CheckCursorZoom(TacticalCommandController map)
    {
        var surface = map.View.GetComponentsInChildren<TacticalMapPointer>().Single(p => !p.IsOverview);
        var events = EventSystem.current;
        var camera = map.OutputCamera;
        float tick = ((InputSystemUIInputModule)events.currentInputModule).scrollDeltaPerTick;
        var cursor = camera.pixelRect.center + Vector2.Scale(camera.pixelRect.size, new Vector2(.22f, -.18f));
        Vector2 world = map.ScreenToWorld(cursor);
        float initial = camera.orthographicSize;
        void Wheel(Vector2 point, float ticks)
        {
            var e = new PointerEventData(events) { position = point, scrollDelta = Vector2.up * (ticks * tick) };
            Assert.That(ExecuteEvents.Execute(surface.gameObject, e, ExecuteEvents.scrollHandler), Is.True);
        }
        void CheckPivot()
        {
            float error = Vector2.Distance(camera.WorldToScreenPoint(world), cursor);
            Assert.That(error, Is.LessThan(1f), "줌 도중 커서 아래의 월드 좌표가 이동했습니다.");
        }

        Wheel(camera.pixelRect.max + Vector2.one, 1);
        yield return new WaitForSecondsRealtime(map.Style.CameraZoomSeconds + .05f);
        Assert.That(camera.orthographicSize, Is.EqualTo(initial).Within(.001f));
        for (int i = 0; i < 5; i++)
        {
            Wheel(cursor, .5f);
            yield return null;
            CheckPivot();
        }
        Assert.That(camera.orthographicSize, Is.LessThan(initial), "연속 입력이 끝나기 전에도 줌이 진행되어야 합니다.");
        yield return new WaitForSecondsRealtime(map.Style.CameraZoomSeconds + .05f);
        float close = initial / Mathf.Pow(map.Style.ZoomStep, 2.5f);
        Assert.That(camera.orthographicSize, Is.EqualTo(close).Within(.01f));
        CheckPivot();
        Wheel(cursor, -20);
        yield return new WaitForSecondsRealtime(map.Style.CameraZoomSeconds + .05f);
        Assert.That(camera.orthographicSize, Is.EqualTo(close * map.Style.ZoomStep).Within(.01f));
        CheckPivot();
    }

    private static IEnumerator CheckTerrainAndCamera(AppRoot app, PlayerInfo actor, TacticalCommandController map)
    {
        var settings = app.DisplaySettings;
        bool oldMini = settings.ShowFieldMinimap;
        bool oldOverview = settings.ShowTacticalOverview;
        bool oldDetail = settings.ShowTerrainDetail;
        try
        {
            settings.SetMapViews(true, true);
            settings.ShowTerrainDetail = true;
            yield return null;
            Material Layer(string name) => map.View.GetComponentsInChildren<RawImage>(true)
                .Single(image => image.name == name).material;
            var mini = Layer("Local minimap");
            var terrain = mini.GetTexture("_TerrainTex") as RenderTexture;
            Assert.That(terrain != null && terrain.IsCreated(), Is.True, "Stage_1에서 고정 이미지로 대체되면 안 됩니다.");
            var ground = mini.GetTexture("_GroundTex") as RenderTexture;
            Assert.That(ground != null && ground.IsCreated() && ground.useMipMap, Is.True);
            Assert.That(ground, Is.Not.SameAs(terrain), "축소 지형에 Forest 타일을 섞으면 안 됩니다.");
            Assert.That(mini.GetFloat("_TerrainBlur"), Is.InRange(.3f, 1f));
            Assert.That(map.Open(), Is.True);
            yield return Until(() => !map.IsTransitioning);
            yield return null;

            var mapLayer = Layer("Shared tactical terrain");
            Assert.That(mapLayer.GetTexture("_GroundTex"), Is.SameAs(ground));
            Assert.That(Layer("Shared overview terrain").GetFloat("_TerrainBlur"), Is.EqualTo(1f));
            Assert.That(mapLayer.GetTexture("_TerrainTex"), Is.SameAs(terrain));
            Assert.That(Layer("Shared overview terrain").GetTexture("_TerrainTex"), Is.SameAs(terrain));
            Assert.That(mapLayer.GetVector("_TerrainBounds"), Is.EqualTo(mini.GetVector("_TerrainBounds")));
            yield return CheckCursorZoom(map);
            for (int i = 0; i < 10; i++) map.Zoom(1);
            yield return Until(() => mapLayer.GetFloat("_DetailWeight") > .99f);
            yield return new WaitForSecondsRealtime(.4f);
            var close = mapLayer.GetTexture("_DetailTex") as RenderTexture;
            Assert.That(close != null && close.IsCreated(), Is.True);
            Assert.That(close, Is.Not.SameAs(terrain));
            Vector4 cover = mapLayer.GetVector("_DetailBounds");
            var window = new Rect(cover.x, cover.y, cover.z, cover.w);
            Assert.That(window.Contains(map.CurrentCameraRect.min) && window.Contains(map.CurrentCameraRect.max), Is.True);
            // URP 동기 렌더 요청에서는 updateCount가 다시 그린 횟수와 일치하지 않는다.
            // 세 캐시에 표시색을 남겨 평상시에는 유지되고 정렬 변경 시에만 지워지는지 직접 확인한다.
            HasMarker(terrain, write: true);
            HasMarker(ground, write: true);
            HasMarker(close, write: true);
            yield return new WaitForSecondsRealtime(.25f);
            Assert.That(HasMarker(terrain), Is.True, "정지한 지도의 전체 지형을 다시 그렸습니다.");
            Assert.That(HasMarker(ground), Is.True, "정지한 지도의 바닥을 다시 그렸습니다.");
            Assert.That(HasMarker(close), Is.True, "정지한 지도의 확대 지형을 다시 그렸습니다.");

            // 같은 Order in Layer라도 Sorting Layer가 바뀌면 두 배율에서 모두 정렬을 다시 그려야 한다.
            var layer = Object.FindObjectsByType<TilemapRenderer>(FindObjectsSortMode.None)
                .First(t => t.gameObject.scene == actor.gameObject.scene && t.enabled);
            int originalLayer = layer.sortingLayerID;
            int order = layer.sortingOrder;
            try
            {
                layer.sortingLayerID = SortingLayer.layers.First(l => l.id != originalLayer).id;
                Assert.That(layer.sortingOrder, Is.EqualTo(order));
                yield return new WaitForSecondsRealtime(.35f);
                Assert.That(HasMarker(terrain), Is.False, "전체 지형 갱신 누락");
                Assert.That(HasMarker(ground), Is.False, "바닥 지형 갱신 누락");
                Assert.That(HasMarker(close), Is.False, "확대 지형 갱신 누락");
            }
            finally { layer.sortingLayerID = originalLayer; }
            map.SetMapVisibility(map.ShowAllRanges, false, save: false);
            yield return null;
            Assert.That(settings.ShowTerrainDetail, Is.False);
            Assert.That(mapLayer.GetFloat("_TerrainDetail"), Is.Zero);
            Assert.That(mapLayer.GetFloat("_DetailWeight"), Is.Zero);
            Assert.That(mapLayer.GetTexture("_DetailTex"), Is.SameAs(Texture2D.blackTexture));
            foreach (int direction in new[] { -1, 1 })
            {
                map.Zoom(direction);
                yield return new WaitForSecondsRealtime(map.Style.CameraZoomSeconds + .1f);
                Assert.That(mapLayer.GetFloat("_TerrainDetail"), Is.Zero);
                Assert.That(mapLayer.GetFloat("_DetailWeight"), Is.Zero);
                Assert.That(mapLayer.GetTexture("_DetailTex"), Is.SameAs(Texture2D.blackTexture));
            }
            map.SetMapVisibility(map.ShowAllRanges, true, save: false);
            yield return Until(() => mapLayer.GetFloat("_DetailWeight") > .99f);
            for (int i = 0; i < 24; i++) map.Zoom(-1);
            yield return new WaitForSecondsRealtime(map.Style.CameraZoomSeconds + .1f);
            Assert.That(mapLayer.GetFloat("_TerrainBlur"), Is.GreaterThanOrEqualTo(.93f));
            Assert.That(mapLayer.GetFloat("_DetailWeight"), Is.Zero);
            map.Close();
            yield return Until(() => !map.IsTransitioning);
            Assert.That(mini.GetTexture("_TerrainTex"), Is.SameAs(terrain));
            settings.ShowTerrainDetail = false;
            yield return null;
            Assert.That(mini.GetFloat("_TerrainDetail"), Is.Zero);
            app.Screens.ShowMenu();
            app.Screens.ShowSettings();
            yield return new WaitForSecondsRealtime(.3f);
            var panel = Object.FindAnyObjectByType<TeamHJD.Game.Presentation.AppSettingsView>();
            var terrainOption = panel.GetComponentsInChildren<Button>().Single(b => b.name == "Map terrain detail");
            terrainOption.onClick.Invoke();
            Assert.That(map.ShowScenery, Is.True);
            panel.Back.onClick.Invoke();
            app.Screens.Back();
            Assert.That(map.ShowScenery, Is.False, "설정에서 취소하면 지도에서 선택한 값으로 돌아와야 합니다.");
        }
        finally
        {
            settings.SetMapViews(oldMini, oldOverview);
            settings.ShowTerrainDetail = oldDetail;
        }
    }

    private static bool HasMarker(RenderTexture target, bool write = false)
    {
        var active = RenderTexture.active;
        var pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        try
        {
            RenderTexture.active = target;
            if (write) GL.Clear(false, true, Color.magenta);
            pixel.ReadPixels(new Rect(0, 0, 1, 1), 0, 0, false);
            var c = pixel.GetPixel(0, 0);
            return c.r > .95f && c.b > .95f && c.g < .05f;
        }
        finally
        {
            RenderTexture.active = active;
            Object.Destroy(pixel);
        }
    }

    private static IEnumerator Until(System.Func<bool> ready)
    {
        float deadline = Time.realtimeSinceStartup + 15;
        while (!ready() && Time.realtimeSinceStartup < deadline) yield return null;
        Assert.That(ready(), Is.True, "Stage_1 지도 준비 시간 초과");
    }
}
