# Stage_1 CU 초기 셀과 NavMesh

CU를 장애물로 굽고 몬스터는 실제 보행 지점을 따라 접근한다. 기존 목표 반경으로 CU 중심 주변에서 NavMesh를 못 찾을 때만 10 유닛 이내에서 재탐색한다. 런타임 추적과 EnemyTest의 경로 검사가 같은 투영을 사용한다.

## 먼저 볼 파일

- [EnemyMovement](../../../Assets/Scripts/Features/Enemy/Runtime/Movement/EnemyMovement.cs)의 TryProjectTarget은 현재 Agent의 필터를 두 탐색에 사용한다.
- [Stage_1](../../../Assets/Scenes/Gameplay/Stage_1.unity)의 CU 인스턴스에 Not Walkable Modifier를 연결했다. Grid 원점은 (15.31, -18.17), 월드 크기는 231×189, 셀 수는 11×9다.
- [EnemyMovementHotfixTests](../../../Assets/Scripts/Features/Enemy/Editor/Tests/EnemyMovementHotfixTests.cs)는 실제 Stage_1에서 CU 초기 점유 한 셀과 두 Agent 투영을 함께 검사한다.

기존 CU 피벗부터 보행면까지 소형 약 6.87, 대형 약 9.50을 측정했다. 기존 투영 한도는 각각 4, 5.3이다. 공격 사거리는 기존과 같이 콜라이더 간격으로 판정한다. [시스템 가이드](../../02_architecture/08_encounter/enemy-system-guide.md)

[PR #792](https://github.com/Team-HJD-21/unity-6-the-developer/pull/792) · main

Unity 6000.3.23f1 격리 작업본에서 Stage_1 CU 초기 셀·두 Agent와 CU/Player 타깃 어댑터 검사 3/3 통과. 기존 명시적 Initial_Stage 검사는 현재 Build Settings의 플레이 씬과 달라 따로 제외했다.
