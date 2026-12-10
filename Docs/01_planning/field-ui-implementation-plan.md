# The Developer UI 구현 배치

2026-12-08 · [전 씬 UI 디자인 기준](../94_art/ui-asset-style-guide.md)과 [승인 화면](../94_art/ui-panel-and-cursor-design.md#저장소의-승인-화면)을 Unity 제품 화면에 적용한다. 각 배치는 기존 호출과 프리팹을 먼저 따라가고, 필요한 표현과 입력 연결을 적용한 뒤 실제 화면에서 검증한다.

## 착수 기준

- 설계 조사 범위는 로컬 `feature/core`의 `76cb2fd03`과 현행 작업 파일이다. 조사 당시 로컬 `origin/main`의 `b2912c10b`에는 `FieldVitalsReadout.cs`, `LocalMinimapGraphic.cs`, `TacticalCommandController.FieldWarnings.cs`가 없다. 구현을 시작할 때 최신 main에서 선행 HUD·스킬 선택·경보의 반영 여부부터 재확인한다. 빠진 선행 변경은 기존 작업에서 범위를 확인해 먼저 통합한다.
- 새 PR은 모두 `main`을 대상으로 한다. 아래 세 단위를 기본으로 두고 앞선 에셋·연결이 main에 반영된 뒤 그 참조를 사용한다. 현재 작업 트리와 스테이징 상태는 보존한다. 편집할 Unity 프리팹·씬은 작업 전에 해당 파일의 LFS 잠금과 팀 변경을 확인한다.
- 화면이 읽는 값은 기존 Player·Defense·Match의 실제 원본과 권한을 따른다. 에셋은 현재 Unity 프리팹과 Style에 연결하고, View는 실제 값에서 필요한 표시와 애니메이션을 계산한다.

## 1. 공용 파츠와 설정·메뉴

**결과**는 금속 버튼·패널·슬라이더와 셀이 있는 게이지가 설정, Pause, 출격, 실패·복구, 공용 로딩에서 같은 언어로 보이는 것이다.

| 바꿀 곳 | 구현 연결 |
| --- | --- |
| 공용 에셋 | [AppScreenStyle](../../Assets/Resources/Core/AppScreenStyle.asset)과 [CombatHudStyle](../../Assets/Art/UI/HudV6/CombatHudStyle.asset)의 기존 역할을 사용한다. 컷 모서리, 윗면과 두께, 상태별 면, 발광 셀/홈을 sprite로 만든다. 가변 폭 버튼과 패널은 9슬라이스, 키캡과 시설·도구는 원본 비율을 유지한다. 게이지는 기존 fill에 고정 눈금 간격을 얹어 실제 비율을 읽게 한다. |
| 설정 | [SettingsScreen](../../Assets/Prefabs/UI/Common/SettingsScreen.prefab), [`FieldSettingsTabs.BuildGeneralLayout()`·`BuildAudioLayout()`](../../Assets/Scripts/Core/Presentation/UI/FieldSettingsTabs.cs), [`SettingsScreenPresenter`](../../Assets/Scripts/Core/Presentation/UI/SettingsScreenPresenter.cs)를 잇는다. 기존 실제 크기·전장 배치 미리보기, 음소거·음량, 적용·취소·기본값과 포커스를 유지하면서 새 면과 슬라이더를 적용한다. 시설 경보 옵션은 배치 2에서 실제 표시와 함께 연결한다. |
| Pause·출격·결과·로딩 | [`AppScreenPresenter.View.Refresh()`](../../Assets/Scripts/Core/Presentation/UI/AppScreenPresenter.cs)와 [`AppLoadingView.ShowProgress()`](../../Assets/Scripts/Core/Presentation/UI/AppLoadingView.cs)의 기존 상태를 각 [공용 프리팹](../../Assets/Prefabs/UI/Common/)에 연결한다. 출격은 확인에서 진행하고, Pause는 기존 싱글 정지·협동 개인 메뉴 정책을 따른다. 결과는 이유·가능한 행동을 실제 상태로 표시하고 중앙 `Outcome Accent`를 새 구성에 맞춰 정리한다. 로딩은 측정된 비율을 쓰고 값이 없으면 유도등으로 진행 중 상태를 표시한다. |
| 제작 경로 | [`CommonUiPrefabSetup`](../../Assets/Scripts/UI/Hud/Editor/CommonUiPrefabSetup.cs)의 `BuildMenu`, `BuildResult`, `BuildRecovery`, `BuildSettings`, `BuildLoading`에서 관련 기초 구성을 함께 확인한다. 저장한 프리팹과 제작 도구로 다시 만든 결과가 같은 파츠를 참조해야 한다. |

**검증**은 [`CommonUiSettingsTests`](../../Assets/Scripts/Features/Player/Tests/Editor/CommonUiSettingsTests.cs)와 [`StageTurretCommandHudTests`](../../Assets/Scripts/Features/Player/Tests/Editor/StageTurretCommandHudTests.cs)의 실제 Pause·설정 경로부터 실행한다. 미리보기→취소→재열기, 음소거 해제 시 기존 음량, Esc·키보드·패드 포커스, 출격 취소·확정, 실제 진행률/진행 중 상태, 복구 가능·실패·재시도를 검수한다. 테스트와 캡처에 쓰인 임시 상태는 실행 기록에 명시한다.

## 2. Field HUD·터렛·시설 경보

**결과**는 전투 중 읽는 양이 줄고, 한 시설의 피격·파괴 위치와 상태를 Field·미니맵·전술지도에서 이어서 볼 수 있는 것이다.

| 바꿀 곳 | 구현 연결 |
| --- | --- |
| 상시 HUD와 입력 | [`FieldVitalsReadout`](../../Assets/Scripts/UI/Hud/FieldVitalsReadout.cs), [`FieldHudLayout`·`SkillDockLayout`](../../Assets/Scripts/Core/Presentation/UI/UiDisplaySettings.cs), [`PlayerDashHud`](../../Assets/Scripts/Features/Player/PlayerSkills/UI/PlayerDashHud.cs), [`CombatWeaponStack`](../../Assets/Scripts/UI/Hud/CombatWeaponStack.cs)을 수정 지점으로 둔다. 헬멧·CU 심볼과 게이지를 먼저 읽게 하고, 조건부 체력·전력 상세와 대시 재사용 게이지만 펼친다. Q/E 프리셋, 휠 탐색과 기존 장착·해제의 입력 범위를 유지한다. |
| 터렛 직접 표시 | [`TacticalCommandController.RefreshHover()`·`PlaceFieldTooltip()`](../../Assets/Scripts/UI/Tactical/TacticalCommandController.View.cs)의 기존 대상 선정과 권한을 쓴다. 큰 호버 카드의 표시는 터렛 위 이름·체력·상태로 바꾼다. `F`는 가동·정지이며 기존 구조와 설치형 포탑 회수가 우선한다. [`TacticalHudSetup`](../../Assets/Scripts/UI/Tactical/Editor/TacticalHudSetup.cs)의 프리팹 제작도 같은 구성으로 맞춘다. |
| 스패너와 커서 | 실제 타격 뒤 [`PlayerSpannerWeapon`](../../Assets/Scripts/Features/Player/PlayerWeapon/PlayerSpannerWeapon.cs)이 호출하는 [`PlayerInstallationHealthHud.ShowRepairTarget()`·`TryShowRepair()`](../../Assets/Scripts/Features/Player/PlayerSkills/UI/PlayerInstallationHealthHud.cs)를 살린다. 복구값은 [`PlayerTurretRestoreProgress.GetProgress()`](../../Assets/Scripts/Features/Player/PlayerWeapon/PlayerTurretRestoreProgress.cs)에서 읽는다. 수리 시에는 같은 대상에 붙은 게이지 한 개만 보여 준다. [`CombatFieldCursor`·`CombatCursorView`](../../Assets/Scripts/UI/Hud/CombatFieldCursor.cs)가 조작 문맥에 따라 게임 기본 포인터와 스패너·휠 그림을 조합한다. |
| 경보 위치와 체력 | [`SampleFacilityWarnings()`→`RenderFacilityWarnings()`](../../Assets/Scripts/UI/Tactical/TacticalCommandController.FieldWarnings.cs)의 기존 시설 식별과 수명을 공유한다. 가장자리는 `ReserveFieldHud()`를 통해 HUD·열린 스킬 설명·최대 미니맵 크기를 피한다. 플레이어 주변은 같은 사건을 짧은 원호로 그린다. 체력 링은 실제 남은 HP를, 위험 테두리·배지는 실제 피격과 파괴를 표시한다. 중첩 시 CU와 긴급 대상에 자리를 먼저 주고 지도에서 원래 위치를 확인한다. |
| 미니맵과 표시 설정 | [`FieldMapSurfaces.RenderMiniWarnings()`](../../Assets/Scripts/UI/Tactical/FieldMapSurfaces.cs)에 경보와 표식 확대 반응을 잇는다. 새 사건·위험 격상 때 외곽이 짧게 반응하고, 연타에서는 해당 시설 표식만 짧게 흔들린다. 배율 변화와 UI의 시각 반응을 구별한다. [`UiDisplaySettings`](../../Assets/Scripts/Core/Presentation/UI/UiDisplaySettings.cs)의 개인 설정과 기존 설정 화면 거래에서 위치를 저장한다. 초기값·기본값 복원은 화면 가장자리다. |

**검증**은 [`CombatHudPresentationTests`](../../Assets/Scripts/Features/Player/Tests/Editor/CombatHudPresentationTests.cs), [`PlayerDashRuntimeTests`](../../Assets/Scripts/Features/Player/Tests/Editor/PlayerDashRuntimeTests.cs), [`PlayerTurretRepairTests`](../../Assets/Scripts/Features/Player/Tests/Editor/PlayerTurretRepairTests.cs), [`PlayerTurretSlotRuntimeTests`](../../Assets/Scripts/Features/Player/Tests/Editor/PlayerTurretSlotRuntimeTests.cs), [`TacticalPresentationTests`](../../Assets/Scripts/Features/Player/Tests/Editor/TacticalPresentationTests.cs)를 기준으로 한다. Stage_1에서 체력 감소·복구·복구 완료, 같은 시설 연타·여러 방향 피격·파괴 한 번, 화면 진입·이탈, 미니맵과 지도 상태의 일치, 휠이 무기 변경으로 새지 않는지, Q/E 좌·중·우 배치와 빈 슬롯 안내를 검사한다. Host와 Client가 각자의 알림 위치를 바꿔도 같은 시설·HP·파괴 사건을 읽는지 실제 두 화면에서 대조한다.

## 3. 전술지도·우주선·보스 화면

**결과**는 전술지도에서는 전황과 명령, 보스방에서는 플레이어와 보스, 우주선에서는 장치와 준비가 먼저 읽히는 것이다.

| 바꿀 곳 | 구현 연결 |
| --- | --- |
| 전술지도 화면 | [`TacticalHudView.RefreshVitals()`](../../Assets/Scripts/UI/Tactical/TacticalHudView.cs)의 지도 전용 상태와 기존 지형·점유 Snapshot을 사용한다. 지도에서 시설·플레이어·경계·선택 명령이 한눈에 들어오는 배치를 쓴다. 잠금 표시는 기호와 경계를 함께 표시한다. |
| 전술지도 시간 | [`TacticalCommandController.FinishMapOpen()`·`ReleaseMapCamera()`](../../Assets/Scripts/UI/Tactical/TacticalCommandController.cs)의 열기/해제를 출발점으로 삼는다. [`InitialStageCompositionRoot.Update()`](../../Assets/Scripts/Core/Bootstrap/SceneComposition/InitialStageCompositionRoot.cs) → [`MatchTimeService.Pump(rate)`](../../Assets/Scripts/Core/Application/Time/MatchTimeService.cs)에 기존 Pause와 함께 합성되는 지도 배속 요청을 붙이는 안이다. [`FieldSimulationTime`](../../Assets/Scripts/Core/Presentation/Scene/FieldSimulationTime.cs)을 쓰는 이동·전투가 0.5를 한 번만 적용하는지 확인한다. 공동 플레이 여부는 실제 사람 연결을 기준으로 확인하고 Ally AI 동행 사용 경로를 대조한다. |
| 보스와 귀환 | [`StageBossBattlePresentation`](../../Assets/Scripts/UI/Hud/StageBossBattlePresentation.cs)의 입장 안내·HUD 스캔·`PlayVictoryAsync()`를 사용한다. 보스방 HUD는 보스 HP와 내 전투를 중심으로 조직한다. [`InitialStageCompositionRoot.BossBattle`](../../Assets/Scripts/Core/Bootstrap/SceneComposition/InitialStageCompositionRoot.BossBattle.cs)가 주는 실제 대기 시간으로 미터와 숫자를 같은 프레임에 갱신하고 이후 기존 카메라·페이드·우주선 이동을 사용한다. |
| 우주선·타이틀·Credits | [`PlayerHubStatusShortcut`](../../Assets/Scripts/Features/Player/PlayerSkills/UI/PlayerHubStatusShortcut.cs), [`PlayerStatusPanel`](../../Assets/Scripts/Features/Player/PlayerSkills/UI/PlayerStatusPanel.cs), [`PlayerArmoryView`](../../Assets/Scripts/Features/Player/PlayerWeapon/PlayerArmoryView.cs)의 기존 정보 원본으로 상태·무기고·연구 맥락을 읽는다. Startup의 화면과 [Credits](../94_art/credits-cinematic.md)도 공용 글꼴·초점·조작 기호를 쓴다. 승인 화면은 파츠 기준으로 쓰고 각 씬의 실제 상태와 필요한 정보부터 확인한다. |

시간 변경은 권한을 가진 매치에서 적용한다. 0.5배속은 사람 동료가 없는 싱글·Ally AI 동행에서 지도 조작이 시작된 뒤 활성화한다. 사람 협동의 지도는 현재 전장 배속을 유지한다. 지도 닫기, Pause, 씬 종료, 사망·복귀, 참가 상태 변경을 각각 재현해 지도 요청 해제와 기존 배속 복원을 확인한다. UI 전환은 이전처럼 UI 시간을 쓴다. Ally AI가 실제로 연결된 실행 경로와 입력 상태를 확인한 뒤 해당 분기를 검증한다.

**검증**은 [`StageBossBattlePresentationTests`](../../Assets/Scripts/Features/Player/Tests/Editor/StageBossBattlePresentationTests.cs)의 실제 Additive 전투 연결과 카메라·입력 해제를 재사용한다. `Startup → Spaceship → Stage_1 → 보스방 → Spaceship` 왕복, 전투 중 사망과 안전장치 복구, 출격 취소·확정, 지도 열기·닫기 반복을 실행한다. 지도에서는 이동·터렛 냉각·Encounter/날씨 시간과 UI 애니메이션을 같은 구간에서 계측한다. [`PlayerStatusPanelTests`](../../Assets/Scripts/Features/Player/Tests/Editor/PlayerStatusPanelTests.cs)의 첫 허브 클릭 실패는 변경 전 기준에서 먼저 재현해 신규 회귀와 구별한다.

## 레거시 정리 조건

- 기존 터렛 호버 카드와 공용 결과 선은 새 표시를 해당 프리팹과 제작 경로에 연결하면서 정리한다. 전술지도에서 사용하는 터렛 상세·명령 UI는 실제 지도 선택에서 확인한다.
- `Skill Selection`은 `PlayerSkillHud.Bind()`의 `_panel` 및 슬롯 폴백까지 연결을 확인한다. 테스트·독립 씬 경로가 같은 카드를 읽으면 그 호출부터 새 선택기 또는 해당 씬의 현행 계약을 확인한다. 탄약·HP·전력·전술 `Legacy state`는 참조가 없어진 프리팹과 제작 스크립트에서 함께 제거한다.
- `HUD.prefab`과 Stage 2·3 참조 씬, 별도 테스트 씬은 참조 범위가 있으므로 제품 화면 전환과 별도로 관리한다. 남겨둘 호환 경로는 이유와 참조 씬을 구현 이력에 적는다. [현행 레거시 참조](../94_art/ui-asset-style-guide.md#현행-레거시-참조)

## 팀 연결과 결과 확인

- Core/UI는 공용 화면, 로컬 설정, 전술지도·경보 표시와 시간 연결을 맡는다. Player 쪽 연결점은 대시 표시, 수리·복구 표시, 허브 상태창과 UI 입력이다. Defense 연결점은 터렛의 실제 생명·잠금·전력·조작 결과다. 기존 읽기 경계로 값이 부족한 경우에만 필요한 데이터와 이유를 찾아 담당자에게 공유한다. [팀 역할](../03_team/TEAM_ROLE_OWNERSHIP.md)
- 각 배치는 실제 1920×1080과 1280×720, HUD 70%·125% 및 Q/E 세 위치를 확인한다. 편집기 검사, Play Mode의 실제 시작 경로, Host/Client 및 Windows 빌드에서 확인한 범위를 각각 기록한다. 기존 [CI 흐름](../../.github/workflows/pr-ci.yml)을 사용한다.
- PR에서는 바뀐 화면과 관련 에셋·데이터 원본·입력 소유권을 짧게 적고 [승인 화면](../94_art/ui-panel-and-cursor-design.md#저장소의-승인-화면)과 Before/After를 연결한다. 확인 결과와 빠진 검수는 [Field UI 적용 이력](field-ui-ux-tracker.md)에 남긴다.
