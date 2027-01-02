// EncounterSceneBinding의 분대 선택 설정에서 자동 편성의 전장 판단 기준을 조정합니다.
// 시간은 필드 게임 초 단위이며, 모든 비율은 Inspector에서 백분율로 입력합니다.
using System;
using UnityEngine;

/// <summary>EncounterStrategyPolicy가 예산 배분 전에 읽는 지역 선정 조건과 유지 시간입니다.</summary>
[Serializable]
public sealed class EncounterStrategySettings
{
    [Header("집중 돌파")]
    [Tooltip("플레이어가 없는 지역의 지원 DPS가 후보 지역 평균의 이 비율 이하면 돌파 후보입니다. 평균이 0이면 비교하지 않습니다.")]
    [Range(0, 100)] public int weakFirepowerPercent = 70;
    [Tooltip("플레이어가 없는 지역에서 목표 체력이 이 비율 이하면 화력과 관계없이 돌파 후보입니다.")]
    [Range(0, 100)] public int weakHealthPercent = 35;
    [Tooltip("목표 체력이 이 비율 이하면 플레이어 수와 관계없이 돌파 후보 중 최우선입니다.")]
    [Range(0, 100)] public int criticalHealthPercent = 15;
    /// <summary>체력이 정확히 임계치인 시설도 포함하도록 시설 체력과 같은 float 정밀도로 변환한 비율입니다.</summary>
    internal float CriticalHealthRatio => (float)(criticalHealthPercent / 100d);
    [Tooltip("한 번 선택한 돌파 지역을 유지하는 필드 게임 시간입니다. 단위는 초입니다.")]
    [Min(0)] public float breakthroughSeconds = 15;
    [Tooltip("돌파 종료 후 같은 목표 셀을 다시 선정하기까지 기다리는 필드 게임 시간입니다. 단위는 초입니다.")]
    [Min(0)] public float breakthroughCooldownSeconds = 30;

    [Header("전선 유지")]
    [Tooltip("주변 몬스터가 이 수 이상이고 병력 적음 기준을 초과해야 전선 유지 후보가 됩니다.")]
    [Min(1)] public int minimumEnemies = 5;
    [Tooltip("지원 DPS가 후보 지역 평균의 이 비율 이상이면 플레이어가 없어도 강한 전선으로 봅니다. 평균이 0이면 비교하지 않습니다.")]
    [Min(100)] public int strongFirepowerPercent = 130;
    [Tooltip("주변 병력 비율이 이 값 이상이면 돌파 우선순위를 낮추고 다른 지역 돌파 중에 전선 유지 후보로 봅니다.")]
    [Range(0, 100)] public int crowdedEnemyPercent = 40;
    [Tooltip("주변 플레이어가 이 수 이상인 교전 지역을 전선 유지 후보 중 우선합니다.")]
    [Min(2)] public int groupedPlayerCount = 2;
    [Tooltip("동시에 유지할 수 있는 전선의 최대 개수입니다. 0이면 전선 유지를 선택하지 않습니다.")]
    [Min(0)] public int maxHoldAreas = 2;
    [Tooltip("전선 유지 지역을 다시 평가하기 전까지의 필드 게임 시간입니다. 단위는 초입니다.")]
    [Min(0)] public float holdSeconds = 10;
}
