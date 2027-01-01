# 플레이어 터렛 슬롯·피격·수리

스패너 수리와 커서 호버는 `PlayerInstallationHealthHUD.prefab`의 배경, 청록색 바, 숫자 레이아웃과 크기를 공유한다. 수리 카드는 마지막 성공 타격부터 필드 시간 1.5초 동안 포탑 본체 윗변에서 UI 기준 12단위 위에 가로 중앙을 맞춰 표시한다. 체력이 남은 포탑은 `현재 HP / 최대 HP`를 보여준다. 파괴된 필드 포탑은 `PlayerTurretRestoreProgress`의 누적 비율을 `복구 6%` 같은 문구와 바에 표시하고, 복구 완료 후에는 `복구 100%`를 같은 시간 동안 보여준다.

## 이전 수리 체력바 양끝 마감·불꽃 가시성 (2026-11-27)

- 체력바의 기존 왼쪽→오른쪽 채움은 유지한다. `PlayerInstallationHealthHUD.prefab`의 트랙 양끝에 흰색 2×12 UI 기준 마감을 제작하고 `PlayerInstallationHealthView`가 수리 표시 중에만 켠다. 기존 호버 카드로 돌아가면 양끝 마감을 숨기며 포인터 입력을 받지 않는다.
- `SpannerRepairImpact.prefab`의 기존 금속 불꽃을 유지하면서 수명을 0.08~0.18초에서 0.18~0.30초로, 시작 크기를 0.045~0.08에서 0.09~0.14로 늘렸다. 방출은 12개에서 18개, 초기 속도는 2.5~5에서 1.8~3.2로 조정해 접촉점 근처에서 더 오래 보이게 했다.
- 불꽃은 현재 타격 자세의 스패너 머리 좌표에 표시한다. 몸체/포신 콜라이더가 겹칠 때 접촉점이 손잡이 쪽에 잡혀 불꽃이 어긋나던 표시를 보완했다. 정렬은 수리 불꽃 프리팹의 Particle System Renderer에서 Sorting Layer `Entities`, Order in Layer `3`으로 설정한다. 상시 포탑 상태 표시와 표시 토글은 다시 추가하지 않는다.

검증: Unity 6000.3.23f1 최종 컴파일 오류 0건. `PlayerContinuousAimTests` 56/56(네 방향의 표시 머리 좌표·불꽃 정렬 포함), `PlayerProgressionInstallationRuntimeTests` 8/8(양끝 마감의 수리/호버 전환 포함), 머리 위치 보완 후 실제 필드 포탑 기본공격 수리 검사 1/1이 통과했다. 위치 보완 전 포탑 슬롯 검사 12/12도 통과했다. 실제 Player·필드 포탑 프리팹의 타격 장면에서 0.06초/0.14초 불꽃과 마감 체력바를 렌더링해 직접 확인했다. 도중 Play 전환으로 실행기 중단과 실제 마우스가 테스트용 입력을 덮어쓴 재실행 실패가 각각 있었으며, 정지/입력 격리 후 위 검사를 완료했다. 임시 렌더·입력 격리 코드는 제거하고 기존 검사 코드는 보존했다. 프리팹 fileID/참조와 무관한 미커밋 파일 보존을 확인했다. 실제 Stage 수동 조작·다중 프로세스 멀티플레이·빌드는 별도 확인이다.

표시 경로는 `PlayerSpannerWeapon.Update` → `PlayerInstallationHealthHud.ShowRepairTarget` → `PlayerInstallationHealthView.ShowRepair` 또는 `ShowRestoration`이다. 필드 포탑의 고정 `Base` Sprite와 플레이어 포탑의 루트 Sprite를 기준으로 삼아 포신이 돌아도 카드 위치가 유지된다. 수리 표시가 끝난 뒤에는 커서로 가리킨 설치물의 체력 카드가 뜬다. 메뉴 입력 잠금·우주선·플레이어 사망/비활성화에서는 표시를 숨긴다. 수리 수치·공격 간격·거리·권한은 기존 타격 수리 API가 결정한다.

