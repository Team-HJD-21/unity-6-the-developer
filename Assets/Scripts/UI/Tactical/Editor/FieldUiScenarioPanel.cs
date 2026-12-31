using System;
using System.Linq;
using TeamHJD.Game.Application;
using TeamHJD.Game.Bootstrap;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Editor;
using TeamHJD.Game.Presentation;
using TeamHJD.Game.Presentation.Scene;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using Object = UnityEngine.Object;

/// <summary>Stage_1의 실제 HUD에서 같은 경계와 확보 연출을 반복해서 검수합니다.</summary>
[InitializeOnLoad]
internal static class FieldUiScenarioPanel
{
    internal enum Scenario { Access, Capture, DistantOutline, ReducedMotion }
    private enum Phase { WaitingForField, BeforeSweep, BeforeNotice, Ready }

    private sealed class Preview
    {
        public BattlefieldDebugPanel Pane;
        public TacticalCommandController Hud;
        public Rigidbody2D Actor;
        public RegionGridSnapshot Baseline, Secured;
        public Vector3 OriginalPosition;
        public Vector2? Viewpoint;
        public Scenario Scenario;
        public Phase Phase;
        public double AdvanceAt;
        public bool MovedActor, OpenedMap;
    }

    private const float ReviewFadeDistance = 2.5f;
    private static Preview _current;
    private static string _status;

    static FieldUiScenarioPanel()
    {
        BattlefieldDebugPanel.DrawFieldUiScenarios += Draw;
        AssemblyReloadEvents.beforeAssemblyReload += Stop;
        EditorApplication.playModeStateChanged += state =>
        {
            if (state == PlayModeStateChange.ExitingPlayMode) End(false);
        };
    }

    private static void Draw(BattlefieldDebugPanel pane)
    {
        using var box = new EditorGUILayout.VerticalScope(EditorStyles.helpBox);
        var hud = FindHud();
        bool ready = IsReady(hud);
        EditorGUILayout.HelpBox(ready
            ? "Game View를 보면서 확인하세요. 확보는 HUD·지도에 사용하는 검증용 표시입니다."
            : "Stage_1을 혼자 Play하고 Field 진입 연출이 끝난 뒤 사용하세요. Editor Pause 중에는 재생 버튼이 잠깁니다.",
            MessageType.Info);
        using (new EditorGUI.DisabledScope(!ready))
        {
            if (GUILayout.Button("1. 잠금·해금 경계 보기")) Start(pane, hud, Scenario.Access);
            if (GUILayout.Button("2. 첫 구역 확보 재생")) Start(pane, hud, Scenario.Capture);
            if (GUILayout.Button("3. 거리 밖 이전 경계 보기")) Start(pane, hud, Scenario.DistantOutline);
            if (GUILayout.Button("4. 동작 효과 감소 비교")) Start(pane, hud, Scenario.ReducedMotion);
        }
        if (_current != null)
        {
            EditorGUILayout.LabelField("표시 점유 셀", hud?.DisplayedRegions?.CapturedCellCount.ToString() ?? "—");
            using (new EditorGUI.DisabledScope(!ready || _current.Phase != Phase.Ready || hud.IsTransitioning))
            {
                if (GUILayout.Button(hud != null && hud.IsOpen ? "같은 위치에서 Field 보기" : "현재 Preview 전술지도 보기"))
                    ToggleMap();
            }
            if (GUILayout.Button("검증 종료 · 원래 위치로")) Stop();
        }
        if (!string.IsNullOrEmpty(_status)) EditorGUILayout.HelpBox(_status, MessageType.None);
    }

    private static TacticalCommandController FindHud()
    {
        if (!EditorApplication.isPlaying) return null;
        if (_current != null && _current.Hud != null) return _current.Hud;
        return Object.FindObjectsByType<InitialStagePlayerHUD>(FindObjectsSortMode.None)
            .FirstOrDefault(hud => hud.gameObject.scene.path == AppRoot.DefaultStage1Scene && hud.HasFieldActor)?.Tactical;
    }

    private static bool IsReady(TacticalCommandController hud)
    {
        if (!EditorApplication.isPlaying || EditorApplication.isPaused || hud == null || !hud.isActiveAndEnabled ||
            hud.gameObject.scene.path != AppRoot.DefaultStage1Scene ||
            hud.View == null || hud.Regions == null || !hud.IsHudEntryComplete || !hud.Source.HasFieldActor ||
            hud.Source.LocalPlayer == null || hud.Source.LocalPlayer.curHp <= 0 || HudPresentationVisibility.IsSuppressed)
            return false;
        return IsSolo();
    }

