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

## 2인 전장 동기화와 담당별 연결

Host와 Guest는 NGO 프로토콜 5를 사용하는 같은 빌드로 접속한다. NGO가 연결과 메시지 전달을 처리한다. Core가 참가자·출격 세대와 행동 순서를 검사한다. 캐릭터의 현재 장비, 조준, 쿨다운, 명중과 피해는 Player·Enemy 원본에서 판정한다.

Guest는 로컬 계정의 성장 저장을 읽고, 준비 응답에 해금된 액티브 스킬과 강화 수준, 후보 네 칸, 현재 허브 세션에서 선택한 Q/E를 한 번 포함한다. 계정 저장이 없으면 기본 폭탄 후보로 준비한다. Host가 현재 참가자와 출격 세대, 스킬 수준 범위, 선행 해금, 후보와 Q/E의 일치 여부를 검사한 뒤 해당 Guest의 캐릭터에 적용한다. Guest에도 같은 구성을 적용하며, 전투 중 Q/E 변경은 Host가 기존 장착 요청으로 처리한다. 개인 XP, 토큰, 패시브와 성장 저장 파일은 전송하지 않는다. Guest의 스킬 강화와 후보 구성은 이 출격 동안 고정된다.

세계 체크포인트의 Player 장착 섹션 v16은 출격용 액티브 스킬 구성을 별도로 기록한다. 복귀나 Guest 슬롯의 Ally 인계에서 해당 Q/E를 검증할 때 사용하며, 개인 성장 저장에는 적용하지 않는다.

| 경로 | 자료와 확인할 동작 |
|---|---|
| `InitialStageNetworkBinding.FieldPartner` | Host는 원격 캐릭터를 직접 읽고, Guest는 위치·체력 메시지에 함께 온 Host 상태를 읽는다. 양쪽 중 한 명이 필드를 떠나면 각 클라이언트가 이탈을 확인한 시점에 관측값을 지운다. 매치 종료 또는 1초간 미수신 시에도 null이다. 복귀 후 새 관측 전까지 이전 값을 표시하지 않는다. 이 값으로 충돌체나 두 번째 로컬 Player를 생성하지 않는다. |
| `NetworkFieldPlayerScope.ReceiveInput` | Host는 사망·필드 이탈·시뮬레이션 정지 중 이동을 중단한다. 이때 도착한 이동과 대시 순번은 소비하고 적용하지 않는다. 마지막 이동 패킷에서 0.3초가 지나면 전투 요청이 계속 도착해도 이전 이동 방향을 지운다. |
| `IFieldCombatBinding.Requested` | Guest가 1~4 무기 슬롯, 사격 시작·해제·취소, 정밀 사격, 재장전, 포털 이동, 설치물 회수, Q/E 장착·시전·해제와 목표 좌표를 전달한다. 입력에 행위자나 피해량을 싣지 않는다. |
| `NgoFieldPlayerTransport.OnCombat` | 고정 2인 연결의 발신자, 세대, 순번, 자료 크기와 값 범위를 확인한다. 중복·과거 요청은 폐기한다. |
| `NetworkFieldPlayerScope.ReceiveAction` | 해당 연결의 살아 있는 Field 캐릭터가 필드 시계에 따라 행동할 수 있을 때만 `QueueRemoteRequest`로 넘긴다. 실제 수행한 Player가 `Performed`를 발행해야만 Host가 수행자와 결과를 전송한다. |
| `PresentConfirmed` | Guest에서 해당 캐릭터의 결과를 표현한다. 장비 소모·피해·보상을 다시 계산하지 않는다. |

