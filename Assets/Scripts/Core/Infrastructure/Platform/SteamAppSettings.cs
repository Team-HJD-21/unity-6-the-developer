// 개발 실행과 실제 Steam SDK 실행을 명시적으로 선택하는 앱 설정입니다.
// 후보 AppID를 보관하되 Steam 선택 시 초기화 실패를 Fake로 대체하지 않습니다.
using UnityEngine;

namespace TeamHJD.Game.Infrastructure
{
    [CreateAssetMenu(menuName = "TeamHJD/Core/Steam App Settings")]
    public sealed class SteamAppSettings : ScriptableObject
    {
        public const string ResourceKey = "Core/SteamAppSettings";
        [SerializeField]
        private bool useSteam;
        [SerializeField]
        private uint appId = 4336820;
        public bool UseSteam => useSteam;
        public uint AppId => appId;

        /// <summary>일반 로컬 시작은 유지한다. 게임이 꺼져 있던 동안 받은 Steam 초대도 초기화부터 같은 경로로 처리한다.</summary>
        public static bool RequestsSteam(string[] arguments)
        {
            if (arguments == null) return false;
            if (System.Array.IndexOf(arguments, "-teamhjd-steam") >= 0) return true;
            int index = System.Array.IndexOf(arguments, "+connect_lobby");
            return index >= 0 && index + 1 < arguments.Length &&
                ulong.TryParse(arguments[index + 1], System.Globalization.NumberStyles.None,
                    System.Globalization.CultureInfo.InvariantCulture, out ulong lobby) && lobby != 0;
        }

        /// <summary>동일 Windows 후보 빌드끼리만 로비에 합류한다. AppID와 소유권은 별도로 SDK에서 검사한다.</summary>
        public static bool SameBuild(string local, string remote)
            => System.Guid.TryParse(local, out var current) && current != System.Guid.Empty &&
                System.Guid.TryParse(remote, out var owner) && current == owner;
    }
}
