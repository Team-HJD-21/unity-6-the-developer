# Player 기본 스탯·레벨 달성 보상

기준: 2026-11-10, 이영빈이 이번 세션에서 수치·투자·회수 규칙을 승인했다. 런타임/Editor 컴파일과 프리팹 정적 연결을 검증했으며 Unity 실제 플레이/자동 테스트 실행은 별도다.

## 규칙과 편집 위치

`Player.prefab`에 `PlayerBaseStats`를 배치하고 `Assets/Data/Player/PlayerBaseStatsSettings.asset`을 연결했다. 무기 고유 설정과 분리된 Player 공통 성장이다.

| 스탯 | 초기값 | 1포인트 투자 |
| --- | --- | --- |
| 공격력 | 무기 피해량의 100% | +5%p 배율. 예: 20 → 21 |
| 이동속도 | PlayerMovement의 기존 기본속도 | 기본값의 +2%. 기본 5 → 5.1 |
| 치명률 | 0% | +1%p, 최대 50% |

치명타 피해는 최종 일반 피해의 1.5배다. 공격력·이동속도·치명타 확률은 스킬 트리의 공용 패시브로 강화한다. 위 표의 수치가 패시브 단계마다 기존 투자 효과에 더해진다. 수치는 Settings 에셋에서 조절한다.

1레벨의 시작 스킬 토큰은 0개다. 2레벨부터 **보상받기** 또는 **모두 받기**로 달성 레벨마다 스킬 토큰 1개를 받는다. 무기 토큰 지급 레벨에는 추가로 무기 토큰 1개를 받는다. 지급 규칙과 중복 방지 기록은 `PlayerLevelTokenRewards`를 사용한다. 기존 투자 효과와 수령 레벨의 저장 형식은 유지한다. [패시브와 토큰 승계](player-skill-tree-api.md)

## 실제 전투 연결

- `PlayerMovement.MoveSpeed`는 `BaseMoveSpeed × MovementMultiplier`다. 기존 일반 이동과 대시 시작이 이 값을 사용한다. 감속은 기존 위치에서 한 번만 적용한다.
- `PlayerAttack.FireProjectile`은 투사체마다 `ResolveWeaponDamage`를 호출한 값을 `PlayerBullet.Initialize`에 전달한다. 이미 발사된 탄환은 발사 때 정해진 피해를 유지하므로 투자/회수로 소급 변경되지 않는다. 기존 탄환 체크포인트도 이 확정 피해를 저장한다.
- `PlayerSpannerWeapon.ApplyMeleeDamage`는 한 타격의 배율·치명타를 결정해 범위 내 명중 대상에 사용한다. 타격 수리에는 무기고의 스패너 강화 배율과 스킬 트리의 스패너 수리 패시브를 곱한다.
- 스킬·설치 터렛·공용 터렛의 피해량은 이 배율을 적용하지 않는다.
- 무기 UI의 피해량은 스탯 적용 후, 치명타 전의 값이다. 실제 EnemyHealth에는 기존과 같이 정수 반올림 피해를 전달한다.

치명타는 Core `RandomBinding`의 `combat/player-critical` 흐름을 사용한다. Player는 Scene의 초기 IRandomConsumer 수집 이후 생성되므로 기존 `IPlayerMatchBinding.BindMatch(session)`에서 주입된 session.Random을 연결하고, Unbind/Destroy에서 반환 lease를 해제한다. 별도 전역 Random/seed 서비스는 만들지 않는다. Core의 `core/random` writer가 이 흐름도 저장한다. **난수가 연결되지 않은 독립 Feature 시험이나 Client에서는 임의 난수로 대체하지 않으며 치명타를 추첨하지 않는다.** 실제 Initial_Stage의 Host Match 조립이 연결 지점이다.

## API와 권한

