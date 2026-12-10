# PR #783 Field HUD와 전술지도 검토

[Draft #783](https://github.com/Team-HJD-21/unity-6-the-developer/pull/783)에서 공용 표현과 실제 게임 연결을 함께 검토한다. [#781](https://github.com/Team-HJD-21/unity-6-the-developer/pull/781)의 시설 경보와 [#782](https://github.com/Team-HJD-21/unity-6-the-developer/pull/782)의 장비 HUD에 후속 디자인을 반영했다. 적용 기준은 [전 씬 UI 디자인 기준](../../94_art/ui-asset-style-guide.md)에 있다.

## 코드 따라가기

| 먼저 볼 곳 | 확인할 흐름 |
| --- | --- |
| [CombatSkillPicker](../../../Assets/Scripts/UI/Hud/CombatSkillPicker.cs) · [PlayerSkillSlotView](../../../Assets/Scripts/Features/Player/PlayerSkills/UI/PlayerSkillSlotView.cs) | 실제 후보를 휠로 탐색하고 선택한 Q/E에만 장착·해제한다. 빈 슬롯과 남은 횟수는 각각 픽토그램과 숫자 배지로 표시한다. |
| [StageBossBattlePresentation](../../../Assets/Scripts/UI/Hud/StageBossBattlePresentation.cs) · [PlayerDashHud](../../../Assets/Scripts/Features/Player/PlayerSkills/UI/PlayerDashHud.cs) | 보스룸 진입 때 기존 로컬 플레이어 HUD에 실제 보스 체력을 연결한다. 왼쪽에는 플레이어 체력·총기·대시, 오른쪽에는 Q/E가 온다. 대시 충전은 기존 PlayerDash에서 읽는다. |
| [TacticalCommandController.Visibility](../../../Assets/Scripts/UI/Tactical/TacticalCommandController.Visibility.cs) · [FieldMapSurfaces](../../../Assets/Scripts/UI/Tactical/FieldMapSurfaces.cs) | Field에서 본 지형과 같은 판의 탐사 기억을 미니맵·전술지도·전체도에서 공유한다. 지도 이동과 확대는 탐사 판정을 바꾸지 않는다. |
| [TacticalCommandController.FieldWarnings](../../../Assets/Scripts/UI/Tactical/TacticalCommandController.FieldWarnings.cs) · [TacticalHudView](../../../Assets/Scripts/UI/Tactical/TacticalHudView.cs) | 같은 시설의 피격·상실과 체력·방향을 Field와 두 지도에 이어서 표시한다. 지도에서는 헬멧 표식으로 내 위치를 찾는다. |
| [FieldSettingsTabs](../../../Assets/Scripts/Core/Presentation/UI/FieldSettingsTabs.cs) · [AppRoot](../../../Assets/Scripts/Core/Bootstrap/AppRoot.cs) | HUD 배율·장비 배치·경보 위치와 음량을 미리보고 적용·취소한다. 솔로 Pause와 전술지도 배속은 권위 매치 시계의 요청 수명과 이어진다. |

## 확인할 게임 경로

1. Stage_1에서 미니맵 아이콘으로 지도를 열고 닫는다. 휠 확대와 더블클릭 초기화, 탐사 기억, 내 위치와 점유 터렛 조작을 확인한다.
2. Q/E 위에서 휠로 후보를 찾고 좌클릭으로 장착한다. 우클릭하면 선택한 슬롯이 비고 빈 슬롯 그림이 보인다.
3. 보스룸에서 총기 옆 대시 충전과 오른쪽 Q/E를 확인한다. 보스 처치 후 우주선으로 복귀한다.
4. 설정에서 HUD 크기와 배치를 바꿔 실제 모양을 비교하고, Cancel로 복원되는지 확인한다.

## 범위

Stage_1의 씬, NavMesh Bake, 점유 Grid 치수, 인접 셀 실험과 레벨 토큰 정책은 각각 별도 작업에 있다. 시작 화면의 우주선 경로와 Host 원격 참가자 등록은 [#786](https://github.com/Team-HJD-21/unity-6-the-developer/pull/786)에서 배포한다.

## 실제 Unity 검증

Unity 6000.3.23f1의 최신 main 기반 격리 사본에서 **72개 확인**. 첫 회귀 71개 통과와 시설 경보 재검사 1개 통과를 합산했다.

| 검사 | 통과 |
| --- | --- |
| `CombatHudPresentationTests` | 13 / 13 |
| `CommonUiSettingsTests` | 7 / 7 |
| `FieldTerritoryTests` | 7 / 7 |
| `MatchTeamPingTests` | 1 / 1 |
| `MissionUiPresentationTests` | 4 / 4 |
| `PlayerDashRuntimeTests` | 5 / 5 |
| `PlayerPrimaryInputTests` | 1 / 1 |
| `StageBossBattlePresentationTests` | 2 / 2 |
| `StageTurretCommandHudTests` | 7 / 7 |
| `TacticalPresentationTests` | 11 / 11 |
| `FieldSimulationClockTests` | 7 / 7 |
| `GameAudioTests` | 7 / 7 |

Startup부터의 검증 실행에는 #786의 우주선 씬 경로 한 줄을 검증 사본에 적용했다. 실제 Stage_1 점유 스냅샷의 유효 셀을 100%로 맞춰 컷씬과 보스룸 진입, 대시 충전, 승리 후 우주선 귀환을 재현했다. 지도와 보스 검수는 에디터에서 진행했고, 동료 핑은 로컬 Host·Client 교환 테스트를 별도로 실행했다.
시설 경보 재검사는 자동 Encounter 생산을 끈 Stage_1에서 피격시킨 터렛이 카메라에 들어오면 표시가 사라지고 상실·파괴가 한 번만 표시되는지 검증했다.

최종 소스의 Unity 배치 컴파일은 종료 코드 0, Unity `.meta` 검사는 오류 0, 검사 스크립트의 단위 테스트는 9개 통과다. Stage_1에는 기존 `SpaceshipAnimationEventAdapter` 및 `WeatherChangeEvent` Missing Script 경고가 남아 있다. Windows 빌드와 두 기기의 직접 플레이는 별도 확인 범위다.

## 실제 화면

- [이전 보스 HUD 초안 · 720p](../../97_screenshots/pr-783-field-ui/boss-before-720p.png)
- [최종 보스 HUD · 1080p](../../97_screenshots/pr-783-field-ui/boss-1080p.png) 및 [125% · 720p](../../97_screenshots/pr-783-field-ui/boss-720p.png)
- [Field HUD · 1080p](../../97_screenshots/pr-783-field-ui/field-1080p.png) 및 [전술지도 · 720p](../../97_screenshots/pr-783-field-ui/map-720p.png)

## 12월 10일 후속 검토

| 파일 | 확인할 흐름 |
| --- | --- |
| [FieldVitalsFace](../../../Assets/Scripts/Core/Presentation/UI/FieldVitalsFace.cs)와 [필드 터렛 카드](../../../Assets/Scripts/UI/Tactical/TacticalCommandController.FieldTurretHud.cs) | 실제 체력·전력 변화는 같은 카드에 들어오고 마지막 수치가 서서히 사라진다. 수리 문구와 전력 팝업은 상자 없이 나타난다. |
| [지도 명령](../../../Assets/Scripts/UI/Tactical/TacticalCommandController.Commands.cs)과 [FieldTurretBase](../../../Assets/Scripts/Features/FieldTurrets/Core/FieldTurretBase.cs) | 전술지도에서 권위 상태를 읽고, 시간 정지 상태에서 가동·냉각 중인 터렛의 강화를 요청한다. 전력이 모자라면 강화 뒤 정지하고 기존 전력 예약은 회수한다. |
| [SpaceshipTravelService](../../../Assets/Scripts/Core/Bootstrap/SpaceshipTravelService.cs) | 1인 출격 도중 기존 actor와 Match를 유지하면서 우주선에 다녀온다. 들어가면 필드 시간이 멈추고 돌아오면 재개된다. |
| [StaticRegionCapture](../../../Assets/Scripts/Core/Domain/Regions/StaticRegionCapture.cs) | 플레이어 부재 중에도 이미 확보한 방어선에 최소 한 명 몫의 적 허용량을 둔다. 미완료 확보는 기존 이탈 유예를 유지한다. |

[수리 카드](../../97_screenshots/pr-783-field-ui/01-flat-repair-card-1920x1080.png) · [선택과 전력](../../97_screenshots/pr-783-field-ui/02-map-selected-power-1920x1080.png) · [지도 확대](../../97_screenshots/pr-783-field-ui/03-map-closest-detail-1920x1080.png)

캡처는 12월 10일 로컬 UI 실행에서 기록했다. 이 PR에 담긴 지형은 기존 main의 Stage_1 Grid에서 다시 구웠다. Enemy 이동·CU Grid·NavMesh Bake와 인접 셀 실험은 별도 범위이며, 원격 플레이어 위치·생존 원본은 #786에서 검토한다.
