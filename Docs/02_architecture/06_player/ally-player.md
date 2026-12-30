# Ally Player

Ally Player는 `Player.prefab`을 상속하는 테스트용 자율 아군이다. 루트의 `BehaviorGraphAgent`가 Unity Behavior 그래프를 실행한다. `AllyPlayerBrain`은 그래프의 각 행동에서 표적을 찾고, 상속한 플레이어 이동·사격·스패너에 입력을 전달한다. 사람 플레이어는 기본 프리팹으로 생성한다. [AllyPlayer.prefab](../../../Assets/Prefabs/Player/AllyPlayer.prefab) · [Player.prefab](../../../Assets/Prefabs/Player/Player.prefab)

## Unity에서 실행

Unity에서 `Stage_1_AllyPlayerTest` 씬을 열고 **Play**를 누른다. 실제 Stage 1 지형, NavMesh, 적 스폰, 필드 포탑과 점유 상태를 사용한다. AI는 원본 씬의 두 번째 시작 지점에 스폰되고 화면 왼쪽 위의 `ALLY AI` 표시에서 현재 목표를 볼 수 있다. 점유율이 100%에 도달하면 기존 컷씬과 보스방 전환을 실행한다. [Stage_1_AllyPlayerTest.unity](../../../Assets/Scenes/Tests/Stage_1_AllyPlayerTest.unity)

`Stage_1_AllyPlayerTest`는 NGO 씬 관리로 `Stage_1_BossRoom`을 로드한다. Build Profiles의 씬 목록에는 테스트 씬과 보스방을 모두 활성화한다.

테스트 씬의 미니맵과 전술지도는 Stage 1의 지형 텍스처와 월드 범위를 사용한다. `AllyPlayerStageTest`가 실행 중 HUD 스타일을 복제하고 지형을 표시할 씬 경로를 테스트 씬에 맞춘다.

프로젝트 창에서 `AllyPlayerBehavior.asset`을 더블클릭하면 그래프를 연다. Play 중 Hierarchy에서 생성된 `Ally Player`의 Behavior Agent를 선택하고 그래프의 디버그 대상으로 잡으면 실행 중인 분기를 볼 수 있다. 우선순위를 조정할 때는 `Try In Order` 아래 노드를 좌우로 옮긴 뒤 그래프를 저장한다. 가장 왼쪽 행동부터 검사한다. [아군 Behavior 그래프](../../../Assets/Data/Player/AllyPlayerBehavior.asset)

## Stage 1 동기화

`git pull` 전후로 원본 `Stage_1.unity`의 변경을 확인한다. 테스트 씬은 원본의 씬 데이터를 사용하고 `InitialStageCompositionRoot`에 테스트용 `AllyPlayerStageTest` 컴포넌트만 추가한다. 이 컴포넌트의 시작 지점은 원본의 `slotIndex: 1`인 `PlayerStart`를 참조한다. 테스트 씬과 보스방은 Build Profiles에 등록한다. [Stage 1 원본](../../../Assets/Scenes/Gameplay/Stage_1.unity) · [아군 테스트 씬](../../../Assets/Scenes/Tests/Stage_1_AllyPlayerTest.unity)

## 스크립트별 역할

| 스크립트 | 진입점과 책임 |
| --- | --- |
| [AllyPlayerBrain.cs](../../../Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerBrain.cs) | `Awake()`에서 아군 입력 컨트롤러에 조작권을 연결한다. `BindStage()`로 Stage의 지역 상태를 연결한다. 그래프 노드가 호출한 행동에서 `CurrentGoal`과 이동·조준·공격을 결정한다. |
| [AllyPlayerInputController.cs](../../../Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerInputController.cs) | Brain이 정한 행동을 캐릭터의 공통 입력에 전달하고 조작권을 가진 동안 사격 제약을 연결한다. |
| [AllyPlayerShotPlanner.cs](../../../Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerShotPlanner.cs) · [AllyPlayerRepairPlanner.cs](../../../Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerRepairPlanner.cs) | 후보 사격 위치·실제 총구 사선과 포탑 수리 접근점을 검사한다. |
| [AllyPlayerBehaviorActions.cs](../../../Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerBehaviorActions.cs) | 그래프의 타깃 탐색·교전·수리 노드를 기존 아군 행동에 연결한다. 실행 조건을 충족한 노드는 성공을 반환하고, 다음 프레임에는 그래프가 우선순위를 다시 평가한다. |
| [AllyPlayerStageTest.cs](../../../Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerStageTest.cs) | `Start()`에서 Host 매치, 필드 시계, 지역 상태가 준비되기를 기다린다. `LocalPlayerActorSpawner`로 아군 프리팹을 생성하고 `FieldSimulationActor`에 같은 필드 시계와 매치 종료 신호를 연결한다. 제어장치 Transform과 순찰용 지역 상태를 프리팹에 붙은 Brain에 전달한다. |

