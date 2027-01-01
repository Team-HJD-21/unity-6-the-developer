# Player 레벨·경험치 API

Player 담당은 이영빈이다.

구현 상태: 코드와 프리팹 연결 추가, C# 컴파일 확인. Unity 실제 처치·HUD·Host/Client 실행 확인은 남아 있다.

## 현재 규칙

- 레벨 1, 경험치 0에서 시작한다. 실제 적 사망 시 종류별 XP를 같은 전장의 활성 Player 객체 모두에게 지급한다. 공용 포탑·플레이어 무기·설치물의 처치를 구분하지 않는다.
- 캠페인의 누적 XP는 Lv.2부터 Lv.13까지 차례로 500 / 1,250 / 2,500 / 5,500 / 10,000 / 16,500 / 24,500 / 34,500 / 46,500 / 62,000 / 78,000 / 95,000이다. 이후에는 임시로 레벨당 17,000 XP를 사용한다. 기본 최대 레벨은 100이다. 큰 보상은 여러 레벨 상승과 남은 XP를 함께 계산한다. 최대 레벨에서는 바를 채우고 `XP MAX`를 표시한다.
- 누적 XP 표는 `PlayerExperienceState.Campaign`, 최대 레벨은 `PlayerExperience`에서 설정한다. 레벨업 자동 스탯 지급은 하지 않는다. `PlayerBaseStats`가 달성 레벨을 읽고 **보상받기 또는 모두 받기 클릭 시** 2레벨부터 1회씩 스탯 포인트를 지급한다. 모두 받기는 현재 레벨까지의 미수령 보상을 일괄 수령한다. [기본 스탯·레벨 보상 API](player-base-stats-api.md). 스킬 토큰의 별도 지급 규칙은 [스킬 트리 API](player-skill-tree-api.md)를 따른다.
- 지급 대상은 적과 같은 Unity Scene, 같은 Match ID, 필드에 있는 Player다. 우주선 내부·종료된 Match·비활성 Player에는 지급하지 않는다. 생존 여부로 제외하지 않는다. 아직 Match에 연결하지 않은 독립 Feature 시험은 빈 Match ID끼리 동작한다.
- 거리 분배나 마지막 타격자 판정은 없다. 일반 제거·Despawn만으로 보상하지 않으며 한 활성 수명에서 실제 사망 한 번만 지급한다.

## 호출 흐름과 소유 범위

`EnemyHealth.Died` → `PlayerEnemyExperienceReward` → `PlayerExperience.ShareEnemyExperience` → 각 Player의 `PlayerExperienceState` → `Changed` / `LevelChanged` → `PlayerExperienceView`.

Enemy와 Core의 C#은 변경하지 않았다. Player 영역의 보상 어댑터를 `EnemyRoot.prefab`에 하나 배치했으며 Moving/Melee/Ranged 프리팹은 이를 상속한다. 생성기가 기록한 `CheckpointEnemyType`으로 `PlayerEnemyExperienceReward.RewardFor`에서 보상을 정한다. 생성기 ID가 없는 수동 배치 적은 프리팹의 `_experienceReward`를 사용한다. 이 값이 0이면 지급하지 않는다. 별도 적 프리팹을 만들면 어댑터 상속/배치도 확인한다.

네트워크에서는 서버의 실제 사망만 보상한다. 어댑터는 기존 사망 후 Despawn 구독보다 앞선 `OnEnable`에서 연결한다. 서버가 보상값과 Match ID를 `SendTo.NotServer` RPC로 보내며 서버 자신의 Player 원본도 직접 갱신한다. Host는 RPC를 중복 수신하지 않는다. Client가 XP 지급을 요청하는 RPC는 없다.

이 경로는 현재 활성 actor에 처치 보상을 전달하는 기능이다. 개인 성장 저장은 `GrowthSaveService`가 관리한다. 처치 보상 RPC는 늦은 참가·재접속 시 누적 XP를 다시 보내지 않는다. 서버·Client가 같은 네트워크 적 프리팹과 컴포넌트 구성을 사용해야 한다.

## 데모 보상 기준

| 종류 | 대상 | XP |
| --- | --- | ---: |
| 일반 | 아래 목록에 없는 생성기 ID | 10 |
| 강적 | BlackWolf, CannonSlime, GoblinMage, PartyMushroom, Treant, Troll | 15 |
| 정예·중간 보스 | BattleTroll, GreenGolem, SpawnerMushroom, SlimeKing, SlimeQueen, GoblinMageMidboss | 300 |
| 스테이지 1 최종 보스 | Stage1Boss | 1,000 |

