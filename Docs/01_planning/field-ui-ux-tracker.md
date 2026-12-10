# Field HUD와 전술지도 UX

12월 3일 Field UI 인계 v1.0과 후속 결정을 실제 Unity 구현에 연결한 기록이다. 다음 변경에서도 화면, 조작, 데이터 원본과 테스트를 함께 기록한다.

12월 8일 확정한 외형과 표시 규칙은 [전 씬 UI 디자인 기준](../94_art/ui-asset-style-guide.md)에 둔다. 적용할 함수·에셋과 검수 순서는 [UI 구현 배치](field-ui-implementation-plan.md)에 있다. 이 문서의 다음 표는 당시 Unity 반영 상태와 검증 기록이다.

## 12월 10일 터렛 카드·전술지도 후속

- 필드 수리는 터렛 카드의 하단에 글자만 표시한다. 터렛 전력 팝업은 볼트와 증감 수치만 보여준다. 플레이어/CU 실측값은 기존 노출 시간이 끝나면 0.32초 동안 사라진다.
- 전술지도는 범례와 화면 가장자리 시설 경보를 없애고, 실제 시설 위치에는 계속 피격을 표시한다. 시설 상태는 가동의 연두색 전원, 정지의 청색 대시, 잠금의 황동 자물쇠, 파괴의 적색 X로 구별한다.
- 선택 카드는 아래 가운데에 두며 가동 중인 터렛은 끌 때 돌아올 전력을 표시한다. 지도 상단의 CU 전력은 Host 확정값을 읽고 게이지만 소모 잔상을 표시한다.
- 확대 지형은 실제 Stage_1 타일맵에서 다시 굽고 가까운 배율에 원래 색을 살린다. 드러나는 시야 범위는 기존 마스크를 사용한다.
- 지도 정지 중 가동·냉각 여부에 관계없이 강화할 수 있다. 추가 전력이 부족하면 강화된 터렛은 정지 상태로 남는다. [강화 API](../02_architecture/07_turrets/api-reference.md)

## 12월 9일 전술지도·시설 피드백

| 항목 | 현행 동작 | 연결 지점 |
| --- | --- | --- |
| 지도 진입과 시간 | `M`이나 미니맵 더블클릭으로 플레이어 주변부터 연다. 미니맵 한 번 클릭은 배율 복귀다. 싱글·Ally AI에서는 전환이 끝난 뒤 Match와 Field 시계를 멈춘다. 사람 동료가 함께하면 시계가 흐른다. 지도 정지 중에도 팬·줌·선택과 권한이 있는 터렛 조작을 사용할 수 있다. | [지도 입력](../../Assets/Scripts/UI/Tactical/LocalMinimapGraphic.cs) · [전환](../../Assets/Scripts/UI/Tactical/TacticalCommandController.cs) · [정지 소유권](../../Assets/Scripts/Core/Application/Time/MatchTimeService.cs) |
| 터렛과 CU 전력 | 호버에서 실제 터렛 전력 비용을 즉시 읽는다. 같은 터렛의 `F`는 호버 안에 한 번 표시한다. 가동이 확정되면 터렛 위에 실제 비용을 잠깐 띄운다. 필드와 지도에서 CU 가용/최대 전력을 항상 표시하고 가용 전력이 줄면 게이지 잔상이 남는다. | [호버와 표시](../../Assets/Scripts/UI/Tactical/TacticalCommandController.View.cs) · [CU 전력계](../../Assets/Scripts/UI/Hud/FieldVitalsReadout.cs) |
| 시야와 발견 | 발견한 터렛은 같은 판의 탐사 기억에 남는다. 한 번 켠 터렛의 시야를 플레이어 시야에 합치며 터렛이 OFF가 되거나 점유를 잃어도 유지한다. 파괴 시 시야를 거둔다. 실제 점유와 시야 범위는 독립적으로 표시한다. | [필드 시야](../../Assets/Scripts/UI/Tactical/FieldVisibility.cs) · [시야 합성](../../Assets/Art/UI/Tactical/FieldMap.shader) |
| 시설 경보 | 미니맵을 끄면 CU 방향 표식이 유지된다. 설정에서 저체력 지속 표시를 끄거나 10%, 25%, 40% 중 고르고, 피격 강조 시간도 따로 고른다. 점유를 잃은 셀은 필드 알림과 지도에 표시한다. | [시설 경보](../../Assets/Scripts/UI/Tactical/TacticalCommandController.FieldWarnings.cs) |
| 설정 탭 | 화면은 HUD 크기와 배치, 미니맵 표시와 크기, 경보 위치와 동작 효과를 담당한다. HUD 크기 조절은 선택한 미리보기 모드를 유지한다. 게임 플레이에서 스킬 교체 입력, 전술 전체도·터렛·경계 정보, 시설 경보를 조절한다. 두 탭의 변경은 공용 적용·취소·기본값을 따른다. | [설정 탭](../../Assets/Scripts/Core/Presentation/UI/FieldSettingsTabs.cs) · [적용과 복원](../../Assets/Scripts/Core/Presentation/UI/SettingsScreenPresenter.cs) |

[Stage_1 결과·캡처·검수 체크리스트](../Local/Review/TacticalPower-20261209/CHECKLIST.md)

## 12월 8일 장비 HUD와 전술지도 후속 반영 이력

| 화면 | 현재 표시와 조작 | 연결 지점 |
| --- | --- | --- |
| Field 장비 | Q/E와 무기판이 체력판과 같은 금속 면을 쓴다. 빈 슬롯은 그림이 놓이는 자리에 픽토그램을 표시한다. 남은 횟수는 카드 모서리에 작은 본문 서체의 숫자로 분리한다. 장착 가능한 후보가 있으면 슬롯 안쪽 방향에 짧은 화살표가 나온다. Field의 Space 입력은 계속 사용할 수 있다. | [장비 면과 픽토그램](../../Assets/Scripts/Core/Presentation/UI/MissionUiArt.cs) · [Q/E](../../Assets/Scripts/Features/Player/PlayerSkills/UI/PlayerSkillSlotView.cs) |
| 보스전 | 보스 이름과 체력은 상단에 둔다. 왼쪽 아래에 플레이어 체력과 무기를 유지하고, 총기판 옆에 가로 대시 표시를 둔다. Q/E는 제어장치가 빠진 오른쪽 아래에 나란히 배치한다. 전투가 끝나면 Field 배치로 복귀한다. | [보스 전환](../../Assets/Scripts/UI/Hud/StageBossBattlePresentation.cs) · [대시 표시](../../Assets/Scripts/Features/Player/PlayerSkills/UI/PlayerDashHud.cs) |
| 전술지도 | 미니맵 아래의 지도 버튼은 접힌 지도 그림으로 표시한다. 지도에서는 내 위치를 청록색 링과 헬멧으로 표시한다. 카메라의 이전 위치·줌으로 복귀하는 버튼을 제거했다. 내 위치·CU 찾기, 목표 해제, 탐사 기억은 사용할 수 있다. | [지도 화면](../../Assets/Scripts/UI/Tactical/TacticalHudView.cs) · [지도 조작](../../Assets/Scripts/UI/Tactical/TacticalCommandController.cs) |
| 공용 화면 | 화면·음량 설정 항목의 행 간격을 넓히고 미리보기의 안내 문장을 뺐다. 시작 화면 버튼은 Startup에 배치된 기존 색과 모양을 쓴다. | [설정 화면](../../Assets/Scripts/Core/Presentation/UI/FieldSettingsTabs.cs) · [장비 미리보기](../../Assets/Scripts/Core/Presentation/UI/AppSettingsView.cs) |

