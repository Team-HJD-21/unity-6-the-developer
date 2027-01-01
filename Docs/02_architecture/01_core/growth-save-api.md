# 개인 성장 저장

2026-11-15 Editor 시험 정책: Play Mode의 성장은 현재 Play 안에서만 유지한다. Editor는 `persistentDataPath/EditorPlayMode/<프로젝트 경로 Hash>/Checkpoints`에 저장하며, 종료 시 성장 쓰기 완료 → App/Store 정리 → 해당 임시 저장 파일 삭제 순서로 처리한다. 중단된 이전 Play의 임시 파일도 다음 시작 전에 비운다. 기존 `persistentDataPath/Checkpoints`는 Editor에서 읽지 않으며 빌드의 영구 저장으로 보존한다. 저장·복원 자체의 테스트는 한 Play 안에서 진행하고, Play 종료 후 이어하기는 현재 Editor 정책에서 지원하지 않는다.

`Stage_1`과 `Initial_Stage`의 제작 기본 전력은 500이다. 두 씬이 사용하는 `initial-stage` 슬롯의 성장 복원은 기존 용량 대신 씬의 제작 기본 전력을 사용하며, 저장된 터렛 승급·강화는 유지한다. 다른 Stage 슬롯은 저장된 기본 전력을 복원한다. 적용 중인 연구 보정은 기본 전력에서 유효 용량을 계산할 때 한 번 반영한다. 보조 축전기 1단계를 적용한 기본 전력 500의 최대 용량은 550이다. 월드 복원에는 현재 기본 전력과 연구를 사용하고, 가동 예약은 기존 우선순위로 다시 검증한다.

2026-11-15: Stage_1의 터렛 제작 목록이 달라져도 같은 논리 ID·같은 무기 계열의 성장은 유지한다. 새 ID는 제작 기본값, 빠진 ID의 성장 기록은 저장에 보존한다. 임의 위치 매칭·환급·파일 삭제는 하지 않는다. 이는 성장 이관이며 과거 월드 체크포인트의 배치 호환을 자동 보장하지 않는다. [실제 검사와 미연결 범위](../../03_team/00_reviews/mission-safety-audit-20261115.md)를 참고한다.

월드 체크포인트로 과거 전투에 돌아가도 최신 경험치·성장은 남긴다. 실제 원본은 `PlayerExperience`, `PlayerBaseStats`에 연결된 `PlayerSkillResearch`, Host 전장의 `FieldTurretController`다.

```mermaid
flowchart LR
    XP[PlayerExperience 실제 획득] --> Change[GrowthChanged]
    PlayerGrowth[기본 스탯·플레이어 연구·터렛 연구] --> Change
    Change --> Save[GrowthSaveService]
    Save --> Copy[메인 스레드에서 모든 성장 원본 복사]
    Copy --> Disk[BinaryCheckpointStore 원자적 파일 교체]
    Disk --> Load[새 Player 생성 뒤 성장부터 로드]
    Load --> World[이후 별도 월드 체크포인트 적용]
```

## 계정과 전장 소유권

`SteamPlatformService.Pump`가 메인 스레드에서 로그인 상태와 Steam ID를 다시 확인한다. Steam 연결이 일시적으로 끊기면 새 저장 읽기·쓰기와 로비 요청을 차단한다. 원래 Steam ID가 다시 확인되면 앱 재시작 없이 같은 저장 슬롯에 접근할 수 있다. 다른 ID가 한 번이라도 확인되면 기존 계정으로 돌아와도 앱을 다시 시작해야 한다. 같은 성장 저장 범위가 살아 있으면 보류된 성장 변경을 모아 계정 복구 뒤 첫 Pump 또는 Flush에서 최신 상태로 저장한다. 이미 발행된 쓰기가 앞선 파일 작업을 기다리는 동안 계정 확인에 실패한 경우도 해당한다. 디스크 오류, 다른 계정, 일반 월드 저장 실패는 자동 재시도하지 않는다. 미확인 상태의 Flush는 실패하며 앱 종료 후 미저장분 복구, 기존 로비 복구와 NGO 매치 재입장은 보장하지 않는다. 이미 시작한 파일 작업은 처음 선택된 계정의 슬롯에서 끝나며 저장 스레드가 SDK를 호출하지 않는다.

