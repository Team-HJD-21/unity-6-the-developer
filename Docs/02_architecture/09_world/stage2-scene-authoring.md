# Stage 2 지형 편집

![Stage 2 전체 지형](images/stage-2-map.png)

`Assets/Scenes/Gameplay/Stage_2.unity`의 `Core/Grid` 아래에서 편집한다.

- **물과 땅** — `Field_Map_Base` 또는 `Field_Map_Water`를 선택하고 `Stage2 Lake`로 칠하면 물이 되고 지우면 땅으로 복원된다. 두 레이어와 `Between_Base_and_Water`, `Upper_Base`의 경계가 함께 갱신된다. 다른 동굴에서는 해당 스테이지 번호의 Lake 브러시를 쓴다.
- **물결** — 편집 중에는 기본 스프라이트를 저장하고 플레이 시 `RippleWaterRuleTile`이 있는 타일맵을 갱신한다. Stage 2 키트의 `Water_Pool`에서 `downstreamAreas`는 Y자 강과 오른쪽 폭포 수로, `pondArea`는 무작위 물결이 이는 연못이다. 이 범위는 물 타일맵의 셀 좌표이므로 수로를 옮기면 함께 수정한다. 바다의 `seaRippleSpacing`이 3이면 물가를 제외한 약 세 칸 중 한 칸에 잔물결이 생긴다.
- **다리** — `Bridge Horizontal` 또는 `Bridge Vertical`로 상판을 칠한다. `Field_Map_Bridge` 아래의 `Bridge_Deck`, `Bridge_Railing`, `Bridge_Shadow`를 확인한다. 그림자는 물 위에만 보인다.
- **이동 검증** — 다리나 지형을 바꾸면 일반·대형 NavMesh를 모두 다시 굽는다. 상판의 Walkable 설정을 유지하고 각 다리의 양쪽 육지 사이에서 두 유형 모두 다른 다리로 우회하지 않고 왕복하는지 확인한다.
