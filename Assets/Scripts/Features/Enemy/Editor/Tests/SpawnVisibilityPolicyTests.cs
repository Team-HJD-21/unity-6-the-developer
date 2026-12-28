// [스폰 시야 제한 검증]
// Unity EditMode에서 자동 편성 후보를 거르는 기준과 실제 생성 좌표의 시야 검사를 함께 검증합니다.
// 1. 여유 거리를 더한 여러 화면이 원형 스폰 영역을 함께 덮는 경우와 영역 안에 틈이 남는 경우를 구분합니다.
// 2. 임시 NavMesh에서 보정된 좌표가 화면 안으로 들어오면 재추첨하고, 시도 횟수를 소진하면 배치를 거절하는지 확인합니다.
using System;
using System.Collections.Generic;
using NUnit.Framework;
using TeamHJD.Game.Contracts;
using UnityEngine;
using UnityEngine.AI;

/// <summary>시야 스냅샷을 사용하는 후보 선별과 EnemySpawnPlacementPolicy의 최종 배치 결과를 검사합니다.</summary>
public sealed class SpawnVisibilityPolicyTests
{
    private GameObject _spawnPointObject;
    private NavMeshData _navigationData;
    private NavMeshDataInstance _navigationInstance;

    [TearDown]
    public void TearDown()
    {
        if (_navigationInstance.valid) _navigationInstance.Remove();
        if (_navigationData != null) UnityEngine.Object.DestroyImmediate(_navigationData);
        if (_spawnPointObject != null) UnityEngine.Object.DestroyImmediate(_spawnPointObject);
    }

    /// <summary>시야 검사가 비활성화됐거나 수집한 화면이 없으면 지점과 좌표를 모두 허용합니다.</summary>
    [Test]
    public void EmptyViews_DoNotBlockPointsOrAreas()
    {
        var empty = new SpawnVisibilityPolicy(Array.Empty<Rect>(), 1f);
        foreach (var visibility in new[] { default(SpawnVisibilityPolicy), new SpawnVisibilityPolicy(null, 1f), empty })
        {
            Assert.That(visibility.IsPositionVisible(Vector2.zero), Is.False);
            Assert.That(visibility.IsSpawnAreaFullyVisible(Vector2.zero, 0f), Is.False);
        }
    }

    /// <summary>빈 화면이나 잘못된 좌표에는 여유 거리를 적용하지 않고 다른 플레이어의 정상 시야는 유지합니다.</summary>
    [Test]
    public void InvalidViews_DoNotBlockOriginOrDisableValidViews()
    {
        var views = new[]
        {
            default(Rect), new Rect(0f, 0f, -1f, 1f), new Rect(0f, 0f, float.PositiveInfinity, 1f),
            new Rect(float.NaN, 0f, 1f, 1f), new Rect(10f, 10f, 4f, 4f)
        };
        var visibility = new SpawnVisibilityPolicy(views, 2f);
        Assert.That(visibility.IsPositionVisible(Vector2.zero), Is.False);
        Assert.That(visibility.IsPositionVisible(new Vector2(8f, 8f)), Is.True);
    }