| 실행 위치 | 개인 성장 | 전장 및 복귀 |
|---|---|---|
| SDK 없는 로컬 | 기존 파일을 그대로 사용 | 기존 캠페인·스테이지 슬롯 유지 |
| 플랫폼으로 로그인한 우주선과 Host | 같은 앱·제공자·계정의 개인 슬롯 사용 | 그 Host 계정 안에서 캠페인·스테이지와 저장 종류로 분리 |
| 연결된 Guest | 자기 앱의 저장소만 사용 가능 | 공동 전장 체크포인트 생성 차단 |

`AppServices`는 실제 플랫폼 런타임을 받을 때만 `AccountCheckpointStore`로 저장소를 감싼다. 개인·터렛·복귀·월드의 모든 논리 슬롯을 계정별 물리 파일로 변환한다. 표시명과 NGO 연결 번호는 경로에 쓰지 않는다. 첫 접근 뒤 계정이 바뀌거나 초기화가 실패하면 읽기와 쓰기를 거부한다. 기존 로컬 파일의 소유자를 알 수 없으므로 플랫폼 첫 로그인 때 자동 이관하지 않는다. 이전 버전으로 돌아가도 새 파일은 디스크에 남는다.

이 변경은 로컬 파일 간 혼입을 막는다. 플랫폼 계정별 클라우드 복제와 Guest 보상 확정은 별도다. 현재 `PlayerExperience.RequireCheckpointPlayer`는 권위 캐릭터의 저장만 허용한다. Guest 보상을 연결하려면 Player 담당과 함께 Host가 확정한 결과를 본인에게 전달하고 중복 지급을 막는 경로를 정해야 한다. Guest의 복제 캐릭터가 Host의 파일을 직접 쓰지 않는다.

## 호출하는 쪽

- 게임/기존 HUD는 `AddExperience`, `TryClaimReward`, `TryInvest` 같은 기존 Feature API를 그대로 사용한다. UI에서 저장 함수를 중복 호출하지 않는다.
- `IGrowthCheckpointParticipant`는 실제 성장 원본이 구현한다. `PersistenceKey`는 `experience`, `base-stats`처럼 슬롯과 무관한 원본 이름이다. 원본 적용이 끝난 뒤 `GrowthChanged`를 보낸다.
- `InitialStageCompositionRoot.BindGrowthSaves`는 로컬 권위 Player의 writer만 개인 저장에 묶는다. `player/<논리 PlayerId>`를 해시한 `growth-…` 슬롯을 사용하며 매 Match ID나 roster 순서를 파일 귀속으로 사용하지 않는다. section payload의 논리 Player ID 검증은 유지한다.
- `PumpGrowthSaves`는 unscaled 절대 시각을 넘긴다. XP는 기본2초간 합쳐 캡처하고, 레벨업·보상 수령·스탯 변경은 모든 개인 원본을 즉시 한 묶음으로 캡처한다. 파일 쓰기는 불변 자료만 순서대로 처리하므로 늦은 옛 쓰기가 최신 값을 덮지 않는다.
- `FlushGrowthSaves()`는 정상 종료/월드 복귀 전에 대기 쓰기의 성공 또는 실패를 확인한다. Match 정리와 체크포인트 복원 시작에서도 호출한다. 강제 종료에는 마지막 성공한 파일만 보장하며 아직 합치던 XP는 유실될 수 있다.