`PlayerControlState.Combat.cs`가 Player 루트에서 계약을 구현한다. Host의 `RemotePlayerInputController`는 신뢰 채널로 수신한 요청을 프레임마다 하나씩 순서대로 꺼낸다. 원격 캐릭터는 Host의 키보드·마우스를 읽지 않는다. `PlayerWeaponSelection`, `PlayerAttack`, `PlayerWeaponAmmo`와 `PlayerSkillController`가 해당 캐릭터의 장비·연구·설치 범위·쿨다운을 검사한다. 정지 방향을 포함한 주기적 이동 패킷은 연사와 충전을 유지한다. 이동과 전투 입력이 모두 0.3초간 끊기거나 필드를 떠나면 대기 입력과 누르고 있던 조작을 해제한다.

- `PrecisionFire`는 Host가 해당 요청을 처리하는 순간 정밀 조준 중일 때만 한 발을 시도한다. 마지막 탄을 썼거나 시간이 만료되면 요청을 버리고 일반탄을 소모하지 않는다.
- Guest는 휠과 무기 순환 키 입력을 전환 방향으로 보낸다. Host는 각 입력을 처리할 때 현재 장비에서 한 칸씩 이동하며, 숫자키는 지정 슬롯을 사용한다.
- Guest의 Q/E 시전과 설치 확정은 별도 요청으로 보낸다. Host는 요청에 담긴 스킬이 현재 해당 슬롯에 있을 때만 실행한다. 냉기폭발 시전 요청을 보냈다면 충전 상태 표시가 도착하기 전에 키를 놓아도 해제 요청을 같은 슬롯으로 보낸다.
- Guest는 자기 포털 근처에서 R을 누르면 `TravelPortal`을 보내고 재장전 요청을 생략한다. Host는 자기 포털의 거리·차폐와 연결 상태, 대기 시간, 도착 공간을 확인한다. 거절된 이동은 재장전으로 전환하지 않는다.
- F는 `RecoverDevice`를 보낸다. Host가 해당 플레이어의 포털과 터렛 중 회수 가능한 가장 가까운 장치 하나를 고른다. 구조 가능한 동료가 있으면 구조가 우선한다.

`teamhjd.match.field-combat-status.v5`는 이동 전송 주기에 맞춰 조준 방향과 표시 상태를 교환한다. Guest는 조준 방향을 보내며 Host는 Guest의 현재 무기·잔탄·재장전, Q/E 종류·수량·대기 시간·호스트가 판정한 준비 여부, 정밀 사격 잔탄, 냉기 충전·연사 자세, 본인 터렛 3칸의 상태, 소유 포털 A·B의 존재 여부와 좌표, 안전장치 복귀 횟수와 동료의 무기·조준·이동 효과를 보낸다. 본인과 동료의 방벽은 각각 3칸의 체력 비율을 보내고 활성화된 칸만 양 끝 좌표를 덧붙인다. 이 채널은 최신 상태만 적용하고 단발 연출은 기존 신뢰 채널의 행동 확정으로 실행한다. 시전 확정에는 실행 당시의 스킬 번호가 들어간다.

- Guest는 Host가 보낸 준비 여부로 스킬 입력을 표시한다. 방벽은 남은 수량이 있으면 재충전 중에도 사용할 수 있다. Guest의 방벽은 같은 칸의 표시를 갱신하며 표적 등록과 충돌·피해 판정은 Host가 맡는다. 포털은 충돌체를 끄고 해당 위치에서 상호작용 안내를 표시한다.
- 플레이어 터렛은 Q/E에서 해제해도 각 슬롯의 설치 여부·체력·복구 시간과 설치된 본체의 위치·포신 방향을 동기화한다. 수량과 설치 대기 시간에 관계없이 상태창을 열고, 설치 가능한 슬롯만 대기 시간이 끝난 뒤 선택할 수 있다. Guest가 가까이 가면 본인 터렛에 회수 안내가 뜨며 Host가 회수를 판정한다. 동료가 같은 씬에 설치한 터렛은 설치 여부를 1바이트로 묶고, 설치된 칸마다 체력·최대 체력·좌표·포신 방향을 전송한다. 발사 연출은 설치자와 슬롯 번호를 함께 확인한다.
- `TurretFire`는 Host가 발사를 확정할 때만 슬롯 번호와 조준점을 보낸다. Guest는 본인 슬롯의 포신에서 표시용 탄환만 재생한다. 적 탐색·피해·파괴·복구 판정은 Host가 수행한다.

