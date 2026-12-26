# Naming and Architecture Conventions

작성일: 2026-09-08
수정일: 2026-10-09
상태: 코드·폴더·계약 명명의 Source of Truth

[문서 목차](../../README.md)

## 목적

현행 폴더 기준은 [Assets 구조와 Legacy 교체 기준](asset-layout-and-migration.md)을 따른다. 코드 루트는 `Assets/Scripts/Core`, 기능 루트는 `Assets/Scripts/Features/{Player,Enemy,Turrets,Spaceship}`다. 타입 코드와 `.asset`을 분리하며 기존 `TeamHJD.Game.*` namespace/asmdef 이름은 유지한다. 아래 Legacy는 과거 분석 영역이며 현행 Runtime 계층이 아니다.

이 규칙은 Unity 게임에서 널리 이해되는 Clean Architecture 및 게임플레이 용어를 사용해,
클래스의 책임과 의존성 방향이 이름만으로도 드러나게 한다. 특정 프레임워크를 강제하지 않으며,
일관성이 정확한 단어 선택보다 우선한다.

## 계층 이름

| 계층 | 책임 | 허용 의존성 | 예시 |
| --- | --- | --- | --- |
| `Bootstrap` | 앱 조립·수명주기 시작 | 모든 구체 구현 | `AppBootstrap`, `CompositionRoot` |
| `Domain` | 순수 게임 규칙·상태·값 | .NET BCL만 | `MatchState`, `StoryModeRules`, `MatchConfig` |
| `Application` | Use Case 조율·세션 흐름·Port | Domain, Contracts | `MatchSession`, `ProfileUseCase` |
| `Contracts` | 외부 기능의 추상 Port | Domain BCL | `IProfileService`, `IContentCatalog` |
| `Infrastructure` | 외부 SDK/저장/HTTP의 구현 | Contracts, Domain, Unity/SDK | `SteamPlatformAdapter`, `BinaryProfileCache` |
| `Content` | authoring 정의값과 Runtime 해석 | Domain, Unity authoring API | `StageDefinition`, `ContentCatalog` |
| `Presentation` | Unity Scene/UI/입력/오디오 표현 | Application, Contracts, Unity | `AppScreenPresenter`, `PlayerSceneAdapter` |
| `Legacy` | 이전 코드 레퍼런스 | 신규 의존성 금지 | 기존 `UI & Manager` |

`Domain`과 `Application`은 Unity API를 참조하지 않는다. SDK와 MonoBehaviour는 반드시
`Infrastructure` 또는 `Presentation`에 둔다.

## 클래스 접미사 규칙

| 이름 | 언제 쓰는가 | 예시 | 피해야 할 용도 |
| --- | --- | --- | --- |
| `State` | 변경되는 현재 상태 모델 | `MatchState` | ScriptableObject 원본 데이터 |
| `Definition` | 밸런스/콘텐츠 원본 정의 | `EnemyDefinition` | 런타임 mutable 값 |
| `Config` | 시작 후 불변인 실행 설정 | `MatchConfig`, `LoadoutConfig` | 사용자 저장 원본 |
| `Profile` | 계정 단위 진행도/소유 데이터 | `PlayerProfile` | 한 판의 HP/웨이브 |
| `Snapshot` | 특정 시점의 읽기 복사본 | `MatchSnapshot`, `ProfileSnapshot` | 실시간 mutable 객체 |
| `Command` | 권한 시스템에 요청하는 의도 | `TurretCommandRequest` | UI 이벤트/결과 통지 |
| `Event` | 이미 발생한 사실 | `MatchCompleted` | 상태를 바꾸라는 요청 |
| `Result` | Use Case/매치의 확정 결과 | `MatchResult`, `RewardReceipt` | 현재 상태 모델 |
| `System` | 반복 가능한 게임 규칙 계산 | `WaveSystem`, `RewardSystem` | 씬/UI/SDK 조립 |
| `Service` | 외부 또는 앱 수준 기능 | `ProfileService`, `LobbyService` | 모든 책임을 가진 Manager |
| `Repository` | 데이터 읽기/쓰기 추상화 | `ProfileRepository` | HTTP 규칙/게임 규칙 |
| `Gateway` / `Client` | 원격 API 통신 경계 | `BackendGateway`, `SteamWebApiClient` | 로컬 게임 규칙 |
| `Adapter` | Unity/SDK와 Core 계약 변환 | `PlayerSceneAdapter`, `SteamPlatformAdapter` | Domain 모델 |
| `Presenter` | State/Event를 View에 표시 | `AppScreenPresenter`, `StartMenuPresenter` | 직접 게임 규칙 실행 |
| `Controller` | 입력 또는 화면 흐름 조정 | `SceneFlowController`, `InputController` | 전역 상태 저장 |
| `Factory` | 복잡한 객체 생성 | `MatchSessionFactory` | 싱글턴 접근 래퍼 |
| `Rules` | 모드별 규칙 차이 | `StoryModeRules`, `CoopModeRules` | Unity 화면 로직 |
| `Authority` | Command 검증/실행 권한 | `ITurretCommandAuthorization`, `TurretInteractionAuthorization` | 단순 네트워크 연결 |
| `Agent` | Command를 생성하는 행위자 | `HumanPlayerAgent`, `AllyPlayerAgent` | HP/인벤토리 상태 |

