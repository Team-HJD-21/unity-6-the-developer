# Core API 호출과 소유권 규약

기준일: 2026-10-15 · 상태: 현재 작업 브랜치 기준 · 관련 Issue: #445, #442, #495, #496, #526–#528

팀원이 Player·Turret·Enemy를 Core에 연결할 때 사용할 계약과 종료 책임을 정리한다. 명명 규칙은 [Convention](../00_foundations/naming-and-architecture-conventions.md), 타입·실행 흐름은 [Core README](../../../Assets/Scripts/Core/README.md)를 따른다. 아래의 공개 계약이 모두 출시용 게임 규칙을 구현했다는 뜻은 아니다.

## 호출 방향과 상태 소유권

개발 빌드에서 `CoreNetworkBuild.ReadRole`은 `--core-network-role host`와 `--core-network-role client`만 검사 실행으로 인식한다. 이 두 경우에만 실행별 임시 저장소를 만들고 종료 시 삭제한다. 역할값이 없거나 알 수 없으면 일반 저장 경로를 유지한다. Editor의 Play Mode는 별도의 프로젝트별 임시 저장 규칙을 따른다.

2026-11-11 추가: 로컬 컷씬은 [CameraManager 사용법](../03_scene-flow/camera-manager-api.md)의 `PushView`와 반환 lease를 사용합니다. 기존 출력 Camera를 보존하며 Weather/입력 소스를 임의 교체하지 않습니다. Client 낮밤 표시는 [공용 구간 기준](../09_world/day-night-api.md)을 사용하고 개인 타이머를 추가하지 않습니다.

2026-11-05 추가: [범용 Random API와 6개 파일의 교체 위치](core-random-api.md), [우주선 출입 보고 API](core-presence-report-api.md). 진태는 Core 난수를 주입받아 사용하고 Host의 실제 이동 완료 시 출입 결과를 보고한다. 난수 원본 보존과 전체 정지 판단은 Core가 소유한다. 기존 Feature 호출부 교체는 이번 변경에 포함하지 않았다.

**Random을 새로 사용하거나 기존 호출을 바꾸는 파트는 [Random 사용법](core-random-api.md)을 반드시 먼저 확인한다.** 함수 이름뿐 아니라 어떤 서비스/이름의 source를 언제 주입받고 해제하는지까지 맞춘다. 문서에 도입 이유와 기본 추첨·확률·목록/가중치·셔플·원판 좌표·저장 연결 예제가 있다.

Scene Feature의 등록은 `BindRandom`에서 `RandomBinding.Bind(streams, "weather", ref _random)`을 그대로 반환하면 된다. Core가 반환 바인딩을 해제하므로 파트별 IDisposable 클래스를 만들지 않는다. 새 부모 클래스도 필요 없다. 해제된 source는 null 대신 `IsAvailable == false`로 확인한다. 일반 계산 함수는 주입받은 `IRandomSource`를 매개변수로 전달받아 정적 함수로 사용할 수 있다. 직접 조립한 소비자의 반환값은 해당 조립부가 보관·해제한다.

현재 지역/네트워크/정식 Encounter API는 [스프린트 API 보충](core-sprint-region-and-request-api.md)을 함께 확인한다. 기존 문자열 메서드는 정식 요청으로 변환하는 호환 진입점이며, 별도 생성 경로가 아니다.

이전 `Global` 계열과의 대응은 책임을 이해하기 위한 것이며 상속·호환 계보가 아니다. 신규 구현은 해당 레거시를 호출하지 않는다.

| 이전 구조 | 현재 Core 대응 |
| --- | --- |
| `GlobalBootstrap / Global` | `AppBootstrap / AppRoot`: App 생성과 소유 |
| `GlobalServices` | `AppServices`: composition 내부 typed dependency 묶음 |
| `Game` | `MatchSession`과 Scene composition: 한 판 수명과 Unity 연결 분리 |
| `RunState` | `MatchState`: 한 판의 현재 상태. 계정 진행도는 별도 Profile |

기존 #388의 `IMatchFactory`는 후보 명칭이며 현재 생성 책임은 `MatchSessionFactory`로 구현돼 있다. 새 호출자는 존재하지 않는 후보 인터페이스를 전제로 작성하지 않는다.