Guest에서 `PlayerPartnerView`는 `FieldPartner`가 유효할 때만 동료의 캐릭터·무기·동작과 감속·속박을 표시한다. 체력 표식은 보간된 동료 본체의 화면상 경계를 따라 표시한다. 동료나 시한폭탄 표시에는 물리·피해 판정을 추가하지 않는다. 동료가 보관·복구 중인 터렛의 정보와 개인 성장 저장은 전송하지 않는다.

보스방 입장이 확정되기 전에는 이전 씬의 터렛을 `DeployedElsewhere`로 전송해 소유자 카드에 설치 상태와 체력을 유지하고 외형과 회수 후보에서는 제외한다. 입장이 확정되거나 보스전 직전 저장으로 복귀하면 Host가 참가자별로 살아 있는 터렛을 회수한다. 소유자는 기존 슬롯 동기화로 `Available` 상태와 남은 체력을 받는다.

`NgoFieldPlayerTransportTests`는 같은 프로세스의 UTP 두 연결을 사용한다. 중복·이전 세대·잘못된 발신 방향을 거부하고 Host의 명시적 확인이 오기 전에는 결과가 없음을 확인한다. 개발 빌드의 `CoreNetworkBuild.ObserveClient`도 동료의 정상적인 체력과 Host ID를 받은 뒤에만 다음 단계로 넘어간다. 실제 장비·적 피격은 별도로 두 PC에서 확인한다.

### 개발 빌드 검사에서 환경과 배속이 도착하는 순서

`CoreNetworkBuild.ObserveClient`는 2배속을 보고한 뒤 1배속과 새 환경 버전을 모두 기다린다. 환경이 먼저 도착하면 다음 프레임에도 배속은 2일 수 있다. 이때 비교 기준을 덮어쓰면 이미 도착한 갱신을 계속 기다리게 된다. `SendOnce`에서 실제 2배속 확인을 보낸 시점의 버전을 한 번만 기록한다. 게임의 시계나 판정은 바꾸지 않는다.

2026-12-25 Windows 개발 빌드에서 같은 PC의 UTP 2프로세스로 세 번 연속 검사했다. 두 번째 실행의 Client 로그에는 `CORE_NETWORK_PROBE_ENV_BEFORE_CLOCK 2 -> 3`이 기록됐다. 2배속 시 환경 버전 2, 1배속 복귀 시 버전 3과 낮 잔여 299.96초를 확인했다. 매번 11단계 및 터렛 7건을 통과했고 두 프로세스가 정상 종료했다. Steam을 통한 두 PC 검수는 남아 있다.

두 창에서 직접 재현하는 방법과 자동 검사의 범위는 [Stage_1 로컬 2인 실행](local-pair-play.md)에 정리했다.

## 협동 출격에서 Host가 읽는 Player

Stage_1 조립이 끝나면 `InitialStageNetworkBinding.OnStarted`가 `NetworkFieldPlayerScope`를 엽니다. Host는 Descriptor의 원격 참가자마다 같은 씬의 제작된 `PlayerStart`와 실제 Player 프리팹으로 actor를 생성합니다. 각 actor의 PlayerId·슬롯을 설정한 뒤 기존 `RegisterAuthorityPlayerActor(matchId, playerId, actor)`로 등록합니다. 등록 lease는 터렛 명령, `PlayerMatchPresence`, 구조와 체크포인트 연결을 함께 닫습니다. 이탈한 Guest의 등록은 인계할 때, 남은 등록은 Match·Scene 종료 때 해제합니다.

