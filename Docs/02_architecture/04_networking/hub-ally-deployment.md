# 우주선 동료와 전장 인계

## 우주선 호출 담당

1. 호출 동작이 성공한 뒤, 우주선에 이미 생성한 AllyPlayerBrain 루트 하나를 `AppRoot.TryRegisterHubAlly(actor)`에 전달한다. true일 때만 출격 예약이다. 같은 개체 재등록은 허용하되 새 동료로 덮어쓰지 않는다.
2. 호출 취소 시 `TryUnregisterHubAlly(actor)`가 true이면 행동 중지·비용 반환·오브젝트 처리는 호출부 소유다. 출격 요청 이후에는 소유권을 넘긴 루트를 직접 파괴하지 않는다.
3. 플레이어, 다른 씬의 개체, 활성 매치, Client, 등록된 다른 Ally는 거절한다. 등록 성공이 인간 Guest와 동시에 3인 출격한다는 뜻은 아니다. 실제 2인 출격은 인간 슬롯을 우선하며 우주선과 함께 해당 동료가 해제된다. 초대와 비용 정책은 호출부와 별도 협의한다.

## Core 동작

같은 프로세스의 단독 출격에서만 허브 루트를 비활성화하고 Single 전환 동안 임시 보존한다. Stage_1의 조립이 끝나면 해당 Scene으로 옮겨 두 번째 PlayerStart 또는 현지 시작점에서 기존 FieldAllyProfile로 참조를 다시 연결한다. 사람의 프로필이나 체크포인트, 보상 슬롯을 추가하지 않는다. 매치 종료와 함께 제거한다. 전환 실패로 허브가 남으면 원래 부모와 활성 상태를 복구하고, 허브가 사라진 실패에는 보존한 개체를 정리한다.

우주선 오른쪽 방에서 [SummonAlly](../../../Assets/Scripts/Features/Player/AllyPlayer/SummonAlly.cs)가 E 입력을 받고 2.5유닛 안에 있는 플레이어에게 동료를 연결한다. 동료가 이미 있으면 중복 생성을 막는다. [SpaceshipReturnDoor](../../../Assets/Scripts/Features/Spaceship/SceneFlow/SpaceshipReturnDoor.cs)가 본실에 도착한 동료를 등록하고, 등록이 거절되면 생성한 개체를 정리한다.

## 전장 동행자 연결 API

이미 생성한 동료를 연결할 때는 Host의 전장 조립이 끝난 뒤 [InitialStageCompositionRoot](../../../Assets/Scripts/Core/Bootstrap/SceneComposition/InitialStageCompositionRoot.cs)의 `BindLocalCompanion`을 호출한다. [MatchPlayerActorScope](../../../Assets/Scripts/Core/Presentation/Scene/MatchPlayerActorScope.cs)는 동료 한 명의 `PlayerSceneAdapter`를 사람 명단과 별도로 관리하고 매치 정리 시 연결을 해제한다.

`BindLocalCompanion`에서 어댑터 연결 후 전장 연결이 실패하면 `UnbindCompanion`이 해당 동료의 등록을 비우고 어댑터를 해제한다. 같은 매치에서 같은 동료로 재시도하거나 다른 동료를 연결할 수 있다. 해제 중에도 오류가 발생하면 최초 연결 오류와 함께 전달한다.

Guest 슬롯처럼 어댑터가 이미 연결된 개체는 `BindStageCompanion`부터 사용할 수 있다. [IMissionCompanion](../../../Assets/Scripts/Core/Presentation/Scene/IMissionCompanion.cs)의 `BindStage`가 로컬 플레이어와 필드 시계, 입력 잠금, 종료 신호를 받는다. 호출 측은 필요한 상태 복원을 마친 후 `StartStageGraph`로 행동을 시작한다. 우주선에서 온 동료는 `FieldAllyProfile.Bind`에서 바로 행동을 시작한다. 협동 중 이탈한 Guest를 대체하는 동료는 `FieldAllyHandoff.Register`에서 권위 등록과 체크포인트 복원, 잔탄·재장전 상태 적용을 마친 뒤 행동을 시작한다. [전장 인계 절차](network-match-api.md)

Guest 인계에 실패하면 [NetworkFieldPlayerScope](../../../Assets/Scripts/Core/Bootstrap/SceneComposition/NetworkFieldPlayerScope.cs)가 새 동료 정리와 기존 Guest의 권위 등록 복구를 각각 시도한다. 정리나 복구 중 추가 오류가 발생하면 최초 인계 오류와 함께 전달한다.

## 확인

`HubAllyDeploymentTests`는 Startup에서 Play에 진입해 우주선에서 프로필 원본을 생성하고 취소·재등록, 전장 도착 ID와 사람 수, 귀선을 확인한다. 실제 호출 버튼이나 비용 정책은 검증 범위 밖이다.
