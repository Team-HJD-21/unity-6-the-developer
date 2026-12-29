using System;
using System.Collections.Generic;
using TeamHJD.Game.Application;
using TeamHJD.Game.Domain;
using TeamHJD.Game.FieldTurrets;
using UnityEngine;
using EntityId = TeamHJD.Game.Domain.EntityId;

/// <summary>훈련장 제어장치와 포탑 사이의 세 칸에 실제 전장의 인접 점유 규칙을 적용합니다.</summary>
internal sealed class PlayerTutorialCapture : IDisposable
{
    internal const int HoldSeconds = 10;
    private const double LossSeconds = 30;
    private readonly FieldTurretController _power;
    private readonly RegionRuntime _regions;
    private readonly AdjacentCellCapture _rule;
    private readonly List<EnemySpatialInput> _enemies = new();
    private readonly List<int> _cells = new();

    internal int Owned => _regions.Snapshot.CapturedCellCount;
    internal int Total => _regions.Snapshot.Definition.CapturableCellCount;
    internal Transform Target { get; private set; }
    internal bool Complete => Owned == Total && _enemies.Count == 0;
    internal string Instruction { get; private set; }

    internal PlayerTutorialCapture(MatchId match, FieldTurretController power, Vector2 controlUnit)
    {
        _power = power;
        var zones = power.CreateUnlockZoneDefinition(controlUnit);
        var definition = FieldTurretRegionGridAdapter.CreateDefinition(zones);
        int seed = definition.GetCellIndex(zones.CuCellX, zones.CuCellY);
        _rule = new AdjacentCellCapture(definition, seed);
        _regions = new RegionRuntime(match, definition);
        // 수리한 포탑은 이미 해금되어 있습니다. 지도의 점유만 제어장치 한 칸부터 시작합니다.
        _regions.TryApply(_regions.Snapshot, new[] { seed }, RegionCaptureUpdateMode.Replace, RegionChangeKind.Baseline);
        _regions.TryUnlockThrough(_regions.Snapshot, zones.ZoneCount);
        power.SetRegionAccessPolicy(new RegionAccessPolicy(_regions));
    }

    internal void Tick(double now, List<EnemyHealth> wave)
    {
        Target = null;
        _enemies.Clear();
        foreach (var enemy in wave)
        {
            if (enemy == null || enemy.IsDead || !enemy.gameObject.activeInHierarchy) continue;
            if (Target == null) Target = enemy.transform;
            Vector2 point = enemy.transform.position;
            _enemies.Add(new EnemySpatialInput(new EntityId(enemy.name), new BattlefieldPoint(point.x, point.y)));
        }

        var basis = _regions.Snapshot;
        if (_rule.Tick(now, basis, _enemies, HoldSeconds, LossSeconds, _cells, out _, out var secured))
        {
            var reason = secured.Length > 0 ? RegionChangeKind.StaticSecured : RegionChangeKind.AdjacentCapture;
            _regions.TryApply(basis, _cells, RegionCaptureUpdateMode.Replace, reason, secured);
        }

        if (Owned == Total)
            Instruction = Complete ? PlayerTutorialText.Get("capture.complete") : PlayerTutorialText.Get("capture.remaining", _enemies.Count);
        else if (_rule.Progress.Count == 0)
            Instruction = PlayerTutorialText.Get("capture.connected");
        else
        {
            // 가로 한 줄에서 제어장치 반대쪽으로 한 칸씩만 확장합니다.
            var next = _rule.Progress[0];
            int percent = (int)(100 * next.HoldSeconds / HoldSeconds);
            if (next.IsContested)
                Instruction = PlayerTutorialText.Get("capture.paused", percent);
            else if (_enemies.Count > 0)
                Instruction = PlayerTutorialText.Get("capture.fight", percent, _enemies.Count);
            else
                Instruction = PlayerTutorialText.Get("capture.progress", percent);
        }
    }

    public void Dispose()
    {
        if (_power != null && ReferenceEquals(_power.Regions, _regions)) _power.SetRegionAccessPolicy(null);
        _regions.Dispose();
    }
}
