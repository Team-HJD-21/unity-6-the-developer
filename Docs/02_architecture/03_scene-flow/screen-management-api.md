# ScreenManager와 운영 화면

기준일: 2026-11-12. 제작된 UGUI 프리팹으로 Menu / Settings / Loading / MatchResult를 연결한다. 외형 규칙과 Editor 편집은 [공통 UI 규칙](../../94_art/common-ui-rules.md)을 따른다.

짧은 조작 결과는 [공통 Alert API](common-alert-api.md)를 사용한다. Alert는 Screen Stack 밖의 전용 View에서 표시하며 화면·입력 lease를 추가하지 않는다. App Canvas 제작 도구를 재실행했다면 `AlertPrefabSetup.Configure`를 마지막에 실행해 Alert 참조를 연결한다.

## 책임과 호출

```mermaid
flowchart LR
    AppRoot --> ScreenManager
    AppRoot --> AppScreenPresenter
    ScreenManager --> InputLockService
    ScreenManager --> IScreenPresenter
    AppScreenPresenter --> Intent[재시작 / Hub 복귀 / 타이틀 의도]
    Intent --> End[AppRoot / GameFlowController]
    End --> SceneFlowController
```

AppServices가 화면/입력 수명을 소유하고 AppRoot가 실제 Presenter factory를 주입한다. Application에는 Unity UI 의존성이 없다. AppRoot.Update가 네트워크 pump 뒤 로딩 상태/로컬 UI를 갱신한다. 필요한 UI에는 ScreenManager를 주입하며 `AppRoot.Screens`를 매 프레임 검색하는 전역 service locator로 사용하지 않는다.

| API | 동작 |
| --- | --- |
| `ShowMenu()` / `ShowLoading()` | 중복 화면·입력 lease를 만들지 않음 |
| `ShowPlatformFailure()` / `ClosePlatformFailure()` | 매치 시작 전 로그인 실패 화면을 하나만 열고 재시도 성공 시 로딩 아래에서도 해당 화면만 닫음 |
| `LastOpenedId` | 마지막으로 연 화면의 번호. 시작 버튼을 누른 뒤 로그인 대기 중 설정을 열었다 닫아도 번호가 달라져 이전 시작 요청을 취소한다. 로그인 결과는 다음 시작에 재사용한다. |
| `ShowSettings()` | 메인 또는 메뉴 위에서 설정을 열며, 로딩/결과 위에서는 거부. 중복 생성 없음 |
| `Close(id)` | 자기 화면/Presenter/입력만 해제 |
| `Back()` | 맨 위 개인 메뉴/설정만 닫음. 최종 결과/commit된 로딩을 임의 취소하지 않음 |
| `BindMatch(matchId)` | 새 Match의 표시 문맥. 이전 메뉴/결과를 닫되 Loading은 유지 |
| `ShowResult(completion)` | 현재 Match의 불변 결과만 적용. 같은 객체의 중복 전달은 무해 |
| `ResetContext()` | Scene 문맥 변경. 결과 자료는 보존하고 이전 운영 화면을 닫음 |
| `IScreenPresenter.SetFocused / Dispose` | 실제 View 선택/표현·구독 수명 |

초기화/해제 실패에도 입력 lease와 다른 Presenter 정리를 시도한다. Presenter의 설정/정리 중 재진입은 거부한다. 새 화면은 표시 자료·Back/입력 정책과 실제 Presenter를 함께 연결한다. 화면 관리자는 승패·Scene 로딩·전투 HP를 소유하지 않는다.

