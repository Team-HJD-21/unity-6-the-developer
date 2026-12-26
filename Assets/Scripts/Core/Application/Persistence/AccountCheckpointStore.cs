using System;
using System.Threading;
using System.Threading.Tasks;
using TeamHJD.Game.Contracts;
using TeamHJD.Game.Domain;

namespace TeamHJD.Game.Application
{
    /// <summary>플랫폼 실행의 논리 슬롯을 로그인 계정과 앱별로 나눕니다. 원본 저장의 직렬화와 교체 방식은 그대로 사용합니다.</summary>
    public sealed class AccountCheckpointStore : ICheckpointStore, IDisposable
    {
        private readonly ICheckpointStore _storage;
        private readonly IPlatformRuntime _platform;
        private string _owner;
        private bool _disposed;

        // 호출 측은 처음 계정을 확인한 저장 범위에서만 변경 사항을 잠시 보류할 수 있습니다.
        internal bool AwaitingAccount => _owner != null && _platform.IsInitialized &&
            _platform is IPlatformAccountSuspension status && status.IsAccountSuspended;

        // 이전 파일 쓰기를 기다리던 동안 연결이 끊긴 경우만 일반 저장 오류와 구별합니다.
        internal sealed class AccountPendingException : InvalidOperationException
        {
            internal AccountPendingException() : base("플랫폼 계정 확인 전에는 저장할 수 없습니다.") { }
        }

        public AccountCheckpointStore(ICheckpointStore storage, IPlatformRuntime platform)
        {
            _storage = storage ?? throw new ArgumentNullException(nameof(storage));
            _platform = platform ?? throw new ArgumentNullException(nameof(platform));
        }

        public Task<CheckpointData> LoadAsync(CheckpointSlot slot, CancellationToken cancellationToken = default) =>
            _storage.LoadAsync(Resolve(slot), cancellationToken);

        public Task SaveAsync(CheckpointSlot slot, CheckpointData data, CancellationToken cancellationToken = default) =>
            _storage.SaveAsync(Resolve(slot), data, cancellationToken);

        private CheckpointSlot Resolve(CheckpointSlot slot)
        {
            if (_disposed) throw new ObjectDisposedException(nameof(AccountCheckpointStore));
            if (slot.IsEmpty) throw new ArgumentException("저장 슬롯을 지정하세요.", nameof(slot));
            var user = _platform.CurrentUser;
            if (AwaitingAccount) throw new AccountPendingException();
            if (!_platform.IsInitialized || user == null || user.Provider != _platform.Provider ||
                string.IsNullOrWhiteSpace(user.PlatformId) || _platform.ApplicationId == 0)
                throw new InvalidOperationException("플랫폼 계정을 확인한 뒤 저장을 사용할 수 있습니다.");

            // 실행 도중 계정이 바뀌면 기존 성장 데이터를 새 계정에 쓸 수 없습니다. 앱을 재시작해 다시 엽니다.
            string owner = FormattableString.Invariant(
                $"account/v1/{user.Provider.Length}:{user.Provider}/{_platform.ApplicationId}/{user.PlatformId.Length}:{user.PlatformId}");
            string first = Interlocked.CompareExchange(ref _owner, owner, null);
            if (first != null && first != owner)
                throw new InvalidOperationException("저장 계정이 변경되었습니다. 앱을 다시 시작하세요.");
            return GrowthSaveService.SlotForOwner(owner + "/" + slot.Value);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            (_storage as IDisposable)?.Dispose();
        }
    }
}
