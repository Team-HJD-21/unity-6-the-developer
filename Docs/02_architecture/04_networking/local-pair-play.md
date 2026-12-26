# 로컬에서 Stage_1을 두 명으로 실행하기

같은 PC에서 두 Windows 개발 빌드가 각각 Host와 Client를 맡는다. 피어 간 통신은 Unity Transport의 127.0.0.1을 사용한다. Steam 친구 초대와 다른 PC 사이의 연결은 별도 검사다.

## 실행

첫 실행이나 코드 수정 후에는 해당 프로젝트의 Unity Editor를 닫고 프로젝트 루트의 PowerShell에서 아래 한 줄을 실행한다. 현재 소스로 개발 빌드를 만든 뒤 가까운 위치에 두 명을 출격시킨다. Unity Hub의 기본 설치 경로를 쓰지 않는 경우 `-UnityEditor "경로/Unity.exe"`를 추가한다.

```powershell
./tools/Start-LocalFieldPair.ps1 -Build -Together
```

같은 빌드를 다시 실행할 때는 `-Build`를 뺀다. 두 창이 뜨고 `READY`가 나오면 조작할 창을 선택한다. Host를 먼저 닫으면 Guest 매치도 끝날 수 있다. 동시에 두 키보드를 조작하는 검사는 이 방법으로 대체할 수 없다.

기본 실행 파일은 `Builds/LocalFieldPair/TheDeveloper.exe`이다. 다른 빌드는 `-Build` 대신 `-Executable`에 지정한다. 포트를 생략하면 비어 있는 로컬 UDP 포트를 찾는다. 실행이 실패하면 출력된 로그 폴더에서 두 프로세스의 기록을 대조한다. 수동 실행에 성공하면 사용자가 게임 창을 닫는다.

기본 실행은 Scene의 두 출격 지점을 그대로 사용한다. 가까운 거리에서 동료를 확인하려면 `./tools/Start-LocalFieldPair.ps1 -Together`를 사용한다. 이 옵션은 두 개발 빌드에서만 Stage_1을 로드할 때마다 슬롯 1의 출격 지점을 슬롯 0 오른쪽 3유닛에 둔다. 원본 Scene에는 저장하지 않는다. 아래 검사와도 조합할 수 있다.

## 검증용 실행

| 명령 | 통과 조건 |
|---|---|
| `./tools/Start-LocalFieldPair.ps1 -Verify` | 동일한 빌드와 매치, 참가자 2명, 서로 다른 상대 ID, 잠시 유지 후 양쪽 정상 종료 |
| `./tools/Start-LocalFieldPair.ps1 -RoundTrip` | 두 참가자가 차례로 우주선 방문 상태로 바뀌면 양쪽 동료 표시가 사라지고 복귀 후 다시 나타난다. 패배 결과 → Spaceship → 새 ID로 2인 재출격 → 승리 결과 → Spaceship을 양쪽에서 대조한다. 캡처 및 이동 검사와는 따로 실행한다. |
| `./tools/Start-LocalFieldPair.ps1 -Capture` | 위 검사에 더해 실제 게임 카메라와 HUD를 양쪽에서 각각 1280×720으로 렌더링. 저장된 두 PNG를 열어 화면과 UI도 별도로 대조한다. |
| `./tools/Start-LocalFieldPair.ps1 -CheckMovement` | 캡처 검사 중 Client에만 Unity 가상 키보드로 D 입력. 양쪽에서 관찰한 Guest의 시작·종료 X좌표 오차가 0.1 이내이고 오른쪽으로 0.25 초과 이동해야 한다. |
| `./tools/Test-CoreNetworkPair.ps1 -Executable ./Builds/LocalFieldPair/TheDeveloper.exe` | 조작 가능한 게임과 분리된 기존 회귀 검사. 일시정지, 속도, 재시작, 종료, 연결 해제 및 통제 위치에서의 터렛 명령과 권한 검사 |

실행 기록은 `Docs/Local/Validation/LocalFieldPair/<실행 ID>/`에 보관한다. 캡처는 숨긴 창의 검은 버퍼를 피하려고 해당 프레임의 Overlay Canvas를 카메라에 연결해 렌더링한 뒤 원래 설정을 복원한다. 실제 데스크톱 창의 합성 결과와 다를 수 있다. 가상 입력은 무인 개발 빌드의 검사 옵션에서만 동작한다. 게임 코드에서 플레이어를 순간 이동시키지 않는다.

## 연결과 한계

- `-RoundTrip`은 출입 판정 뒤의 `PlayerMatchPresence.Report`와 결과 확정 지점인 `AppRoot.CompleteCurrentMatch`를 직접 호출한다. 임시 방문에는 실제 출입문을 사용하지 않는다. 결과 이후의 허브 이동과 재출격은 실제 GameFlow와 NGO 씬 동기화를 사용한다. 로그의 rewards는 지급 항목의 개수다. 지급액이나 개인 저장의 성공을 의미하지 않는다.

- `LocalFieldPair`가 Stage_1의 자동 단독 출격을 끄고 `TryStartHost` / `TryStartClient`를 호출한다. Host의 두 참가자 동기화가 끝난 뒤 `StartAfterSceneTravelAsync`를 거친다. 각 프로세스가 상대의 위치와 체력을 받은 뒤에 준비 완료를 출력한다.
- 개발 빌드에서 이 실행 옵션을 사용하면 각 프로세스는 별도 임시 체크포인트 저장소를 쓴다. 정식 저장 파일은 검증 대상으로 쓰지 않는다. Steam 옵션과 자동 검사 옵션은 함께 사용할 수 없다.
- Steam 초대 검수는 별도 작업이다. Startup부터 시작하는 동일 버전을 두 대에 설치하고 서로 다른 계정으로 초대·수락, 역할 교체, 퇴장과 재초대를 확인한다.
- 실제 전투의 입력·피해·연출, 공동 보상, 부활과 보스전 전체 흐름은 연결 검사만으로 확인할 수 없다. 전투 요청은 Player 측 `IFieldCombatBinding` 구현까지 연결되어야 한다.