## 표준 핵심 이름

```text
AppBootstrap            앱 시작 지점
AppRoot                 App 스코프 composition root
AppServices             Bootstrap 내부의 앱 서비스 집합
MatchSession            한 번의 스테이지·던전·협동 매치 수명주기
MatchState              단계/확정 결과와 초기 자료; 실제 Feature 전투 원본과 구분
PlayerProfile           계정 진행도
ContentCatalog          Definition을 검색/해석하는 API
SceneFlowController     Hub/Lobby/Match 씬 흐름
AppScreenPresenter       게임 흐름에 맞춰 앱 화면 갱신
```

새 코드의 기본 이름은 `MatchSession`과 `MatchState`다. `GameSession`, `StageSession`,
`RunState`는 레거시 또는 이전 설계 노트에서만 사용하고 새 public 계약에는 추가하지 않는다.

## Assembly reference 방향

아래 화살표는 `참조하는 쪽 → 참조되는 쪽`이다.

```text
Bootstrap      → Presentation, Infrastructure, Content.Runtime, Core.Application
Presentation   → Core.Application, Core.Contracts, Core.Domain
Infrastructure → Core.Contracts, Core.Domain
Content.Runtime→ Core.Contracts, Core.Domain
Core.Application → Core.Contracts, Core.Domain
```

`Core.Domain`과 `Core.Contracts`는 Unity assembly를 참조하지 않는다. Infrastructure와
Presentation은 서로 직접 참조하지 않고 Bootstrap에서 조립한다.

## Interface와 구현체

Port는 소비자가 필요한 동작 중심으로 `I` 접두사를 쓴다. 구현체는 구현 기술을 이름에 넣는다.

```text
IProfileService                 # Backend 프로필 연동 예정 포트
ProfileService
  ├─ IBackendGateway            # 최종 권한 원본
  └─ IProfileCache
       └─ BinaryProfileCache    # versioned local cache

IPlatformService                # 플랫폼을 선택한 실행에서만 제공
  └─ IPlatformRuntime           # 앱이 초기화와 콜백, 종료를 소유
       └─ SteamPlatformService

ITurretCommandAuthorization
  └─ TurretInteractionAuthorization
```

Binary와 Backend를 같은 권한의 대체 Repository로 만들지 않는다. Backend가 최종 Profile을
확정하고 Local Binary는 cache와 복구 보조만 담당한다.

`IManager`, `IGameService`, `IRepositoryManager`처럼 책임이 넓은 인터페이스는 만들지 않는다.

## 상속과 조합

게임 규칙/서비스에는 상속보다 조합을 사용한다.

