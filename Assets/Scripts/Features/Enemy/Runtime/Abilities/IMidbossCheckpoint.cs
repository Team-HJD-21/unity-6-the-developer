// EnemySpawnExecutor는 이 인터페이스를 구현한 개체와 그 탄환을 재도전용 파일에서 제외합니다.
// 복원 자체가 실패할 때만 각 능력이 제공한 동작으로 복원 직전의 전투를 재구성합니다.
using System;
using UnityEngine;

/// <summary>재도전할 때 새로 생성하는 중간보스의 루트 컴포넌트 하나가 구현합니다.</summary>
internal interface IMidbossCheckpoint
{
    /// <summary>롤백할 때 공통 공격 모션과 원거리 발사 상태도 함께 보관하고 검증할지 지정합니다.</summary>
    bool UsesStandardAttackState { get; }

    /// <summary>기존 개체가 사라지기 전에 전투 상태를 메모리에만 보관합니다.</summary>
    /// <returns>새 개체의 생성 시점과 참조 연결 시점에 각각 실행할 복구 동작입니다.</returns>
    MidbossRollback CaptureRollback();
}

/// <summary>실행기가 개체를 다시 생성한 직후와 모든 개체를 찾을 수 있을 때의 복구 순서를 구분합니다.</summary>
internal readonly struct MidbossRollback
{
    internal readonly Action<GameObject> RestoreState;
    internal readonly Action<GameObject, Func<string, GameObject>> RestoreReferences;

    /// <summary>중간보스가 필요한 시점의 동작만 등록합니다. 일반 적은 두 동작을 모두 생략합니다.</summary>
    /// <param name="restoreState">공통 상태를 적용한 새 개체에 독립적인 주문 상태를 복구합니다.</param>
    /// <param name="restoreReferences">개체와 논리 ID 조회 함수를 받아 짝 연결 등 다른 개체에 의존하는 상태를 복구합니다.</param>
    internal MidbossRollback(Action<GameObject> restoreState = null,
        Action<GameObject, Func<string, GameObject>> restoreReferences = null)
    {
        RestoreState = restoreState;
        RestoreReferences = restoreReferences;
    }
}