Client의 로컬 Player는 이동 방향과 대시 입력 순번을 보냅니다. Host는 NGO 연결 ID를 현재 Descriptor의 참가자와 대조하고, 같은 준비 세대의 최신 입력을 해당 actor에만 적용합니다. 일정 시간 새 입력이 없으면 움직임을 정지합니다. 육지 제한·충돌·대시·체력은 Host의 기존 Player 컴포넌트가 처리합니다. Client 카메라와 HUD는 기존 로컬 Player에 연결되며, 그 Player가 Host의 확정 위치와 체력을 받아 표시합니다.

`IPlayerInteractionActor`가 읽는 위치·생존과 `PlayerMatchPresence`의 현장 여부는 야간 기습, 터렛 검증, Battlefield·정적 점유가 공유합니다. Enemy는 기존 미점유 셀 판정과 예약 취소 규칙을 사용합니다. 새로 출격하면 새 Descriptor와 Player actor가 등록됩니다. 무기·사격·스킬과 플레이어가 설치한 포털은 위의 전투 계약을 사용합니다. 개인 성장 저장은 해당 계약으로 전송하지 않습니다.

## 2인 전장에서 Guest가 나갈 때

| 시점 | Host 처리 |
| --- | --- |
| 출격 준비 중 | 기존 준비를 종료한다. 인계할 캐릭터가 아직 없다. |
| 전투 진행 중 | 같은 MatchId와 전장을 유지한다. Guest 슬롯은 기존 Ally Player가 이어받는다. |
| 결과 확정 뒤 | 기존 종료 처리를 따른다. Ally를 새로 생성하지 않는다. |
| Host 종료 | 매치를 정리한다. 다른 PC로 권한을 넘기지 않는다. |

1. [NetworkMatchCoordinator](../../../Assets/Scripts/Core/Application/Networking/NetworkMatchCoordinator.cs)의 출격 명단은 고정한다. 현재 명령 권한은 `TryResolveParticipant`로, 사람 수는 `ConnectedParticipantCount`로 판단한다. 이탈한 연결은 입력·터렛 명령, 점유·환경·터렛 표시 전송과 결과 전달 대상에서 빠진다. Host만 남으면 일시정지·전술지도·상태창의 1인 정지 규칙을 적용한다.
2. [InitialStageNetworkBinding](../../../Assets/Scripts/Core/Bootstrap/SceneComposition/InitialStageNetworkBinding.cs)은 연결 종료 콜백이 끝난 뒤 한 번만 인계한다. 기존 캐릭터의 원격 전용 입력 잠금을 우회하지 않는다. [FieldAllyProfile](../../../Assets/Scripts/Core/FieldAllyProfile.cs)이 [Core 리소스](../../../Assets/Resources/Core/FieldAlly.asset)의 프리팹을 제공한다. `MatchPlayerActorScope.SpawnRemotePlayers`가 Guest의 PlayerId와 슬롯으로 개체를 생성하고 `PlayerSceneAdapter.Bind`를 한 번 호출한다. 프로필이 준비한 `AllyPlayerActor`는 Stage에서 Host Player와 필드 시계, 입력 잠금, 종료 신호를 받아 AI 실행부를 초기화한다.
3. [FieldAllyHandoff](../../../Assets/Scripts/Core/Bootstrap/SceneComposition/FieldAllyHandoff.cs)는 Host가 보유한 해당 슬롯의 체크포인트 섹션만 메모리에서 옮긴다. 캐릭터 인스턴스가 바뀌어도 PlayerId와 슬롯은 유지한다. 위치·체력·무기 등은 각 작성기가 지원하는 범위에서 이어받는다. 이 과정에서 전장 저장을 불러오거나 Guest의 개인 저장을 쓰지 않는다. 새 권위 등록과 섹션 복원이 성공하면 보스전에서는 해당 슬롯을 교체한 뒤 `StartStageGraph()`를 호출한다. 일반 전장에서는 슬롯 교체 없이 호출한다. 행동 그래프가 시작되면 Host가 캡처한 이탈 직전의 잔탄과 재장전 시간을 다시 적용하고 방벽과 유도 비콘을 인계한다. 복원이나 Graph 시작에 실패하면 새 개체를 정리하고 기존 등록을 돌려놓는다. 오류를 기록하고 Host 전장은 유지한다.
4. 지금은 같은 판의 재접속, 추가 모집, 이탈자 보상 확정이 범위 밖이다. Steam 로그인 상태만 일시적으로 끊긴 동안 NGO 연결이 살아 있으면 인계하지 않는다.

