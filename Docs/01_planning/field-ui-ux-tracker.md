# Field HUD와 전술지도 UX

12월 3일 Field UI 인계 v1.0과 후속 결정을 실제 Unity 구현에 연결한 기록이다. 다음 변경에서도 화면, 조작, 데이터 원본과 테스트를 함께 기록한다.

## 확정한 동작

| 항목 | 동작과 원본 |
| --- | --- |
| 터렛 상실 | 이미 확보해 관리하던 터렛의 파괴나 점유 상실을 마지막으로 알려진 방향에 한 번 표시한다. 같은 표본에서 두 원인이 겹치면 파괴를 한 건 표시한다. 원격 명령 자격은 최신 확정 점유를 따른다. |
| Q/E 빠른 장착 | 직접 연 반원 링에서 후보를 가리킬 때 장착한다. 하단 호버로 열린 링은 드래그를 쓴다. 장착에 쓴 Q/E는 시전에 전달하지 않는다. |
| 탐사 기억 | 같은 실행에서 같은 판의 안전장치로 재시도할 때 유지한다. 복원된 위치와 확보 셀로 현재 시야를 다시 계산한다. 새 판과 다른 Stage는 탐사 기억을 분리한다. |
| 공통 시야 | 기본 Field 카메라 투영과 실제 플레이어 위치, 확정 점유 Grid를 합친다. 미탐사는 검정, 이전 탐사는 어두운 정적 지형, 현재 시야는 실제 상태를 표시한다. 전술 카메라 이동·Debug 전체 공개로는 탐사가 늘지 않는다. |

## 리뷰 순서

