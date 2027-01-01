// Planner가 확정한 분대 구성과 배치 정보를 Executor에 전달합니다.
// 자동 위치 이벤트는 한 명령 안에 지점의 시도 순서를 보관하므로 후보가 늘어도 생성 수량은 그대로입니다.
using System;
using System.Collections.Generic;
using TeamHJD.Game.Domain;

/// <summary>Planner가 명령마다 지정하는 생성 완료 조건입니다. Executor는 같은 명령에 포함된 모든 세트에 적용합니다.</summary>
public enum SpawnCompletionPolicy
{
    /// <summary>일반 편성처럼 일부를 배치하지 못해도 이미 생성한 적을 유지합니다.</summary>
    AllowPartial = 0,

    /// <summary>모든 위치를 먼저 확보하고 전원 생성에 실패하면 이번 명령에서 생성한 적을 모두 회수합니다.</summary>
    RequireAll = 1
}

/// <summary>
/// 분대 생성 명령에 포함되는 적 한 종류와 확정된 생성 수를 나타낸다.
/// 프리셋의 가중치와 달리 <see cref="Count"/>는 Executor가 실제로 반복 생성할 수량이다.
/// </summary>
public readonly struct EnemySpawnEntry
{
    /// <summary>
    /// 생성할 적 정의의 고유 식별 값을 반환한다.
    /// </summary>
    public string EnemyId { get; }

    /// <summary>
    /// 해당 적 종류의 실제 생성 수를 반환한다.
    /// </summary>
    public int Count { get; }

    /// <summary>
    /// 적 종류와 생성 수를 지정해 분대 구성 항목을 생성한다.
    /// </summary>
    /// <param name="enemyId">생성할 적 정의의 고유 식별 값.</param>
    /// <param name="count">해당 적 종류의 생성 수.</param>
    public EnemySpawnEntry(string enemyId, int count)
    {
        EnemyId = enemyId;
        Count = count;
    }
}

/// <summary>
/// Executor가 한 번 생성할 분대의 구성과 위치를 보관합니다. 실제 좌표 조회와 네트워크 생성은 Executor가 담당합니다.
/// </summary>
public readonly struct SpawnInstruction
{
    /// <summary>이 명령의 성공을 확정할 조건입니다. 기존 편성과 지정 위치 이벤트는 기본적으로 부분 생성을 허용합니다.</summary>
    public SpawnCompletionPolicy CompletionPolicy { get; }
    public EncounterSpawnPlacement Placement { get; }
    /// <summary>생성할 분대에 적용할 타깃 검색·배정 규칙입니다.</summary>
    public EnemyTargetRule TargetRule { get; }
    /// <summary>
    /// 생성 후 분대 행동에도 사용할 프리셋의 명령 값입니다.
    /// </summary>
    public string SquadOrder { get; }

    /// <summary>
    /// 첫 번째로 시도할 스폰 지점 ID입니다. 월드 영역을 지정하면 빈 문자열입니다.
    /// </summary>
    public string SpawnPointId { get; }

    /// <summary>자동 위치 이벤트에서 첫 지점을 포함한 시도 순서입니다. 기존 단일 지점과 월드 배치 명령에서는 비어 있습니다.</summary>
    public IReadOnlyList<string> SpawnPointCandidates { get; }

    /// <summary>
    /// 원본 목록을 수정해도 바뀌지 않는 적 종류별 확정 생성 수입니다.
    /// </summary>
    public IReadOnlyList<EnemySpawnEntry> Enemies { get; }

    /// <summary>
    /// 하나의 등록 지점 또는 월드 영역에 배치할 생성 명령을 만듭니다.
    /// </summary>
    /// <param name="squadOrder">적용할 분대 명령입니다.</param>
    /// <param name="spawnPointId">등록 지점 ID입니다. 월드 배치에는 빈 문자열을 사용합니다.</param>
    /// <param name="enemies">분대에 포함할 적 종류별 생성 수입니다.</param>
    /// <param name="placement">호스트가 확정한 위치입니다. 지점 ID만 사용하면 null입니다.</param>
    /// <param name="targetRule">생성 후 적용할 타깃 규칙입니다.</param>
    /// <param name="completionPolicy">일부만 생성했을 때 유지할지 모두 회수할지 정합니다.</param>
    /// <exception cref="ArgumentNullException">적 목록이 null이면 발생합니다.</exception>
    /// <exception cref="ArgumentException">월드 영역과 지점 ID를 함께 지정하면 발생합니다.</exception>
    /// <exception cref="ArgumentOutOfRangeException">지원하지 않는 타깃 규칙이나 생성 완료 조건이면 발생합니다.</exception>
    public SpawnInstruction(
        string squadOrder,
        string spawnPointId,
        IReadOnlyList<EnemySpawnEntry> enemies, EncounterSpawnPlacement placement = null,
        EnemyTargetRule targetRule = EnemyTargetRule.PlayerOrTurret,
        SpawnCompletionPolicy completionPolicy = SpawnCompletionPolicy.AllowPartial)
    {
        if (!Enum.IsDefined(typeof(EnemyTargetRule), targetRule))
            throw new ArgumentOutOfRangeException(nameof(targetRule));
        if (completionPolicy != SpawnCompletionPolicy.AllowPartial && completionPolicy != SpawnCompletionPolicy.RequireAll)
            throw new ArgumentOutOfRangeException(nameof(completionPolicy));

        CompletionPolicy = completionPolicy;
        SquadOrder = squadOrder;
        SpawnPointId = spawnPointId;
        SpawnPointCandidates = Array.Empty<string>();
        TargetRule = targetRule;
        if (placement?.Area != null && !string.IsNullOrEmpty(spawnPointId))
            throw new ArgumentException("World origins cannot masquerade as authored point IDs.", nameof(spawnPointId));
        Placement = placement;

        if (enemies == null)
            throw new ArgumentNullException(nameof(enemies));

        EnemySpawnEntry[] copiedEnemies = new EnemySpawnEntry[enemies.Count];
        for (int i = 0; i < enemies.Count; i++)
            copiedEnemies[i] = enemies[i];

        Enemies = Array.AsReadOnly(copiedEnemies);
    }

    /// <summary>자동 위치 이벤트의 후보 순서를 복사하고 첫 후보를 기본 실행 지점으로 지정합니다.</summary>
    /// <param name="squadOrder">이벤트에서 지정한 분대 명령입니다.</param>
    /// <param name="enemies">요청한 모든 세트를 합산한 적 종류별 생성 수입니다.</param>
    /// <param name="spawnPointCandidates">공간 정책이 정한 우선순위대로 정렬한 지점 ID입니다.</param>
    /// <param name="targetRule">프리셋에 지정한 타깃 규칙입니다.</param>
    /// <param name="completionPolicy">한 지점에서 요청한 분대 전체를 생성해야 하는지 정합니다.</param>
    /// <exception cref="ArgumentException">시도할 지점이 없으면 발생합니다.</exception>
    internal SpawnInstruction(string squadOrder, IReadOnlyList<EnemySpawnEntry> enemies,
        IReadOnlyList<string> spawnPointCandidates, EnemyTargetRule targetRule,
        SpawnCompletionPolicy completionPolicy = SpawnCompletionPolicy.AllowPartial)
        : this(squadOrder, spawnPointCandidates is { Count: > 0 } ? spawnPointCandidates[0]
            : throw new ArgumentException("At least one spawn point is required.", nameof(spawnPointCandidates)),
            enemies, targetRule: targetRule, completionPolicy: completionPolicy)
    {
        SpawnPointCandidates = new List<string>(spawnPointCandidates).AsReadOnly();
    }
}
