# Steam QA 배포

`develop/demo`에서 데모를 개발한다. 릴리즈 후보를 모으면 권한이 있는 담당자가 `release/demo`를 갱신한다. 실제 배포 이력은 GitHub Actions 실행 요약의 Git SHA, Steam BuildID, Unity Build GUID, 파일 목록 해시와 Steamworks 빌드 설명에서 찾는다. 최초 수동 배포 기록은 Steam BuildID `27854963`, Git SHA `fea48291b62eab5b57fcae4505ff32f5c5126f54`다.

## 처음 한 번 설정

1. Steamworks의 [나의 빌드](https://partner.steamgames.com/apps/builds/4336820)에서 `qa-coop`을 만들고 베타 액세스 비밀번호를 설정한다. 권한이 있는 테스터에게 팀 채널을 통해 전달한다. [Valve 베타 브랜치 문서](https://partner.steamgames.com/doc/store/application/branches)
2. GitHub에 `steam-qa` Environment를 만들고 배포 워크플로 실행 브랜치로 `main`을 허용한다. 승인자는 데모 배포 담당자인 `yanggogi1423`, `hjd5031`로 설정한다. [GitHub Environment 설정](https://github.com/Team-HJD/unity-6-the-developer/settings/environments)
3. `steam-qa`의 변수 `STEAM_USERNAME`에 빌드 계정의 로그인 이름을 등록한다. 아래 네 값은 Environment Secret으로 등록한다. 기존 CI에서 사용할 수 있도록 이미 등록된 Unity Secret이 있으면 재사용할 수 있다.

| Secret | 값 |
| --- | --- |
| `STEAM_CONFIG_VDF` | 빌드 전용 SteamCMD에서 Steam Guard 인증을 완료한 뒤 생성된 `config/config.vdf`의 Base64 |
| `UNITY_LICENSE` | 현재 CI에서 쓸 수 있는 Unity 활성화 파일 내용 |
| `UNITY_EMAIL` | 위 Unity 라이선스 계정 이메일 |
| `UNITY_PASSWORD` | 위 Unity 라이선스 계정 비밀번호 |

SteamCMD는 별도 폴더에서 실행하고 빌드 전용 계정으로 첫 로그인을 한다. 인증 후 같은 폴더에서 비밀번호를 생략한 재로그인이 성공하는지 확인한다. `config.vdf`는 인증 정보로 다룬다. 아래 명령은 값을 터미널에 출력하지 않고 GitHub Secret으로 보낸다. 실행 위치는 빌드 전용 SteamCMD 폴더다. [Valve SteamCMD 인증 절차](https://partner.steamgames.com/doc/sdk/uploading), [GameCI GitHub 인증 가이드](https://game.ci/docs/github/deployment/steam/), [GameCI Unity 활성화](https://game.ci/docs/github/activation/)

```powershell
[Convert]::ToBase64String([IO.File]::ReadAllBytes((Resolve-Path 'config/config.vdf').Path)) |
  gh secret set STEAM_CONFIG_VDF --env steam-qa --repo Team-HJD/unity-6-the-developer
```

## 배포 및 검수

1. [release/demo](https://github.com/Team-HJD/unity-6-the-developer/tree/release/demo)에서 배포할 최신 커밋의 SHA 40자리를 복사한다.
2. [Steam QA Deploy](https://github.com/Team-HJD/unity-6-the-developer/actions/workflows/steam-qa.yml)에서 `main`을 선택하고 `release_sha`에 SHA를 넣는다. GitHub는 기본 브랜치에 워크플로를 추가한 뒤 수동 실행을 제공한다. [GitHub 수동 실행 문서](https://docs.github.com/en/actions/how-tos/manage-workflow-runs/manually-run-a-workflow)
3. 승인 후 Unity EditMode 테스트, Stage 1 Windows 64비트 빌드와 후보 검사를 실행한다. 승인 대기 중 `release/demo`가 이동했으면 새 SHA로 실행을 다시 요청한다.
4. SteamPipe가 앱 `4336820`, 디포 `4336821`에 업로드하며 `SetLive` 대상으로 `qa-coop`을 지정한다. GitHub 실행 요약에서 BuildID를 얻어 Steamworks `qa-coop`에 현재 적용된 BuildID와 대조한다.
5. 두 테스터가 Steam 라이브러리의 **속성 → 게임 버전 및 베타**에서 비밀번호를 입력하고 `qa-coop`을 선택한다. 각 PC의 `steamapps/appmanifest_4336820.acf`에서 `buildid`를 확인한 뒤 실행, 초대, 합류, 출격을 확인한다.
6. 검수를 끝낸 빌드를 `default`에 적용할 때는 Steamworks에서 같은 BuildID를 선택하고 게시한다. 롤백도 Steamworks에서 이전에 확인한 BuildID를 해당 브랜치에 다시 적용한다. [SteamPipe 빌드 활성화](https://partner.steamgames.com/doc/sdk/uploading)
