# 초기 인계 제안 · Ally가 팀 핑을 참고해 목표를 고르는 방법

> 아래 내용은 연동 전 제안이다. 현재 #795에서는 공격·방어 지점까지 직접 이동하고 후퇴 시 플레이어에게 합류한다. 구현을 검토할 때는 [팀 핑과 자율 행동](../../02_architecture/06_player/ally-player.md#팀-핑과-자율-행동)을 기준으로 삼는다.

**Core 전달 구현 · Ally 판단 검토 요청**　양현석이 [핑 5종 #795](https://github.com/Team-HJD-21/unity-6-the-developer/pull/795)에서 동료가 핑을 읽는 경로를 구현했습니다. 진태님은 [Ally 통합 #861](https://github.com/Team-HJD-21/unity-6-the-developer/pull/861)의 후보 평가에 반영하는 구성을 제안합니다. #861의 머지 조건으로 추가할 필요는 없습니다.

## 우선 한 장면으로 보기

플레이어가 터렛 쪽에 **방어**를 찍었습니다. 동료가 관측 중인 적 두 마리 중 하나가 그 터렛 옆에 있다면 그 적을 먼저 처리할 이유가 생깁니다. 적을 정리한 뒤에도 방어 요청이 유효하고 터렛이 기존 수리 조건에 맞으면 수리 쪽에 가점을 줍니다. 동료 바로 옆에서 당장 피해야 하는 공격이 들어오면 생존 판단이 먼저입니다.

**첫 구현은 이미 발견한 대상 중 무엇을 먼저 할지 바꿉니다.** 핑만으로 원격 적을 발견하거나 빈 땅으로 출동하지 않습니다. 먼 전초기지까지 보내거나 그 자리에서 계속 경계시키는 행동은 별도 기획이 필요합니다.

| 사람이 찍은 핑 | Ally에게 기대하는 반응 | 대상이 없거나 실행할 수 없을 때 |
| --- | --- | --- |
| 위치 · 가운데 | 지도에 위치만 공유 | 기존 판단 유지. 앞선 요청도 취소하지 않음 |
| 공격 · 위 | 핑 근처의 유효한 `Combat` 후보에 가점 | 사거리·사선·접근 경로 검사 유지. 허공에 발사하지 않음 |
| 방어 · 왼쪽 | 요청 지점 근처의 위협을 먼저 고려. 그곳이 안전해지면 유효한 `Repair`·`Restore`에 가점 | 전력이 부족한 터렛을 임의로 켜거나 수리 자격을 완화하지 않음 |
| 가는 중 · 오른쪽 | 사람이 그쪽으로 가겠다는 뜻. Ally는 하던 일을 계속함 | 플레이어와 동료가 동시에 기존 방어선을 비우는 상황 방지 |
| 후퇴 · 아래 | 새 추격을 멈추고 기존 `Follow`로 사람에게 합류를 우선 검토 | 깃발 좌표는 이탈을 요청한 구역으로 해석. 그 좌표로 돌진하지 않음. 합류가 불가능하면 아래 실패 규칙 적용 |

적용 시간은 **전장 시간 5초**를 시험값으로 제안합니다. 전술지도에서 시간이 멈춰 있으면 재개 후에 판단합니다. 공격·방어·후퇴 중 가장 최근 한 건만 유효합니다.

‘후퇴 = 사람에게 합류’는 제안입니다. 플레이어가 핑으로 직접 퇴로를 정하는 방식은 이번 범위에 넣지 않았습니다.

## 바로 작업할 순서

기준은 [#851이 반영된 main](https://github.com/Team-HJD-21/unity-6-the-developer/commit/f385b38b3e0e6273601edd4a3b886dd98f943bac)과 진태님 [#861의 조사 시점 코드](https://github.com/Team-HJD-21/unity-6-the-developer/commit/dbffe9f948f884c02e774b7760addec5d01ccac1)입니다. 링크는 해당 커밋에 고정했습니다.

| 순서 | 진입점 | 변경할 일 |
| --- | --- | --- |
| 1 | [AllyPlayerDecision.Observation](https://github.com/Team-HJD-21/unity-6-the-developer/blob/dbffe9f948f884c02e774b7760addec5d01ccac1/Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerDecision.cs#L45) | 선택적 힌트 한 건을 관측값에 추가합니다. 값이 없으면 지금과 똑같이 평가합니다. 우선 테스트용 관측값으로 시험할 수 있습니다. |
| 2 | [AllyPlayerDecision.Evaluate](https://github.com/Team-HJD-21/unity-6-the-developer/blob/dbffe9f948f884c02e774b7760addec5d01ccac1/Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerDecision.cs#L162) · [Score](https://github.com/Team-HJD-21/unity-6-the-developer/blob/dbffe9f948f884c02e774b7760addec5d01ccac1/Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerDecision.cs#L261) | 행동 가능 여부와 생존 판단을 먼저 통과한 기존 후보에만 가점을 계산합니다. 아래 작업 유지 분기와 전환 문턱까지 확인해 주세요. |
| 3 | [AllyPlayerActor.TryObserveAction](https://github.com/Team-HJD-21/unity-6-the-developer/blob/dbffe9f948f884c02e774b7760addec5d01ccac1/Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerActor.cs#L66) · [ObserveActionCandidates](https://github.com/Team-HJD-21/unity-6-the-developer/blob/dbffe9f948f884c02e774b7760addec5d01ccac1/Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerActor.cs#L87) | Core 계약 반영 후 판단할 때 한 번만 읽어 Observation에 복사합니다. 포인터·HUD·NGO는 조회하지 않습니다. 기존 적·터렛 후보 목록을 그대로 사용합니다. |
| 4 | [StartStageGraph](https://github.com/Team-HJD-21/unity-6-the-developer/blob/dbffe9f948f884c02e774b7760addec5d01ccac1/Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerActor.cs#L202) · [UnbindStage](https://github.com/Team-HJD-21/unity-6-the-developer/blob/dbffe9f948f884c02e774b7760addec5d01ccac1/Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerActor.cs#L215) | Graph 시작 시점의 번호까지는 무시합니다. 중복 시작 호출로 기준 번호를 다시 올리지 않습니다. 해제할 때 소스, 처리 완료 번호, 후퇴 실패 상태를 비웁니다. |
| 5 | [DecideAllyAction.OnStart](https://github.com/Team-HJD-21/unity-6-the-developer/blob/dbffe9f948f884c02e774b7760addec5d01ccac1/Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerGraphActions.cs#L72) → [AllyPlayerBrain.RequestStageAction](https://github.com/Team-HJD-21/unity-6-the-developer/blob/dbffe9f948f884c02e774b7760addec5d01ccac1/Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerBrain.cs#L76) | 기존 Graph 요청과 실행을 유지합니다. 같은 목표를 다시 고를 때 사격·장전·경로를 처음부터 재시작하지 않는지 확인합니다. |

### 점수만 바꾸면 놓치기 쉬운 세 가지

1. **목숨이 먼저입니다.** [현행 평가](https://github.com/Team-HJD-21/unity-6-the-developer/blob/dbffe9f948f884c02e774b7760addec5d01ccac1/Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerDecision.cs#L164)는 행동 불가 상태를 먼저 걸러냅니다. 최근 피격 또는 체력 저하로 위험하고, 근접 위협에 즉시 공격·회피할 수 있다면 그 대응을 핑이 밀어내지 않게 합니다. 이때는 모든 핑 가점과 후퇴 분기를 건너뜁니다. 피격만으로 모든 판단을 중단하지도 않습니다.
2. **진행 중인 수리와 복구에는 별도 분기가 있습니다.** [현재 작업 유지와 중단된 복구 재개](https://github.com/Team-HJD-21/unity-6-the-developer/blob/dbffe9f948f884c02e774b7760addec5d01ccac1/Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerDecision.cs#L200)는 점수 비교 후 결과를 덮어쓸 수 있습니다. 1차안은 공격·방어 때문에 이미 진행 중인 작업을 끊지 않습니다. 다만 중단된 복구를 다시 시작할 때는 실제로 가점을 받은 후보가 있는 경우에만 우선 재개를 풀고 일반 비교에 참여시킵니다. 안전한 후퇴는 작업 유지 분기보다 먼저 검토합니다. 후퇴로 중단할 때는 기존 취소 경로를 사용하고 복구 진행도를 초기화하지 않습니다.
3. **Follow는 후보 점수표에 없습니다.** [기존 Follow 분기](https://github.com/Team-HJD-21/unity-6-the-developer/blob/dbffe9f948f884c02e774b7760addec5d01ccac1/Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerDecision.cs#L216)는 후보가 없을 때 동작합니다. 후퇴를 점수 하나로 처리할 수 없습니다. 유효한 `FollowTarget`을 확인하고 기존 추종 경로 검사를 통과하는 범위에서만 합류합니다. [AllyPlayerFollow](https://github.com/Team-HJD-21/unity-6-the-developer/blob/dbffe9f948f884c02e774b7760addec5d01ccac1/Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerFollow.cs#L8)의 정지 거리 2, 최대 추종 경로 10을 유지합니다. 접근 실패 시 같은 번호로 매 틱 재시도하지 않고 기존 판단으로 복귀합니다. 합류 직후에는 요청이 끝날 때까지 새 추격을 억제하되 근접 위협에는 반응합니다.

## 튜닝 초안

아래 숫자는 비교 실험 시작값입니다. 확정 기획이나 Inspector 기본값으로 간주하지 않습니다.

- 현재 [BindStage 설정](https://github.com/Team-HJD-21/unity-6-the-developer/blob/dbffe9f948f884c02e774b7760addec5d01ccac1/Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerActor.cs#L181)은 기본점 20, 거리당 1 감점, 현 행동 유지 2점, 전환 문턱 1점입니다. 반경과 가중치는 기존 `Settings`에서 조절할 수 있게 둡니다.
- 거리 `d`는 **핑 지점과 후보 대상** 간의 월드 거리입니다. Ally에서 대상까지의 기존 거리 감점은 그대로 둡니다. 반경 6 안에서 `가점 = 가중치 × max(0, 1 − d / 6)`을 한 번만 더합니다. 공격과 방어 위협의 가중치는 6, 안전한 방어 시설 작업은 4로 시작합니다.
- 예를 들어 현재 적은 3유닛 앞에 있어 19점(20−3+2), 다른 적은 5유닛 앞에 있어 15점입니다. 두 번째 적 한가운데 공격 핑을 찍으면 21점이 되어 전환합니다. 1유닛 빗나가 20점이 되면 차이가 1점이라 기존 적을 유지합니다. 두 사례 모두 현재 적은 핑 반경 밖이고 생존 대응이나 시설 작업 유지 조건이 없는 상황입니다.
- 방어 지점에 대응 가능한 전투 후보가 있으면 그곳의 시설에는 추가 점수를 주지 않습니다. 적이 사라졌다고 수리가 항상 시작되는 것은 아닙니다. [현장 서비스 조건](https://github.com/Team-HJD-21/unity-6-the-developer/blob/dbffe9f948f884c02e774b7760addec5d01ccac1/Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerTurretService.cs#L11)과 [전투 후보 수집](https://github.com/Team-HJD-21/unity-6-the-developer/blob/dbffe9f948f884c02e774b7760addec5d01ccac1/Assets/Scripts/Features/Player/AllyPlayer/AllyPlayerCombat.Detection.cs) 범위를 유지합니다. CU를 직접 수리하는 행동도 새로 만들지 않습니다.

## Core와 맞출 계약

[IAllyPingSource.cs](https://github.com/Team-HJD-21/unity-6-the-developer/blob/codex/team-ping-stage1-20261210/Assets/Scripts/Core/Contracts/Players/IAllyPingSource.cs)에 계약이 있습니다. #795가 아직 없는 브랜치에서는 가점 계산과 무신호 회귀 테스트부터 진행하면 됩니다. 계약을 중복 선언하지 말고 연동 시 `TeamHJD.Game.Contracts`를 참조해 주세요. 기존 `IMissionCompanion`의 서명은 유지합니다.

- `AllyPlayerActor`가 선택적으로 `IAllyPingConsumer`를 구현합니다. `BindAllyPings(IAllyPingSource source)`에서 해당 Stage의 읽기 전용 소스를 받습니다.
- Graph 시작 때 `source.Revision`을 기록합니다. 이후 `source.TryRead(out AllyPingHint hint)`가 성공하고 `hint.Revision`이 시작 기준과 이미 거절한 번호보다 클 때만 사용합니다. `hint.Kind`는 `Attack / Defend / Retreat`, `hint.Position`은 `BattlefieldPoint`입니다. 시간과 만료는 Core가 판단합니다. 지도 정지 중에는 `TryRead`가 false를 반환하고, 재개 후 남은 시간 동안 다시 읽을 수 있습니다.
- 읽는 것만으로 소모하지 않습니다. 같은 요청이 유효한 동안 매번 현재 후보를 기준으로 다시 계산합니다. 가점을 누적하거나 기존 점수를 변경하지 않습니다. 새 요청이 오면 이전 요청은 되살리지 않습니다.
- 만료·전장 이탈·재시작·동료 교체 후에 이전 요청을 재생하지 않습니다. 가점이 사라진 뒤에도 기존 자율 판단으로 같은 대상을 선택할 수 있습니다. 전술지도로 인한 일시 정지만으로는 보류 중인 요청을 지우지 않습니다.

**Core 검사 결과**　실제 `Stage_1`에서 시험용 수신자로 정지·재개와 요청 폐기를 확인했습니다. NGO 2인 전송도 확인했습니다. 아래 항목은 실제 동료 행동을 연결한 뒤 확인해야 합니다.

## 진태님 완료 확인

- [ ] 신호가 없거나 위치·가는 중만 찍혔을 때 같은 입력으로 기존 행동과 목표가 그대로 나온다.
- [ ] 두 적을 놓고 위 19점·21점·20점 사례, 반경 밖, 동점, 도달 불가, 사망한 표적을 확인한다.
- [ ] 방어 중 가까운 위협이 사라질 때 수리·복구 자격을 다시 검사한다. 핑만으로 정상 터렛 수리나 파괴 터렛 활성화가 시작되지 않는다.
- [ ] 후퇴 중 피격·회피, 작업 중단, 추종 대상 부재, 경로 실패가 있어도 멈추거나 같은 작업을 반복하지 않는다.
- [ ] [Stage_1_AllyPlayerTest](https://github.com/Team-HJD-21/unity-6-the-developer/blob/dbffe9f948f884c02e774b7760addec5d01ccac1/Assets/Scenes/Tests/Stage_1_AllyPlayerTest.unity)에서 단독 행동을 확인한 뒤 실제 `Stage_1`에서 소환 동료와 Guest 대체 동료를 각각 확인한다.

**회신에 필요한 내용**　재현한 씬, 동료 합류 방식, 핑 종류, 변경 전후 행동·대상, 바뀌지 않았다면 어떤 조건이 우선했는지 한 줄씩 부탁드립니다. HUD에 별도 디버그 문구를 추가할 필요는 없습니다.

근거는 [12월 4일 기획회의](https://github.com/Team-HJD-21/unity-6-the-developer/blob/a41bc902e00aad745a1896ab09ed63bb206e1ebf/Docs/99_archive/2026-12-04/planning-review.md#L12), [12월 5일 회의](https://github.com/Team-HJD-21/unity-6-the-developer/blob/a41bc902e00aad745a1896ab09ed63bb206e1ebf/Docs/99_archive/2026-12-05/regular-meeting.md#L26), [담당 범위](https://github.com/Team-HJD-21/unity-6-the-developer/blob/a41bc902e00aad745a1896ab09ed63bb206e1ebf/Docs/03_team/TEAM_ROLE_OWNERSHIP.md#L132)입니다. 두 회의에서는 자율 행동을 먼저 살펴보기로 했습니다. 이 문서는 그 뒤의 연동 검토안입니다.
