# Stage 점유와 보스 진행 연결

> **중간보스 전투 중에는 확장만 중단한다.** 기존 셀의 상실 판정과 현재 점유율 갱신은 계속한다. [12/11 최종 합의](https://github.com/Team-HJD-21/unity-6-the-developer/pull/796#discussion_r4888769265) · [현재 실행 계획](../../01_planning/current-execution-plan.md)

> **11/15 기록** 현재 점유 100%에서 Stage1 입장 컷씬·실제 보스전·시작 안전장치·승리 귀환을 연결한다. 33/66% 중간보스 생성·처치는 최종 진입의 선행 조건이 아니다. 자세한 제작·호출·검수 범위는 [보스 진행 통합 기록](../../03_team/00_reviews/boss-battle-flow-20261115.md)을 따른다.

`StageProgression`은 `MatchCoordinator`가 소유하고, 실제 Scene의 `RegionGridSnapshot.CaptureRatio`를 읽는다. 현재 셀 점유와 최고 도달률은 구분한다. 최고 도달률은 이미 발생한33/66 사건을 점유 상실로 취소하지 않기 위한 값이며, 일반 스폰 난이도 정책을 대체하지 않는다.

## 실행 순서

1. `InitialStageCompositionRoot.BindStageProgression`이 성장/비환급 기록을 읽은 뒤 Mission 실행 ID와 Field 시계를 연결한다.
2. Root Update가 CU 패배·구조 실패를 먼저 처리하고 현재 점유 스냅샷을 `Pump`한다.
3.33%를 넘으면 `StageCheckpointGate`가 등장 전 저장을 요청한다. 같은 복원 epoch의 실제 디스크 저장이 완료된 뒤 `IFieldBossSpawnService.TrySpawnFieldBoss`에 실행별 안정된 사건 ID를 준다. true와 실제 EntityId를 모두 받아야 생성 확인이다.66%도 같은 경로이며 한 번에100%가 되어도33→66 순서다.
4. 생성 실패는 같은 사건 ID로1 Field초 뒤 재시도한다. 미출현 취소·일반 적 대체·허위 성공은 없다. 이미 확인된 첫 사건은 다시 만들지 않는다.
5. 생성이 확인되면 전원 처치까지 다음 사건과 최종 진입을 보류한다. `MatchSession.IsExpansionSuspended`가 참이면 `UpdateRegionCapture`는 기존 셀만 남기는 갱신을 허용한다. 새 셀을 섞거나 구역 확보를 확정하려는 요청은 `FieldBossActive`로 거절한다. 동적 점유는 기존 셀과 평가 결과의 교집합만 반영하고 전투 종료 시 다시 평가한다. 미배치·생성 실패는 확장을 막지 않는다.
6. Stage_1의 `enableStage1BossFlow`가 켜진 Root Update는 100%에서 기존 입장 컷씬을 시작하고, 같은 Match의 BossRoom Additive 준비·HUD 등장·시작 저장이 끝나면 전투를 재개한다.
7. 실제 HP 사망은 IEnemyCombatSource.DeathObserved → Root.ReportStageEnemyDeath → StageProgression에 전달한다. Stage1 Root는 등록된 최종 개체 사망을 확인한 뒤 성공 연출5초·암전·승리 확정·우주선 귀환을 실행한다. 다른 Scene의 일반 결과 경로는 유지한다. UI·Despawn·Scene 해제는 사망 사실로 제출하지 않는다.

## Enemy 생성 구현자가 지킬 경계

현재 씬의 `EncounterSceneBinding`이 `IFieldBossSpawnService`와 `IFieldBossGroupStatus`를 함께 구현한다. `StageCheckpointGate`가 등장 전 저장 완료를 확인하면 호스트가 [이벤트 스폰 경로](../08_encounter/encounter-planning-guide.md#점유율-이벤트의-중간보스-분대)로 지정 분대 한 세트를 요청한다. 출처는 `StageProgression`, 위치는 `Automatic`이다. 일반 생산 예산과 자동 편성 추첨은 적용하지 않는다.

한 일반 스폰 지점에서 전원이 생성되면 최초 개체 ID를 대표로 반환한다. 같은 사건과 분대의 재요청은 최초 결과를 재사용한다. `StageProgression.ObserveEnemyDeath`는 실제 HP 사망만 전달하며, `IsLastMemberDeath(eventId, actor)`가 해당 사건의 마지막 사망을 확인한 뒤에만 완료한다. 단일 개체 분대도 같은 경로를 사용한다.

등장 전 체크포인트로 복원하면 이전 시도의 생성 결과와 생존 목록을 비운다. 복원이 실패해 롤백하면 기존 시도의 기록을 되살린다. 처치 후 체크포인트에서는 Core가 보관한 완료 상태를 사용한다.

### Level/Enemy 제작 설정

1. [스테이지별 설정](../08_encounter/stage1-boss-guide.md#스테이지별-중간보스-분대-설정)에 카탈로그에 등록한 분대를 지정한다. Stage1은 33%에 슬라임 킹과 퀸, 66%에 고블린 메이지를 사용한다.
2. 일반 스폰 지점에서 분대 전원이 배치될 NavMesh 공간을 확보한다. 별도 진입점은 필요 없다. 유효한 후보가 없으면 생성 실패 사유를 반환하고 Core가 같은 사건 ID로 재시도한다.
3. 필수 저장 연결과 적 프리팹의 네트워크 등록을 확인한다. `Game Debugger`에서 요청 출처와 원인 이벤트 ID, 실제 생성 ID와 위치를 확인한다.

## 저장과 표시

`world/stage-progress`는 월드 section이다. 점유율/최고율·실제 생성 ID·확인한 죽음을 같은 시점으로 복원하고 rollback한다. 개인 성장·구조 시간·안전장치는 이 section에 넣지 않는다. 저장의 실행 ID가 현재 비환급 기록과 달라지면 거부한다. 새 필수 section을 포함하지 않은 과거 저장은 명시 migration 없이는 이어가지 않는다.

HUD는 `InitialStageCompositionRoot.StageProgress`의 읽기 값을 사용할 수 있다. Game Debugger의 Checkpoint 패널은 현재/최고 점유·33/66 실제 생성·최종 진입 조건·연결 대기 이유를 표시한다. Debugger가 별도 점유율이나 생성 성공을 만들지 않는다.

### 등장 전·처치 후 자동 저장

`InitialStageCompositionRoot`가 `StageCheckpointGate`를 연결하고 해제한다. 저장기는 기존 `CheckpointService.SaveAsync`를 그대로 사용한다. 별도 관찰자가 요청 시점을 정하며 저장소가 Stage 규칙을 판단하지 않는다.

- 등장 전에는 `stage-<Mission 실행 ID>-before-33` 또는 `before-66` 슬롯을 저장한다. `Saved`와 `IsCurrentScope`를 모두 확인하기 전에는 실제 생성기를 호출하지 않는다.
- 권위 HP 원본의 실제 죽음이 `StageProgression.ObserveEnemyDeath`에 도달하면 `FieldBossDefeated`가 `defeat-33` 또는 `defeat-66` 저장을 예약한다. 같은 사망 호출 스택의 Despawn·위치 등록 해제가 끝난 뒤 **다음 Root Update**에서 캡처한다. 단순 Despawn은 이 저장을 만들지 않는다.
- 저장은 한 번에 하나씩 처리한다. `Busy`는 다음 Update에서 시도하고, 기술 실패는 매 프레임 파일 쓰기를 반복하지 않는다. 원인을 해결한 뒤 `RetryStageCheckpoints()`를 명시 호출한다. 이 호출은 안전장치 횟수를 소비하지 않는다.
- 월드 복원의 epoch가 달라지거나 Match가 종료되면 임시 저장 작업 상태를 폐기한다. 이전 비동기 저장 완료가 새 월드의 등장 허가가 되지 않는다. Player 복귀가 진행 중이면 Stage 저장·생성을 보류한다.
- `PendingStageCheckpoints`와 `StageCheckpointError`는 읽기 진단이며, Game Debugger Checkpoint 패널에서 대기·실패·재시도를 볼 수 있다. 필수 writer 누락도 우회하지 않는다.

이 연결은 **Field 사건의 저장 순서**다. 최종 Boss Scene의 저장 선행·임대 경계는 아래 별도 API를 사용한다.

### 최종 Scene 연결

`InitialStageCompositionRoot.BossBattle.cs`가 현재 Stage1의 진행 정책이다. 기존 `EnterFinalBattleSceneAsync` API는 같은 Match의 실제 로드·도착·보스·HP 사망 원본 검증과 실패 원복을 유지한다. Stage1은 입장 컷씬 이후 도착한 실제 보스전 상태를 저장한 뒤 Confirm하며, 다른 명시 호출자는 기존 저장 선행 경로를 유지한다.

제작 지점, 보스전 전용 저장 범위, UI·카메라·BGM 연결과 실패 처리, 검증 결과는 [보스 진행 통합 기록](../../03_team/00_reviews/boss-battle-flow-20261115.md)을 확인한다. 기존 Field 전체 저장과 같은 Match 보스전 재도전 저장을 혼동하지 않는다. 준비되지 않은 Weather writer나 앱 재시작 전체 월드 이어하기를 이 연결이 대신하지 않는다.
