using System;
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;
using TeamHJD.Game.Presentation.Scene;

#if UNITY_EDITOR && UNITY_INCLUDE_TESTS
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("Assembly-CSharp-Editor")]
#endif

namespace TeamHJD.Game.Enemies.Encounter
{
    internal enum EncounterEventTrigger { Wave, Tick }

    [Flags]
    internal enum EncounterEventData
    {
        None = 0,
        Players = 1,
        Battlefield = 2
    }

    // 같은 Match 안에서만 보관한다. 간격은 Tick 정책에만 적용한다.
    internal interface IEncounterEventPolicy
    {
        EncounterEventTrigger Trigger { get; }
        double IntervalSeconds { get; }
        EncounterEventData GetRequirements(EncounterEventContext context);
        EncounterEventSpawnPlan Plan(EncounterEventContext context);
    }

    internal interface IEncounterEventLifecycle
    {
        void CancelPending();
    }

    // 저장에 참여하는 정책만 구현한다. 준비 단계에서는 검증만 하고, 누락된 상태는 초기값으로 복원한다.
    internal interface IEncounterEventState
    {
        string StateId { get; }
        CheckpointSection Capture(double now, IEncounterEventSource source, ICheckpointPayloadCodec codec);
        Action<double, IEncounterEventSource> PrepareRestore(CheckpointSection section, ICheckpointPayloadCodec codec);
    }

    internal readonly struct EventPlayer
    {
        public readonly PlayerMatchPresence Presence;
        public readonly BattlefieldPoint Position;
        public readonly bool IsInUncapturedCell;

        public EventPlayer(PlayerMatchPresence presence, BattlefieldPoint position, bool isInUncapturedCell)
        {
            Presence = presence;
            Position = position;
            IsInUncapturedCell = isInUncapturedCell;
        }
    }

    // 스폰 위치는 경고 직전과 실제 요청 시점에만 조회한다.
    internal interface IEncounterEventSource
    {
        bool HasLivingEnemy(string enemyId);
        EncounterSpawnOrigin FindOrigin(EncounterEventContext context, string enemyId, string presetId,
            BattlefieldPoint target, double minDistance, double maxDistance, EncounterSpawnOrigin excluded);
    }

    internal sealed class EncounterEventContext
    {
        public readonly double Now;
        public readonly RegionGridSnapshot Region;
        public readonly MatchEnvironmentSnapshot Environment;
        public readonly IEncounterEventSource Source;
        public double CapturedSpawnMargin;
        public BattlefieldSpatialSnapshot Battlefield;
        public IReadOnlyDictionary<PlayerId, EventPlayer> Players;

        public EncounterEventContext(double now, RegionGridSnapshot region, MatchEnvironmentSnapshot environment,
            IEncounterEventSource source, BattlefieldSpatialSnapshot battlefield = null)
        {
            Now = now;
            Region = region;
            Environment = environment;
            Source = source;
            Battlefield = battlefield;
        }
    }
}
