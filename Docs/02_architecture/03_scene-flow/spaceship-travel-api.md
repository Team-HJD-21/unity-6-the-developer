# 우주선 출격과 결과 귀환

우주선은 출격 전 준비, 1인 출격 도중 방문, 결과 뒤 귀환을 연결한다. 1인 방문은 실제 필드 출입구에서 요청한다. 필드와 기존 플레이어를 그대로 둔 채 우주선을 Additive로 열고, 내부에서는 필드 시계만 정지한다. 출구로 나가면 접촉했던 필드 출입구 밖으로 돌아가 같은 매치가 재개된다. 좌우 방 이동은 [우주선 내부 방 이동](spaceship-room-flow.md)을 참고한다.

첫 출격 안내는 HUD와 별도 Canvas에 표시된다. 안내가 나타난 상태에서 필드를 떠나면 `CombatHudIntro`가 배경·입력 잠금과 `FieldEntryAnnouncement`의 문구·스캔을 함께 해제한다. 같은 판에서 다시 문을 나올 때는 첫 안내를 반복하지 않는다. 첫 출격 전의 우주선 대기와 보스전에서 요청하는 `ReplayForBattle`은 따로 유지한다.

```mermaid
flowchart TD
  A[Startup / 시작 화면] --> B[GameFlow.EnterSpaceshipAsync]
  B --> C[허브 Player와 Camera 각 1개]
  C --> D[SpaceshipExit.ExitAsync / 실제 문]
  D --> E[SpaceshipTravelService.ExitAsync]
  E --> F[로딩 0.3초 진입 / 최소 0.3초 이동 / 0.3초 복귀]
  F --> G[GameFlow.LaunchMissionAsync]
  G --> H[Stage_1 / PlayerStart에서 새 Match actor]
  H --> I[SpaceshipEnter 접촉]
  I --> J[1인 출격: 로딩 / 내부 방문 / 필드 정지]
  J --> N[우주선 출구 / 같은 플레이어와 매치로 복귀]
  N --> H
  H --> K[실제 승패 / 결과 인수]
  K --> L[GameFlow.ReturnToSpaceshipAsync]
  L --> M[Match 정리 / 새 허브 Player와 Camera]
```

## 호출과 제작 연결

- `SpaceshipHubCompositionRoot`는 필드와 같은 기본 로컬 Player ID로 허브 actor를 만들고, 입력/UI 바인딩 전에 기존 개인 성장 슬롯의 XP·스탯을 읽는다. 높은 저장 레벨이 처음 허브에서 1로 보이거나 강화 토큰 계산에서 누락되는 것을 막는다. Match를 시작하거나 월드 저장을 복원하지 않으며 개인 성장 원본과 파일 형식을 유지한다. 허브의 성장 변경은 기존 `GrowthSaveService`로 저장하고 actor 제거 전에 대기 중인 저장을 마친다.
- `ISpaceshipTravel.ExitAsync(player, fieldScene)`은 시작 우주선에서 출격한다. 최초 진입에는 `PlayerStart`를 쓰며, 진행 중 방문의 출구는 기존 actor를 원래 필드 문 밖으로 이동한다.
- `ISpaceshipTravel.EnterAsync(player, entrance)`는 1인 진행 매치의 권위 actor를 우주선의 기존 `Capsule` 표식으로 옮긴 뒤 위치를 보고한다. 문 Collider는 필드 복귀점의 기준이다. 방문을 위해 로드한 우주선은 복귀 뒤 내린다. 사람 2인 협동의 출입과 내부 체류 자체에 따른 추가 점유 손실은 설계 후속이다.
- `SpaceshipExit`의 `missionSceneName`은 제작된 Mission 경로다. `FormerlySerializedAs("returnSceneName")`로 기존 Scene 값을 보존한다. 현재 우주선의 두 출구 모두 `Assets/Scenes/Gameplay/Stage_1.unity`로 읽힌다.
- 결과 뒤 허브 이동은 문 API가 아니라 `GameFlow.ReturnToSpaceshipAsync`로 Match를 명시 종료한다. 새 Mission/Retry/Resume의 저장 규칙은 [복귀 API](../02_match/match-recovery-api.md)를 참고한다.

