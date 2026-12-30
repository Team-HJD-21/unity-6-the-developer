# 두 사람의 전장 구조

- Guest의 실제 Player에서 F를 누르면 기존 `IPlayerRescueConsumer`가 `GuestRescueInput`을 호출한다. `NgoFieldPlayerTransport`의 `field-player.v4` 입력 33바이트 중 마지막 1바이트로 누름과 해제를 보낸다. 같은 빌드를 사용한다.
- Host는 연결 번호에 대응한 참가자만 구조자로 인정한다. 두 사람의 전장 소속, 생존, 상호작용, 거리와 공용 구조 시간을 `MatchRecovery`가 판정한다. 누락된 입력은 0.5초 후 끊긴다. 새 누름이 판정 프레임보다 먼저 도착해도 과거 진행을 이어받지 않는다.
- 상태 60바이트에 구조 자격과 진행을 한 바이트, 남은 시간을 0.1초 단위 두 바이트로 싣는다. `InitialStageNetworkBinding.SharedRescueSeconds`는 표본이 오래되면 null이다. Guest가 보낸 위치나 생존 주장을 근거로 HP를 올리지 않는다.
- Stage_1 시험값은 거리 3, 3초 유지와 최대 HP 30%, 두 사람 공용 60초다. 전멸·시간 소진은 기존 Host 안전장치 경로로 보내고 CU 파괴 판정은 먼저 실행한다.

## 재현

`./tools/Start-LocalFieldPair.ps1 -Build -CheckRescue`로 로컬 개발 빌드 두 개를 실행한다. 이미 빌드했다면 `-Build` 대신 `-Executable`로 실행 파일을 지정한다. 실제 시작점에서 근거리로 배치하고 사망 피해와 가상 키보드 F를 주입한다. Guest가 Host를 먼저 살리고, 그 다음에는 Host가 Guest를 살린다. 양쪽 로그에서 `CORE_PAIR_RESCUED`와 정상 종료를 확인한다. 첫 복귀와 두 번째 복귀의 최대 체력 400 기준은 120이다.

일반 게임과 Steam 빌드에는 이 자동 조작을 넣지 않는다. 실사격은 별도 `-TraceCombat`에서 `IFieldCombatBinding`의 세 지점이 모두 연결된 뒤 확인한다.
