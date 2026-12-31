# 체크포인트 실행·요청 API

2026-11-27 기준으로 Stage_1 필드와 보스전의 저장을 설명한다. 파일 형식과 손상·교체 절차는 [저장소 API](checkpoint-storage-api.md), 실제 writer 목록과 수동 검사는 [Feature 통합 안내](../01_core/core-feature-integration-guide.md)에 있다.

## 책임과 호출 순서

`CheckpointService`는 저장/복원을 실행하고, `ICheckpointStore`는 불변 binary 자료의 IO를 맡는다. `ICheckpointParticipant`는 실제 Feature 원본을 캡처·검증·적용한다. `CheckpointRequestChannel`과 `CheckpointTrigger`는 외부 관찰자의 요청을 실행기에 연결한다. 실행기 자체는 자동 저장 시점을 결정하지 않는다. 현재 Stage의 등장 전·실제 처치 후 요청은 별도 [StageCheckpointGate](../02_match/stage-progression-api.md#등장-전처치-후-자동-저장)가 담당한다. 날씨가 있는 필드에서는 이 요청도 `world/weather`를 포함한 전체 저장을 요구한다.

```mermaid
sequenceDiagram
    participant Caller as 명시 호출자 / 주입 관찰자
    participant Service as CheckpointService
    participant Runtime as 현재 Host Match
    participant Writers as Feature 원본
    participant Store as BinaryCheckpointStore
    Caller->>Service: SaveAsync(slot)
    Service->>Runtime: 권한·수명·필수 writer 검사
    Service->>Runtime: 캡처 pause lease
    Service->>Writers: 같은 프레임 Capture
    Service->>Runtime: 캡처 pause 해제
    Service->>Store: 불변 section 비동기 저장
    Store-->>Caller: Saved / 오류 + IsCurrentScope
    Caller->>Service: RestoreAsync(slot)
    Service->>Store: 슬롯 읽기
    Service->>Writers: 모든 PrepareRestore / 백업
    Service->>Runtime: 시간 Epoch 교체·기존 예약 취소
    Service->>Writers: 모든 Apply
    Service->>Writers: 모든 ResolveReferences
    Service->>Runtime: topology 재계산·환경 게시·재개
```

## 등록과 해제

`InitialStageCompositionRoot.BindCheckpoints`가 현재 Scene의 실제 writer, 공용 Random/공간 writer, 현재 Encounter consumer가 제공하는 명시 Executor writer를 조립한다. 같은 Scene의 이전 Debug 생성기를 writer로 선택하지 않는다. 저장할 때는 필수 목록 전체를 검사한다. 복원할 때는 해당 요청의 정책으로 제외한 항목을 빼고 검사한다.

보스 시작 안전장치는 `InitialStageCompositionRoot.SaveBossStartAsync`에서 별도 저장 범위로 조립한다. 보스 Scene의 Enemy, Match 난수, 참가자별 `actor`·`weapon`·`loadout`·`movement-effects`를 필수로 요구한다. 참가자 키 생성은 필드에서도 같은 코드를 사용한다. 필드 및 보스 복원은 현재 성장을 먼저 저장한 뒤 월드 상태 적용을 시작한다.

동적으로 만든 실제 writer는 `scene.RegisterCheckpointParticipant(writer)`로 연결하고 반환 lease를 actor/Feature 종료 시 해제한다. 원격 Player도 Host actor 등록 후 실제 writer가 필요하다. 중복 키·실행 중 메타데이터 변경은 오류다. Scene은 저장 scope부터 해제한 뒤 나머지 시간/Feature 바인딩을 정리한다.

## 호출 예

```csharp
var slot = new CheckpointSlot("manual");
var saved = await scene.Checkpoints.SaveAsync(slot);
var restored = await scene.Checkpoints.RestoreAsync(slot);

// 재화도 저장 값으로 되돌리려는 명시 정책. 기본은 현재 재화·경험치를 유지한다.
var policy = new CheckpointRestorePolicy(CurrencyRestorePolicy.RestoreCheckpoint);
var rollbackCurrency = await scene.Checkpoints.RestoreAsync(slot, policy);

// 허브/재실행: 새 Match 구성과 실제 복원까지 조율한다. 현재는 1인 Story 경로다.
var resumed = await app.ResumeCheckpointAsync(slot,
    "Assets/Scenes/Gameplay/Stage_1.unity");
```

`Status`, `Reason`, `IsCurrentScope`를 확인한다. 이미 파일 교체가 끝난 저장을 Scene 종료만으로 실패라고 바꾸지 않는다. 이전 실행의 결과로 현재 UI를 갱신하지 않는다. 슬롯 이름은 경로가 아니라 1~64자 ASCII 논리 이름이다.

## 복원 목적과 항목 선택

`CheckpointRestorePolicy.Default`의 기본 모드는 일반 이어하기(`Resume`)다. `CheckpointRestorePolicy.SafetyRecovery`는 안전장치 복귀용이다. `ShouldRestore(kind)`는 데이터 분류만 판단한다. 개별 항목은 `ShouldRestore(kind, key)`로 확인하면 안전장치 복귀에서만 `world/weather`를 제외한다. 낮밤(`world/time-of-day`)과 필드 시간(`world/field-time`)은 두 모드 모두 복원 대상이다.

`AppRoot.ResumeCheckpointAsync`는 일반 이어하기만 받는다. 안전장치 사용 시에는 `InitialStageCompositionRoot.RetryRecoveryAsync`가 현재 씬에서, `AppRoot.RetryMissionForRecoveryAsync`가 씬 재진입 시에 `SafetyRecovery` 정책을 전달한다. 같은 순번의 복원 요청이 서로 다른 목적을 지정하면 `CheckpointTrigger`는 이전 결과를 재사용하지 않고 `RequestConflict`를 반환한다.

`CheckpointService`는 슬롯 읽기 전부터 복원 완료까지 같은 정책을 사용한다. 안전장치 복귀에서는 디스크의 날씨를 읽지 않는다. 같은 씬에서 복귀하면 현재 날씨와 예고, [공용 난수](../01_core/core-random-api.md#저장복원-연결) 중 `weather`의 진행 상태를 유지한다. 이 경로는 날씨 담당자나 저장된 날씨가 없어도 진행한다. 나머지 필수 항목의 누락은 계속 거부한다.

체크포인트가 있는 상태에서 안전장치를 선택하면 `AppRoot.RememberMissionRecovery`가 첫 비동기 작업 전에 현재 날씨, 예고와 생성 시간대, 독립 타이머의 남은 시간, 날씨 난수를 `RecoveryWeatherSnapshot`으로 보관한다. 같은 실패를 재시도하는 동안 앱 메모리에만 유지한다. 첫 저장 전의 임무 재시작과 앱을 종료한 뒤의 이어하기에는 이 자료를 사용하지 않는다.

일반 이어하기는 `CheckpointArrival.RunId`로 해당 슬롯을 검증한다. 씬 구성 중 `FinishRecoveryArrival()`이 복귀 완료 기록을 저장하면 앱은 실행 ID와 실패 ID가 모두 일치하는 재시도를 즉시 닫는다. 저장 전에 취소하면 원래 날씨로 재시도할 수 있고, 저장 후에 취소하면 이미 끝난 복귀를 다시 요청할 수 없다. 진행 중인 안전장치 재진입은 요청이 끝날 때까지 `CheckpointArrival`에서 날씨를 참조한다. 다른 임무의 재시도 정보는 일반 이어하기가 성공하거나 새 임무를 시작하거나 임무를 포기할 때 해제한다.

재진입용 날씨를 보관하지 못해도 같은 씬에서는 현재 날씨를 사용해 복귀하거나 재시도할 수 있다. 복귀가 끝나기 전에 원본 씬까지 해제되면 `CanRetryMissionRecovery`가 즉시 거짓이 되고 `LastMissionRecoveryError`에 날씨 보관 오류가 남는다. 원래 날씨 담당자가 없는 전장에는 이 제한이 없다.

복귀 실패 후 기존 씬이 해제되면 `RetryPendingMissionRecoveryAsync`가 새 매치를 구성한다. `CheckpointArrival`은 같은 실패에 해당하는 임시 자료를 `CheckpointService.Restore`에 전달한다. 새 씬의 초기 예고와 난수 대신 이전 씬의 자료를 다른 전장 항목과 함께 적용한다. 임시 자료가 있는데 새 씬에 날씨 담당자가 없거나 시드가 맞지 않으면 적용 전에 거부한다. 적용 도중 실패하면 새 씬의 초기 상태로 롤백하고 재시도를 위해 임시 자료를 남긴다. 원본 슬롯과 저장 형식은 바뀌지 않는다.

공용 시각을 복원하면 모든 예약이 취소된다. 복원 대상에서 제외된 전장 항목이 `ICheckpointTimerPreserver`를 구현하면 시계를 되돌리기 전에 현재 타이머의 남은 시간을 읽는다. 서비스는 복원과 롤백 모두 해당 시계가 확정된 뒤 그 시간만큼 다시 예약한다. 낮밤 신호로 날씨가 바뀌는 Stage_1은 독립 타이머가 없어 이 단계를 생략한다.

## 경제 정책과 실제 actor

World는 저장 값으로 복원한다. Progression과 Currency는 기본적으로 현재 값을 보존하며 Currency만 명시 선택으로 되돌릴 수 있다. 이 정책은 실제 제품 경제/Backend 구현 완료를 뜻하지 않는다.

터렛·적·Player 장치/탄환을 단순 Clear하는 대신 실제 상태를 재구성한다. 논리 EntityId·Player 슬롯·콘텐츠 ID를 쓰고 과거 Unity InstanceId/NetworkObjectId/Coroutine/delegate는 영속화하지 않는다. 전체 actor를 먼저 적용한 뒤 표적과 미사일 claim을 다시 연결한다. 비활성화된 이전 actor는 해석 대상에서 제외한다. 예산/예약·자동 큐·열·발사 대기·살아 있는 투사체·스킬 배치 중 의도·남은 재사용/수명도 각 원본이 제공한다.

같은 실행의 요청 중복 방지 장부와 관측 sequence는 뒤로 돌리지 않는다. 복원된 예약은 새 요청 ID로 현재 Match에 등록한다. Animator transition과 폭발/원거리 Attack trigger 미소비 프레임은 명확히 캡처를 거부한다. 동적 source 개체 writer/등록 세대 연결이 없는 source 예약도 저장 성공으로 생략하지 않는다.

## 실패와 검증 상태

Prepare는 실제 원본을 바꾸지 않는다. 적용 실패 시 준비한 모든 백업을 역순 복구하고 참조를 다시 연결한다. 백업 복구/정리에 실패하면 Fault로 잘못된 월드를 계속 실행하지 않는다. 기술적 복원 실패를 게임 패배/보상으로 만들지 않는다.

Stage_1은 `WeatherManager.Checkpoint.cs`에서 `world/weather` v1을 등록한다. 현재 날씨와 예고를 순서대로 기록하며, 예고를 만든 낮밤 구간도 저장한다. 일반 이어하기는 [낮밤 복원](../09_world/day-night-api.md) 직후 예고를 소비하지 않고 적용한다. 알 수 없는 날씨, 씬 설정과 다른 예고 개수나 타이머 방식은 적용 전에 거부한다. 이후 다른 항목의 복원이 실패하면 이전 날씨와 예고를 되돌린다.

실제 Scene의 Core writer는 외부 Weather 검증 대역을 두고 HP/배치·탄환/미사일·예약을 저장한 뒤 두 번 복원했다. 이 결과와 실제 Weather 통합은 별개다. 2인 재접속, 제품 프로필/경제 원본과 자동 저장 사건은 후속이다. 과거 제외/실험 기록은 [11월2일 HOLD](../../99_archive/planning-links/2026-11-02-feature-integration-hold.md)에 보존한다.

## 파일에서 새 Match로 복원한 검사

실제 슬롯에 저장하고 우주선으로 귀환한 뒤 `AppRoot.ResumeCheckpointAsync`로 읽어 새 Scene/새 Match에 복원했다. 적의 논리 ID·Player HP·감속·필드 시각과 출입 위치를 확인했다. 새 ID에 저장된 stage/seed/content를 적용하며 과거 SDK ID를 재사용하지 않는다. writer 거절·읽기 전 취소·Scene 입장 도중 취소에서 새 Match/적 정리와 명시 귀환도 확인했다. 이 검사에서는 날씨 검증 대역을 사용했다.

`Stage1WeatherCheckpointTests`는 Stage_1에서 플레이어 사망 후 `UseSafetyAsync()`를 호출한다. 안전장치 1회 차감, 날씨·예고·난수 유지, 다음 낮밤 전환에서 예고 1회 소비를 확인한다. 이어서 우주선에서 같은 슬롯으로 일반 이어하기를 실행한다. 새 매치의 날씨와 예고를 확인하고, 첫 추첨 직전과 직후의 `weather` 난수 상태가 원래 매치의 같은 시점과 일치하는지 직접 비교한다.

`RetryAfterSceneUnload_PreservesWeatherAndRandomStream`은 저장 후 첫 씬에만 필수 항목을 추가해 복귀를 한 번 실패시킨다. 기존 전장을 해제한 뒤 같은 임무를 새 매치에서 재시도하고, 안전장치 추가 차감 없이 사망 직전 날씨·예고·난수와 다음 전환이 이어지는지 확인한다. 독립 타이머의 재진입 성공과 롤백은 `WeatherCheckpointTests`에서 각각 검사한다.

`CancelledResume_PreservesPendingSafetyWeather`와 `ResumeCancelledAfterRecoveryCommit_DoesNotOfferCompletedRetry`는 복귀 완료 기록 저장 전후에 각각 일반 이어하기를 취소해 재시도 가능 여부가 달라지는지 검사한다. `ResumeAfterFailedRecovery_CompletesLedgerBeforeMissionNotification`은 일반 이어하기의 전장 진입 완료 알림 시점에 안전장치 차감이 추가 사용 없이 확정됐는지 검사한다. `WeatherCaptureFailure_AllowsSameSceneRecovery`와 `WeatherCaptureFailure_RejectsSceneReentry`는 날씨 보관 실패 후 기존 씬에서는 복귀할 수 있고 원본 씬이 해제된 직후부터 재진입이 차단되는지 확인한다.

Player `movement-effects` section은 각 효과의 배율과 남은 게임 초를 가진다. Enemy writer v2는 원거리 발사 전후·완료 대기와 정지 중 보류 이벤트를 가진다. 이를 생략한 구형 개발 슬롯은 현재 필수 writer/버전에 맞지 않으면 거절한다. 테스트 중인 슬롯은 현재 버전으로 새로 저장한다.
