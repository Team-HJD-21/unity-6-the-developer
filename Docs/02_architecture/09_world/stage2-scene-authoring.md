# Stage 2 지형 편집

![Stage 2 전체 지형](images/stage-2-map.png)

`Assets/Scenes/Gameplay/Stage_2.unity`의 `Core/Grid` 아래에서 편집한다.

- **물과 땅** — `Field_Map_Base` 또는 `Field_Map_Water`를 선택하고 `Stage2 Lake`로 칠하면 물이 되고 지우면 땅으로 복원된다. 두 레이어와 `Between_Base_and_Water`, `Upper_Base`의 경계가 함께 갱신된다. 다른 동굴에서는 해당 스테이지 번호의 Lake 브러시를 쓴다.
- **물결** — 편집 중에는 기본 스프라이트를 저장하고 플레이 시 `RippleWaterRuleTile`이 있는 타일맵을 갱신한다. Stage 2 키트의 `Water_Pool`에서 `downstreamAreas`는 Y자 강과 오른쪽 폭포 수로, `pondArea`는 무작위 물결이 이는 연못이다. 이 범위는 물 타일맵의 셀 좌표이므로 수로를 옮기면 함께 수정한다. 바다의 `seaRippleSpacing`이 3이면 물가를 제외한 약 세 칸 중 한 칸에 잔물결이 생긴다.
- **다리** — `Bridge Horizontal` 또는 `Bridge Vertical`로 상판을 칠한다. `Field_Map_Bridge` 아래의 `Bridge_Deck`, `Bridge_Railing`, `Bridge_Shadow`를 확인한다. 그림자는 물 위에만 보인다.
- **이동 검증** — 다리나 지형을 바꾸면 일반·대형 NavMesh를 모두 다시 굽는다. 상판의 Walkable 설정을 유지하고 각 다리의 양쪽 육지 사이에서 두 유형 모두 다른 다리로 우회하지 않고 왕복하는지 확인한다.

## 공용 물 흐름 설정

기존 Stage 1의 Water Flow Surface 컴포넌트와 셰이더를 재사용한다. 프로필을 비워두면 Stage 1의 해안 파도와 호수 표현 및 기존 씬에 저장된 속도를 그대로 사용한다.

1. 물 타일맵에서 Add Component → The Developer → Water Flow Surface를 선택한다. 이미 컴포넌트가 있으면 그 자리에서 설정한다.
2. 같은 Grid의 `Field_Map_Base` 또는 `Initial_Overworld_Base`와 물 타일맵의 `Water_Pool` 타일은 자동으로 찾는다. 다른 이름을 쓰는 맵은 Land와 Water에 직접 지정한다.
3. Project 창에서 Create → The Developer → Water Flow Profile로 프로필을 만들고 Profile에 연결한다. Mode는 Stage1Automatic, Lake, River 중에서 고른다. River Direction의 (0, -1)은 아래로 흐르게 한다.
4. Preview In Edit Mode를 켜면 씬에서 미리볼 수 있다. 강 안의 연못은 Still Water Areas에 타일맵 셀 좌표로 입력하고 Still Water Feather로 경계를 부드럽게 한다.
5. 프로필을 공유하면 해당 값을 참조하는 스테이지에 함께 적용된다. 스테이지 하나만 바꾸고 싶으면 프로필 에셋을 복제한 뒤 연결한다.

씬에는 프로필과 영역 값만 저장한다. 미리보기와 플레이에 쓰는 물 표면은 타일맵에서 생성한다. 해안·강의 깊이 색은 Depth Tint로, 물결 색은 Wave Tint로 조절한다.

River 모드에서 River Bank Waves를 켜면 강 가운데는 River Direction으로 흐르고, 양옆 가까운 물에서는 Stage 1 파도가 육지로 밀려간다. River Bank Wave Strength는 물가 파도 세기, River Bank Wave Range는 물가부터 적용할 거리(타일 칸)다. Still Water Areas 안에서는 호수 효과가 유지된다.
