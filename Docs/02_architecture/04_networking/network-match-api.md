# Network Match 구조와 Feature 연결

기준일: 2026-10-28. 상태: 현재 Core 통합본의 구현 설명. [수동 인수](../../99_archive/planning-links/2026-10-28-core-acceptance.md)와 [관리 책임](../02_match/match-management-responsibilities.md)을 함께 읽는다. 전체 코드가 main에 반영된 상태와 구분한다.

## 구성과 소유권

```mermaid
flowchart TD
    App[AppRoot / AppServices] --> Session[NgoNetworkSession]
    App --> Match[NetworkMatchCoordinator]
    Match --> Wire[NGO transport adapters]
    Session --> NGO[NetworkManager / NGO]
    Wire --> NGO
    Match --> Scene[InitialStageNetworkBinding]
    Scene --> Compose[InitialStageCompositionRoot]
    Compose --> Rules[MatchCoordinator / MatchSession]
    Scene --> Commands[TurretCommandSceneScope / Gateway]
    Commands --> D[FieldTurret Feature]
    Scene --> Replica[지역 / 터렛 표시 / 환경 / 최종 결과]
    Replica --> View[Client 읽기 모델 / HUD / 화면]
```

App은 연결/전송 수명을 소유하고 Match 조립은 한 판의 바인딩·구독을 소유한다. 실제 Player·터렛·Enemy 객체와 전투 상태는 해당 Feature의 서버 writer가 관리한다. 순수 C# Domain/Application에서 NGO 타입을 직접 참조하지 않는다.

## 연결과 한 판의 상태

연결 상태는 `Disconnected / StartingHost / StartingClient / Hosting / ConnectedClient / Stopping / Faulted / Disposed`다. Match 상태는 `Idle / Preparing / Running / Ended / Disposed`로 별도다.

```mermaid
sequenceDiagram
    participant H as Host
    participant N as NetworkMatchCoordinator
    participant C as Client Scene
    participant F as Host Feature
    H->>N: TryStartHost 후 TryPrepareMatch
    N-->>C: 확정 Descriptor / 참가자 / Stage / Grid
    C->>C: 참조·슬롯·설정 검증
    C->>N: MarkLocalReady
    H->>N: TryStartMatch
    N->>F: 권위 Match 조립 / 명시 CU 초기화
    N-->>C: 시작·읽기 snapshot
    F->>N: 불변 MatchCompletion
    N-->>C: 결과 / gameplay 차단
    H->>N: 명시 End 또는 재시작 의도
```

정확한 공개 Scene 진입점은 `InitialStageNetworkBinding.TryStartHost()`, `TryStartClient()`, `TryPrepareMatch()`, `TryStartMatch()`, `TryEndMatch()`, `ShutdownConnection()`이다. 내부 준비 신호와 Feature 조립은 바인딩이 처리한다. SinglePlayerHost 진입 정책은 같은 API를 순서대로 호출하며, 참가자 수만 보고 임의의 협동 Match를 시작하지 않는다. 현재 준비 시 접속한 1~2명을 고정한다.

Stage 조립부는 직접 실행과 NGO Host에 같은 Stage ID, 콘텐츠 버전, 기본 난이도와 난수 시드를 제공한다. Host는 실제 참가자를 고정하고 Stage 제작 연결을 확인한 뒤 Grid를 읽는다. 전송용 `NetworkMatchDescriptor`의 ID와 준비 세대는 `NetworkMatchCoordinator`에서 생성한다. Client는 수신한 설정을 같은 Stage 제작 검사로 대조한 뒤 준비를 알린다.

## 식별자와 요청

