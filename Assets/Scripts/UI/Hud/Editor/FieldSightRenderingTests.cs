using NUnit.Framework;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEditor;
using UnityEngine;

public sealed class FieldSightRenderingTests
{
    [Test]
    public void ControlUnitSightUsesTurretRadiusAndReturnsToExplorationMemoryWhenUnavailable()
    {
        var bounds = new Rect(0, 0, 100, 100);
        using var field = new FieldVisibility(bounds, new FieldVisibility.Exploration());
        var player = new Vector2(20, 20);
        var controlUnit = new Vector2(60, 60);
        field.Observe(player, 10, null, controlUnitPosition: controlUnit);

        Assert.That(field.At(new Vector2(71.9f, 60)), Is.EqualTo(FieldVisibilityState.Current));
        Assert.That(field.At(new Vector2(72.1f, 60)), Is.Not.EqualTo(FieldVisibilityState.Current));
        Assert.That(field.Mask.GetPixel(70, 60).g, Is.EqualTo(1));
        Assert.That(field.Mask.GetPixel(70, 60).a, Is.Zero, "CU 시야는 추가 점유를 만들지 않습니다.");
        Assert.That(field.Mask.GetPixel(71, 60).b, Is.InRange(.5f, .95f));

        field.Observe(player, 10, null);
        Assert.That(field.At(new Vector2(70, 60)), Is.EqualTo(FieldVisibilityState.Remembered));
        Assert.That(field.Mask.GetPixel(70, 60).g, Is.Zero);
        Assert.That(field.Mask.GetPixel(70, 60).b, Is.Zero);
    }

    [Test]
    public void MapMemorySoftensTheOuterPixelAndKeepsTheDeepestVisit()
    {
        using var sight = new FieldVisibility(new Rect(0, 0, 100, 100), new FieldVisibility.Exploration());
        var target = new Vector2(59.5f, 50.5f);
        sight.Observe(new Vector2(50, 50), 10, null);
        Assert.That(sight.Mask.GetPixel(59, 50).r, Is.InRange(.01f, .4f));
        Assert.That(sight.Mask.GetPixel(60, 50).r, Is.Zero);
        sight.Observe(new Vector2(15, 15), 10, null);
        Assert.That(sight.At(target), Is.EqualTo(FieldVisibilityState.Remembered));
        sight.Observe(target, 10, null);
        sight.Observe(new Vector2(50, 50), 10, null);
        Assert.That(sight.Mask.GetPixel(59, 50).r, Is.EqualTo(1));
    }

    [Test]
    public void CapturedSightFeathersOnlyPresentationAndClearsOnLoss()
    {
        var geometry = new BattlefieldGridConfiguration(new BattlefieldPoint(50, 50), 0, 100, 100, 5, 5);
        var definition = new RegionGridDefinition(geometry);
        var match = new MatchId("capture-sight-fade");
        var gridId = System.Guid.NewGuid();
        using var field = new FieldVisibility(new Rect(0, 0, 100, 100), new FieldVisibility.Exploration());
        var captured = RegionGridSnapshot.FromCapturedCells(match, gridId, 1, RegionPolicyMode.Static, definition, new[] { 12 });
        field.Observe(new Vector2(10, 10), 6, captured);

        var inside = field.Mask.GetPixel(40, 50);
        var outside = field.Mask.GetPixel(39, 50);
        Assert.That(inside.b, Is.InRange(.5f, .95f));
        Assert.That(outside.b, Is.InRange(.05f, .5f));
        Assert.That(field.Mask.GetPixel(43, 50).b, Is.EqualTo(1));
        Assert.That(inside.a, Is.EqualTo(1));
        Assert.That(inside.g, Is.EqualTo(1));
        Assert.That(outside.a, Is.Zero);
        Assert.That(outside.g, Is.Zero);
        Assert.That(outside.r, Is.Zero);
        Assert.That(field.At(new Vector2(40.5f, 50)), Is.EqualTo(FieldVisibilityState.Current));
        Assert.That(field.At(new Vector2(39.5f, 50)), Is.EqualTo(FieldVisibilityState.Unseen));

        var lost = RegionGridSnapshot.FromCapturedCells(match, gridId, 2, RegionPolicyMode.Static, definition, System.Array.Empty<int>());
        field.Observe(new Vector2(10, 10), 6, lost);
        Assert.That(field.Mask.GetPixel(40, 50).b, Is.Zero);
        Assert.That(field.Mask.GetPixel(40, 50).a, Is.Zero);
        Assert.That(field.At(new Vector2(40.5f, 50)), Is.EqualTo(FieldVisibilityState.Remembered));
    }