    private static bool IsSolo()
    {
        var network = Unity.Netcode.NetworkManager.Singleton;
        return network == null || !network.IsListening || network.IsHost && network.ConnectedClientsIds.Count == 1;
    }

    internal static bool Start(BattlefieldDebugPanel pane, TacticalCommandController hud, Scenario scenario)
    {
        if (!IsReady(hud)) return false;
        if (!TryBuildSnapshots(hud, out var baseline, out var secured) || scenario != Scenario.Access && secured == null)
        {
            _status = "현재 Stage_1 Grid에서 CU 셀과 첫 구역의 확보 대상을 찾지 못했습니다.";
            return false;
        }
        var actor = hud.Source.LocalPlayer.GetComponent<Rigidbody2D>();
        if (actor == null) return false;
        if (_current == null || _current.Pane != pane || _current.Hud != hud || _current.Actor != actor)
        {
            Stop();
            _current = new Preview { Pane = pane, Hud = hud, Actor = actor, OriginalPosition = actor.transform.position };
            pane.Disposing += Stop;
            EditorApplication.update += Tick;
        }
        var preview = _current;
        preview.Baseline = baseline;
        preview.Secured = secured;
        preview.Scenario = scenario;
        preview.Viewpoint = FindViewpoint(baseline, secured, preview.OriginalPosition, scenario);
        preview.Phase = Phase.WaitingForField;
        preview.AdvanceAt = EditorApplication.timeSinceStartup + .12;
        ApplyFrame(preview, baseline);
        if (!hud.IsEditorTerritoryPreviewing) { Stop(); return false; }
        if (hud.IsOpen) hud.Close();
        _status = preview.Viewpoint.HasValue ? "검증 위치를 맞추는 중입니다." : "현재 위치에서 검증합니다. 전술지도에서도 경계를 확인할 수 있습니다.";
        return true;
    }

    private static bool TryBuildSnapshots(TacticalCommandController hud, out RegionGridSnapshot baseline, out RegionGridSnapshot secured)
    {
        baseline = secured = null;
        var live = hud.Regions;
        var grid = live.Definition;
        if (!hud.TryControlPosition(out var cu) ||
            !grid.TryGetCellIndex(new BattlefieldPoint(cu.x, cu.y), out int initialCell) ||
            !grid.CapturableCells[initialCell]) return false;

        int firstRegion = grid.RegionIds[initialCell];
        var cells = Enumerable.Range(0, grid.Geometry.TotalCellCount)
            .Where(cell => grid.RegionIds[cell] == firstRegion && grid.CapturableCells[cell]).ToArray();
        if (firstRegion <= 0) return false;
        Guid previewGrid = Guid.NewGuid();
        baseline = RegionGridSnapshot.FromCapturedCells(live.MatchId, previewGrid, 0,
            RegionPolicyMode.Static, grid, new[] { initialCell }, new[] { firstRegion });
        if (cells.Length > 1)
        {
            int nextRegion = grid.RegionIds.Where((id, cell) => id > firstRegion && grid.CapturableCells[cell]).DefaultIfEmpty().Min();
            var opened = nextRegion > 0 ? new[] { firstRegion, nextRegion } : new[] { firstRegion };
            secured = RegionGridSnapshot.FromCapturedCells(live.MatchId, previewGrid, 1,
                RegionPolicyMode.Static, grid, cells, opened, new RegionGridChange(RegionChangeKind.StaticSecured, 0, 1, new[] { firstRegion }));
        }
        return true;
    }

    private static Vector2? FindViewpoint(RegionGridSnapshot baseline, RegionGridSnapshot secured, Vector2 origin, Scenario scenario)
    {
        var edges = scenario == Scenario.Access
            ? RegionBoundaryGeometry.BuildAccessBoundaries(baseline).Locked
            : RegionBoundaryGeometry.Build(baseline);
        foreach (var edge in edges.OrderBy(candidate => ((candidate.Start + candidate.End) * .5f - origin).sqrMagnitude))
        {
            Vector2 center = (edge.Start + edge.End) * .5f;
            Vector2 towardField = -edge.Inward;
            Vector2 target = center + towardField * (scenario == Scenario.Access ? 2.6f : 4.6f);
            if (!NavMesh.SamplePosition(new Vector3(target.x, target.y, 0), out var hit, 1.75f, NavMesh.AllAreas)) continue;
            Vector2 point = hit.position;
            float distance = Vector2.Dot(point - center, towardField);
            if (distance < (scenario == Scenario.DistantOutline ? ReviewFadeDistance + .3f : 1) || distance > 5.6f) continue;
            if (scenario != Scenario.Access)
            {
                Vector2 outside = center + towardField * .25f;
                if (!secured.TryIsCapturedAt(new BattlefieldPoint(outside.x, outside.y), out bool expandsHere) || !expandsHere)
                    continue;
            }
            return point;
        }
        return null;
    }