Windows 검증 빌드에서 [2인 실행 도구](../../../tools/Test-CoreNetworkPair.ps1)를 기본 옵션으로 실행하면 CU 파괴·결과 수신 후 이탈을 검사한다. `-GuestLeave`로 실행하면 진행 중 Guest에게 피해를 준 뒤 실제 연결을 닫는다. Host에서 동일 매치·두 캐릭터·인계 위치와 체력·자율 이동·CU 파괴 후 결과와 정리를 확인한다. 두 실행 모두 같은 PC의 UTP 검증이다.

## 완료·표시·정리

`NetworkMatchCoordinator.IsGameplayRunning`이 공용 준입 상태다. 연결이 유지되어도 결과 확정 후에는 새 gameplay를 받지 않는다. 최종 결과와 지역/터렛/환경 전송은 각각 Match/준비 세대·revision을 확인한다. 결과를 전달하기 전에 Session/anchor를 없애지 않는다.

`HasPendingCompletion` 동안 결과 송신을 처리한다. 이 값은 모든 Client의 제품 수준 UI 인수 ACK를 보장하지 않는다. Client 단독 Scene 결정은 거부한다. Host의 1~2인 공동 재시작/이동은 NGO 전체 로드 완료→전원 Feature 준비→명시 시작 경로로 연결했다. 관련 규칙은 [Scene API](../03_scene-flow/scene-flow-api.md), [화면 API](../03_scene-flow/screen-management-api.md)에 있다.

AppRoot.Update의 공통 pump는 Unity 주 스레드에서 전송/조율 작업을 진행한다. NGO의 NetworkTickSystem은 SDK가 관리한다. 공통 pump, 게임 시간, 물리 FixedUpdate, 날씨 갱신 주기를 하나의 Tick으로 취급하지 않는다.

## Stage_1 보스방 동반 입장

기존 출격에 등록된 참가자만 같은 Match에서 이동한다. 점유율 100% 이후 보스전 진입 조건과 생존 확인은 기존 Host 규칙을 따른다. 보스방에서 신규 SOS 참가, 재접속 또는 추가 인원 슬롯을 허용하는 기능은 포함하지 않는다.

1. Host의 `InitialStageCompositionRoot`는 로컬 생성 목록 대신 `MatchFieldSceneScope`의 현재 등록을 읽는다. 보스방 진입 전에 Guest가 교체되었다면 같은 PlayerId로 등록된 새 개체가 그 슬롯을 사용한다. 등록 누락·중복 및 전환 도중의 개체 교체는 완료로 처리하지 않는다.
2. NGO가 `Stage_1_BossRoom`을 추가로 로드한다. `FinalBattleSceneDriver`가 `MatchConfig.Players` 순서에 맞춰 서로 다른 `FinalBattleSceneLayout.playerStarts`에 권위 개체를 배치하고 Host만 보스를 생성한다.
3. `NetworkBossParty`는 출격별 채널과 요청 순번으로 이동을 구분한다. Client는 자신의 연결로 결정된 슬롯에만 로컬 개체를 옮기고 응답한다. 응답에 플레이어 ID나 좌표를 받지 않는다. Host는 대기 중인 연결의 같은 순번 응답만 처리한다. 접속자가 없는 대체 슬롯은 Host가 직접 옮긴다.
   - 이동을 요청하기 전에 Host의 `NetworkFieldPlayerScope`가 위치 전송을 멈춘다. 도착 응답을 기다리는 동안 보스방의 마지막 위치가 복귀한 Client에게 전송되는 것을 막는다.
   - 이동 메시지는 종류 1바이트, 이동 요청 순번 4바이트, 직전 씬의 마지막 상태 순번 4바이트가 공통이다. 입장 요청에만 Host가 생성한 최종 보스의 `NetworkObjectId` 8바이트를 붙인다. 위치 상태는 별도 채널로 오므로 Client는 이전 씬의 마지막 순번 이하인 상태를 버린다. 양쪽 모두 같은 버전으로 검사한다.
   - Client는 지정된 보스가 NGO에 생성될 때까지 최장 10초간 기다린다. 활성 필드에 생성된 동적 보스 루트는 로컬 배우와 함께 보스방으로 옮긴 뒤 필드 렌더러를 숨긴다. 보스 HUD에 전환을 알리고 도착을 회신한다. 실패하면 도착으로 처리하지 않는다.
   - Host는 입장 확인 후 최초 한 번과 체력 변경 시에만 `BossHealth`를 보낸다. 종류 1바이트, 이동 순번 4바이트, 개체 ID 8바이트, 현재·최대 HP 각 4바이트다. Client는 현재 출격·입장 순번·보스 ID가 일치하는 Host의 값만 표시한다. Guest의 `EnemyHealth`에 피해를 다시 적용하지 않는다. 복귀와 연결 해제 시 대기 값과 HUD 연결을 해제하고 필드 표시를 복원한다.
