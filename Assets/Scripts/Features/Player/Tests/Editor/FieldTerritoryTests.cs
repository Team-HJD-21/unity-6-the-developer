// 지도와 Field의 공용 점유 외곽선 및 바닥 표시 리소스를 검증합니다.
// 공유 변·구멍·대각선 접촉·월드 원점과 전용 정렬 순서를 검사합니다.
using System;
using System.Collections.Generic;
using System.Linq;
using Map;
using NUnit.Framework;
using TeamHJD.Game.Domain;
using UnityEditor;
using UnityEngine;
using UnityEngine.Tilemaps;

public sealed class FieldTerritoryTests
{
    private static RegionGridSnapshot Snapshot(int columns, int rows, params int[] captured)
    {
        var geometry = new BattlefieldGridConfiguration(new BattlefieldPoint(0, 0), 0, columns * 10, rows * 10, columns, rows);
        return RegionGridSnapshot.FromCapturedCells(new MatchId("boundary-test"), Guid.NewGuid(), 1,
            RegionPolicyMode.Static, new RegionGridDefinition(geometry), captured);
    }

    [Test]
    public void AdjacentCapturedCellsHaveNoInternalBoundaryAndInwardAlwaysPointsToCapturedGround()
    {
        var snapshot = Snapshot(3, 2, 0, 1);
        var edges = RegionBoundaryGeometry.Build(snapshot);
        Assert.That(edges.Count, Is.EqualTo(6));
        foreach (var edge in edges)
        {
            var midpoint = (edge.Start + edge.End) * .5f;
            var inside = midpoint + edge.Inward * .1f;
            var outside = midpoint - edge.Inward * .1f;
            Assert.That(snapshot.TryIsCapturedAt(new BattlefieldPoint(inside.x, inside.y), out bool captured) && captured, Is.True);
            snapshot.TryIsCapturedAt(new BattlefieldPoint(outside.x, outside.y), out captured);
            Assert.That(captured, Is.False);
        }
    }

    [Test]
    public void HoleAndDiagonalContactKeepSeparateClosedLoops()
    {
        Assert.That(CountLoops(RegionBoundaryGeometry.Build(Snapshot(3, 3, 0, 1, 2, 3, 5, 6, 7, 8))), Is.EqualTo(2));
        Assert.That(CountLoops(RegionBoundaryGeometry.Build(Snapshot(2, 2, 0, 3))), Is.EqualTo(2));
        Assert.That(RegionBoundaryGeometry.Build(null), Is.Empty);
        Assert.That(RegionBoundaryGeometry.Build(Snapshot(2, 2)), Is.Empty);
    }

    [Test]
    public void EveryThreeByThreeCapturePatternClosesWithoutDuplicateEdgesAndPreservesCapturedArea()
    {
        for (int mask = 0; mask < 512; mask++)
        {
            int[] cells = Enumerable.Range(0, 9).Where(i => (mask & (1 << i)) != 0).ToArray();
            var edges = RegionBoundaryGeometry.Build(Snapshot(3, 3, cells));
            CountLoops(edges);
            Assert.That(new HashSet<(Vector2, Vector2)>(edges.Select(e => (e.Start, e.End))).Count, Is.EqualTo(edges.Count), "mask=" + mask);
            double area = edges.Sum(e => ((double)e.Start.x * e.End.y - (double)e.End.x * e.Start.y) * .5);
            Assert.That(area, Is.EqualTo(cells.Length * 100).Within(.001), "mask=" + mask);
        }
    }

    [Test]
    public void OffsetOriginAndRectangularCellsUseExactSharedWorldCoordinates()
    {
        var grid = new BattlefieldGridConfiguration(new BattlefieldPoint(100, -20), 9, 60, 20, 3, 2);
        var snapshot = RegionGridSnapshot.FromCapturedCells(new MatchId("offset"), Guid.NewGuid(), 1,
            RegionPolicyMode.Static, new RegionGridDefinition(grid), new[] { 0 });
        var edges = RegionBoundaryGeometry.Build(snapshot);
        var corners = edges.Select(e => e.Start).ToArray();
        Assert.That(corners, Is.EquivalentTo(new[] { new Vector2(70, -30), new Vector2(90, -30), new Vector2(90, -20), new Vector2(70, -20) }));
    }

    [Test]
    public void AccessBoundariesPointIntoTheirOwnLandAndSkipNonCapturableCells()
    {
        var geometry = new BattlefieldGridConfiguration(new BattlefieldPoint(100, -20), 0, 60, 20, 3, 2);
        var definition = new RegionGridDefinition(geometry, new[] { 1, 2, 2, 2, 2, 1 },
            new[] { true, true, false, true, true, true });
        var snapshot = RegionGridSnapshot.FromCapturedCells(new MatchId("unlock-boundary"), Guid.NewGuid(), 1,
            RegionPolicyMode.Static, definition, new[] { 5 }, new[] { 1 });

        var (available, locked) = RegionBoundaryGeometry.BuildAccessBoundaries(snapshot);
        Assert.That(available.Select(edge => (edge.Start, edge.End)), Is.EquivalentTo(new[]
        {
            (new Vector2(90, -30), new Vector2(90, -20)),
            (new Vector2(90, -20), new Vector2(70, -20))
        }));
        Assert.That(locked.Select(edge => (edge.Start, edge.End)), Is.EquivalentTo(new[]
        {
            (new Vector2(90, -20), new Vector2(90, -30)),
            (new Vector2(70, -20), new Vector2(90, -20)),
            (new Vector2(110, -20), new Vector2(110, -10))
        }));
    }