| 식별자 | 유효 범위 |
| --- | --- |
| ConnectionId / NGO ClientId | 현재 연결. 재접속 뒤 같은 사용자로 임의 재사용하지 않음 |
| PlayerId | 확정 Descriptor의 참가자 |
| MatchId | 한 판. 재시작하면 새 값 |
| DescriptorId / 준비 세대 | 이번 준비·전송 문맥. 늦은 이전 메시지 격리 |
| EntityId | 현재 Match의 논리 객체. Feature 교체 시 규약에 따라 연결 |
| NetworkObjectId | 실제 NGO 객체 수명. PlayerId/EntityId와 동일시하지 않음 |
| RequestId | 명령의 GUID. 재전송과 충돌 구분 |

터렛 요청은 `ITurretCommandRequester`를 주입받아 제출한다. Gateway가 SDK 실제 발신자를 참가자와 대조하고, Host가 Match/gameplay·거리·생존·상태를 확인한 뒤 FieldTurret API를 실행한다. UI는 pending/거부/확정 결과를 표시한다. 지원 의도는 ON/OFF, CU 자동 활성화, 레벨 승급/강등이다. Repair/Restore는 아직 이 명령 집합에 없다.

## 협동 출격에서 Host가 읽는 Player

Stage_1 조립이 끝나면 `InitialStageNetworkBinding.OnStarted`가 `NetworkFieldPlayerScope`를 엽니다. Host는 Descriptor의 원격 참가자마다 같은 씬의 제작된 `PlayerStart`와 실제 Player 프리팹으로 actor를 생성합니다. 각 actor의 PlayerId·슬롯을 설정한 뒤 기존 `RegisterAuthorityPlayerActor(matchId, playerId, actor)`로 등록합니다. 등록 lease는 터렛 명령, `PlayerMatchPresence`, 구조와 체크포인트 연결을 함께 닫습니다. 이탈한 Guest의 등록은 인계할 때, 남은 등록은 Match·Scene 종료 때 해제합니다.

Client의 로컬 Player는 이동 방향과 대시 입력 순번을 보냅니다. Host는 NGO 연결 ID를 현재 Descriptor의 참가자와 대조하고, 같은 준비 세대의 최신 입력을 해당 actor에만 적용합니다. 일정 시간 새 입력이 없으면 움직임을 정지합니다. 육지 제한·충돌·대시·체력은 Host의 기존 Player 컴포넌트가 처리합니다. Client 카메라와 HUD는 기존 로컬 Player에 연결되며, 그 Player가 Host의 확정 위치와 체력을 받아 표시합니다.

`IPlayerInteractionActor`가 읽는 위치·생존과 `PlayerMatchPresence`의 현장 여부는 야간 기습, 터렛 검증, Battlefield·정적 점유가 공유합니다. Enemy는 기존 미점유 셀 판정과 예약 취소 규칙을 사용합니다. 새로 출격하면 새 Descriptor와 Player actor가 등록됩니다. 발사·스킬·장비·원격 포털과 개인 성장의 동기화는 Player/UI의 별도 연결 범위입니다.

## 2인 전장에서 Guest가 나갈 때

| 시점 | Host 처리 |
| --- | --- |
| 출격 준비 중 | 기존 준비를 종료한다. 인계할 캐릭터가 아직 없다. |
| 전투 진행 중 | 같은 MatchId와 전장을 유지한다. Guest 슬롯은 기존 Ally Player가 이어받는다. |
| 결과 확정 뒤 | 기존 종료 처리를 따른다. Ally를 새로 생성하지 않는다. |
| Host 종료 | 매치를 정리한다. 다른 PC로 권한을 넘기지 않는다. |