검증(2026-11-26): Unity 6000.3.23f1 배치 컴파일과 `PlayerTurretRepairTests` 28개·`PlayerTurretSlotRuntimeTests` 12개·`PlayerProgressionInstallationRuntimeTests` 8개, 총 48/48 통과. 실제 기본공격 입력을 통한 필드/플레이어 포탑 회복과 불꽃·체력바, 고정 본체 중심·흰색/숫자 숨김·체력 비율 갱신·표시 만료·호버 스타일 복원·입력 잠금을 확인했다. 접근 검사는 포신 4방향마다 포탑 주위 8방향을 순회하며, 기존 미세 이동·벽 차단·사거리 이탈·Match/Epoch·권한 검사를 포함한다. 타격 수리 판정 코드는 기존 API를 유지했다. 실제 Stage에서 바의 크기·겹침·시인성을 사람이 보는 검사와 Host/Client 통신·빌드는 미검증이다.

사용자가 나중에 Unity에서 확인할 항목(스패너 타격 수리):

1. 체력이 줄어든 필드 포탑과 플레이어 포탑을 스패너 기본공격으로 때린다. 포탑 본체 위에 커서 체력 카드와 같은 크기의 카드가 뜨고 타격 지점에 불꽃이 보이는지 확인한다. 파괴된 필드 포탑에서는 복구율과 완료 수치를 확인한다.
2. 포탑 주변 여러 방향에서 포신이 회전하거나 플레이어가 조금 밀려도 실제 타격이 닿으면 수리되는지 확인한다. 범위를 완전히 벗어나거나 벽 뒤에서는 수리되지 않아야 한다.
3. 커서를 포탑에서 뗀 상태에서 마지막 타격 뒤 약 1.5초 후 카드가 사라지는지 확인한다. 수리 중 메뉴를 열었을 때 표시가 숨는지도 확인한다.

2026-11-17: 스패너 무기고 강화는 타격 수리량도 단계당 원본 대비 15% 증가시킨다(기본 6% / 6.9% / 7.8%). 수리 성공 후 커서 위치와 무관하게 대상 체력바가 1.5초 표시되며, 수리 불꽃은 회전 포신의 최신 정렬보다 앞으로 유지한다.

2026-11-14 작업 기준. 플레이어 보조 터렛은 전력을 사용하지 않으며 필드 터렛의 전력·승급 Registry에는 등록하지 않는다.

## 주요 실행 경로

- `PlayerSkillController.TryUse(PlayerTurret)` → `PlayerTurretSkill.IsSelecting` → `PlayerTurretSlotPanel`의 1·2·3번 카드 → `TrySelectSlot(index)` → 기존 주변 8칸 프리뷰 → `TryConfirmPlacement`.
- 슬롯 창이 열린 동안 기존 반원 스킬 선택창의 하단 마우스 호버 자동 열림은 보류한다. 슬롯 선택을 설치 클릭으로 재사용하지 않는다.
- `PlayerTurretHealth : IDamageableTarget` → 프리팹의 기존 Enemy `DamageableTargetAdapter` / `TargetableComponent` → Enemy 분대 타깃 조회와 근접·투사체 피해. Enemy 내부 구현은 수정하지 않는다.
- `PlayerSpannerWeapon` 기본 타격 → `PlayerSpannerRepair.TryRepairStrike` → 같은 Scene·MatchId·Epoch·권한·본체/포신 Collider 사거리·장애물 검사 → `PlayerTurretHealth.Repair(초당 HP, 공격 간격)` → 기존 수리 불꽃. 파괴된 필드 터렛도 타격으로 복구 진행률을 누적하고 완료 때 Restore한다. R 수리·복구 입력과 HUD 안내는 제거했다.

## 고정 슬롯

`PlayerTurretInventory`가 번호별 `Available`, `Deployed`, `Rebuilding` 상태와 체력 비율을 소유한다. 설치 actor의 `PlayerTurret.SlotIndex`가 해당 슬롯을 연결한다. 최대 체력과 탄환 피해는 `PlayerTurret.prefab`의 설정을 사용한다. 현재 프리팹은 세 슬롯, 최대 체력 300, 설치 간격 3초, 파괴 복구 30초다.

플레이어 터렛은 반경 25 안에서 적을 찾아 0.25초 간격으로 한 발씩 발사한다. 기본 피해는 9이며 스킬 강화 배율을 적용한다. 필드 캐논의 능력치와 독립적으로 조정한다.