    [Test]
    public void CapturedSolidEdgeAndAvailableGuideShareCoordinatesButFaceOppositeSides()
    {
        var geometry = new BattlefieldGridConfiguration(new BattlefieldPoint(0, 0), 0, 30, 10, 3, 1);
        var definition = new RegionGridDefinition(geometry, new[] { 1, 1, 2 }, new[] { true, true, true });
        var snapshot = RegionGridSnapshot.FromCapturedCells(new MatchId("adjacent-boundaries"), Guid.NewGuid(), 1,
            RegionPolicyMode.Static, definition, new[] { 0 }, new[] { 1 });

        var captured = RegionBoundaryGeometry.Build(snapshot).Select(edge => (edge.Start, edge.End));
        var (available, locked) = RegionBoundaryGeometry.BuildAccessBoundaries(snapshot);

        Assert.That(captured, Does.Contain((new Vector2(-5, -5), new Vector2(-5, 5))));
        Assert.That(available.Select(edge => (edge.Start, edge.End)), Is.EqualTo(new[]
        {
            (new Vector2(-5, 5), new Vector2(-5, -5)),
            (new Vector2(5, -5), new Vector2(5, 5))
        }));
        Assert.That(locked.Select(edge => (edge.Start, edge.End)),
            Is.EqualTo(new[] { (new Vector2(5, 5), new Vector2(5, -5)) }));
    }

    [Test]
    public void AuthoredGroundMaterialAndSortingLayerKeepTerrainBelowAndWorldObjectsAbove()
    {
        Assert.That(SortingLayer.NameToID(FieldTerritoryRenderer.SortingLayerName), Is.Not.EqualTo(0));
        int layer = SortingLayer.GetLayerValueFromName(FieldTerritoryRenderer.SortingLayerName);
        Assert.That(layer, Is.GreaterThan(SortingLayer.GetLayerValueFromName("Map")));
        Assert.That(layer, Is.LessThan(SortingLayer.GetLayerValueFromName("Default")));
        Assert.That(layer, Is.LessThan(SortingLayer.GetLayerValueFromName("Entities")));
        var material = Resources.Load<Material>("Core/FieldTerritory");
        Assert.That(material, Is.Not.Null);
        var shaderMessages = ShaderUtil.GetShaderMessages(material.shader);
        Assert.That(ShaderUtil.ShaderHasError(material.shader), Is.False,
            string.Join("\n", shaderMessages.Select(message => $"{message.platform}:{message.line} {message.message}")));
        Assert.That(material.HasProperty("_ExpansionField"), Is.True);
        Assert.That(material.HasProperty("_BoundaryBlend"), Is.True);
        Assert.That(material.HasProperty("_ExpansionColor"), Is.True);
        Assert.That(material.HasProperty("_BoundaryViewer"), Is.True);
        Assert.That(material.HasProperty("_ShowAccess"), Is.True);
        Assert.That(material.HasProperty("_PreviousOutline"), Is.True);
        Assert.That(material.GetFloat("_BoundaryNear"), Is.GreaterThan(0));
        Assert.That(material.GetFloat("_BoundaryFar"), Is.GreaterThan(material.GetFloat("_BoundaryNear")));
        Assert.That(material.GetFloat("_LockWidth"), Is.LessThan(material.GetFloat("_InnerWidth")));
        Assert.That(material.GetFloat("_AvailableWidth"), Is.LessThan(material.GetFloat("_InnerWidth")));
        var inside = material.GetColor("_InsideColor");
        var outside = material.GetColor("_OutsideColor");
        Assert.That(inside.g, Is.GreaterThan(inside.r));
        Assert.That(outside.r, Is.GreaterThan(outside.g));
        Assert.That(inside.a, Is.InRange(.01f, .5f));
        Assert.That(outside.a, Is.InRange(.01f, .5f));
    }