[후속 검증과 실제 캡처](../Local/Review/HudFollowup-20261208/RESULT.md)

## 12월 8일 확정 디자인 적용 이력

| 화면 | 보이는 동작 | 변경 지점 |
| --- | --- | --- |
| 공용 메뉴 | 타이틀·설정·일시정지·출격·실패·복구는 무광 금속 면과 황동색 대표 행동을 공유한다. 결과는 실제 종료 이유를 읽고 복구 화면은 남은 안전장치와 가능한 행동을 보여준다. | [공용 면과 상태](../../Assets/Scripts/Core/Presentation/UI/MissionUiArt.cs), [화면 상태](../../Assets/Scripts/Core/Presentation/UI/AppScreenPresenter.cs) |
| 설정 | 화면·오디오·개발 도구를 왼쪽에서 고른다. 실제 크기 탭은 UI 파츠를 나란히 보고 전장 배치 탭은 지형 위의 크기와 위치를 본다. 시설 경보 위치와 동작 효과는 개인 설정에 저장한다. 적용·취소·기본값이 배율과 음소거에도 함께 적용된다. | [설정 레이아웃](../../Assets/Scripts/Core/Presentation/UI/FieldSettingsTabs.cs), [미리보기](../../Assets/Scripts/Core/Presentation/UI/AppSettingsView.cs), [저장·원복](../../Assets/Scripts/Core/Presentation/UI/SettingsScreenPresenter.cs) |
| Field 상태 | 헬멧은 플레이어 HP, 제어장치 표식은 시설 HP·전력을 뜻한다. 게이지의 셀 안도 실제 비율로 찬다. 자세한 수치는 해당 UI에 커서를 올리거나 자원이 부족할 때 읽을 수 있다. 대시 표시에는 재사용 대기만 남긴다. | [Field 상태판](../../Assets/Scripts/UI/Hud/FieldVitalsReadout.cs), [공용 미터](../../Assets/Scripts/Core/Presentation/UI/MissionMeter.cs) |
| 터렛 조작 | 호버는 포대의 선택 귀퉁이와 이름·레벨·체력을 보여준다. 계속 확인하면 전력이나 상태가 추가된다. `F`는 사용 가능한 가동·정지이고 보낸 명령은 처리 중으로 표시한다. 수리는 기존 스패너 판정, 파괴 복구는 실제 복구율을 쓴다. | [호버·F](../../Assets/Scripts/UI/Tactical/TacticalCommandController.View.cs), [수리·복구](../../Assets/Scripts/Features/Player/PlayerSkills/UI/PlayerInstallationHealthView.cs) |
| 시설 경보 | 기본은 가장자리이고 설정에서 플레이어 주변으로 바꾼다. 시설 그림·방향·실제 HP를 한 표시로 묶는다. 미니맵과 전술지도에서 같은 사건을 볼 수 있다. 피격이 반복되면 제한된 주기로 반응하고, 동작 효과를 줄이면 크기 변화와 흔들림을 줄인다. | [공통 사건과 배치](../../Assets/Scripts/UI/Tactical/TacticalCommandController.FieldWarnings.cs), [미니맵 경보](../../Assets/Scripts/UI/Tactical/FieldMapSurfaces.cs) |
| 전술지도 | 싱글은 전환이 끝난 동안 권위 전장 시계를 최대 0.5배로 제한한다. 사람이 두 명인 매치에서는 제한이 적용되지 않는다. 지도에서 나오면 지도 요청을 해제하며 매치 정지와 기존 배속이 이어진다. | [지도 수명](../../Assets/Scripts/UI/Tactical/TacticalCommandController.cs), [시계](../../Assets/Scripts/Core/Application/Time/MatchTimeService.cs) |
| 우주선·보스 | 상태창과 무기고·연구에서 공용 조작 면을 쓴다. 보스 방에는 플레이어·보스 전투 정보가 남는다. 처치하면 `보스 처치`와 5초 귀환 미터가 전체 Canvas에 표시되고 기존 Fade와 귀환으로 연결된다. | [우주선 상태창](../../Assets/Scripts/Features/Player/PlayerSkills/UI/PlayerStatusPanel.cs), [보스 표시](../../Assets/Scripts/UI/Hud/StageBossBattlePresentation.cs), [귀환 안내](../../Assets/Scripts/UI/Hud/FieldEntryAnnouncement.cs) |

금속 슬롯·패널·게이지 홈·손잡이·시설 기호·선택 귀퉁이·귀환 음영은 [MissionUi 스프라이트](../../Assets/Resources/Core/MissionUi/)로 관리한다. [제작 스크립트](../../tools/UI/GenerateMissionUiSprites.py)에서 같은 원본과 임포트 메타를 재현할 수 있다. 가변 프레임은 9슬라이스, 시설 그림은 투명 픽셀 에셋을 사용한다. 현재 참조 프리팹의 제품 경로에서 공용 면을 붙이고, 별도 씬 및 제작 도구가 참조하는 폴백은 추적한다.

[Unity 화면과 검증 기록](../Local/Review/UiDesignImplementation-20261208/RESULT.md)

## 12월 8일 후속 조정

| 화면 | 실제 표시와 조작 | 연결 지점 |
| --- | --- | --- |
| Field 하단 | 왼쪽의 무기판 위 한 줄에 플레이어 체력과 소형 SPACE 대시를 맞춘다. 오른쪽의 CU 체력·전력판 하단은 무기판 하단과 같은 높이다. 전술지도 버튼은 미니맵 아래에 놓이고 미니맵을 끄면 우상단으로 올라간다. | `FieldHudLayout`, `FieldVitalsReadout`, `PlayerDashHud`, `TacticalCommandController` |
| Q/E | 가운데는 가로 두 칸에 하단 키를 놓는다. 좌우는 하단 장비 정보 위에 세로로 쌓고 각 키는 슬롯의 바깥쪽 가운데에 둔다. 교체창은 안쪽으로 펼치며 초점에서 멀어지는 후보는 옅고 작아진다. 슬롯 클릭은 초점 후보, 후보 카드 클릭은 해당 스킬을 장착한다. | `SkillDockLayout`, `CombatSkillPicker` |
| 화면 설정 | `실제 크기`는 같은 프리팹 파츠를 화면에 사용하는 크기로 보여 주고 예시 체력·탄약·스킬을 채운다. `전장 배치`는 지형 위에서 위치를 비교한다. HUD 배율을 바꾸면 크기로, Q/E 위치나 미니맵을 바꾸면 배치로 이동한다. | `FieldSettingsTabs`, `AppSettingsView`, `HudUiReviewSetup` |
| 오디오 설정 | 전체 음량, 배경 음악, 효과음 각각 음소거할 수 있다. 해제하면 슬라이더의 값으로 듣고, 적용·취소·기본값은 음량과 음소거를 함께 처리한다. | `SettingsScreenPresenter`, `GameAudioSettings`, `GameAudioManager` |
| 전술지도 | 우상단의 지도 전용 상태판에 플레이어와 CU를 나란히 배치한다. 지도 범례와 상태판을 양쪽으로 두고 각 대상의 생존 상태와 CU 잔여 전력을 읽는다. 지도 종료 후에는 Field 상태판이 다시 표시된다. | `TacticalHudView`, `StagePlayerVitalsView` |