    private static double ApplyFrame(Preview preview, RegionGridSnapshot snapshot) =>
        preview.Hud.SetEditorTerritoryPreview(snapshot, preview.Scenario == Scenario.ReducedMotion,
            preview.Scenario == Scenario.DistantOutline ? ReviewFadeDistance : null);

    private static void Tick()
    {
        var preview = _current;
        if (preview == null) return;
        var hud = preview.Hud;
        if (!EditorApplication.isPlaying || hud == null || preview.Actor == null || !hud.IsEditorTerritoryPreviewing ||
            hud.Source.LocalPlayer == null || hud.Source.LocalPlayer.curHp <= 0 || !hud.Source.HasFieldActor ||
            hud.Source.LocalPlayer.gameObject != preview.Actor.gameObject || hud.Regions?.MatchId != preview.Baseline.MatchId ||
            !ReferenceEquals(hud.Regions.Definition, preview.Baseline.Definition) || !IsSolo())
        {
            End(false);
            return;
        }
        if (EditorApplication.isPaused || hud.IsTransitioning || hud.IsOpen || HudPresentationVisibility.IsSuppressed ||
            CameraManager.Current?.HasOverride == true) return;

        switch (preview.Phase)
        {
            case Phase.WaitingForField when EditorApplication.timeSinceStartup >= preview.AdvanceAt:
                if (preview.Viewpoint is Vector2 point)
                {
                    MoveActor(preview, new Vector3(point.x, point.y, preview.OriginalPosition.z));
                    preview.MovedActor = true;
                }
                preview.AdvanceAt = EditorApplication.timeSinceStartup + .4;
                preview.Phase = preview.Scenario == Scenario.Access ? Phase.Ready : Phase.BeforeSweep;
                _status = preview.Scenario == Scenario.Access
                    ? "황동 잠금 표시와 청회색 해금 유도선을 비교하세요."
                    : "잠시 후 첫 구역이 확보됩니다.";
                break;
            case Phase.BeforeSweep when EditorApplication.timeSinceStartup >= preview.AdvanceAt:
                preview.AdvanceAt = ApplyFrame(preview, preview.Secured);
                preview.Phase = Phase.BeforeNotice;
                _status = preview.Scenario switch
                {
                    Scenario.DistantOutline => "검증용 2.5m 표시 범위 밖에서 이전 경계가 잠깐 드러납니다.",
                    Scenario.ReducedMotion => "확보 후의 선을 바로 표시합니다.",
                    _ => "이전 선, 확보 파동, 새 외곽 점등을 순서대로 확인하세요."
                };
                break;
            case Phase.BeforeNotice when Time.unscaledTimeAsDouble >= preview.AdvanceAt:
                GameAlerts.TryShowIfIdle("점유 완료", AlertTone.Success, $"field-ui-review/{preview.Baseline.GridId:N}");
                preview.Phase = Phase.Ready;
                break;
        }
    }

    internal static void ToggleMap()
    {
        var preview = _current;
        if (preview == null || preview.Phase != Phase.Ready) return;
        if (preview.Hud.IsOpen) preview.Hud.Close();
        else if (preview.Hud.Open()) preview.OpenedMap = true;
    }

    internal static void Stop() => End(true);

    private static void End(bool restorePosition)
    {
        var preview = _current;
        if (preview == null) return;
        _current = null;
        preview.Pane.Disposing -= Stop;
        EditorApplication.update -= Tick;
        if (preview.Hud != null)
        {
            preview.Hud.ClearEditorTerritoryPreview();
            if (preview.OpenedMap && preview.Hud.IsOpen) preview.Hud.Close();
            if (restorePosition && preview.MovedActor && preview.Actor != null && preview.Hud.Source.HasFieldActor &&
                preview.Hud.Source.LocalPlayer != null && preview.Hud.Source.LocalPlayer.curHp > 0 &&
                preview.Hud.Source.LocalPlayer.gameObject == preview.Actor.gameObject &&
                preview.Hud.Regions?.MatchId == preview.Baseline.MatchId && IsSolo())
                MoveActor(preview, preview.OriginalPosition);
        }
        _status = null;
    }

    private static void MoveActor(Preview preview, Vector3 point)
    {
        preview.Actor.linearVelocity = Vector2.zero;
        preview.Actor.position = point;
        preview.Actor.transform.position = point;
        Physics2D.SyncTransforms();
        if (preview.Hud.OutputCamera != null && preview.Hud.OutputCamera.TryGetComponent<MatchCameraFollow>(out var follow))
            follow.SnapToTarget();
    }
}
