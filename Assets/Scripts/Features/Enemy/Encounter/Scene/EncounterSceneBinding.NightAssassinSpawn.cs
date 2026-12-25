// 기존 씬에 저장된 야간 기습 설정을 유지하고 정책에서 검사 시점의 값을 읽을 수 있도록 연결합니다.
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

    /// <summary>플레이 중 변경한 유예 시간과 재발동 대기 시간, 출현 거리 설정을 조회하는 함수를 제공합니다.</summary>
    private EncounterEventSettings EventSettings => new()
    {
        Ambush = () => (assassinSpawnDelaySeconds, assassinSpawnCooldownSeconds,
            assassinSpawnMinDistance, assassinSpawnMaxDistance)
    };
}
