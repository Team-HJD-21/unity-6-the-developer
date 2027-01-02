# Steam QA 배포

`develop/demo`에서 데모를 개발한다. 릴리즈 후보를 모으면 권한이 있는 담당자가 `release/demo`를 갱신한다. 실제 배포 이력은 GitHub Actions 실행 요약의 Git SHA, Steam BuildID, Unity Build GUID, 파일 목록 해시와 Steamworks 빌드 설명에서 찾는다. 최초 수동 배포 기록은 Steam BuildID `27854963`, Git SHA `fea48291b62eab5b57fcae4505ff32f5c5126f54`다.

## 처음 한 번 설정

1. Steamworks의 [나의 빌드](https://partner.steamgames.com/apps/builds/4336820)에서 `qa-coop`을 만들고 베타 액세스 비밀번호를 설정한다. 권한이 있는 테스터에게 팀 채널을 통해 전달한다. [Valve 베타 브랜치 문서](https://partner.steamgames.com/doc/store/application/branches)
2. GitHub에 `steam-qa` Environment를 만들고 배포 워크플로 실행 브랜치로 `main`을 허용한다. 승인자는 데모 배포 담당자인 `yanggogi1423`, `hjd5031`로 설정한다. [GitHub Environment 설정](https://github.com/Team-HJD/unity-6-the-developer/settings/environments)
3. `steam-qa`의 변수 `STEAM_USERNAME`에 빌드 계정의 로그인 이름을 등록한다. 아래 세 값은 Environment Secret으로 등록한다. `verify_only` 실행에는 Unity 계정 정보만 사용한다.

| Secret | 값 |
| --- | --- |
| `STEAM_CONFIG_VDF` | 빌드 전용 SteamCMD에서 Steam Guard 인증을 완료한 뒤 생성된 `config/config.vdf`의 Base64 |
| `UNITY_EMAIL` | Unity Personal 권한이 있는 Unity ID 이메일 |
| `UNITY_PASSWORD` | 같은 Unity ID의 비밀번호 |

EditMode와 Windows·macOS 빌드는 GameCI CLI `v0.1.86`의 계정 인증을 사용한다. 실행 로그에서 `Licensing method: personal`을 확인한다. 이 경로는 GameCI가 Unity Licensing Client에 현재 러너의 Personal 권한을 요청하는 방식이다. 인증을 추가로 요구하거나 사용할 좌석이 없으면 실행이 중단될 수 있다. [GameCI의 Personal 인증 코드](https://github.com/game-ci/cli/blob/v0.1.86/dist/platforms/ubuntu/steps/activate.sh#L297-L315)

`UNITY_LICENSE`를 함께 전달하면 이 구성에서는 `file`이 우선한다. Unity 6.3은 Personal 수동 활성화를 지원하지 않는다. [이전 실행](https://github.com/Team-HJD/unity-6-the-developer/actions/runs/53348615457)의 `TimeStamp validation failed`는 계정 인증으로 자동 전환하는 조건에 해당하지 않는다. 이 워크플로에는 로컬 `.ulf`를 전달하지 않는다. [Unity 6.3 수동 활성화 범위](https://docs.unity3d.com/6000.3/Documentation/Manual/ManualActivationGuide.html) · [인증 선택 순서](https://github.com/game-ci/cli/blob/v0.1.86/dist/platforms/ubuntu/steps/licensing_method.sh#L131-L155) · [전환 조건](https://github.com/game-ci/cli/blob/v0.1.86/dist/platforms/ubuntu/steps/activate.sh#L129-L150)

SteamCMD는 별도 폴더에서 실행하고 빌드 전용 계정으로 첫 로그인을 한다. 인증 후 같은 폴더에서 비밀번호를 생략한 재로그인이 성공하는지 확인한다. `config.vdf`는 인증 정보로 다룬다. 아래 명령은 값을 터미널에 출력하지 않고 GitHub Secret으로 보낸다. 실행 위치는 빌드 전용 SteamCMD 폴더다. [Valve SteamCMD 인증 절차](https://partner.steamgames.com/doc/sdk/uploading), [GameCI Steam 인증 가이드](https://game.ci/docs/github/deployment/steam/)

```powershell
[Convert]::ToBase64String([IO.File]::ReadAllBytes((Resolve-Path 'config/config.vdf').Path)) |
  gh secret set STEAM_CONFIG_VDF --env steam-qa --repo Team-HJD/unity-6-the-developer
```

## 배포 및 검수

1. [release/demo](https://github.com/Team-HJD/unity-6-the-developer/tree/release/demo)에서 배포할 최신 커밋의 SHA 40자리를 복사한다.
2. [Steam QA Deploy](https://github.com/Team-HJD/unity-6-the-developer/actions/workflows/steam-qa.yml)에서 `main`을 선택하고 `release_sha`에 SHA를 넣는다. GitHub는 기본 브랜치에 워크플로를 추가한 뒤 수동 실행을 제공한다. [GitHub 수동 실행 문서](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/manually-run-a-workflow)
3. 승인 후 아래 QA 검사, Stage 1 Windows 64비트 빌드와 후보 검사를 실행한다. 승인 대기 중 `release/demo`가 이동했으면 새 SHA로 다시 요청한다. 검증만 하려면 실행 전에 `verify_only`를 켠다. 이때 선택한 Mac 검증까지 끝나면 SteamCMD 설치와 업로드를 건너뛰며 기존 Steam BuildID를 유지한다. 기본값은 업로드를 포함한다.
4. SteamPipe가 앱 `4336820`, 디포 `4336821`에 업로드하며 `SetLive` 대상으로 `qa-coop`을 지정한다. GitHub 실행 요약에서 BuildID를 얻어 Steamworks `qa-coop`에 현재 적용된 BuildID와 대조한다.
5. 두 테스터가 Steam 라이브러리의 **속성 → 게임 버전 및 베타**에서 비밀번호를 입력하고 `qa-coop`을 선택한다. 각 PC의 `steamapps/appmanifest_4336820.acf`에서 `buildid`를 확인한 뒤 실행, 초대, 합류, 출격을 확인한다.
6. 검수를 끝낸 빌드를 `default`에 적용할 때는 Steamworks에서 같은 BuildID를 선택하고 게시한다. 롤백도 Steamworks에서 이전에 확인한 BuildID를 해당 브랜치에 다시 적용한다. [SteamPipe 빌드 활성화](https://partner.steamgames.com/doc/sdk/uploading)

## 비공개 QA 검사와 전체 회귀 검사

기본 실행은 첫 수동 검수에서 사용한 네 테스트 클래스를 실행한다. 같은 작업의 테스트와 Windows 빌드가 같은 Windows Mono 지원 Ubuntu 이미지와 프로젝트 폴더를 쓴다. 실행이 끝나면 가상 머신은 폐기된다.

| 모드 | 테스트 클래스 | 통과 하한 | 확인 범위 |
| --- | --- | ---: | --- |
| EditMode | `DemoSessionLogTests` | 8 | 진단 로그 활성화 조건과 저장 |
| EditMode | `SteamDemoLaunchTests` | 3 | 시작 옵션, 씬 목록과 빌드 식별자 |
| EditMode | `PlatformEntryTests` | 5 | 로그인 전후 시작 흐름과 초대 처리 |
| PlayMode | `NgoNetworkSessionTests` | 5 | 로컬 NGO 호스트 시작, 종료, 소유권 |

[결과 검사](scripts/Assert-SteamQaTests.ps1)는 두 모드의 NUnit XML과 클래스별로 통과한 고유 테스트 수를 확인한다. 결과 누락, 미실행, 건너뜀, 실패 또는 수량 부족 시 업로드가 중단된다. 이 검사는 실제 Steam 계정 두 개로 접속하는 테스트를 대신하지 않는다.

전체 EditMode를 별도로 검증할 때는 같은 SHA로 `verify_only`와 `full_editmode`를 모두 켠다. `full_editmode`만 켜면 전체 검사까지 통과한 경우에만 `qa-coop`에 올린다. 기본 QA 검사만 통과한 결과를 전체 게임 검증으로 기록하지 않는다.

## macOS 플레이어 검증

수동 배포 입력 `verify_macos`를 켜면 같은 `release_sha`의 Stage 1 씬 목록으로 Mono 기반 macOS Universal 플레이어도 빌드한다. Unity가 만든 `TheDeveloper.app`의 실행 파일과 `libsteam_api.dylib`에 Intel x64와 Apple Silicon arm64가 모두 있는지 검사하고 Unity Build GUID를 실행 요약에 남긴다. 작업은 기존 GitHub 표준 Ubuntu 러너에서 실행한다. [GameCI 빌드 대상](https://game.ci/docs/github/builder/)

Mac 검증 결과는 러너 안에 둔다. SteamPipe 배포는 Windows 디포 `4336821`을 대상으로 한다. macOS의 Steam 제공에는 macOS 전용 디포 `4336822`, QA 테스터 패키지의 디포 권한, `TheDeveloper.app` 실행 옵션, Developer ID 서명 및 Apple 공증이 필요하다. 준비되면 두 플랫폼이 같은 Git SHA를 쓰도록 두 디포를 하나의 SteamPipe 빌드로 게시하고 Mac Steam 클라이언트에서 설치 및 실행을 검증한다. [Steam 운영체제 설정](https://partner.steamgames.com/doc/store/application/platforms), [Steam 디포 설정](https://partner.steamgames.com/doc/store/application/depots)