4. Host는 보스방 로드 전에 전장을 저장한다. 저장 중 참가자가 교체되면 복귀 지점을 교체하지 않는다. 도착 시점과 도입 연출 직후에도 출격 명단의 실제 개체와 씬을 확인한다. 실패하면 Client와 Host가 원래 위치를 복구하고 반환을 확인한 뒤 방을 해제한다. Client의 보스 연출과 전투 표현은 별도 검수 대상이다.
5. 보스 전투 중 Guest 연결이 종료되면 Host의 기존 매치를 유지한다. `NetworkFieldPlayerScope.HandOffGuest`가 원격 입력을 닫고 같은 PlayerId의 전투 상태를 Ally에게 넘긴다. `FieldAllyHandoff.Register`는 Stage에서 권위 등록을 마친 뒤 기존 Guest가 현재 보스 슬롯의 참가자인지 확인한다. 새 Ally를 그 보스방으로 옮겨 Host와 같은 씬에서 동행자를 연결하고 상태를 복원한다. 성공한 뒤에만 `FinalBattleActorSnapshot.HandOffTo`가 보스방의 현재 위치·속도를 넘기고 전장 복귀 지점은 유지한다. 슬롯 교체 후 행동 그래프를 시작하고 방벽과 유도 비콘은 기존 객체와 표적 ID를 유지한 채 소유자를 넘긴다. 활성화에 실패하면 이전 Guest의 보스 슬롯과 권위 등록을 복구한다. 이동·복구 중에는 명단을 교체하지 않는다.
6. 전멸 후 안전장치를 사용하면 교체된 Ally도 Field로 돌아온다. 보스 진입 전 저장한 플레이어 정보는 `BossPlayerWriter`가 같은 슬롯의 현재 등록 객체에 복원한다. 이후 재입장에도 이 Ally가 참여한다. 비용·횟수 정책이나 재접속을 추가하지 않는다.

검증 절차는 Stage_1 두 명 출격 → 점유율 100% → 양쪽 보스방 도착 → 전투 시작 후 Guest 종료 → Host에서 같은 매치와 슬롯·위치·HP 확인 → 전멸 → 안전장치 → Field 복귀 → 재입장 순서다. `-GuestLeave`는 Field 이탈 검사이므로 보스방 이탈은 별도로 재현한다.

### 재현

Windows 개발 빌드를 `CoreNetworkBuildPipeline.BuildWindowsDevelopment`로 생성한 뒤 `./tools/Test-CoreNetworkPair.ps1 -BossRoom`을 실행한다. 일반 2인 검증과 달리 컷씬 렌더링을 위해 Direct3D 11을 사용한다. 두 프로세스가 Stage_1에서 같은 정적 매치를 확인하면 검사기가 점유 셀만 100%로 설정한다. 이후 실제 보스전 진입 경로에서 Host 개체 둘과 Client 로컬 개체의 씬·슬롯별 좌표, Host 전투 단계와 시작 저장을 확인한다. 자연 플레이로 100%를 달성하는 과정과 전투 완료 검사는 포함하지 않는다.

