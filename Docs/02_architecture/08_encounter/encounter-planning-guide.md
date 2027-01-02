# Encounter 편성·예산 가이드

수정일: 2026-11-15
상태: #540 통합 브랜치의 현재 구현과 조정 지점. 최종 난이도 Director 또는 반복 요청 주기 확정 문서가 아니다.

[문서 목차](../../README.md) · [Enemy 구조](enemy-system-guide.md) · [콘텐츠·편성 목록](stage1-enemy-content-guide.md) · [공간 분산](spatial-spawn-distribution.md) · [명시적 생성 origin](encounter-spawn-origin-api.md)

## 전체 흐름과 역할

```mermaid
flowchart TD
    Core[Core: Match·전장·지역·환경·난수] --> Bridge[EncounterSceneBinding: 기존 계약 소비]
    Config[EncounterSceneConfiguration: 씬 실행기·환경 Profile] --> Bridge
    Region[RegionSceneBinding.Source.Snapshot] --> Bridge
    Bridge -->|RequestSpawn| Runtime[EncounterPipeline: 검증·전체 예산 산출]
    Runtime --> Mode{편성 요청 종류}
    Mode -->|고정 Order| Fixed[지정 프리셋의 완전한 세트]
    Mode -->|상황별 선택| Area[지점별 최근접 유효 Turret 선택]
    Area --> Unlock[중간보스 처치 상태로 자동 편성 후보 선별]
    Unlock --> Strategy[배치 가능한 타깃 셀별 전장 전략 판정]
    Strategy --> Group[타깃 셀별 공유 예산]
    Group --> Policy[전략별 역할 비중 + Core 난수]
    Fixed --> Planner[SpawnCompositionPlanner: 비용·수량·공간 제약]
    Policy --> Planner
    Planner --> Instructions[SpawnInstruction 목록]
    Instructions --> Executor[EnemySpawnExecutor: 서버 실제 생성]
    Executor -->|실제 생성만 RecordExecuted| History[분산 이력·진단 결과]
```

- Core는 전장 원시 자료·지역 점유·날씨/시간·권한·난수/취소 수명을 제공한다. 구체 몬스터 편성과 Instantiate는 Enemy가 담당한다.
- `EncounterPipeline`은 일반 C# 클래스다. Match ID·명시 Executor·SquadPresetCatalog·EncounterBudgetSettings를 생성자로 받는다. 씬에 컴포넌트로 붙이거나 Core가 이 구체 타입을 직접 참조한다고 설명하지 않는다.
- `SpawnCompositionPlanner`는 Definition 비용과 편성·상황·배치 제약으로 생성 명령을 만든다. NGO 객체를 만들지 않는다.
- `EnemySpawnExecutor`는 실행 시점의 지점 상태·정의·서버 권한을 다시 확인하고 생성·분대 등록·사망/제거를 추적한다. 실제 생성 결과만 Planner 이력에 반영한다.
- Host의 [MatchEncounterProduction](encounter-production-api.md)이 정규 생산을 예약하고 자동 편성을 요청한다. SceneBinding은 Match 연결과 Field 시간 전달을 담당한다. [운영 연결과 시험 경로](encounter-runtime-and-testing.md)를 참고한다.

## 이벤트 스폰

`EncounterPlanner`는 Match마다 `EncounterEventRegistry`를 소유한다. SceneBinding은 Inspector 설정과 요청 서비스를 연결하고 Pipeline은 실행을 조율한다. 새 이벤트는 `IEncounterEventPolicy`를 구현하고 `EncounterEventRegistry.RegisterDefaults`에서 등록한다. 같은 인스턴스로 조건 검사, 대기 취소, 저장과 복원을 처리한다.

Registry가 검사할 정책의 `GetRequirements`를 호출하고 Collector는 요청한 플레이어·전장 정보를 같은 검사 안에서 공유한다. 거리 판정에 필요한 플레이어 정보가 없으면 해당 검사에서 처음 위치를 탐색할 때 수집한다. `None`을 반환한 정책은 이번 검사를 건너뛴다.

동시에 발동한 정책의 계획을 모두 확정하고 등록 순서대로 각각 제출한다. 각 요청의 ID는 고유하다. 같은 Wave의 이벤트는 부모 요청 ID를 원인으로 공유하고 Tick 이벤트는 각자 원인 ID를 발급한다. 한 요청이 실패해도 다음 요청의 권한과 배치 조건을 다시 확인해 실행한다.

정책은 `EncounterEventSpawnPlan.OnExecuted`에서 최종 `EncounterRequestResult`를 한 번 받는다. 대체 위치로 재요청해 응답을 받으면 그 응답을 전달한다. 대체 위치 탐색이나 재요청 생성 중 예외가 발생하면 첫 응답을 전달하고 예외를 기록한 뒤 다음 이벤트를 처리한다. 각 정책은 실제 생성 수와 상태를 확인해 완료 여부를 정한다. 제출 전에 권한이 사라져 요청을 보내지 않은 계획에는 실행 결과가 없다.

