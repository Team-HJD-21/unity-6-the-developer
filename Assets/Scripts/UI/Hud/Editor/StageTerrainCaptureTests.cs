using System.Collections;
using System.Linq;
using NUnit.Framework;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor.SceneManagement;
using UnityEngine;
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
        var hud = Object.FindAnyObjectByType<InitialStagePlayerHUD>();
        var map = hud.Tactical;
        var settings = app.DisplaySettings;
        bool oldMini = settings.ShowFieldMinimap;
        bool oldOverview = settings.ShowTacticalOverview;
        try
        {
            settings.SetMapViews(true, true);
            yield return Until(() => map.IsHudEntryComplete && map.UsesSharedFieldSight);
            yield return null;
            Material Layer(string name) => map.View.GetComponentsInChildren<RawImage>(true)
                .Single(image => image.name == name).material;
            var mini = Layer("Local minimap");
            var terrain = mini.GetTexture("_TerrainTex") as RenderTexture;
            Assert.That(terrain != null && terrain.IsCreated(), Is.True, "Stage_1에서 고정 이미지로 대체되면 안 됩니다.");
            Assert.That(map.Open(), Is.True);
            yield return Until(() => !map.IsTransitioning);
            yield return null;

            var mapLayer = Layer("Shared tactical terrain");
            Assert.That(mapLayer.GetTexture("_TerrainTex"), Is.SameAs(terrain));
            Assert.That(Layer("Shared overview terrain").GetTexture("_TerrainTex"), Is.SameAs(terrain));
            Assert.That(mapLayer.GetVector("_TerrainBounds"), Is.EqualTo(mini.GetVector("_TerrainBounds")));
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
            // 두 캐시에 표시색을 남겨 평상시에는 유지되고 정렬 변경 시에만 지워지는지 직접 확인한다.
            HasMarker(terrain, write: true);
            HasMarker(close, write: true);
            yield return new WaitForSecondsRealtime(.25f);
            Assert.That(HasMarker(terrain), Is.True, "정지한 지도의 전체 지형을 다시 그렸습니다.");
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
                Assert.That(HasMarker(close), Is.False, "확대 지형 갱신 누락");
            }
            finally { layer.sortingLayerID = originalLayer; }
            map.Close();
            yield return Until(() => !map.IsTransitioning);
            Assert.That(mini.GetTexture("_TerrainTex"), Is.SameAs(terrain));
        }
        finally { settings.SetMapViews(oldMini, oldOverview); }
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