1. [NetworkMatchCoordinator](../../../Assets/Scripts/Core/Application/Networking/NetworkMatchCoordinator.cs)의 출격 명단은 고정한다. 현재 명령 권한은 `TryResolveParticipant`로, 사람 수는 `ConnectedParticipantCount`로 판단한다. 이탈한 연결은 입력·터렛 명령, 점유·환경·터렛 표시 전송과 결과 전달 대상에서 빠진다. Host만 남으면 일시정지·전술지도·상태창의 1인 정지 규칙을 적용한다.
2. [InitialStageNetworkBinding](../../../Assets/Scripts/Core/Bootstrap/SceneComposition/InitialStageNetworkBinding.cs)은 연결 종료 콜백이 끝난 뒤 한 번만 인계한다. 기존 캐릭터의 원격 전용 입력 잠금을 우회하지 않는다. [FieldAllyProfile](../../../Assets/Scripts/Core/FieldAllyProfile.cs)이 [Core 리소스](../../../Assets/Resources/Core/FieldAlly.asset)에 연결된 Ally 프리팹과 기존 행동 그래프에 지역·CU·경계 위치·난수를 전달한다. 별도의 테스트 생성기는 사용하지 않는다.
3. [FieldAllyHandoff](../../../Assets/Scripts/Core/Bootstrap/SceneComposition/FieldAllyHandoff.cs)는 Host가 보유한 해당 슬롯의 체크포인트 섹션만 메모리에서 옮긴다. 캐릭터 인스턴스가 바뀌어도 PlayerId와 슬롯은 유지한다. 위치·체력·무기 등은 각 작성기가 지원하는 범위에서 이어받는다. 이 과정에서 전장 저장을 불러오거나 Guest의 개인 저장을 쓰지 않는다. 복원에 실패하면 새 개체를 정리하고 기존 등록을 돌려놓는다. 오류를 기록하고 Host 전장은 유지한다.
4. 지금은 같은 판의 재접속, 추가 모집, 이탈자 보상 확정이 범위 밖이다. Steam 로그인 상태만 일시적으로 끊긴 동안 NGO 연결이 살아 있으면 인계하지 않는다.

Windows 검증 빌드에서 [2인 실행 도구](../../../tools/Test-CoreNetworkPair.ps1)를 기본 옵션으로 실행하면 CU 파괴·결과 수신 후 이탈을 검사한다. `-GuestLeave`로 실행하면 진행 중 Guest에게 피해를 준 뒤 실제 연결을 닫는다. Host에서 동일 매치·두 캐릭터·인계 위치와 체력·자율 이동·CU 파괴 후 결과와 정리를 확인한다. 두 실행 모두 같은 PC의 UTP 검증이다.

## 완료·표시·정리

`NetworkMatchCoordinator.IsGameplayRunning`이 공용 준입 상태다. 연결이 유지되어도 결과 확정 후에는 새 gameplay를 받지 않는다. 최종 결과와 지역/터렛/환경 전송은 각각 Match/준비 세대·revision을 확인한다. 결과를 전달하기 전에 Session/anchor를 없애지 않는다.

`HasPendingCompletion` 동안 결과 송신을 처리한다. 이 값은 모든 Client의 제품 수준 UI 인수 ACK를 보장하지 않는다. Client 단독 Scene 결정은 거부한다. Host의 1~2인 공동 재시작/이동은 NGO 전체 로드 완료→전원 Feature 준비→명시 시작 경로로 연결했다. 관련 규칙은 [Scene API](../03_scene-flow/scene-flow-api.md), [화면 API](../03_scene-flow/screen-management-api.md)에 있다.

AppRoot.Update의 공통 pump는 Unity 주 스레드에서 전송/조율 작업을 진행한다. NGO의 NetworkTickSystem은 SDK가 관리한다. 공통 pump, 게임 시간, 물리 FixedUpdate, 날씨 갱신 주기를 하나의 Tick으로 취급하지 않는다.

## 현재 구현의 경계

- Stage_1의 Host 원격 Player 이동과 체력은 공용 연결을 사용한다. 발사·스킬의 복제와 각 Feature의 상태 복제는 Player/UI·FieldTurret·Enemy/Encounter의 연결 범위다.
- Steam 인증·초대·매칭, SOS·중도 참가·Host Migration·제품 전체 협동 플레이는 이번 기반 범위 밖이다.
- 권위 Initial_Stage는 NGO ServerTime 기반 공용 시계를 쓰고 Weather는 공용 예약을 사용한다. Client 시각 anchor 복제·참가자 위치에 따른 필드 정지도 연결했으며 실제 두 프로세스의 세대 교체를 확인했다. 실제 원격 Player의 포털/출입 요청은 담당 연결이 필요하다. [시간 API](../02_match/match-time-api.md)의 계약을 따른다.
- SDK 두 인스턴스·개발 actor·이전 Windows fixture 성공과 최신 두 실행 파일의 실제 Player 게임 인수를 구분한다.