저장 파일은 기존 `Application.persistentDataPath/Checkpoints` 아래의 독립 `growth-…checkpoint`다. 전체 월드 슬롯이나 `world/weather`의 준비 여부와 무관하게 개인 성장은 저장한다. 개인 저장을 전체 월드 저장으로 불러오지 않는다.

## 로드와 실패

조립부는 실제 Player identity/Feature 바인딩 뒤, 월드 복원 전에 성장 파일을 읽는다. 기본 파일 저장소는 작업 스레드에서만 IO하고 로딩 구간에서 완료를 기다린다. 이 저장소에 Unity 문맥으로 복귀해야 끝나는 IO 구현을 대입하면 안 된다. Backend로 옮길 때는 준비 단계의 비동기 로드 계약도 함께 바꿔야 한다.

모든 writer가 Prepare를 통과한 뒤 적용하고 실패 시 원복한다. 손상·원본 구성 변경·다른 Player·설정 불일치는 명시 오류이며 기본값으로 기존 파일을 덮지 않는다. 새 기능/저장 schema가 바뀌면 명시 이관이 필요하다. 디스크 오류는 `LastError`, `IssuedRevision/SavedRevision`, `HasPendingChanges`로 관측하고 실제 실패를 저장 성공으로 보고하지 않는다.

현재 네트워크 원격 Player 성장/Backend 인증 저장은 별도 통합 범위다. 실제 검수에서는 Stage_1에서 XP100/레벨2·보상수령·공격1 투자를 저장한 뒤 Play 완전 종료→새 actor 생성에서 동일값을 확인했다. QA 저장 파일은 원본을 보존하고 시험 후 원상복구했다.


## Host 공용 전장 성장과 월드 복귀

`FieldTurretController.CreateGrowthParticipant()`는 실제 터렛의 논리 ID별 제작 Definition ID(승급 레벨), 별도 `DamageBonus`, CU 기본 전력을 캡처한다. 폐기한 개별 강화 종류와 단계의 저장 칸은 이전 파일과 읽기 호환을 위해 비워 둔다. 실제 승급·강등·기본 전력 변경 사건만 즉시 저장한다. 공용 Status의 기본 능력치와 승급 보정은 성장 파일에 복제하지 않는다. 일반 피해·냉각·ON/OFF는 성장 쓰기를 발생시키지 않는다.

호스트의 개인 성장 파일에서 `base-stats` v3는 플레이어 연구와 캠페인별 터렛 연구를 함께 저장한다. 캠페인 레코드에는 최고 해금 Stage, 노드 ID와 구매 단계, 실제로 지불한 스킬 토큰 합계가 들어간다. 잔액은 플레이어 스킬 토큰에서 캠페인별 결제 합계를 빼서 복원한다. 동일 호스트의 캠페인은 잔액을 공유하고 해금과 구매 내역은 각각 관리한다. v1은 기존 기본 스탯을 복원하고 v2는 플레이어 연구까지 읽으며 캠페인 목록은 비워 둔다.

스테이지 첫 승리를 확정하면 [OnMatchCompleted](../../../Assets/Scripts/Core/Bootstrap/SceneComposition/InitialStageCompositionRoot.cs)에서 [RecordTurretResearchStageClear](../../../Assets/Scripts/Core/Bootstrap/SceneComposition/InitialStageCompositionRoot.Growth.cs)를 호출한다. 이때 전투 중 터렛 조작 권한은 이미 종료됐다. 출격 때 연결한 Host의 매치와 캠페인이 여전히 일치하고 해당 매치의 승리가 확정됐을 때만 다음 연구 단계(최대 8)를 개인 성장에 저장한다. 전멸·안전장치 복귀·재도전만으로는 해금되지 않는다. 별도 토큰 지급과 Guest·대체 Ally 명의의 저장은 없다.

