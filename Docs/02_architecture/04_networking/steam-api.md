# Steam SDK 사용과 개발 테스트

Steamworks.NET **2025.165.0 / SDK1.65**, commit `ea51b029a5dbcb47a99d3c1fac930b811672ed32`를 UPM Git 의존성으로 고정했다. 실제 앱의 사용자와 친구 공개 2인 로비를 SteamNetworkingSockets 기반 NGO 연결에 사용한다. 서로 다른 두 계정의 인터넷 검수, Backend ticket 검증 및 Steam 배포가 남아 있다.

## 내가 준비할 것

1. 후보 AppID **4336820**이 우리 게임인지 Steamworks 앱 관리에서 확인한다. AppID 자체는 비밀 키가 아니다.
2. 서로 다른 테스트 Steam 계정에 해당 앱 실행 권한을 준비한다. 내부 개발 계정은 Dev Comp 패키지, 외부 테스트 계정은 Release Override 키 등의 방식이다. 일반 구매용 키나 Beta branch 비밀번호만으로 미출시 실행 권한이 생긴다고 가정하지 않는다.
3. 테스트 PC에서 Steam 클라이언트에 로그인한다.2인 인수는 서로 독립된 실행 환경/계정을 사용한다.

정식 출시나 Early Access 공개는 필요 없다. 현재 AppID 번호와 실제 계정 소유권은 별개다. [Valve 내부/출시 전 테스트](https://partner.steamgames.com/doc/store/testing) · [패키지](https://partner.steamgames.com/doc/store/application/packages)

## Editor에서 실행

1. `Assets/Resources/Core/SteamAppSettings.asset`에서 AppID를 확인하고 **Use Steam**을 켠다. 기본은 기존 개발 실행을 보존하도록 꺼져 있다.
2. 프로젝트 root의 개발용 `steam_appid.txt`에도 같은 번호를 둔다. 이 로컬 파일은 Git에서 제외한다. 후보 번호를 넣어두었으며 잘못된 번호를480으로 조용히 바꾸지 않는다.
3. Play를 새로 시작한다. AppRoot가 초기화를 한 번 시도하고 `Game Debugger > Overview > PLATFORM · STEAM`에 READY 또는 실제 실패 이유를 표시한다.
4. 로컬 모드는 플랫폼 SDK 없이 시작한다. Steam 모드에서는 초기화와 사용자 확인이 끝나야 연결과 출격을 시작한다.
5. 로비 만들기 → 다른 계정에서 로비 ID 참가 또는 친구 초대 Overlay →2인 멤버 확인 →나가기 순서로 시험한다. 초대 callback은 참가할 ID를 표시하고 명시 참가 버튼을 사용한다.

### 로그인 실패와 재진입

- `Stage_1` 직접 시작 시 초기화 중에는 연결을 기다린다. 실패하면 `InitialStageNetworkBinding`이 자동 진입을 중단하고 `LastFailure`에 원인을 기록한다. 자동 재시도와 로컬 모드 전환은 하지 않는다.
- **다시 시도**를 누르면 `AppRoot.RetryPlatformAsync`가 로그인 한 건만 실행한다. Game Debugger도 같은 요청을 공유한다. 실패하면 선택 화면을 유지하고 성공하면 해당 스테이지의 진입을 한 번 재개한다.
- **메인 화면**은 매치와 연결이 없는 상태에서 로그인 없이 `Startup`으로 돌아간다. 시작 버튼을 다시 눌러도 인증을 거치며, 재시도에 성공하면 우주선으로 이동한다. 닫힌 스테이지의 진입 요청은 이어지지 않는다.
- `PlatformEntryTests`는 Editor에서 Steam 응답만 제어한다. 실제 계정의 로그인, 게임 이용 권한과 두 PC 사이의 접속 검증은 별도로 진행한다.

같은 설정으로 Standalone에 `-teamhjd-steam`을 주면 공유 에셋의 Use Steam을 바꾸지 않고 실제 SDK 모드를 선택할 수 있다. 개발용 직접 실행에는 EXE 옆/실행 작업 디렉터리의 AppID 파일과 native library가 필요하다. `steam_appid.txt`는 Steam depot에 배포하지 않는다. [Valve SDK 초기화/개발 실행](https://partner.steamgames.com/doc/sdk/api)

## 호출 예시

앱 화면/접속 흐름은 주입받은 `IPlatformService`를 사용한다. 로컬 모드에서는 이 값이 null이다. 게임 Feature가 AppRoot를 전역 검색하지 않는다.

```csharp
if (platform is not IPlatformLobbyService lobbies) return;
PlatformUser user = await platform.SignInAsync(cancellation);
// user.Provider == "steam", user.PlatformId == 실제 Steam ID 문자열
// 이 값은 NGO 연결 번호·Match 슬롯이나 Backend 인증 완료가 아닙니다.

PlatformLobby lobby = await lobbies.CreateLobbyAsync(cancellation);
PlatformLobby joined = await lobbies.JoinLobbyAsync(lobbyId, cancellation);
lobbies.OpenInviteOverlay();
lobbies.LeaveLobby();
```

위 create/join은 서로 다른 경로의 예시다. 이미 로비 안에 있으면 먼저 나가야 한다. 초대 수신은 `JoinRequested`로 전달한다. 로비 ID/Owner/멤버는 `CurrentLobby` 읽기 자료로 확인한다.

## 수명과 실패 처리

- App이 SDK를 한 번 소유하고 매 Update `IPlatformRuntime.Pump()`로 callback을 처리한다. 필드 정지·배속과 무관하게 계속 진행한다. Feature가 SDK를 따로 종료하지 않는다.
- 초기화는 AppID 일치·Steam 온라인 사용자·앱 이용 권한을 검사한다. 설치/라이선스/로그인 실패를 READY로 표시하지 않는다. `PlatformUser`는 Provider, PlatformId, DisplayName만 제공하며 매치용 PlayerId를 만들지 않는다.
- 종료 시 AppServices가 메시지 채널과 세션의 Dispose를 먼저 호출한 뒤 플랫폼을 해제한다. 실제 Steam 전송의 종료 완료 시점은 전송 어댑터를 연결한 뒤 따로 검증한다.
- 로비 생성·참가는 SDK 요청 하나씩 처리한다. Task가 취소되거나 실시간 20초 제한을 넘겨도 SDK 호출은 남아 있으므로, 늦은 callback이 만든/참가한 로비를 정리할 때까지 다음 생성·참가 요청을 거절한다. 같은 로비를 다시 요청해도 동일하다. 이렇게 해야 이전 응답의 `LeaveLobby`가 새 참가를 취소하지 않는다.
- 취소/시간 초과를 받은 호출부는 `Pump()`를 계속 유지하고 SDK 응답 정리 후 재요청한다. SDK가 끝내 응답하지 않으면 해당 플랫폼 인스턴스에서는 계속 대기 상태이며, App의 플랫폼 종료·재초기화가 필요하다. 정상 성공·실패는 callback과 대기 슬롯을 먼저 정리한 다음 Task에 전달하므로 완료 직후 이어지는 호출은 가능하다.
- 친구 초대 Overlay의 실제 표시·초대 수락은 Steam을 통한 Standalone 환경에서 인수한다.

## 이번 연결의 범위

| 제공한 것 | 별도 단계 |
| --- | --- |
| 실제 SDK 초기화·Steam 사용자 식별·callback·종료 | Backend의 ticket 검증·계정/재화 권한 |
| 2인 로비 생성·초대 수락·두 사람의 출격 확인·SteamLobbyTransport | 두 PC에서 로비 멤버와 실제 연결을 교차 확인하고 역할을 바꿔 반복 |
| 개발 모드/Steam 모드 선택과 진단 | Steam depot/비공개 branch 업로드·실제2계정 인터넷 인수 |

### 게임 안에서 SOS 사용하기

SOS가 유일한 출격 전 파티다. 같은 Windows 빌드에서 Steam으로 로그인한 뒤 메인 화면이나 첫 출격 전 우주선 왼쪽 아래에서 연다. 우주선에서는 Esc 메뉴의 SOS로도 연다. 임무 중 우주선에 잠시 들어간 경우, 이미 연결된 재출격, 일반 로컬 모드에서는 새 파티를 만들지 않는다.

| 동작 | 상대에게 보이는 내용 | 종료 방법 |
|---|---|---|
| SOS 요청 → 친구 초대 → 접속 중인 친구 선택 | 지정된 친구에게 Steam 초대를 보낸다. 게임 안에서는 받은 초대를 목록 위에 놓고 알림을 띄운다. | 요청 중 → 초대 취소 |
| SOS 요청 → 친구에게 공개 | Steam 친구가 SOS 참가 목록에서 찾는다. 개인 알림은 보내지 않는다. | 요청 중 → 공개 중지 |
| SOS 참가 → 친구 선택 → 참가 | 한 명이 합류하면 모집을 닫고 두 화면에 동료와 2/2를 표시한다. | 동료 이름 → 나가기 → 종료 |
| 우주선 → 출격 또는 출입구에서 확인 | 상대에게 준비 완료를 알린다. 양쪽 모두 동의한 뒤 연결을 시작한다. | 상대 준비 전에는 준비 취소 가능 |

출입구 확인 중 로비나 구성원이 바뀌면 출격을 중단하고 다시 확인한다. 동료가 나가도 혼자 출격하지 않는다. 준비 후에는 출입구 확인창이 다시 열리지 않는다. 양쪽이 준비하면 Esc 메뉴, 설정, 메인 이동 확인창과 SOS 창을 닫고 함께 출격한다. 로딩 화면과 플랫폼 오류 화면은 유지한다.

목록은 대기 중 5초 간격으로 갱신한다. 공개 목록은 Steam이 제공하는 친구의 게임·로비 정보에 의존한다. 친구의 플레이 정보가 보이지 않으면 직접 초대로도 확인한다. 화면을 닫거나 수신 알림에서 나중에를 선택해도 실제 로비와 초대는 유지된다. 마감된 초대는 목록에서 빠지며, 응답 전에 참가자가 바뀌면 화면에 남은 이전 요청으로 로비를 닫지 않는다.

`SteamPlatformService.Sos`가 친구와 로비 데이터를 읽고 `SosSession`이 중복 요청 및 취소를 처리한다. `SosPresenter`와 `SosPanel`은 화면과 입력만 담당한다. `AppRoot.TickSos`가 두 사람의 준비를 확인하면 기존 `LaunchFromHubAsync`로 연결한다. Steam에서 직접 수락한 경우에도 같은 참가 경로를 거치며, 게임 안에서 수신 알림을 누른 것만으로는 참가하지 않는다.

### Windows 2인 출격 확인 순서

앱은 로그인 전 `SteamPlatformService.SignedIn`을 구독한다. 첫 성공 시 `AppRoot.OnSteamSignedIn`에서 구독을 해제한 뒤 실행 인자와 초대를 한 번만 처리한다. 로그인 실패·취소 시에는 초대를 시작하지 않으며 재시도에 성공하면 같은 경로를 사용한다. 초대 처리 실패는 로그인 실패와 구분해 기록한다.

1. 같은 버전의 **Startup으로 시작하는 빌드**를 양쪽에서 쓴다. Stage_1부터 여는 개발용 네트워크 검사 빌드는 UTP 회귀 검사에만 쓴다. 두 계정에 앱 권한이 있는지 확인한다.
2. 두 PC에서 Steam을 실행하고 각각 `-teamhjd-steam`으로 시작한다. 직접 초대와 친구 공개를 따로 시험한다. 개인 초대의 알림 닫기·재열기, 요청 취소, 다른 친구가 먼저 참가한 경우, 준비 취소도 확인한다. 별도로 Host의 `-teamhjd-invite` 개발 옵션은 기존 Steam 오버레이를 연다. Guest가 Steam에서 수락하면 실행 중에는 `JoinRequested`, 게임을 끈 상태에서는 `+connect_lobby`를 사용한다. 유효한 실행 인자가 있으면 기본 설정이 로컬이어도 Steam 초기화를 요청한다.
3. 두 사람이 각자 우주선에서 출격을 확인한다. 로비장과 상대가 고정되며 실제 출격 확인 대기 한도는 60초다. Guest는 이번 준비 ID를 자기 멤버 데이터에 쓴다. Host가 Stage_1에서 수신을 연 뒤 같은 ID를 응답해야 Guest가 이동한다. 이전 준비 ID는 재사용하지 않는다. [Valve 로비 데이터](https://partner.steamgames.com/doc/api/ISteamMatchmaking)와 [초대 처리](https://partner.steamgames.com/doc/features/multiplayer/matchmaking)를 참고한다.
4. `InitialStageNetworkBinding.ConnectLobbyAsync`가 로비장만 Host로 연다. `SteamLobbyTransport`는 기존 SDK의 [CreateListenSocketP2P와 ConnectP2P](https://partner.steamgames.com/doc/api/ISteamNetworkingSockets)를 호출한다. 네이티브 연결에서 받은 ID가 고정된 상대와 같아야 수락한다. Steam ID를 NGO 연결 번호로 직접 쓰지 않는다. 로비가 없는 기존 로컬 출격에는 기존 전송을 유지한다.
5. Host의 로비 인원 2, NGO 씬 동기화 완료 2, 같은 Descriptor에 대한 준비 2를 각각 확인한다. 준비 제한은 GameFlow 기본 30초다. Host의 `TryPrepareMatch`와 `TryStartMatch`가 모두 통과해야 전투를 시작한다. Guest는 권위 Match를 만들지 않는다.
6. 준비 도중 퇴장·로비장 변경·준비 시간 초과에서 단독 출격이 일어나지 않는지 확인한다. 복귀 후 재출격, 연결 종료, 역할 교대 후 다시 초대를 확인한다. 실패 시 두 빌드의 버전·실패 단계·예외만 공유하고 티켓이나 계정 ID는 남기지 않는다.
7. 우주선 복귀 뒤 같은 로비와 소켓이 유지되면 Host가 NGO 연결 두 명과 동기화가 끝난 두 명의 ID가 같은지 확인한 뒤 함께 이동한다. Guest의 소켓만 끊어진 경우 기존 세션 종료를 최대 5초 기다린 뒤 양쪽에서 다시 출격을 준비한다. 새 준비 신호가 오기 전에 Host 혼자 장면을 이동하지 않는지 확인한다.

로비 프로토콜은 3이다. 로비 소유자가 `teamhjd.windows-build`에 Unity `Application.buildGUID`를 기록한다. 서로 다른 빌드나 빈 GUID는 출격 전에 거절한다. 두 PC에 동일한 [Windows 후보](demo-candidate.md)를 설치한다. SDK가 보고한 상대와 로비 멤버의 대조는 Backend에서 보상 권한을 판정하는 절차와 별개다. 초대 시점에는 전장 자료를 보내지 않는다.

초대 창 열기에 실패하거나 로비 생성 직후 요청이 취소되면 `PlatformInvitation.OpenAsync`가 이번 요청에서 만든 1인 로비만 떠난다. 기존 로비와 이미 친구가 들어온 로비를 보존한다. 오버레이가 정상적으로 열린 후의 취소나 친구의 거절은 이 처리에 포함되지 않는다. 두 PC 검수 시 오버레이 비활성 상태에서 첫 초대 실패 후 단독 출격이 막히지 않는지도 확인한다.

[도입 구조/후속 단계](steam-integration-design.md) · [제공자 설치](https://steamworks.github.io/installation/) · [고정 릴리스](https://github.com/rlabrecque/Steamworks.NET/releases/tag/2025.165.0)

## 실제 계정 확인 기록

AppID4336820으로 SDK가 현재 계정의 앱 이용 권한을 확인했고, 실제 로비 생성·나가기·SDK 종료가 성공했다. 실제 AppRoot의 Steam 선택/자동 초기화와 TimeScale0 상태의 callback도 확인했다. 단, 후속 반복 검사에서 Steam이 k_EResultTimeout을 반환한 실행도 있어 이를 보존하며 오류/재시도 경계를 구분한다. 성공 기록만으로 외부 서비스 안정성이나 두 계정 접속까지 검증했다고 쓰지 않는다. 실제 Standalone 결과는 최종 배치 결과를 따른다.
