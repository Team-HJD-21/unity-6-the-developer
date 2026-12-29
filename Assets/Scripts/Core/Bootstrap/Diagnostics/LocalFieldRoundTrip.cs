#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TeamHJD.Game.Application;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Infrastructure;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace TeamHJD.Game.Bootstrap.SceneComposition
{
    /// <summary>로컬 무인 검사에서만 결과를 주입합니다. 실제 NGO 씬 동기화와 Host의 출격 경로를 검증합니다.</summary>
    internal static class LocalFieldRoundTrip
    {
        public static async Task Run(AppRoot app, bool host, CancellationToken token)
        {
            var matches = app.NetworkMatches;
            var first = matches.Descriptor.Config.MatchId;
            var stage = UnityEngine.Object.FindAnyObjectByType<InitialStageNetworkBinding>();
            await CheckSaveOwnership(app, stage, host, token);
            await CheckPresence(stage, host, visitingHost: true, token);
            await CheckPresence(stage, host, visitingHost: false, token);
            await CompleteAndReturn(app, host, MatchOutcome.Defeat, token);
            if (host)
            {
                await Task.Delay(1250, token);
                await app.GameFlow.LaunchMissionAsync(AppRoot.DefaultStage1Scene, token);
            }
            await Until(() => matches.IsGameplayRunning && app.GameFlow.Phase == GameFlowPhase.Mission, token);
            stage = UnityEngine.Object.FindAnyObjectByType<InitialStageNetworkBinding>();
            await Until(() => stage != null && stage.FieldPartner.HasValue, token);
            var second = matches.Descriptor;
            if (second.Config.MatchId == first || second.Participants.Count != 2 || matches.Completion != null ||
                SceneManager.GetActiveScene().path != AppRoot.DefaultStage1Scene || app.Screens.Top?.Kind == ScreenKind.MatchResult)
                throw new InvalidOperationException("Shared relaunch retained first match state.");
            await CheckSaveOwnership(app, stage, host, token);
            Debug.Log($"CORE_PAIR_RELAUNCH {second.Config.MatchId.Value}");
            await CompleteAndReturn(app, host, MatchOutcome.Victory, token);
            await Task.Delay(host ? 2600 : 1400, token);
        }

        // 임시 저장소라도 전장과 구조 기록은 Host만 소유합니다. peer 번호로 개인 파일을 만들지 않습니다.
        private static async Task CheckSaveOwnership(AppRoot app, InitialStageNetworkBinding binding, bool host,
            CancellationToken token)
        {
            var match = binding.Matches.Descriptor;
            var owner = match.Participants.Single(p => p.IsHost).PlayerId;
            var guest = match.Participants.Single(p => !p.IsHost).PlayerId;
            string world = owner.Value + "/" + app.CampaignSlot.Value + "/" + match.Config.StageId.Value;
            var recovery = GrowthSaveService.SlotForOwner("recovery/" + world);
            var turrets = GrowthSaveService.SlotForOwner("field/" + world);
            var transient = GrowthSaveService.SlotForOwner("player/" + guest.Value);
            var saves = binding.GetComponent<InitialStageCompositionRoot>().GrowthSaves;
            bool Owns(CheckpointSlot slot) => saves.Any(s => s.Slot.Value == slot.Value);

            if (Owns(transient) || Owns(turrets) != host || Owns(recovery) != host ||
                saves.Any(s => s.LastError != null))
                throw new InvalidOperationException("Personal and shared save ownership differ from the match roles.");
            var record = await app.ReadCheckpointAsync(recovery, token);
            if ((record != null) != host || await app.ReadCheckpointAsync(transient, token) != null ||
                (!host && await app.ReadCheckpointAsync(turrets, token) != null))
                throw new InvalidOperationException("Unexpected recovery, guest or shared turret file on disk.");
            Debug.Log($"CORE_PAIR_STORAGE match={match.Config.MatchId.Value} shared={host} recovery={record != null} transient=False");
        }

        // 문 상호작용을 우회하고 출입 성공 시점부터 검사합니다. 같은 Scene에서 위치 상태만 바뀌어도
        // 전장에 남은 쪽과 방문한 쪽 모두 새 관측 전까지 동료를 지워야 합니다.
        private static async Task CheckPresence(InitialStageNetworkBinding binding, bool host,
            bool visitingHost, CancellationToken token)
        {
            var local = binding.GetComponent<InitialStageCompositionRoot>().LocalPlayerActors.Values.Single();
            var visitor = local;
            if (host && !visitingHost)
            {
                var peer = binding.Matches.Descriptor.Participants.Single(p => !p.IsHost);
                if (!binding.TryGetRemoteAuthorityActor(peer.ConnectionId, out visitor))
                    throw new InvalidOperationException("Host lost its guest actor.");
            }
            var presence = visitor.GetComponent<PlayerMatchPresence>();
            if (host)
            {
                await Task.Delay(1100, token);
                presence.Report(MatchPlayerLocation.Spaceship);
            }
            var expected = host || !visitingHost ? MatchPlayerLocation.Spaceship : MatchPlayerLocation.Field;
            await Until(() => !binding.FieldPartner.HasValue && presence.Location == expected, token);
            if (host)
            {
                await Task.Delay(950, token);
                presence.Report(MatchPlayerLocation.Field);
            }
            await Until(() => binding.FieldPartner.HasValue && presence.Location == MatchPlayerLocation.Field, token);
            Debug.Log("CORE_PAIR_VISIT " + (visitingHost ? "host" : "guest"));
        }

        private static async Task CompleteAndReturn(AppRoot app, bool host, MatchOutcome outcome, CancellationToken token)
        {
            var matches = app.NetworkMatches;
            var current = matches.Descriptor.Config.MatchId;
            if (host)
            {
                await Task.Delay(1700, token);
                app.CompleteCurrentMatch(outcome, 1);
            }
            await Until(() => matches.Completion != null && app.Screens.Top?.Kind == ScreenKind.MatchResult, token);
            var completion = matches.Completion;
            if (completion.Result.MatchId != current || completion.Result.Outcome != outcome ||
                matches.IsGameplayRunning || app.Screens.Top.Completion != completion)
                throw new InvalidOperationException("Result and match differ.");
            Debug.Log($"CORE_PAIR_RESULT {current.Value} {completion.Result.Outcome} rewards={completion.RewardReceipt.CurrencyDeltas.Count}");

            if (host)
            {
                await Task.Delay(1200, token);
                await app.GameFlow.ReturnToSpaceshipAsync(token);
            }
            await Until(() => SceneManager.GetActiveScene().path == AppRoot.DefaultHubScene &&
                app.GameFlow.Phase == GameFlowPhase.Spaceship, token);
            if (matches.Descriptor != null || !app.CurrentMatchId.IsEmpty ||
                app.NetworkSession is not NgoNetworkSession ngo || !ngo.IsListening)
                throw new InvalidOperationException("Expected an empty hub with the same live network session.");
            Debug.Log($"CORE_PAIR_HUB {outcome}");
        }

        private static async Task Until(Func<bool> condition, CancellationToken token)
        {
            while (!condition())
            {
                token.ThrowIfCancellationRequested();
                await Task.Yield();
            }
        }
    }
}
#endif