## 새 행동 판단과 이동 코드

현재 그래프와 Brain에는 후속 작업에서 연결한다. 아래 메서드는 호출자가 관측값과 행동 후보를 전달할 때 실행된다.

- [AllyPlayerDecision.Evaluate](../../../Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerDecision.cs)는 행동 가능 여부를 먼저 확인하고 후보 중 행동과 목표를 선택한다. 유효한 후보가 없고 추종할 사람이 있으면 `Follow`를 선택한다.
- [AllyPlayerFollow](../../../Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerFollow.cs)는 필드에서 플레이어와 2유닛 간격을 목표로 매번 거리를 확인한다. 도착 허용 거리 0.18유닛 안에서 멈추고, 이 범위를 벗어나면 다시 따라간다. 한 번에 사용할 추종 경로는 최대 10유닛으로 제한하고, 더 멀리 있으면 다음 구간을 이어서 계산한다.
- [AllyPlayerMoveToTarget](../../../Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerMoveToTarget.cs)은 행동에 필요한 접근점까지의 이동을 요청한다. 추종과 접근 모두 [AllyPlayerNavigation](../../../Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerNavigation.cs)에서 경로를 확인하고 [AllyPlayerActionIntent](../../../Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerActionIntent.cs)로 결과를 반환한다.
- 접근 이동 중에는 [AllyPlayerMovement](../../../Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerMovement.cs)의 `SteerTowards`에 다음 경유지를 전달하고 물리 갱신 때 `FixedTick`을 호출한다. 도착하거나 행동을 취소하면 `Release`로 속도를 초기화하고 `PlayerMovement`에 이동 제어를 돌려준다.

## 행동 우선순위

테스트 씬의 행동 순서와 전환 조건은 **임시 설정**이다. 정식 아군 행동 우선순위와 스킬 선택 기준은 김진태가 담당한다. [팀 역할과 책임](../../03_team/TEAM_ROLE_OWNERSHIP.md)

그래프의 `On Start`는 프레임마다 `Sequence`를 다시 실행한다. `판단 준비`가 성공하면 `Try In Order`가 아래 순서로 처음 실행 가능한 행동을 고른다. 일시정지, 조작 제한 또는 그래프 비활성화 시 그 프레임의 이동·공격 입력을 해제한다. 순찰과 경계는 마지막 노드에서 갈 수 있는 순찰점이 있는지에 따라 정한다.

