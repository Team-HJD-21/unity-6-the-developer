# API 사용법

최종 갱신: 2026-10-29
상태: 현재 Canon / Missile 공개 API. 명령용 호환 API는 컴포넌트 참조를 사용할 수 있다.

2026-12-10 전술지도 강화 규칙을 반영했다. 기존 냉각과 일반 가동 규칙은 PR #525를 참고한다.
지속 수리 API는 PR #547로 main에 반영됐다. 플레이어 입력·실제 Stage 연결은 별도다.

네임스페이스는 `TeamHJD.Game.FieldTurrets`다. 결과 타입과 터렛 종류는 `TeamHJD.Game.FieldTurrets.Contracts`에 있다. 소비자 asmdef에서 사용하는 어셈블리를 참조해야 한다.

## ID와 읽기 전용 조회

Core 지역이 바인딩된 Scene은 `FieldTurretController.Regions`를 읽기 원본으로 사용한다. 기존 UnlockZones/UnlockedZoneCount는 독립 황재동 테스트의 구역 뷰이며 Core 상태를 대신하지 않는다. 바인딩 중 ConfigureUnlockZones는 예외, UnlockThroughZone은 false로 이중 쓰기를 거부한다. 해금은 RegionSceneBinding.TryUnlockThroughZone, 모드/Grid 변경은 확인 후 ResetPolicy로 요청한다. [상세](../01_core/core-sprint-region-and-request-api.md)

`FieldTurretInstanceRegistry`는 static 클래스다. 별도 씬 인스턴스를 만들지 않는다.

| API | 용도 |
| --- | --- |
| `GetAllSnapshots()` | 등록된 전체 터렛 복사본 |
| `GetActiveSnapshots()` | 활성 터렛 복사본 |
| `GetOperationalSnapshots()` | 실제 작동 가능한 터렛 복사본 |
| `TryGetSnapshot(int, out FieldTurretSnapshot)` | ID 하나의 최신 값 |
| `TryGetInstanceId(Transform, out int)` | 자식 Transform에서 등록된 부모 터렛 ID 조회 |
| `SnapshotChanged` | 값 변경 또는 등록 해제 후 다시 조회할 ID 통지 |

```csharp
if (FieldTurretInstanceRegistry.TryGetInstanceId(hit.transform, out int turretId)
    && FieldTurretInstanceRegistry.TryGetSnapshot(turretId, out var snapshot))
{
    // snapshot.CurrentHealth와 snapshot.Position 등을 사용한다.
}
```

ID는 로컬 런타임 식별자다. Network ID나 저장 데이터 ID가 아니다. 현재 프리팹 교체 방식의 승급과 강등에서는 기존 ID를 유지한다. 씬 제거 후 보관한 ID는 유효하지 않을 수 있다.

정식 Core Scene은 `SceneEntityIdentity`의 배치 논리 ID를 별도로 가진다. `FieldTurretBase.TryGetEntityId(out EntityId)`는 이 메타데이터를 읽고 `FieldTurretController.OwnsTurret(turret)`는 해당 전력 소유자의 실제 개체인지 확인한다. Core의 `ITurretEntityIdResolver`가 현재 Match의 논리 ID↔로컬 InstanceId를 대응한다. InstanceId를 그대로 네트워크 요청에 넣지 않는다.

