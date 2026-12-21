using NUnit.Framework;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using EntityId = TeamHJD.Game.Domain.EntityId;

public sealed class TacticalHudTests
{
    [Test]
    public void ActiveTurretSightSurvivesSwitchOffAndLosingControlButDisappearsOnDestruction()
    {
        var bounds = new Rect(0, 0, 60, 60);
        using var field = new FieldVisibility(bounds, new FieldVisibility.Exploration());
        var id = new EntityId("relay-turret");
        var origin = new Vector2(8, 10);
        var seenFromTurret = new Vector2(19, 10);
        field.Observe(origin, 10, null, new[] { Turret(TurretPresentationFlags.None) });
        Assert.That(field.KnowsTurret(id), Is.True);
        Assert.That(field.At(seenFromTurret), Is.EqualTo(FieldVisibilityState.Unseen));
        field.Observe(origin, 10, null, new[] { Turret(TurretPresentationFlags.Activated) });
        field.Observe(origin, 10, null, new[] { Turret(TurretPresentationFlags.Locked) });
        Assert.That(field.At(seenFromTurret), Is.EqualTo(FieldVisibilityState.Current));
        Assert.That(field.At(new Vector2(21.9f, 10)), Is.EqualTo(FieldVisibilityState.Current));
        Assert.That(field.At(new Vector2(22.1f, 10)), Is.Not.EqualTo(FieldVisibilityState.Current));
        Assert.That(field.Mask.GetPixel(19, 10).b, Is.GreaterThan(.5f));
        Assert.That(field.Mask.GetPixel(19, 10).g, Is.EqualTo(1), "시야가 경계 일부를 잘라내지 않습니다.");
        Assert.That(field.Mask.GetPixel(19, 10).a, Is.Zero, "터렛 시야가 점유로 표시되지 않습니다.");
        field.Observe(origin, 10, null, new[] { Turret(TurretPresentationFlags.Destroyed) });
        Assert.That(field.KnowsTurret(id), Is.True);
        Assert.That(field.At(seenFromTurret), Is.EqualTo(FieldVisibilityState.Remembered));
        Assert.That(field.Mask.GetPixel(19, 10).b, Is.Zero);

        TurretPresentationSnapshot Turret(TurretPresentationFlags flags) => new(id, new DefinitionId("relay"), "Relay",
            new BattlefieldPoint(10, 10), 1, 100, 100, 1, 50, 90, 0, default, 0, flags | TurretPresentationFlags.Initialized);
    }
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
    public void LocalMapUsesAnImportedTransparentCursor()
    {
        var style = Resources.Load<TacticalHudStyle>("Core/TacticalHudStyle");
        var cursor = style.LocalMapCursor;
        Assert.That(cursor, Is.Not.Null);
        Assert.That((cursor.width, cursor.height), Is.EqualTo((32, 32)));
        var importer = (TextureImporter)AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(cursor));
        Assert.That(importer.textureType, Is.EqualTo(TextureImporterType.Cursor));
        Assert.That(importer.alphaIsTransparency && importer.isReadable && !importer.mipmapEnabled, Is.True);
    }

    [Test]
    public void SharedSightSeparatesNewRunFromSameRunRecovery()
    {
        var bounds = new Rect(0, 0, 100, 100);
        var memory = new FieldVisibility.Exploration();
        using (var field = new FieldVisibility(bounds, memory))
        {
            field.Observe(new Vector2(16, 16), 6, null);
            Assert.That(field.At(new Vector2(15, 15)), Is.EqualTo(FieldVisibilityState.Current));
            Assert.That(field.At(new Vector2(90, 90)), Is.EqualTo(FieldVisibilityState.Unseen));
        }
        using (var retry = new FieldVisibility(bounds, memory))
        {
            retry.Observe(new Vector2(45, 45), 5, null);
            Assert.That(retry.At(new Vector2(15, 15)), Is.EqualTo(FieldVisibilityState.Remembered));
            Assert.That(retry.At(new Vector2(45, 45)), Is.EqualTo(FieldVisibilityState.Current));
        }
        using (var fresh = new FieldVisibility(bounds, new FieldVisibility.Exploration()))
        {
            fresh.Observe(new Vector2(45, 45), 5, null);
            Assert.That(fresh.At(new Vector2(15, 15)), Is.EqualTo(FieldVisibilityState.Unseen));
        }
    }

    [Test]
    public void SharedSightFollowsAnExactCircleAndKeepsConfirmedDistantLandCurrent()
    {
        var geometry = new BattlefieldGridConfiguration(new BattlefieldPoint(50, 50), 0, 100, 100, 5, 5);
        var region = RegionGridSnapshot.FromCapturedCells(new MatchId("circle-sight"), System.Guid.NewGuid(), 1,
            RegionPolicyMode.Static, new RegionGridDefinition(geometry), new[] { 24 });
        using var field = new FieldVisibility(new Rect(0, 0, 100, 100), new FieldVisibility.Exploration());

        field.Observe(new Vector2(15, 15), 6, region);
        Assert.That(field.At(new Vector2(20.9f, 15)), Is.EqualTo(FieldVisibilityState.Current));
        Assert.That(field.At(new Vector2(20, 20)), Is.EqualTo(FieldVisibilityState.Unseen));
        Assert.That(field.At(new Vector2(90, 90)), Is.EqualTo(FieldVisibilityState.Current));
        Assert.That(field.Mask.GetPixel(90, 90).g, Is.GreaterThan(.75f));
        Assert.That(field.Mask.GetPixel(90, 90).a, Is.EqualTo(1));
        Assert.That(field.Mask.GetPixel(15, 15).g, Is.Zero);

        // 텍스처 다시 굽는 이동량보다 작은 이동도 현재 원에 즉시 반영합니다.
        field.Observe(new Vector2(15.5f, 15), 6, region);
        Assert.That(field.At(new Vector2(21.3f, 15)), Is.EqualTo(FieldVisibilityState.Current));
        Assert.That(field.ObserverCircle, Is.EqualTo(new Vector4(15.5f, 15, 6, 0)));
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

    [Test]
    public void AuthoredCornersRejectInvalidMarkersAndPreserveTheRectangularStage()
    {
        Assert.That(TacticalMapMath.TryBounds(new Vector2(-138,120),new Vector2(138,-120),out var bounds),Is.True);
        Assert.That(bounds,Is.EqualTo(new Rect(-138,-120,276,240)));
        Assert.That(TacticalMapMath.TryBounds(Vector2.zero,Vector2.zero,out _),Is.False);
        Assert.That(TacticalMapMath.TryBounds(new Vector2(10,-10),new Vector2(-10,10),out _),Is.False);
        Assert.That(TacticalMapMath.TryBounds(new Vector2(float.NaN,10),Vector2.zero,out _),Is.False);
    }
    [Test]
    public void SceneViewportCropsRegionTextureWithoutStretchingCapturedWorldCoordinates()
    {
        var source=new Rect(-137.5f,-137.5f,275,275);var world=new Rect(-138,-120,276,240);
        var area=new Rect(-138,-120,276,240);
        Assert.That(TacticalMapMath.TryRasterPlacement(source,world,area,out var placed,out var uv),Is.True);
        Assert.That(placed,Is.EqualTo(new Rect(-137.5f,-120,275,240)));
        Assert.That(uv.yMin,Is.EqualTo(17.5f/275).Within(.00001));
        Assert.That(uv.height,Is.EqualTo(240f/275).Within(.00001));
        Vector2 territory=new(80,65);
        Vector2 textureUv=(territory-source.min)/source.size;
        Vector2 display=placed.min+Vector2.Scale((textureUv-uv.min)/uv.size,placed.size);
        Assert.That(Vector2.Distance(display,territory),Is.LessThan(.001));
        Assert.That(TacticalMapMath.TryRasterPlacement(new Rect(1000,1000,10,10),world,area,out _,out _),Is.False);
    }
    [Test]
    public void NavigatorPreservesWorldAspectAndClickRoundTripsAtDifferentCanvasSizes()
    {
        var world=new Rect(-80,-40,160,80);
        foreach (float scale in new[] { .5f, 1f, 2f })
        {
            var area=new Rect(-135*scale,-82*scale,270*scale,164*scale);
            var fit=TacticalMapMath.Fit(area,world);
            Assert.That(fit.width/fit.height,Is.EqualTo(2).Within(.0001));
            var p=new Vector2(42,-23);
            var actual=TacticalMapMath.Unproject(TacticalMapMath.Project(p,world,area),world,area);
            Assert.That(Vector2.Distance(p,actual),Is.LessThan(.0001));
            Assert.That(TacticalMapMath.Unproject(new Vector2(-10000,10000),world,area),Is.EqualTo(new Vector2(-80,40)));
        }
    }
    [Test]
    public void EntryFitKeepsPlayerCenteredAndIncludesDistantOccupiedCorners()
    {
        var player=new Vector2(30,-10); var occupied=new Rect(-100,-80,180,160);
        float size=TacticalMapMath.FitAround(player,occupied,16f/9,20);
        var view=TacticalMapMath.CameraRect(player,size,16f/9);
        Assert.That(view.center,Is.EqualTo(player));
        Assert.That(view.xMin,Is.LessThanOrEqualTo(occupied.xMin)); Assert.That(view.xMax,Is.GreaterThanOrEqualTo(occupied.xMax));
        Assert.That(view.yMin,Is.LessThanOrEqualTo(occupied.yMin)); Assert.That(view.yMax,Is.GreaterThanOrEqualTo(occupied.yMax));
    }
    [Test]
    public void TacticalViewportStaysInsideWorldFromCloseZoomThroughWholeMapForEveryDisplayShape()
    {
        var world = new Rect(-138,-120,276,240);
        foreach(float aspect in new[]{4f/3,16f/9,21f/9,32f/9})
        foreach(float requested in new[]{12f,48f,96f,138f,1000f})
        foreach(var wanted in new[]{world.center,world.min,world.max,new Vector2(10000,-10000)})
        {
            float zoom=TacticalMapMath.ClampViewSize(requested,world,aspect,12);
            var frame=TacticalMapMath.FrameCamera(world,zoom,aspect,new Rect(0,0,1,1));
            var center=TacticalMapMath.ClampViewCenter(wanted,world,frame.Size,frame.Aspect);
            var view=TacticalMapMath.CameraRect(center,frame.Size,frame.Aspect);
            Assert.That(view.xMin,Is.GreaterThanOrEqualTo(world.xMin-.001f));
            Assert.That(view.xMax,Is.LessThanOrEqualTo(world.xMax+.001f));
            Assert.That(view.yMin,Is.GreaterThanOrEqualTo(world.yMin-.001f));
            Assert.That(view.yMax,Is.LessThanOrEqualTo(world.yMax+.001f));
            Assert.That(frame.Viewport.xMin,Is.GreaterThanOrEqualTo(0));
            Assert.That(frame.Viewport.xMax,Is.LessThanOrEqualTo(1));
            Assert.That(frame.Viewport.yMin,Is.GreaterThanOrEqualTo(0));
            Assert.That(frame.Viewport.yMax,Is.LessThanOrEqualTo(1));
            Assert.That(frame.Aspect,Is.EqualTo(aspect*frame.Viewport.width/frame.Viewport.height).Within(.0001));
            if(requested==1000)Assert.That(Vector2.Distance(view.size,world.size),Is.LessThan(.001));
        }
    }
    [Test]
    public void EdgeEntryIncludesPlayerAndOccupiedAreaWhileKeepingCameraInsideNonSquareMap()
    {
        var world=new Rect(-160,-70,320,140);var player=new Vector2(149,-62);
        var occupied=new Rect(40,-70,120,70);
        foreach(float aspect in new[]{4f/3,16f/9,32f/9})
        {
            float zoom=TacticalMapMath.ClampViewSize(TacticalMapMath.FitAround(player,occupied,aspect,18),world,aspect,18);
            var frame=TacticalMapMath.FrameCamera(world,zoom,aspect,new Rect(0,0,1,1));
            var view=TacticalMapMath.CameraRect(TacticalMapMath.ClampViewCenter(player,world,frame.Size,frame.Aspect),frame.Size,frame.Aspect);
            Assert.That(view.Contains(player),Is.True);
            Assert.That(view.xMin,Is.LessThanOrEqualTo(occupied.xMin+.001));Assert.That(view.xMax,Is.GreaterThanOrEqualTo(occupied.xMax-.001));
            Assert.That(view.yMin,Is.LessThanOrEqualTo(occupied.yMin+.001));Assert.That(view.yMax,Is.GreaterThanOrEqualTo(occupied.yMax-.001));
        }
        Assert.That(float.IsFinite(TacticalMapMath.ClampViewSize(float.PositiveInfinity,world,0,float.NaN)),Is.True);
    }
    [Test]
    public void TacticalLeasesBlockCombatButKeepTurretCommandsSubjectToMenuLock()
    {
        var go=EditorUtility.CreateGameObjectWithHideFlags("Control test",HideFlags.HideAndDontSave);
        try
        {
            var control=go.AddComponent<PlayerControlState>();
            var first=control.EnterTacticalView(); var second=control.EnterTacticalView();
            Assert.That(control.CanMove||control.CanAct||control.CanPrepare,Is.False);
            Assert.That(control.CanIssueTurretCommands,Is.True);
            control.SetInputBlocked(true); Assert.That(control.CanIssueTurretCommands,Is.False);
            control.SetInputBlocked(false); first.Dispose(); first.Dispose();
            Assert.That(control.IsInTacticalView,Is.True); second.Dispose();
            Assert.That(control.IsInTacticalView,Is.False); Assert.That(control.CanAct,Is.False,"닫은 프레임의 지도 클릭은 발사로 전달하지 않습니다.");
            Assert.That(control.CanIssueTurretCommands,Is.True);
        }
        finally { Object.DestroyImmediate(go); }
    }
    [Test]
    public void AuthoredHudHasNoLegacyTurretPanelAndUsesMaskedNavigatorWithoutExtraCamera()
    {
        var hud=AssetDatabase.LoadAssetAtPath<GameObject>("Assets/Prefabs/UI/InitialStagePlayerHUD.prefab");
        var controller=hud.GetComponent<TacticalCommandController>(); Assert.That(controller,Is.Not.Null);
        Assert.That(hud.GetComponentInChildren<StageTurretControlView>(true),Is.Null);
        var v=controller.Style.ViewPrefab; Assert.That(v,Is.Not.Null);
        Assert.That(v.Overview.GetComponent<RectMask2D>(),Is.Not.Null);
        foreach(var graphic in v.GetComponentsInChildren<UnityEngine.UI.Graphic>(true)) Assert.That(graphic.GetComponent<CanvasRenderer>(),Is.Not.Null,graphic.name);
        Assert.That(v.GetComponentsInChildren<Camera>(true),Is.Empty); Assert.That(v.GetComponentsInChildren<AudioListener>(true),Is.Empty);
        Assert.That(v.ToggleTurret.GetComponent<TeamHJD.Game.Presentation.UiButtonFeedback>().PreserveLabelColor,Is.True);
        Assert.That(controller.Style.LowPower.Length,Is.GreaterThan(0)); Assert.That(controller.Style.Firepower.Length,Is.GreaterThan(0));
        Assert.That(((RectTransform)v.ToggleMap.transform).anchorMin,Is.EqualTo(new Vector2(1,0)));
        Assert.That(v.ToggleMap.GetComponentInChildren<TacticalSymbolGraphic>(),Is.Not.Null);
        Assert.That(v.ToggleMap.GetComponentInChildren<TMPro.TMP_Text>().text,Is.EqualTo("전술 지도"));
        Assert.That(v.SettingsDrawer,Is.Not.Null);Assert.That(v.Ranges,Is.Not.Null);Assert.That(v.Scenery,Is.Not.Null);
        Assert.That(v.DockHealth,Is.Not.Null);Assert.That(v.TooltipHealth,Is.Not.Null);
        Assert.That(v.FocusPlayer.GetComponentInChildren<TMPro.TMP_Text>().text,Is.Empty);
        Assert.That(v.Close.GetComponent<TacticalActionHint>(),Is.Not.Null);
        var corners=new Vector3[4];v.Overview.parent.GetComponent<RectTransform>().GetWorldCorners(corners);
        Assert.That(((RectTransform)v.Close.transform).sizeDelta.x,Is.EqualTo(48));
        Assert.That(v.Ranges.GetComponent<TeamHJD.Game.Presentation.UiButtonFeedback>().PreserveLabelColor,Is.True);
        Assert.That(v.Scenery.GetComponent<TeamHJD.Game.Presentation.UiButtonFeedback>().PreserveLabelColor,Is.True);
    }
}