방문 중에도 필드가 플레이어의 소유 Scene이며, 기존 `PlayerMatchPresence`와 카메라를 재사용한다. 목적지 좌표와 기존 카메라를 암전 중 동기화한다.

진행 중인 1인 임무에서 내부를 방문하면 Field와 같은 상단바에 낮·밤 남은 시간과 확정 점유율을 표시한다. `CombatHudHeader`가 같은 배경·폰트·배치와 전황 수치를 사용하고, 기존 방문 정책으로 정지된 시간도 그대로 보여준다. 복귀하면 전장 HUD로 돌아간다. 출격 전과 결과 후의 새 허브에서는 현재 임무가 없어 이 줄을 표시하지 않는다. [Field 화면](../../97_screenshots/pr-812-pause-and-spaceship/stage1-field-mission-status.png) · [우주선 방문 화면](../../97_screenshots/pr-812-pause-and-spaceship/stage1-spaceship-mission-status.png)

## 우주선 내부 벽 표시

[Spaceship](../../../Assets/Scenes/Spaceship/Spaceship.unity)의 `UnderWall`은 [UnderWallFadeOnPlayerOverlap](../../../Assets/Scripts/Features/Spaceship/UnderWallFadeOnPlayerOverlap.cs)으로 상위 Tilemap의 알파를 조절한다. 부모에 `PlayerActorIdentity`가 있는 콜라이더가 Trigger에 들어오면 1초 동안 알파를 0.6으로 낮춘다. 마지막 플레이어 콜라이더가 나가면 1초 동안 1로 돌아오고, 컴포넌트가 비활성화되면 즉시 1로 복원한다. 출격과 필드 출입 제한은 위 `ISpaceshipTravel` 경로를 사용한다. 좌우 방 출입은 `SpaceshipRoomDoor`와 `SpaceshipReturnDoor`가 처리한다.

## 검증 범위

기존 Startup→우주선→Stage_1 출격과 결과 귀환은 Hub/Stage 각각 플레이어와 카메라가 하나인지 검사했다. 1인 방문 경로는 Stage_1에서 출입문 API를 호출해 같은 actor·매치, 내부에서의 필드 정지, 복귀 시 시계 재개와 Additive Scene 정리를 검사한다.

출구 필드 이름 변경 뒤 실제 우주선 Scene을 읽어 두 경로가 유지됨을 검사했다. Scene을 저장/덮어쓰지 않고 clean Stage_1 편집 상태로 복귀했다. 실제 키보드·물리 문 접촉 연출의 인수와 실제2인 왕복 검증은 별개다. 이전 [11/5 검수 기록](../../01_planning/02_implementation-records/2026/11/2026-11-05-spaceship-fade-results.md)은 당시 동작 기록이며 현행 자유 출입 정책으로 읽지 않는다.

## 시작 우주선에서 출격 확인

`Startup.unity`의 허브는 `Assets/Scenes/Spaceship/Spaceship.unity`다. 허브 출구의 `SpaceshipExit.ExitAsync`가 Core `SpaceshipTravelService.ExitAsync`를 호출하면 `ScreenManager.ConfirmDepartureAsync`가 출격 화면을 먼저 연다. 기본 포커스는 취소다. 취소나 Esc, 화면 컨텍스트 교체는 요청을 닫는다. 출격을 누르면 화면 입력 잠금을 해제한 뒤 `SceneFadePresenter`의 로딩 화면 안에서 `Stage_1`을 연다. `CombatHudIntro`는 공용 화면이 전환을 덮고 있으면 자체 암전을 겹쳐 재생하지 않는다. 보스 연출의 별도 전환은 유지한다. 출격 대기 중 같은 출구에서 들어온 중복 호출은 무시한다.

솔로 필드에서 Pause 화면을 띄우면 Match 시계를 정지하고 설정 화면을 여는 동안에도 유지한다. 화면을 닫으면 해당 Pause lease를 해제한다. 공용 필드 시계에 연결한 CU와 터렛, 전투 타이머가 함께 멈춘다. 협동 메뉴에서는 공용 플레이가 계속된다는 상태를 표시한다.
