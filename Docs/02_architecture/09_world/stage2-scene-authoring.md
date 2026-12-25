# Stage 2 지형 편집

![Stage 2 전체 지형](images/stage-2-map.png)

`Assets/Scenes/Gameplay/Stage_2.unity`의 `Core/Grid` 아래에서 편집한다.

- **물과 땅** — `Field_Map_Base` 또는 `Field_Map_Water`를 선택하고 `Stage2 Lake`로 칠하면 물이 되고 지우면 땅으로 복원된다. 두 레이어와 `Between_Base_and_Water`, `Upper_Base`의 경계가 함께 갱신된다. 다른 동굴에서는 해당 스테이지 번호의 Lake 브러시를 쓴다.
- **물 표면과 폭포** — 일반 `Water_Pool` 타일 위에 Stage 1의 `Stage1WaterFlow`와 `Stage1ShoreWaves`가 수심과 물결을 그린다. 강은 아래로 흐르는 셰이더 물결을 사용하고, 세 웅덩이의 Stage 1 잔물결은 주변 흐름과 서서히 섞인다. 강의 짧은 물결은 위에서 아래로 이동한다. 폭포 타일맵은 계속 표시하고 착수점의 물 표면에 잔물결과 물안개를 덧그린다. `Stage2_Waterfalls`에서 연결된 폭포 타일의 하단을 읽어 깊은 물과 Pixel FX 물안개를 배치한다.
- **다리** — `Bridge Horizontal` 또는 `Bridge Vertical`로 상판을 칠한다. `Field_Map_Bridge` 아래의 `Bridge_Deck`, `Bridge_Railing`, `Bridge_Shadow`를 확인한다. 그림자는 물 위에만 보인다.
- **이동 검증** — 다리나 지형을 바꾸면 일반·대형 NavMesh를 모두 다시 굽는다. 상판의 Walkable 설정을 유지하고 각 다리의 양쪽 육지 사이에서 두 유형 모두 다른 다리로 우회하지 않고 왕복하는지 확인한다.