공유 시 Player/UI의 서버 actor 등록 시점과 FieldTurret·Enemy/Encounter의 원본 writer/표시 복제 경계를 확인한다. 공동 Scene 이동은 Core가 구현했으며 실제 두 실행 파일의 세 Match·귀환 검사와 Player 전투 복제 인수를 구분한다. 현재 Runtime을 재설계한다고 발표하기 전에 실제 API와 후속 제안을 분리해 설명한다.


## 공용 시간·참가자 위치 읽기 (2026-11-02)

서버 소유 `NetworkMatchAnchor`의 `NetworkMatchTimeState`로 정지·배속·epoch·revision·현재 준비 세대와 참가자의 우주선 위치를 복제한다. 기존 NGO 연결을 재사용하고 Client에 시계/위치 쓰기 권한을 주지 않는다. `MatchTimeSceneReplication`이 같은 SDK 서버 시각에서 읽기 시계를 계산해 Scene Feature에 연결한다. [현재 시간 API와 검증 수준](../02_match/match-time-api.md#client-읽기와-네트워크-전송)을 따른다. 협동 필드 Player의 이동·체력은 위 조립 범위에서 전송한다. 원격 출입 요청은 별도 경로다.

## 11월5일 공유 Scene 검증

`NgoSceneFlow`는 고정 참가자 집합 전원의 NGO 완료를 기다린다. 로드 중 접속 집합 변경·미완료·timeout·Host 종료는 입장 성공으로 취급하지 않는다. NGO SDK의 완료 callback 내부에서 곧바로 다음 Scene 작업을 시작하지 않고 내부 정리 뒤 진행한다. 실시간 deadline도 별도로 둔다.

`GameFlow.LaunchMissionAsync`의 Host 출격이 Scene 로드 이후 `StartAfterSceneTravelAsync`를 호출한다. 새 descriptor에 모든 참가자의 준비 응답이 모여야 `TryStartMatch`한다. 직접 Manual 경로는 여전히 TryPrepare→CanStart→TryStart 순서로 사용할 수 있다. Client는 같은 Scene의 실제 조립이 끝난 뒤 App 흐름을 Mission으로 반영한다.

격리 Windows 같은 Build의 Host/Client에서 협동 Match3개(모두 새 ID), 공유 귀환2회, Client 시계·환경 Match 일치, AppRoot1개와 마지막 Enemy0개를 확인했다. 이 결과가 실제 원격 Player 생성·공격 입력 복제·Steam 인증을 보장하지 않는다.


## 2026-11-14 통합 변경 — 두 시간 anchor

Stage 진행에서 기존 Field만 보류할 때에도 Client Player·낮밤 공용 시간은 계속 간다. `NetworkMatchAnchor.TimeState`/`FieldTimeState`와 `InitialStageCompositionRoot.BindTimeReplica(common, field)`로 분리했다. 각각 Host만 쓰며 Client는 일치하는 준비 세대·epoch의 쌍을 받은 뒤 바인딩한다. [공용/Field 시간 API](../02_match/match-time-api.md)를 참고한다.

추가 NetworkVariable로 전송 배치가 달라져 Core 소유 연결의 NGO ProtocolVersion을1로 올렸다. `NgoNetworkSession`이 새 Host/Client를 시작하기 전에 설정하고, 이미 실행 중인 외부 연결은 변경하지 않는다. 이전 실행 파일과 혼용하지 않는다. 실제 UTP SDK2개에서 Core 연결 시작·실제 Prefab의 두 NetworkVariable 전달·Field만 정지/재개를 확인했다. 실제2인 Player/Steam Build 인수는 별도다.