| 호출자 | 계약과 동작 | 호출자가 하지 않을 일 |
| --- | --- | --- |
| Scene 조립부 | `IAppMatchHost.StartMatch(...)`로 세션을 만들고 필요한 Feature에 주입 | `AppServices`를 게임 서비스 검색기로 공개하거나 static Instance 사용 |
| Player 수명/입력 | `PlayerSceneAdapter.Bind/BindNetworkMatch`로 Feature 권한·수명 연결. 실제 입력은 Player Feature/Host 경계 | 삭제된 범용 Submit을 호출하거나 MatchState의 초기 HP를 원본으로 간주 |
| Turret 입력 | `IBattlefieldTurretInputSource.CaptureTurretLayout()` → `UpdateBattlefieldTurretLayout(...)` | `FieldTurretBase`·Transform을 Core snapshot에 보관 |
| Player·Enemy 위치 | 조립부가 `BattlefieldDynamicSpatialInput` → `UpdateBattlefieldParticipants(...)` | 별도 전역 Grid 또는 두 번째 위치 권위 모델 생성 |
| Encounter 소비자 | `IEncounterMatchConsumer.BindMatch(matchId, snapshotProvider)`로 최신 읽기 전용 공간 결과 수신 | Battlefield 분석 재구현, 과거 Match의 provider를 재사용 |
| HUD·관측자 | `session.Events.Subscribe(...)`, `session.CreateSnapshot(sequence)` | 구독 인터페이스로 이벤트 발행 또는 상태 쓰기 |

`MatchState`는 Core의 Match 상태이며 Battlefield는 파생 분석이다. 현재 Unity actor의 실제 위치·체력과 Core 전투 상태를 모두 일원화한 것은 아니다. Scene adapter는 이 전환 경계에서 값만 투영한다. 전선 기하·셀 점유와 Spawn 정책은 분리하며, 후자는 Enemy/Encounter가 소유한다.

`BattlefieldPoint.DistanceSquared(from, to)`와 `from.DistanceSquaredTo(to)`는 모두 전장 XY 평면의 직선거리 제곱을 `double`로 반환한다. 거리 한도와 비교할 때는 한도도 제곱한다.

## Command와 Query와 Event

- Command는 수행 의도다. 터렛은 `TurretCommandGateway/Service`, 스폰은 `EncounterRequestService`의 명시 요청/결과를 사용한다. 각 경계가 Match·실제 발신자·권한·중복을 검증한다. Player 이동/공격은 Player Feature/Host 경계에서 처리한다. 처리기가 없는 범용 Submit과 전용 타입은 제거했다.
- Query는 조회다. `MatchSession.Battlefield`의 immutable 결과를 현재 평가 시점에 읽는다. `MatchId`와 `Revision`, Grid 설정을 함께 해석한다. 새 snapshot이 발행돼도 과거 snapshot이 자동 변경되지는 않는다.
- Event는 이미 발생한 사실이다. `IMatchEventStream.Subscribe`가 돌려준 `IDisposable`을 구독자가 정리한다. 생성 요청 수와 실제 생성·사망·제거 수를 구분한다.

API에는 역할에 맞는 `Start / Bind / Unbind / Update / Reconfigure / Try / Create` 동사를 사용한다. 실패가 정상적인 분기인 API는 `Try...`의 bool과 사유를 확인한다. `Can...`의 true가 이후 실행 성공을 보장하지는 않는다.

## Player와 Turret와 Enemy 연결 예

아래의 `session`, `playerAdapter`, `turretSource`, `encounterConsumer`는 조립부에서 전달받은 실제 객체다. 새 전역 탐색 경로를 만들기 위한 예가 아니다.

```csharp
// Player: 조립부가 Match 수명을 연결한다. 이동/공격 실행은 Player Feature의 책임이다.
playerAdapter.Bind(session);
// Scene/Match 종료 때 조립부가 playerAdapter.Unbind()를 호출한다.

// Turret: 엔진 객체 대신 ID/XY 값으로 topology 입력을 갱신한다.
session.UpdateBattlefieldTurretLayout(turretSource.CaptureTurretLayout());

// Enemy: 각 평가 시 최신 immutable snapshot을 조회한다.
encounterConsumer.BindMatch(session.Config.MatchId, () => session.Battlefield);

// 구독은 자신이 소유한다. Scene 종료 전에 해제한다.
IDisposable subscription = session.Events.Subscribe(OnMatchEvent);
subscription.Dispose();
encounterConsumer.UnbindMatch(session.Config.MatchId);
playerAdapter.Unbind();
```

