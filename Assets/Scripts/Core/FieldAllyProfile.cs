using System;
using TeamHJD.Game.Bootstrap.SceneComposition;
using TeamHJD.Game.Presentation.Scene;
using UnityEngine;

/// <summary>
/// AllyPlayerBrain과 같은 Assembly-CSharp에서만 구체 타입을 압니다.
/// Bootstrap은 기존 Ally 프리팹과 전장 연결만 요청하고 행동 정책은 Player가 소유합니다.
/// </summary>
public sealed class FieldAllyProfile : ScriptableObject, IFieldAllyProfile
{
    [SerializeField] private AllyPlayerBrain _prefab;

    public GameObject Prefab => _prefab != null ? _prefab.gameObject :
        throw new InvalidOperationException("Assign the Ally Player prefab to Core/FieldAlly.");

    public bool Supports(GameObject actor) => actor != null && actor.TryGetComponent<AllyPlayerBrain>(out _);

    // 우주선 동행자는 Stage 조립이 끝난 뒤 현재 위치에서 AI를 시작합니다.
    public void Bind(GameObject actor, InitialStageCompositionRoot stage, Transform guard)
    {
        var companion = GetCompanion(actor);
        stage.BindLocalCompanion(companion);
        companion.StartStageGraph();
    }

    private static AllyPlayerActor GetCompanion(GameObject actor) =>
        actor.GetComponent<AllyPlayerActor>() ?? actor.AddComponent<AllyPlayerActor>();

    public (IMissionCompanion Companion, Action RestoreLiveState) Prepare(GameObject guest, GameObject actor)
    {
        var companion = GetCompanion(actor);
        if (!guest.TryGetComponent<PlayerWeaponAmmo>(out var source) ||
            !actor.TryGetComponent<PlayerWeaponAmmo>(out var target))
            throw new InvalidOperationException("Both field players need magazines for the handoff.");

        // 일반 월드 복원은 탄창을 채웁니다. 인계 시에는 이탈 직전의 잔탄과 재장전 시간을 이어받습니다.
        var magazines = source.CaptureCheckpoint();
        return (companion, () => target.RestoreCheckpoint(magazines));
    }
}