| 순서 | 목표 | 진입·전환 조건 |
| --- | --- | --- |
| 1 | `Retreat` | 체력이 28% 이하가 되면 출발 지점으로 물러난다. 기존 비전투 회복으로 체력이 40%를 넘으면 목표를 다시 고른다. |
| 2 | `Retaliate` | AI의 체력을 가장 최근에 깎은 적을 공격한다. 수리 중에도 같은 조건으로 기본총 교전에 들어간다. 공격자가 사라지거나 사격·접근이 어려워지면 다음 우선순위를 평가한다. |
| 3 | `HuntEnemy` | 현재 기본총 교전 사거리 안에서 공격하거나 접근할 수 있는 적 중 제어장치에 가장 가까운 적을 고른다. 사선이 막히면 사격 가능한 위치를 찾는다. |
| 4 | `RepairTurret` | 반격할 적과 사거리 안에서 교전할 적이 없으면 가까운 손상·파괴 필드 포탑을 수리한다. 스패너로 최대 체력까지 수리한다. 교전이 우선되면 대상을 기억해 교전 후 남은 수리를 이어간다. 파괴된 포탑은 스패너 타격의 복구율이 100%일 때 `Restore()`로 복구한다. |
| 5 | `HuntEnemy` | 수리할 포탑을 찾지 못하면 사거리 밖에서 접근할 수 있는 적 중 제어장치에 가장 가까운 적을 향해 이동한다. |
| 6 | `Patrol` | 접근할 수 있는 점유 셀과 다음 확보 구역을 번갈아 순찰한다. 다음 확보 구역은 해금된 정적 구역 중 점유 가능한 미점유 셀이 남아 있는 첫 구역이다. 해금·점유 상태가 바뀌면 순찰 범위를 다시 계산한다. 동적 구역은 확정 점유 셀을 순찰한다. |
| 7 | `Guard` | 접근할 수 있는 순찰점이 없으면 시작 지점 근처의 열린 길을 경계한다. 열린 경계 지점도 찾지 못하면 시작 지점을 목적지로 삼는다. |

교전·수리 후보는 평상시 약 0.35초 간격으로 갱신하며, 그래프에서 해당 분기에 도달했을 때 탐색한다. 현재 적이 공격 자격을 잃거나 발신자가 확인된 몬스터에게 피해를 받으면 다음 그래프 실행에서 다시 평가한다. 점유·해금 상태는 순찰 목적지를 고를 때 사용한다. [정적 점유·해금 규칙](../02_match/static-region-capture.md)

