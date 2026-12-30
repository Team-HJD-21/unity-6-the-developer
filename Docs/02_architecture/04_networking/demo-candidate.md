# Stage 1 데모 검수 경로

## 1. Guest 실사격을 먼저 검사한다

게임 루트에서 현재 소스로 만든 **진단용 Windows Development 빌드**만 사용한다. 두 프로세스가 같은 PC에서 Stage_1에 직행한다.

```powershell
./tools/Start-LocalFieldPair.ps1 -Build -CheckGuestShot
```

- 개발 빌드의 `LocalFieldShotProbe`가 Guest 입력 장치에 좌클릭을 한 번 보낸다. `CORE_PAIR_GUEST_SHOT_INPUT`은 입력 기록이다. 실제 타격이나 처치의 증거로 쓰지 않는다.
- `Test-FieldCombatTrace.ps1 -ExpectSingleShot`이 두 로그의 매치·행위자·종류·순서·횟수를 대조한다. Guest 요청과 Host 큐·실행, Guest 표시가 각각 한 번이어야 한다. 이동이나 연결만 성공해도 전투 연결이 없으면 실패한다.
- `host-missing`, `remote-missing`, `guest-missing`이면 Player 측의 `IFieldCombatBinding`부터 확인한다. 무기·스킬별 피격과 사망, XP, 취소 및 거절 시 탄약·쿨다운 보존은 별도 실기 대상이다.
- 이 검사는 이동·왕복 등과 별도 실행한다. 로그는 `Docs/Local/Validation/LocalFieldPair/<실행 ID>`에 남는다.

## 2. 배포 전 Windows 후보를 만든다

Unity가 열려 있지 않은 검수 작업본에서 실행한다. 아래 `$Unity`에는 프로젝트 버전의 Unity.exe 절대 경로를 넣는다.

```powershell
$process = Start-Process -FilePath $Unity -WindowStyle Hidden -Wait -PassThru -ArgumentList @(
    '-batchmode','-quit','-buildTarget','Win64','-projectPath',('"' + $PWD.Path + '"'),
    '-executeMethod','TeamHJD.Game.Editor.DemoCandidateBuild.BuildWindows','-logFile','Logs/demo.log')
if ($process.ExitCode) { throw 'Windows build failed' }
Select-String 'DEMO_CANDIDATE' Logs/demo.log
# 위 로그의 해당 실행 폴더로 대체
./tools/New-DemoCandidate.ps1 -Build ./Builds/Demo-yyyyMMdd-HHmmss
```

- 첫 씬 Startup, Stage_1, Spaceship과 양쪽 방, Credits, Stage_1_BossRoom만 현행 순서로 포함한다. 테스트 씬·Stage_2는 제외한다. 씬이 빠지거나 중복되면 중단한다.
- 새 폴더에만 복사한다. 실행 파일, Mono 런타임 DLL과 설정, 각 씬 데이터, Steam 라이브러리, 부팅 GUID, 씬 기록, 금지 파일과 복사한 각 파일의 SHA-256을 확인한다. Unity의 `*_DoNotShip` 폴더는 원본에 남긴다. 검사가 실패한 폴더는 사용하지 않는다.
- `Candidate-<GUID>`만 PC 간 동일하게 사용하고 옆의 `.sha256`과 원본 `.txt`는 검수 기록에 보관한다. 배포 업로드나 Steam 인증을 수행하지 않는다.

## 3. 두 PC에서 동일 후보를 확인한다

[Steam 연동](steam-api.md)의 후보 AppID 4336820 사용 권한과 비공개 분기, 두 계정의 라이선스부터 확인한다. 개발용 steam_appid.txt를 배포하지 않는다. 일반 실행의 Steam 시작 인자는 `-teamhjd-steam`이다. 초대 창 자동 열기는 Host에만 `-teamhjd-invite`를 추가한다.

1. 두 계정으로 역할을 바꿔 실행 중 초대와 미실행 수락, 취소·재초대를 확인한다. 빌드 GUID가 다른 조합의 합류 거절도 별도로 기록한다.
2. 같은 판의 출격·실사격·구조·우주선 방문·보스 진입·결과·귀선과 Guest 종료를 구분한다. 첫 불일치 단계, Host/Guest 역할, 빌드 GUID와 매치 ID를 남긴다. 인증 토큰은 공유하지 않는다.
3. 최종 병합 SHA에서 다시 빌드한다. 사전 통합본과 진단 빌드는 배포 승인 증거로 대체할 수 없다.