```text
good: MatchSession(MatchConfig, MatchState, IModeRules, ...)
bad:  BaseGameManager -> InGameManager -> CoopGameManager -> PvPGameManager
```

상속이 허용되는 위치는 Unity 표현 계층의 작은 공통 동작이다.

```text
SceneAdapterBase : MonoBehaviour
  ├─ PlayerSceneAdapter
  └─ ControlUnitSceneAdapter
```

`MonoBehaviour`는 Domain/Application의 base class가 될 수 없다.

## Namespace와 파일 규칙

```text
TeamHJD.Game.Domain
TeamHJD.Game.Application
TeamHJD.Game.Contracts
TeamHJD.Game.Content
TeamHJD.Game.Infrastructure
TeamHJD.Game.Presentation
TeamHJD.Game.Bootstrap
```

`TeamHJD`는 프로젝트의 실제 회사명이며 root namespace로 사용한다. 프로젝트명과 `Core` 중복 경로는
추가하지 않는다. 별도 실제 규칙 실행기가 없는 상태에서 Simulation 이름만 붙인 객체를 만들지 않는다. 초기 `MatchSimulation`은 11월5일 구조 검토에서 제거했고 상태 전이는 `MatchState`, 실제 진행 판단은 모드 규칙과 `MatchCoordinator`가 맡는다.

- public 타입 하나당 파일 하나를 원칙으로 한다.
- 파일명은 public 타입명과 정확히 일치한다.
- enum은 값의 범주를 나타내는 명사로 쓴다: `MatchPhase`, `CurrencyType`.
- bool은 `Is`, `Has`, `Can`, `Should`로 시작한다: `IsRunning`, `CanReconnect`.
- 컬렉션은 복수형: `Players`, `Definitions`, `Commands`.
- private field는 `_camelCase`, parameter/local은 `camelCase`, public은 `PascalCase`.

## 금지/주의 이름

| 피할 이름 | 이유 | 대안 |
| --- | --- | --- |
| `GeneralManager`, `VariousManager` | 책임이 드러나지 않음 | 역할별 `System`/`Service`/`Controller` |
| `DataManager` | Content, Profile, cache, runtime state가 섞임 | `ContentCatalog`, `PlayerProfile`, `Repository` |
| `GameManager` | 앱/세션/상태 중 무엇인지 모호 | `AppRoot`, `MatchSession`, `MatchState` |
| `Util`, `Helper`, `Common` | 소유/책임이 사라짐 | 구체적인 도메인명 |
| `BaseXxx` | 상속 목적이 불분명 | interface 또는 composition |
| static `Instance` | 숨은 의존성과 테스트 오염 | Bootstrap 주입 또는 명시 parameter |

Unity/외부 SDK가 정한 이름(`NetworkManager`, `NetworkObject`)은 해당 Adapter 내부에서만
그대로 사용해도 된다.

## 공개 API와 함수 설명

Core C#의 실행문은 문장별로 줄을 나눈다. 생성자·try/catch/finally·루프/람다 본문에 여러 실행문을 한 줄로 압축하지 않는다. using과 namespace, 서로 다른 메서드 사이에는 빈 줄을 둔다. 단순 자동 속성과 짧은 식 본문은 한 줄을 허용한다. 긴 조건/인자는 의미 단위로 나누며 들여쓰기는 공백 4칸이다. UTF-8과 마지막 개행을 유지하고 한 파일 안에 LF/CRLF를 섞지 않는다. 이번 API 파일은 LF로 검수했으며 Windows checkout 시 변환은 저장소의 기존 Git 설정을 따른다. 서식 변경은 해당 작업 파일에만 적용한다.

- 새 스크립트 상단에는 역할·주요 수명을 한국어로 최대 7줄 안에 설명한다.
- Feature가 호출하는 공개 함수에는 호출 주체·시점, 반환/거부 결과와 수명 제한을 적는다.
- 권한·경계값·취소 등 오해하기 쉬운 조건을 설명하며, 문장 그대로인 구현을 반복해서 주석으로 쓰지 않는다.