    /// <summary>잘못된 여유 거리로 화면 안을 허용하거나 모든 지점을 막지 않도록 요청 검증과 정책 생성 시 거절합니다.</summary>
    /// <param name="visibilityMargin">음수 또는 유한하지 않은 월드 거리입니다.</param>
    [TestCase(-.01f)]
    [TestCase(float.NaN)]
    [TestCase(float.PositiveInfinity)]
    public void SettingsAndPolicy_RejectInvalidVisibilityMargin(float visibilityMargin)
    {
        var settings = new SquadSelectionSettings { visibilityMargin = visibilityMargin };
        Assert.That(settings.IsValid, Is.False);
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            new SpawnVisibilityPolicy(new[] { new Rect(-1f, -1f, 2f, 2f) }, visibilityMargin));
    }

    /// <summary>화면 네 변을 여유 거리만큼 확장하고 경계선까지 포함하는지 확인합니다.</summary>
    [Test]
    public void IsPositionVisible_IncludesMarginOnAllEdges()
    {
        var visibility = new SpawnVisibilityPolicy(new[] { new Rect(-2f, -1f, 4f, 2f) }, .5f);
        Assert.That(visibility.IsPositionVisible(new Vector2(-2.5f, -1.5f)), Is.True);
        Assert.That(visibility.IsPositionVisible(new Vector2(2.5f, 1.5f)), Is.True);
        Assert.That(visibility.IsPositionVisible(new Vector2(-2.51f, 0f)), Is.False);
        Assert.That(visibility.IsPositionVisible(new Vector2(0f, 1.51f)), Is.False);
    }

    /// <summary>음수 좌표의 화면을 확장할 때 반올림으로 오른쪽과 위쪽 경계가 줄어들지 않는지 검사합니다.</summary>
    [Test]
    public void IsPositionVisible_PreservesFractionalUpperBoundsAfterExpansion()
    {
        // 확장한 폭과 높이로 최댓값을 다시 계산하면 두 경계가 모두 0.1보다 작아지는 입력입니다.
        var view = new Rect(-31.9f, -31.9f, 30f, 30f);
        var visibility = new SpawnVisibilityPolicy(new[] { view }, 2f);
        var upperRight = new Vector2(view.xMax + 2f, view.yMax + 2f);

        Assert.That(visibility.IsPositionVisible(new Vector2(.1f, .1f)), Is.True);
        Assert.That(visibility.IsPositionVisible(upperRight), Is.True);
        Assert.That(visibility.IsSpawnAreaFullyVisible(upperRight, 0f), Is.True);
        Assert.That(visibility.IsPositionVisible(new Vector2(.10001f, .1f)), Is.False);
    }

    /// <summary>수집한 화면 목록을 다음 요청에서 재사용해도 이전 요청의 두 화면과 화면 사이의 빈 공간이 유지됩니다.</summary>
    [Test]
    public void IsPositionVisible_PreservesEachViewAfterSourceChanges()
    {
        var views = new[] { new Rect(-4f, -1f, 2f, 2f), new Rect(2f, -1f, 2f, 2f) };
        var visibility = new SpawnVisibilityPolicy(views, 0f);
        views[1] = new Rect(-1f, -1f, 2f, 2f);

        Assert.That(visibility.IsPositionVisible(new Vector2(-3f, 0f)), Is.True);
        Assert.That(visibility.IsPositionVisible(new Vector2(3f, 0f)), Is.True);
        Assert.That(visibility.IsPositionVisible(Vector2.zero), Is.False);
    }

    /// <summary>한 화면 또는 서로 겹치는 두 화면이 스폰 반경 전체를 덮으면 지점을 제외합니다.</summary>
    [Test]
    public void IsSpawnAreaFullyVisible_IncludesSingleAndOverlappingViews()
    {
        var views = new[] { new Rect(-4f, -2f, 4f, 4f), new Rect(0f, -2f, 4f, 4f) };
        var visibility = new SpawnVisibilityPolicy(views, .5f);

        Assert.That(visibility.IsSpawnAreaFullyVisible(new Vector2(2f, 0f), 2.5f), Is.True);
        Assert.That(visibility.IsSpawnAreaFullyVisible(new Vector2(2f, 0f), 2.51f), Is.False);
        Assert.That(visibility.IsSpawnAreaFullyVisible(Vector2.zero, 1f), Is.True);
        Assert.That(visibility.IsSpawnAreaFullyVisible(new Vector2(4.5f, 0f), 0f), Is.True);
    }

    /// <summary>한 단위 떨어진 두 화면이 여유 거리로 정확히 맞닿거나 겹치면 그 사이에 생성 가능한 위치가 없습니다.</summary>
    /// <param name="margin">각 화면의 네 변을 확장할 월드 거리입니다.</param>
    /// <param name="fullyVisible">두 화면이 원형 영역을 모두 덮으면 true입니다.</param>
    [TestCase(.49f, false)]
    [TestCase(.5f, true)]
    [TestCase(.75f, true)]
    public void IsSpawnAreaFullyVisible_DistinguishesGapFromSharedEdge(float margin, bool fullyVisible)
    {
        var views = new[] { new Rect(-4f, -3f, 3.5f, 6f), new Rect(.5f, -3f, 3.5f, 6f) };
        var visibility = new SpawnVisibilityPolicy(views, margin);

        Assert.That(visibility.IsSpawnAreaFullyVisible(Vector2.zero, 2f), Is.EqualTo(fullyVisible));
        Assert.That(visibility.IsSpawnAreaFullyVisible(Vector2.zero, 0f), Is.EqualTo(fullyVisible));
    }

    /// <summary>외접 사각형의 꼭짓점이 시야 밖에 있어도 원 안의 모든 좌표가 화면에 들어가면 지점을 제외합니다.</summary>
    [Test]
    public void IsSpawnAreaFullyVisible_UsesCircleWhenBoundingBoxCornersAreUncovered()
    {
        // 중심에서 가로 4, 세로 3만큼 떨어진 곳에서 두 화면의 경계가 반경 5인 원과 정확히 만납니다.
        var center = new Vector2(10f, 10f);
        var views = new[] { new Rect(4f, 7f, 12f, 6f), new Rect(6f, 4f, 8f, 12f) };
        var visibility = new SpawnVisibilityPolicy(views, 0f);

        Assert.That(visibility.IsPositionVisible(new Vector2(15f, 15f)), Is.False);
        Assert.That(visibility.IsSpawnAreaFullyVisible(center, 5f), Is.True);
        Assert.That(visibility.IsSpawnAreaFullyVisible(center, 5.01f), Is.False);
    }

    /// <summary>중심과 원둘레가 모두 덮여도 원 내부에 빈 공간이 남아 있으면 스폰 후보를 유지합니다.</summary>
    [Test]
    public void IsSpawnAreaFullyVisible_KeepsPointWithAnInteriorGap()
    {
        // 반경 2인 원 안에서 x와 y가 모두 0.5보다 크고 1보다 작은 구간만 비워 둡니다.
        var views = new[]
        {
            new Rect(-2f, -2f, 2.5f, 4f), new Rect(1f, -2f, 1f, 4f),
            new Rect(-2f, -2f, 4f, 2.5f), new Rect(-2f, 1f, 4f, 1f)
        };
        var visibility = new SpawnVisibilityPolicy(views, 0f);

        Assert.That(visibility.IsPositionVisible(new Vector2(.75f, .75f)), Is.False);
        Assert.That(visibility.IsSpawnAreaFullyVisible(Vector2.zero, 2f), Is.False);
    }

    /// <summary>시야 정책을 생략한 호출은 기존처럼 첫 유효 좌표에서 성공하고 추가 난수를 소비하지 않습니다.</summary>
    [Test]
    public void TryResolvePoint_WithoutVisibilityAcceptsFirstValidPosition()
    {
        var point = CreatePointOnNavMesh();
        var random = new AlternatingOffsetRandom();
        Assert.That(EnemySpawnPlacementPolicy.TryResolvePoint(point, random, null, out var position, out var reason),
            Is.True, reason);
        Assert.That(position.x, Is.EqualTo(point.Position.x + point.SpawnRadius * .5f).Within(.01f));
        Assert.That(random.SampleCount, Is.EqualTo(1));
    }

    /// <summary>화면 밖에서 뽑은 첫 좌표가 이동면 끝으로 보정되며 시야 안에 들어오면 반대편 좌표로 재시도합니다.</summary>
    [Test]
    public void TryResolvePoint_ResamplesWhenNavMeshProjectionMovesCandidateIntoView()
    {
        var point = CreatePointOnNavMesh();
        // 임시 이동면의 오른쪽 끝을 직접 조회해 베이크 과정에서 줄어드는 폭에 의존하지 않습니다.
        Assert.That(NavMesh.SamplePosition(point.Position + Vector3.right * 16f, out var edge, 4f, NavMesh.AllAreas), Is.True);
        point.transform.position = new Vector3(edge.position.x - .25f, edge.position.y, 0f);
        var view = new Rect(edge.position.x - .125f, edge.position.y - 1f, .25f, 2f);
        var visibility = new SpawnVisibilityPolicy(new[] { view }, 0f);
        var random = new AlternatingOffsetRandom();

        // 첫 추첨 위치와 실제 NavMesh 보정 위치가 화면 경계의 서로 다른 쪽에 있는지 먼저 검증합니다.
        Vector3 firstCandidate = point.Position + Vector3.right * (point.SpawnRadius * .5f);
        Assert.That(visibility.IsPositionVisible(firstCandidate), Is.False);
        Assert.That(NavMesh.SamplePosition(firstCandidate, out var projected, .5f, NavMesh.AllAreas), Is.True);
        Assert.That(visibility.IsPositionVisible(projected.position), Is.True);

        Assert.That(EnemySpawnPlacementPolicy.TryResolvePoint(point, random, null, out var position, out var reason,
            visibility: visibility), Is.True, reason);
        Assert.That(random.SampleCount, Is.EqualTo(2));
        Assert.That(position.x, Is.EqualTo(point.Position.x - point.SpawnRadius * .5f).Within(.01f));
        Assert.That(visibility.IsPositionVisible(position), Is.False);
    }

    /// <summary>반경 일부가 화면 밖이어도 실제로 뽑은 16개 좌표가 모두 화면 안이면 배치를 거절하고 시야 사유를 남깁니다.</summary>
    [Test]
    public void TryResolvePoint_RejectsAfterSixteenVisibleSamples()
    {
        var point = CreatePointOnNavMesh();
        var view = new Rect(point.Position.x - .75f, point.Position.y - .75f, 1.5f, 1.5f);
        var visibility = new SpawnVisibilityPolicy(new[] { view }, 0f);
        var random = new AlternatingOffsetRandom();

        Assert.That(visibility.IsSpawnAreaFullyVisible(point.Position, point.SpawnRadius), Is.False);
        Assert.That(EnemySpawnPlacementPolicy.TryResolvePoint(point, random, null, out _, out var reason,
            visibility: visibility), Is.False);
        Assert.That(random.SampleCount, Is.EqualTo(16));
        Assert.That(reason, Does.Contain("PlayerView"));
    }

    /// <summary>같은 분대가 확보한 자리는 건너뛰고, 빈 자리가 없을 때도 한 마리당 16회 안에 탐색을 끝냅니다.</summary>
    [TestCase(true, 2)]
    [TestCase(false, 16)]
    public void TryResolvePoint_RespectsReservedPositionsWithinSampleLimit(bool leftIsFree, int expectedSamples)
    {
        var point = CreatePointOnNavMesh();
        var random = new AlternatingOffsetRandom();
        bool resolved = EnemySpawnPlacementPolicy.TryResolvePoint(point, random, null, out var position, out var reason,
            isPositionAvailable: candidate => leftIsFree && candidate.x < point.Position.x);
        Assert.That(resolved, Is.EqualTo(leftIsFree));
        Assert.That(random.SampleCount, Is.EqualTo(expectedSamples));
        if (resolved) Assert.That(position.x, Is.LessThan(point.Position.x));
        else Assert.That(reason, Does.Contain("squad position"));
    }

    /// <summary>현재 씬의 이동면과 겹치지 않는 위치에 테스트용 XY 이동면을 등록하고 종료 시 해제합니다.</summary>
    /// <returns>임시 이동면 가운데에 배치한 반경 1의 활성 스폰 지점입니다.</returns>
    private SpawnPoint CreatePointOnNavMesh()
    {
        var origin = new Vector3(10000f, 10000f, 0f);
        _navigationInstance = AddTestNavMesh(origin, out _navigationData);
        _spawnPointObject = new GameObject("Spawn visibility test");
        _spawnPointObject.transform.position = origin;
        return _spawnPointObject.AddComponent<SpawnPoint>();
    }

    /// <summary>배치와 네트워크 생성 테스트에서 같은 조건으로 사용할 임시 XY 이동면을 원점에서 구워 지정 위치에 등록합니다.</summary>
    /// <param name="origin">테스트 스폰 지점을 둘 이동면 중심의 월드 좌표입니다.</param>
    /// <param name="data">등록 해제 후 호출자가 제거할 임시 데이터입니다.</param>
    /// <returns>테스트 종료 시 호출자가 해제할 이동면입니다.</returns>
    internal static NavMeshDataInstance AddTestNavMesh(Vector3 origin, out NavMeshData data)
    {
        var rotation = Quaternion.Euler(-90f, 0f, 0f);
        var surface = new NavMeshBuildSource
        {
            shape = NavMeshBuildSourceShape.Box,
            transform = Matrix4x4.TRS(Vector3.forward * .5f, rotation, Vector3.one),
            size = new Vector3(30f, 1f, 30f)
        };
        data = NavMeshBuilder.BuildNavMeshData(NavMesh.GetSettingsByID(0),
            new List<NavMeshBuildSource> { surface }, new Bounds(Vector3.zero, new Vector3(32f, 4f, 32f)),
            Vector3.zero, rotation);
        Assert.That(data, Is.Not.Null);
        var instance = NavMesh.AddNavMeshData(data, origin, rotation);
        Assert.That(instance.valid, Is.True);
        return instance;
    }

    /// <summary>InsideUnitCircle이 반경의 절반 거리에서 오른쪽과 왼쪽을 번갈아 추첨하도록 난수를 공급합니다.</summary>
    internal sealed class AlternatingOffsetRandom : IRandomSource
    {
        private int _drawCount;
        public bool IsAvailable => true;
        public int SampleCount => _drawCount / 2;

        public double NextDouble()
        {
            // 한 좌표당 반경의 제곱과 회전 비율을 차례로 소비합니다. 0회전은 오른쪽, 반 바퀴는 왼쪽입니다.
            if (_drawCount++ % 2 == 0) return .25d;
            return SampleCount % 2 == 1 ? 0d : .5d;
        }

        public uint NextUInt32() => throw new NotSupportedException();
        public int NextInt(int minInclusive, int maxExclusive) => throw new NotSupportedException();
        public float NextFloat() => throw new NotSupportedException();
        public float NextFloat(float minInclusive, float maxExclusive) => throw new NotSupportedException();
        public double NextDouble(double minInclusive, double maxExclusive) => throw new NotSupportedException();
    }
}