일반 1,800마리, 강적 480마리, 정예·중간 보스 120마리라면 필드에서 61,200 XP로 Lv.10, 최종 보스 처치 후 62,200 XP로 Lv.11이다. 이 수는 밸런스 계산용 가정이다.

## 공개 값과 이벤트

| API | 의미 |
| --- | --- |
| `Level`, `TotalExperience` | 현재 레벨, 누적 XP |
| `ExperienceInLevel`, `RequiredExperience`, `Progress` | 현재 레벨 내 XP, 다음 레벨 요구량, 0~1 진행도 |
| `IsMaximumLevel` | 최대 레벨 여부 |
| `MaximumLevel`, `RemainingToNextLevel` | 설정된 최대 레벨, 다음 레벨까지 남은 XP |
| `CanGrantExperience` | 현재 로컬/Host·필드 시간 조건에서 XP 지급 가능한지. 디버그 버튼도 같은 조건을 사용한다. |
| `AddExperience(int)` | 독립 로컬 또는 현재 권위 Player에 보상 적용. 음수·0·최대 레벨은 거부하며 Client 임의 호출은 거부한다. |
| `HighestStage` | 공식 필드 중 가장 높은 도달 스테이지. 스킬 해금에서 사용한다. |
| `Changed` | XP 적용, 최고 도달 스테이지 변경 또는 저장 복원 후 표시 갱신 |
| `LevelChanged(int previous, int current)` | 보상으로 레벨이 실제 바뀌었을 때 한 번 통지. 복원 시 재발행하지 않는다. |

## HUD와 체크포인트

HP 아래 사다리꼴은 기존 HP 프레임 스프라이트의 빈 장식 영역이었다. `InitialStagePlayerHUD.prefab` 안에 XP 채움 Image·RectMask2D·텍스트를 미리 배치했다. `PlayerExperienceView`는 기존 `StagePlayerVitalsView`에 연결된 로컬 actor를 그대로 따라간다. 임의 Player 검색이나 런타임 UI 오브젝트 생성은 하지 않는다. 하단 바 오른쪽에는 현재 레벨의 진행률을 소수점 한 자리까지 버림해 표시한다. 상태창에서는 현재 레벨 내 XP와 다음 레벨 요구량을 확인한다.

레벨은 초상화 바로 아래 `PImg/Player Level Badge`의 76×28 배지에 표시한다. 청록색 얇은 테두리·어두운 배경·`LV` 표제·흰색 숫자를 Image/TMP 오브젝트로 미리 배치했다. 기존 `_levelText` 참조는 유지하고 숫자만 `01`, `02`, … 형식으로 갱신한다. 세 자리 이상은 그대로 표시하며 작은 배지 안에 맞도록 숫자 Text의 자동 크기 조절을 사용한다. HP·XP 바와 캐릭터, XP 숫자의 위치는 바꾸지 않는다. 추가 Graphic은 모두 Raycast Target을 꺼 입력을 가로채지 않는다.

`PlayerExperience.Checkpoint.cs`는 기존 actor 체크포인트 참여자 수집 경로에 연결된다. v3는 Player ID, 레벨 상한, 누적 XP, 최고 도달 스테이지를 저장한다. v1은 당시 선형 곡선, v2는 이전 캠페인 표로 레벨과 진행률을 계산해 새 경험치 표로 옮긴다. 최고 도달 스테이지는 v1만 1에서 시작한다. 섹션은 **Progression**이며 Core 기본 복원 정책은 이 범주를 되감지 않아 현재 성장을 유지한다. Progression 복원을 명시적으로 허용하면 저장값을 복원하고 화면만 갱신한다. 파일 IO·저장 순서는 Core가 소유한다. 레벨 상한이 다르거나 저장 범위를 벗어난 값은 복원하지 않는다.

## 확인 범위

`PlayerExperienceTests`에서 곡선과 보상, `PlayerProgressionInstallationRuntimeTests`에서 이전 저장 이관과 복원 취소, `PlayerStatusPanelTests`에서 게이지와 해금 조건 표시를 검사한다.

Unity에서 확인할 항목:

1. 일반 적 50마리 처치 후 배지에 `LV 02`, 경험치에 `XP 0.0%`가 표시되는지.
2. 공용 포탑 처치도 지급되고, 살아 있는 적 제거에는 지급되지 않는지.
3. Host/Client 각각 같은 전장 Player에 한 번씩 지급되며 다른 Match·우주선 Player는 제외되는지.
4. 로컬 actor 교체·HUD 재활성화 시 이전 구독이 해제되고 현재 actor의 값이 보이는지.
5. 체크포인트 기본 되감기에서는 현재 XP를 유지하고, 명시적인 Progression 복원에서는 저장값을 읽는지.
