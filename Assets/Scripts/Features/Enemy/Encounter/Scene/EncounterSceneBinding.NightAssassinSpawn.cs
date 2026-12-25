using TeamHJD.Game.Enemies.Encounter;
using UnityEngine;
using UnityEngine.Serialization;

public sealed partial class EncounterSceneBinding
{
    /// <summary>경고를 보낸 뒤 스폰을 요청하기까지의 유예 시간입니다. 단위는 필드 게임초입니다.</summary>
    [Header("야간 암살자 스폰")]
    [SerializeField, Min(0f), FormerlySerializedAs("wolfAmbushDelaySeconds"), FormerlySerializedAs("ambushSpawnDelaySeconds")]
    private float assassinSpawnDelaySeconds = 5f;
    /// <summary>마지막 BlackWolf가 사라진 뒤 새 기습 유예를 시작하기까지의 필드 게임초입니다.</summary>
    [SerializeField, Min(0f), FormerlySerializedAs("wolfAmbushCooldownSeconds"), FormerlySerializedAs("ambushCooldownSeconds")]
    private float assassinSpawnCooldownSeconds = 60f;
    /// <summary>조회된 각 플레이어와 후보의 스폰 반경 가장자리 사이에 남겨야 하는 최소 월드 거리입니다.</summary>
    [SerializeField, Min(0f), FormerlySerializedAs("wolfAmbushMinimumDistance"), FormerlySerializedAs("ambushMinSpawnDistance")]
    private float assassinSpawnMinDistance = 42f;
    /// <summary>기습 대상 플레이어부터 후보 스폰 지점의 중심까지 허용하는 최대 월드 거리입니다.</summary>
    [SerializeField, Min(0f), FormerlySerializedAs("wolfAmbushMaximumDistance"), FormerlySerializedAs("wolfAmbuㅋshMaximumDistance"), FormerlySerializedAs("ambushMaxSpawnDistance")]
    private float assassinSpawnMaxDistance = 60f;

    // 기존 Scene 직렬화 경로를 유지하면서 현재 Inspector 값만 제공한다.
    private EncounterEventSettings EventSettings => new()
    {
        Ambush = () => (assassinSpawnDelaySeconds, assassinSpawnCooldownSeconds,
            assassinSpawnMinDistance, assassinSpawnMaxDistance)
    };
}
