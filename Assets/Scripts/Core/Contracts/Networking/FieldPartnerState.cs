using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Contracts
{
    /// <summary>현재 2인 전장의 상대방 표시 자료입니다. 피해·충돌·보상 판정에는 사용하지 않습니다.</summary>
    public readonly struct FieldPartnerState
    {
        public PlayerId Player { get; }
        public BattlefieldPoint Position { get; }
        public int Health { get; }
        public int MaxHealth { get; }

        public FieldPartnerState(PlayerId player, BattlefieldPoint position, int health, int maxHealth)
        {
            Player = player;
            Position = position;
            Health = health;
            MaxHealth = maxHealth;
        }
    }
}