    [Test]
    public void FieldFogUsesOneSoftBoundaryForOverlappingPlayerAndCapturedSight()
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            Assert.Ignore("Requires a graphics device.");
        var geometry = new BattlefieldGridConfiguration(new BattlefieldPoint(50, 50), 0, 100, 100, 5, 5);
        var region = RegionGridSnapshot.FromCapturedCells(new MatchId("capture-sight-render"), System.Guid.NewGuid(), 1,
            RegionPolicyMode.Static, new RegionGridDefinition(geometry), new[] { 12 });
        using var field = new FieldVisibility(new Rect(0, 0, 100, 100), new FieldVisibility.Exploration());
        field.Observe(new Vector2(70, 50), 18, region);
        var source = Resources.Load<Material>("Core/FieldMapMaterial");
        Assert.That(source, Is.Not.Null);
        Assert.That(ShaderUtil.ShaderHasError(source.shader), Is.False);
        var material = new Material(source);
        Texture2D pixels = null;
        try
        {
            material.SetFloat("_Surface", 0);
            material.SetFloat("_RevealAll", 0);
            material.SetVector("_VisionBounds", new Vector4(0, 0, 100, 100));
            material.SetVector("_DrawBounds", new Vector4(0, 0, 100, 100));
            material.SetVector("_SightCircle", field.ObserverCircle);
            pixels = RenderFieldFog(field.Mask, material);

            float Alpha(float x) => pixels.GetPixel(Mathf.FloorToInt(x * pixels.width / 100), pixels.height / 2).a;
            Assert.That(Alpha(38.5f), Is.GreaterThan(.95f), "확보 영역 밖의 지형은 가려집니다.");
            Assert.That(Alpha(40.5f), Is.InRange(.05f, .95f), "확보 경계도 원형 시야와 같은 감쇠를 사용합니다.");
            Assert.That(Alpha(43.5f), Is.LessThan(.02f), "확보한 땅은 안쪽에서 완전히 밝습니다.");
            Assert.That(Alpha(59.5f), Is.LessThan(.02f), "플레이어 시야 내부의 확보 경계에는 추가 어둠이 없습니다.");
            Assert.That(Alpha(60.5f), Is.LessThan(.02f), "두 시야의 연결 지점에도 내부 경계가 없습니다.");
        }
        finally
        {
            if (pixels != null) Object.DestroyImmediate(pixels);
            Object.DestroyImmediate(material);
        }
    }

    // 실제 Field Map 셰이더를 렌더링한 알파값으로 시야 외곽과 중첩을 검사합니다.
    internal static Texture2D RenderFieldFog(Texture mask, Material material, Color? background = null)
    {
        var previous = RenderTexture.active;
        var bounds = material.GetVector("_DrawBounds");
        const int height = 400;
        int width = Mathf.Clamp(Mathf.RoundToInt(height * bounds.z / Mathf.Max(.001f, bounds.w)), 1, 1200);
        var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
        var pixels = new Texture2D(target.width, target.height, TextureFormat.RGBA32, false, true);
        try
        {
            RenderTexture.active = target;
            GL.Clear(false, true, background ?? Color.clear);
            Graphics.Blit(mask, target, material);
            RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0, 0, target.width, target.height), 0, 0);
            pixels.Apply();
            return pixels;
        }
        catch
        {
            Object.DestroyImmediate(pixels);
            throw;
        }
        finally
        {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
        }
    }

    [TestCase(79, 59.5f, true)]  // 확보지와 플레이어 원이 한 단위만 겹친다.
    [TestCase(81, 60.5f, false)] // 사이에 미관측 틈이 남는다.
    [TestCase(79, 105, false)]   // 시야 텍스처 밖도 안개를 유지한다.
    public void PlayerAndLandOnlyClearConnectedInterior(float playerX, float probeX, bool clear)
    {
        if (SystemInfo.graphicsDeviceType == UnityEngine.Rendering.GraphicsDeviceType.Null)
            Assert.Ignore("그래픽 장치가 필요합니다.");
        var geometry = new BattlefieldGridConfiguration(new BattlefieldPoint(50, 50), 0, 100, 100, 5, 5);
        var region = RegionGridSnapshot.FromCapturedCells(new MatchId("narrow-overlap"), System.Guid.NewGuid(), 1,
            RegionPolicyMode.Static, new RegionGridDefinition(geometry), new[] { 12 });
        using var field = new FieldVisibility(new Rect(0, 0, 100, 100), new FieldVisibility.Exploration());
        field.Observe(new Vector2(playerX, 50), 20, region);
        var material = new Material(Resources.Load<Material>("Core/FieldMapMaterial"));
        Texture2D pixels = null;
        try
        {
            material.SetFloat("_Surface", 0);
            material.SetFloat("_RevealAll", 0);
            material.SetVector("_VisionBounds", new Vector4(0, 0, 100, 100));
            material.SetVector("_DrawBounds", new Vector4(probeX - 5, 45, 10, 10));
            material.SetVector("_SightCircle", field.ObserverCircle);
            pixels = RenderFieldFog(field.Mask, material);
            float alpha = pixels.GetPixel(pixels.width / 2, pixels.height / 2).a;
            if (clear) Assert.That(alpha, Is.LessThan(.02f));
            else Assert.That(alpha, Is.GreaterThan(.95f));
        }
        finally
        {
            if (pixels != null) Object.DestroyImmediate(pixels);
            Object.DestroyImmediate(material);
        }
    }
}
