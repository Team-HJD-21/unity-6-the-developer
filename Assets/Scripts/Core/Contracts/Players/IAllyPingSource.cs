using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Contracts
{
    /// <summary>동료의 행동 판단에 참고할 수 있는 의도만 구분합니다. 네트워크 메시지 번호와 무관합니다.</summary>
    public enum AllyPingKind { Attack, Defend, Retreat }

    public readonly struct AllyPingHint
    {
        public ulong Revision { get; }
        public AllyPingKind Kind { get; }
        public BattlefieldPoint Position { get; }

        public AllyPingHint(ulong revision, AllyPingKind kind, BattlefieldPoint position)
        {
            Revision = revision;
            Kind = kind;
            Position = position;
        }
    }

    /// <summary>동료 한 명의 현재 전장 바인딩에서만 유효합니다. 목표 선택과 실행은 동료가 결정합니다.</summary>
    public interface IAllyPingSource
    {
        /// <summary>마지막 요청 번호입니다. Graph를 처음 시작할 때 이 번호까지는 무시합니다.</summary>
        ulong Revision { get; }

        /// <summary>읽어도 소모되지 않습니다. 전장이 멈춘 동안 보류하고, 재개하면 남은 시간만큼 제공합니다.</summary>
        bool TryRead(out AllyPingHint hint);
    }

    /// <summary>핑을 참고하는 동료만 구현합니다. BindStage 직후 소스를 받고 UnbindStage에서 참조를 놓습니다.</summary>
    public interface IAllyPingConsumer
    {
        void BindAllyPings(IAllyPingSource source);
    }
}
