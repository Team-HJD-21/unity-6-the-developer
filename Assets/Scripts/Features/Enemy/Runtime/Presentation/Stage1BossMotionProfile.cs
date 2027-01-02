using System;
using UnityEngine;

// 최종보스 컨트롤러가 매 프레임 서버의 행동 진행률을 자세 번호로 바꾸고, 해당 자세의 발에 그림자와 흙먼지를 맞출 때 읽습니다.
// 프레임 번호와 접지 좌표는 같은 원본 시트를 기준으로 작성합니다.
[CreateAssetMenu(menuName = "Enemy/Stage 1 Boss/Motion Profile")]
public sealed class Stage1BossMotionProfile : ScriptableObject
{
    /// <summary>대침식 시작 후 지정한 시각부터 표시할 방향별 시트의 자세입니다.</summary>
    [Serializable]
    internal struct TimedPose
    {
        [Tooltip("대침식 시작 후 지난 시간입니다. 단위는 1/100초입니다.")]
        public int startCentiseconds;
        [Tooltip("해당 방향의 첫 자세를 0으로 세는 프레임 번호입니다.")]
        public int frame;
    }

    /// <summary>돌진 시트의 피벗을 기준으로 잰 접지 위치입니다. 지지발 X가 0인 프레임은 공중 자세입니다.</summary>
    [Serializable]
    internal struct FootContact
    {
        public int x;
        public int y;
        [Tooltip("반대 발의 X 좌표입니다. 0이면 지지발만 지면에 닿습니다.")]
        public int otherX;
    }

    [Header("도약 · 각 구간의 정규화된 프레임 시작 시점")]
    [SerializeField] internal float[] leapPreparationStarts;
    [SerializeField] internal float[] leapFlightStarts;
    [SerializeField] internal float[] leapRecoveryStarts;

    [Header("근접 공격 · 정규화된 프레임 시작 시점")]
    [Tooltip("일반 근접 공격의 프레임 시작 비율입니다. 접촉 자세는 원본 타격 이벤트인 2/7에 맞춥니다.")]
    [SerializeField] internal float[] meleeFrameStarts;
    [Tooltip("1페이즈 준비와 복귀 자세의 시작 비율입니다. 접촉 자세는 일반 공격과 같은 시점입니다.")]
    [SerializeField] internal float[] openingMeleeFrameStarts;
    [SerializeField] internal float[] slamWindupStarts;

    [Header("돌진 · 준비와 제동")]
    [Tooltip("650ms 원본 모션에서 각 준비 자세가 시작되는 시각입니다. 실제 서버 예고 길이에 맞춰 재생합니다.")]
    [SerializeField] internal int[] chargeWindupStartsMs;
    [Tooltip("제동 구간에 순서대로 표시할 자세 번호입니다. 후딜이 길어지면 마지막 자세를 유지합니다.")]
    [SerializeField] internal int[] chargeRecoveryPoses;

    [Header("돌진 · 프레임별 발 접지 위치(픽셀)")]
    [SerializeField] internal FootContact[] downChargeContacts;
    [SerializeField] internal FootContact[] leftChargeContacts;

    [Header("대침식 · 시각별 자세")]
    [SerializeField] internal TimedPose[] invasionPoses;
}
