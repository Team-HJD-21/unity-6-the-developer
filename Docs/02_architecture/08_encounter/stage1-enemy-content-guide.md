# Stage 1 Enemy 콘텐츠와 등록 가이드

수정일: 2026-11-15
상태: #540 통합 브랜치의 현재 에셋·구현·검증 기록. 수치는 밸런스 초안이다.

[문서 목차](../../README.md) · [시스템 구조](enemy-system-guide.md) · [Encounter 편성·예산](encounter-planning-guide.md)

## 이슈 범위와 현재 결과

[#540 Diversify Stage 1 Monsters](https://github.com/Team-HJD-21/unity-6-the-developer/issues/540)은 Slime 한 종류 중심의 전투를 근접·원거리 Variant로 확장하는 작업이다. 연결 Task는 #541 의존성/책임 정리, #542 공통 Root/상속 구성, #543 실제 Variant·발사체·Encounter 적용이다.

| 범위 | 이번 작업에서 정리한 결과 |
| --- | --- |
| 공통 구조 | AIBrain 호출 계층 제거, 컨트롤러·타깃·이동·능력·애니메이션·체력 책임 분리 |
| 제작 계층 | EnemyRoot → MovingEnemy → MeleeEnemy/RangedEnemy, 런타임 Variant와 Animator Override/클립 구성 |
| 전투 다양화 | 근접·원거리 외에 Bomber, 아군 회복, 변태 소환, Player 전용 암살자 구현 |
| 편성·생성 | Definition 비용·분대 규칙, 일반 프리셋 12개, 타깃 주변 상황에 따른 선택과 지역 예산 배분 |
| 연결 | Initial_Stage의 Region Binding, 기존 Core 요청/환경/origin/시간 계약과 충돌 병합 |

지원·소환·암살자와 상황별 편성은 원래 이슈 설명의 근접/원거리보다 확장된 구현 범위다. BattleTroll의 이름을 별도 보스 시스템·전용 엘리트 패턴 구현 완료로 해석하지 않는다. Stage 2 이후, 전체 난이도 확정, 운영용 소비자 분리는 별도 작업이다.

## 현재 런타임 콘텐츠

실제 등록 원본은 [EnemyCatalog](../../../Assets/Data/Enemies/Spawning/EnemyCatalog.asset), [Definitions](../../../Assets/Data/Enemies/Spawning/Definitions), [런타임 프리팹](../../../Assets/Prefabs/Enemies/Runtime)이다. 등록된 23종은 비보스 19종과 보스 4종이다. 이 중 일반 자동 편성 12개에 들어가는 14종과 각 몬스터의 수치는 [역할과 위협도 분류표](stage1-enemy-role-and-threat.md)에서 확인한다.

| Runtime 폴더 | Enemy ID | 구현 방식 |
| --- | --- | --- |
| `Melee/` | Slime, AntennaSlime, GoblinDual, GoblinSpear, GoblinWarrior | MovingEnemyController + EnemyCloseRangeAbility. 체력·피해·거리·쿨타임을 에셋에서 조정 |
| `Melee/` | InfectiousMushroom, Mushroom, MushroomTreant, Treant, GreenGolem, Troll, BattleTroll | 같은 근접 구조 사용. 독·감염 등 이름에서 연상되는 추가 효과 구현을 의미하지 않음 |
| `Ranged/` | CannonSlime | 폭발 피해·명중 FX를 가진 공격 투사체 |
| `Ranged/` | PlantLeafer | 직선 공격 투사체. 애니메이션 이벤트 발사 지원 |
| `Ranged/` | GoblinMage | 직격 피해와 감속 요청. 중간보스와 비행 방향에 맞춘 마법구 및 이중 잔상을 공유한다. |
| `Boss/` | GoblinMageMidboss | [고블린 메이지 중간보스](stage1-boss-guide.md#고블린-메이지-중간보스). 전용 편성 `MidbossGoblinMage`로 한 마리를 요청하며 일반 자동 편성에서는 제외한다. |
| `Boss/` | SlimeKing, SlimeQueen | 전용 편성 `MidbossSlimePair`로 한 쌍을 요청한다. |
| `Boss/` | Stage1Boss | 최종전에서 돌진, 땅 구르기, 휩쓸기와 Treant 소환을 사용한다. |
| `Support/` | PartyMushroom | 자신을 제외한 범위 내 회복 가능한 아군 한 마리에게 구슬 발사 |
| `Support/` | SpawnerMushroom | 타깃까지 이동 → 범위 진입 시 변태 → 위치 고정 → 주기적 Bomber 소환 |
| `Assassin/` | BlackWolf | 개별 PlayerOnly 분대, 준비 시간 후 근접 공격, 탐지 여부와 관계없이 Player 피격 허용 |
| `Special/` | BomberSlime | 추적 대상이 폭발 원에 적중하면 자폭하고 범위 피해 후 폭발 모션 종료 시 제거 |

`SlimeTest` 및 예전 `Runtime/Slime.prefab`을 새 몬스터의 제작 기준으로 사용하지 않는다. 현재 Slime Definition은 `Runtime/Melee/Slime.prefab`을 가리킨다. 공통 Animator는 [Animations/Enemies/Common](../../../Assets/Art/Animations/Enemies/Common), 유형별 애니메이션은 `Assets/Art/Animations/Enemies/Runtime`과 해당 콘텐츠 에셋을 확인한다.

## 고유 동작과 연결 조건

### 원형 범위 피해

[`EnemyAreaTargetRules`](../../../Assets/Scripts/Features/Enemy/Runtime/Abilities/EnemyAreaTargetRules.cs)는 적의 범위 공격과 감속 효과에 사용할 필터와 대상 판정 규칙을 제공한다. 각 능력이 효과의 중심과 반경을 정해 `OverlapCircle`로 후보를 수집한다. 땅 구르기의 예고 위치와 감속 대상을 찾을 때는 `PlayerDetectionFilter`로 상체 트리거와 발을 모두 탐색한다. 땅 구르기의 실제 피해 대상은 기존 `damageLayers`로 따로 조회한다.

- `IsEligibleFieldTarget`은 같은 씬인지 확인하고, Core의 `PlayerMatchPresence`와 `FieldSimulationActor.TimeSource`를 통해 연결된 매치와 필드 참여 조건을 확인한다. 별도 필드 시계가 없는 시설은 씬 기준을 유지한다.
- 원형 지면 공격에서는 `CreateGroundAttackFilter`로 피해 레이어 중 `PlayerHurtbox`를 `PlayerFeetBox`로 교체한다. 플레이어만 조회할 때는 `PlayerFeetFilter`, 폭발로 시설까지 조회할 때는 `ExplosionFilter`를 사용할 수 있다.
- `IsHitByGroundCircle`에 조회한 콜라이더와 같은 원의 중심, 반경의 제곱을 전달한다. 플레이어는 트리거가 아닌 발 콜라이더가 겹치고 발 피벗이 경계 이내에 있을 때 적중한다. 시설은 조회한 콜라이더의 겹침을 그대로 인정한다.

이동 감속은 같은 출처의 영역을 모두 `AreaSlowTracker.Collect`로 모은 뒤 틱마다 `FinishStep`을 한 번 호출한다. 마지막 영역이 사라진 틱에도 호출해야 감속이 해제된다. 능력을 끌 때는 `Clear`를 호출한다. `FinishStep` 전에 중단해도 이전 틱의 대상과 이번 틱에 새로 감속한 대상 모두에게 출처별로 한 번씩 해제를 전달한다.

슬라임 퀸 점액탄의 주변 피해와 메이지의 일반·순간이동·마력 폭풍 마법진에 이 기준을 적용한다. 점액탄의 직격 대상은 발 위치와 관계없이 한 번 피해를 받고 같은 폭발의 주변 피해를 중복해서 받지 않는다.

봄버 슬라임은 몸통 `HitBox` 중심과 `explosionRadius`(기본 1유닛)를 추적 중단, 자폭 발동, 범위 피해에 함께 사용한다. 상속한 `activationRange`는 봄버가 사용하지 않는다. 플레이어는 발 콜라이더와 발 피벗 조건을 모두 만족해야 하며, 터렛은 콜라이더가 폭발 원에 겹치면 된다. 주변 대상만 범위에 들어오면 배정된 타깃을 계속 추적한다.

[`EnemyExplosionAbility`](../../../Assets/Scripts/Features/Enemy/Runtime/Abilities/EnemyExplosionAbility.cs)는 자폭 직전에 같은 씬과 매치에서 유효한 대상을 다시 확인한다. 추적 대상이 빠졌으면 자폭을 취소하고, 남아 있으면 적중한 대상마다 한 번씩 피해(기본 20)를 전달한다. 폭발 모션 종료 시 제거하며, 이미 폭발한 상태를 복원할 때는 피해를 다시 주지 않는다.

### 원거리 공격과 저장

`EnemyProjectileAbility`는 공격을 준비할 때 조준 방향을 정하고 발사 이벤트에서 예약한 공격을 실행한다. 기존 공격은 기본 발사 속도와 부가 효과를 유지한다. `EnemyProjectileGenerator`의 속도 배율과 발사별 배율은 서로 곱하며 기본값은 모두 1이다. 일반 적과 보스의 기본 공격 모션은 능력 발동 후 `UsesAttackTrigger`가 참일 때만 재생한다. 이때 `UsesSingleShotAnimation`이 참이면 `SingleShot`, 거짓이면 `Attack`을 사용한다. 전용 모션으로 기본 트리거를 생략해도 능력 발동과 쿨타임은 유지된다.

적 체크포인트는 v5부터 투사체의 부가 효과 억제 여부, v6부터 단발 횟수와 모션 여부, v7부터 선택적인 탄막 진행 상태를 기록한다. 이전 버전에서 없는 값은 억제 안 함, 0회, 일반 모션, 탄막 없음으로 복원한다. 공격 도중 복원해도 발사 이벤트를 새로 만들지 않는다.

현재 `world/enemies` 저장 버전은 v7이다. 킹·퀸과 [고블린 메이지 중간보스](stage1-boss-guide.md#메이지-안전장치-복귀), 퀸과 메이지 중간보스의 잔여 탄환은 파일에서 제외한다. [슬라임 페어 안전장치 복귀](stage1-boss-guide.md#슬라임-페어-안전장치-복귀)에서 재도전 시 초기화와 복원 실패 시 롤백의 차이를 확인할 수 있다.

### 피격과 사망 연출

`EnemyHealth`가 피격 연출에 전달한 실제 피해량을 `EnemyNetworkController`가 피격 RPC로 보낸다. 각 클라이언트는 피격마다 피해 숫자를 띄우고, 생존한 적은 `EnemyHitDeathVisual`의 피격 셰이딩도 재생한다. 호스트는 자신의 화면에서 한 번만 재생한다.

냉각 스프레이는 기존 Player 피해와 감속 판정을 사용한다. 피해와 피해 숫자는 분사 틱마다 적용하고, 냉각 피해에는 일반 피격 반동과 파편을 재생하지 않는다. 감속이 처음 적용되면 발밑에 작은 서리 입자가 퍼지고, 몸통을 따라 아래에서 위로 밝은 서리가 0.15 게임 초 동안 한 번 지나간다. 감속 중 다시 맞으면 종료 기한만 갱신한다. 감속 중에는 청록빛과 몸통 아래의 얇은 서리를 유지하고, 감속이 끝나면 둘 다 0.16 게임 초에 걸쳐 사라진다. 현재 냉각총의 감속은 마지막 적중 후 1.5 게임 초 동안 지속된다.

`EnemyDamageNumbers`는 씬마다 화면 공간 Canvas 하나에서 TextMeshPro 숫자를 재사용한다. 숫자는 피격 순간 적 머리의 월드 위치에서 튀어나와 0.4초 동안 올라가며 사라진다. 동일 적에게 연속 적중하면 서로 다른 위치에 표시되며 최대 4개를 유지한다. 해당 적에게 이미 숫자 4개가 표시 중이면 그 적의 가장 오래된 숫자를 교체한다. 그 한도에 도달하지 않았는데 씬 전체 표시 한도 64개가 찬 경우에는 씬에서 가장 오래된 숫자를 교체한다. 막타도 실제로 깎인 체력만 표시하며 적이 사라져도 숫자는 해당 위치에서 재생을 마친다.

피해 숫자의 기본 글자 크기는 20이며, 실제 피해량 기준으로 1–10은 흰색, 11–30은 노란색, 31 이상은 주황빛 빨간색으로 표시한다.

몸통 `SpriteRenderer`의 머티리얼이 `_HitFlash`를 지원하면 `EnemyHitDeathVisual`이 이 값을 개체별로 갱신한다. `EnemyHitFlash` 머티리얼은 피격 직후 흰색으로 번쩍이고, 기본 0.1초 동안 원래 조명 색으로 복귀한다. 스크립트는 남은 시간 비율을 제곱해 전달하고 사망 페이드 시작 시 점멸 값을 0으로 돌린다. 셰이더는 투명도를 유지하며, `_HitFlash`가 없는 머티리얼은 붉은 색상 점멸을 사용한다.

Slime, AntennaSlime, BomberSlime은 생존 피격 시 현재 스프라이트의 하단을 기준으로 몸이 낮고 넓어졌다가 점멸과 함께 약 0.1초 안에 원래 형태로 돌아온다. 최대 높이 감소율은 각각 30%, 26%, 18%다. Slime과 AntennaSlime은 정점과 하단 기준점을 몸통 SpriteRenderer의 로컬 좌표로 맞춰 변형한다. CannonSlime은 바라보는 방향에 따라 포신이 들썩이는 피격 포즈를 최대 0.10초 표시한다. 방향이 정해지지 않으면 몸통이 최대 15% 낮아지는 기본 연출을 재생한다.

`MovingEnemy`를 상속하는 적이 플레이어 탄 피해를 받고 살아남으면, 탄이 날아온 방향으로 0.12초 동안 밀린다. 기본 거리는 0.3 유닛이고 Slime, AntennaSlime, CannonSlime, BomberSlime은 각각 0.65, 0.6, 0.4, 0.5 유닛을 사용한다. 피격 순간 적 루트의 월드 X·Y 스케일 절댓값 중 큰 값이 기본 Slime의 스케일 5보다 크면, 설정 거리에 `5 / 스케일`을 곱한다. 스케일이 5 이하이면 설정 거리를 그대로 사용한다. 처음에 빠르게 밀린 뒤 감속하고, 서버는 보행면 경계와 벽·시설 콜라이더 앞에서 밀림을 멈춘다. 밀려난 적은 그 위치에서 0.08초 뒤 추적을 재개하며, 밀림 시작 뒤 0.32초 동안 추가 넉백은 발생하지 않는다. 위치가 고정된 SpawnerMushroom과 돌진 능력이 이동을 제어하는 Stage1Boss는 해당 상태에서 넉백을 건너뛴다.

GoblinWarrior, GoblinDual, GoblinSpear, GoblinMage는 생존 피격 시 Animator가 바라보는 방향의 피격 포즈를 정지 중 최대 0.25초, 이동 중 최대 0.12초 표시한다. 피격 포즈 시작 간격은 최소 0.40초다. 그 사이 추가 피격은 포즈 유지 시간을 늘리지 않으며 점멸은 계속 재생한다. 고블린은 발 위치를 유지한 채 상체에 짧은 반동을 준다. GoblinWarrior는 방패로 몸통을 가리면서 상체를 살짝 젖힌다. 좌우를 볼 때는 얼굴과 투구의 원래 형태를 유지한 채 방패를 가슴 앞쪽으로 내민다. GoblinDual은 두 칼날을 가슴 앞에 모으고, GoblinSpear는 창을 비스듬히 받치며, GoblinMage는 쥔 손 가까이 지팡이를 세운 채 상체가 짧게 밀린다. 표시 중 방향이 바뀌면 해당 방향의 피격 포즈로 전환하고, 표시가 끝나면 Animator가 선택한 자세로 돌아간다. 바라보는 방향이 정해지지 않으면 몸통이 움츠러드는 기본 연출을 사용한다. 몸통 높이 감소량은 GoblinMage가 최대 18%, 나머지 세 고블린이 최대 22%다. 흰색 점멸은 기존 0.1초에 끝난다. Troll은 발을 디딘 채 상체가 뒤로 밀렸다가 0.15초에 돌아온다. BattleTroll은 장비를 든 몸이 더 작게 밀리며 0.18초에 돌아온다. 두 트롤 모두 걷는 프레임 위에 반동을 적용한다. GreenGolem은 광석과 얼굴 형태를 유지한 채 돌어깨가 들리는 방향별 피격 포즈를 최대 0.12초 표시한다. 몸체 반동의 길이를 지정한 몬스터는 반동이 끝난 뒤 0.07초를 더 기다린 후 다음 반동을 시작할 수 있다.

InfectiousMushroom과 PartyMushroom은 갓 쪽이 눌렸다 각각 0.17초, 0.15초에 돌아온다. Treant는 밑동을 디딘 채 가지 끝이 휘는 방향별 피격 포즈를 최대 0.12초 표시한다. Treant와 GreenGolem에서 방향이 정해지지 않은 경우 가벼운 셰이더 반동을 적용한다. MushroomTreant는 밑동을 디딘 채 상단이 휘었다 0.18초에, PlantLeafer는 잎 쪽이 더 크게 휘었다 0.16초에 돌아온다. SpawnerMushroom은 변태 전에는 몸이 눌리고 위치가 고정된 뒤에는 상단이 흔들린다. Stage1Boss는 일반 피격에 상단이 가볍게 흔들리고, 돌진 중에는 점멸과 파편을 재생한다. 서버가 피격 순간의 상태를 판정해 기존 피격 RPC에 포함한다.

BlackWolf는 미탐지 상태에서 정지하면 본체를 숨기고 지면에 옅은 그늘만 남긴다. `StealthEnemyVisual`은 `Move` 애니메이션의 한 주기를 기준으로 착지 시점을 계산한다. `AssassinStealth.shader`는 착지할 때 앞발과 어깨에 먹빛을 모으고 몸이 뜰 때는 뒤쪽으로 흩어지게 한다. 대각선으로 달릴 때도 그늘은 Animator에 표시되는 네 방향의 자세를 따른다.

추적 대상과의 거리가 12유닛에서 5유닛까지 줄어들면 그늘이 짙어진다. 이동 중 8유닛 이내에 진입하면 원화의 눈이 약 0.22초간 호박색으로 한 번 밝아진다. 이후 착지에는 약한 반사광만 남는다. 같은 대상이라면 10유닛 이상 떨어진 뒤 다시 접근해야 눈이 밝아진다. 대상을 바꾸거나 개체를 재활성화해도 다시 포착할 수 있다. 정지하거나 공격하면 접근 중의 눈빛을 표시하지 않는다.

타깃 정보가 없는 원격 클라이언트에서는 `StealthEnemyVisual.LateUpdate()`가 동기화된 탐지 상태로 접근 강도(`approach`)를 정한다. 탐지 시 1, 미탐지 시 0을 사용한다. `GetStalkVisual()`은 이 값으로 착지할 때의 약한 반사광을 조절한다. 셰이더의 `RefractGround()`는 `_WarpMotion.w`로 같은 값을 받아 이동 중 그늘의 농도, 지면 굴절의 가시성, 원래 지면과 굴절된 지면 사이의 밝기 차이를 강조하는 정도를 조절한다.

서버의 `StealthEnemyVisual`은 포착 순간에 `EnemyNetworkDetection.PlayApproachGlintRpc()`로 원격 클라이언트에 눈빛 재생을 알린다. 원격 클라이언트는 이 알림을 받을 때만 포착 눈빛을 한 번 재생한다. 개체의 네트워크 식별자에 따라 그늘이 흩어지는 무늬와 호박색 눈빛의 밝기가 조금씩 달라진다. 로컬 테스트에서는 인스턴스 식별자를 사용한다. 붉은 공격 예고에는 개체별 차이를 적용하지 않는다.

지면은 기본 속도에 대한 실제 이동 속도 비율에 따라 최대 4픽셀까지 굴절한다. 그늘의 중심과 지면이 크게 일렁이는 위치는 이동 방향을 따라 서로 반대로 움직인다. 잔디처럼 무늬가 옅은 곳에서는 원래 지면과 굴절된 지면의 밝기 차이를 강조한다. 흙길 가장자리처럼 대비가 큰 곳에서는 굴절을 줄여 경계선이 겹치지 않게 한다.

`StealthEnemyVisual`은 호스트와 클라이언트에서 재생되는 `Attack` 상태의 경과 시간을 `EnemyAssassinAbility`의 공격 준비 시간(현재 0.3초)과 비교한다. 준비 초반에는 발 위치를 유지한 채 몸을 최대 10% 낮추고 준비 시간의 60% 지점에서 원래 높이로 돌아온다. 원화에 눈이 보이는 방향에서는 준비 시간의 첫 12% 동안 눈이 붉게 밝아지고, 84%부터 타격 시점까지 서서히 꺼진다. 뒷모습에서는 눈빛 없이 낮아지는 자세와 앞쪽에 모이는 그늘로 공격을 예고한다. 옆모습에서 황색 눈과 흰 타격 효과가 같은 압축 블록에 들어가면 눈을 구분할 수 없어 `Wolf_Black_Attack.png`의 기본 텍스처 압축을 끈다.

타격 시점부터 0.06초 동안 본체가 완전히 드러난다. 남은 공격 동작 동안 꼬리에서 몸통과 머리 순으로 본체와 지면 효과가 현재 탐지 상태에 맞게 돌아온다. 눈이 보이는 자세에서는 호박색 눈빛이 마지막에 사라진다. 탐지 중이라면 본체가 일부 보이는 상태를 유지한다. 빗나간 공격도 같은 동작을 재생하며 탐지와 피해 판정은 바뀌지 않는다.

`StealthEnemyVisual`은 본체를 `Entities`에 유지하고 `Territory / -1`에 그림자와 굴절을 그린다. `Map` 캡처에서 터렛 받침대와 CU가 복제되지 않도록 원래 위치와 굴절 위치 모두에서 시설 영역을 제외한다. `Territory`가 없으면 본체를 표시한다. 탐지 시 1초 동안 본체가 드러나고, 마지막 탐지자가 사라지면 2초 동안 다시 은신한다. 피격 직후에는 `_HitFlash`로 굴절을 줄이고 밝은 털이 짧게 번쩍인다. 탐지 상태에서는 추가로 어깨가 0.13초 동안 낮아졌다 돌아온다. 사망 페이드가 시작되면 눈빛과 그림자를 끄고 본체를 드러낸 뒤 서서히 지운다.

각 몬스터 프리팹의 `EnemyHitDeathVisual`에 연결한 파티클은 피격과 막타에 몸통에서 방출된다. 파편은 월드 공간에서 약 0.1~0.3초 동안 흩어지며 작아진다. 연속 피격 때 일반 적의 파편 방출 간격은 최소 0.075초다. 월드 X·Y 스케일 절댓값 중 큰 값이 9 이상인 적은 점멸과 파편을 각각 최소 0.18초 간격으로 재생하며, 점멸 강도와 몸체 젖힘은 설정의 65%와 60%로 줄인다. 각 적은 같은 파티클 시스템을 재사용하며, 이미 방출한 파편은 수명이 끝날 때까지 남는다. 자동 재생은 몬스터 프리팹에서 끄고, 독립 효과 프리팹에서 확인할 수 있다.

| 몬스터 | 피격 파편 |
| --- | --- |
| Slime, AntennaSlime, BomberSlime | 초록 젤 세 방울 |
| CannonSlime | 초록 젤 두 방울과 회보라색 포신 조각 하나 |
| GreenGolem | 방출할 때마다 몸통 안에서 좌우와 높이를 바꾼다. 같은 지점에서 회색 돌과 초록 광맥이 박힌 짙은 녹회색 돌을 섞어 네 조각을 뿌린다. 돌에 붙은 초록 광석 한 조각도 몸 가까이에서 짧게 튄다. 돌의 수명은 최대 0.175초다. |
| Troll, BattleTroll | 몸통 안에서 방출 위치를 바꾸며 회갈색 먼지 세 개를 낮게 퍼뜨린다. BattleTroll은 짧게 튀는 회색 조각 하나를 더한다. |
| GoblinDual, GoblinSpear, GoblinWarrior, GoblinMage | 근접형은 회청색 불꽃 세 점. GoblinMage는 회청색 두 점과 보라색 한 점을 서로 다른 방향으로 내보낸다. 불꽃은 약 0.16~0.22초 동안 보인다. |
| Mushroom, InfectiousMushroom, PartyMushroom, SpawnerMushroom | 각각 황토색, 연두색, 복숭아색, 연보라색 포자 세 개 |
| Treant, MushroomTreant, Stage1Boss | 몸통 안에서 방출 위치를 바꾼다. 몸통 색을 따온 거친 적갈색 껍질 세 조각이 몸 가까이에서 흩어지며 최대 0.17초 유지된다. 같은 몸통 스프라이트를 쓰는 MushroomTreant와 Stage1Boss도 이 효과를 공유한다. |
| PlantLeafer | 회전하는 초록 잎 두 조각 |
| BlackWolf | 피격 순간 본체가 드러나고 밝은 털이 짧게 번쩍임 |

체력이 0이 되면 서버가 `EnemyController.OnDeath()`를 먼저 호출해 소환형의 사망 소환 등 고유 반응을 처리한다. 그 다음 공유 사망 시각을 전송하고 이동 애니메이션·피격·콜라이더·Rigidbody 시뮬레이션을 멈춘 채 스프라이트를 페이드아웃한다. 페이드 시간 뒤 서버가 NetworkObject를 Despawn한다. 효과는 EnemyRoot에 붙어 파생 Variant가 상속한다.

현재 적용은 코드와 EnemyRoot 프리팹 연결 기준이다. Host/Client에서 비치명 피격 점멸, 사망 정지·페이드·Despawn, 소환사의 사망 소환 순서는 Play Mode에서 별도 확인해야 한다.

### 회복

PartyMushroom은 `EnemyHealAbility`에서 자신의 몸통을 기준으로 주변 Collider를 찾고, 자기 자신·비활성/사망·최대 체력인 대상을 제외한다. 표면 거리 검사를 통과한 가장 가까운 아군 한 마리를 선택한다. 이동 타깃은 전투 목표, `FacingTarget`은 치료할 아군으로 구분한다. 치료할 아군이 없더라도 전투 목표의 능력 범위에 닿으면 정지한다.

구슬이 실제 대상에 도착해야 `EnemyHealth.Heal()`이 호출된다. 대상이 먼저 최대 체력이 되거나 무효화되면 구슬은 제거된다. Play 시작 시 Health가 초기화되므로 시험 피해는 실행 후 적용한다.

### 소환

변태는 소환 `TryUse()`와 분리돼 소환 쿨타임을 소비하지 않는다. `OnTransformationAnimationFinished()`에서 Rigidbody 위치를 고정한 뒤 최초 소환부터 시도한다. 이후에는 공통 쿨타임마다 모션을 시작하고, `OnSummonAnimationEvent()`에서 생성하며, `OnSummonAnimationFinished()`에서 실행 잠금을 푼다.

현재 소환 Definition은 BomberSlime을 사용한다. 정면 타깃 방향으로 `spawnDistance`만큼 떨어져 생성하고, 여러 마리는 `spawnSpacing`으로 좌우 분산한다. 소환은 `EnemySummonGenerator`가 처리하며 일반 `EnemySpawnExecutor`나 SquadPreset을 재사용하지 않는다. 생성한 적은 Definition의 분대/타깃 규칙으로 독립적인 분대에 등록해 재검색할 수 있다.

변태 완료 상태에서 체력으로 죽었을 때 `OnDeath()`가 `SummonOnDeath()`를 실행한다. 추가 수량은 `deathSummonCount`이며 코드 기본값 5는 조정 가능한 값이다. 일반 소환은 파괴될 때까지 쿨타임마다 이어진다. 소환된 Bomber는 소환사가 죽어도 같이 제거하지 않는다.

현재 이 소환 경로는 일반 Executor 추적 목록에 등록하지 않으므로 그 목록 기반 비용/개체 수 집계와 구분한다. 공격인원 포화도 제외 데이터·소비 정책과 Match 종료 시 소환 적 전체 수명 연결까지 구현 완료로 보지 않는다.

### 암살자

BlackWolf의 Definition은 `Individual + PlayerOnly`다. 여러 탐지자가 등록돼 있으면 한 명이 해제돼도 탐지 상태를 유지하고, 마지막 탐지자가 빠지면 다시 비탐지 상태가 된다. 서버 판정은 `EnemyNetworkDetection`으로 동기화하고, `StealthEnemyVisual`이 이 상태에 따라 은신 표시를 전환한다.

`EnemyAssassinDamageRule`은 탐지 여부와 관계없이 `AttackSourceType.Player` 피해를 허용한다. `Turret`과 `Unknown` 출처는 거부한다. BlackWolf 루트의 `IgnoreFieldTurretTarget`은 필드 터렛 타깃 제외 표시다. 같은 규칙이 필요한 다른 적에도 루트에 이 컴포넌트를 붙일 수 있다. 소비자는 후보 Collider의 부모에서 `GetComponentInParent<IgnoreFieldTurretTarget>()`을 조회해 표시가 있는 후보를 제외해야 한다. 이 표시는 물리 검색·피해 판정·플레이어 탐지를 직접 바꾸지 않는다. 현재 터렛 후보 검색은 이 표시를 소비하지 않으므로 실제 조준 제외 연결은 후속 작업이다. 탐지/피격 API 제공과 다른 파트의 실제 소비를 구분한다.

## 프리셋과 비용

[SquadPresetCatalog](../../../Assets/Resources/Spawning/EnemySquadPresetCatalog.asset)에 등록된 15개 편성 중 [중간보스 전용 2개](stage1-boss-guide.md#스테이지별-중간보스-분대-설정)를 제외한 표다. `Composition.Weight`는 한 세트의 마릿수이고 `SelectionWeight`는 같은 Role 안에서의 프리셋 추첨 비중이다. Role 기본 추첨 비중은 Scene의 `SquadSelectionSettings.roleWeights`에서 설정하며, 기본값은 Patrol 4, Assault 2, Backline 2, Summon 2, Sustain 2, Ambush 1이다. 설정이 누락된 Role에도 이 기본값을 사용한다. 총 비용은 `Σ(Definition.SpawnCost × Composition.Weight)`로 계산한다.

| Role | Squad ID | 구성 | 마릿수 | 세트 비용 | Role 내 프리셋 선택 가중치 |
| --- | --- | --- | ---: | ---: | ---: |
| Patrol | SlimeHorde | Slime ×5 | 5 | 5 | 5 |
| Patrol | Normal | Slime ×4, GoblinSpear ×1 | 5 | 6 | 3 |
| Patrol | AntennaPatrol | AntennaSlime ×4, InfectiousMushroom ×2 | 6 | 6 | 4 |
| Assault | RushAssault | Slime ×3, GoblinDual ×1 | 4 | 5 | 5 |
| Assault | TrollRaid | InfectiousMushroom ×3, GoblinDual ×2, Troll ×1 | 6 | 10 | 3 |
| Assault | HeavyAssault | InfectiousMushroom ×4, GoblinWarrior ×1, BattleTroll ×1 | 6 | 10 | 2 |
| Backline | LeafVolley | Slime ×2, PlantLeafer ×1 | 3 | 5 | 5 |
| Backline | BacklineGuard | AntennaSlime ×3, Treant ×1, PlantLeafer ×1 | 5 | 9 | 3 |
| Backline | ArtilleryBackline | AntennaSlime ×3, GreenGolem ×1, CannonSlime ×1 | 5 | 11 | 2 |
| Summon | SummonEscort | Slime ×3, GoblinWarrior ×1, GreenGolem ×1, SpawnerMushroom ×1 | 6 | 15 | 1 |
| Sustain | GuardLine | Slime ×3, GoblinWarrior ×1 | 4 | 5 | 6 |
| Sustain | SustainLine | Slime ×3, GoblinWarrior ×1, Treant ×1, PartyMushroom ×1 | 6 | 11 | 4 |
| 밤 기습 (`Ambush`) | AssassinSquad | BlackWolf ×2 | 2 | 6 | 지정 요청 |

역할을 먼저 추첨하고, 그 역할에서 예산과 마릿수·셀 수용량을 만족하는 편성끼리 표의 가중치로 추첨한다. 예를 들어 Assault 세 편성이 모두 가능하면 RushAssault 50%, TrollRaid 30%, HeavyAssault 20%다. Summon은 SummonEscort만 있으므로 이 가중치로 역할 자체의 빈도를 낮출 수 없다.

현재 일반 편성 12개는 최소 점유율이 모두 0%다. 중간보스 처치에 따른 [단계별 해금 계획](stage1-enemy-role-and-threat.md#단계별-해금-계획)은 아직 적용하지 않았다. AssassinSquad는 밤에 미점유 지역에 있는 플레이어를 대상으로 하는 지정 요청으로 생성한다. 수치 변경 시 원본을 우선하고 표도 갱신한다. BomberSlime의 현재 Definition 비용 필드는 1이지만 일반 편성에는 넣지 않으며, 소환 시 Encounter 예산을 차감하지 않는다. 이를 비용 0으로 설정했다고 설명하지 않는다.

GoblinMage, Mushroom, MushroomTreant는 일반 편성에서 제외한다. BlackWolf는 밤 기습, BomberSlime은 소환, 중간보스 3종과 최종 보스는 각 전용 경로에서 등장한다. Role은 선택 비중을 위한 분류이며, 후열 정렬이나 별도 호위 행동을 자동으로 추가하지는 않는다.

## 새 몬스터 추가 순서

### 방향별 피격 콜라이더 설정

현재 [EnemyRoot](../../../Assets/Prefabs/Enemies/Base/EnemyRoot.prefab)의 기본 피격 구성은 `SpritePhysicsShapeSync`와 `PolygonCollider2D`가 아니다. EnemyRoot에는 루트의 [DirectionalCapsuleCollider2D](../../../Assets/Scripts/Shared/Physics/DirectionalCapsuleCollider2D.cs)가 있고, 이 컴포넌트가 자식 `HitBox`의 `CapsuleCollider2D`를 참조한다. 새 일반 몬스터 Variant는 이 Base 구성을 상속해 사용한다.

1. Variant의 `DirectionalCapsuleCollider2D`에서 Animator와 `Target Collider` 참조가 EnemyRoot의 Animator 및 자식 HitBox `CapsuleCollider2D`를 가리키는지 확인한다. 보통 Base 참조를 그대로 상속한다.
2. 몬스터 크기와 각 방향 스프라이트에 맞춰 `Down Shape`, `Up Shape`, `Left Shape`, `Right Shape`의 `offset`, `size`, `direction`을 Inspector에서 조정한다. 이 값은 HitBox 로컬 좌표 기준이다. 세로형 캡슐은 `Vertical`, 가로로 긴 캡슐은 `Horizontal`을 선택한다.
3. Animator의 이동 방향 파라미터가 `MoveX`·`MoveY`가 아니면 `Direction X Parameter`와 `Direction Y Parameter`를 Animator와 맞춘다. 컴포넌트는 파라미터로 방향을 판단하고, 방향별로 미리 설정한 캡슐 값을 적용한다. 스프라이트 Physics Shape를 읽거나 스프라이트 윤곽을 자동 복사하지 않는다.
4. 변태 후 고정된 피격 모양이 필요한 몬스터만 `Use Fixed Shape`를 켜고, 고정형 Animator State에 `FixedShape` Tag를 지정한 뒤 `Fixed Shape`의 `offset`, `size`, `direction`을 맞춘다. 일반 몬스터는 끈 상태로 둔다.

컴포넌트는 방향·형태가 바뀔 때만 캡슐 속성을 적용하고, 멈춰 Animator 방향 값이 0이 되면 마지막 방향을 유지한다. 따라서 걷기·공격의 매 프레임 윤곽을 따라가는 방식은 아니다. SpawnerMushroom은 `Use Fixed Shape`를 켜고 시설 모양의 `Fixed Shape` 값을 사용한다. 시설 Idle/소환 Animator State에는 `FixedShape` Tag가 있어야 하며, 변태 중에는 이동형 방향 캡슐을 쓰다가 시설 상태에 들어가면 고정형 값으로 전환된다.

`SpritePhysicsShapeSync`는 [PolygonCollider2D의 경로를 대표 Sprite Physics Shape로 바꾸는 별도 스크립트](../../../Assets/Scripts/Shared/Physics/SpritePhysicsShapeSync.cs)다. 현재 EnemyRoot 기반 새 몬스터 제작 절차에는 사용하지 않는다. 프로젝트에서 별도로 Polygon 피격 형태를 선택한 경우에만 해당 스크립트와 PolygonCollider2D를 함께 구성하고, 캡슐 방식과 혼용하지 않는다.

### 터렛 접촉용 몸체

[MeleeEnemy](../../../Assets/Prefabs/Enemies/Base/MeleeEnemy.prefab)의 `TurretBodyCollider`는 `EnemyHurtbox` 레이어의 비트리거 CapsuleCollider2D다. 기존 방향별 피격용 `HitBox`와 함께 사용한다. 근접 Variant에서 몸체 크기와 오프셋을 그림에 맞추고 이동용 발 콜라이더는 `EnemyFeetBox`에 둔다. 터렛 표적 탐색에는 발 콜라이더를 사용하며, 미사일 접촉과 폭발 피해에는 `EnemyHurtbox`를 사용한다. 여러 콜라이더가 폭발에 겹쳐도 같은 Enemy는 한 번만 계산한다.

### 제작·등록

1. [Base 프리팹](../../../Assets/Prefabs/Enemies/Base)에서 행동에 맞는 Variant를 만들고 `Runtime/<유형>/`에 둔다. 고유 능력이 필요할 때 Ability를 추가하고, 행동 전이가 다를 때 Controller를 확장한다.
2. SpriteRenderer와 방향별 클립을 연결하고, HitBox 자식의 `CapsuleCollider2D` 및 루트 `DirectionalCapsuleCollider2D`의 방향별 `offset`·`size`·캡슐 방향을 맞춘다. Rigidbody2D와 Animator Controller/Override도 확인한다. `activationRange` 기즈모로 접촉 거리와 효과 반경을 따로 확인한다.
3. 능력·Movement·Animation·Health·네트워크 컴포넌트 참조와 필요한 Animation Event를 연결한다. 런타임 Variant에는 임시 로컬 테스트 플래그를 남기지 않는다.
4. 투사체·FX는 별도 프리팹에 구성한다. 현재 캐넌 투사체 파일명은 `CannonPorjectile.prefab`이므로 참조 확인 시 실제 철자를 따른다. 이 문서 작업에서 에셋 이름을 변경하지 않는다.
5. EnemyDefinition의 고유 ID·Prefab·비용·SquadMode·TargetRule을 지정하고 EnemyCatalog에 등록한다. 체력·공격력·이동속도·거리 등 실제 값은 프리팹의 해당 컴포넌트에서 조정한다.
6. 적·투사체의 NetworkObject와 사용 중인 NetworkManager의 Network Prefab 목록을 등록한다. FX는 구현이 요청하는 프리팹 참조와 종료 이벤트를 확인한다.
7. 자연 등장시키려면 SquadPreset 구성과 SquadPresetCatalog에 등록한다. 일반 편성에 BomberSlime을 추가하지 않는다.
8. 로컬 한 마리, Host 생성·피해, Client 표현, 타깃 무효화·제거까지 확인한다. GUID·Prefab 참조와 `.meta`를 함께 보존한다.

## EnemyTest 조작 창

현재 씬에서 창을 여는 순서와 각 버튼의 의미는 [Enemy 테스트 씬 사용법](enemy-test-scene-guide.md)을 참고한다.

`Assets/Scenes/Tests/EnemyTest.unity`를 열고 `Tools > TeamHJD > The Developer > Enemy Test`를 실행한다. Play하면 Core `InitialStageNetworkBinding`의 `SinglePlayerHost`가 네트워크 연결과 Match 준비·시작을 진행한다. Host/Client 수동 버튼은 사용하지 않는다. `EncounterSceneConfiguration`이 시험 실행기 `Encounter Debug Spawner`를 기존 운영 연결 API에 전달한다. 이 씬의 Core 반복 스폰은 꺼 두었으므로 창에서 편성 요청을 실행한다. 테스트 조작은 EnemyTest 씬에만 허용한다. 운영 연결부와 기존 런처는 main 구성을 유지한다.

- **선택한 편성 요청**: 카탈로그의 Squad ID를 선택하고 기존 Core 요청 서비스에 전달한다.
- **현재 상황으로 편성 선택·요청**: 최신 전장·Region Snapshot과 Core 난수로 `EncounterRuntime`에서 예산을 계산하고 Planner가 상황별 편성을 선택한다.
- 두 경로 모두 `EncounterRuntime → SpawnCompositionPlanner → EnemySpawnExecutor`를 거쳐 실제 생성한다. 생성 상한은 요청당 최대 수이며, 정확한 생성 수나 전역 생존 수 제한이 아니다. 예산·완전한 편성·셀 수용량에 따라 적게 나올 수 있다.
- 창에는 실행기, Match, 실행기가 추적하는 생존 적 수, 지정 편성의 구성·비용, 최근 버튼 요청의 계획 수·실제 생성 수 또는 거부 사유를 표시한다. 상세 상황별 선택 기록은 Game Debugger와 Console을 함께 확인한다.
- **시험 씬 몬스터 전체 정리 · 소환물 포함**은 연결된 실행기와 같은 씬·같은 NetworkManager의 생성된 서버 몬스터를 제거한다. 소환사가 죽은 뒤 남은 봄버도 포함하며 사망 효과를 실행하지 않고 Despawn한다. 실제 플레이어·터렛·CU와 네트워크에 생성되지 않은 배치 개체는 대상이 아니다. 런처의 대기 중 생성 요청은 취소하지만 다른 도구의 반복 요청은 별도로 중지해야 한다. 운영용 `DespawnForMatch()`와 `TryClearSpawnedEnemies()`의 추적 대상은 그대로이며 창의 정리만 Editor 전용 경로를 사용한다. 생존 수 표시는 여전히 Executor의 요청 생성 적만 집계한다.
- **테스트 표적**: Hierarchy에서 `EnemyDamageTestTarget`을 선택하거나 창의 표적 필드에 연결하면 체력·피격 횟수·최근/누적 피해를 표시한다. 선택 표적 또는 현재 실행기가 속한 씬의 모든 테스트 표적을 초기화할 수 있다. Host의 Play Mode에서만 허용하며 실제 터렛·CU·플레이어 체력은 초기화하지 않는다.
- **몬스터 관찰**: Hierarchy에서 몬스터나 자식 HitBox를 선택하거나 창의 몬스터 필드에 연결한다. 체력·네트워크 생성 여부·배정 타깃·타깃 가능 여부·배정 인원·분대 대표 여부·남은 경로·속력·실제 연결된 능력의 활성/실행 여부·능력의 별도 방향 대상·탐지 상태를 0.5초마다 읽는다. 상태를 보기 위해 `CheckCondition()`·능력 실행·경로 계산을 호출하지 않는다. Client 표시가 Host와 같은 권위 상태를 보장하는 것은 아니다.
- **선택 몬스터에 피해 적용**: 관찰 몬스터를 선택하고 양수 피해량·공격자 종류를 지정한다. `현재 체력만큼 피해 · 사망 시험`은 현재 체력만큼 같은 피해 API를 요청한다. 두 버튼 모두 Host에서 같은 시험 씬의 생성된 몬스터에만 사용할 수 있고 `EnemyHealth.TryTakeDamage()`의 피격 허용·필드 정지 규칙을 따른다. 사망 시험도 규칙상 거부될 수 있으며, 허용되면 실제 사망 이벤트와 소환사의 사망 소환을 실행한다. 힐러 시험에서는 치료받을 아군을 선택해 일부 피해를 준 뒤 회복을 관찰한다.
- **개별 몬스터 기능 시험**: 카탈로그에 등록된 정의 중 하나와 시험 구역을 선택한 뒤 `지정 지점에 1마리 생성·관찰`을 누른다. 출현 지점과 초기 타깃은 직접 바꿀 수 있으며, 타깃을 비우면 분대가 자동 선택한다. 생성 성공 시 해당 몬스터를 Hierarchy에서 선택해 관찰 영역에 연결한다.
- 개별 시험은 Editor 전용 `EnemyTestSceneTools → EnemySpawnExecutor.Testing → Execute` 경로다. 프리셋·예산 계산을 생략하지만 기존 네트워크 생성·Match 시계 연결·Definition의 분대/집계 설정·생성 추적·정리는 그대로 사용한다. 타깃 유형과 포화도, 지점의 활성/Region 제한도 따른다. BlackWolf 같은 PlayerOnly 정의에는 터렛형 시험 표적을 지정할 수 없다. 실제 플레이어의 TargetableComponent를 연결하거나 초기 타깃을 비운다. 전체 Encounter 경로는 기존 두 편성 요청 버튼으로 검사한다.

`EnemyTestAreas` 아래에는 `01_Turret`, `02_Player` 관찰 구역이 있다. 각 구역은 반경 0인 SpawnPoint와 체력 1000의 박스 표적을 16유닛 간격으로 배치한다. Turret 표적은 `TargetType.Turret`·`Turret` 레이어, Player 표적은 `TargetType.Player`·`PlayerFeetBox` 레이어를 사용한다. Player 구역에서는 BlackWolf 같은 PlayerOnly 몬스터도 지정 표적을 공격할 수 있다. `선택 구역을 Scene 뷰에서 보기`로 이동하고 Gizmos를 켜면 구역 경계와 출현 지점→표적 연결을 확인할 수 있다. 벽으로 격리한 공간이 아니므로 다른 몬스터·플레이어의 접근은 기존 감지와 타깃 정책을 따른다. 두 출현 지점도 같은 씬의 일반 Encounter 후보에 포함된다.

박스의 유형은 `EnemyDamageTestTarget`의 `Target Type`에서 설정한다. `TargetableComponent`의 유형이나 GameObject 레이어만 바꾸지 않는다. Awake·체력 초기화·피격 시 테스터에 설정한 유형을 다시 적용하며, Play Mode에서 유형을 바꿨다면 창의 표적 초기화를 눌러 반영한다. Player 박스는 타깃 선택·감지·피해 기록을 시험하는 더미이며, 실제 플레이어의 조작·은신 해제용 감지 영역·네트워크 상태를 대신하지 않는다.

구역 재제작 도구는 EnemyTest Edit Mode의 `Tools > TeamHJD > The Developer > Configure Enemy Test Areas`다. 기존 구역 Root가 있으면 선택만 하며 수동 조정값을 덮어쓰지 않는다. 신규 제작 전에 현재 NavMesh의 출현/표적 위치와 완전한 연결 경로를 검사한다. 씬 저장은 제작자가 수행한다.

이 창은 요청부터 실제 생성까지 확인하고 테스트 표적과 몬스터 상태를 관찰하는 도구다. 생성 성공만으로 피해·재탐색·모든 능력·클라이언트 동작까지 검증됐다고 판단하지 않는다.

2026-11-14 Editor Host 확인: 초기 자동 생성 0마리, 카탈로그 8개 표시, 지정 편성과 상황별 요청에서 각각 계획 6마리·실제 생성 6마리, 요청 생성 적 정리 후 추적 수 0을 확인했다. 창의 버튼 처리 메서드를 실행해 같은 결과 표시도 확인했다. Client와 실제 전투 동작은 이번 확인에 포함하지 않았다.

같은 날 추가 확인: Edit Mode와 Host 시작 전 초기화 버튼 비활성, 선택 표적의 25 피해 표시 후 체력 100/100·피격 기록 0 복원, 현재 씬의 테스트 표적 7개 전체 초기화, 생성된 슬라임의 자식 HitBox 선택 시 본체의 타깃·경로·능력 표시를 확인했다. 표적 피해는 검증 코드에서 직접 적용했으므로 몬스터 공격에 의한 피해 전달 검증과 구분한다.

개별 시험·구역 추가 당시에는 정의 19개와 구역 3개 표시, GoblinSpear 1마리의 지정 지점 생성·초기 표적 배정, 실제 공격으로 시험 표적 체력 1000→475 및 피격 35회, PlayerOnly 정의의 터렛형 표적 거부, 비활성 출현 지점 거부, 정리 후 추적 수·타깃 배정 인원 0을 확인했다. 창의 소환 버튼 처리로 SpawnerMushroom을 생성하고 자동 관찰 선택까지 확인했다. 당시 구역 추가로 시험 표적이 10개가 됐으며, 현재 저장된 EnemyTest 씬의 구역은 `01_Turret`과 `02_Player` 두 개다.

2026-11-15 Host 확인: 피해 버튼으로 GoblinSpear 체력 70→60 및 회복 가능 상태 전환을 확인했다. 당시 암살자 피격 규칙에서는 비탐지 상태의 Player 피해 거부와 탐지 중 Turret 피해 거부·Player 피해 허용을 확인했다. 소환사의 변태 완료·소환 방출 콜백을 검증 코드에서 호출해 사망 시험을 준비했으며, 사망 피해 버튼으로 부모가 제거되고 봄버가 2→7마리로 늘어나는 것을 확인했다. 전체 정리 버튼 처리 후 같은 씬의 네트워크 몬스터·요청 생성 추적 수·타깃 배정 인원이 모두 0이었다. 이는 정리·피해 경로 확인이며 애니메이션 클립의 이벤트 타이밍 전체 검증은 아니다.

## 검증과 남은 작업

이번 통합 기준 커밋은 `57c364e65`다. 해당 시점의 검증을 모든 이후 에셋 변경에 대한 보장으로 확대하지 않는다.

| 종류 | 확인한 범위와 결과 |
| --- | --- |
| 정적/컴파일 | 병합 충돌 12개 해결, Unity 6000.3.23f1 컴파일 오류 0, Initial_Stage 중복 fileID 없음, Region Binding 유지 |
| 편성/예산 | SquadAutomaticPlanningTests 60, SpawnBudgetPolicyTests 25, EncounterPipelineBudgetTests 10, EncounterSceneBindingTests 5, SpawnPointSpatialPolicyTests 12: 112건 통과 |
| 능력/탐지 | EnemyAbilityTests 10건 중 7건 통과, EnemyDetectionTests 4건 통과. 전체 집계 126건 중 123건 통과 |
| 남은 테스트 불일치 | 기존 EnemyAbilityTests 3건은 삭제된 Runtime/Slime·SlimeTest 경로와 현재 0.35인 Slime 사거리에 옛 1.0 기대값을 사용함. 테스트를 통과시키려고 프리팹 수치를 되돌리지 않았음 |
| 수동 확인 | 작업자가 개발 과정에서 근접/발사체 피해, 폭발 FX, 회복 구슬, 소환, 탐지 상태/Host 동작을 확인했고 병합 후에도 정상 동작한다고 보고함. 자동 통합 테스트 통과나 모든 몬스터·조건의 망라 확인과 구분 |
| 미실행 | 이번 병합 뒤 Windows Development Build 및 두 실행 파일의 전체 멀티 인수는 수행하지 않음 |

후속 작업:

- 실제 운영 소비자 분리, Core의 반복 요청 시점/주기 정책 연결. 현재 테스트런처가 운영 계약도 구현하고 있으며, Core가 게임 중 계속 요청하는 Director를 이번 브랜치에서 완성한 것은 아니다.
- 감지 반경 Player 우선 전환과 지속 경로 갱신의 프리팹 설정 및 Host/Client 검증. 동작과 설정은 [Enemy 시스템 가이드](enemy-system-guide.md)를 따른다. 타깃별 공격인원 포화도와 프레임당 경로 계산 수 제한은 후속 작업이다.
- 은신 셰이더, 감지자/공격자 API의 Player·Turret 소비 인수, Mage 감속 수신자의 적용 범위 확인.
- 소환 적의 Match 수명·집계 경계, 새 능력/회복 구슬/소환 상태 등의 공용 시간·체크포인트 지원 확인.
- 에셋 등록과 실제 편성의 차이 정리, 임시 스탯·비용·가중치 플레이 밸런싱, 오래된 테스트 fixture 갱신과 Windows/멀티 인수.