실제 조립부는 provider에서 자신의 Match가 아직 현재 Match인지 확인한다. `InitialStageCompositionRoot`의 소유권 검사와 정리 순서를 따른다. Player·Enemy 위치 수집은 기본 0.1초 간격이며 셀 점유가 바뀔 때만 Grid를 갱신한다. 터렛 topology는 배치 입력이 바뀔 때 갱신하며 과열은 배치 점을 제거하지 않는다.

잘못된 예는 `GeneralManager.Instance`로 새 Core를 찾기, Feature가 `EndCurrentMatch()`로 다른 Scene의 Match까지 끝내기, cached snapshot을 영구 최신 결과로 간주하기, `EnemySpawnExecutor.Execute`를 직접 호출해 공통 정책·관측을 우회하기다.

## Scene과 Match 종료

`IAppMatchHost.CurrentMatchId`와 자신이 생성한 ID를 대조한다. Scene 소유자는 `TryEndMatch(ownedMatchId)`를 사용하며, false는 현재 Match가 달라 종료하지 않았다는 뜻이다. `EndCurrentMatch()`는 App의 무조건 종료 경로다.

정리 순서는 현재 composition의 Encounter unbind·Player actor 정리·소유 Match 종료를 따른다. 한 소비자의 Unbind 실패가 나머지 정리를 중단하지 않도록 한다. `MatchSession.Dispose`는 이벤트 버스와 공간 Runtime을 정리하고 재호출을 허용한다. 종료 뒤 변경·명령 메서드 호출은 `ObjectDisposedException`이다. UI는 실제 바인딩의 수명에 맞춰 구독과 입력을 해제한다. 오래된 session/provider를 새 Match에 연결하지 않는다.

필드 HUD는 [Player UI API](../06_player/player-ui-api.md)의 연결을 따른다. 전술 지도의 `TacticalCommandController.Data`는 현재 Match의 터렛 프레임과 확인된 점유 셀을 읽는다. `TacticalCommandController.View`는 카메라 좌표에 표식·툴팁을 배치하고 같은 셀 상태를 지도에 그린다. 점유 색은 `TacticalTerritory.mat`에서 조정한다. 터렛 요청은 기존 `TurretCommandGateway`에서 검증한다.

Player adapter와 Scene은 해제 콜백 전에 이전 소유/입력 참조를 닫고, 여러 기능·actor·지역·FieldTurret 자원 정리를 끝까지 시도한 뒤 오류를 합쳐 전달한다. `Dispose`/`TryEndMatch`가 정리 오류를 던졌다고 이전 입력이 여전히 유효한 것으로 해석하지 않는다. 설정 실패도 rollback하며 설정 오류와 해제 오류를 함께 보존한다. 해제 중 새 Match를 재바인딩하지 않는다. Unity actor/NGO 객체의 실제 파괴는 프레임 끝에 확정되므로 참조 해제와 GameObject 제거 시점을 구분한다.

## 비동기와 실패 처리

`IProfileService`는 추후 Backend 프로필 연동을 위한 계약이다. 실제 플레이어 성장과 토큰은 현재 [성장 저장 API](growth-save-api.md)의 로컬 저장 경로를 사용한다. Backend를 연결할 때 `LoadAsync(playerId, cancellationToken)`과 `SaveAsync(profile, cancellationToken)`의 호출자는 Scene·화면·App 수명에 맞춰 취소 토큰을 소유한다. 화면이 닫혔거나 Match가 바뀐 뒤 완료된 응답은 버린다. 조회 결과가 없는 경우와 통신 오류를 구분한다.

Bootstrap은 `UnitySceneFlow`와 `BinaryCheckpointStore`를 구성한다. `new AppServices(sceneFlow)`로 실행하면 `AppRoot.Platform`은 null이고 로컬 플레이와 NGO 연결을 사용할 수 있다. Steam을 선택하면 `platform: steamRuntime`을 전달한다. 초기화 실패 시에도 이 인스턴스를 유지해 출격을 차단하고 재시도를 받는다.