로그인 실패 화면에서는 **다시 시도**가 기본 선택이다. Esc로 화면만 닫으면 연결이 없는 스테이지에 남으므로 **메인 화면**을 눌러 복귀한다. Pause에서 나가는 확인창은 기존대로 **취소**가 기본이다. [로그인 실패와 재진입](../04_networking/steam-api.md#로그인-실패와-재진입)

## 결과 → 재시작/복귀

Host Session의 MatchCompleted와 NetworkMatchCoordinator.Completed를 같은 화면 경계에 연결한다. Client는 결과 표시를 위해 로컬 MatchSession을 만들지 않는다. 다른 Match/이미 확정된 다른 결과는 적용하지 않는다. actor/Session 폐기 후에도 불변 결과를 읽을 수 있으며 Backend 재화 지급 승인이나 자동 저장은 포함하지 않는다.

화면 버튼은 재시작·우주선 귀환·타이틀 복귀 의도를 AppRoot에 전달한다. 초기화된 GameFlow는 활성 Mission을 다시 시작하고, Startup에서 설정한 허브·타이틀 경로를 사용한다. Scene 유효성·권한·전송 대기 확인 후 Match를 종료하고 실제 Scene을 교체한다. Startup을 거치지 않은 직접 실행은 AppRoot의 기본 경로를 사용한다. 이동 제한은 버튼에 반영하고 실패는 화면에 표시한다.

## 입력과 표시

- Escape는 메뉴를 열거나 맨 위 메뉴·설정을 닫는다. 1인 권위 Match에서는 메뉴가 `MatchTimeService` 정지 lease를 보유하며 `PAUSED`가 표시된다. 그 위로 설정을 열어도 전투와 낮밤 시간이 멈춰 있다. 이어하기나 마지막 Back에서 메뉴가 닫히면 그 정지 lease만 해제된다.
- 협동 Match에는 로컬 입력 차단만 적용된다. 메뉴의 `협동 임무 진행 중` 안내처럼 다른 참가자와 공유 전장이 계속 움직인다. 1인 여부는 네트워크 사용 여부나 Host 상태 대신 현재 Match 참가자 수로 판단한다. Unity `Time.timeScale` 설정은 유지한다.
- 화면·전환은 각자 입력 token을 소유한다. 닫기로 사망 상태/다른 화면/로딩 잠금을 false로 덮지 않는다.
- Loading이 결과/메뉴보다 앞에 남는다. Additive만 취소하며 Single commit 뒤에는 기다림을 표시한다.
- Unity는 실제 진행 비율, NGO 완료 대기는 이동하는 막대로 표시한다. 임의 백분율을 만들지 않는다.
- 현재 Scene EventSystem을 사용한다. 없는 Scene에서는 화면 open 시 Scene 전용 fallback을 만들며 영구 중복을 만들지 않는다. 기존 Both 입력 설정을 유지한다.
- 키보드 선택은 현재 화면 버튼 사이로 제한하고 유효한 선택만 복원한다.

## 화면 형식

실제 View는 `Assets/Prefabs/UI/Common`의 Canvas·Panel·Button 프리팹이다. `Core/AppScreenStyle`이 참조를 제공하고 `AppPanelView`, `AppSettingsView`, `AppLoadingView`의 직렬화 필드로 연결한다. 1920×1080 기준 Expand, 얇은 무광 프레임과 Gravity/NEXON을 사용한다. 실행 중 코드가 시각 계층을 다시 조립하지 않는다. 필드와 우주선은 같은 메뉴를 사용하며, 우주선으로 이동할 때는 출입구를 사용한다. 공용 메뉴 프리팹의 우주선 귀환 버튼은 [복귀 오류 화면](../02_match/match-recovery-api.md#실제-게임-메뉴에서-재시도-이전-ui-검수)에서만 표시한다.

AppRoot가 소유하는 `UiDisplaySettings`를 `IUiDisplaySettingsConsumer`에 주입한다. `SettingsScreenPresenter`는 슬라이더 미리보기·적용 저장·취소 복원을 담당한다. 설정 화면을 닫을 때 자신의 input lease만 해제한다. App 수명이 끝난 객체를 읽어야 하는 표현 계층은 `AppRoot.IsInitialized`로 서비스 유효성을 먼저 확인한다.

`SettingsScreen`은 배율 70–125%, Q/E 위치와 교체 입력 방식을 화면에 바로 반영한다. 오른쪽 미리보기는 Stage_1 지형 텍스처와 제작된 HUD 요소를 사용하고, 화면 표시 옵션을 바꾸면 같은 레이아웃으로 갱신한다. 적용에는 기존 로컬 설정 저장소를 쓰고, 취소하면 열린 시점 값으로 복원한다.

솔로 Pause에서는 Host의 Match·Field 시계를 멈춘다. 협동에서 개인 메뉴를 열어도 서버 시계는 계속 흐른다. `ScreenManager.IsMenuOpen`은 설정이 위에 열린 상태를 포함하며, `GameAudioManager`가 이 상태를 읽어 현재 재생 곡을 감쇠한다. 전장 첫 진입에서는 `CombatHudIntro`의 검은 화면이 걷히는 동안에만 입력을 잠근다. 안내와 HUD 스캔의 나머지 구간은 기존 조작·보스 전환 계약을 사용한다.

Pause의 메인 화면 버튼은 `ScreenManager.ShowMainMenuConfirmation`으로 중앙 확인 모달을 연다. Pause는 어둡게 뒤에 남고 포인터와 선택 입력은 모달에서만 받는다. 기본 선택은 취소이며 취소 버튼과 Esc는 Pause로 돌아간다. 솔로에서는 모달을 연 동안에도 시계가 정지하며, 이동 권한을 통과한 확인 입력에서만 기존 메인 이동을 요청한다. [Stage_1 확인 화면](../../97_screenshots/pr-812-pause-and-spaceship/stage1-pause-modal.png)

`AppRoot`는 실제 GameFlow의 Mission/Faulted 여부(독립 Feature 경로는 진행 중 Match 여부)를 메뉴의 복귀 표시 조건으로 전달한다. 복귀가 없는 메뉴는 해당 행·높이·키보드 순환을 함께 줄인다. Presenter는 이전 화면 선택을 생성 시 보관하고, 가려졌다 돌아올 때에는 메뉴 안의 마지막 선택을 복원한다. 설정을 한 번 열었다는 이유로 원래 메인 버튼 선택을 잃지 않는다.

## 검증

2026-10-28 실제 작업 프로젝트에서 PL이 요청된 메뉴·입력·결과/재시작·복귀를 포함한 수동 확인을 모두 수행하고 이상 없음을 보고했다. [수동 인수 기록](../../99_archive/planning-links/2026-10-28-core-acceptance.md)을 따른다. 이는 현재 로컬 후보의 인수이며 모든 지원 해상도·실제 원격 Player·공동 Scene 이동을 자동 인수한 기록은 아니다.

`b6-screens-fixed.xml`의 계약/종료 8개 통과 뒤, UI 사례의 잘못된 “Hub에는 항상 EventSystem이 있다” 가정을 수정했다. `b6-ui-flow-final.xml` 1/1 통과: 실제 Resume → CU 결과 → Restart → Loading → 새 CU/Match → Hub 복귀 → Hub 메뉴/Resume를 Button.onClick으로 확인했다. 사람의 마우스/키보드 사용성·외형과 실제 원격 Player/공동 이동을 자동 인수한 것은 아니다. [배치 기록](../../99_archive/planning-links/2026-10-26-core-sprint-implementation.md) 참조.

## 로딩 화면

로딩은 `LoadingScreenPresenter`와 제작된 `LoadingScreen` 프리팹을 사용한다. 불투명 흑연색 배경에 작은 게임명, LOADING, 현재 조작 정보와 얇은 진행 바를 표시한다. 레거시 로딩의 조작 안내 구성을 참고하며, 임시 안내 문장·TIP·Cancel 버튼은 넣지 않는다.

`AppScreenPresenter`는 SceneFlowController뿐 아니라 GameFlow의 Mission 준비 완료까지 로딩을 유지한다. 실제 Unity Scene 진행률이 있으면 그 값을 사용하고, NGO 전원 로드/준비처럼 수치 진행률이 없는 구간은 이동하는 바를 표시한다. 가짜 퍼센트를 만들지 않는다. ScreenManager의 입력 잠금과 기존 취소/실패 정리 API는 유지한다. Esc는 프로젝트의 Input System 키 상태를 사용한다.

과거 검은 화면/하단 바 검사는 당시 화면의 근거다. 현재 프리팹의 시각·직접 입력 검수와 자동 검사는 별도로 기록한다.


### 우주선 왕복 전환

우주선과 Stage_1 왕복 시 `SceneFadePresenter`가 기존 `AppLoadingView`를 페이드 화면 안에서 재사용합니다. 별도 로딩 화면을 중첩하지 않습니다. 0.3초 암전 → 최소 0.3초 실제 이동/준비 → 0.3초 복귀이며, 실제 Scene 준비가 길면 완전 암전을 유지합니다. Startup에서 우주선으로 처음 들어오는 일반 진입은 제작된 로딩 화면을 사용합니다.

`AppScreenPresenter`는 페이드가 보일 때 일반 로딩 표시와 Escape 메뉴 처리를 보류합니다. Core 이동 서비스가 전환 동안 입력 lease를 소유하고, 실제 이동/실패 복구는 화면이 완전히 검은 상태에서 끝냅니다. Camera는 `MatchCameraFollow.SnapToTarget()`으로 맞추고 평소 이동 추적은 유지합니다. [왕복 구조·설정·네트워크 경계](spaceship-travel-api.md)를 참고합니다.

### Initial_Stage 직접 실행의 메뉴 귀환

Startup을 거치지 않으면 `AppRoot.GameFlow`는 null일 수 있다. 이 상태의 메뉴 귀환은 `ReplaceGameplaySceneAsync`로 Match를 종료하고 Scene을 Single 교체한다. 도착한 기본 Hub는 `AppRoot.ComposeScene`이 기존 `SpaceshipHubCompositionRoot`로 조립해 Player/카메라를 만든다. GameFlow가 설정돼 있으면 해당 Hub 경로를 우선하고, 진행 Match나 Network descriptor가 있는 Additive 방문에서는 새 Hub actor를 만들지 않는다.

이 보완은 직접 실행 후 메뉴 귀환의 카메라 누락만 처리한다. GameFlow가 없는 상태에서 Hub의 첫 출격은 여전히 `SpaceshipTravelService.ExitAsync`에서 제한하므로, 전체 시작/출격 사이클은 Startup에서 검사한다. 직접 실행을 위한 GameFlow 생성이나 별도 재출격 정책은 이번 보완에 포함하지 않는다.