    [TestCase(1f, 1f)]
    [TestCase(2f, .5f)]
    public void ShoreInsetKeepsSingleTileAboveWaterClosed(float cellWidth, float cellHeight)
    {
        var gridObject = new GameObject("Shore test grid", typeof(Grid));
        var tile = ScriptableObject.CreateInstance<Tile>();
        try
        {
            gridObject.GetComponent<Grid>().cellSize = new Vector3(cellWidth, cellHeight, 1f);
            var land = CreateMap("Field_Map_Base", Vector3Int.zero);
            CreateMap("Field_Map_Water", Vector3Int.down);

            var renderer = gridObject.AddComponent<FieldTerritoryRenderer>();
            var type = typeof(FieldTerritoryRenderer);
            const System.Reflection.BindingFlags members =
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var profile = Resources.Load<RegionOutlineSettings>("RegionOutlineProfiles/Scenes/Gameplay/Stage_2");
            Assert.That(profile, Is.Not.Null);
            type.GetField("_outlineSettings", members).SetValue(renderer, profile);
            type.GetField("_shoreMap", members).SetValue(renderer, land);
            type.GetField("_shoreLand", members).SetValue(renderer, new byte[] { 255 });
            type.GetProperty("LandBounds", members).SetValue(renderer, new Vector4(0, 0, cellWidth, cellHeight));
            type.GetMethod("TraceShore", members).Invoke(renderer, null);

            var edges = (List<RegionBoundarySegment>)type.GetField("_shore", members).GetValue(renderer);
            Assert.That(edges.Count, Is.EqualTo(4));
            Assert.That(edges.Select(edge => edge.End), Is.EquivalentTo(edges.Select(edge => edge.Start)));
            Assert.That(edges.Min(edge => Vector2.Distance(edge.Start, edge.End)), Is.GreaterThan(.01f));

            Tilemap CreateMap(string name, Vector3Int position)
            {
                var map = new GameObject(name, typeof(Tilemap)).GetComponent<Tilemap>();
                map.transform.SetParent(gridObject.transform, false);
                map.SetTile(position, tile);
                map.CompressBounds();
                return map;
            }
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(gridObject);
            UnityEngine.Object.DestroyImmediate(tile);
        }
    }

    [TestCase("RegionOutlineSettings")]
    [TestCase("RegionOutlineProfiles/Scenes/Gameplay/Stage_2")]
    public void ShoreProfileStoresOnlyEffectiveInsets(string key)
    {
        var source = Resources.Load<RegionOutlineSettings>(key);
        Assert.That(source, Is.Not.Null);
        var sourceInset = new SerializedObject(source).FindProperty("shoreInset").vector2Value;
        Assert.That(sourceInset.x, Is.InRange(0f, .45f));
        Assert.That(sourceInset.y, Is.InRange(0f, .45f));

        var copy = UnityEngine.Object.Instantiate(source);
        try
        {
            var serialized = new SerializedObject(copy);
            serialized.FindProperty("shoreInset").vector2Value = new Vector2(2f, -.2f);
            serialized.ApplyModifiedPropertiesWithoutUndo();
            serialized.Update();
            Assert.That(serialized.FindProperty("shoreInset").vector2Value, Is.EqualTo(new Vector2(.45f, 0f)));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(copy);
        }
    }

    [Test]
    public void ShorelineAndFacilityOffsetsStayIndependentAfterMigratingSharedOffset()
    {
        var profile = ScriptableObject.CreateInstance<RegionOutlineSettings>();
        try
        {
            var serialized = new SerializedObject(profile);
            const System.Reflection.BindingFlags members =
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var offsetMethod = typeof(RegionOutlineSettings).GetMethod("Offset", members);
            var offset = (Func<bool, Vector2>)offsetMethod.CreateDelegate(typeof(Func<bool, Vector2>), profile);
            var oldOffset = new Vector2(.75f, -.25f);
            var shorelineOffset = new Vector2(.25f, .5f);
            var facilityOffset = new Vector2(-.5f, 1f);
            serialized.FindProperty("positionOffset").vector2Value = oldOffset;
            serialized.FindProperty("shorelineOffset").vector2Value = shorelineOffset;
            serialized.FindProperty("facilityOffset").vector2Value = facilityOffset;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            serialized.Update();

            Assert.That(serialized.FindProperty("positionOffset").vector2Value, Is.EqualTo(Vector2.zero));
            Assert.That(offset(true), Is.EqualTo(shorelineOffset + oldOffset));
            Assert.That(offset(false), Is.EqualTo(facilityOffset));

            var updatedShoreline = new Vector2(2f, -1f);
            serialized.FindProperty("shorelineOffset").vector2Value = updatedShoreline;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Assert.That(offset(true), Is.EqualTo(updatedShoreline));
            Assert.That(offset(false), Is.EqualTo(facilityOffset));

            serialized.Update();
            var updatedFacility = new Vector2(1f, .5f);
            serialized.FindProperty("facilityOffset").vector2Value = updatedFacility;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Assert.That(offset(true), Is.EqualTo(updatedShoreline));
            Assert.That(offset(false), Is.EqualTo(updatedFacility));
        }
        finally
        {
            UnityEngine.Object.DestroyImmediate(profile);
        }
    }


    private static int CountLoops(IReadOnlyList<RegionBoundarySegment> edges)
    {
        int loops = 0, index = 0;
        while (index < edges.Count)
        {
            Vector2 start = edges[index].Start, cursor = start;
            do
            {
                Assert.That(index, Is.LessThan(edges.Count), "A contour must close before the segment list ends.");
                Assert.That(edges[index].Start, Is.EqualTo(cursor), "Each contour must be continuous.");
                cursor = edges[index++].End;
            } while (cursor != start);
            loops++;
        }
        return loops;
    }
}
