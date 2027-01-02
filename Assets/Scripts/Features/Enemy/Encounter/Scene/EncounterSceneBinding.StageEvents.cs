// Core가 등장 전 체크포인트를 저장한 뒤 점유율 단계와 사건 ID를 전달합니다.
// 현재 호스트의 격자만 받아 Pipeline에 생성을 요청하고, 전원 생성 시 대표 ID를 Core에 반환합니다.
// 이후 Core가 실제 사망을 알리면 같은 Pipeline에서 해당 사건의 전원 처치 여부를 확인합니다.
// 일반 자동 편성 시에는 Core의 확정된 처치 상태로 현재 씬에 허용된 분대를 조회합니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;

public sealed partial class EncounterSceneBinding : IFieldBossSpawnService, IFieldBossGroupStatus
{
    private StageEncounterSettings _stageSettings;
    private Func<StageProgressSnapshot> _stageProgress;

    /// <summary>자동 편성을 계획할 때만 현재 매치의 중간보스 처치 상태를 읽습니다.</summary>
    /// <returns>현재 스테이지에서 허용한 분대입니다. 진행 정보가 없거나 다른 매치의 값이면 시작 단계로 제한합니다.</returns>
    private IReadOnlyCollection<EnemySquadPreset> GetUnlockedSquads()
    {
        if (_stageSettings == null) return null;
        var progress = _stageProgress?.Invoke();
        return _stageSettings.GetUnlockedSquads(progress != null && progress.MatchId == _boundMatchId ? progress : null);
    }

    /// <summary>Core가 승인한 사건을 기존 이벤트 요청 서비스로 전달합니다. 점유율은 Core에서만 판단합니다.</summary>
    /// <param name="eventId">같은 사건을 재시도할 때 유지하는 ID입니다.</param>
    /// <param name="thresholdPercent">승인된 점유율 단계입니다. 단위는 퍼센트입니다.</param>
    /// <param name="regions">Core가 진행을 판단한 현재 매치의 점유 격자입니다.</param>
    /// <param name="actor">분대 전원 생성이 확인되면 최초 결과의 대표 ID를 반환합니다.</param>
    /// <param name="reason">실패 시 Core가 대기 상태에 표시할 사유입니다.</param>
    /// <returns>새로 생성했거나 같은 사건의 성공 결과를 확인하면 true입니다.</returns>
    public bool TrySpawnFieldBoss(Guid eventId, int thresholdPercent, RegionGridSnapshot regions, out EntityId actor, out string reason)
    {
        actor = default;
        reason = "FieldBossMatchUnavailable";
        if (eventId == Guid.Empty || regions == null || regions.MatchId != _boundMatchId ||
            !IsServer || !ReferenceEquals(regions, regionBinding?.Source?.Snapshot)) return false;

        // 정규 생산 전에 요청이 도착해도 생명과 통계 구독을 먼저 연결합니다.
        EnsurePipeline();
        if (!CanSubmitEvent()) return false;
        return _pipeline.TrySubmitFieldBoss(eventId, thresholdPercent, out actor, out reason);
    }

    /// <summary>Core가 실제 HP 사망을 전달한 시점에만 해당 분대의 생존 목록을 갱신합니다.</summary>
    /// <param name="eventId">Core가 진행 중인 중간보스 사건 ID입니다.</param>
    /// <param name="actor">현재 매치에서 사망이 확인된 적의 ID입니다.</param>
    /// <returns>해당 사건의 마지막 구성원이 이번에 사망한 경우에만 true입니다.</returns>
    public bool IsLastMemberDeath(Guid eventId, EntityId actor)
        => IsServer && _pipeline != null && _pipeline.RecordFieldBossDeath(eventId, actor);
}