- `AvailablePoints`, `Invested(stat)`, `AttackMultiplier`, `MovementMultiplier`, `CriticalChance`, `Changed`로 상태를 조회한다.
- `CanClaimReward/TryClaimReward(level)`, `CanInvest/TryInvest(stat)`, `CanRefund/TryRefund(stat)`, `TryResetInvestments()`가 모든 UI/디버그 요청의 진입점이다.
- `ClaimableRewardPoints`는 `CanClaim`을 통과하는 레벨 보상의 총 포인트다. `CanClaimAllRewards`와 `TryClaimAllRewards()`는 개별 수령과 같은 변경 권한을 사용한다. `PlayerBaseStatsState.TryClaimAll`은 각 레벨을 개별 수령과 같은 `TryClaim`으로 처리한다. 한 레벨이라도 수령하면 일괄 처리 후 `LevelRewardsClaimed`, `Changed`, 즉시 성장 저장 알림을 각각 한 번만 발행한다. 재클릭·수령할 보상 없음·입력 차단·권한 없음은 추가 지급이나 저장 알림을 만들지 않는다. 기존 투자량과 수령 기록은 유지한다.
- 기존 입력 잠금과 생존 상태를 존중하며 현재는 독립 로컬 또는 실행 중 Host Player만 변경할 수 있다. Client는 독립 지급/투자/치명타 추첨을 하지 않는다.
- 원격 Client 투자·수령 요청과 Host 결과 복제, 늦은 참가/actor 재생성 시 성장 snapshot, 계정/프로필 영속 저장은 **Core와 후속 연결이 필요**하다. 현재 이를 전체 멀티플레이 성장 완료로 취급하지 않는다.

## 저장

`PlayerBaseStats.Checkpoint.cs`는 기존 `IGrowthCheckpointParticipant`의 `base-stats` 키를 사용한다. 월드의 섹션 키는 actor prefix + `/base-stats`, 종류는 **Progression**, 복원 순서는 240이다. v2는 v1의 기존 투자량·수령 레벨 목록 뒤에 연구 포함 여부와 [스킬 연구 상태](player-skill-tree-api.md)를 기록한다. v3는 개인 연구가 있을 때 그 뒤에 캠페인별 터렛 연구를 추가한다. v1과 v2도 그대로 읽는다. 일반 월드 되감기는 XP처럼 개인 성장을 유지한다.

패시브에 투자하거나 회수하면 즉시 성장 저장을 요청한다. 기본 스탯 변경은 `PlayerBaseStats.Changed`도 발행한다. 전체 회수는 모든 항목을 처리한 뒤 한 번만 알리고 저장한다. 일반 복원·롤백과 PlayerTest의 무료 연구는 저장 요청을 발생시키지 않는다.

개인 저장에 연구가 없으면 첫 월드 복원 성공 후 해당 연구를 한 번만 개인 저장으로 이전한다. v1을 읽은 뒤 월드 진입 전에 경험치만 저장해도 빈 연구로 이전 기회를 소진하지 않는다. 우주선에서 이미 새 연구를 구매했다면 그 개인 연구를 유지한다.

Player ID·성장 설정·목록 중복·레벨 범위·치명률 상한·초과 투자 등을 준비 단계에서 검증하고 적용/롤백 단계를 분리한다. 새 참여자 섹션이 없는 기존 체크포인트와의 호환은 Core의 필수 섹션 정책을 따른다. 임의로 예전 저장에 포인트를 새로 지급하지 않는다. 파일 IO·저장 순서·프로필 저장은 Player가 소유하지 않는다.

## UI·디버그와 확인 순서