`PlatformUser`는 플랫폼 계정만 나타낸다. Host가 실제 연결을 `MatchParticipantBinding`의 매치 참가자와 대응시킨다. 로비 인원, NGO 연결 수, 매치 준비 인원을 각각 확인한다. [Steam 실행과 수명](../04_networking/steam-api.md)도 함께 참고한다.

## 현재 Network 경계

#442의 기존 기반 범위는 #602의 main 최종 통합으로 이관했다. 범용 로컬 권한 객체는 제거했다. 실제 요청의 Host/참가자 검증은 NetworkMatchCoordinator와 각 Feature 요청 경계가 수행한다. Enemy의 `EnemySpawnExecutor`는 NGO Server에서 실제 NetworkObject를 생성하지만, 이것이 Player·Turret·Enemy 전체의 권한/복제/2인 종료 계약을 완성하지는 않는다.

`MatchRequestContext.RequestId`, 진단 `RequestId`, `NetworkObjectId`는 서로 다른 용도다. 기존 진단의 요청 번호를 정식 `MatchRequestContext.RequestId` GUID와 혼동하지 않는다. 정식 요청 GUID는 발신자·의도와 함께 중복 실행을 막으며 재전송 때 유지한다. 실제 터렛 배치의 `SceneEntityIdentity` 제작 키와 `TurretMatchBinding` 대응표를 공용 명령/공간 입력에서 사용한다. 로컬 InstanceId·SDK NetworkObjectId는 이 논리 ID를 대신하지 않는다.

터렛의 정식 요청/결과·실제 UTP 전송·Host 검증과 지역 전체 상태 복제는 [Core 스프린트 API](core-sprint-region-and-request-api.md)를 따른다. `TurretCommandGateway`는 Client 의도를 Host로 전달하고, 실제 연결 발신자를 검증한 서비스만 FieldTurret 상태를 변경한다. 정식 Scene/HUD 입력·표시 연결과 실제 두 프로세스 검증은 수행했다. Player/UI의 실제 권위 원격 actor 생성/이동 상태 연결과 FieldTurret의 실제 터렛 표현·전투 복제는 여전히 별도이므로 전체 협동 완성을 선언하지 않는다. 개발 actor fixture를 사용한 Core API 증거와 이 연계를 구분하며 Client 위치를 payload에 넣어 거리 검증을 우회하지 않는다.

## PoC 요청과 Editor 경계

`EncounterSceneBinding`은 정식 Scene 어댑터다. 네트워크 개설/종료와 정규 생산은 Core가 맡으며 시험 UI는 별도 명시 컴포넌트다. 자동 `MatchStart`, 게임 `RuntimeUI`, `SceneCollision`, 도구 `DebugWindow` 요청은 현재 Match snapshot을 사용하는 공통 Encounter 경로를 거친다.

`IEncounterDebugCommandTarget.TryRequestCurrentEncounter(preset, max, source, out result)`의 성공 여부와 결과를 확인한다. 수동/반복 Debugger 요청은 테스트 명령이며 출시용 Director·스테이지 진행 규칙이 아니다. `IGameDiagnosticsSource`는 조회/사실 이벤트 계약이다. 구독자는 `DiagnosticEmitted`에서 해제하고, bounded 기록의 손실·N/A를 실제 0으로 바꾸지 않는다.

`AppRoot.BattlefieldSnapshotChanged` 및 `CurrentBattlefieldSnapshot`은 `UNITY_EDITOR` 진단 경로다. 게임 Feature는 조립부가 주입한 session/provider를 사용한다. [Game Debugger 사용법](../../05_tooling/game-debugger-guide.md)은 이 게임 계약과 도구 UI를 구분해 설명한다.

## 2026-10-27 조작 요청 검증 방향

Player 등 호출 파트 → Core/Match의 권한·매치 진행 상태 검증 → FieldTurret 명령 API를 우선 설계 방향으로 삼는다. 현재 로컬 API에 원격 검증이 이미 붙었다는 뜻은 아니다. 조회 API 이동, 상태의 최종 권한, 실패 응답·동기화 계약은 후속 합의다. Enemy는 실행 로직과 네트워크 전달 계층을 분리하는 중이며 양현석의 기반 권한 작업이 개별 객체 동기화를 모두 대신하지 않는다. [주간 보고](../../01_planning/01_meetings/2026/10/2026-10-27-weekly-progress.md)
