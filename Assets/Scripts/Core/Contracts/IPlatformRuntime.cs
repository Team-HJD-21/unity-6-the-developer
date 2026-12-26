// App이 플랫폼 SDK의 콜백과 초기화 상태를 관리하는 접점입니다.
// 게임 시간 정지 중에도 Pump하며 App 종료 때 Dispose합니다.
using System;

namespace TeamHJD.Game.Contracts
{
    /// <summary>기존 계정의 확인을 잠시 기다릴 수 있는 플랫폼만 구현합니다. 계정 교체는 대기 상태가 아닙니다.</summary>
    public interface IPlatformAccountSuspension
    {
        bool IsAccountSuspended { get; }
    }

    public interface IPlatformRuntime : IPlatformService, IDisposable
    {
        string Provider { get; }

        uint ApplicationId { get; }

        bool IsInitialized { get; }

        PlatformUser CurrentUser { get; }

        string LastError { get; }

        void Pump();
    }
}
