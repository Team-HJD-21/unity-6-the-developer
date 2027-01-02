# Stage 1 몬스터 역할과 위협도

프리팹 기준 `42138e24a` · 스폰 비용 변경 반영 · [콘텐츠 가이드](stage1-enemy-content-guide.md) · [편성 및 예산](encounter-planning-guide.md) · [보스 가이드](stage1-boss-guide.md)

**일반 스쿼드 12개에 몬스터 14종을 편성했다.** [구성 및 역할별 가중치](stage1-enemy-content-guide.md#프리셋과-비용)와 [단계별 해금](#단계별-해금)을 적용했다.

## 분류 기준

[카탈로그](../../../Assets/Data/Enemies/Spawning/EnemyCatalog.asset)의 23종을 Unity 에디터에서 열어 [런타임 프리팹](../../../Assets/Prefabs/Enemies/Runtime)의 상속값, 덮어쓴 값, 연결된 투사체와 소환 대상을 확인했다. [프리셋](../../../Assets/Data/Enemies/Spawning/SquadPresets)과 [행동 코드](../../../Assets/Scripts/Features/Enemy/Runtime)를 기준으로 실제 사용 조건을 대조했다. 위협도는 편성에서 맡는 역할을 기준으로 정했으며 플레이 중 측정한 사망률이나 처치 시간은 반영하지 않았다.

| 등급 | 편성에서 보는 기준 | 일반 편성 종수 |
| --- | --- | ---: |
| T1 | 다수를 한 번에 상대하는 재미를 만드는 기본 근접 | 3종 |
| T2 | 공격 빈도·사거리·체력 중 한 가지로 근접 압박을 강화 | 3종 |
| T3 | 전열 유지, 강타, 원거리 공격 또는 회복으로 싸움을 길게 만듦 | 4종 |
| T4 | 높은 내구도·큰 단발 피해·광역 공격으로 우선 대응을 요구 | 3종 |
| T5 | 한 개체가 추가 물량을 만들어 웨이브 전체 난도를 바꿈 | 1종 |

- **기본총 발수**는 [플레이어 프리팹](../../../Assets/Prefabs/Player/Player.prefab)의 기본총 1발 13 피해, 탄환 1개를 기준으로 각 개체의 최대 HP를 13으로 나눠 올렸다. 강화·치명타·회복·빗나감이 없는 경우다. 과잉 피해는 다음 개체로 넘기지 않는다.
- **거리**는 일반적으로 몸통과 대상 콜라이더 사이의 발동 간격이다. 이속은 초당 이동 유닛, 쿨타임은 초 단위다. [이동 컨트롤러](../../../Assets/Scripts/Features/Enemy/Runtime/Controllers/MovingEnemyController.cs)는 능력 조건이 맞으면 멈춰 사용을 시도한다. [쿨타임](../../../Assets/Scripts/Features/Enemy/Runtime/Abilities/EnemyAbility.cs) 외에도 이동, 모션, 탄의 비행이 적용되므로 매번 그 간격으로 명중한다고 볼 수 없다.
- **접촉 피해**는 아래 비보스 19종 모두 플레이어에게 10이다. [접촉 판정](../../../Assets/Scripts/Features/Enemy/Runtime/Abilities/EnemyContactDamage.cs)은 진입 시에만 발생하고 같은 몬스터가 같은 플레이어에게 다시 줄 때 최소 0.5초가 필요하다. 계속 겹쳐 있어도 주기적으로 들어가지 않는다. 회복·소환형도 접촉 피해가 있다.
- **가속도**는 비보스 기본 8, SpawnerMushroom 6, BlackWolf 10이다. 피격 시 기본 넉백 거리는 0.3이며 Slime 0.65, AntennaSlime 0.6, CannonSlime 0.4, BomberSlime 0.5다. 실제 밀리는 거리는 크기와 장애물, 고정 상태에 따라 달라진다.

## 일반 스쿼드 구성원 14종

| 몬스터 | 위협 | 역할 | 비용 | HP | 기본총 발수 | 이속 | 피해·효과 | 거리 | 쿨타임 | 행동과 분류 근거 |
| --- | :---: | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| Slime | T1 | 기본 물량 | 1 | 50 | 4 | 5 | 10 | 0.35 | 1.1 | 근접 기준종. 피격 시 기본 넉백이 0.65로 가장 크다. |
| AntennaSlime | T1 | 강화 물량 | 1 | 60 | 5 | 5 | 12 | 0.4 | 1 | 슬라임보다 체력 10, 피해 2가 높다. 별도 탐지 스킬은 없다. |
| InfectiousMushroom | T1 | 버티는 물량 | 1 | 80 | 7 | 5 | 8 | 0.4 | 1.3 | 비용 1 중 체력이 가장 높다. 감염이나 독 효과는 없다. |
| GoblinDual | T2 | 근접 연타 | 2 | 70 | 6 | 5 | 8 | 0.35 | 0.7 | 이동 속도는 슬라임과 같다. 붙어 있는 동안 0.7초 간격으로 공격을 시도한다. |
| GoblinSpear | T2 | 긴 사거리 근접 | 2 | 70 | 6 | 5 | 15 | 0.9 | 1.4 | 일반 근접 중 가장 긴 거리에서 단일 대상을 찌른다. 관통 효과는 없다. |
| GoblinWarrior | T2 | 전열 유지 | 2 | 120 | 10 | 5 | 12 | 0.45 | 1.2 | 근접 피해는 안테나 슬라임과 같지만 체력이 두 배다. 소환 버섯과 함께 등장한다. |
| Treant | T3 | 고체력 근접 | 3 | 150 | 12 | 5 | 15 | 0.65 | 1.8 | 높은 체력으로 사격을 견딘다. 최종 보스도 이 종을 소환한다. |
| Troll | T3 | 근접 강타 | 3 | 150 | 12 | 5 | 22 | 0.65 | 1.7 | 트렌트와 체력·거리가 같고 한 번에 7 더 강하게 때린다. |
| PlantLeafer | T3 | 단일 원거리 | 3 | 50 | 4 | 5 | 10 | 3 | 1.5 | 발사 모션의 이벤트에서 속도 3의 직선탄을 쏜다. 4발이면 처치할 수 있다. |
| PartyMushroom | T3 | 단일 회복 | 3 | 50 | 4 | 5 | 회복 10 | 3 | 2.5 | 자신을 제외하고 가장 가까운 부상 아군을 찾아 유지한다. 속도 3의 회복탄이 도착해야 회복된다. |
| BattleTroll | T4 | 중형 강타 | 4 | 180 | 14 | 5 | 25 | 0.75 | 1.7 | 일반 근접 최대 단발 피해. 공격은 단일 대상이며 보스 패턴은 없다. |
| GreenGolem | T4 | 고체력 전열 | 4 | 220 | 17 | 5 | 20 | 0.55 | 1.8 | 일반 최고 체력으로 사격을 오래 받아낸다. 직접 도발하거나 아군 피해를 대신 받는 능력은 없다. |
| CannonSlime | T4 | 광역 포격 | 4 | 60 | 5 | 5 | 15 | 3 | 2 | 속도 2의 느린 포탄이 명중하면 반경 2에 피해를 준다. 직격 대상에게 중복 피해를 주지 않는다. |
| SpawnerMushroom | T5 | 고정 소환 | 6 | 20 | 2 | 5 | 소환 2 | 5 | 5 | 거리 5에서 변태를 시작하고 고정된다. 완료 후 봄버를 2마리씩 소환하고 죽을 때 5마리를 추가 요청한다. |

**SpawnerMushroom은 변태 완료 시점이 분기점이다.** [변태 컨트롤러](../../../Assets/Scripts/Features/Enemy/Runtime/Controllers/EnemySummonController.cs)가 완료 전에 죽으면 사망 소환을 건너뛴다. 완료 후에는 [소환기](../../../Assets/Scripts/Features/Enemy/Runtime/Networking/EnemySummonGenerator.cs)의 개별 생존 상한이 0으로 설정되어 있어 이 상한을 적용하지 않는다. 한 번 소환하고 죽으면 봄버가 총 7마리, 두 번 소환하고 죽으면 9마리까지 생성 요청된다. 본체는 기본총 2발이지만 변태를 허용했을 때의 위협을 T5로 평가했다.

## 일반 편성에서 제외한 5종

| 몬스터 | 위협 | 역할 | 비용 | HP | 기본총 발수 | 이속 | 피해·효과 | 거리 | 쿨타임 | 행동과 분류 근거 |
| --- | :---: | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| GoblinMage | T4 | 감속 사격 | 3 | 70 | 6 | 5 | 12 | 3.5 | 1.8 | 속도 3.5의 마법구가 직격하면 감속을 받을 수 있는 대상에게 2초간 속도 ×0.8을 요청한다. 속박은 없다. |
| Mushroom | T1 | 예비 물량 | 1 | 70 | 6 | 5 | 10 | 0.4 | 1 | 일반 프리셋 미편성. 근접 단일 공격만 하며 별도 회복 효과가 없다. |
| MushroomTreant | T3 | 예비 전열 | 2 | 135 | 11 | 5 | 14 | 0.5 | 1.5 | 일반 프리셋 미편성. 최종 보스와 외형을 공유하지만 단일 근접 공격만 사용한다. |
| BlackWolf | T4 | 야간 암살 | 3 | 80 | 7 | 8 | 12 | 0.5 | 1 | 밤 기습 2마리. 플레이어만 추적하며 0.3초 준비 후 사거리를 다시 확인한다. 플레이어 출처의 공격만 허용한다. |
| BomberSlime | T3 | 소환 자폭 | 1 | 40 | 4 | 5 | 20 | 1 | 1회 | 지정 대상이 반경 1 안에서 유효해야 폭발한다. 플레이어와 터렛에 각각 한 번씩 범위 피해를 준 뒤 제거된다. |

- **GoblinMage**는 `BacklineGuard`와 `SustainLine`에서 제외했다. 66% 중간보스 `GoblinMageMidboss`와 별개의 정의다.
- **Mushroom과 MushroomTreant**는 현재 15개 프리셋에 없다. 두 종 모두 자동으로 일반 풀에 추가하지 않고 예비 후보로 남긴다.
- **BlackWolf**는 [야간 이벤트](../../../Assets/Scripts/Features/Enemy/Encounter/Planning/Events/NightAssassinSpawnPolicy.cs)의 `AssassinSquad` 전용이다. [피격 규칙](../../../Assets/Scripts/Features/Enemy/Runtime/Health/EnemyAssassinDamageRule.cs)상 터렛 화력으로 처리할 수 없다.
- **BomberSlime**은 정의 비용이 1이지만 버섯이 소환할 때 일반 스폰 예산을 추가 차감하지 않는다. [자폭 판정](../../../Assets/Scripts/Features/Enemy/Runtime/Abilities/EnemyExplosionAbility.cs)은 상속 거리 0.3 대신 폭발 반경 1을 쓰고, 플레이어는 발 콜라이더와 발 피벗을 확인한다.

## 보스 4종

[Stage 1 설정](../../../Assets/Resources/Spawning/StageSettings/Stage_1.asset)의 중간보스 두 슬롯과 최종전을 별도로 구분했다. 아래 비용은 정의에 저장된 값이다. 보스의 위협도를 일반 스폰 비용과 직접 비교하지 않는다.

| 몬스터 | 등장 | 역할 | 비용 | HP | 이속 | 접촉 | 핵심 패턴과 수치 |
| --- | --- | --- | ---: | ---: | ---: | ---: | --- |
| SlimeKing | 33% | 근접·지면 압박 | 3 | 1200 | 5.2 | 8 | 몸통 가시 24, 쿨타임 2.5초. 지면 가시 거리 13, 쿨타임 3.8초. 협동 도약 충격파 16. 광폭화 시 가시 32 |
| SlimeQueen | 33% | 탄막·회피 | 3 | 900 | 4.2 | 5 | 기본탄 12, 거리 16, 쿨타임 2.1초. 예측 사격과 분열탄을 사용한다. 광폭화 시 피해 16, 거리 18, 분열 4발에서 12발로 증가 |
| GoblinMageMidboss | 66% | 이동 방해·광역 마법 | 3 | 2000 | 7 | 10 | 기본탄 22, 거리 15, 쿨타임 1.5초. 마법진 24, 순간이동과 마력 폭풍 사용. HP 50%에서 광폭화하면 이속 8.5, 거리 18, 쿨타임 1.15초 |
| Stage1Boss | 최종전 | 돌진·광역·소환 | 2 | 6000 | 3 | 20 | 휩쓸기 40, 땅 구르기 70, 돌진 속도 10. Treant 최대 6마리 생존. 직접 소환한 적 생존 시 받는 피해 ×0.5, 탈진 시 ×1.5 |

## 일반 스쿼드 한 세트 비교

기본총 발수는 개별 몬스터의 필요 발수를 합산했다. 전투 중 회복량과 추가로 소환되는 봄버는 제외했다. SummonEscort는 터렛만 지정한다. 나머지 일반 편성은 시설을 먼저 찾고 플레이어를 감지하면 목표를 바꿀 수 있다. 역할에 따른 자동 대형 정렬이나 호위 동작은 없다.

| 스쿼드 | 구성 | 마리 | 비용 | 총 HP | 기본총 발수 |
| --- | --- | ---: | ---: | ---: | ---: |
| SlimeHorde | Slime ×5 | 5 | 5 | 250 | 20 |
| Normal | Slime ×4, GoblinSpear ×1 | 5 | 6 | 270 | 22 |
| RushAssault | Slime ×3, GoblinDual ×1 | 4 | 5 | 220 | 18 |
| LeafVolley | Slime ×2, PlantLeafer ×1 | 3 | 5 | 150 | 12 |
| GuardLine | Slime ×3, GoblinWarrior ×1 | 4 | 5 | 270 | 22 |
| AntennaPatrol | AntennaSlime ×4, InfectiousMushroom ×2 | 6 | 6 | 400 | 34 |
| TrollRaid | InfectiousMushroom ×3, GoblinDual ×2, Troll ×1 | 6 | 10 | 530 | 45 |
| BacklineGuard | AntennaSlime ×3, Treant ×1, PlantLeafer ×1 | 5 | 9 | 380 | 31 |
| SustainLine | Slime ×3, GoblinWarrior ×1, Treant ×1, PartyMushroom ×1 | 6 | 11 | 470 | 38 |
| HeavyAssault | InfectiousMushroom ×4, GoblinWarrior ×1, BattleTroll ×1 | 6 | 10 | 620 | 52 |
| ArtilleryBackline | AntennaSlime ×3, GreenGolem ×1, CannonSlime ×1 | 5 | 11 | 460 | 37 |
| SummonEscort | Slime ×3, GoblinWarrior ×1, GreenGolem ×1, SpawnerMushroom ×1 | 6 | 15 | 510 | 41 |

지역 예산 5와 5마리 이상의 배치 여유가 있으면 Patrol, Assault, Backline, Sustain을 모두 선택할 수 있다. SustainLine은 지역 예산 11, SummonEscort는 15부터 후보가 된다. 최초 편성 비용과 별도로 소환된 봄버 수를 기록해야 실제 전투 물량을 비교할 수 있다.

## 단계별 해금

일반 자동 편성은 [Stage 1 설정](../../../Assets/Resources/Spawning/StageSettings/Stage_1.asset)의 목록을 따른다. 33%와 66%에 등장하는 중간보스 분대를 각각 전원 처치하면 다음 자동 요청부터 아래 편성을 추가한다. 점유율이 하락해도 해금된 편성을 유지한다.

| 해금 시점 | 추가 편성 | 누적 편성 수 |
| --- | --- | ---: |
| 시작 | SlimeHorde, Normal, RushAssault, LeafVolley, GuardLine | 5 |
| 슬라임 킹과 퀸 모두 처치 | AntennaPatrol, TrollRaid, BacklineGuard, SustainLine | 9 |
| 고블린 메이지 중간보스 처치 | HeavyAssault, ArtilleryBackline, SummonEscort | 12 |