[Stage_1 실행 화면과 검증 기록](../Local/Review/HudRefinement-20261208/RESULT.md)

## 12월 8일 사용자 피드백 15개 반영

| 번호 | 동작과 화면 | 연결 지점 |
| --- | --- | --- |
| 1, 8, 9 | Q/E 슬롯에서 후보를 펼친다. 휠로 한 칸씩 탐색하고 좌클릭 장착, 우클릭 해제, 바깥 클릭과 Esc 취소. 왼쪽·가운데·오른쪽 배치와 클릭 후 휠 설정을 제공한다. SPACE는 무기 옆에 두어 Q/E를 옮겨도 같은 곳에서 확인한다. | `CombatSkillPicker`, `PlayerSkillController.TryEquip`, `TryUnequip` |
| 2, 3 | 설정창을 넓혀 조작과 미리보기를 두 영역으로 배치했다. 배율 70–125%, Q/E 위치와 지도 옵션을 바로 보여준다. 적용·취소·기본값 경로를 같은 설정 원본에 연결한다. | `FieldSettingsTabs`, `SettingsScreenPresenter`, `UiDisplaySettings` |
| 4, 10 | Pause에서 BGM을 0.24초에 걸쳐 낮추고 현재 곡에 필터를 건다. 첫 진입은 0.08초 암전 뒤 0.42초에 걸쳐 풍경을 드러내고 기존 전장 문구·HUD 스캔을 이어서 재생한다. | `GameAudioManager`, `GameplayMusicPlayer`, `CombatHudIntro` |
| 5, 7 | 타이머 아래는 지역 상태 기호와 짧은 문구를 표시한다. 플레이어 체력은 헬멧과 굵은 체력 바, CU는 본체 기호와 HP·전력 바로 빠르게 구분한다. | `TacticalPresentationRules`, `FieldVitalsReadout` |
| 6, 11, 12 | 미니맵 기본 크기 1.3배. 원 안에서만 줌 커서·휠·더블클릭 복귀를 적용한다. 전술지도 진입 시 플레이어와 현재 확보 영역을 중심으로 먼저 본다. Field 경계는 가까이서 나타나고 지도에서는 잠김 기호와 함께 항상 표시한다. | `LocalMinimapGraphic`, `TacticalMapGraphic`, `TacticalCommandController.Open` |
| 13, 14 | CU와 터렛의 첫 피격을 하나의 사건으로 읽고 방향·위험·파괴 상태를 가장자리, 미니맵, 전술지도에 같은 위치로 표시한다. 터렛 상실은 한 번 알린다. | `TacticalCommandController.FieldWarnings` |
| 15 | 실제 1080p·720p 화면을 대조하며 SPACE–Q, 125% 오른쪽 E–지도 버튼의 겹침을 해결했다. 미리보기 미니맵은 원형 마스크와 현재 게임 지형을 사용한다. | [실행 화면](../Local/Review/Sprint-20261208/FieldHUD-Sprint-GameView/) |

### 스프린트 연결

