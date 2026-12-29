// 생성 위치와 보스 공격의 난수 진행 상태는 Core 난수 writer가 저장·복원한다.
using System;
using TeamHJD.Game.Application;
using TeamHJD.Game.Contracts;

/// <summary>
/// Host에서 생성 위치와 보스별 공격의 추첨 순서를 분리한다.
/// </summary>
public partial class EnemySpawnExecutor : IRandomConsumer
{
    /// <summary>매치에서 같은 식별자로 난수 스트림을 다시 연결한다.</summary>
    private sealed class MatchStream : IRandomConsumer
    {
        private readonly string _id;
        internal IRandomSource Source;

        /// <summary>저장과 복원에 사용할 스트림 식별자를 지정한다.</summary>
        internal MatchStream(string id) => _id = id;

        /// <summary>매치의 난수 스트림을 연결하고 해제 핸들을 반환한다.</summary>
        public IDisposable BindRandom(IRandomStreams random) => RandomBinding.Bind(random, _id, ref Source);
    }

    // 스트림 이름은 체크포인트에서 난수 진행 상태를 찾는 키다. 보스의 공격 횟수가 스폰 위치 추첨에 영향을 주지 않게 분리한다.
    private readonly MatchStream _placement = new("encounter/placement");
    private readonly MatchStream _kingAttacks = new("combat/slime-king");
    private readonly MatchStream _mageAttacks = new("combat/goblin-mage");

    /// <summary>첫 생성 전에 매치 난수를 연결하고 매치 종료 시 해제할 핸들을 반환한다.</summary>
    public IDisposable BindRandom(IRandomStreams random)
        => new RandomConsumerScope(random, new[] { _placement, _kingAttacks, _mageAttacks });

    /// <summary>킹과 메이지에 각자의 공격 난수 스트림을 연결한다.</summary>
    private void BindBossRandom(EnemyNetworkController enemy)
    {
        // 동적으로 소환하거나 체크포인트에서 복원한 보스도 같은 매치의 흐름을 이어 쓴다.
        if (enemy.TryGetComponent<SlimeKingSpikeAbility>(out var king))
            king.AttackRandom = _kingAttacks.Source;
        else if (enemy.TryGetComponent<GoblinMageBossAbility>(out var mage))
            mage.AttackRandom = _mageAttacks.Source;
    }
}