- `Wave`는 정규 자동 요청에서만 평가한다. 일반 스폰 처리 후 `EncounterPlan.EventSpawns`의 계획마다 `ForEvent`를 제출한다. 해금 조건이나 예산 부족으로 일반 편성이 거절되면 `EncounterSituation.EventSpawns`에 미리 확정한 이벤트를 제출한다. 기존 `Deferred`는 일반 편성에서 한 세트를 떼어 예약한다.
- `Tick`은 SceneBinding의 `Update`가 Field 시각을 전달한다. Planner는 각 정책의 `IntervalSeconds`를 기준으로 검사 시각이 된 정책만 평가한다. 긴 프레임 이후에도 지난 검사를 몰아서 실행하지 않는다. 현재 등록된 `NightAssassinSpawnPolicy`는 0.2필드초마다 늑대 생존을 확인하고 밤에 기습이 가능할 때만 플레이어를 조회한다. 위치 탐색은 경고 직전과 출현 시점에 진행한다.

Wave·Tick 이벤트 요청은 공통 요청 서비스에서 Host 권한과 현재 배치를 확인하고 고정 프리셋 경로로 실행한다. 이벤트 실행은 정규 생산 회차나 일반 편성 예산을 소모하지 않는다.

### 점유율 이벤트의 중간보스 분대

