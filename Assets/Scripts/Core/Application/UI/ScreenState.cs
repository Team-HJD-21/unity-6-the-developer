// 화면 하나의 식별자와 표시 자료를 불변 형태로 보관합니다.
// 결과는 파괴된 actor나 Session을 다시 조회하지 않습니다.
using System.Threading.Tasks;
using TeamHJD.Game.Domain;
namespace TeamHJD.Game.Application
{
    public sealed class ScreenState
    {
        public long Id { get; }
        public ScreenKind Kind { get; }
        public MatchCompletion Completion { get; }
        private readonly TaskCompletionSource<bool> _departure;
        public bool CanGoBack => Kind is ScreenKind.Menu or ScreenKind.Settings or
            ScreenKind.DepartureConfirmation or ScreenKind.MainMenuConfirmation or ScreenKind.Sos;
        internal Task<bool> DepartureDecision => _departure.Task;
        internal void CompleteDeparture(bool accepted) => _departure?.TrySetResult(accepted);

        internal ScreenState(long id, ScreenKind kind, MatchCompletion completion = null)
        {
            Id = id; Kind = kind; Completion = completion;
            if (kind == ScreenKind.DepartureConfirmation)
                _departure = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        }
    }
}