- 우주선 상태 바로가기는 플레이어가 기존 `I` 상태창을 열 수 있을 때만 보인다. 허브의 기존 연구·장비·성장 원본을 사용한다.
- 협동에서 지도 휠 클릭으로 팀 위치를 공유한다. Host가 참가자와 Match를 확인하고 필드·미니맵·전술지도에서 7초 표시한다. AI 지시 입력, 우클릭 개인 목표, 적 위치 보고와는 수명이 다르다.
- 5의 배수 레벨에서 기존의 스킬·무기 토큰을 각각 1개 받을 수 있다. 기존 레벨 보상 수령에 지급을 붙이며, 별도 토큰 타입이나 장부를 추가하지 않는다.
- 인접 셀은 12/5에 정한 PoC 범위로 Game Debugger에서 시작한다. 실제 Stage_1 Grid의 CU 시작 셀, 인접 후보, 적 체류, 상실과 재확보를 확인한다. 기본 점유 타이머·해금 조건과 보스 진입률은 검증된 확정 정책을 기준으로 둔다.
- 원격 참가자 위치 및 Startup 씬 이름 변경은 별도 [#786](https://github.com/Team-HJD-21/unity-6-the-developer/pull/786)에 있다. 동료 AI의 실제 조작 구현, 일반 재화와 청사진은 기존 담당 범위를 따른다.

검증본에서 제작된 Q/E·설정 프리팹과 현 `feature/core`에 직접 반영한 변경은 [통합 검증 기록](../Local/Review/Sprint-20261208/IMPLEMENTATION.md)에 파일 단위로 기록한다.

## 12월 3일 전체 UX 재평가와 재설계

현 작업 브랜치의 `c64d2a3b1`과 미커밋 UI 반영분을 기준으로 봤다. 기준 화면은 `Docs/Local/Review/FieldUI-Polish-20261203/GameView-Verified/`와 `Docs/Local/Review/SkillNeedle-20261203/GameView-Final/`의 실제 Stage_1 Game View다. 이전 우주선·보스·터렛 화면은 해당 시점의 증거로 사용했다. 원본 인계 ZIP의 `Design_Lock.md`, `Decision_Register.md`, `Settings_And_Debug.md`, `Acceptance_And_Delivery.md`와 프로젝트 공통 UI 규칙을 대조했다.

### 개별 평가

| 화면·조작 | 현재 화면 또는 코드에서 확인한 문제 | 재설계와 인수 기준 |
| --- | --- | --- |
| Pause·복귀 | `AppScreenPresenter`의 Esc는 `ScreenManager`에서 입력만 잠근다. 기존 Stage_1 테스트도 설정 중 낮밤 시간이 흐르는 것을 기대한다. 싱글에서 이 동작은 메뉴가 주는 기대와 어긋난다. | 단독 권위 Match에서 Pause가 열려 있는 동안 Match·Field 시간이 멈춘다. 설정을 닫으면 Pause로 돌아가고 계속하기에서 재개한다. 협동 참가자에게는 임무가 계속된다고 표시한다. 별도 모달과 전환이 소유한 잠금의 수명도 확인한다. |
| Player HP·실드 | `field-1080p.png`의 무기 카드 위에 얇은 선과 헬멧만 보인다. 수치는 hover가 필요하고 밝은 지형에서는 빨간 바가 카드 경계로 보인다. | 헬멧과 `체력`, 현재/최대 수치, 두꺼운 바를 무기 바로 위에 둔다. 실드가 있을 때 파란 구간과 수치를 함께 읽는다. 피격·저체력은 숫자와 바탕 반응으로 구분한다. 전술지도에서도 나의 체력은 같은 위치에 있다. |
| CU HP·공용 전력 | 미니맵 아래의 17pt 이하 수치·얇은 트랙이 비슷한 무게로 쌓여 있다. `field-night-cu-danger-1080p.png`에서 375/1500인데 `위험`이 작아서 쉽게 지나친다. | 우상단에서 `제어장치`와 두 지표를 독립 행으로 분리한다. HP의 수치와 피해 상태를 먼저 읽고 전력은 금색 보조 행에서 확인한다. 미니맵을 끈 상태, 최대 수치, 회수 대기, 야간/저체력도 검사한다. |
| 시설 피해·상실 | `field-offscreen-turret-1080p.png`의 작은 화살표와 기호는 시설과 사건을 빠르게 해석하기 어렵다. `TacticalCommandController.FieldWarnings`는 관리 터렛만 다루고 CU에는 동일한 사건 경로가 없다. 지도 피해 표시의 수명이 짧고 필드에서 월드 반응과 이어지지 않는다. | 화면 안 시설의 짧은 월드 반응과 화면 밖 방향 경보가 연결된다. CU는 위치와 무관하게 짧은 별도 위협 메시지를 표시한다. 터렛 피격·파괴·상실을 문구와 모양으로 구별하며 같은 사건을 중복 표시하지 않는다. 전술 열기, 연속·동시 피해, 시야 진입, 다른 HUD와의 겹침을 검사한다. |
| 시야·미니맵 | 원형 시야와 줌 조작은 연결돼 있다. `FieldMap.shader`는 미탐사 지형 색과 해안 윤곽을 미니맵과 전술지도에 같이 보여 준다. 이 표시는 ZIP에서 확정한 미탐사 규칙과 다르다. CU 방위가 하단 눈금과 겹치기도 한다. | 탐사 기억과 현재 시야를 같은 원본으로 사용한다. 미탐사 지형 내용은 검정으로 숨기고 지도 바깥은 프레임으로 읽힌다. CU 방위는 원주에서 축척/방위 글자와 충돌하지 않는다. 줌·더블클릭·호버 입력 분리와 숨긴 정보 보존을 검사한다. |
| 전술지도·명령 | `tactical-1080p.png`에서 넓은 미탐사 면과 우하단의 작은 전장부터 보인다. 버튼과 범례의 글자가 작고 전체도와 카메라 조작이 한 덩어리로 읽힌다. | 최초 전체 경계 프레이밍과 실제 점유 좌표를 보존한다. 장치/목표 위치로 돌아갈 조작은 알아볼 수 있는 이름과 대비를 갖추고, 현재 시야·기억·미탐사와 점유 경계를 구분한다. 휠·팬·전체도·개별/다중 명령·실패 사유를 작은 화면에서도 검사한다. |
| 구역 진행·경계 | `field-claimed-border-1080p.png`에서는 선이 녹색 풀·갈색 도로에서 다르게 읽히며 `점유 완료`가 배경에 섞인다. 타이머 아래 진행 정보와 시설 경보가 서로 자리를 뺏기 쉽다. | 실제 점유 Grid와 애니메이션 완료를 분리한다. 선의 방향성과 안팎 대비를 보정하고, 구역 진행 문구 및 일회성 완료 메시지가 장치 경보와 각각 읽히는지 확인한다. 타이머·점유율은 기존 원본과 완료 조건을 사용한다. |
| 무기·스킬·설치·수리 | 무기/탄약과 Q/E/SPACE 위치는 학습 가능하다. 실제 장착 12조합에서 새 바늘은 수평 키를 유지한다. 720p/110%에서는 어두운 링이 밝은 지형을 비추므로 장착 방향과 설명의 대비를 더 봐야 한다. 설치·수리 화면은 최신 반영 뒤 별도 확인이 필요하다. | 바늘의 Q/E 모양·잔상·도착 효과와 원본 장비를 유지한다. 직접 연 링과 드래그, 취소, 대시, 마지막 탄창, 장치 선택과 수리의 포커스/입력·표시 경쟁을 확인한다. 무조건 빛이나 효과를 추가하는 방식은 피한다. |
| 설정·포커스 | `settings-general-720p.png`에서 두 열의 배율·미리보기·세 슬라이더·네 선택 항목이 동시에 등장한다. 음량 핸들과 최댓값이 가깝다. | 화면·오디오·개발 도구를 용도별로 나누고 헤더와 적용/취소 위치를 고정한다. 키보드 포커스, 비활성 사유, 720p에서 한글과 숫자, 미리보기/취소, 기존 Debug 권한을 확인한다. |
| 모달·허브·보스·전환 | 메인·허브·안전장치·결과 바탕은 같은 제작 에셋 계열이다. 오래된 보스 캡처에는 타이머와 보스 체력이 분리돼 있다. 최신 출격·보스·회복 간의 표시/입력 우선순위는 새 패치 전 실행 확인이 필요하다. | 공통 테두리와 포커스 색을 공유한다. 실제 전환 중 기존 HUD/경보가 사라지고, 필드에 돌아오면 원본에서 복구되는지 확인한다. 전투 필드의 CU·점유 정보가 보스 화면에 남는지 함께 본다. |

### 전체 평가와 자산

현재 화면은 장비 이미지, 픽셀 키, 어두운 프레임에 일관성이 있다. 실제 전투에서는 생존 판단과 기지 방어가 배경보다 약하게 읽힌다. 같은 흑연색을 사용해도 타이머는 단정하게 묶이고, 체력은 약한 선으로 떠 있고, 설정과 설치 선택은 정보 밀도와 조작 패턴이 다르다. 이번 리디자인은 정지·경보처럼 게임 결과에 영향을 주는 부분부터 해결한다. 그 위에 항상 읽을 상태, 사건이 있을 때만 드러나는 상태, 선택해야 열리는 상세를 배치한다.

- `HudV6/panel_surface.png`, `panel_edge_idle.png`는 160×96 Nine-slice 바탕과 테두리다. 같은 컷을 체력·CU·설정에 재사용한다. `owner_player.png`, `owner_cu.png`의 서로 다른 실루엣과 `meter_track.png`는 정보의 구분에 적합하다. 현재 문제는 원본 미술보다 실제 크기·대비·정렬이다.
- 픽셀 폰트는 짧은 키·숫자·헤더에, `CombatHudBodySDF`는 한글 상태·지표·조작에 쓴다. 실제 사용 문자열의 글리프와 720p 축소를 검사한다. 경고는 색과 문구·모양이 같이 바뀐다.
- `Stage_1-overview.png`는 512×445의 정적 지형이다. 심볼과 실제 좌표 위에 깔기에는 적합하지만 크게 확대하면 픽셀이 거칠어진다. 원본 지형이나 허가되지 않은 적 정보를 새로 그리지 않고 처리를 정리한다.
- 바늘은 `CombatSkillNeedleGraphic`의 가벼운 형상과 게임 원본 스킬 이미지를 사용한다. 장착·피해·구역 확정은 실제 결과에서만 반응한다. 기존 장착 SFX를 쓰며 미결정 경보 음색을 무작정 추가하지 않는다.

### 외부 레퍼런스와 적용 판단

- **Destiny 2**는 중요한 상태와 순간 선택을 각기 다른 위치에서 읽게 한다. 이 게임에는 CU 위협과 내 체력을 눈에 띄게 하고 일반 전력·상세를 한 단계 낮추는 데 적용한다. [Bungie HUD 업데이트](https://www.bungie.net/7/en/News/Article/twid-04-11-2024)
- **Factorio**는 위협 알림과 원격 지도에서 해당 위치에 접근하는 행동을 연결한다. 이 게임에서는 사건 방향과 실제 지도 기호를 공유하고, 사용자가 지도 조작으로 확인한다. 상시 사건 목록의 필요성은 낮다. [Wube Remote View](https://www.factorio.com/blog/post/fff-380) · [Wube Pins와 Alerts](https://www.factorio.com/blog/post/fff-400)
- **League of Legends**는 짧은 지형/지도 기호로 긴박한 의미를 전달한다. 시설·사건 종류는 모양과 짧은 말로 함께 식별하고 연속 피해를 묶는다. [Riot Smart Ping](https://support.riotgames.com/en-us/league-of-legends/gameplay/smart-ping/)
- **Xbox Accessibility Guidelines**에서 대비, 정보의 중복 전달, 예측 가능한 포커스를 검수 기준으로 가져온다. 실제 화면에서 글자와 배경, 탭 전환 후 포커스, 색 외의 단서를 확인한다. [대비](https://learn.microsoft.com/en-us/xbox/accessibility/xbox-accessibility-guidelines/102) · [UI 탐색](https://learn.microsoft.com/en-us/xbox/accessibility/xbox-accessibility-guidelines/112) · [포커스](https://learn.microsoft.com/en-us/xbox/accessibility/xbox-accessibility-guidelines/113)

첫 수정 묶음은 싱글 Pause·피격/상실 사건·생존 표시다. 다음 묶음은 설정과 지도, 미니맵, 점유 가독성이다. 마무리 검증에서 무기·스킬·설치·수리, 화면 전환과 결과의 회귀를 함께 다룬다. 게임과 입력을 각각 읽으며 물리·권한·실제 점유율 수치는 기존 API를 사용한다. 아래 이전 작업 기록의 통과는 당시 조건에 해당한다.

### 변경 연결점

| 화면 | 원본과 표시 |
| --- | --- |
| Pause | `AppScreenPresenter` 메뉴 수명 → `AppRoot`가 연결한 권위 `MatchTimeService` → `FieldSimulationSceneScope`의 CU 등 시뮬레이션. 메뉴가 열린 상태에서 Settings로 들어가도 정지를 유지한다. |
| HUD | 로컬 HP 이벤트와 Host의 CU·공용 전력 프레임 → `StagePlayerVitalsView` → `CombatVitalsGroup`, `FieldVitalsReadout`의 같은 색·미터 규격. 방어 장치 피해는 Host 표본 기준으로 `TacticalCommandController.FieldWarnings`와 월드 표식에 표시한다. |
| 시야·전술 | `FieldVisibility`와 확정 Region → `FieldMapSurfaces`, `FieldMap.shader` → 해상도 독립적인 정규화 화면 경계. 미니맵·지도 조작에 따라 탐사 기록을 갱신하지 않는다. |
| 설정·포탑 선택 | `FieldSettingsTabs`가 작성된 Settings 버튼과 오디오/표시값을 배치하고 포커스를 연결한다. `PlayerTurretSlotPanel`이 기존 포탑 슬롯 값과 상태를 표시한다. 설치 확정/취소 안내는 `CombatSkillPicker`의 기존 칩에 연결한다. |

### 실제 화면 재검수

캡처는 현재 프로젝트 파일을 복제한 Unity 6000.3.23f1의 실제 Game View다. 우주선 출격으로 Stage_1에 들어갔다. 피해·점유·스킬 연구·낮밤 전환은 재현을 위한 Host/게임 API를 사용했다. 원본 Editor는 별도로 Stage_1 편집 상태에서 새 `FieldVitalsReadout` 타입이 로드된 것을 확인했다.

| 확인 | `Docs/Local/Review/FieldUI-Recheck-20261203/GameView-Delivery/` |
| --- | --- |
| 기본 화면과 Player/CU 긴급 상태, 서로 다른 방향과 묶음 경보 | `01-field-ready-1080p.png`, `03-field-concurrent-damage-1080p.png`, `04-field-critical-720p-110.png` |
| 현재 시야와 미탐사, 1080p에서 720p로 바꾼 첫 캡처, 전술 중 CU 경보 | `02-tactical-survey-1080p.png`, `04a-field-resize-first-frame-720p.png`, `05-tactical-cu-danger-720p.png` |
| Pause와 설정 왕복, 720p의 세 탭 및 1080p의 동일 탭 | `06-pause-720p.png`부터 `13-settings-return-to-pause-1080p.png` |
| 미니맵을 숨긴 CU, 설치 슬롯의 체력, 장애물 설치 실패 안내, 야간 | `14-field-minimap-disabled-1080p.png`부터 `17-night-field-critical-720p.png` |

렌더 검수에서 찾은 해상도 전환 사각형은 `Camera.rect`와 Canvas anchor를 직접 연결해 해결했다. 설치 선택의 기존 2줄 상태는 720p에서 두 번째 줄이 잘려 한 줄에 상태·체력을 함께 표시했다. 전투 중 표시하는 설치 실패 원인은 기존 게임 검증 결과를 그대로 읽는다. 보스 이름의 누락 글자는 전용 HUD 본문에서 같은 원본의 NEXON 동적 폰트로 보완한다.

### 실행 검증 범위

- `qa4.xml`의 116개 중 115개가 통과했다. 전술 조작·시야·터렛 피격·설정·영역 연출·수리·보스 HUD·공용 오디오·설치형 스킬 회귀를 포함한다.
- 유일하게 실패한 일반 입력 검사는 게임 행동을 검사하기 전에 테스트용 UI 판정에서 중단됐다. 가상 마우스와 Canvas의 준비 조건을 고정한 뒤 `qa6.xml`에서 해당 검사와 실제 Esc 진입부터 시작하는 Pause 검사를 모두 통과했다.
- Pause 통합 시험은 메뉴 → 설정 → 돌아가기 → 종료에서 Match/Field/낮밤 시계와 CU 피해 차단·재개, Debug Auto의 권한과 다른 입력 잠금의 보존을 함께 확인한다.
- `qa7.xml` 최종 재검은 26/26을 통과했고 실제 화면 18장을 확보했다. 설치 중 Esc 한 번에 설치가 취소되고 메뉴는 열리지 않는다. 평상시 Esc는 Pause를 연다. 실제 EventSystem을 통한 Q/E 장착, 포탑 설치 상태·체력, 취소 프레임의 공격 입력 차단을 재검사했다.
- Windows 배포 빌드의 하드웨어 입력과 Steam 2인, 장시간 자연 전투 중 위협 인지와 피로도는 별도 실제 플레이 확인 범위다. 구역·겹침·피해가 포함된 캡처는 재현 조건을 만든 자동 검사 기록이다.

## 최초 작업 기록

## 12월 3일 인계의 동작 기록

아래 Q/E 반원 링·드래그는 당시 연결한 조작이다. 현재 Stage_1은 상단의 휠 탐색·좌클릭 장착·우클릭 해제 경로를 사용한다.

| 항목 | 동작과 원본 |
| --- | --- |
| 터렛 상실 | 이미 확보해 관리하던 터렛의 파괴나 점유 상실을 마지막으로 알려진 방향에 한 번 표시한다. 같은 표본에서 두 원인이 겹치면 파괴를 한 건 표시한다. 원격 명령 자격은 최신 확정 점유를 따른다. |
| Q/E 빠른 장착 | 직접 연 반원 링에서 후보를 가리킬 때 장착한다. 하단 호버로 열린 링은 드래그를 쓴다. 장착에 쓴 Q/E는 시전에 전달하지 않는다. |
| 탐사 기억 | 같은 실행에서 같은 판의 안전장치로 재시도할 때 유지한다. 복원된 위치와 확보 셀로 현재 시야를 다시 계산한다. 새 판과 다른 Stage는 탐사 기억을 분리한다. |
| 공통 시야 | 플레이어 월드 좌표를 중심으로 한 원과 확보가 확정된 Grid 셀을 합친다. Field의 미탐사는 어둡게 가리고, 지도에는 행선지 판단을 위한 낮은 대비의 정적 해안 윤곽을 표시한다. 이전 탐사는 어두운 지형, 현재 시야는 실제 상태를 표시한다. 미니맵 줌, 전술 카메라 이동, Debug 전체 공개는 탐사에 영향을 주지 않는다. |

## 리뷰 순서

| Draft | 먼저 볼 코드와 바뀐 UX |
| --- | --- |
| [#781 화면 밖 터렛 경보](https://github.com/Team-HJD-21/unity-6-the-developer/pull/781) | `TacticalCommandController.Data.cs`의 HP 표본 → `TacticalCommandController.FieldWarnings.cs`의 관리권·피격·상실 판정 → Field 화살표/심볼. 화면에 들어온 대상은 기존 월드 표시에서 확인한다. |
| [#782 Field HUD와 스킬 링](https://github.com/Team-HJD-21/unity-6-the-developer/pull/782) | `CombatSkillPicker.cs`, `GameInput.cs`, `PlayerSkillController.TryEquip`에서 입력을 소비한 뒤 실제 Loadout에 장착한다. HP·실드는 무기 위, CU HP·공용 전력은 우상단에 묶었다. |
| [#783 공통 시야와 지도·설정](https://github.com/Team-HJD-21/unity-6-the-developer/pull/783) | `TacticalCommandController.Visibility.cs` → `FieldVisibility.cs` → `FieldMapSurfaces.cs`. 조회·점유 색면·마커는 같은 시야를 사용한다. `FieldSettingsTabs.cs`에서 `UiDisplaySettings`와 기존 Stage 명령을 연결한다. |

세 Draft의 base는 `main`이다. 개발과 검증의 기준 커밋은 `91a33e8a585a9cbd63b5efbf0f2741b1d9ae6811`이다. 원래 `feature/core`의 staged/unstaged 변경을 보존하려고 별도 Git 작업본과 Unity 프로젝트에서 통합했다.

## Draft #781–783 당시 화면과 조작

- **Field** — Player HP와 실드, 무기와 탄약을 왼쪽 아래에서 읽는다. 우상단 제어장치의 `체력`, `가용 전력`은 현재/최대 숫자와 가로 게이지를 함께 표시한다. 체력 30% 이하는 `위험`이고 피해 직후에는 테두리와 `피격`이 짧게 반응한다. 돌려받을 전력이 있으면 `회수 대기`에 따로 표시한다. 미니맵을 숨기면 카드가 우상단으로 올라온다. 낮·밤과 남은 시간, 점유율은 기존 원본을 표시한다. 화면 밖 관리 터렛의 피해·파괴·상실은 방향 화살표와 상태 기호로 전달한다.
- **미니맵** — 플레이어가 원 중앙에 있고 북쪽이 고정된다. CU는 원 안의 실제 위치 또는 원주 방위에 한 표식으로 표시한다. 미니맵의 원형 픽셀 경계 안에서만 돋보기 커서가 표시되고 휠과 왼쪽 더블클릭이 지도에 전달된다. 원 위에 포인터를 올리면 축척 아래에서 `휠 확대·축소`, `더블 클릭 배율 초기화`를 읽을 수 있다. 안내는 입력을 받지 않는다. 원 안의 클릭과 휠은 발사나 무기 교체로 이어지지 않는다. 전술지도는 기존 버튼이나 M으로 연다.
- **필드 터렛** — 현재 시야에 있는 터렛에 포인터를 두면 터렛 위에 이름·레벨·상태·현재/최대 체력·소비 전력이 표시된다. 카드에는 포인터 판정이 없으며 사격 중과 사격 직후에는 숨겨진다. 근접 `F` 조작은 기존 Host 명령을 쓴다. 화면 밖의 알려진 시설 피격·파괴·상실은 방향을 가진 화면 가장자리 표식으로 알린다. 화면 안의 제어장치 피해는 체력 카드와 월드 표시에서 확인한다.
- **전술지도** — 첫 진입은 Scene 경계 전체로 맞춘다. 현재 시야·탐사 기록·미탐사 지형을 범례로 구분한다. 미탐사는 어두운 해안 윤곽과 좌표망으로 위치 기준을 준다. 휠과 우클릭 드래그로 탐색하고 우하단의 내 위치·CU·이전 시야 버튼을 쓴다. 이 조작은 탐사에 영향을 주지 않는다. 선택한 대상의 체력·전력/비용·조작을 표시한다. 전술 중 개인 이동·전투 입력은 잠기며 월드 시간은 진행한다.
- **스킬** — V로 열고 후보를 가리킨 뒤 Q/E로 장착한다. ESC·우클릭으로 닫는다. 기존 넓은 Q/E 드롭과 반대 슬롯 교환 규칙을 사용한다. 드래그 중에는 디스크와 목적지/취소를 보여준다. 닫힘 애니메이션만 남았을 때는 새 시전 입력을 받는다. 전술지도나 모달에서 복귀할 때 포인터가 이미 화면 아래에 있으면 한 번 영역 밖으로 나갔다가 다시 가리켜야 호버 링이 열린다.
- **설정** — Field 미니맵 켜기/끄기와 소형/기본 크기, 전술 Overview 켜기/끄기, Field 지역 경계(가까이/변화 중/숨김)는 일반 설정이다. `가까이`에서는 지도와 동일한 점유선과 잠금선을 플레이어 주변에서 보여 준다. 기본 거리 7 월드 단위부터 흐려지고 17에서 사라진다. 적용·취소·기본값은 기존 HUD 배율·음량과 함께 처리한다.

## Debug 명령 대응

| 이전 | Settings > Debug | 실제 처리 |
| --- | --- | --- |
| Reset | 날씨와 시간 초기화 | Stage_1의 Host `MatchDayNightCycle.TryRestartCurrentPhase` 뒤 기존 `WeatherManager.ChangeWeather`를 한 번 호출한다. 옛 Weather Debug HUD가 있는 Scene은 기존 어댑터를 사용한다. |
| Day/Night | 낮·밤 전환 | Host `TryAdvancePhase`와 기존 날씨 구독을 사용한다. |
| Auto Turret | 터렛 자동 활성화 | Settings와 그 아래 개인 Menu를 정상 닫고 입력 반환을 기다린 뒤 같은 Match·actor의 `InitialStagePlayerHUD.TryRequestAutoActivation`을 호출한다. 거리·중복 요청·권한은 기존 검사를 사용한다. |
| 신규 | 전체 정보 공개 | 개발용 세션 표시다. 기본 OFF. Match가 바뀌면 OFF로 돌아가고 PlayerPrefs와 탐사에 기록되지 않는다. |

## 이번에 정한 값과 효과

- 미사용 키 V를 직접 열기로 선택했다. Q/E 동시 입력은 Q를 먼저 처리한다. 원래 있던 이동·무기·스킬 키는 유지한다.
- 미니맵 기본 표시 반경은 42 월드 단위, 기본 크기는 1920×1080 기준 208이며 HUD 배율을 따른다. 소형은 80%, CU 표식 경계 완충은 0.4 월드 단위다. 표시 반경의 줌 범위는 기본값의 40~205%다. 플레이어 시야 반경은 기본 Field 직교 카메라 크기의 1.65배로 Stage_1에서 29.7 월드 단위다. 원 끝의 2.2 월드 단위는 안쪽에서만 흐려진다.
- `FieldMap.shader`와 `FieldMapMaterial.mat`은 기존 정적 지형 bake에서 도로·해안 좌표를 보존하고 잔무늬와 채도를 낮춘다. `FieldVisibility`의 시야 채널은 기억(R)과 권위 점유(G)다. 탐사 기억의 색만 보간하고 플레이어 원은 월드 거리로 매 프레임 그린다. 확보 여부의 CPU 조회는 원본 Grid 인덱스를 사용하며, 지도와 Field는 같은 좌표계로 경계를 투영한다. 전술지도는 확보를 초록 실선, 현재 시야의 해금을 호박색 점선으로 표시한다. 미니맵은 확보된 셀의 외곽을 초록으로 강조한다. 확대 상태에서도 터렛과 적 표식은 유지되며 거리에 따라 가까이 모인 적을 수량 배지로 읽는다.
- 화면 밖 경보는 같은 방향의 사건을 묶고 가장 위험한 사건의 기호와 방위를 함께 쓴다. 연속 타격은 유지 시간을 늘려 깜빡임을 줄였다. Field의 평상시 점유 띠는 얇게 두고 새 점유가 확정될 때 기존 확장 파동의 앞쪽이 짧게 밝아진다. 유효한 스킬 장착에는 약 0.115초의 `SkillEquipSwitch`를 기존 UI 효과음 경로로 재생한다.
- 탐사 기억은 살아 있는 App의 Mission RunId와 Scene에 연결했다. 앱 재실행 뒤 탐사 복구를 위한 영구 저장 스키마는 후속 범위다.

## 검증

- Unity 6000.3.23f1. 격리한 `Stage_1`의 실제 우주선 출격과 Host 피해 경로를 사용했다. 피격 방향, 화면 진입 시 가장자리 표시 숨김, 같은 Grid에서의 점유 상실 및 파괴의 단발 표시, 지도에서 돌아온 뒤 이동·공격 입력 복귀를 확인했다.
- Unity Test Runner의 실제 키 이벤트·Prefab EventSystem으로 자동 및 직접 링, 드래그·교환과 발동을 검사했다. 테스트에만 가상 입력과 배경 입력 옵션을 적용했다.
- 실제 Game View 프레임은 `Docs/Local/Review/FieldUIHandoff-20261203/GameView/`에 있다. 1920×1080 기본 HUD, 1280×720 HUD 110%, 전술지도와 Settings 일반/Debug 탭을 촬영했다.
- 당시 회귀 검사 46개 중 41개가 첫 실행에서 통과했다. Settings에서 돌아갈 때의 메뉴 포커스, 점유 확정 직후의 원격 선택, 지도 팬 확인 조건을 보완했다. Stage_1 재검사 5/5를 통과했고, 실제 터렛 명령, 이동·탐사와 지도 팬, 날씨 Reset/Advance, Auto 입력 반환, 1080p/720p Game View를 확인했다. 당시 하나 남은 검사는 Startup의 `SpaceShipGrayBox.unity` 참조로 출격 전에 중단됐다. 12월 8일 기준 Startup과 Build Settings는 모두 `Spaceship.unity`를 가리킨다.

## 남아 있는 확인과 기능

- 사람의 자연 플레이, 오디오·대규모 전투의 CPU/GPU 전후 계측, 원격 Client 화면과 스탠드얼론 Windows 빌드는 별도 검증이 필요하다.
- 안전장치 UI로 씬을 교체하는 복귀 경로는 별도 인수 항목이다. 이번에는 같은 RunId의 메모리 재사용과 새 Run의 분리, 시야 전환을 검증했다.
- 움직이는 지형의 탐사 스냅샷, 미니맵 대비/CU 표식의 개별 옵션, 전역 키 재지정, 별도 경보 음량과 효과 감소는 후속 범위다.

기존 HUD v6 제작과 연결은 [공통 UI 규칙](../94_art/common-ui-rules.md), 이후 UI의 제작 기준은 [전 씬 UI 디자인 기준](../94_art/ui-asset-style-guide.md)에 있다. 무적, 좌표 이동이나 점유 복원을 사용한 자료는 자동 검증으로 기록한다.

## 폴리싱에 적용한 레퍼런스

- 정찰로 지형만 알게 된 상태와 현재 볼 수 있는 객체를 나눈다. The Developer는 플레이어 원과 확보 셀을 현재 관측에 사용한다. [StarCraft II Guide — Map Elements](https://news.blizzard.com/en-us/article/4546768/game-guide-map-elements)
- 위급 상태는 색뿐 아니라 문구·기호·방위로 표시한다. 확대된 지도에서도 터렛과 적 실루엣을 유지하고, 키보드 포커스는 설정의 슬라이더와 버튼에서 확인할 수 있게 한다. [Xbox Accessibility Guidelines — Contrast](https://learn.microsoft.com/en-us/xbox/accessibility/xbox-accessibility-guidelines/102), [Additional channels](https://learn.microsoft.com/en-us/xbox/accessibility/xbox-accessibility-guidelines/103), [UI navigation](https://learn.microsoft.com/en-us/xbox/accessibility/xbox-accessibility-guidelines/112)
- 시점 전환이 잦은 화면에서 휠로 상세와 전장을 오간다. 이 프로젝트는 미니맵 원 위에서만 휠과 원복을 가져간다. [Supreme Commander 2 — Controls](https://www.supremecommander2.com/na/system/controls.html)
- 사건이 일어난 방향과 중요도를 짧게 전달하고 정보가 해소되면 화면에서 거둔다. Field 경보는 전투를 가리지 않는 가장자리 안내다. [League of Legends — Smart Ping](https://support.riotgames.com/en-us/league-of-legends/gameplay/smart-ping/)
- 미니맵의 돋보기는 `Assets/Art/UI/Cursors/minimap_zoom.png`에 두고 `TacticalHudStyle.LocalMapCursor`로 교체할 수 있다. Cursor 임포트, Read/Write, 알파 투명도, 미사용 mipmap을 유지한다. [Unity 6.3 — Cursor.SetCursor](https://docs.unity.com/en-us/engine/6000.3/script-reference/unityengine/cursor/setcursor)

## 12월 3일 폴리싱 검수

| 실화면에서 드러난 문제 | 적용 후 확인할 화면·코드 |
| --- | --- |
| 가로로 넓은 화면과 맵 줌이 탐사 범위처럼 읽혔다. 원 옆에 탐사 텍스처의 네모 조각이 보였다. | `FieldVisibility`와 `TacticalCommandController.Visibility`는 원의 중심을 매 프레임 갱신하고 기존 0.15초 데이터 표본에서만 탐사 텍스처를 갱신한다. 보간은 기록 색에만 적용한다. 1080p와 720p에서 미니맵 화면과 플레이어의 실제 원을 함께 확인한다. |
| 전술지도 첫 진입이 넓은 검정 화면으로 보였고 우하단 아이콘만으로 동작을 읽기 어려웠다. | `FieldMap.shader`의 미정찰 해안 윤곽·좌표망과 `FieldMapSurfaces` 범례를 확인한다. 맵 전체, 내 위치 초점+Overview, 720p 지도 설정에서 플레이어·CU·이전 조작 위치를 확인한다. |
| CU의 체력과 가용 전력을 구분하기 어렵고, 숫자의 폰트에 따라 4자리 값이 두 줄로 겹쳤다. | `FieldControlUnitReadout`은 본문 폰트 한 줄과 기존 게이지를 사용한다. 낮의 정상 상태와 밤의 위험 상태에서 값, 색, 테두리를 확인한다. |
| 화면 밖 위험의 연속 타격과 스킬 장착·취소를 각각 어떻게 읽어야 하는지 약했다. | 방향 경보 유지·짝이 맞는 기호, 스킬 디스크 이동·확인음, 직접 연 링의 Q/E 안내를 확인한다. 배치 취소는 장착을 바꾸지 않는다. |
| 점유 선이 필드에서 잘 보이지 않고, 변화와 정착을 구분하기 어려웠다. | `FieldTerritory`의 좁은 바닥 경계와 확장 진행부를 확인한다. Host가 `StaticSecured` 사유와 완료 구역 ID를 발행하면 지도와 HUD 수치는 즉시 새 셀을 읽고 Field는 연출 뒤 정착한다. 기본 `StateChanged`는 셀 상태를 갱신하는 데 사용한다. |
| 작은 화면에서 설정값과 조작 위치가 한 덩어리로 읽혔다. | `FieldSettingsTabs`의 일반/개발 도구, 표시 크기·미리보기·음량 그룹, 720p 일반 탭을 확인한다. 설정값 미리보기와 취소 복원은 기존 `UiDisplaySettings`를 쓴다. |

캡처는 격리 Unity 6000.3.23f1의 실제 Game View 렌더 타깃이다. Stage_1의 우주선 출격 뒤 가상 키보드·마우스를 사용했다. 화면 밖 피해, 새 점유, 야간 CU 상태는 Host의 피해·Grid 업데이트·시간 전환 API로 조건을 만들었다. 화면 해상도는 파일명에 기록한다. 운영체제 커서는 Game View 캡처에 포함되지 않는다.

### 화면 목록

`Docs/Local/Review/FieldUI-Polish-20261203/GameView-Verified/`에서 확인한다.

| 확인할 장면 | 파일 |
| --- | --- |
| 일반 HUD, 우상단 미니맵과 CU, 원형 Field 시야 | `field-1080p.png`, `field-720p-max-hud.png` |
| 호버와 휠 확대, 원의 색상 강조와 축척 변경 | `field-minimap-zoom-1080p.png` |
| 화면 밖 터렛 사건, 야간의 제어장치 위험 | `field-offscreen-turret-1080p.png`, `field-night-cu-danger-1080p.png` |
| 실제 점유 스냅샷 변경 직후, 정착 후, 다른 점유 셀 | `field-capture-sweep-1080p.png`, `field-capture-confirmed-1080p.png`, `field-claimed-border-1080p.png` |
| 첫 전술지도, 내 위치 초점과 전체도, 지도 설정 | `tactical-1080p.png`, `tactical-focused-overview-1080p.png`, `tactical-settings-720p.png` |
| V로 직접 연 링과 기존 스킬 설명 | `field-skill-ring-1080p.png` |
| 일반과 개발 도구, 작은 화면의 설정 | `settings-general-1080p.png`, `settings-debug-1080p.png`, `settings-general-720p.png` |

### 실행 기록

- `unity-pass-4.xml`의 67개가 통과했다. Stage_1 실제 EventSystem에서 미니맵 확대·축소와 더블클릭 원복, 무기 교체와 발사 차단, 원 밖 입력 분리, 지도 팬과 Debug 공개의 탐사 분리, 화면 밖 터렛 경보의 피해·파괴·상실, 공용 설정과 오디오를 확인했다. 점유 확장·정착의 상태와 렌더러 검사도 포함한다.
- 후속 `unity-pass-5.xml`의 16개가 통과했다. 화면 전환 뒤 링의 원치 않는 재열림을 방지하고, Startup 출격 뒤 실제 UI 드래그로 포탑 스킬을 장착하는 경로를 재검사했다. 이 테스트는 Editor의 임시 저장에서 토큰이나 후보가 필요한 경우에만 준비한다.
- 최종 `unity-pass-8.xml`의 촬영 검사가 통과했다. Host의 정적 구역 확보 확정으로 연출이 활성화되는 시점, 미니맵에서 새 경계가 먼저 표시되는 시점, Field의 경계 정착과 `점유 완료` 알림을 확인했다. 점유 캡처를 포함해 1920×1080과 1280×720 PNG 15장을 확보했다.
- 최초 폴리싱 단계에서는 별도 작업본과 QA 프로젝트를 사용했다. 당시의 캡처 헬퍼와 Startup 경로 보정은 QA에만 적용했다. Steam 2인과 Windows 빌드에서의 하드웨어 커서는 별도 인수 확인 대상이다.

## 12월 3일 작업 기록 · 프로젝트 반영과 스킬 링 바늘

- `D:/Dev/Unity/Unity_3D_CBC`의 `feature/core`에 Field UI 변경을 합쳤다. 기존 HUD Prefab의 겹치지 않는 수정과 Player의 수리 UI를 보존했다. 현 브랜치의 빌드 설정이 사용하는 우주선 Scene을 그대로 사용한다.
- 바늘은 Q 금색·한 줄과 E 청회색·두 줄로 구분한다. 슬롯 이동 중 끝에 짧은 잔상이 남고 안착할 때 끝점 파동과 키 테두리가 한 번 반응한다. 기존 Pivot·Q/E 배지에 `CombatSkillNeedleGraphic`을 연결했고 그래픽은 입력을 받지 않는다.
- 새 장착과 슬롯 교환은 확정된 Loadout 변경을 기준으로 바늘이 이동한다. 빈 칸은 바늘을 감춘다. 같은 슬롯에 다시 놓기, 취소, 닫고 다시 열기는 도착 효과를 발생시키지 않는다. 장착은 즉시 입력을 돌려주고 바늘 안착만 잠깐 화면에 남긴다.
- 실제 Game View를 보고 조작 안내를 링 위로 옮겼다. 네 후보에서 가능한 Q/E 양쪽 장착 12개 조합의 방향·라벨 수평·안내와의 겹침을 검사했다. 빈 슬롯과 잠긴 후보, Q/E 단독, 교환, 취소, 다시 열기, 실제 UI 드래그, 1080p와 720p HUD 110%도 확인했다.
- 현 프로젝트의 열린 Editor에 에셋을 새로고침하여 런타임·Editor 어셈블리 재컴파일을 확인했다. `Docs/Local/Review/SkillNeedle-20261203/unity-needle-4.xml` 최종 검사 15/15와 `GameView-Final/`의 실제 화면 9장이 검수 자료다.