| Draft | 먼저 볼 코드와 바뀐 UX |
| --- | --- |
| [#781 화면 밖 터렛 경보](https://github.com/Team-HJD-21/unity-6-the-developer/pull/781) | `TacticalCommandController.Data.cs`의 HP 표본 → `TacticalCommandController.FieldWarnings.cs`의 관리권·피격·상실 판정 → Field 화살표/심볼. 화면에 들어온 대상은 기존 월드 표시에서 확인한다. |
| [#782 Field HUD와 스킬 링](https://github.com/Team-HJD-21/unity-6-the-developer/pull/782) | `CombatSkillPicker.cs`, `GameInput.cs`, `PlayerSkillController.TryEquip`에서 입력을 소비한 뒤 실제 Loadout에 장착한다. HP·실드는 무기 위, CU HP·공용 전력은 우상단에 묶었다. |
| [#783 공통 시야와 지도·설정](https://github.com/Team-HJD-21/unity-6-the-developer/pull/783) | `TacticalCommandController.Visibility.cs` → `FieldVisibility.cs` → `FieldMapSurfaces.cs`. 조회·점유 색면·마커는 같은 시야를 사용한다. `FieldSettingsTabs.cs`에서 `UiDisplaySettings`와 기존 Stage 명령을 연결한다. |

세 Draft의 base는 `main`이다. 개발과 검증의 기준 커밋은 `91a33e8a585a9cbd63b5efbf0f2741b1d9ae6811`이다. 원래 `feature/core`의 staged/unstaged 변경을 보존하려고 별도 Git 작업본과 Unity 프로젝트에서 통합했다.

## 화면과 조작

- **Field** — Player HP와 실드, 무기와 탄약을 왼쪽 아래에서 읽는다. CU HP/전력은 미니맵 설정과 별개다. 낮·밤과 남은 시간, 점유율은 기존 원본을 표시한다. 화면 밖 알려진 터렛의 최근 피해/파괴/상실은 방향과 기존 실루엣·상태 심볼로 표시한다.
- **미니맵** — 플레이어가 원 중앙에 있고 북쪽이 고정된다. 조준에 따라 화살표가 회전한다. CU는 원 안의 제 위치 또는 원주 방향에 한 표식으로 읽는다. 미니맵 원 영역은 사격 입력을 막고 전술지도는 기존 버튼이나 M으로 연다.
- **전술지도** — 첫 진입은 Scene 경계 전체로 맞춘다. 팬/줌과 플레이어·CU 초점 이동은 탐사에 영향을 주지 않는다. 사건 목록을 숨기고 선택한 대상의 체력·전력/비용·조작을 표시한다. 전술 중 개인 이동·전투 입력은 잠기며 월드 시간은 진행한다.
- **스킬** — V로 열고 후보를 가리킨 뒤 Q/E로 장착한다. ESC·우클릭으로 닫는다. 기존 넓은 Q/E 드롭과 반대 슬롯 교환 규칙을 사용한다. 드래그 중에는 디스크와 목적지/취소를 보여준다. 닫힘 애니메이션만 남았을 때는 새 시전 입력을 받는다.
- **설정** — Field 미니맵 켜기/끄기와 소형/기본 크기, 전술 Overview 켜기/끄기, Field 점유 경계(상시/변화 중/숨김)는 일반 설정이다. 적용·취소·기본값은 기존 HUD 배율·음량과 함께 처리한다.

## Debug 명령 대응

| 이전 | Settings > Debug | 실제 처리 |
| --- | --- | --- |
| Reset | 날씨와 시간 초기화 | Stage_1의 Host `MatchDayNightCycle.TryRestartCurrentPhase` 뒤 기존 `WeatherManager.ChangeWeather`를 한 번 호출한다. 옛 Weather Debug HUD가 있는 Scene은 기존 어댑터를 사용한다. |
| Day/Night | 낮·밤 전환 | Host `TryAdvancePhase`와 기존 날씨 구독을 사용한다. |
| Auto Turret | 터렛 자동 활성화 | Settings와 그 아래 개인 Menu를 정상 닫고 입력 반환을 기다린 뒤 같은 Match·actor의 `InitialStagePlayerHUD.TryRequestAutoActivation`을 호출한다. 거리·중복 요청·권한은 기존 검사를 사용한다. |
| 신규 | 전체 정보 공개 | 개발용 세션 표시다. 기본 OFF. Match가 바뀌면 OFF로 돌아가고 PlayerPrefs와 탐사에 기록되지 않는다. |

## 이번에 정한 값과 효과

- 미사용 키 V를 직접 열기로 선택했다. Q/E 동시 입력은 Q를 먼저 처리한다. 원래 있던 이동·무기·스킬 키는 유지한다.
- 미니맵 기본 표시 반경은 42 월드 단위, 기본 크기는 1920×1080 기준 208이며 HUD 배율을 따른다. 소형은 80%, CU 표식 경계 완충은 0.4 월드 단위다. Field 탐지는 기본 Field FOV에 3 월드 단위 여유를 사용한다.
- 기존 정적 지형 bake, HUD·터렛 스프라이트, TMP 폰트와 색을 사용했다. `FieldMap.shader`와 `FieldMapMaterial.mat`이 같은 지형과 시야를 각 카메라에 표시한다. 지도에서 지형 상세를 줄여도 도로·해안 좌표는 유지한다.
- 화면 밖 경보는 같은 방향의 실제 건수를 묶고 원래 방위의 화살표를 사용한다. 기존 피격 잔상, 점유 반응, 스킬 바늘과 디스크를 재사용했다. 새 음원과 VFX 자산은 없다.
- 탐사 기억은 살아 있는 App의 Mission RunId와 Scene에 연결했다. 앱 재실행 뒤 탐사 복구를 위한 영구 저장 스키마는 후속 범위다.

## 검증

- Unity 6000.3.23f1. 격리한 `Stage_1`의 실제 우주선 출격과 Host 피해 경로를 사용했다. 피격 방향, 화면 진입 시 가장자리 표시 숨김, 같은 Grid에서의 점유 상실 및 파괴의 단발 표시, 지도에서 돌아온 뒤 이동·공격 입력 복귀를 확인했다.
- Unity Test Runner의 실제 키 이벤트·Prefab EventSystem으로 자동 및 직접 링, 드래그·교환과 발동을 검사했다. 테스트에만 가상 입력과 배경 입력 옵션을 적용했다.
- 실제 Game View 프레임은 `Docs/Local/Review/FieldUIHandoff-20261203/GameView/`에 있다. 1920×1080 기본 HUD, 1280×720 HUD 110%, 전술지도와 Settings 일반/Debug 탭을 촬영했다.
- 폭넓은 회귀 검사 46개 중 41개가 첫 실행에서 통과했다. Settings에서 돌아갈 때의 메뉴 포커스, 점유 확정 직후의 원격 선택, 지도 팬 확인 조건을 보완했다. Stage_1 재검사 5/5를 통과했고, 실제 터렛 명령, 이동·탐사와 지도 팬, 날씨 Reset/Advance, Auto 입력 반환, 1080p/720p Game View를 확인했다. 하나 남은 회귀 검사는 현재 main의 Startup이 Build Settings에서 빠진 `SpaceShipGrayBox.unity`를 가리켜 출격 전에 중단됐다. 현행 Build Settings의 우주선은 `Spaceship.unity`다.

## 남아 있는 확인과 기능

- 사람의 자연 플레이, 오디오·대규모 전투의 CPU/GPU 전후 계측, 원격 Client 화면과 스탠드얼론 Windows 빌드는 별도 검증이 필요하다.
- 안전장치 UI로 씬을 교체하는 복귀 경로는 별도 인수 항목이다. 이번에는 같은 RunId의 메모리 재사용과 새 Run의 분리, 시야 전환을 검증했다.
- 움직이는 지형의 탐사 스냅샷, 미니맵 대비/CU 표식의 개별 옵션, 전역 키 재지정, 별도 경보 음량과 효과 감소는 후속 범위다.

시각 기준은 [공통 UI 규칙](../94_art/common-ui-rules.md)에 있다. 무적, 좌표 이동이나 점유 복원을 사용한 자료는 자동 검증으로 기록한다.