성장 로드는 현재 전투 상태를 보존해 실제 터렛을 재구성한다. 같은 논리 ID의 제작 프리팹이 같은 종류와 공용 Status를 쓰는 다른 스테이지 색상으로 교체되면, 현재 제작 프리팹의 승급 경로로 저장된 레벨을 복원한다. 현재 경로에 저장 레벨이 없거나 다른 종류로 변경된 경우에는 이관을 요구한다. Cannon/Missile의 포신은 일반 실행과 같은 과열 표현과 프리팹별 비활성 색을 사용한다. Stage1 Canon·Missile LV1은 식은 포신을 기본 색으로 복원하고 LED에 해금과 전원 상태를 표시한다. 상태를 소비하는 호출부는 IsLocked와 IsActivated를 읽는다. [Stage1 LV1 전원 LED](../07_turrets/turret-system-guide.md#stage1-lv1-전원-led)

공용 파일 귀속은 `field/<Host PlayerId>/<CampaignSlot>/<StageId>`다. `AppRoot.CampaignSlot`의 기본은 `campaign-1`이고 시작/허브 흐름이 Mission 입장 전 `SelectCampaign(new CheckpointSlot("campaign-2"))`로 다른 캠페인을 고를 수 있다. 활성 Match 중 변경은 거절하며 기존 파일을 삭제하지 않는다. 개인 성장 파일의 귀속은 호스트 계정이며, 터렛 연구 내역은 파일 안에서 캠페인 키로 조회한다.

`world/campaign`은 월드가 참조하는 캠페인 ID다. 이어하기의 `ConfigureCheckpointArrival`가 이를 먼저 읽고 최신 공용 성장→새 actor→월드 순서로 조립한다. ID가 없는 옛 전체 월드 파일은 명시 이관이 필요하다고 반환하며 현재 파일을 임의 삭제하거나 다른 성장 파일을 붙이지 않는다.

기존 `FieldTurretController.Persistence.PrepareRestore`는 과거 전투 section을 검증한 뒤 최신 성장과 합친 계획을 만든다. 실제 actor·무기 상태 적용은 기존 Defense factory/writer를 재사용한다.

- 위치·HP 비율·파괴·냉각/탄환·자동 큐는 과거 월드 상태다. 최신 Definition/강화·CU 용량은 유지한다. Player/CU도 현재 최대 HP에 과거 HP 비율을 적용하며 사망/파괴를 회복으로 바꾸지 않는다.
- 최신 비용으로 과거 ON을 복원한다. 현재 정상 ON 대상에 먼저 자리를 보장하고, 나머지는 기존 CU 후보 순서와 안정된 논리 ID 순서로 검증한다. 가용 전력에 맞지 않는 대상은 OFF로 복원하고 `GrowthRestoreWarnings`에 사유를 남긴다. 복원 후 기존 Alert로 알리며 강제 전력 초과·강화 명령 재실행·비용 환급은 하지 않는다.
- 강화는 기존 **OFF + 냉각 완료** 조건을 유지한다. 저장 도입으로 전투 중 강화 조건을 바꾸지 않는다.
- 제작 터렛 ID 집합/콘텐츠가 달라지면 명시 이관을 요구한다. 런타임 InstanceId를 영속 키로 사용하지 않는다.

Game Debugger Overview→CHECKPOINT의 ‘개인 / Host 성장 저장’에서 실제 원본 키·요청/디스크 완료 revision·대기/실패를 확인한다. 성장 저장은 성공했어도 필수 Weather writer가 없으면 전체 월드 저장 버튼은 계속 차단된다.

실제 검수: 비용15 터렛을 강화해17로 만든 뒤 CU 용량15에서 과거 ON 월드를 적용했다. 정상 가동15 터렛은 유지, 강화 대상만 OFF·부족 사유로 복원됐다. 이후 canon_stage1_lv2/강화1을 유지한 과거 월드 적용과 Play 종료→새 actor 생성 후 동일 성장 복구를 확인했다. 실제 제작 레벨1/2의 MaxHP는 둘 다100이므로, 다른 최대 HP 간 비율은 별도 자동 검사로 확인했다.