- 살아 있는 터렛 회수: 같은 번호가 즉시 사용 가능 상태가 되고 남은 체력을 보관한다. 설치 간격은 우회하지 못한다. 회수 상태에서 자동 회복하지 않으며 재설치 시 그 체력으로 시작한다.
- 보스방 입장이나 1인 우주선 방문이 확정되면 `IPlayerTurretRecall.RecallForSceneTravel()`로 각 참가자의 살아 있는 플레이어 터렛을 자동 회수한다. 소유자와 슬롯 번호, 남은 체력, 설치 간격과 파괴 복구 시간을 유지하며 설치 미리보기와 비행 중인 터렛 탄환은 정리한다. 필드 고정 포탑은 그대로 둔다.
- 보스전 직전 저장으로 안전장치 복귀 시 해당 저장의 체력과 시간을 복원한 뒤 설치된 플레이어 터렛을 회수한다. 입장 실패나 일반 필드 체크포인트 복원에서는 설치 상태를 유지한다. 재설치할 때는 현재 씬의 지면을 검사한다.
- 설치 중 수리·피격: 실제 체력이 슬롯에 반영된다. 스패너 기본 타격 수리는 기존 초당 최대 HP의 10%를 공격 간격만큼 환산한다. 기본 0.6초 공격이면 타격당 최대 HP의 6%이며 최대 체력을 넘지 않는다. 이동하거나 포신에 밀려나도 실제 타격 순간 Collider가 닿으면 회복한다.
- 파괴: actor의 타깃·충돌을 해제하고 해당 슬롯만 복구 시간을 진행한다. 복구 후 최대 체력으로 재설치할 수 있다. 파괴 actor를 R로 복구하는 별도 경로는 제공하지 않는다.
- 스킬 사용으로 상태 창을 여는 데는 수량·시간을 소모하지 않는다. 설치 중·복구 중 슬롯과 설치 간격 중에는 카드 선택을 거부한다. 같은 스킬 키·우클릭·Esc, 다른 스킬 사용·장착 변경·조작 차단은 선택/프리뷰를 취소한다.
- 세 슬롯의 체력은 같은 판의 상태다. 새 Player 스킬 인스턴스는 최대 체력으로 시작하며 영구 성장이나 계정 저장에는 기록하지 않는다.

멀티플레이에서 Host는 플레이어별로 설치·피격·회수·복구를 판정한다. Guest의 `PlayerTurretSkill.Network.cs`는 Q/E 장착 여부와 관계없이 본인 슬롯의 확정 상태를 받아 같은 프리팹과 슬롯 카드를 갱신한다. 동료가 설치한 터렛은 별도 목록으로 관리해 슬롯 번호가 같아도 두 터렛의 위치·체력·포신·발사 연출을 구분한다. 양쪽 모두 본인 터렛의 표면까지 거리를 기준으로 F키 회수 안내를 표시한다. Guest의 회수 요청은 Host가 해당 플레이어의 설치 목록에서 다시 검사하며, 회수가 확인되면 본체 표시를 지우고 남은 체력을 카드에 반영한다. 표시용 터렛과 탄환은 직접 전투 판정을 하거나 체크포인트에 저장되지 않는다.

## 피해·물리·권한

포탑의 적 탐색은 해당 Scene 물리 공간의 `EnemyHurtbox`만 조회한다. 건강 원본 `EnemyHealth`의 공격 허용 출처를 `Turret`으로 확인하고, 같은 MatchId·Epoch의 공용/필드 투영 시계만 허용한다. 계층의 최상위 Scene 그룹에 Enemy 태그가 없어도 건강 원본의 태그로 식별하며, 센서 범위나 이동 Collider가 실제 피격 몸 대신 사거리를 확장하지 않는다. 조준·발사는 선택한 Hurtbox의 bounds 중심을 사용한다. 터렛별 조회 목록을 재사용한다.

전용 실탄은 센서·적 이동 Collider·다른 실행·사망/공격 불허 적을 통과하고, 살아 있는 유효 `EnemyHurtbox`에서 `AttackSourceType.Turret` 피해를 한 번 적용한다. 기존 아군 Player/터렛/설치물 통과와 월드 장애물 정지는 유지한다. 연속 Cast는 `EnemyHurtbox`를 명시적으로 포함하므로 전역 Bullet 레이어 조합만으로 피격 몸이 빠지지 않는다. 플레이어 터렛 공격을 Player 출처로 바꾸지 않으며, 감지된 암살자도 기존 Turret 면역 규칙을 따른다.

