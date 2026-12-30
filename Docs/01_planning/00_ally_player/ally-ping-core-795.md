# #795 · Host가 Ally에게 핑 의도를 전달하는 경로

**양현석 · Core/UI**

#795는 Host가 승인한 핑을 동료가 읽는 지점까지 담당한다. 행동 선택은 [김진태님 인계 문서](ally-ping-handoff.md)를 따라 Player 쪽에서 연동한다. 이 PR만 적용하면 현재 동료의 판단은 그대로다.

## 호출 순서

1. [TacticalCommandController.UpdatePingInput](../../../Assets/Scripts/UI/Tactical/TacticalCommandController.cs)에서 종류와 월드 좌표를 정해 [MatchTeamPings.TrySend](../../../Assets/Scripts/Core/Bootstrap/SceneComposition/MatchTeamPings.cs)를 호출한다. Field·미니맵·전술지도는 같은 경로를 사용한다.
2. 좌표, 종류, 1초 전송 간격을 통과한 로컬 표식을 저장한다. 공격·방어·후퇴만 `LocalIntentAccepted`를 알린다. 위치·가는 중은 표시만 바꾸며 이전 요청을 지우거나 연장하지 않는다. `Confirm`과 `Receive`는 사람 간 공유에만 쓰인다.
3. [InitialStageCompositionRoot](../../../Assets/Scripts/Core/Bootstrap/SceneComposition/InitialStageCompositionRoot.cs)는 단독 출격에서, [InitialStageNetworkBinding](../../../Assets/Scripts/Core/Bootstrap/SceneComposition/InitialStageNetworkBinding.cs)은 NGO Host에서 이 알림을 연결한다. `BindStageCompanion`은 `BindStage` 이후 선택 계약인 [IAllyPingConsumer](../../../Assets/Scripts/Core/Contracts/Players/IAllyPingSource.cs)를 구현한 동료에게만 읽기 전용 소스를 건넨다. 채널과 동료 중 어느 쪽이 먼저 생겨도 현재 바인딩만 사용한다.
4. [FieldAllyPingSource](../../../Assets/Scripts/Core/Bootstrap/SceneComposition/FieldAllyPingSource.cs)는 최신 한 건만 보관한다. `Revision`은 같은 소스에서 새 요청마다 증가한다. `TryRead`는 읽어도 소모하지 않는다. 정지 중에는 읽을 수 없고 재개 후 남은 시간만 쓴다. 번호로 가점을 누적하지 않는다.

기존 `IMissionCompanion`, `teamhjd.core.match-ping.v2` 메시지 26바이트, 입력 방식은 유지한다. 화면 표시용 `TryLatest`는 발신자와 요청 번호를 반환하지 않으므로 행동 판단에 쓰지 않는다.

## 누가 언제 받을 수 있나

| 상황 | Host의 처리 |
| --- | --- |
| 동료가 없거나 수신 계약 미구현 | 화면에만 표시. 뒤늦게 연결된 동료에게 재생하지 않음 |
| 단독 출격 + 동료 | Host와 동료가 같은 전장에 있고 Host가 살아 있을 때만 전달 |
| 사람 2인 | 기존 표식을 공유. Host·Guest 어느 쪽 핑도 동료에게 전달하지 않음 |
| Guest 이탈 | NGO의 연결 인원이 한 명이 되어도 인계 성공 전에는 전달하지 않음. `HandOffGuest`가 성공하고 동료가 바인딩된 뒤의 새 요청만 사용 |
| 전술지도 일시 정지 | 입력은 허용. 표식은 실시간 7초, 요청은 전장 시간 5초 미만으로 분리 |
| Host의 필드 이탈·사망, 복구, 보스 진입, 시계 무효·역행·Epoch 변경 | 기존 요청 폐기. 같은 프레임에 우주선을 왕복해도 `PlayerMatchPresence.LeftField`에서 지움 |
| 바인딩 실패·교체·매치 종료 | 참조와 구독 해제. 폐기된 소스는 이후 요청을 읽을 수 없음 |

**시험할 UX**　정지 중 7초가 지나면 표식이 사라져도 재개 직후 요청은 유효할 수 있다. 동료가 실제로 행동을 바꾸는 시점에 플레이어가 원인을 알 수 있는지 확인한다. 지금은 수락이나 실행 완료를 표시하지 않는다. 반경과 가중치는 Player 측 시험안이며 Core는 목표물과 이동 경로를 고르지 않는다.

## 검증 기록

- [x] [FieldAllyPingTests](../../../Assets/Scripts/Core/Tests/EditMode/FieldAllyPingTests.cs)에서 종류 매핑, 입력 거절, 위치·가는 중의 기존 요청 보존, 최신 한 건, 4.9초 유효·5초 만료, 시계 복원과 인계 가능 조건을 검사했다. 인계 가능 여부는 테스트에서 직접 바꿨다.
- [x] [StageAllyPingTests](../../../Assets/Scripts/Core/Tests/EditMode/StageAllyPingTests.cs)에서 실제 Startup → 우주선 → Stage_1을 로드했다. 시험용 수신자의 연결 실패와 재바인딩, 전술지도 정지 API 사용 중 방어 핑, 실시간 표식 만료 후 재개, 같은 프레임의 우주선 위치 보고와 필드 복귀, 매치 종료를 확인했다. 입력은 `TrySend`로 직접 호출했다.
- [x] [MatchTeamPingTests](../../../Assets/Scripts/Features/Player/Tests/Editor/MatchTeamPingTests.cs)에서 같은 프로세스의 NGO·UTP Host와 Client가 공격·방어를 주고받을 때 로컬 행동 의도 알림은 0건이었다. Client 종료 후 Host가 찍은 위치는 0건, 이어서 찍은 후퇴만 1건이었다. 이 검사는 인계 이전의 전송 계층을 검증한다.
- [ ] [#861](https://github.com/Team-HJD-21/unity-6-the-developer/pull/861)의 실제 동행자와 Guest 대체 동료가 계약을 구현한 뒤 각각 목표 변경과 생존 우선순위를 확인한다. 기존 핑 시연 영상은 행동 검증에 포함하지 않는다.
- [ ] 두 PC Steam 환경에서 Guest 이탈 직전·직후, 인계 실패, 실패 후 재시작을 확인한다.

## 통합 순서

1. #795의 계약을 사용할 수 있는 기준 브랜치를 진태님에게 전달한다. 계약이 없는 브랜치에서는 관측값을 이용한 후보 평가 테스트부터 진행할 수 있다.
2. [초기 동행 바인딩](https://github.com/Team-HJD-21/unity-6-the-developer/blob/dbffe9f948f884c02e774b7760addec5d01ccac1/Assets/Scripts/Core/FieldAllyProfile.cs#L20)과 [Guest 상태 복원 후 Graph 시작](https://github.com/Team-HJD-21/unity-6-the-developer/blob/dbffe9f948f884c02e774b7760addec5d01ccac1/Assets/Scripts/Core/Bootstrap/SceneComposition/FieldAllyHandoff.cs#L72)은 #861의 조사 시점 경로다. 해당 PR의 병합과 판단 구현은 구분한다.
3. 같은 배치와 같은 두 후보를 놓고 미사용 → 공격 → 방어 → 후퇴 순으로 대상과 행동을 기록한다. 생존 대응·수리 유지·경로 실패로 바뀌지 않은 사례도 함께 남긴다.