점유율 도달 여부는 Core가 판단한다. Enemy는 [스테이지 설정](stage1-boss-guide.md#스테이지별-중간보스-분대-설정)을 읽고 승인된 사건을 처리할 실행 경로를 제공한다. 매 Wave나 Tick에 점유율을 다시 검사하지 않는다.

1. 매치 연결 시 `BindFieldBossSquads`가 33%와 66% 슬롯을 각각 검사한다. 카탈로그에서 같은 Squad ID로 조회한 에셋과 참조까지 일치해야 한다. `TryGetFieldBossPlan`은 해당 단계의 한 세트를 반환하며 빈 슬롯은 `FieldBossSquadNotAssigned`, 미등록 에셋은 `FieldBossSquadNotInCatalog`로 거절한다.
2. `SpawnEventPreset`은 `StageProgression` 요청을 구분한다. `Automatic`은 고정된 분대를 배치할 **위치**를 고르는 옵션이다. Collector가 수집한 일반 스폰 지점에서 Processor가 이벤트 후보를 추린다. 기준 시설이 없어도 후보가 될 수 있다. 일반 자동 편성의 예산·해금·화면 제외 규칙은 적용하지 않는다.
3. Planner는 플레이어나 터렛이 있는 셀과 격자 밖 지점을 제외하고, 셀별 부하와 지점별 이력 등을 기준으로 시도할 순서를 한 번 정한다. Executor는 후보를 바꿀 때도 최신 점유 상태를 조회하되, 같은 명령에서 이미 적용한 스냅샷이면 전체 지점을 다시 계산하지 않는다.
   - `RequireAll`은 한 지점에 분대 전원의 자리를 확보한 뒤 서버에서 생성한다. 전원을 등록한 후 기존 공개 조건에 따라 클라이언트에 생성 통지를 예약한다.
   - 공간이 부족하면 다음 후보로 넘어간다. 생성 중 지점이 점령되면 해당 시도의 개체를 공개 전에 회수하고 다음 후보를 시도한다. 매치 취소나 생성 오류가 발생하면 순회를 중단한다.
4. 성공 시 `FieldBossSpawnResult`에 실제 지점과 모든 개체 ID를 보관한다. 같은 매치에서 같은 사건 ID와 분대로 다시 요청하면 처치 여부와 관계없이 최초 결과를 돌려준다. 다른 분대로 같은 사건 ID를 사용하면 `FieldBossEventConflict`로 거절한다. 실패한 사건은 다시 시도할 수 있다. 성공 이력은 체크포인트에 쓰지 않으며 복원 적용 시 초기화하고 롤백 시 되돌린다.

**Core와의 연결** — `EncounterSceneBinding.TrySpawnFieldBoss`는 현재 호스트와 점유 격자를 확인한다. Pipeline은 `EncounterRequest.ForEvent`에 `StageProgression`과 `EncounterSpawnOrigin.Automatic`을 전달한다. 공통 서비스의 성공 수량과 실제 생성 기록이 일치하면 첫 번째 개체 ID를 대표로 반환한다.

Core가 사망을 알리면 `IFieldBossGroupStatus.IsLastMemberDeath`가 해당 사건의 생존 목록에서만 ID를 제거한다. 다른 사건의 사망, 중복 통지, 단순 Despawn은 완료 조건을 충족하지 않는다. 최초 생성 목록은 유지하므로 대표가 먼저 죽어도 재요청 결과가 바뀌지 않는다.

### 이벤트 상태와 체크포인트

- 비활성화와 Match 해제 시 경고 등을 취소할 정책은 `IEncounterEventLifecycle.CancelPending`을 구현한다. 새 검사나 등록, 복원 없이 해제가 이어지면 같은 대기는 한 번만 취소한다.
- 저장할 상태가 있는 정책은 `IEncounterEventState`를 구현하고 고유한 `StateId`와 정책별 버전을 유지한다. 등록할 때 Core의 `CheckpointSection` 키 규칙을 적용한다. ID는 128자 이내로 지정하며 빈 값, 공백만 있는 값, 제어 문자는 허용하지 않는다. 저장 데이터에서 유효하지 않은 ID나 1 미만의 버전을 읽으면 `InvalidDataException`으로 거절한다.
- `world/encounter` v6은 정책별 ID, 버전, 길이, 데이터를 저장한다. 등록 순서가 달라져도 ID로 연결하며, 이전 저장에 없는 정책은 `PrepareRestore`에서 빈 입력을 받아 초기 상태를 준비한다. 중복 ID, 알 수 없는 ID, 지원하지 않는 버전이나 손상된 데이터는 적용 전에 거절한다.
- v1~v4에는 이벤트 상태가 없다. v5의 고정 쿨다운 값은 `night-assassin` v1로 변환한다. 복원 및 롤백은 필드 시각과 적 개체가 복구된 후 참조 연결 단계에서 정책에 적용하고 검사 시각을 초기화한다.
- 야간 기습은 기존 Inspector 필드와 씬 값을 유지한다. 플레이 중 유예·재발동 시간을 바꾸면 다음 검사부터 진행 중인 대기의 시작 시각에 새 값을 적용한다. 체크포인트에서 복원한 대기는 저장된 남은 시간을 유지한다. 최소·최대 거리는 매 위치 탐색 시점의 설정을 사용한다.

## 두 요청 경로

| 진입점 | 현재 의미 |
| --- | --- |
| Game Debugger의 `Squad Preset Order` + Encounter 요청 버튼 | 입력한 Order를 그대로 지정하는 고정 편성. `Normal`이면 Normal만 나온다 |
| 정규 생산 / `EncounterSceneBinding.RequestSpawn(out result)` | 중간보스 처치 단계에서 해금된 후보 중에서 지점별 상황과 Core 난수로 편성을 선택 |
| origin 요청 | 기존 Core의 검증된 요청/환경/source/취소 경계를 거친 지정 편성. [상세 API](encounter-spawn-origin-api.md) 참조 |

## 중간보스 처치에 따른 일반 분대 해금

`Assets/Resources/Spawning/StageSettings/<씬 이름>.asset`의 **일반 자동 편성 해금**에서 스테이지별 프리셋을 지정한다. 각 단계에 새로 허용할 분대만 등록한다.

| Inspector 목록 | 적용 시점 | Stage 1 누적 후보 |
| --- | --- | ---: |
| Starting Squads | 스테이지 시작 | 5 |
| After First Boss Squads | 33% 중간보스 분대 전원 처치 | 9 |
| After Second Boss Squads | 66% 중간보스 분대 전원 처치 | 12 |

- Core의 `StageProgression`이 분대 전원 처치를 확정한다. 보스 등장이나 일부 개체 처치만으로는 해금되지 않는다. 새 분대는 다음 자동 편성부터 후보가 되며, 처치 자체가 즉시 스폰을 요청하지는 않는다.
- `EncounterPlanner`는 일반 자동 요청마다 현재 매치의 `StageProgressSnapshot`을 통해 허용 목록을 조회한다. 점유율이 하락해도 해금은 유지한다. 체크포인트 복원 시 저장된 처치 상태를 따르며 해금 이력은 따로 저장하지 않는다. 현재 매치의 진행 정보가 없으면 시작 목록만 허용한다.
- 해금 목록을 하나라도 설정하면 목록에 없는 분대는 자동 편성에서 제외한다. 스테이지 설정이 없거나 세 목록이 모두 비어 있으면 기존 카탈로그의 일반 분대를 제한하지 않는다. EnemyTest에서 단계별 동작을 확인하려면 해당 씬의 설정과 진행 상태가 필요하다.
- `SpawnCompositionPlanner`는 지역별 최소 비용을 계산하기 전에 잠긴 분대를 제외한다. 환경이 지정한 자동 편성도 동일하다. 해금된 분대도 예산·역할·마릿수·셀 수용량 조건을 충족해야 한다.
- 지정 편성, 중간보스와 야간 암살 등의 이벤트에는 해금 목록을 적용하지 않는다. 해금 여부를 확인할 때는 일반 자동 편성을 요청한다.

## 전체 비용 예산

현재 계산은 `SpawnBudgetPolicy.CalculateTotalBudget()`에 있다. Core가 확정한 `RegionGridSnapshot.CapturedCellCount`와 Grid 정의를 읽는다. Enemy가 점령 상태를 따로 판정하지 않는다. `MatchEnvironmentSnapshot`은 날씨/시간 정보이며 지역 점유 Snapshot과 다른 자료다.

```text
점유율 = CapturedCellCount / TotalCellCount
목표 예산 = baseBudget + floor((maximumBudget - baseBudget) × 점유율)
```

`EncounterBudgetSettings` 코드 기본값은 base 20, maximum 100, Static 증가폭 5다. Inspector의 현재 Scene 값은 기본값과 다를 수 있다. 현재 런처가 Inspector 값을 Runtime 설정 객체로 전달하고, 목표 산출과 증가 상태는 Runtime이 소유한다.

| 모드/조건 | 적용 예산 |
| --- | --- |
| Match의 첫 유효 예산 요청 | 그 시점의 목표 예산을 즉시 적용 |
| Dynamic | 매 요청마다 최신 점유율의 목표 예산 즉시 적용 |
| Static 목표 증가 | `min(이전 적용 예산 + staticIncreasePerRequest, 최신 목표 예산)` |
| Static 목표 감소 | 최신 목표 값으로 즉시 감소 |
| Match 종료/새 Runtime | 예산 초기화 상태를 공유하지 않음 |

증가 단위는 초가 아닌 요청이다. 최신 목표는 매번 다시 산출한다. 예를 들어 적용 예산 32에서 목표 63으로 바뀌고 증가폭 5라면 이후 요청에서 37→42→47…63으로 접근한다. 최초 요청부터 점유율 목표가 63이면 처음부터 63이다.

권한·Match·입력 검사를 통과한 뒤 예산을 갱신하고 계획한다. 이후 편성 비용/공간 문제로 계획이 실패해도 이미 갱신한 Static 예산이 되돌아가는 구조는 아니다. 예산은 요청별 생성 비용 한도이며 실제 플레이 재화나 요청 사이 누적 잔액이 아니다.

## 일반 자동 편성의 시야 제한

- Core는 매치 연결 전에 `IEncounterPlayerViewConsumer.SetPlayerViewSource`로 [생존한 필드 플레이어별 화면 조회 함수](../04_networking/network-match-api.md#일반-스폰용-플레이어별-화면)를 전달한다. `EncounterSceneBinding`은 이 함수를 `EncounterPipeline`의 `getPlayerViewBounds`에 연결하고 매치 해제 시 참조를 정리한다.
- `EncounterCollector`는 일반 자동 편성 요청마다 현재 매치의 화면을 월드 XY 사각형으로 한 번 읽는다. 빈 화면과 유효하지 않은 사각형은 개별적으로 건너뛴다. 조회 함수나 유효한 화면이 없으면 시야 제한 없이 기존 스폰 규칙을 적용한다.
- 각 화면의 네 변을 `SquadSelectionSettings.visibilityMargin`(기본 2 월드 단위)만큼 확장하고 최소·최대 좌표를 그대로 보관한다. `EncounterProcessor`는 한 화면 또는 여러 화면이 함께 원형 스폰 영역 전체를 덮으면 예산 배분 전에 해당 지점을 제외한다. 화면 사이에 원 안쪽으로 빈 공간이 남아 있으면 후보를 유지한다.
- `EnemySpawnPlacementPolicy`는 NavMesh 보정이 끝난 좌표가 어느 한 화면의 확장 영역이나 경계에 들어가면 다시 추첨한다. 적마다 최대 16회까지 시도하고, 끝까지 시야 밖 좌표를 찾지 못하면 해당 적을 건너뛴다. 시야로 인한 제외 사유는 `InsidePlayerView`로 기록한다.
- 고정 편성, 이벤트, 예고형 추가 출현, 소환과 저장 복원에는 이 제한을 적용하지 않는다.

## 상황별 계획의 기준 타깃과 조사 범위

각 사용 가능한 스폰 지점에서 `EnemyTargetSelector.TryFindNearest(..., TargetType.Turret)`를 호출한다. `CanBeTargeted`가 참이고 Transform이 유효한 후보만 선택한다. CU도 어댑터에서 Turret으로 분류하므로 이 최근접 후보에 함께 들어간다. 일반 터렛 우선 후 CU fallback 순서를 따로 강제하지 않는다.

외곽 전선 상위 3개, 타깃 포화도, 위험도 점수로 기준 타깃을 고르지 않는다. 유효한 타깃 또는 Grid 안 타깃 위치가 없는 스폰 지점은 이 계획에서 제외된다.

기준 시설의 객체 참조는 `EncounterSituation.Targets` → `EncounterPlan.Targets` → `EncounterExecutorStep` → `EnemySpawnExecutor` 순서로 전달한다. 실행기는 몬스터 생성과 분대원 등록을 마친 뒤 기준 시설과 요청에서 수집한 타깃 목록을 `EnemySquad.SetTarget()`에 전달한다. 분대가 기준 시설에 실제 집계 인원을 배정할 수 있으면 거리 검색을 생략한다. 시설이 무효화되거나 포화 상태이면 전달받은 목록에서 가장 가까운 수용 가능한 시설을 검색한다. 실제 배정은 분대가 수행하므로 앞 분대가 사용한 인원은 다음 분대의 검사에 반영된다. 요청의 출현 셀 수용량과 시설의 공격 인원 제한은 별개다.

일반 분대의 자동 검색은 시설만 대상으로 하며, 플레이어는 감지 이벤트로 우선 전환한다. `PlayerOnly` 분대는 자동 검색에서도 플레이어만 선택한다. 후보가 없으면 별도 대기 목록 없이 기존 분대의 1초 재검색을 사용한다. 고정 요청이나 World origin처럼 지점별 기준 시설이 없는 경우에는 후보 목록으로 바로 검색하며, 이 목록을 전달하지 않는 직접 호출은 분대가 최신 목록을 조회한다. 전달된 목록은 첫 배정 호출에서만 사용하고 보관하지 않는다. 시설 선택은 타깃 유효성·인원 수용 여부 기준이며 NavMesh 도달 가능성을 보장하지 않는다.

분대 규칙은 몬스터 Definition 대신 선택한 `EnemySquadPreset.TargetRule`에서 읽어 `SpawnInstruction.TargetRule`로 전달한다. 상황별·고정·명시 origin 계획과 추가 출현 위치 변경에서 같은 규칙을 유지한다. `PlayerOrTurret`은 시설 자동 검색과 플레이어 감지 전환, `PlayerOnly`는 플레이어 전용, `TurretOnly`는 시설 전용이다. 실제 배정 시 분대가 이 규칙을 공통 검증한다. 현재 암살자 편성은 `PlayerOnly`, 소환사 호위 편성은 `TurretOnly`로 설정되어 있다.

| 자료 | 집계 기준 |
| --- | --- |
| 출현 셀의 현재 적 수 | 실제 스폰 지점이 속한 셀. 수용량 검사에 사용 |
| 주변 적 수 | 선택한 타깃 셀을 중심으로 `nearbyCellRadius` 사각 범위의 셀 EnemyCount 합 |
| 전체 등록 적 수 | Runtime의 `EnemySpawnExecutor.CountForMatch()` 결과. 현재 Core Grid 합계에서 가져오는 구현은 아님 |
| 주변 플레이어 수 | 목표 주변 셀에 있는 `CanBeTargeted` 플레이어 수. 전략 판단에 사용 |
| 목표 시설 체력 | `ITargetable.HealthRatio`가 제공하는 현재 체력 비율(0~1) |
| 지원 화력 | 목표 위치가 최소·최대 사거리 안에 있는 가동 터렛의 `TheoreticalDps` 합계 |
| 주력 공격 유형 | 지원 터렛의 단일·광역 DPS 합계 중 더 높은 유형 |
| 시설 자체의 공격 유형 | 추첨 로그에 표시하는 `DamageableTargetAdapter.AttackType` |

radius 1이면 타깃 셀과 상하좌우/대각선 최대 9개 셀을 조사하고 맵 가장자리에서는 실제 존재하는 셀만 읽는다. 플레이어와 몬스터 수는 목표 셀마다 한 번만 집계한다. 같은 셀에 시설이 여러 개 있어도 체력과 지원 화력은 시설별로 계산한다. 전략을 정할 때는 같은 셀에서 배치 가능한 지점이 향하는 살아 있는 시설 중 하나를 대표로 고른다. 체력이 파괴 직전 기준(기본 15%) 이하인 시설을 우선하고, 같은 등급에서는 지원 DPS가 낮은 순, 남은 체력 비율이 낮은 순, 지점 ID 순으로 결정한다. 지역 평균 화력에는 대표 시설만 반영하고 분대별 기록에는 실제 지점의 목표 정보를 남긴다.

일반 자동 편성 시 `EncounterCollector`는 실행기와 같은 씬에서 `FieldTurretController.BoundMatchId`가 현재 매치와 일치하는 컨트롤러를 찾는다. 요청마다 `FieldTurretInstanceRegistry.GetOperational()`에서 `OwnsTurret()`이 확인된 터렛만 집계한다. 매치에 연결되지 않은 독립 터렛은 제외하고, 컨트롤러가 없으면 지원 화력을 0으로 계산한다. `EncounterProcessor`는 목표 시설의 월드 XY 위치와 각 터렛의 사거리 기준점을 비교한다. 두 거리 경계를 포함하며 3×3셀 밖의 터렛도 지원할 수 있다. 지원 화력은 이론값이므로 장애물과 실제 명중률은 반영하지 않는다.

`SpawnAreaContext`에서 주변 플레이어 수와 몬스터 비율을, `Defense`에서 시설 체력·지원 DPS·주력 공격 유형을 읽는다. 지원 화력이 없으면 `None`, 단일·광역 화력이 같거나 미분류 화력만 있으면 `Unknown`이다. 미분류 화력은 총합에 포함한다. `logSelectionDecisions`를 켜면 분대 선택 로그에서 다섯 값을 확인할 수 있다. 지역별 전략은 아래 기준으로 판정한다. 주력 공격 유형과 시설 자체 공격 유형은 로그에 표시하며 역할 가중치에 보정을 더하지 않는다.

```text
주변 병력 비율(%) = 주변 적 수 / 전체 등록 적 수 × 100
적음 = 비율 <= sparseEnemyPercentage
많음 = 비율 > sparseEnemyPercentage
```

전체 등록 수가 0이면 비율은 0으로 처리한다. 기본 경계는 20%이며 Inspector에서 조절한다. 일반 Executor가 추적하지 않는 별도 소환 적은 분모에 포함되지 않는다. 서로 다른 집계 원본의 포함 범위가 같다고 가정하지 않는다.

현재 공격 유형은 CU=None, Canon=SingleTarget, Missile=Area, Laser/Tesla/수신자 미확인=Unknown이다. 미분류를 공격 능력 없음으로 취급하지 않는다. 실제 Laser/Tesla 공격 구현 변경 시 분류와 정책을 함께 검토한다.

## 전장 전략 판단

일반 자동 편성에서 `SpawnCompositionPlanner`는 해금·예산·마릿수·셀 수용량을 통과한 목표 셀을 모아 `EncounterStrategyPolicy`에 전달한다. 같은 목표 셀은 지원 DPS 평균에 한 번만 반영한다. 유효한 시설 정보가 없으면 기본 압박으로 분류하고 평균에서 제외한다. 평균이 0이면 화력 비교만 생략한다.

| 전략 | 기본 선정 기준 | 유지 및 제한 |
| --- | --- | --- |
| 집중 돌파 (`Breakthrough`) | 플레이어가 없는 지역에서 지원 DPS가 평균의 70% 이하인 시설 또는 체력이 35% 이하인 시설을 찾는다. 체력이 15% 이하면 플레이어가 있어도 최우선 후보가 된다. | 한 곳을 15초 유지한다. 종료 후 같은 셀은 30초간 재선정하지 않는다. |
| 전선 유지 (`HoldLine`) | 돌파 지역을 제외하고 주변 몬스터가 5마리 이상이면서 전체의 20%를 초과해야 한다. 이때 플레이어가 있거나, 지원 DPS가 평균의 130% 이상이거나, 다른 지역이 돌파 중이고 주변 병력이 40% 이상이면 후보가 된다. | 최대 두 곳을 10초 유지한다. |
| 기본 압박 (`Pressure`) | 두 전략에 선정되지 않은 지역에 적용한다. | 별도 시간 제한이 없다. |

- 돌파는 체력 15% 이하를 먼저 본 뒤 주변 병력이 20% 이하인 지역을 우대하고 40% 이상인 지역은 후순위에 둔다. 같은 순위에서는 직전 요청에 있던 플레이어가 모두 떠난 지역, 낮은 지원 DPS, 낮은 체력 순으로 고른다.
- 전선 유지는 기존 유지 시간이 남은 지역, 플레이어 2명 이상인 지역, 주변 병력 비율이 높은 지역, 지원 DPS가 높은 지역 순으로 고른다. 두 전략 모두 마지막 동률은 셀 ID의 문자열 순서로 정한다.
- 필드 게임 시간을 사용하며 새 요청에서만 판단한다. 유지 중인 셀이 배치 후보에서 빠지면 해제하고, 돌파와 유지가 겹치면 돌파가 우선한다. 매치 변경·시간축 변경·시간 역행·체크포인트 복원 시 일시적인 전략 이력을 비우고 다음 요청에서 다시 계산한다. 필드 시계가 없는 요청은 현재 상황만 사용한다.
- `EncounterSceneBinding`의 `Selection Settings` → `Strategy`에서 기준과 시간을 조정한다. 병력 적음 기준은 기존 `sparseEnemyPercentage`를 공유한다. `logSelectionDecisions`를 켜면 `[EncounterStrategy]`에서 지역별 전략과 판정에 사용한 값을 볼 수 있다.
- 전략을 `SpawnBudgetAllocation.Strategy`와 `SpawnAreaContext.Strategy`로 전달한다. 같은 지역 예산을 공유하는 지점은 동일한 전략의 역할 비중을 사용한다. 고정 편성, 이벤트, 명시적으로 지역 예산을 배분한 요청은 전략을 새로 판단하지 않는다.

## 타깃 지역별 예산 배분

1. 같은 **타깃 셀**을 향하는 스폰 지점들을 한 지역으로 묶는다. 같은 방향/같은 타깃 객체가 아니라 타깃의 Grid cell ID가 그룹 키다.
2. 실제 출현 셀이 비어 있거나 적합하며 완전 편성을 수용할 수 있는 지점만 지역 후보에 넣는다.
3. 집중 돌파부터 먼저 배정하고 나머지는 배분 비중이 높은 순으로 처리한다. 동률이면 기존 생성 이력이 적은 지역, 셀 ID 순으로 정한다.
4. 각 지역에 전략별 최소 예산과 가장 저렴한 세트 비용 중 큰 값을 확보한다. 남은 전체 예산이 전략 기준에 못 미치면 최저가 한 세트 비용을 예약한다. 그 비용조차 부족한 지역은 건너뛴다.
5. 남은 예산을 배정받은 지역별 비중으로 나눠 정수 부분부터 더한다. 나머지는 소수 부분이 큰 순으로 1씩 더한다. 같은 지역의 모든 지점이 예산을 공유한다.

| 전략 | 목표 셀당 최소 예산 | 잔액 배분 비중 | 총예산 20 | 총예산 60 | 총예산 80 |
| --- | ---: | ---: | ---: | ---: | ---: |
| 기본 압박 | 5 | 1 | 5 | 12 | 15 |
| 집중 돌파 | 10 | 3 | 10 | 30 | 40 |
| 전선 유지 | 5 | 2 | 5 | 18 | 25 |

각 전략이 한 지역씩 있고 최소 편성 비용은 5인 경우다. 예산 설정과 아래의 역할 비중은 `EncounterSceneBinding`의 `Selection Settings`에서 `Pressure`, `Breakthrough`, `Hold Line`별로 조절한다. 같은 전략의 지역이 여러 곳이면 각 지역이 개별 비중을 갖는다.

집중 돌파 지역이 있으면 요청 마릿수와 공유 출현 셀의 자리를 다른 지역이 먼저 소진하지 않도록 최대 두 세트를 먼저 배치한다. 대표 시설 위치를 목표로 삼은 지점부터 비교하고, 그 방향에 자리가 없으면 같은 돌파 지역의 다른 지점을 시도한다. 같은 우선순위에서는 기존 공간 분산 규칙을 따른다. 두 세트를 배치하거나 돌파 지역에 더 배치할 수 없으면 모든 지역을 대상으로 기존 분산 규칙을 적용한다.

집중 돌파의 첫 추첨에서는 두 세트를 배치할 수 있는 조합을 우선한다. 예를 들어 Stage 1 시작 예산 중 돌파 몫이 10이면 비용 6인 Normal을 먼저 뽑아 잔액 4가 남는 일을 방지한다. 두 번째 분대가 들어갈 셀 공간과 요청 마릿수도 확인한다. 두 세트가 불가능하면 한 세트라도 뽑도록 원래 후보를 유지한다.

투입 가능한 지역이 하나 이상 있으면 배정 예산 합계는 전체 예산과 같다. 아무 지역도 최소 비용을 감당하지 못하면 배정은 비어 있다. 배정 합계와 실제 소비 합계는 다르다. 세트 비용·잔여 마릿수·셀 용량 때문에 지역 잔액이 남을 수 있고, 잔액을 다른 지역으로 자동 재분배하지 않는다.

## 편성 선택 규칙

분대 프리셋 Inspector의 **Squad ID**는 대소문자를 구분하며 [게임 카탈로그](../../../Assets/Resources/Spawning/EnemySquadPresetCatalog.asset) 안에서 고유해야 한다. 지정 편성 요청은 ID 앞뒤의 공백을 제거하므로, 자동 편성과 같은 분대를 가리키도록 프리셋 ID 앞뒤에는 공백을 허용하지 않는다. `Heavy Patrol`처럼 단어 사이의 공백은 허용한다. 기존 저장 필드 `_squadOrder`와 코드의 `SquadOrder`는 유지한다.

카탈로그 목록이나 개별 프리셋을 편집하면 에디터가 게임 카탈로그를 검사한다. ID가 중복되거나 앞뒤에 공백이 있으면 Console에 수정할 프리셋의 이름과 등록 위치를 표시한다. 중복인 경우 최초 등록 위치도 함께 표시한다. 재생과 플레이어 빌드 직전에 다시 검사하며, 오류가 남아 있으면 해당 작업을 중단한다. 게임 카탈로그에 포함되지 않은 테스트용 임시 프리셋은 차단 대상에서 제외한다.

카탈로그는 원본 ID를 자동으로 수정하지 않는다. 빈 슬롯과 빈 문자열은 건너뛴다. 공백만 있는 ID를 포함해 앞뒤에 공백이 있는 ID는 오류로 처리하고 자동 편성 후보와 직접 조회에서 모두 제외한다. `Presets`와 `TryGetPreset()`은 유효한 ID마다 처음 등록한 프리셋만 제공한다. 등록 순서나 개별 프리셋의 ID가 바뀌면 다음 조회에서 두 결과에 함께 반영한다.

`SpawnCompositionPlanner`는 카탈로그가 제공한 후보에 편성 조건만 적용한다. 첫 번째 프리셋이 자동 생산에서 제외되거나 해금·예산 등 조건을 충족하지 못해도 같은 ID의 다른 프리셋으로 대체하지 않는다. 다른 분대로 사용하려면 별도의 ID를 지정한다.

자동 편성은 **Role을 먼저 선택한 다음, 해당 Role 안에서 프리셋을 선택**한다. 요청 예산·요청 잔여 마릿수·지역 잔여 예산을 감당하는 프리셋이 하나 이상 있는 Role만 후보가 된다. 선택 가능한 역할의 가중치 합으로 각 비중을 나눈다. 주변 병력, 플레이어, 타깃 공격 유형에 따른 기존 배율을 중복 적용하지 않는다.

선택한 Role 안에서는 각 프리셋의 `SelectionWeight`로 다시 추첨한다. 따라서 같은 Role에 프리셋을 추가해도 Role 자체의 출현 비중은 증가하지 않는다. `SelectionWeight = 0`인 프리셋은 후보에서 제외한다. 코스트는 후보 가능 여부와 선택 후 예산 차감에 쓰이며, 코스트가 높다는 이유만으로 선택 확률을 낮추지는 않는다.

| 역할 | 기본 압박 | 집중 돌파 | 전선 유지 |
| --- | ---: | ---: | ---: |
| Patrol | 35 | 50 | 10 |
| Assault | 25 | 30 | 10 |
| Backline | 20 | 10 | 25 |
| Summon | 5 | 5 | 10 |
| Sustain | 15 | 5 | 45 |

다섯 역할의 후보가 모두 있을 때만 표의 수치가 백분율과 같다. 예를 들어 시작 단계에서 Summon이 잠겼고 나머지 네 역할을 모두 뽑을 수 있으면 돌파의 Patrol 확률은 50/95다. 밤 기습용 AssassinSquad는 지정 요청으로 생성한다.

비용·수량 제한으로 후보 프리셋을 추린 뒤 출현 셀 수용량을 적용해 Role을 추첨하고, 선택된 Role의 후보 프리셋을 추첨한다. 두 단계 모두 Core `enemy/squad-selection` 난수를 사용한다. `Composition.Weight`는 수량, `SelectionWeight`는 Role 내부 프리셋의 확률 비중이다. Role 순서와 프리셋 Order 정렬은 카탈로그 순서에 영향을 받지 않는다.

[현재 비용 표](stage1-enemy-content-guide.md#프리셋과-비용)에서 가장 저렴한 일반 편성은 SlimeHorde, RushAssault, LeafVolley, GuardLine으로 각각 비용이 5다. 작은 전체 예산을 여러 타깃 셀에 나누면 저비용 편성만 지역 후보에 남을 수 있다. 특정 적만 반복 등장할 때는 가중치를 바꾸기 전에 실제 지역 예산·후보 목록을 확인한다.

## 밤 늑대 기습

일반 고정 편성과 이벤트 편성은 구성 항목의 적 ID, 가중치, 카탈로그 등록을 같은 규칙으로 검사한다. 일반 고정 편성은 예산과 마릿수 한도로 세트 수를 계산하고, 이벤트 편성은 Host가 지정한 세트 수를 생산 예산 차감 없이 배치한다.

`AssassinSquad`(BlackWolf 2마리)는 일반 생산에서 제외된 프리셋이다. Host의 밤 기습은 `EncounterRequest.ForEvent`로 한 세트를 요청한다. 살아 있는 필드 플레이어가 점유 가능한 미점유 셀에 있으면 기습 대상이 된다. 밤이 되기 전부터 그 자리에 머문 플레이어도 대상에 포함한다. 유예 중 0.2 필드초 간격으로 대상을 확인하며, 점유 지역 복귀·사망·캐릭터 교체·낮 전환·Grid 교체를 확인하면 예약을 취소한다. 다시 대상이 되면 새 유예를 시작한다.

기습 대상에서 스폰 영역 중심까지 최대 60유닛, 스폰 영역 가장자리에서 조회된 각 플레이어까지 최소 42유닛을 적용한다. 플레이어 또는 터렛이 있는 전장 셀은 후보에서 제외한다. 거리와 배치 조건을 통과한 가장 가까운 지정 지점을 우선하고, 적합한 지정 지점이 없으면 같은 거리 조건으로 미점유 셀의 NavMesh 위에서 작은 월드 스폰 영역을 찾는다.

Match에 살아 있는 BlackWolf가 있으면 새 기습을 예약하지 않는다. 마지막 BlackWolf가 사라진 뒤 재발동 대기 시간(기본 60게임초)이 끝나면 그 시점의 플레이어 위치로 예약 여부를 결정한다. 배치 가능한 위치를 찾으면 Host가 `WolfComing` 경고음을 연결된 플레이어에게 한 번 전달하고 기본 5필드초 유예를 시작한다. 생성 직전에 위치를 다시 고르고, 첫 요청이 위치 불가 또는 생성 실패로 0마리를 반환하면 대체 위치를 최대 한 번 시도한다. 일부라도 생성됐거나 실행 수량이 불명확하면 재시도하지 않는다. 경고음은 각 플레이어의 효과음 설정을 따르는 2D 큐다. 체크포인트는 남은 재발동 대기 시간을 저장하고, 복원 후에는 그때의 플레이어 위치로 예약 여부를 다시 판단한다. 발동 범위는 Host에 등록되어 `IPlayerInteractionActor.TryCaptureInteraction()`으로 위치를 읽을 수 있는 플레이어다.

## 배치와 제한의 의미

- `MaxCount`/`maximumEnemyCount`는 **요청당 생성 수 상한**이다. 현재 등록 수를 빼는 전체 생존 상한은 구현하지 않는다. [Product Plan](../../00_product/PROJECT_PLAN.md#45-enemy와-전선)의 전체 개체 수 대신 스폰량을 조절하는 방향과 구분한다.
- `maxEnemiesPerCell`은 **출현 셀** 수용량이다. 현재 셀 Enemy 수 + 이번 요청 예정량을 비교하고, 같은 셀의 여러 지점은 예정량을 공유한다. 코드 기본값 20이며 Scene에서 조절한다.
- **공격인원 포화도**는 타깃을 공격할 적 수의 정책이다. 위 두 제한과 다르며 이번 구현 완료 항목이 아니다.
- 전체 예산과 지역 잔액, 요청 잔여 마릿수를 함께 차감한다. 예산에 맞춰 편성 일부만 잘라 생성하지 않는다.
- 고정 편성 경로는 지정한 세트 비용·수량 안에서 기존 공간 분산을 사용한다. 상황별 선택의 최근접 타깃 집계/지역 예산 규칙을 고정 경로에 적용했다고 설명하지 않는다.

실제 생성 지점의 선택은 기존 [공간 분산 정책](spatial-spawn-distribution.md)을 재사용한다. 낮은 셀/지점 서비스 부하와 현재·예정 병력을 우선하며, 전선 거리는 동률 보조다. 편성을 고르는 기준 타깃 선택과 실제 출현 지점의 분산을 혼동하지 않는다.

## Initial_Stage 연결과 확인

Scene의 정식 `EncounterSceneBinding`에 `InitialStageCompositionRoot` 오브젝트의 `RegionSceneBinding`을 연결한다. `EncounterSceneConfiguration`이 지정한 현재 씬 Executor/환경 Profile은 Match 바인딩 전에 정식 연결부로 전달된다. persistent consumer는 씬 재진입 때 현재 참조로 갱신한다. Region 자료는 해당 binding의 `Source.Snapshot`으로 읽는다.

실제 호스트 연결과 Match 시작은 기존 App 흐름을 따른다. Core의 Match 바인딩과 Scene의 제작 참조 연결이 있어야 하며, Runtime 클래스 하나를 씬에 추가하는 방식이 아니다. 최신 전장·지역·요청의 Match ID가 다르면 생성하지 않는다.

1. 초기 고정 Normal 생성과 기존 Slime 동작을 확인한다.
2. `Plan & Spawn`으로 상황별 편성을 요청한다. Game Debugger의 Normal 고정 버튼으로 랜덤 편성 동작을 판단하지 않는다.
3. `[EncounterBudget]`의 mode/점유율/목표/적용 예산, `[SpawnBudget]`의 지역별 합계, `[SquadSelection]`의 기준 타깃·상황·통과 후보·최종 가중치와 선택을 확인한다.
4. 생성 결과의 planned와 spawned, 실제 Enemy의 분대/목표/공격을 비교한다. 실제 수량은 비용·마릿수·수용량 및 실행 실패에 따라 계획과 다를 수 있다.
5. Static은 같은 Match에서 점유 상태를 바꿔 요청당 증가·목표 도달·감소를 확인하고, Dynamic은 최신 목표 즉시 적용을 확인한다.

반복 요청 도구는 게임용 자동 스폰 주기 정책이 아니다. [반복 스폰 디버깅](../../05_tooling/encounter-repeat-debugging.md)을 참고한다. 이번 브랜치 검증 결과와 미완료 항목은 [콘텐츠 가이드](stage1-enemy-content-guide.md#검증과-남은-작업)에 기록한다.
