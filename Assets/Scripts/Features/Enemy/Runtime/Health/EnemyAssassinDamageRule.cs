using TeamHJD.Game.Enemy.Contracts;

/// <summary>탐지 여부와 관계없이 플레이어 공격만 허용한다.</summary>
public sealed class EnemyAssassinDamageRule : EnemyDamageRule
{
    public override bool CanBeAttackedBy(AttackSourceType source) => source == AttackSourceType.Player;
}
