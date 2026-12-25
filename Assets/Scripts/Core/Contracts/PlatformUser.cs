// 플랫폼 계정 정보만 전달합니다. 매치 참가자는 Host가 MatchParticipantBinding으로 별도 배정합니다.

namespace TeamHJD.Game.Contracts
{
    public sealed class PlatformUser
    {
        public string Provider { get; }
        public string PlatformId { get; }
        public string DisplayName { get; }

        public PlatformUser(string provider, string platformId, string displayName)
        {
            if (string.IsNullOrWhiteSpace(provider) || string.IsNullOrWhiteSpace(platformId))
                throw new System.ArgumentException("Platform provider and user ID are required.");
            Provider = provider;
            PlatformId = platformId;
            DisplayName = displayName ?? string.Empty;
        }
    }
}
