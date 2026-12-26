# 지역 경계선 프로필

맵을 연 뒤 Tools → The Developer → Region Outlines → Open Profile for Current Map을 선택한다. 처음에는 공용 기본값을 복제해 씬 전용 에셋을 만들고, 이후에는 같은 에셋을 연다. 위치는 Assets/Resources/RegionOutlineProfiles 아래의 해당 씬 경로다. 동일한 이름의 씬도 폴더가 다르면 프로필을 따로 사용한다.

기존 FieldTerritoryRenderer는 땅 타일맵의 Region Outline Profile Override, 씬 전용 프로필, Assets/Resources/RegionOutlineSettings 공용 기본값 순서로 읽는다.

| Inspector 그룹 | 조절 항목 |
| --- | --- |
| Shoreline Placement | 육지 외곽선 표시, Shoreline Offset, 절벽 윗면 사용, 남쪽 물가 안쪽 거리, 세로·가로 가장자리 인셋 |
| Facility Placement | 시설 외곽선 표시와 Facility Offset |
| Stroke and State Colors | 해안선·시설선 각각의 두께, 점령·해금·잠김 색과 투명도, 모서리 뾰족함 |
| Field Effects | 심선 두께·불투명도, 발광 강도·감쇠, 빛이 흐르는 방향·속도·강도 |
| Tactical Map | 지도 선 두께 배율, 발광 폭·투명도 |

Play Mode에서 프로필을 수정하면 기존 선이 갱신된다. Shore Inset은 축마다 0~0.45셀까지 설정한다. 짧은 물가 변은 양끝 모서리의 인셋을 함께 줄여 해안선 연결을 유지한다. Shoreline Offset과 Facility Offset은 월드 X·Y 기준이며 각 외곽선에 독립적으로 적용된다. 기존 프로필의 공용 Position Offset은 Shoreline Offset에 합산된다. 오프셋과 색상은 표시용이다. 점유권과 지역 상태 판정은 원래 셀 좌표를 사용한다.

필드와 전술맵에서 육지 외곽선의 두 상태색은 맞닿는 지점에서 섞인다. 점유·해금·잠금 상태를 표시하는 내부 선은 해안에서 약 세 타일 이내에 들어오면 서서히 투명해진다.

사진처럼 육지 위에 그리는 점령·해금·잠금 경계는 Ground Boundaries (Field) → Override Appearance를 켠 뒤 조절한다. 상태별 표시 여부·색·폭, 땅 위 선의 X/Y 오프셋, 해금·잠금선의 두께·안쪽 위치·끝 페이드를 설정할 수 있다. Sweep Speed와 Sweep Strength는 이 맵의 점령·해금·잠금선에 흐르는 빛을 조절한다. 기본값은 각각 1.6과 0.44이며, Sweep Strength를 0으로 두면 선과 기본 발광을 유지하면서 흐르는 빛만 끈다. Available Sweep Direction과 Locked Sweep Direction은 해금선과 잠금선의 월드 X/Y 흐름을 각각 지정한다. 점령선은 Captured Sweep Mode에서 기존 경계선 순회(Along Boundary), 반대 순회(Reverse Along Boundary), 월드 방향(World XY)을 고를 수 있다. 세 선이 같은 방향으로 흐르게 하려면 World XY를 선택하고 Captured·Available·Locked Sweep Direction에 같은 X/Y를 입력한다. 이 항목은 필드 렌더링에만 적용된다. 넓게 설정한 띠는 영역의 반대편을 침범하지 않도록 셀 폭에 비례해 제한한다.