FieldTurret Factory의 동적 생성 개체는 주입받은 `ITurretEntityRegistration.TryRegisterEntity(matchId, authorityAssignedEntityId, actor.InstanceId, out reason)`로 명시적으로 연결한다. Core는 실제 생성/삭제를 대신하지 않는다. 승급/강등의 실제 객체 교체는 기존 FieldTurret API를 사용하며 Core가 해당 사실에서 논리 ID 메타데이터를 이전한다. [제작·수명·배치 입력 규약](../01_core/core-sprint-region-and-request-api.md#터렛-논리-id와-실제-등록-연결)을 함께 확인한다.

## 컨트롤러 명령

| API | 결과와 의미 |
| --- | --- |
| `RequestActivation(int instanceId, bool shouldActivate)` | `FieldTurretActivationResult`. 해당 컨트롤러 소속 터렛에 요청 |
| `GetSnapshot()` | 컨트롤러 전력과 터렛 집계 복사본 |
| `TrySetMaximumPower(int)` | `bool`. 사용 중인 예약을 보존하며 연구 보정 전 기본 용량 변경 |
| `BaseMaximumPower` | 연구 보정 전 공용 기본 전력 |
| `TryApplyResearch(FieldTurretResearchProgress, IFieldTurretResearchControlUnit)` | `bool`. Host가 연구 스냅샷을 적용하고 살아 있는 터렛의 활성 예약을 일괄 재계산 |
| `DestructionPowerReturnPercent` | 파괴 시 반환 비율(0~100), 기본 50 |
| `TrySetDestructionPowerReturnPercent(float)` | `bool`. 유효한 반환 비율만 적용. 이미 파괴된 터렛은 재정산하지 않음 |

없는 ID 또는 다른 전력 공급자를 사용하는 터렛의 활성화 요청은 `PowerSourceUnavailable`이다. `GetSnapshot()`은 전역 집계가 아니라 해당 컨트롤러를 사용하는 등록 터렛의 집계다.

## 피해와 복구 및 업그레이드

Enemy처럼 일반 터렛과 CU를 같은 방식으로 공격하는 소비자는 `TeamHJD.Game.FieldTurrets.Contracts.IDamageableTarget`을 사용한다.

| IDamageableTarget API | 의미 |
| --- | --- |
| `CurrentHealth` / `MaxHealth` | 현재 체력과 Definition 기준 최대 체력 |
| `IsDestroyed` | 체력이 0인 상태 |
| `ApplyDamage(int)` | 유효한 피해가 적용됐는지 반환 |

`FieldTurretBase`와 `ControlUnitHealth`가 이 계약을 구현한다. CU는 이 계약만 공유하며 Registry, 활성화, 전력 명령에는 포함되지 않는다.

아래는 현재 `FieldTurretBase`의 명령 API다. **읽기 전용 조회와 달리 컴포넌트를 조회해서 호출하는 호환 경로**다. 모든 명령이 ID 기반 전용 인터페이스로 분리된 상태는 아니다.

```csharp
if (FieldTurretInstanceRegistry.TryGet(targetTurretId, out var turret))
{
    bool applied = turret.ApplyDamage(damage);
}
```

| FieldTurretBase API | 반환 타입 |
| --- | --- |
| `RequestActivation(bool)` | `FieldTurretActivationResult` |
| `ApplyDamage(int)` | `bool` |
| `Repair(float healthPerSecond, float deltaTime)` | `FieldTurretRepairResult` |
| `Restore()` | `bool` |
| `Repair(int amount)` | `bool`. 살아 있는 터렛을 부분 회복. 최대 체력 제한, 실제 회복 시 체력·Snapshot 변경 통지 |
| `SetLocked(bool)` | `bool` |

해금되고 살아 있는 터렛은 가동·냉각·자동 활성화 여부와 관계없이 레벨 변경을 할 수 있다. 전술지도 정지 중에도 Host가 같은 강화 명령을 처리한다. 가동 중에는 강화 후 비용으로 예약을 조정하고, 추가 전력이 부족하면 강화는 적용하면서 터렛을 OFF로 두고 기존 예약을 회수한다. 새 레벨의 터렛에는 기존 냉각 종료 시각을 넘긴다. 꺼진 터렛은 다음 활성화에서 새 비용을 예약한다. 잠금·파괴·단계 한도와 원격 명령 권한은 기존 규칙을 적용한다.

UI는 `CanModifyUpgrades`로 승급·강등 버튼을 활성화하고, 요청 시 API 결과도 확인한다. `IsOperational == false`는 과열 중 켜진 터렛도 포함하므로 업그레이드 허용 조건으로 사용하지 않는다.

`IsManualOperationBlocked`는 해당 전력 공급자의 자동 활성화가 진행 중인지 나타낸다. 이때 개별 활성화, `SetLocked`, `Repair`, `Restore`, 공격력 보너스 변경을 거부한다. 기존 `IsManualActivationBlocked`는 같은 값을 반환하는 호환 속성이다. bool API는 `false`, void 보너스 API는 미적용으로 처리하며 Console에 거부 로그를 남긴다. `Repair`는 매 프레임 호출할 수 있으므로 거부 로그 없이 결과값으로 알린다. 적의 `ApplyDamage`, 자동 처리 내부 활성화 및 게임 규칙의 구역 해금 호출은 계속 처리한다. 개발 UI에서 피해 주입·구역 변경 등 시스템 API를 수동으로 호출하는 버튼도 진행 중에는 비활성화한다.

체력이 0이면 파괴되고 비활성화된다. ON 상태 파괴는 실제 예약 전력의 기본 50%만 정수 내림하여 반환 대기로 넘기고 나머지는 해당 터렛에 예약한다. `FieldTurretController.DestructionPowerReturnPercent`로 읽고 Inspector의 `Destruction Power Return Percent` 또는 `TrySetDestructionPowerReturnPercent(float percent)`로 0~100%를 설정한다. 잘못된 값은 false를 반환하고 설정을 유지한다. 다른 `IFieldTurretPowerSource` 주입 시에도 기본 50%다. `FieldTurretBase.ReservedPower`는 이 터렛이 소유한 예약량이다.

파괴된 터렛의 ON/OFF는 모두 `Destroyed`다. 이미 OFF여서 예약이 없는 터렛은 파괴 시 추가 반환이 없다. 비활성화만으로 파괴 잔여 예약을 회수할 수 없으며 실제 객체 제거에서는 잔여분을 정리한다. Restore 성공은 잔여 예약도 반환 대기로 넘기고 최대 체력·OFF로 복구한다. 반환 대기는 0.1초마다 전력 1씩 회복한다. 복구 이후 활성화는 별도로 요청하며 설정 변경은 이미 파괴된 터렛을 다시 정산하지 않는다. Initial의 플레이어 UI에서 잠금과 해금을 직접 변경하지 않는다. 구역 해금은 Core의 게임 규칙이 관리한다.

스패너가 사용하는 `Repair(int amount)`는 양수 회복량만 받으며 초기화 전·비활성 컴포넌트·잠금·파괴·자동 활성화 진행 중이면 false다. 정수 HP를 즉시 더하고 실제 체력이 증가했을 때만 true를 반환한다. 아래의 `Repair(float healthPerSecond, float deltaTime)`와 같은 체력 처리 경로를 사용하며, 어느 API로든 최대 체력에 도달하면 남은 소수점 회복량을 비운다. 한 수리 동작에서 두 API를 중복 호출하지 않는다.
살아 있는 터렛의 체력만 회복하고 활성화, 전력 예약, 냉각 상태는 유지한다. 만피에서는 false이며 파괴 복구용 Restore와 구분한다.

레벨 승급과 강등은 `RequestLevelUpgrade`와 `RequestLevelDowngrade`로 프리팹 교체를 요청한다. 매개변수와 상태 승계 규칙은 [전체 가이드](turret-system-guide.md)의 레벨 승급 항목을 확인한다.

캐논·미사일·레이저의 기본 전투 수치는 `Assets/Data/FieldTurrets/Status`의 종류별 에셋에서 관리한다. 스테이지와 레벨별 Definition은 ID, 표시 이름, 레벨을 유지하고 같은 종류의 Status를 참조한다. 승급 자격을 열고 필드에서 실제로 승급하면 새 레벨에 해당하는 공격력·사거리·최대 체력·전력 보정이 적용된다. 캠페인 연구는 승급 보정이 반영된 수치를 기준으로 계산한다.

### 플레이어의 지속 수리

플레이어가 상호작용 가능한 무기·도구를 들었는지, 입력을 유지하는지, 대상과 거리가 유효한지는 **플레이어 측에서 검사**한다. 조건이 유지되는 동안 매 갱신에서 다음 API를 한 번 호출한다. 아래는 플레이어 연동 예시이며 기존 입력 코드에 연결된 상태는 아니다.

```csharp
using TeamHJD.Game.FieldTurrets;
using TeamHJD.Game.FieldTurrets.Contracts;

// 플레이어 측 무기·입력·거리 조건을 통과한 Update 경로에서 호출한다.
if (FieldTurretInstanceRegistry.TryGet(targetTurretId, out var turret))
{
    FieldTurretRepairResult result = turret.Repair(
        healthPerSecond: 10f,
        deltaTime: Time.deltaTime);
    // Repaired / Accumulating은 유효한 수리 진행이다.
}
```

- `healthPerSecond`는 초당 HP다. **10은 예시**이며 플레이어 무기·설정값을 인자로 전달하면 된다. 10 HP/초이면 50 HP 회복에 총 5초의 유효 호출 시간이 필요하다.
- `deltaTime`은 이번 호출이 담당하는 게임 시간이다. `Update`에서는 `Time.deltaTime`, `FixedUpdate`에서는 `Time.fixedDeltaTime`을 전달한다. 같은 수리 시간을 두 경로에서 중복 전달하지 않는다. 시간 0은 `InvalidDeltaTime`으로 거부한다.
- 호출을 멈추면 회복도 멈춘다. 코루틴이나 별도 시작·중단 호출이 필요하지 않다. 소수점 회복량은 터렛 내부에 남아 다음 유효 호출에 합산하며, 공개 체력은 정수 HP다.
- 활성화·비활성화·냉각 중 모두 수리할 수 있고, 활성 상태·냉각·전력 예약은 바꾸지 않는다. 여기서 비활성화는 터렛 OFF를 뜻하며, GameObject/컴포넌트 자체가 비활성이면 거부한다.
- 최대 체력을 넘지 않으며, 최대 체력 도달·파괴·복구·새 초기화·레벨 교체 시 소수점 잔량을 비운다. 수리 중 피해를 받아도 별도 피격 중단 규칙은 없다.
- 실제 정수 HP가 증가할 때만 기존 `HealthChanged`와 `SnapshotChanged`를 통지한다. 파괴 후 복구 이벤트 `Restored`는 발행하지 않는다.
- `CanRepair`는 현재 터렛 상태의 허용 여부다. 무기·입력·거리·회복 속도 검사를 대신하지 않으며 API도 호출 시 상태를 다시 검사한다.

| `FieldTurretRepairResult` | 의미 |
| --- | --- |
| `Repaired` | 이번 호출로 정수 HP가 증가함 |
| `Accumulating` | 유효한 진행이지만 누적량이 아직 1 HP 미만임 |
| `FullHealth` | 이미 최대 체력임 |
| `Locked` / `Destroyed` | 잠금 또는 파괴 상태. 파괴 상태에는 별도 `Restore()`가 필요함 |
| `AutoActivationInProgress` | 해당 터렛 전력 공급자의 자동 활성화 진행 중 |
| `NotInitialized` / `Inactive` | 초기화 전 또는 GameObject/컴포넌트 비활성 |
| `InvalidRepairRate` / `InvalidDeltaTime` | 해당 입력이 0 이하이거나 NaN/Infinity임 |

이 API는 로컬 회복 명령이며 네트워크 권한·거리·호출 중복을 검증하지 않는다. 멀티플레이 연결 시 플레이어/서버 측에서 요청을 검증하고 회복을 확정해야 한다. 여러 호출자의 회복량은 합산된다. CU의 `ControlUnitHealth`에는 이 API를 추가하지 않았다.

## 변경 이벤트

### UI에 필요한 냉각과 강화 조회

| 속성 | UI 사용 규칙 |
| --- | --- |
| `IsCoolingDown` / `CoolingDownRemaining` | 활성 과열 회복과 OFF 후 냉각을 함께 조회한다. 남은 시간은 게임 시간이며 표시 주기로 재조회한다. |
| `IsManualOperationBlocked` | 자동 활성화 중에는 수동 가동·정지, 수리·복구와 잠금 변경을 제한한다. 강화 허용 여부는 `CanModifyUpgrades`로 따로 확인한다. |
| `CanModifyUpgrades` | 프리팹 레벨 변경의 허용 조건이다. |
| `CanRepair` | 현재 터렛 상태에서 지속 수리를 받을 수 있는지 확인한다. |

OFF는 활성 과열 중에도 요청할 수 있다. 일반 OFF가 성공하면 즉시 비활성화하고 예약 전력을 반환 대기로 옮긴다. 전력 반환은 기존 0.1초당 1 회복 경로를 따르며 남은 과열의 냉각과 동시에 진행한다. 냉각 완료까지 반환을 미루지 않는다(2026-10-29 황재동 정정).
ON은 꺼진 터렛의 냉각·잠금·파괴 또는
자동 활성화 중에는 차단한다. 비활성 버튼의 사유는 별도 상태 텍스트나 툴팁에 표시한다.
냉각 종료와 Transform 이동을 `SnapshotChanged` 이벤트만으로 감지한다고 가정하지 않는다.


### 이벤트 수명

`SnapshotChanged`에서 받은 ID를 다시 조회한다. 등록 해제된 ID라면 `TryGetSnapshot`은 false이므로 소비자의 캐시에서도 제거한다. 이벤트 하나를 게임 규칙상의 변경 한 번과 동일하게 취급하지 않는다. 같은 요청에서 여러 번 통지될 수 있다.

Unity 메인 스레드에서 조회한다. 구독한 소비자는 종료 시 구독을 해제한다.

## 터렛 연구 연동과 테스트

실제 출격 경로는 `Assets/Scenes/Bootstrap/Startup.unity`에서 우주선을 거쳐 `Stage_1`으로 진입한다. `TurretCommandIntegrationTests`는 이 경로로 출격한 뒤 필드에서 승급·강등과 호스트 명령 처리를 확인한다.

우주선에서 호스트 캠페인의 `FieldTurretResearchSession.TryPurchase(string node)`에 카탈로그의 `Id`를 전달한다. 예를 들어 `"CAN_R"`은 캐논 구동부다. ID는 대소문자를 구분하며 저장된 ID를 변경하거나 재사용하지 않는다. 저장 항목은 기존 `nodeId`와 `rank`를 유지한다. 알 수 없는 ID와 중복 ID는 복원할 수 없다.

`FieldTurretResearchEffect`는 적용할 효과를 지정한다. `CU_H1`, `CU_H2`, `CU_H3`는 서로 다른 선행 조건과 구매 상태를 가지며 모두 `ControlUnitHealth`에 합산된다. 같은 효과의 노드를 추가하려면 기존 효과와 같은 단위로 노드 에셋을 만들고 카탈로그에 등록한다. 새 효과를 도입할 때만 효과 종류와 적용 계산을 추가한다.

필드와 전술맵은 터렛 레벨만 변경한다. 이전 저장의 개별 강화 ID와 배율은 읽을 때 버리며 승급 및 별도 공격력 보너스는 보존한다.

연구 규칙은 Assets/Data/FieldTurrets/Research/Nodes의 노드별 ScriptableObject에 둔다. 한 노드 에셋에 고정 ID, 선행 노드와 필요 단계, 구매 단계별 개방 Stage·비용·효과를 담는다. FieldTurretResearchCatalog는 전체 26개 노드를 제공한다. FieldTurretTest에서 Stage 완료를 눌러 Stage 8까지 진행하고 108 테스트 토큰으로 CU·공통·캐논·미사일·레이저 연구를 구매할 수 있다. Stage 7의 테슬라 4개 노드는 확인만 할 수 있다. 현재 레이저 집중은 빔 사격 중 유지하며 체크포인트 복원 시 초기화된다.

`GetRankLimit`, `IsEligibleForStage`, `GetPurchaseStatus`, `TryPurchase`의 `stage`에는 캠페인에서 해금한 최고 Stage 번호(`int`, 1~8)를 전달한다. 시작 시 1이고 Stage 1 최초 클리어 후 2가 된다.

`FieldTurretResearchProgress.Empty.TryPurchase(node, stage, tokens, out next, out remainingTokens)`는 연구 결과와 차감 후 잔액을 반환한다. 호출자가 두 값을 같이 확정한다. 실패하면 입력 단계와 잔액을 돌려준다. 저장에서 읽은 노드 단계는 생성자와 `IsEligibleForStage(stage)`로 검증한다.

`TryApplyResearch`에는 권한을 가진 Host가 캠페인의 연구 스냅샷과 같은 씬의 CU를 넘긴다. 빈 스냅샷이나 null로도 옛 강화는 재개되지 않는다.  최대 체력 변경은 현재 HP 비율을 보존한다. 전력 변경 시 활성 예약과 반환 대기를 검증하며, 새 용량이 예약을 감당하지 못하면 전체 적용을 거절한다.

### 우주선 터렛 연구와 호스트 캠페인

- 캠페인마다 `FieldTurretResearchSession(snapshot, isHost, canPurchase, tryCommit)`을 구성한다. `isHost`는 현재 호스트 권한을, `canPurchase`는 우주선에서 연구 구매가 가능한 상태를 실시간으로 확인한다. 게스트에게는 호스트의 스냅샷을 읽기 전용으로 제공한다. 캠페인이나 호스트가 바뀌면 이전 창을 닫고 해당 캠페인 데이터로 다시 구성한다.
- `FieldTurretResearchSnapshot.Create(stage, balance, progress)`와 `session.Capture()`는 해금된 최고 Stage, 연구 토큰 잔액, 구매한 노드의 고정 ID와 단계만 담는다. 새 캠페인은 Stage 1과 `FieldTurretResearchProgress.Empty`로 시작한다. 초기 토큰 수는 캠페인에서 정한다. 복원 시 잘못된 ID, 중복, 선행 조건 누락, 단계 초과는 거절한다.
- `session.TryPurchase(node)` 및 최초 클리어 시의 `session.TryAdvanceStage(nextStage, awardedTokens)`는 후보 스냅샷을 `tryCommit`에 전달한다. 호스트 저장 계층은 캠페인과 잔액을 검증하고 한 번에 확정한 경우에만 true를 반환한다. 실패 시 false를 반환하면 기존 상태가 유지된다. 성공하면 `Changed`가 발생한다. Stage 진행은 8까지 한 단계씩만 허용한다.
- 우주선에서는 `FieldTurretResearchPanel.Open(session)`으로 창을 열고 `Close()`와 `Closed`로 모달 입력을 정리한다. 테스트용 Stage 완료, 초기화, 108토큰은 FieldTurretTest에서만 제공한다. 우주선에서는 실제 터렛 없이 노드별 누적 효과와 다음 단계 효과를 확인할 수 있다.
- 출격 시 호스트가 Match 쓰기 권한을 얻은 뒤 월드 체크포인트 복원 전에 `session.TryApplyToField(controller, unit)`에 같은 씬의 컨트롤러와 CU를 넘기고 성공 여부를 확인한다. 실패하면 적용 완료로 처리하지 않는다.

실제 캠페인 저장과 첫 클리어 보상, 네트워크 동기화, 출격 초기화 호출, 우주선 메뉴 연결은 후속 통합 범위다. 노드별 효과와 가격은 [선행 조건 표](../../01_planning/00_turrets/00_skill-tree/turret-cu-skill-tree-prerequisites.md#노드-명세)를 따른다.
