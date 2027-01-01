# Initial Stage Player HUD API

2026-11-14 결과·안전장치 선택·Pause 메인 복귀·전장 진입 순서는 [Mission 복귀 API](../02_match/match-recovery-api.md#2026-11-14-선택형-안전장치와-결과-ui)와 [구현/검수 기록](../../01_planning/02_implementation-records/2026/11/2026-11-14-mission-outcome-ui.md)을 따른다. `CombatHudIntro`의 MessageFadeSeconds/MessageHoldSeconds/MessageEraseSeconds/Duration과 `AnnouncementPrefab`이 편집 접점이다. 문구 프리팹은 Skill HUD 하나만 참조한다.

## 2026-12-29 Stage_1 지형과 시야

- 전술지도 본문에서 휠을 돌리면 커서 아래 월드 좌표가 유지된다. 지도 끝에서는 맵 밖을 보이지 않는 제약을 우선한다. 고정 축척의 전체도 휠과 코드의 `Zoom(float)`은 주 지도 중앙을 기준으로 한다.
- `TacticalMapPointer`에서 휠 눈금 단위로 환산한 뒤 한 번에 최대 한 눈금까지 처리한다. 연속 입력 중에도 정지한 게임 시간과 독립적으로 움직인다. 방향을 바꾸면 현재 배율에서 반전하고, 드래그·키 이동·시점 찾기는 커서 고정을 해제한다.
- `FieldMapSurfaces`가 지도 표시를 요청하면 `FieldTerrainCapture`가 활성 Tilemap을 직교 투영한다. 미니맵·전술지도·전체도는 같은 지형과 월드 범위를 읽는다.
- 전체 지형은 긴 변 최대 2048픽셀, 물과 바닥은 최대 1024픽셀로 공유한다. Stage_1의 장식 두 Tilemap은 `Forest` 레이어에 있고 바닥과 물은 다른 레이어에 있다. 타일·레이어·활성 상태·정렬·표시 위치·월드 범위가 바뀌거나 렌더 타깃을 잃으면 다시 그린다.
- 가까운 배율에서는 화면보다 넓은 2048픽셀 정사각형에 장식을 포함한 지형을 그린다. 같은 범위에서 움직이거나 축소할 때 UV를 갱신한다. 영역을 벗어나거나 더 높은 해상도가 필요한 경우에만 창을 다시 잡는다. 밉맵은 지형을 새로 그릴 때 만든다.
- **설정 → 화면 → 지도 지형**과 전술지도 설정은 기존 `TheDeveloper.Tactical.Scenery.v1` 값을 공유한다. 상세 모드는 가까이에서 원본 타일을 살리고, 멀어질수록 나무와 장식을 걷어내 물과 바닥만 남긴다. 간소화 모드에서는 모든 배율에 바닥과 물을 낮은 대비로 표시한다. 전체도는 항상 먼 배율, 미니맵은 자체 반경에 따라 바뀐다. 화면 설정은 적용·취소를 따르고 지도 안에서의 변경은 즉시 저장한다.
- `FieldMap.shader`의 지형 필터는 시야·탐사 기억·점유와 분리한다. 지형에서 나무 그림이 사라져도 실제 충돌과 이동 판정은 그대로다. 기존 이미지 대체 경로는 단일 그림이므로 레이어 분리 없이 지형의 색과 흐림만 조절한다.
- 비활성 전용 카메라에 동기 요청을 보낼 때만 조명의 영향을 받지 않는 재질로 그린다. 레이어를 공유하는 유닛과 VFX는 제외하고 요청 종료 시 원래 상태를 복원한다. 그래픽 장치가 없으면 캡처를 건너뛴다. 표시가 불가능하면 기존 이미지를 사용한다. HUD 소유자가 사라지면 카메라·렌더 타깃·재질과 타일 이벤트를 해제한다.
- `FieldVisibility`의 R은 탐사 기억, G는 점유지와 시설의 현재 시야, B는 표시용 외곽 거리, A는 점유 원본이다. 살아 있는 CU와 한 번이라도 가동한 생존 터렛은 플레이어 반경의 1.2배를 제공한다. 셰이더가 플레이어 원을 합쳐 외곽 2.2 월드 단위만 부드럽게 만든다. 적 표시, 시설 조작, 점유는 원래 판정 데이터를 쓴다.
- `FieldSightRenderingTests`에서 좁은 겹침·미관측 틈·점유 손실을, `StageTerrainCaptureTests`에서 지형 공유와 줌 캐시를 검사한다. 지형 변경 전후를 비교할 때는 출입구, 해안선, CU를 기준점으로 본다.

## 2026-12-10 협동 팀 핑

[Stage_1 핑 5종 시연 영상](../../97_screenshots/pr-795/stage1-team-pings.mp4) · 싱글 → Host·Guest 양방향 → Guest 이탈 후 Ally 동행. Windows 개발 빌드에 입력을 주입해 촬영했다. 두 화면 아래에는 같은 프레임을 확대해 표시한다.

[PR #795](https://github.com/Team-HJD-21/unity-6-the-developer/pull/795) · 병합된 [PR #783](https://github.com/Team-HJD-21/unity-6-the-developer/pull/783) 후속.

Field·미니맵·전술지도 본체와 전체도에서 **Alt+좌클릭**으로 위치를 찍는다. 0.22초 이상 누르면 종류 선택기가 열린다. 커서를 원하는 심볼로 옮기고 왼쪽 버튼을 놓는다. 핑의 월드 좌표는 처음 누를 때 정해진다.

| 커서 위치 | 의미 | 심볼 |
| --- | --- | --- |
| 짧게 클릭하거나 가운데 | 위치 | 청록색 마름모 |
| 위 | 공격 | 주홍색 조준점 |
| 왼쪽 | 방어 | 연두색 방패 |
| 오른쪽 | 가는 중 | 파란색 전진 화살표 |
| 아래 | 후퇴 | 금색 깃대에 흰 깃발 |

‘가는 중’은 해당 위치로 향한다는 의사를 팀원에게 알린다. 이동 목표나 경로는 바뀌지 않는다. 후퇴 핑은 처음 약 1초 동안 깃발만 두 번 펄럭인다. 모션 감소 설정을 켜면 같은 모양으로 멈춰 있다.

선택 중 Esc를 누르면 핑을 취소한다. 지도가 열려 있었다면 그대로 유지한다. 시야 전환, 입력 차단, 포커스 상실, 매치 종료 시에도 선택을 취소한다. 미니맵 바깥으로 드래그해도 처음 누른 지점을 사용한다.

사람 두 명이 연결된 매치는 Host가 확인한 월드 좌표와 종류를 공유한다. 통신 채널은 `teamhjd.core.match-ping.v2`이며 Host와 Guest가 같은 버전을 사용해야 한다. 정의하지 않은 종류는 송수신 단계에서 거부한다. 단독 출격이나 Ally 동행 중에는 내 화면에 표시한다. 일반 미니맵 클릭은 배율 초기화, 더블클릭은 지도 열기, 전술지도 우클릭은 개인 목표다. 핑 표시는 실시간 7초 동안 유지되고 전송은 1초 간격이다.

단독 출격에서 동료가 있거나 Guest 이탈 후 인계가 완료되면 Host의 로컬 핑을 [동료 핑 수신 계약](../../../Assets/Scripts/Core/Contracts/Players/IAllyPingSource.cs)으로 전달한다. 공격·방어는 지정한 지점으로 이동하고, 공격 중에는 이동 경로를 유지하며 사격한다. 후퇴는 현재 플레이어에게 합류한다. 위치·가는 중은 기존 요청을 유지한다. 사람 간 공유 핑은 동료에게 전달하지 않는다.

Core는 최신 요청을 전장 시간 5초 동안 보관한다. 전술지도로 시간이 멈추면 수신을 보류한다. 이미 수락한 행동은 5초가 지나도 계속되며 완료·실패 시 자율 판단으로 돌아간다. [동료의 대응과 중단 조건](ally-player.md#팀-핑과-자율-행동) · [Core 처리와 검증 범위](../../01_planning/00_ally_player/ally-ping-core-795.md)

미니맵은 누르는 시점의 `TeamPings.CanPlace`를 읽는다. Guest가 이탈하면 동료 표식은 지우고 Host는 같은 HUD에서 계속 핑을 찍는다. 표식을 놓을 수 없는 경우에만 Alt 입력을 일반 클릭으로 처리한다. 전술지도에서는 커서 기준 휠 확대·축소와 핑 입력을 분리한다.

Windows 개발 빌드의 Stage_1에서 로컬 Host·Client 두 프로세스로 세 화면 각각 양방향을 확인했다. 좌표 6건이 일치했고 입력 중 기본 공격은 0회였다. 검증 빌드에는 [PR #786](https://github.com/Team-HJD-21/unity-6-the-developer/pull/786)의 원격 플레이어 연결을 포함했다.

## 2026-11-13 전술 화면

`InitialStagePlayerHUD.prefab`의 기존 `StageTurretControlView`를 제거하고 `TacticalCommandController`로 연결했다. 아래 과거 기록의 일반 클릭 선택·상세 패널보다 이 절을 우선한다. 실제 검증 결과와 제한은 [전술 화면 구현 기록](../../01_planning/02_implementation-records/2026/11/2026-11-13-tactical-command-view.md)을 확인한다.

우클릭 이동·F·지도 설정·상태/점유 표시의 11-14 변경은 [후속 가독성 기록](../../01_planning/02_implementation-records/2026/11/2026-11-14-tactical-readability.md)에서 이번 실행 결과와 남은 인수를 구분한다.

- 필드에서 **M / 전술 버튼**으로 열고 M·Esc·닫기 버튼으로 복귀한다. 플레이어 중심에서 실제 점유 셀을 최대한 담는 배율로 시작한다. 맵 가장자리에서는 플레이어가 보이도록 중심을 보정하고 실제 카메라 사각형을 맵 안에 제한한다. 화면비보다 맵이 좁아지면 무광 여백과 임시 viewport로 분리해 맵 밖의 월드를 그리지 않는다.
- 카메라 경계는 Scene instance에 연결한 `CameraLeftTop`/`CameraRightBottom`을 우선한다. 참조가 없거나 좌표가 비정상 또는 역전되면 RegionGrid의 경계를 사용한다. 2026-11-27 기준 Stage_1에는 제작 마커 참조가 없어 실제 Play에서 220×170인 Grid 범위를 사용했다. 카메라 범위 설정은 지역 정의·점유·권한에 영향을 주지 않는다.
- 플레이어 이동·발사·스킬 준비를 막고, WASD/방향키·우클릭 드래그·마우스 가운데 드래그는 카메라 이동에 사용한다. 우클릭 드래그는 카메라를 이동하고 짧은 우클릭은 개인 목표를 지정한다. 협동 팀 핑은 Alt+좌클릭으로 필드·미니맵·전술지도에 찍고 양쪽 플레이어가 같은 월드 위치를 확인한다. 실제 viewport 픽셀 높이로 이동량을 환산한다. 휠은 확대·축소, Home은 플레이어 복귀다. 사람 동료가 없는 매치는 지도가 열린 동안 필드 시계를 정지한다. 인간 2인 협동은 계속 진행한다.
- 터렛을 선택하면 좌측 하단 도크에 HP·전력·사거리 내 적 수와 켜기/끄기·강화를 표시한다. Enter는 선택 터렛 토글, U는 강화창이다. 성공을 미리 표시하지 않고 기존 Host 명령 결과·확정 스냅샷을 따른다.
- 근처 터렛은 기존 거리 규칙으로 조작한다. 멀리 있는 개별 터렛은 Host의 **최신 점유 셀**에 있을 때만 허용한다. 사망·메뉴·전환 잠금·전력·냉각·잠금·강화 제약은 유지한다. CU 자동 활성화는 원격 허용에서 제외한다.
- CU 근처에서 자동 활성화와 다중 선택 버튼·Shift+클릭/Shift+드래그 후 선택 켜기/끄기를 표시한다. 다중 선택 도크에는 합산 체력·사용 전력·사거리 합집합 안의 적 수량을 집계한다. 일괄 변경은 개별 명령들의 모음이며 원자적 트랜잭션이 아니다. 각 결과를 기존 권한 처리기가 검증한다.
- 전체도는 전술 화면 안에만 있다. 클릭/드래그로 카메라를 옮기며 현재 시야 사각형·점유 셀·터렛·CU·플레이어·적을 표시한다. 우클릭 목표 지정은 필드 복귀 후 방향·거리를 표시하고 가까워지면 해제한다.
- 적 정보는 현재 같은 전장 Scene의 활성·생존 `EnemyHealth` 위치를 집계한다. 숨은 적을 제외하는 별도 탐지 규칙은 적용하지 않는다. 현재 전장에 생성되지 않은 적이나 스폰 계획을 추정하지 않는다.
- 일반 필드 클릭은 터렛 패널을 열지 않는다. 플레이어의 성공한 발사/근접 공격 뒤 2초가 지나야 Hover 정보가 보이고 다음 공격에 숨는다. 근접 **F**는 가까운 필드 터렛을 토글한다. 실제 구조 대상과 회수 가능한 플레이어 설치 포탑이 있으면 각각 기존 구조·회수를 우선하고 같은 F로 필드 토글을 실행하지 않는다. G 시험 배치는 폐기했다.

지도는 미니맵 아래 접힌 지도 아이콘이나 M 키로 연다. 미니맵을 숨기면 버튼은 우상단에 놓인다. `지도 설정`에서 사거리를 가동 중 전체/선택한 터렛만으로 전환하고 지형지물 표시를 바꾼다. 두 선택은 별도 PlayerPrefs 키로 저장한다. 사거리는 기본 가동 중 전체이며 선택한 비가동 터렛의 사거리도 미리 볼 수 있다. `IsActivated`와 `IsOperational`을 구분하고 냉각 중인 활성 터렛을 OFF로 표시하지 않는다.

`TacticalPresentationRules`는 가동·대기·잠금·냉각·전력 부족·파괴·조작 대기·미준비를 분리한다. 금색 선택 테두리와 별개로 전원/잠금/시계/전력/X/일시정지 형태를 그려 색만으로 구분하지 않는다. 선택 도크·필드 tooltip에도 같은 의미를 사용한다. 터렛 본체 SpriteRenderer의 색이나 알파는 변경하지 않는다.

지역은 확정 점유 셀, 해금된 점유 가능 셀, 실제 확보 진행이 남아 있는 셀, 잠긴 셀을 구분한다. 물과 이동이 불가능한 셀은 지형 자체가 보이도록 둔다. 지도와 전체도는 필드와 동일한 점유 외곽선에 더해 미점유 유효 지형의 점유 가능/잠김 경계를 표시한다. 점유 중은 사선 패턴과 실제 확보 시간 비율의 진행 링을 사용한다. **정적 확보 진행의 읽기 원본은 Host에 있다.** Client는 확정 점유·해금·터렛 상태를 기존 replica에서 읽는다.

필드의 잠금 경계와 점유 경계는 지도와 같은 `RegionBoundaryGeometry`의 월드 선분을 읽는다. 잠금은 금색 점선, 점유는 안쪽 녹색과 바깥쪽 적색 띠로 구별한다. `Core/FieldTerritory` Material은 플레이어에서 7월드 단위까지 지정된 투명도를 적용하고 17에서 완전히 감춘다. 사이 구간은 부드럽게 보간하며 실제 플레이어 시야가 더 좁으면 그 안에서 끝난다. 설정에서 변화 시 모드를 선택하면 점유 변화 연출을 표시한다. 확보 순간의 파동과 잔광은 별도의 짧은 반응이다.

지형 숨김 대상은 Scene의 `SceneryRenderers` 명시 참조다. Stage_1은 `Environment_Obj` TilemapRenderer 한 개만 연결한다. 전술 화면 동안 `forceRenderingOff`만 바꾸고 원래 값을 닫기/disable/파괴 때 복원한다. 물·지면·충돌·오브젝트 활성 상태·터렛/Player/Enemy renderer는 변경하지 않는다. Editor의 `BindActiveSceneScenery`는 실제 장식 대상이 있는 Scene에서만 실행하고 저장 diff를 확인한다.

내 위치·CU 찾기와 목표 해제는 전체도 헤더의 아이콘이다. 내 위치는 지도 본체에서 밝은 헬멧과 청록색 링으로 읽는다. 닫기·설정은 화면 오른쪽의 별도 48×40 열이다. 시설 도크·필드 터렛 카드·위협 카드는 체력 분할 게이지와 실제 감소 잔상을 사용한다. 필드 터렛 정보는 시야에 있는 터렛을 가리켰을 때 렌더링 외곽에 붙여 이름·레벨, 상태, 체력, 소비 전력을 표시한다. HUD 입력 판정에서 제외하며, 사격 대기와 근접 `F` 명령 경로를 유지한다. 화면 밖 시설 경보는 가장자리에서 방향을 가리키며, 같은 변의 HUD를 피해 옮긴다. 화면 안 제어장치 상태는 체력 카드와 월드 표시에서 읽는다. 실제 HP 감소만 아이콘·상태 배지에 0.42초 반응을 일으키며 카메라와 사거리 좌표는 유지된다.

`TacticalModeEffect`는 첫 전환 프레임의 Cover1 불투명 표면 아래에서 카메라를 교체한다. 진입은 짧은 Hold 후 중앙→외곽으로 지도 viewport만 공개하며, 바깥에는 이전 필드가 비치지 않는다. 종료는 외곽→중앙으로 지도를 덮은 뒤 카메라 복구/Hold/표면 소거다. WaveTimeScale 기본1.25로 EnterSeconds/ExitSeconds 파동 시간을 조정하고 5차 SmoothStep을 두 번 적용한다. 이미 지도 카메라를 소유한 재열기는 현재 Reveal에서 바로 이어가며 아직 공개 전의 닫기 취소는 불필요한 안쪽 파동을 생략한다. `ContentIsMap`은 전환의 카메라 handoff 상태이고, `IsOpen`은 입력 lease 전체 수명, `IsMapPresented`는 완료한 지도 UI 상태다. Controller의 CommitMapView가 ModeEffect.SetRevealViewport(Frame.Viewport)를 전달한다. 기존 HudPresentationVisibility·전환 Canvas800/유지-900·GraphicRaycaster와 즉시 정리를 유지한다. 상세 변경과 검수 경계는 [지도 파동 공개 기록](../../01_planning/02_implementation-records/2026/11/2026-11-15-tactical-wave-reveal.md)을 따른다.

`TerritoryFill`/`OverviewFill`은 확정 셀 상태의8배 샘플 mask와 `TacticalTerritory.mat`를 사용한다. 내부 셀 선은 없고 실제 점유 외곽선은 동일 월드 선분이다. 포인트/조작 권한은 여전히 원래 CapturedCells로 판정하며 feather를 점유로 읽지 않는다. 도크 위 `가까이에서 조작` 표시를 없앴다. 점유 완료 지역이면 플레이어 거리와 무관하게 지도에서 개별 조작하고, 미점유 지도 대상은 근접해도 잠김으로 표시하고 조작을 차단한다. Field F는 기존 해금·근접 규칙을 유지한다. Host가 허용하는 범위 안에서 지도 UI를 더 좁히며 Host의 권한을 확대하지 않는다.

필드 타이머 아래 `FieldStatusGroup`은 실제 Region/StaticRegionCaptureSnapshot과 플레이어 현재 셀로 `구역 확보 중`/`확보 일시 중단`/`확보 구역 이탈`/`미점유 지역`을 표시한다. 정적 미해금 구역은 `잠긴 구역`, 실제 적 압박은 누적0초여도 `적 우세 · 확보 중단`으로 구분한다. 진행 구역에서 실제로 나왔을 때 이탈 문구2.4초, 그 후 현재 영역 상태로 복귀한다. 진행 원본이 없으면 진행을 추정하지 않는다. FieldStatusContent만 상태 변경 때0.5초 확대/복귀하고 HUD 배율 root는 보존한다.

편집 원본은 `Assets/Prefabs/UI/Tactical/TacticalHud.prefab`, 설정은 `Assets/Resources/Core/TacticalHudStyle.asset`이다. 같은 `CombatHudStyle`의 패널·프레임·폰트를 사용한다. `TacticalHudSetup.Configure`는 명시적으로만 프리팹을 다시 작성하므로 수동 편집 후 무심코 실행하지 않는다. 런타임에는 작성된 UI를 복제하고 실제 점유 셀 텍스처/월드 표식만 갱신한다. 카메라와 AudioListener를 추가하지 않는다.

Stage Scene의 두 marker는 `TacticalHudSetup.BindActiveSceneCameraBounds`로 해당 HUD instance에 명시 연결하고 Scene diff를 확인한 뒤 저장한다. 참조를 prefab asset에 Scene 참조로 굽지 않는다. 이후 지형만 갱신하려면 `TacticalArtSetup.BakeOverviewTerrain`을 사용하며 전체 HUD/atlas를 다시 만들지 않는다.

Focus·이전 위치·전체도 이동과 zoom은 Smoothstep을 사용한다. `TacticalHudStyle.CameraMoveSeconds` 기본0.18초, `CameraZoomSeconds` 기본0.16초이며0이면 즉시 적용한다. 연속 이동/drag는 gesture 시작 때만 easing을 시작하고, 모서리 zoom-out의 재중앙화도 실제 현재 위치부터 보간한다. 실제 viewport는 보간 중에도 매 프레임 제한한다. 처음 열 때 framing과 닫을 때 플레이어 시점 복원은 즉시다.

멀어지면 Cannon/Missile 심볼과 적 무리·수량으로 읽는다. 진입/복귀 배율2.5/2.2의 히스테리시스와 짧은 알파 전환을 사용하고, 터렛은 작은 Game View에서도32 화면 픽셀을 유지한다. Player/CU는 기존 심볼을 재사용한다. 상세 이미지는 실제 게임 프리팹의 베이스/헤드 정지 상태를 렌더한 Sprite이며, 전체도 지형도 authored Stage_1을 bake한다. Scene/geometry가 다르면 지형 이미지를 숨긴다. `TacticalArtSetup`은 Edit Mode의 명시 제작 도구다. [생성·입고·검수 기록](../../94_art/tactical-ui-assets-2026-11-14.md)을 따른다.

전술 조작 파츠의 `CombatHudScaleBinding.MinimumScreenScale`는0.8이다. 800px 이상 창에서는16pt 정보가 최소12.8 화면 픽셀로 유지되며, 더 좁은 창에서는 폭에 비례해 줄어든다. 기존 전투 HUD 배율 설정은 유지한다. 적 수량 라벨은 도크·전체도·CU 명령·사건·표시 중인 Alert와 터렛 도상/상태/HP·Player/CU를 피한다. 가까운 빈 위치에도 놓을 수 없으면 수량 카드를 생략하고 실제 적 점은 유지한다.

`PlayerControlState.EnterTacticalView()`의 lease는 전술 이동/전투 제한만 소유한다. `CanIssueTurretCommands`는 이 제한만 제외하고 다른 입력·생존·Match·Presence 잠금을 검사한다. lease를 닫은 프레임의 클릭은 발사로 전달하지 않는다. 카메라는 Canvas 밖의 Scene marker와 `CameraManager.PushView` lease를 사용하며 `TrySetViewSize`/`TrySetViewViewport`는 현재 최상위 target 소유자만 갱신한다. 닫을 때 원래 플레이어 시점·배율·viewport로 즉시 복귀한다.

2026-11-12 기록: HUD v6와 공통 프레임 적용, Editor의 실제 Scene·단계별 입력·시각 확인 완료. [당시 검증 범위·한계](../../94_art/ui-validation-2026-11-12.md)에서 자동 검사와 직접 입력 관측을 구분한다.

2026-11-12: 상태창의 공격력·이동속도·치명률 행은 왼쪽 `+` 투자, 오른쪽 `-` 회수 순서로 배치한다. 두 버튼의 위치만 교환하고 기존 이벤트와 수치 계산은 유지한다.

2026-11-13: 필드 터렛 수리 안내는 포탑 SpriteRenderer의 중앙에 `GravityBold8 SDF` 픽셀 폰트로 `R` 한 글자만 표시한다. 배경·테두리는 숨기고 글자에는 검은 그림자를 적용한다. 수리·복구 진행률은 기존 게이지로 표시한다.

API 기준: main `8d08001a`의 PR #525 냉각·수동 조작 제한 계약이다.
PR #522 리뷰에 맞춰 HUD를 연결했다. 스크립트와 프리팹은
`InitialStagePlayerHUD`, UI 약어는 `UI`로 표기를 통일한다.

[문서 목차](../../README.md) · [터렛 API](../07_turrets/api-reference.md)

## 2026-11-12 HUD v6

현재 전투 표시 기준은 [공통 UI 규칙](../../94_art/common-ui-rules.md)이다. 아래 날짜별 기록의 기존 HP/XP·관리 버튼 배치보다 이 절이 우선한다. `Player Status Panel`과 터렛 조작창·스킬 트리는 기존 기능을 유지한다.

`StagePlayerVitalsView`가 같은 로컬 actor와 CU의 실제 값을 `CombatVitalsGroup`으로 전달한다. 왼쪽 무기 줄 위에서 플레이어 체력을 읽고, 우상단 미니맵 옆에서 CU 체력과 가용 전력을 읽는다. 카드가 보이는 동안 현재/최대 값을 표시한다. 각 그룹은 독립적으로 자동 숨김, 포인터 접근, 실제 값 변경, 핀 버튼으로 고정을 처리한다. 카드의 보이는 바탕에서는 월드 클릭을 차단하고 고정은 핀만 바꾼다. 소유자 대기·해제 또는 CU 데이터 부재 시 표시를 지운다. 실제 XP 획득은 월드 팝업으로 표시한다.

`CombatHudHeader`는 같은 씬의 실제 낮밤 시계와 현재 감속 효과를 표시한다. 점유율의 유효 분모가 없으면 점유 제목·수치·분리선을 숨기고 타이머와 배경을 중앙에 맞춘다. `SetConfirmedOccupancy(captured, eligible)`는 유효한 확정 분모/분자를 전달하는 접점이다. Header는 같은 actor·Match의 전술 지역 투영에서 `CapturedCellCount`와 `Definition.CapturableCellCount`를 읽는다. 전체 Grid 셀 수를 분모로 쓰지 않는다. 작은 양수는 소수 또는 `<0.1%`로 표시하며 Stage_1의 시작1/201은0.5%다. 보스 표시는 `CombatBossView.Bind(EnemyHealth, name)`의 실제 보스 소스가 있을 때만 사용한다. 일반 적을 보스로 지정하지 않으며 현재는 숨긴다.

`CombatHudDebugPanel`은 로컬 actor가 있고 Core 개인 Menu가 최상위일 때만 우측에 나타난다. `WeatherDebugHud.CanChangePhase`를 따르며 기존 `ResetTimerAndWeather`/`AdvanceDayNight`로 요청한다. 기존 관리 버튼의 표시만 숨긴다. 자동 활성화는 해당 Menu의 정확한 ID만 닫고 한 프레임 뒤 `InitialStagePlayerHUD.TryRequestAutoActivation()`을 호출한다. 생존·다른 입력 잠금·CU 거리·Host 명령 Port 검사는 원본 경로를 유지한다. `true`는 요청 제출을 뜻하며 Host 확정은 `AutoActivationFeedback` 이벤트로 별도 표시한다. 공유 월드를 정지하거나 다른 입력 lease를 해제하지 않는다.

씬/프리팹 GUID와 로컬 actor 주입 수명을 유지하며 자동 테스트와 직접 조작 검증을 구분한다. 제작 도구는 `HudV6AssetImport`/`HudV6PrefabSetup`, 실행 조정값은 `CombatHudStyle.asset`이다.

## 2026-11-10 플레이어 상태창

`InitialStagePlayerHUD.prefab`의 `Player Status Panel`은 처음에는 비활성화되어 있다. 루트의 `PlayerStatusPanel`이 I로 열기/닫기, ESC와 X 버튼으로 닫기를 처리한다. 배경·텍스트·게이지·버튼·보상 스크롤 행은 프리팹에 미리 배치하며 런타임에 생성하지 않는다. 화면 중앙의 네 구역 구성으로 기존 화면 가장자리 체력/경험치 HUD 위치는 유지한다.

싱글 매치에서 상태창이 열리면 전술지도와 같은 공용 필드 시간이 멈춘다. I, ESC, X 또는 HUD 해제로 상태창 전체가 닫히면 해당 정지 요청을 해제한다. 두 사람이 출격 중이면 개인 상태창을 연 상태에서도 필드가 진행된다. [필드 정지와 참가자 규칙](../02_match/match-field-pause-api.md)

- 왼쪽 위: `PlayerStatusCharacterPreview`가 현재 몸체·무기·앞손 Sprite를 제작된 세 Image에 복사한다. 몸체 pivot과 무기 상대 위치·레이어를 따라가며 카메라·RenderTexture·별도 Player 객체는 생성하지 않는다. 뒤에는 주변 패널과 구분되는 240×240 청회색 사각형 Image를 배치했다. 대시 상태도 표시한다.
- 왼쪽 아래에는 레벨/XP/HP, 플레이어 공통 공격력 배율·이동속도·치명타 확률, 남은 스킬 토큰을 표시한다. 패시브는 스킬 트리에서 강화한다. 이동속도는 성장과 현재 감속을 반영한다.
- 오른쪽 위: 좌우 화살표는 기존 `PlayerWeaponSelection.SelectAdjacentWeapon()`을 호출하여 **실제 장착 무기**를 순환한다. 기존 하단 슬롯의 Sprite를 무기 이미지에 재사용하고 탄창도 표시한다. 숫자키/휠 교체도 같은 표시를 갱신한다. 기존 선택 자격을 유지하므로 전투 입력이 제한되는 허브 등에서는 화살표를 비활성화한다. 교체로 탄약을 초기화하지 않는다.
- 오른쪽 아래의 레벨 보상은 2레벨부터 수령할 때 스킬 토큰 1개를 지급한다. 무기 토큰 지급 레벨에는 함께 표기한다. `보상받기`와 `모두 받기`는 기존 수령 원본을 사용한다.
- 무기 수치는 `PlayerAttack.TryGetCurrentWeaponStats(out PlayerWeaponStats)`로 실제 발사/스패너 설정을 조회한다. 피해량은 기본 스탯 배율을 적용한 탄환 한 발 또는 근접 타격 한 번 기준이며 치명타는 제외한다. 산탄 개수는 따로 표시한다. 공격 간격, 탄속, 최대 사거리, 재장전 시간을 함께 보여준다. 원거리 최대 사거리는 탄속×수명으로, 장애물 충돌 전의 이론값이다. 스패너는 근접 범위를 사용하고 탄속/재장전은 해당 없음으로 표시한다.
- 재장전 시간은 실제 재장전도 사용하는 `PlayerWeaponAmmo.GetReloadDuration()`에서, 탄속/수명은 `PlayerBullet.FlightSpeed/FlightLifetime`, 근접 수치는 `PlayerSpannerWeapon.AttackDamage/AttackRange/AttackInterval`에서 읽는다. UI에 별도 밸런스 수치를 저장하지 않는다.
- 스킬 해금 포인트·연구 토큰·인게임 재화는 값 `-`인 표시 자리다. 프로필 재화 조회·저장·보상 처리는 추가하지 않았다. 해당 `Currency Value` TMP를 Core와 추후 연결한다. 무기 강화는 추후 추가 문구만 표시한다.

옆의 `PlayerProgressionDebugPanel`은 에디터/개발 빌드에서만 활성화된다. `XP +10`, `XP +100`, `다음 레벨`, `투자 전체 회수` 버튼을 배치했다. 기존 XP/스탯 공개 API의 권한·필드 정지·중복 수령 검사를 우회하지 않는다. 투자 전체 회수는 경험치와 보상 수령 기록을 지우지 않는다. 일반 출시 빌드에서는 패널을 숨기고 작업 함수도 실행을 거부한다.

플레이어는 `StagePlayerVitalsView.Player`만 사용한다. 다른 Player를 검색해서 대체하지 않으며 로컬 actor 교체/해제·비활성화 시 패널을 닫고 참조를 갱신한다. Core 메뉴·생존 상태 등 기존 입력 잠금이 있으면 상태창을 열지 않고, 열린 패널도 닫는다. 텍스트 입력 중에는 I를 상태창 단축키로 처리하지 않는다.

`PlayerCombatHudSlideController`는 포탑 조작창 또는 상태창이 열리면 기존 하단 무기·탄약·대시 UI를 같은 애니메이션으로 아래에 접어 10px 가장자리만 남긴다. 둘 중 하나라도 열려 있으면 접힌 상태를 유지하고, 모두 닫혀야 제작 위치로 돌아온다. 접힌 무기 슬롯의 클릭 차단도 기존 처리를 사용한다.

전투 탄약은 `CombatPlayerIndicators`가 현재 `PlayerWeaponHud.Owner`의 `PlayerWeaponAmmo`를 읽어 표시한다. 무기 패널 오른쪽의 제작된 `AmmoRoot` 안에 있으며 Player 월드 좌표나 조준 방향으로 움직이지 않는다. 무기 부모의 배율과 접힘을 상속하므로 `CombatHudScaleBinding`에서 탄약을 별도로 다시 축소하지 않는다. 기본총과 스나이퍼는 현재 탄수와 최대 탄수를, 냉각총은 남은 비율을 표시한다. 재장전 중에는 수량 아래에 회전 화살표를 표시한다. 무기 패널 전체 배경이 UI raycast를 차단하며 필드 커서도 같은 패널 경계를 따른다.

기본총 강화탄 특성을 얻으면 탄약 숫자 아래 표시가 격발마다 한 칸씩 채워진다. 다음 격발이 강화탄이면 마지막 표시와 잔탄 숫자가 금색으로 바뀐다. 중간에 재장전하거나 무기를 교체해도 누적 격발 수를 유지한다. 재장전 화살표는 강화탄 표시 왼쪽에 놓는다.

감소 피드백은 `PlayerAttack.ShotFired`의 실제 성공 이벤트에만 연결한다. 수량이 짧게 밝아지며 작게 확대·복귀하고 탄약 영역에 작은 반동을 준다. `ShotFeedbackSeconds`는 Inspector에서 조정한다. 무기 변경으로 수량이 작아지거나 actor를 새로 연결해도 발사 효과를 만들지 않는다. actor 교체/비활성화 때 발사·무기 변경·XP 이벤트를 해제하며 현재 무기와 탄약의 원본 상태는 변경하지 않는다. XP는 계속 Player 주변 World Space 팝업이다.

### 스킬 트리

우주선 `UpgradeTable` 근처에서 F로 스킬 연구를 연다. I 상태창에는 능력치·무기 정보·레벨 보상을 표시한다.

**액티브 스킬** 탭은 기본 전투, 전술 배치, 궁극기 세 줄에 스킬 12종을 표시한다. 오른쪽에는 선택한 스킬의 선행 조건, 현재 효과, 강화 효과와 재사용 정보를 표시한다. 하단 네 칸에 배치한 스킬 중 Q/E로 사용할 두 개를 고른다. 줄 안의 순서는 추천 순서이며 실제 해금 조건은 [스킬 트리 API](player-skill-tree-api.md)를 따른다.

**패시브 강화** 탭은 기본총, 냉각총, 스나이퍼의 단계별 특성을 한 무기당 한 줄로 표시한다. 아래로 스크롤하면 전투·스킬 특성이 나온다. 오른쪽 기본 능력 강화 영역에는 공격력, 이동속도, 치명타 확률을 각각 최대 15레벨까지 합산해 표시한다. 나머지 패시브의 상한은 각각 5레벨이다. [전 씬 UI 디자인 기준](../../94_art/ui-asset-style-guide.md)

스킬 연구와 후보 칸은 같은 [스킬 트리 전용 스프라이트](../../../Assets/Resources/PlayerSkillTreeIcons.png)를 사용한다.

### 이전 스킬 회로 UI 틀 (2026-11-10 기록)

네 섹터 Image의 색을 `(0.065, 0.125, 0.16)`으로 올렸다. 기존보다 밝고 캐릭터 미리보기 사각형 `(0.1, 0.18, 0.23)`보다 어두워 각 영역을 구분한다. 무기 하단 안내와 레벨 보상 제목 사이 우측 `(530, 50)`에 `스킬 트리` 버튼을 프리팹으로 배치했다.

`PlayerSkillTreePanel`은 버튼 클릭 시 오른쪽 무기/보상 영역을 감추고 같은 자리의 스킬 회로 화면을 연다. 140×140 정사각형 8개와 직각 연결선·접점은 모두 Image/TMP 오브젝트다. 앞 네 칸에는 현재 Q/E 카탈로그 순서인 **시한폭탄 → 플레이어 터렛 → 방벽 투사기 → 유도 비콘**의 이름·기존 HUD 아이콘·설명을 표시한다. 이름과 설명은 `PlayerSkillDescriptions`, 아이콘과 표시 대상 `PlayerSkillId`는 제작된 카드 참조를 사용한다. 나머지 네 칸은 `추가 예정`이다. 이 순서는 임시이며 Dash는 별도 이동 능력이므로 이 목록에 포함하지 않는다.

높이 1840인 Content를 세로 ScrollRect/Scrollbar/RectMask2D로 위에서 아래까지 스크롤한다. 런타임에 노드·선·버튼을 만들지 않는다. 스킬 트리와 레벨 보상 목록의 Scrollbar Handle은 `sizeDelta = (0, 0)`으로 두어 Unity Scrollbar가 계산한 anchor 크기만 사용한다. 여기에 고정 높이를 더하면 맨 아래에서 손잡이가 트랙 밖으로 길게 튀어나온다.

`< 스테이터스` 버튼 또는 ESC는 스킬 트리만 닫고 원래 무기/보상 영역으로 복귀한다. 스킬 화면이 열린 상태의 I 또는 전체 상태창 X는 상태창 전체를 닫는다. 다시 스킬 화면을 열면 맨 위에서 시작한다. 트리가 열려 있는 동안에도 상위 상태창은 열려 있으므로 하단 무기/탄약/대시 UI의 접힘을 유지한다.

이번 스킬 트리 범위는 UI 표시/이동만이다. 표시용 스킬 ID는 연결했지만 선택·사용 가능 여부를 변경하지 않는다. 잠금 상태/Unlock 라벨/포인트 소비/레벨별 스킬 해금 보상/저장/RPC는 추가하지 않았다. 기존 Q/E 스킬 선택창과 동작도 변경하지 않았다. 포인트 수량과 잠금 해제 정책이 확정된 뒤 별도 연결한다. 포털 설치 스킬은 이번 UI에 포함하지 않으며 후속 작업이다.

### ESC 실행 순서와 Core 접점

`PlayerStatusPanel.Update`는 실행 순서 -300으로 `AppRoot.Update`(기본 0)보다 먼저 실행한다. 열린 상태창의 ESC만 `TeamHJD.Game.Presentation.UIEscapeInput.TryConsume()`으로 그 프레임에 소비한다. `AppScreenPresenter.Render`와 `GameInput.WasPressedThisFrame(Escape)`는 같은 소비 여부를 확인하므로 상태창을 닫는 ESC가 메뉴 열기/설치 취소/포탑 선택 해제까지 이어지지 않는다. 패널이 닫혀 있으면 소비하지 않으며 다음 ESC는 기존 Core 메뉴로 전달된다. Core가 Update에서 ESC를 처리하므로 이 검사를 LateUpdate로 옮기면 이미 메뉴가 열린 뒤가 된다.

이 변경의 Core 범위는 ESC 조회 연결과 소비 헬퍼뿐이다. 메뉴의 화면 수명·정지/입력 잠금 정책은 기존 경로를 사용한다. X 및 무기 화살표 클릭도 기존 `GameInput.TryConsumePrimaryPointerPress()`로 소비한다.

검증은 런타임/Editor 코드 컴파일과 프리팹 직렬화 참조·기존 HUD 보존 검사로 구분한다. `PlayerStatusPanelTests`에 I/ESC/X, 무기 교체와 탄창 유지, actor 교체, 기존 입력 잠금 보존 회귀 테스트를 추가했다. Unity 자동 테스트 실행 및 실제 Game View 조작·해상도별 외형 확인은 별도다.

## 2026-11-09 Player 성장 표시 추가

`InitialStagePlayerHUD.prefab`에 `PlayerExperienceView`와 레벨·XP 텍스트, 경험치 채움 오브젝트를 미리 배치했다. 기존 HP 아래 사다리꼴의 빈 영역을 XP 바로 사용한다. 기존 `StagePlayerVitalsView`에 바인딩된 로컬 Player의 `PlayerExperience`를 구독하며, actor 교체·UI 비활성화 시 구독을 해제한다. HP 프레임 스프라이트와 체력 계산은 유지한다. [성장 규칙·보상/저장 연결·검증 범위](player-experience-api.md).

## 10월 15일 CU·지역 표시 추가

`StageControlUnitView`를 기존 HUD 프리팹 우측 하단에 추가했다. 정적/동적 정책과 점령 셀 수를 `FieldTurretController.Regions`에서 읽는다. Dynamic은 지역 잠금이 없고 활성화로 점령한다는 안내를 표시한다. 터렛 선택창에도 동적 점령 안내를 표시한다.

살아 있는 Player가 CU와 interactionDistance(현재 10) 이내에 있고 조작 가능한 상태이면 자동 활성화 버튼을 사용할 수 있다. 버튼은 황재동의 `TryStartAutoActivation()`을 호출하며 진행 중/재실행 대기/전력·냉각 규칙을 새로 구현하지 않는다. 프리팹·실제 Scene Button.onClick 검사는 통과했다. 사람의 마우스 조작·해상도별 외형은 별도다.

현재 CU/터렛 입력은 로컬 경로이고 원격 Client 전송은 남아 있다. 로컬 actor는 이제 Core가 `ILocalPlayerActorConsumer`로 명시적으로 주입한다. [Core 연결 API](../01_core/core-sprint-region-and-request-api.md)를 함께 확인한다.

### 로컬 actor 주입과 종료

`PrepareLocalActor(matchId, playerId)`로 대기 상태를 만들고 생성/소유자가 확인한 뒤 `BindLocalActor(matchId, playerId, actor)`를 호출한다. actor에는 같은 PlayerId의 PlayerActorIdentity와 PlayerInfo가 있어야 한다. `UnbindLocalActor(matchId)`는 같은 Match만 해제한다. 대기/해제 중 다른 Player를 대신 선택하지 않으며 HUD 비활성/재활성은 주입 정보를 보존한다. UI가 actor를 파괴하지 않는다.

InitialStageCompositionRoot가 이 수명을 연결한다. standalone Feature Scene의 기존 검색은 호환 경로일 뿐이며 네트워크 조립부는 SDK 연결에서 확인한 PlayerId와 실제 로컬 actor를 주입한다. Client의 PlayerControlState는 IPlayerNetworkMatchBinding으로 공유 Match 단계를 받아 종료 후 입력을 차단한다. Client에 권한 MatchSession을 만들지 않는다. 현재 각 인스턴스의 자기 로컬 actor만 생성하며 별도 Windows Client Scene의 슬롯·종료/재시작을 확인했다. 원격 actor 생성·이동/공격 복제나 Client HUD 명령/시각 인수를 이 결과로 완료했다고 보지 않는다.

## 적용 위치와 편집 방법

`Assets/Scenes/Gameplay/Stage_1.unity`에서
`Assets/Prefabs/UI/InitialStagePlayerHUD.prefab`을 사용한다.
원본 Stage 1 씬과 프리팹 배치는 유지한다. #564에서는 `TurretInteractionUI`의 클릭 처리에도 동일한 UI 검사·클릭 소비 계약을 적용했다.

2026-10-27 #564: 포탑 선택 클릭은 LMB 공격에서 제외한다. 먼 포탑 또는 이미 선택한 포탑을 클릭해도 발사하지 않는다. UI·스킬 설치 중에는 포탑 선택을 처리하지 않으며, 기존 거리 안내와 조작 조건은 유지한다. [클릭 입력 분리 API](player-primary-input-api.md)

상태 UI, 터렛 창, 텍스트, 버튼과 화살표는 모두 프리팹에 미리 배치되어 있다.
런타임에 UI 오브젝트를 만들거나 이름으로 UI 참조를 찾지 않는다.
위치·크기·색상·폰트·스프라이트·앵커는 Prefab Mode에서 편집한다.
체력 칸의 위치·크기도 프리팹에 저장하며 코드에서 Layout을 끄거나 재배치하지 않는다.

```text
InitialStagePlayerHUD (Canvas)
├─ UIPlayerHp
│  ├─ PImg
│  ├─ PHpBar / AlignSet / Cell...
│  └─ PlayerHealthText
├─ UICUHp
├─ UICUPower
│  └─ PowerDetailsText
└─ TurretControlPanel
   ├─ NameText
   ├─ LevelControl
   │  ├─ LevelText
   │  ├─ UpButton / Arrow / Left Stroke, Right Stroke
   │  └─ DownButton / Arrow / Left Stroke, Right Stroke
   ├─ ActivationButton
   ├─ StatsText
   ├─ StatusText
   ├─ FeedbackText
   ├─ UpgradeRestrictionText
   └─ CloseButton
```

Canvas는 편집 중 숨기도록 프리팹에서 비활성화한다. 디자인을 미리 볼 때 Prefab Mode에서
Canvas를 잠시 켜고, 터렛 창은 해당 GameObject를 잠시 켠다. 미리 보기 후 초기 비활성 상태로
돌려둔다. 플레이 시 `InitialStagePlayerHUD.OnEnable`이 Canvas를 켜며 터렛 창은 선택 시에만
표시한다. CanvasScaler는 프리팹에서 1920×1080, 화면 비율 혼합 0.5로 설정한다.
현재 Scene의 EventSystem과 InputSystem UI 모듈을 사용한다.

## Inspector 연결

- Canvas의 `InitialStagePlayerHUD`: `vitalsView`, `turretView`, `levelCatalog`,
  `interactionDistance`(기본 10 Unity 단위).
- Canvas의 `StagePlayerVitalsView`: 체력 칸 Image 배열, 플레이어 체력 Text,
  CU 체력 Fill/Text, 전력 Fill/Percent/Details Text 및 체력 칸 색상.
- TurretControlPanel의 `StageTurretControlView`: 제목·레벨·수치·상태·결과·활성화 Text,
  Activate·Up·Down·Close Button, `upgradeView`, `upgradeRestrictionText`와 활성화 상태 색상.
- Arrow의 `StageLevelArrowGraphic`: 왼쪽·오른쪽 Stroke RectTransform과 위/아래 방향.
  두 Stroke는 프리팹에 배치된 기본 Image다.

Button의 Inspector OnClick에 요청 메서드를 중복 연결하지 않는다. View가 OnEnable에서
구독하고 OnDisable에서 해제한다. 필수 참조가 누락되면 조립 진입점이 오류를 남기고
해당 기능만 중단한다. `TryInitializeVitals`와 `TryInitializeTurretControls`가
각각 참조를 검사한다. 터렛 창·강화 참조·레벨 카탈로그가 빠져도 체력·전력 표시는
동작하며, 상태 View가 잘못 연결돼도 정상 연결된 터렛 조작은 동작한다.
둘 다 사용할 수 없으면 Canvas를 숨긴다. 오류 로그에는 누락된 필드 이름과
해당 컴포넌트가 포함되며, `OnValidate`에서도 편집 중 누락을 경고한다.
참조를 수정한 뒤 컴포넌트를 다시 활성화하면 초기화 검사를 다시 수행한다.

## 스크립트별 책임

파일 위치: `Assets/Scripts/UI/Turrets/`

| 스크립트 | 책임 / 호출 조건 |
| --- | --- |
| `InitialStagePlayerHUD` | Canvas·CanvasScaler·GraphicRaycaster 필수. 상태 표시와 터렛 조작을 개별 초기화하고 정상 기능만 갱신한다. 플레이어 참조는 View와 독립적으로 관리한다. 생성이 늦은 데이터는 0.5초마다 재탐색한다. |
| `StagePlayerVitalsView` | 상태 표시 MonoBehaviour. `BindPlayer`, `BindControlUnit`, `BindPower`로 이벤트를 연결하고 `Unbind`로 해제한다. 데이터 값이 바뀐 경우에만 체력 칸·전력 텍스트를 갱신한다. |
| `StageTurretSelection` | 클릭·빈 공간·Escape 입력, 씬 소속 터렛 ID 유지와 사거리 표시. `CanSelect`는 거리와 무관하게 같은 씬의 활성·등록 터렛을 허용한다. `CanInteractWith`는 조작 가능 거리까지 검사한다. `Resolve`로 교체된 인스턴스를 조회하고 `Clear`로 표시를 해제한다. UI 위 클릭은 제외한다. |
| `StageTurretControlView` | 프리팹의 Text/Button 참조를 보관하고 표시·버튼 상태·입력 이벤트만 담당한다. `Show`, `Hide`, `SetFeedback`을 제공한다. |
| `StageTurretPresenter` | 선택 변경 및 SnapshotChanged에 따른 갱신, 활성화·레벨·강화 API 호출과 결과 표시. 요청 시에도 거리와 조작 허용 조건을 검사한다. `Dispose`로 이벤트를 해제한다. |
| `StageTurretInteractionRules` | 표시와 클릭 직전 검증이 공유하는 활성화 조건. 레벨 변경은 CanModifyUpgrades와 대상 프리팹을 확인한다. |
| `StageTurretUIText` | 기존 터렛 API 결과를 영어 문구로 변환한다. |
| `StageLevelArrowGraphic` | 프리팹에 배치된 두 선의 회전으로 화살표 방향을 맞춘다. 오브젝트를 생성하지 않는다. |
| `StageUIReferenceValidation` | 필수 참조 조건으로부터 누락된 Inspector 필드 이름을 수집한다. 각 View의 `IsConfigured`와 `MissingReferences`가 같은 검사 기준을 사용한다. |

## 데이터와 동작

- 플레이어 체력 원본은 `PlayerInfo.curHp/maxHp`와 `onHpChange`다.
  같은 씬의 `PlayerActorIdentity.PlayerId`가 `local-player`인 활성 PlayerInfo를
  우선 연결한다. Identity 없는 기존 구성은 활성 PlayerInfo로 대체한다.
  대체 대상을 연결한 뒤에도 로컬 actor를 재탐색하며 생성되면 연결을 전환한다.
  UI 활성화 직후 연결 전에는 Waiting for player와 CU 체력 미연결 표시를 사용한다.
  null 대상을 다시 바인딩하는 경우에도 샘플 체력 값이 남지 않도록 갱신한다.
  다중 플레이어에서는 로컬 actor를 명시적으로 주입하는 연동이 추가로 필요하다.
- CU 체력은 `ControlUnitHealth.CurrentHealth/MaxHealth`와 `HealthChanged`를 사용한다.
  최초 연결은 Start 이후에 진행하여 다른 컴포넌트의 Awake 초기화를 기다린다.
- 전력은 `FieldTurretController.Budget`의 CurrentPower·MaximumPower·PendingRecovery를
  읽는다. 전력 계산은 기존 API가 소유하며 UI는 예약이나 반환 수치를 직접 변경하지 않는다.
  PowerChanged 이벤트와 0.1초 표시 갱신으로 알림 없이 바뀌는 반환 대기 값도 반영한다.
- 터렛 표시 갱신은 선택·상태·조작 권한 변경 또는 0.1초 표시 주기에 수행한다.
  냉각 시간은 주기적으로 갱신하고 상태 변경은 SnapshotChanged로 알림을 받는다.
- 일시정지, 플레이어 사망, `PlayerControlState.CanAct`가 false인 상태와
  UI 비활성화 중에는 선택·활성화·레벨 변경 요청을 막는다.
- UI를 비활성화하면 선택·사거리를 해제하고 창과 Canvas를 숨기며 이벤트를 해제한다.
  다시 켜면 Presenter와 데이터 연결을 복구한다.
- 활성화는 컨트롤러의 ID 기반 RequestActivation으로 요청한다.
  이 API는 다른 전력 공급자를 사용하는 터렛에 대한 요청도 거부한다.
  레벨 변경은 기존 컴포넌트 요청 API를 사용한다. 현재 Initial의 씬당 단일 컨트롤러
  구성을 대상으로 하며 다중 컨트롤러의 전체 명령 계약은 별도 연동 대상이다.
- 레벨 변경 후 InstanceId로 새 터렛을 조회해 선택·사거리를 유지한다.
- API의 `일시 중단`을 무조건 과열로 해석하지 않는다.
  현재 상태와 마지막 요청 결과를 분리하며, 다른 터렛을 선택하면 이전 결과를 지운다.
- UI 문구·Stage 1 스프라이트·NEXON 폰트·중앙 Activate/Deactivate 버튼·Level 옆 화살표는
  기존 외형을 유지한다. 네트워크 테스트 패널과의 겹침 정리는 후속 작업이다.
- 플레이어는 잠금 상태를 조회만 한다. 구역 해금은 Core의 게임 규칙이 관리하며
  플레이어 UI에는 자물쇠 버튼이나 `SetLocked` 명령이 없다.
- ON은 잠금·파괴·냉각·자동 활성화 진행 중에 차단한다. 켜진 터렛의 OFF는
  과열 냉각 중에도 가능하나 자동 활성화 진행 중에는 차단한다.
  상태 표시에는 비활성 이유와 `CoolingDownRemaining`을 사용한다. 비활성 버튼을
  클릭해야만 이유가 표시되는 방식이 아니다.
  자동 활성화와 냉각이 동시에 진행되면 상태·강화 안내에 두 조건을 함께 표시한다.
  예: `Automatic activation - manual controls disabled | Cooling 3.2s`.
  냉각이 끝나면 냉각 문구만 사라지고, 자동 활성화가 진행 중이면 수동 조작 제한은 유지한다.
- 프리팹 승급·강등은 `CanModifyUpgrades`를 기준으로 허용한다.
- 터렛 클릭·선택에는 플레이어와의 거리 제한이 없다. 클릭한 위치에 겹치는 Collider2D의
  부모 터렛 중 같은 씬의 활성·등록 터렛을 선택한다. 빈 공간·Escape·Close로 선택을 해제한다.
- 플레이어와 터렛 중심 사이의 XY 거리가 `interactionDistance`(기본 10)보다 멀면
  선택·사거리·창을 유지하며 기존 Canvas의 피드백 줄에 `Move closer to control this turret.`를 표시한다.
  마지막 API 요청 결과가 있으면 접근 안내와 함께 유지하며, 현재 상태·냉각 안내도 별도로 유지한다.
  활성화·비활성화·레벨·강화 버튼을 비활성화하고, 요청 직전에도 같은 거리 조건을 재검사한다.
  범위 안으로 접근하면 다시 클릭하지 않아도 거리 안내가 사라지고 기존 API 조건에 따라
  버튼이 활성화된다. 멀어지면 창을 유지한 채 다시 조작을 차단한다. Z 좌표는 거리 계산에서 제외한다.

## 기존 시작 설정

앞선 UI 기능 커밋에서 Initial 씬은 최대 전력 100, 배치 터렛은 비활성 상태로
설정되었다. 초기 작동 터렛이 없으므로 전선·영역은 이후 터렛을 켠 배치에 따라 갱신된다.
이번 리뷰 대응에서 이 Scene 시작 설정은 변경하지 않는다. 터렛 API는
main에 병합된 PR #525의 냉각·조작 제한 변경을 사용한다.

## 확인 순서

1. InitialStagePlayerHUD 프리팹의 두 View 컴포넌트와 모든 Inspector 참조를 확인한다.
2. 플레이 시 체력·전력 표시, 터렛 클릭과 사거리 표시를 확인한다.
3. Activate/Deactivate 후 냉각 완료를 기다리고 LV1→LV2→LV3→LV2→LV1 변경과 동일 ID 선택 유지를 확인한다.
4. 빈 공간·Escape·Close, 잠금·파괴·전력 부족 처리를 확인한다.
5. 플레이어 사망·입력 차단·일시정지에서 버튼 요청이 막히는지 확인한다.
6. UI 루트 컴포넌트 비활성화·재활성화 후 표시·사거리·이벤트 중복 여부를 확인한다.
7. Prefab Mode에서 위치·폰트 등을 변경할 수 있고 실행 코드가 이를 덮어쓰지 않는지 확인한다.
8. Scene의 UI 인스턴스에 체력 칸 너비·위치 Override가 남아 프리팹의 배치를 덮어쓰지
   않는지 확인한다. 체력 바가 사라지는 원인이었던 예전 체력 칸 Override는 제거했다.
9. 자물쇠 조작이 없는지 확인하고, Core가 잠근 터렛의 Activate와 강화가 제한되는지 확인한다.
10. 켜진 터렛과 냉각 중 터렛의 레벨·강화 버튼이 비활성인지, 냉각 종료 시 별도 클릭 없이
    다시 활성화되는지 확인한다. 과열 중 OFF는 가능해야 한다.
11. 전술지도의 레벨 패널에 승급·강등 버튼만 보이는지 확인하고 프리팹 교체 후에도 캠페인 연구가 반영되는지 확인한다.
12. 기본 거리 10 밖의 터렛을 클릭하면 창·사거리·접근 안내가 표시되고 조작 버튼은 비활성인지 확인한다.
    선택을 유지한 채 범위 안으로 접근하면 안내가 사라지고 조작 가능 상태로 바뀌는지,
    다시 멀어지면 창은 유지되고 버튼만 차단되는지 확인한다. 잠금·냉각 등 기존 제한은 계속 적용돼야 한다.
13. 자동 활성화 진행 중 모든 수동 변경 버튼과 직접 요청이 차단되는지 확인한다.
    동시에 냉각 중이면 상태·강화 안내에 남은 시간이 함께 표시되고, 냉각 종료 후에도
    자동 활성화가 끝나기 전까지 조작 제한 안내가 유지되는지 확인한다.
14. 레벨 카탈로그 또는 터렛 버튼 참조를 임시로 제거하고 실행한다. 누락 필드 오류가
    표시되며 터렛 창만 중단되고 체력·전력 표시가 계속 갱신되는지 확인한다.
15. 상태 View 참조를 임시로 제거해도 터렛 조작이 독립적으로 초기화되는지 확인한다.
    참조 복구 후 컴포넌트 재활성화 시 정상 초기화되고 이벤트가 중복되지 않는지 확인한다.

## 2026-11-13 플레이어 피격 화면

`PlayerInfo.ApplyDamage`가 실제로 줄인 체력만 `Damaged(int appliedDamage)`로 알립니다. 회복, 체력 표시 갱신, 초기 바인딩과 체크포인트 복원은 피격 이벤트를 발생시키지 않습니다. 치명타도 사망 통지 전에 한 번 전달하며, 피해 권한·일시정지 등 기존 피해 거부 조건을 유지합니다.

`InitialStagePlayerHUD.prefab`의 `PlayerHitFeedback`은 `StagePlayerVitalsView.Player`에 연결된 로컬 actor만 구독합니다. actor 교체·HUD 비활성화 때 구독과 연출을 정리합니다. `PlayerDamageVignette`는 프리팹에 배치된 전체 화면 Graphic으로, 중앙을 비우고 가장자리만 붉게 표시합니다. 전용 Canvas의 sorting order는 -1로 HUD 아래에 표시합니다. 상위 HUD의 시작 연출에 가려지지 않게 CanvasGroup의 `ignoreParentGroups`를 켜고 Graphic의 `maskable`을 끕니다. Raycast와 CanvasGroup 입력 차단은 꺼져 있습니다. 별도 텍스처나 실행 중 UI 오브젝트 생성은 사용하지 않습니다.

Inspector에서 기본 붉은 효과 시간 0.45초, 최대 알파 0.65, 흔들림 시간 0.2초, 거리 0.14를 조절합니다. 피해 비율에 따라 강도를 조절하고 연속 피격은 합산 대신 시간을 다시 시작합니다. 감쇠하는 고정 진동을 사용해 랜덤 스트림을 소비하지 않습니다. `CameraManager.OutputChanged`를 따라 출력 카메라만 흔들고 렌더 콜백 종료에 기존 위치를 복구합니다. 추적·컷씬이 쓰는 카메라 위치에 변위를 누적하지 않습니다. 연출 시간은 unscaled time으로 진행합니다.

로컬 actor의 정밀 저격 발사는 같은 렌더 경로에 사격 반대 방향의 짧은 반동을 더합니다. 화면의 붉은 효과는 피격에만 적용합니다.

`PlayerHitFeedbackTests`는 실제 피해/회복/거부 구분, 사망 직전 이벤트, actor 해제, 카메라 위치 복구와 UI 입력 통과를 검사합니다. `PlayerAssassinAttackRuntimeTests`의 HUD 검사는 Play Mode에서 실제 카메라 렌더 결과의 붉은 가장자리·투명 중앙·효과 소멸을 확인합니다. 원격 Player 체력 복제 경로는 이번 변경에 추가하지 않았으며 Host/Client 피격 전달은 별도 검증이 필요합니다.

## 이후 갱신 기준

### Core 명령 연결 시 유의점 (2026-10-15)

`PlayerControlState`는 `IPlayerInteractionActor`로 현재 actor의 XY·생존·CanAct를 제공한다. Host의 명령 검증은 이 Port를 실제 서버 actor에 연결해 사용한다. 원격 Client의 좌표/생존 payload를 그 대신 넣지 않는다. Player/UI의 서버 actor 생성/복제 경로에서 `InitialStageNetworkBinding.RegisterAuthorityPlayerActor(matchId, playerId, actor)`를 호출하고 반환 lease를 교체/Despawn에 해제한다. 현재 각 인스턴스에는 자기 로컬 actor만 생성되므로 이 API가 존재한다고 상대 이동 복제가 완료된 것은 아니다.

공용 터렛 ON/OFF·CU 자동 활성화·승급·강화/강등은 모든 참가자가 요청하고 Host가 검증하도록 확정했다. Core `TurretCommands` requester와 실제 FieldTurret 명령 서비스는 Scene의 Match 시작/종료에 자동 조립한다. 기존 HUD 버튼은 `ITurretCommandConsumer`로 requester와 표시 source를 주입받아 사용한다. Client의 초기 로컬 FieldTurret 값을 서버 확정 상태로 표시하지 않는다.

### 현재 HUD 입력/표시 흐름

1. Scene이 로컬 actor를 주입한 뒤 `BindTurretCommands(matchId, playerId, requester, presentation)`를 호출한다. 같은 Port 재주입은 구독·대기 요청을 유지하고, 다른 Port로 교체하려면 먼저 명시적으로 해제한다.
2. `StageTurretPresenter`는 `TurretPresentationFrame`의 논리 ID/정의/활성/강화/냉각 상태로 버튼과 의도를 구성한다. Client에 원래 배치된 터렛의 초기 상태로 ON/OFF를 판단하지 않는다.
3. `StageTurretCommandBinding`이 GUID를 만들어 요청하고 해당 대상의 추가 입력을 잠근다. 서버 결과와 그 순번을 반영한 표시 Frame을 모두 받은 뒤 입력을 다시 연다. ExecutionFailed도 일부 부작용이 있을 수 있어 최신 상태를 기다린다. 거부는 즉시 표시한다.
4. HUD 잠시 숨김/재활성화는 대기 추적을 보존하며, Presenter/View 이벤트를 한 번씩 다시 연결한다. Match 해제·실제 파괴는 요청/표시 구독을 정리한다. 다른 Match의 결과나 해제는 현재 UI에 적용하지 않는다.

`TrySelectTurret(entityId)`는 튜토리얼 등 명시적 선택에도 기존 Scene/거리 조건을 적용한다. `RetryPendingTurretCommand(entityId)`는 같은 GUID를 재전송하며 CU는 빈 ID로 지정한다. View/프리팹을 코드로 재생성하지 않는다.

Host는 FieldTurret 원본을 최대 0.1초 주기로 조회해 표시 복사본을 만든다. 전력·CU·자동 작업·레벨/강화·냉각을 포함하며, 내용이 같으면 새 revision을 만들지 않는다. **Host 표시·Client replica·실제 Frame 전송을 구현했다.** App이 접속 전송을 소유하고 Match별 replication이 source/replica를 연결한다. Client는 수신 전 대기 표시한다. 원격 FieldTurret 실제 생성/레벨 외형/공격 복제는 이 표시 복사본이 대신하지 않으며, Client의 오래된 로컬 사거리 원도 표시하지 않는다. 실제 UTP/Scene과 Windows 두 프로세스의 전체 Frame 해시 검사는 통과했다. 후자는 Host interaction actor만 개발 fixture이며 Player/UI의 원격 Player 복제를 검증하지 않는다. 실제 원격 actor 연계와 PL 시각 인수는 [인계 안내](../../99_archive/planning-links/2026-10-15-core-sprint-review-handoff.md)를 따른다.

CU의 점령 수치는 모드뿐 아니라 표시 Frame의 RegionGridId/RegionRevision이 현재 지역 Snapshot과 일치할 때만 결합한다. 독립 채널이 서로 다른 시점의 상태를 전달하면 대기 안내를 표시한다.

실제 HUD 버튼의 ON/OFF·승급/강등·강화·CU·입력 잠금·재활성화, 응답/표시 도착 순서·부분 실패·멱등 주입·구독 해제 검사를 통과했다. 검사 파일/횟수는 [배치 기록](../../99_archive/2026-11-05/planning/2026-10-15-core-sprint-implementation.md#hud-정식-명령표시-투영-연결)을 따른다. 자동 Button 호출 검사이며 사람의 마우스/해상도별 시각 인수를 대신하지 않는다.

플레이어 연동 스크립트를 추가·수정하면 같은 변경에서 책임·호출 조건·연동 API를
갱신한다. CU 자동 활성화 시작 버튼은 현재 정식 명령 경계에 연결돼 있으며 최종 UI 연출/제품 밸런스 확정은 이번 기반 작업과 구분한다.
HUD 요소를 각각 별도 프리팹으로 관리하는 구성은 리뷰의 후속 제안이며,
현재는 상태 View·터렛 View의 책임과 초기화를 분리한 단일 HUD 프리팹을 사용한다.


2026-11-15: `TacticalCommandController.IsHudEntryComplete`는 연결된 `CombatHudIntro.Completed`를 읽는다. 첫 전장 문구·소거·HUD 스캔 완료 전에는 지도 버튼을 숨기고 M 입력과 직접 `Open()` 호출도 거부한다. 전투 이동/공격의 공용 입력 lease를 추가하지 않는다. 자세한 검수는 [진입 차단·종료 반전 기록](../../01_planning/02_implementation-records/2026/11/2026-11-15-tactical-entry-exit.md)을 따른다.


## 확정 점유의 표시 전환

`TacticalCommandController.TerritoryFeedback`는 기존 지역 Source.Changed를 구독하여 상단/지도에는 최신 Snapshot을 즉시 제공하고 바닥만 `TerritoryExpansionState`로 전환한다. 실제 완료 식별은 Snapshot.Revision이 아닌 Change.Revision이며 StaticSecured의 SecuredRegionIds만 기존 Alert의 `점유 완료` 근거로 사용한다. `GameAlerts.TryShowIfIdle`로 현재 알림을 밀어내거나 큐 뒤에 오래된 성공을 쌓지 않는다.

FieldTerritoryRenderer의 기존 Territory 정렬·공통 RegionBoundaryGeometry는 유지한다. TacticalHudStyle에서 Sweep0.65/Glow0.12/Settle0.28, Loss0.16, Merge0.18, ToastFresh1초와 기존 색에 가까운 CaptureGlow를 조정한다. Baseline/첫 구독/Grid 교체는 즉시 정착하며 Actor/Source 해제 시 구독과 성공 대기를 정리한다. 지도·전환 중에도 타임라인을 소비하며 논리 Grid와 스폰 제외를 애니메이션으로 지연하지 않는다. [구현·검증 경계](../../01_planning/02_implementation-records/2026/11/2026-11-15-territory-expansion-ui.md)를 따른다. 현재는 독립 관리형17개 검사 통과이며 통합 Editor/Play/GPU 검수는 담당 세션 대기다.

## 2026-11-15 텍스트 가독성

`AppPanelView.MinimumScreenScale`(0.8)과 `ScreenPadding`(24)은 메뉴·설정·결과·안전장치의 작은 창 가독성을 조절한다. `RefreshReadableScale`은 실제 root Canvas viewport에 패널을 맞추며 기존 패널 크기·안내 접힘·입력·Fade 수명을 유지한다.

`CombatHudScaleBinding.Element.MinimumScreenScale`은 특정 툴팁만 별도 화면 최소 크기를 지정한다. 기존 `MinimumScale`은 HUD 단위 하한이다. 실제 Canvas와 부모 파츠 배율을 함께 계산하며 해상도 변경과 HUD 설정 변경 때 재적용한다. 선택 설명0.8, 상세 스킬 설명·무기 이름0.75이며 전투 도크 전체를 확대하지 않는다. `PlayerSkillTooltipView`는 확대 크기로 위치를 제한하고 `CombatWeaponStack`은 이름 카드의 실제 경계를 화면8px 안에 유지한다.

명시 제작 메뉴 `Tools/TeamHJD/The Developer/Common UI/Apply text readability`는 확인된 텍스트 영역과 공용 Alert 재질·TMP 한글 줄바꿈 설정만 보정한다. Scene·원본 폰트·Main 배경/로고·다른 제작물을 저장하지 않는다. `CommonUiPrefabSetup`/`HudV6PrefabSetup`/`HudAmmoDockSetup`/`UiProductPolishSetup.ApplyLoading`의 관련 생성값도 반영했다. [검증 기록](../../01_planning/02_implementation-records/2026/11/2026-11-15-ui-readability-polish.md)을 참고한다.

## 보스전 표시 요청 (2026-11-15)

`StageBossBattlePresentation`은 Core의 `IStageBossBattlePresentation`을 구현한다. 기존 입장 Preview와 HUD 스캔, FieldEntryAnnouncement, CombatBossView 및 CameraManager를 재사용한다. 일반 HUD/Preview의 로컬·씬·입력 조건을 완화하지 않고 명시적인 배틀 API에서만 additive actor와 보스를 연결한다. Core는 시간·입력과 Scene/스폰을 소유하며, 승리 문구5초와 확대는 Fade 뒤 `ResetBattle`까지 유지한다. [연결 순서·수명·검증 경계](../../01_planning/02_implementation-records/2026/11/2026-11-15-boss-battle-presentation.md)를 따른다.

## 시작 우주선의 I 상태창 (2026-11-15)

`PlayerHubStatusBinding`은 `IHubPlayerBinding.BindHub`로 명시적으로 받은 로컬 Player에 `PlayerHubStatusHUD.prefab`을 연결한다. 임의로 다른 Scene의 플레이어를 검색하지 않는다. 허브는 필드와 같은 기본 `local-player`의 개인 성장 저장을 읽지만 UI 소유자는 명시적으로 주입한 actor만 따른다. I로 상태창을 열고 Esc로 닫는다. 우주선 무기고·개인 메뉴 등 다른 입력 lease가 있으면 열지 않는다.

허브 HUD는 공통 상태창을 재사용하며 전투 HUD·전술지도·필드 등장 효과를 실행하지 않는다. 허브 해제·Player 비활성화·파괴는 창을 닫고 해당 HUD를 제거한다. 재활성화는 아직 허브에 바인딩된 동안만 다시 연결한다. 이 UI 바인딩은 Match 권한을 만들거나 바꾸지 않는다.

첫 허브에 활성 EventSystem이 없으면 HUD 아래에 `EventSystem`과 `InputSystemUIInputModule`을 만든다. 이전 메뉴의 시스템이 바인딩 뒤 사라지는 경우도 Update에서 보충한다. 기존 시스템이 있으면 그대로 재사용하고, 자신이 만든 시스템만 허브 해제/비활성화 때 정리한다. I 창을 닫을 때는 시스템을 유지해 무기고 등 다른 허브 UI가 이어서 사용할 수 있게 한다. 버튼 처리에는 실제 UI 입력 모듈과 GraphicRaycaster를 사용하며 `Button.onClick.Invoke()`로 입력 실패를 우회하지 않는다.

필드의 공통 상태창에도 독립 Canvas(정렬 45)와 CanvasGroup의 ignoreParentGroups를 제작했다. 전투 HUD 등장 효과는 우주선에서 정지/숨김을 유지하지만 I 창은 그 스캔 마스크·그룹 알파의 영향을 받지 않는다. 따라서 첫 필드 진입 전과 필드에서 우주선 방문 중의 상태창을 구분해 처리한다.

검증: 상태창 묶음 11개 중 기존 8개가 먼저 통과했다. 창 활성화 후 Canvas 분리와 입력 fixture를 보완한 뒤 시작 허브 I/Esc, 귀환 우주선, 기존 I/Esc 재검사 각 1개가 통과했다. 전체 묶음 재실행 결과로 합산하지 않는다. 공통 상태창의 TMP 최초 SubMesh 생성은 중복 창 생성으로 계산하지 않도록 첫 활성화 후 오브젝트 수를 비교한다. 실제 Startup 메뉴부터 사람의 조작 인수·멀티플레이·빌드는 별도다.

첫 허브 버튼 입력 추가 검증: EventSystem 부재를 회귀 검사로 재현했다. 수정 뒤 상태창 묶음 13개 중 기존 검사와 입력 시스템 재사용·복구 검사 12개가 통과했다. 나머지 포인터 검사는 UI 첫 렌더 전에 클릭하던 fixture를 보완한 뒤 단독 재실행하여 통과했다. 실제 입력 모듈과 GraphicRaycaster를 거쳐 스킬 해금·강화·후보 배치·뒤로·닫기를 확인했다. 별도로 실제 Startup→첫 우주선 경로에서 저장된 레벨 28 상태로 창 열기와 스킬 화면·뒤로·닫기 포인터 입력을 확인했다. 자동 입력을 이용한 Unity 실행 확인이며 사람의 수동 인수·멀티플레이·빌드는 수행하지 않았다.

### 협동 위치 공유

전술지도에서 휠을 클릭하면 지도 좌표를 팀에 공유한다. 우클릭의 개인 목표와 독립적이다. `MatchTeamPings`는 현재 준비 세대와 연결된 참가자를 Host에서 확인하고, 지도 범위 안의 좌표만 같은 Match 참가자에게 반영한다. 참가자 한 명당 1초 간격, 최근 위치를 7초 표시한다. 나간 참가자의 표식은 지우며, Match 종료 시 메시지 구독도 해제한다. 필드 가장자리, 미니맵, 전술지도는 이 확정 위치를 읽는다.