몬스터가 플레이어 터렛을 선택하는 진입점은 `EnemySquad.SetTarget` → `TargetableComponent` → `EnemyTargeting`이고, 근접/원거리 피해는 기존 공통 체력 어댑터를 사용한다. 이미 유효한 시설 목표를 가진 분대는 더 가까운 플레이어 터렛이 설치돼도 기존 목표를 유지한다. 기존 목표 상실 후 재검색하는 Enemy 정책은 변경하지 않는다.

공통 피해 API는 정수 피해를 받으며 기존 Player 터렛의 실제 체력 원본은 float를 유지한다. `CurrentHealth`는 남은 HP를 올림하여 계약에 제공한다. 수리는 실제 float 체력을 회복하고 최대 체력을 넘지 않는다. 슬롯 UI는 이 원본의 비율을 표시한다.

본체는 `PlayerFeetBox`·`EnemyFeetBox`를 막고, `EnemyProjectile` 접촉도 허용해 투사체의 공통 피해 수신자로 연결한다. 나머지 접촉 제외 설정과 아군 탄환 통과를 유지한다. 기존 Player 장치 우회 공격 Registry에 중복 등록하지 않아 Enemy 기본 공격과 임시 공격이 겹치지 않게 한다.

피해·수리는 네트워크 실행 중 서버 권한에서만 적용하며 필드 정지·종료 시계를 따른다. 설치 actor는 `FieldSimulationTime.BindSpawned`로 설치자의 Scene·Match 시계·종료 수명을 받는다. 이 연결은 NGO 원격 설치 명령·actor 복제·클라이언트 UI 동기화를 구현한 결과가 아니며 다중 클라이언트 인수는 별도다.

## 체크포인트

터렛 스킬 section만 schema **2**로 변경한다. 슬롯 번호·상태·체력·복구 시간, 설치 actor의 슬롯 번호와 실제 체력, 상태 창/프리뷰 선택을 함께 기록한다. 슬롯과 actor 수·번호·체력이 불일치하거나 슬롯이 중복되면 적용 전에 거부한다. 기존 schema 1을 잘못 읽지 않고 버전 불일치로 거부하며 다른 스킬 section 버전은 유지한다. Apply/Rollback에서는 이전 소유자를 먼저 해제해 actor 제거가 슬롯을 다시 소비하지 않도록 한다.

기본 최대 체력이 300인 프리팹으로 기본 최대 체력 100 기반의 schema 2 저장을 복원할 때는 저장 당시의 강화 단계와 체력 비율을 유지한다.

## 검증 진입점

`PlayerTurretInventoryTests`, `PlayerTurretSlotRuntimeTests`, 기존 `PlayerTurretRepairTests`, `PlayerTurretPlacementTests`, `PlayerSkillRuntimeTests`를 사용한다. 통합 검사는 실제 Player·HUD·터렛·Enemy 투사체 프리팹과 Enemy 근접 능력으로 상태 선택·체력 승계·피격·스패너 타격 수리·불꽃·타격 전 거리 이탈·체크포인트를 검사한다. 회전 포신·센서 제외·수리량·필드 터렛 타격 복구는 `PlayerTurretRepairTests`에서 확인한다. 자동 검사와 실제 Initial_Stage 수동 플레이·Host/Client 검증은 구분한다.

2026-11-16 R 수리 제거 후 검증: 실행 중인 Unity에서 컴파일 오류 0건, 타격 수리·파괴 복구로 갱신한 `PlayerTurretRepairTests` 24/24, 실제 Player·터렛을 Play Mode에서 생성하는 `PlayerTurretSlotRuntimeTests` 10/10, 정렬·불꽃을 포함한 `PlayerContinuousAimTests` 55/55가 통과했다. 실제 Stage_1 수동 조작·Host/Client 통신·빌드는 확인하지 않았다. 이전 확장 검사에서 UI 클릭 소비 실패 1개와 `-nographics` HUD 렌더 실패가 있었으며 이번 수리 변경의 통과 범위와 구분한다.