보스방 검사는 `Static → BossRoom`으로 바로 진행하므로 결과의 `partnerReentry`는 빈 목록이다. 일반 실행과 `-GuestLeave` 실행은 `Release`와 `Restart`를 거치며 Host 로컬·원격과 Client 로컬의 필드 복귀 기록 세 건을 모두 검사한다. `-BossRoom`과 `-GuestLeave`는 별도로 실행한다.

## 현재 구현의 경계

- Stage_1의 Host 원격 Player 이동과 체력은 공용 연결을 사용한다. 발사·스킬의 복제와 각 Feature의 상태 복제는 Player/UI·FieldTurret·Enemy/Encounter의 연결 범위다.
- Steam 인증·초대·매칭, SOS·중도 참가·Host Migration·제품 전체 협동 플레이는 이번 기반 범위 밖이다.
- 권위 Initial_Stage는 NGO ServerTime 기반 공용 시계를 쓰고 Weather는 공용 예약을 사용한다. Client 시각 anchor 복제·참가자 위치에 따른 필드 정지도 연결했으며 실제 두 프로세스의 세대 교체를 확인했다. 우주선 출입 요청은 플레이어가 설치한 포털 간 이동과 별도로 다룬다. [시간 API](../02_match/match-time-api.md)의 계약을 따른다.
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

## 일반 스폰용 플레이어별 화면

Host의 `InitialStageCompositionRoot.GetPlayerViewBounds(MatchId)`는 전장에 남은 생존자별 화면을 월드 XY 사각형 목록으로 반환한다. 다른 매치, 비활성 매치와 Guest에서는 비어 있다. 화면마다 별도로 반환하므로 멀리 떨어진 두 플레이어 사이의 빈 공간이 보존된다. 점유·터렛 시야·탐사 기록·공격 사거리와 분리한다.

`TeamHJD.Game.Bootstrap.SceneComposition.IEncounterPlayerViewConsumer`는 선택 계약이다. Core가 기존 Encounter를 바인딩하기 전에 `SetPlayerViewSource`로 조회 함수를 넘기고 해제할 때 null을 넘긴다. Enemy는 그 함수를 보관하고 `EncounterPipeline`의 `getPlayerViewBounds`에 연결한다. 자동 편성 요청마다 한 번 읽고 여유 거리와 NavMesh 보정 후 최종 검사는 Enemy에서만 처리한다. 공급자가 없으면 기존 동작을 유지한다.

시점 전환 중에는 전술지도나 컷씬의 화면 대신 기본 Field 화면을 캐릭터 중심에 둔다. Guest는 이동과 독립된 `teamhjd.match.field-view.v1` 채널에 카메라 추적 오차와 종횡비를 최대 초당 10회 보낸다. Host에서 연결·매치 세대·순번을 확인하고 Host 캐릭터 위치와 기본 카메라 높이로 복원한다. 지연 때문에 Guest가 본 픽셀과 약간 다를 수 있다. 종횡비가 0 이하 또는 4 초과이거나, 플레이어를 화면 밖으로 밀어내는 값, 0.5초 이상 지난 보고는 사용하지 않는다. 이 값은 전투 판정이나 권한 위치를 쓰지 않는다.

Windows 개발 빌드로 `tools/Test-CoreNetworkPair.ps1`을 실행한다. Host의 `CORE_NETWORK_PROBE_FIELD_VIEWS count=2`는 두 참가자의 위치가 화면에 포함되고 잘못된 매치 요청이 비었음을 의미한다. 실제 Enemy 스폰 필터 적용은 공급자를 연결한 뒤 별도 확인한다.
