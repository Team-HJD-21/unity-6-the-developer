// 일반 자동 스폰을 계획할 때 목표 셀마다 하나의 전략을 선택합니다.
// 지역 예산을 배분하고 같은 목표를 향하는 지점에서 역할을 추첨할 때 동일한 전략을 사용합니다.

/// <summary>한 지역에서 동시에 적용할 수 있는 전장 전략은 하나입니다.</summary>
public enum EncounterStrategy
{
    /// <summary>특수 전략에 선정되지 않은 지역을 계속 압박합니다.</summary>
    Pressure,
    /// <summary>방어가 약해졌거나 파괴 직전인 시설 한 곳을 공략합니다.</summary>
    Breakthrough,
    /// <summary>이미 교전 중인 전선에 상대 병력을 붙잡아 둡니다.</summary>
    HoldLine
}