[상태창 배치/입력](player-ui-api.md#2026-11-10-플레이어-상태창). 모든 슬롯·버튼·텍스트·ScrollRect와 8개 보상 행은 HUD 프리팹에 작성했다. ScrollRect 위치에 맞춰 행을 재사용하므로 최대 레벨만큼 런타임 UI를 생성하지 않는다.

일괄 수령 버튼은 `InitialStagePlayerHUD.prefab`과 `PlayerHubStatusHUD.prefab`의 `Level Rewards Region / Claim All Rewards Button`에 배치했다. `PlayerLevelRewardsView._claimAllButton/_claimAllText`로 연결하며 스크롤 내용의 자식이 아니므로 목록을 내려도 고정되어 있다. 버튼 문구는 프리팹의 `모두 받기`를 사용한다. 현재 Owner의 미수령 보상과 권한을 바탕으로 활성 상태를 갱신하고, 비활성화 시 클릭 구독을 해제한다. 실제 수령은 원본 API에 다시 요청하므로 오래된 UI 이벤트도 입력 차단을 우회하지 않는다.

모두 받기와 개별 수령 직후 버튼의 활성 상태와 표시 중인 각 행을 갱신한다. `Bind`도 행까지 즉시 갱신하므로 Player가 바뀐 직후 이전 Player의 수령 버튼이 남지 않으며, Owner 해제 시 행을 숨긴다. 지급은 기존 `PlayerBaseStats.TryClaimReward/TryClaimAllRewards`와 토큰 지급 기록을 사용한다.

검증(2026-11-26): Unity 6000.3.23f1 배치 컴파일과 관련 자동 검사 38/38 통과(`PlayerBaseStatsTests` 12개, `PlayerLevelTokenRewardsTests` 15개, `PlayerProgressionInstallationRuntimeTests` 8개, `PlayerStatusPanelTests` 중 보상 관련 3개). 두 HUD에서 화면 밖 보상·부분 수령·스탯/토큰 동시 지급·중복 거부·입력 잠금·수령/성장 저장 알림 1회, 수령 직후 각 행 갱신, Owner 교체/해제 직후 이전 Player에게 지급되지 않는 것을 확인했다. 저장 복원·기존 토큰 기록 호환 검사도 포함한다. UI 검사는 실제 프리팹과 버튼 콜백으로 실행했으며 실제 Stage 사람 조작, 두 줄 문구의 렌더링/가독성, 전체 상태창 테스트, Host/Client 통신·빌드는 이번 검사 범위가 아니다.

사용자가 나중에 Unity에서 확인할 항목(레벨 보상 수령):

1. 우주선과 필드의 `I` 상태창에서 여러 레벨을 올리고 `모두 받기` 문구와 버튼 활성 상태를 확인한다. 개별 레벨 행에서 스탯·무기/스킬 토큰 보상을 확인한다.
2. 목록에 보이지 않는 레벨 보상까지 한 번에 지급되는지, 표시 중인 행이 즉시 `수령 완료`로 바뀌고 버튼이 비활성화되는지 확인한다. 재클릭·창 재개방으로 중복 지급되지 않아야 한다.
3. 일부 레벨을 먼저 개별 수령한 뒤 모두 받기를 눌러 나머지만 지급되는지 확인한다. 무기/스킬 화면의 토큰 잔액도 함께 확인한다.

우주선과 필드의 디버그 패널에서 XP 버튼은 현재 바인딩된 Player의 `PlayerExperience.AddExperience`를 호출한다. `다음 레벨`과 `100레벨`은 현재 누적 경험치에서 목표 레벨까지 부족한 XP만 한 번에 더한다. 설정된 최대 레벨이 더 낮으면 그 레벨에서 멈춘다. 레벨 상승은 기존 성장 저장에 반영되며, 보상은 상태창에서 별도로 수령한다. 최대 레벨·정지된 필드·권한 없는 Client는 XP 지급을 거부한다. `투자 전체 회수`는 경험치/수령 기록을 지우지 않는다. 에디터 또는 개발 빌드 전용이며 출시 빌드에서는 숨기고 실행도 거부한다.

Unity에서 I → XP +100 → 2레벨의 보상받기 → 스탯 +/−를 확인한다. 포인트가 1회만 지급되는지, 이동속도·실제 총알/스패너 피해·치명률 상한·무료 회수·스크롤 마지막 행을 확인한다. ESC가 상태창만 닫는지, Player 객체 교체 때 이전 값이 남지 않는지 확인한다. `PlayerBaseStatsTests`와 `PlayerStatusPanelTests`에 계산/중복 방지/복원/입력/디버그/전투 설정 회귀 검사를 추가했으며 실제 Unity 실행 결과는 아직 없다.

2026-11-16 일괄 수령 검증: Unity EditMode에서 두 테스트 모음 26개 중 20개가 통과했다. 새 검사 7개는 모두 통과했으며 부분 수령·복원 후 중복 방지·투자량 유지·1/최대 레벨 경계·두 HUD의 고정 버튼 연결·화면 밖 보상 일괄 수령·입력 차단·변경/저장 알림 1회·Owner 해제를 확인했다. 기존 상태창의 I/ESC/포인터 입력 검사 6개는 실패했으며, 변경 전 UI와의 비교 실행은 자동 승인 검토 서비스의 사용량 제한으로 시작하지 못해 이번 변경과의 관련성은 확정하지 않았다. 실제 Startup·Stage_1 수동 조작과 Host/Client·빌드는 확인하지 않았다.
