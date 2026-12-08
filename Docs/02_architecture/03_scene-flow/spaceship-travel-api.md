# 우주선 출격과 결과 귀환

현행 기준은 `PROJECT_PLAN.md`의 Spaceship Hub 규칙이다. 우주선은 출격 전 준비와 결과 뒤 귀환을 연결하며, 전투 중 필드에서 내부로 자유롭게 왕복하지 않는다. 과거 임시 Additive 방문과 모두 입장 시 필드 정지를 실제 출입 경로로 사용하지 않는다. 좌우 방을 오가는 내부 문은 [우주선 내부 방 이동](spaceship-room-flow.md)을 참고한다.

```mermaid
flowchart TD
  A[Startup / 시작 화면] --> B[GameFlow.EnterSpaceshipAsync]
  B --> C[허브 Player와 Camera 각 1개]
  C --> D[SpaceshipExit.ExitAsync / 실제 문]
  D --> E[SpaceshipTravelService.ExitAsync]
  E --> F[0.3초 암전 / 최소0.3초 이동 / 0.3초 복귀]
  F --> G[GameFlow.LaunchMissionAsync]
  G --> H[Stage_1 / PlayerStart에서 새 Match actor]
  H --> I[SpaceshipEnter 접촉]
  I --> J[Core 진입 제한 안내 / 이동 없음]
  H --> K[실제 승패 / 결과 인수]
  K --> L[GameFlow.ReturnToSpaceshipAsync]
  L --> M[Match 정리 / 새 허브 Player와 Camera]
```

## 호출과 제작 연결

- `SpaceshipHubCompositionRoot`는 필드와 같은 기본 로컬 Player ID로 허브 actor를 만들고, 입력/UI 바인딩 전에 기존 개인 성장 슬롯의 XP·스탯을 읽는다. 높은 저장 레벨이 처음 허브에서 1로 보이거나 강화 토큰 계산에서 누락되는 것을 막는다. Match를 시작하거나 월드 저장을 복원하지 않으며 개인 성장 원본과 파일 형식을 유지한다. 허브의 성장 변경은 기존 `GrowthSaveService`로 저장하고 actor 제거 전에 대기 중인 저장을 마친다.
- `ISpaceshipTravel.ExitAsync(player, fieldScene)`은 시작 우주선에서 Mission을 출격하는 경계다. 처음 도착 위치는 전장의 `PlayerStart`가 정한다. 기존 방문 actor를 순간이동하거나 옛 귀환 Marker를 찾아 이동하지 않는다.
- `ISpaceshipTravel.EnterAsync(player)`는 필드 출입구의 의도를 전달한다. 현재는 진입을 막고 공통 Alert로 안내한다. Player/Match/Scene 수와 위치를 바꾸지 않는다.
- `SpaceshipExit`의 `missionSceneName`은 제작된 Mission 경로다. `FormerlySerializedAs("returnSceneName")`로 기존 Scene 값을 보존한다. 현재 우주선의 두 출구 모두 `Assets/Scenes/Gameplay/Stage_1.unity`로 읽힌다.
- `SpaceshipEnter`의 내부 목적 Scene/Marker, `SpaceshipExit`의 origin/귀환 Trigger/padding은 현행 흐름에서 쓰지 않아 제거했다. Scene/Prefab GUID와 오브젝트 참조는 변경하지 않았다.
- 결과 뒤 허브 이동은 문 API가 아니라 `GameFlow.ReturnToSpaceshipAsync`로 Match를 명시 종료한다. 새 Mission/Retry/Resume의 저장 규칙은 [복귀 API](../02_match/match-recovery-api.md)를 참고한다.

공용 `SpaceshipTravelService`는68행 수준의 출격/제한 경계로 줄였다. 옛 임시 방문의 Scene 로드·순간이동·복귀 위치 계산·방문자 추적은 제거했다. 필드 외부 정비·상호작용 UI가 이 변경만으로 구현된 것은 아니다.

## 우주선 내부 벽 표시

[Spaceship](../../../Assets/Scenes/Spaceship/Spaceship.unity)의 `UnderWall`은 [UnderWallFadeOnPlayerOverlap](../../../Assets/Scripts/Features/Spaceship/UnderWallFadeOnPlayerOverlap.cs)으로 상위 Tilemap의 알파를 조절한다. 부모에 `PlayerActorIdentity`가 있는 콜라이더가 Trigger에 들어오면 1초 동안 알파를 0.6으로 낮춘다. 마지막 플레이어 콜라이더가 나가면 1초 동안 1로 돌아오고, 컴포넌트가 비활성화되면 즉시 1로 복원한다. 출격과 필드 출입 제한은 위 `ISpaceshipTravel` 경로를 사용한다. 좌우 방 출입은 `SpaceshipRoomDoor`와 `SpaceshipReturnDoor`가 처리한다.

## 검증 범위

실제 Startup→우주선→실제 SpaceshipExit 호출→Stage_1을 실행해 Hub/Stage 각각 Player1·활성 Camera1, Stage 새 actor·Mission 준비를 확인했다. 실제 필드 출입구 API 호출은 위치·Match·Scene 수를 유지했다. CU 파괴로 Defeat를 확정한 뒤 명시 허브 귀환을 실행해 Match없음/새 허브 actor1·Camera1을 확인했다.

출구 필드 이름 변경 뒤 실제 우주선 Scene을 읽어 두 경로가 유지됨을 검사했다. Scene을 저장/덮어쓰지 않고 clean Stage_1 편집 상태로 복귀했다. 실제 키보드·물리 문 접촉 연출의 인수와 실제2인 왕복 검증은 별개다. 이전 [11/5 검수 기록](../../01_planning/02_implementation-records/2026/11/2026-11-05-spaceship-fade-results.md)은 당시 동작 기록이며 현행 자유 출입 정책으로 읽지 않는다.

## 시작 우주선에서 출격 확인

`Startup.unity`의 허브는 `Assets/Scenes/Spaceship/Spaceship.unity`다. 허브 출구의 `SpaceshipExit.ExitAsync`가 Core `SpaceshipTravelService.ExitAsync`를 호출하면 `ScreenManager.ConfirmDepartureAsync`가 출격 화면을 먼저 연다. 기본 포커스는 취소다. 취소나 Esc, 화면 컨텍스트 교체는 요청을 닫는다. 출격을 누르면 화면 입력 잠금을 해제한 뒤 기존 암전 안에서 `Stage_1`을 연다. 출격 대기 중 같은 출구에서 들어온 중복 호출은 무시한다.

솔로 필드에서 Pause 화면을 띄우면 Match 시계를 정지하고 설정 화면을 여는 동안에도 유지한다. 화면을 닫으면 해당 Pause lease를 해제한다. 공용 필드 시계에 연결한 CU와 터렛, 전투 타이머가 함께 멈춘다. 협동 메뉴에서는 공용 플레이가 계속된다는 상태를 표시한다.