검은 늑대처럼 감지가 필요한 적은 기존 플레이어 감지 Trigger에서 탐지한다. `PlayerEnemyDetector`가 아군의 `FieldSimulationActor`에서 Match 시계를 읽고, 같은 Match에서 감지 범위 안에 들어온 적을 등록한다. 탐지된 적은 기존 공격 허용 조건에 따라 교전 후보가 된다. [암살자 감지 Trigger](player-weapon-api.md#2026-11-12-암살자-감지-trigger)

몬스터의 근접·접촉·범위 공격과 투사체는 `EnemyDamage.TryApply()`에 공격자를 전달한다. `PlayerInfo.DamagedByEnemy`가 실제 체력 피해를 알리면 Brain이 해당 몬스터를 반격 대상으로 기억한다. [플레이어 체력과 피격](player-health-api.md#피격-후-3초-보호)

## 입력 전달과 길찾기

사람의 키보드·마우스는 `LocalPlayerInputController`가 읽는다. 아군은 `AllyPlayerBrain`이 `AllyPlayerInputController.SetIntent(move, aimPoint, attackHeld)`로 입력을 전달한다. `PlayerInputHandler`는 현재 조작권을 가진 컨트롤러의 값만 이동·무기·스킬에 전달한다. 그래프가 꺼지면 아군 조작권을 유지한 채 이동·공격 요청을 초기화한다. [플레이어 기본 입력 계약](player-primary-input-api.md)

| 값 | 사용하는 쪽 |
| --- | --- |
| `move` | 아군 컨트롤러가 크기를 최대 1로 제한한다. `PlayerMovement`가 방향과 세기에 이동 속도를 적용해 Rigidbody2D를 움직인다. |
| `aimPoint` | 월드 좌표를 `MouseWorldPosition`과 `AimDirection`으로 전달한다. 기존 무기와 스프라이트 표시가 이 입력을 사용한다. |
| `attackHeld` | `PlayerAttack`이 `ResolvePrimaryAttack()`으로 읽는다. 공격 가능 상태와 발사 간격, 탄약을 확인하고 기본총을 쏘거나 스패너를 휘두른다. AI 기본총은 실제 발사 직전에도 총구 위치와 사선을 확인한다. |
| 무기 선택 | Brain이 `PlayerWeaponSelection.TrySelectWeapon()`으로 기본총이나 스패너를 선택한다. |

1. **목적지 선택.** 교전 시 실제 총기 사거리에서 최대 18유닛까지 사선을 확인한다. 사선이 막히면 가까운 양옆을 확인하고, 지형을 돌아 사격할 수 있는 지점을 찾는다. 해당 후보가 없으면 적 근처의 이동 가능 지점으로 접근한다. 수리·복구 시에는 스패너의 실제 조준 기준과 타격 범위를 사용해 포탑에 닿는 접근점을 찾는다.
2. **NavMesh 경로 계산.** `NavMesh.SamplePosition()`으로 현재 발 위치와 목적지 부근을 찾고 `NavMesh.CalculatePath()`로 경로를 만든다. 이동 중 약 0.4초마다, 또는 목적지가 1유닛 넘게 바뀌면 경로를 다시 계산한다. 다음 경유점 방향을 이동 입력으로 보낸다.
3. **지형과 충돌 확인.** 사격 접근점과 순찰 경로는 육지를 확인한다. 순찰 후보는 발 크기의 `BoxCast`로 고정 충돌체를 검사한다. 접촉 중에는 장애물 면을 따라 우회하고, 두 면에 막히면 양쪽에서 벗어나는 방향으로 이동한다. 순찰점에 약 1.35초 동안 가까워지지 않으면 다음 후보를 고른다.

Stage에서 새 적을 고르면 전장 시간으로 0.5초 동안 조준한 뒤 행동한다. 적을 쫓을 때는 기존 이동 입력의 75%만 사용한다. 사선이 열리면 적을 바라보면서 약 0.22~0.36초 옆으로 움직이고 0.35~0.65초씩 멈춘다. Host Match의 `player/ally-strafe` 난수로 방향과 간격을 정한다. 옆걸음은 육지, 몸이 지나갈 폭, 이동 후 사선까지 확인한다. 한쪽이 막히면 반대쪽을 확인한다.

아군 사선 검사는 `AllyPlayerShotPlanner`가 맡고, 기본총 프리팹과 생성된 탄환은 `PlayerBulletFlightFilter`의 같은 레이어 계산을 사용한다. 사격 전에는 플레이어 몸에서 실제 총구까지, 총구에서 발사 방향까지 확인한다. 탄환 폭을 고려해 지형이나 포탑에 막히면 발사와 탄약 소모를 막는다.

스패너의 현장 복구율과 완료 처리는 기존 무기 경로에서 확인할 수 있다. [플레이어 무기와 포탑 수리](player-weapon-api.md)

## 아군 AI 스킬 사용 인수인계

현재 아군 컨트롤러의 `SetIntent()`는 이동 방향, 조준 좌표, 기본 공격 유지 여부를 전달한다. AI 스킬 발동은 후속 연동 항목이다. AI가 스킬 슬롯과 필요한 표적이나 월드 좌표를 전달하면 `PlayerSkillController`와 각 스킬 컴포넌트가 사용 조건과 실제 효과를 처리하는 구조로 연결할 수 있다. [AI 판단 코드](../../../Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerBrain.cs) · [스킬 컨트롤러](../../../Assets/Scripts/Features/Player/PlayerSkills/Controllers/PlayerSkillController.cs)

### 스폰할 때 프리셋 연결

- AI 레벨, 스킬 해금·강화 레벨, 전투 후보 네 칸, 실제 Q/E 장착은 스폰 시 AI actor의 프리셋으로 준비한다. 테스트 연결 지점은 `AllyPlayerStageTest.Start()`에서 actor를 생성하고 `FieldSimulationActor.Attach()`를 호출한 뒤다. 후보에 들어간 스킬 중 Q/E에 장착한 스킬만 사용할 수 있다. 테스트에서는 기본 해금·후보 상태인 **시한폭탄**을 Q에 장착하는 것부터 확인한다. `TryEquip(0, PlayerSkillId.Bomb)`은 준비 가능 상태와 해금·후보·스킬 설정을 검사한다. [스킬 해금·후보·장착 규칙](player-skill-tree-api.md)
- 다른 스킬의 프리셋이 필요해지면 Player 쪽에 스폰 초기화 진입점을 두고 기존 해금·후보·레벨의 유효성 규칙을 적용한다. 사람 플레이어는 우주선 `UpgradeTable`에서 자기 연구를 관리한다. `TrySetCandidate()`는 우주선 위치를 요구하고, `BindInputBlocker()`는 입력 scope를 키로 연구와 장착을 전달하므로, AI의 프리셋에는 별도의 actor 소유 상태가 필요하다. [AI 스폰 위치](../../../Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerStageTest.cs) · [사람 플레이어의 세션 상태 전달](../../../Assets/Scripts/Features/Player/PlayerSkills/Controllers/PlayerSkillController.Session.cs)

### 기존 스킬 실행 경로 재사용

- 양손 무기처럼 즉시 발동하는 스킬은 필요한 조준과 장착 상태를 적용한 뒤 Q의 `TryUseSlot(0)` 또는 E의 `TryUseSlot(1)`을 재사용할 수 있다. `IsSkillReady()`로 준비 여부를 확인하고, 실제 발동 시 기존 코드가 장착·해금·보유 수량·쿨타임·조작 가능 상태와 전장 시간을 검사한다. [스킬 공통 사용 검사](../../../Assets/Scripts/Features/Player/PlayerSkills/Common/PlayerSkillBase.cs) · [양손 무기 발동](../../../Assets/Scripts/Features/Player/PlayerSkills/Skills/PlayerDualWieldSkill.cs)
- 설치형은 사람의 미리보기·클릭 처리에서 **공용 설치 확정 로직**을 분리해 AI가 월드 좌표를 전달한다. 현재 `TryUseSlot()`과 `TryConfirmPlacement()`는 미리보기 상태와 전역 `GameInput`의 클릭 예약·소비에 연결돼 있다. 공용 확정 경로에서 발동 직전 범위·육지·충돌·수량을 검사하고, 설치에 성공하면 기존 생성·효과·쿨타임 처리를 실행한다. [공용 설치 흐름](../../../Assets/Scripts/Features/Player/PlayerSkills/Common/PlayerPlacementSkillBase.cs) · [시한폭탄 설치](../../../Assets/Scripts/Features/Player/PlayerSkills/Skills/Bomb/PlayerBomb.cs)

폭탄은 설치 좌표 한 개, 방벽은 연결할 두 지점이 필요하다. 플레이어 터렛은 설치 좌표와 인벤토리 슬롯 선택이 필요하다. 정밀 저격은 조준 시작과 각 발의 `TryShoot(target)`이 분리돼 있으며 현재 사격 진입점은 실제 마우스 클릭을 읽는다. [플레이어 터렛](../../../Assets/Scripts/Features/Player/PlayerSkills/Skills/Turret/PlayerTurretSkill.cs) · [방벽](../../../Assets/Scripts/Features/Player/PlayerSkills/Skills/Barrier/PlayerBarrierSkill.cs) · [정밀 저격](../../../Assets/Scripts/Features/Player/PlayerSkills/Skills/PlayerPrecisionShotSkill.cs) · [정밀 저격 입력](../../../Assets/Scripts/Features/Player/PlayerWeapon/PlayerAttack.cs)

### 연결 후 확인할 동작

- `Stage_1_AllyPlayerTest`에서 폭탄을 한 번 설치하고, AI의 수량·쿨타임과 실제 폭발 효과를 확인한다. 장애물이나 범위 초과로 거절될 때는 수량과 쿨타임이 보존되는지 확인한다.
- 같은 프레임에 사람 플레이어의 사격·설치 확정·취소 입력을 테스트한다. 사람과 AI의 클릭 처리, 연구 상태, 장착과 스킬 수량이 각각 자기 actor에 귀속되어야 한다.
- 협동에서는 Host 쪽에서 AI 슬롯 소유와 스폰을 연결한 뒤, 권위 있는 actor의 한 번의 사용으로 결과가 전달되는지 확인한다. 사람과 AI가 공유하는 Player Action 계약은 Core 연동 범위다. [공유 입력·실행 구조](../00_foundations/system-rearchitecture-charter.md) · [팀 역할과 책임](../../03_team/TEAM_ROLE_OWNERSHIP.md)

## 검증 결과

Unity 6000.3.23f1에서 Behavior 그래프가 연결된 프리팹으로 `Stage_1_AllyPlayerTest`를 플레이했다. 아군이 실제로 이동했고, 체력을 낮추면 후퇴를 선택하고 회복되면 다른 행동을 골랐다.

보스 전환 검증에서는 `Stage_1_AllyPlayerTest`의 점유 가능 셀을 모두 점유 상태로 설정했다. 기존 컷씬 후 실제 `Stage_1_BossRoom`이 로드되고, 참가 플레이어가 이동해 보스 전투 단계에 진입했다.

아래는 Behavior 전환 전에 같은 Unity 버전에서 확인한 아군 행동이다. 점유·해금 전환과 포탑 파괴는 시험에서 직접 배치한 조건이다.

| 검사 | 확인 결과 |
| --- | --- |
| 아군 프리팹 분리 | Unity에서 `AllyPlayer.prefab`이 `Player.prefab`의 Variant로 로드되고, 아군만 생성 직후 AI 입력을 사용했다. Play 중 아군 스폰을 확인했다. |
| 시작 이동과 장애물 회피 | 제어장치에 끼던 상황을 재현한 뒤, 수정된 씬에서 별도 입력 없이 처음 10초 동안 장시간 정체 없이 움직였다. |
| 순찰 범위 확대 | 처음 열린 1구역에 진입했다. 1구역 확보와 2구역 해금 상태를 적용한 뒤 AI가 실제로 2구역에 진입했다. |
| 제어장치 기준 교전 | 자연 스폰된 적을 향해 이동해 사격했다. 적 둘을 배치한 시험에서는 AI에 더 가까운 적이 곁에 있는 상황에서 제어장치에 더 가까운 미점유 지역의 적을 선택해 피해를 주고, 그 표적이 비활성화되자 남은 적으로 전환했다. |
| 사선과 이동 사격 | `Forest` 레이어 장애물 앞에서는 사격과 탄약 소모가 없었다. 장애물을 돌아서 사격한 뒤 정지 사격과 옆걸음 사격을 모두 수행해 적에게 피해를 줬다. 피벗에서 적까지 길이 열리고 실제 총구만 가린 조건에서도 AI 사격이 차단됐다. |
| 사거리와 포탑 수리 우선순위 | 포탑 체력이 750/1,000일 때 사거리 안의 적부터 공격했다. 먼 적만 남자 포탑을 수리했고, 적이 사거리 안에 들어오면 다시 교전했다. 사거리 밖 공격자에게 반격한 뒤에도 같은 포탑을 1,000까지 수리하고 먼 적을 추격했다. |
| 검은 늑대 감지 | Stage Host에서 사람 플레이어의 감지를 끈 상태로 아군 AI가 실제 스폰된 검은 늑대를 탐지하고 기본총 한 발로 13 피해를 줬다. 늑대가 탐지 범위를 벗어나면 감지가 해제됐다. |
| 피격 대응과 수리 재개 | CU에 가까운 적을 공격하다 근접 피해를 받으면 실제 공격자에게 반격했다. 수리 중에는 투사체를 맞자 발사자에게 반격했고, 같은 포탑으로 돌아가 최대 체력까지 수리를 마쳤다. |
| 파괴 포탑 복구 | 파괴된 필드 미사일 포탑의 복구율이 스패너 타격 17회에 걸쳐 올라갔고, 완료 후 체력이 0에서 1,000으로 회복됐다. |
| 기존 스패너 수리 | 파괴 포탑 연결을 작업할 때 기존 `PlayerTurretRepairTests` EditMode 검사 28개를 통과했다. |

## 후속 작업

- 대시는 `WasDashPressed`에 한 프레임짜리 요청을 보내고 Brain의 쓰기 순서를 `PlayerDash.Update()`보다 앞에 두는 방법을 검토했다. 쿨다운과 유효성 검사는 기존 대시 컴포넌트에서 처리한다. [플레이어 대시 API](player-dash-api.md)
- 협동 세션에서 빈 슬롯을 AI로 채우고 참가자가 들어오면 제어권을 넘기는 흐름은 별도 네트워크 연동 범위다. [팀 역할과 책임](../../03_team/TEAM_ROLE_OWNERSHIP.md)
