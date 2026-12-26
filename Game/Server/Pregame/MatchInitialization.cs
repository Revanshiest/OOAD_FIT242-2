using System.Collections.Concurrent;
using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;
using GameServer.Games;
using GameServer.Routing;

namespace GameServer.Pregame;

public interface IMatchLauncher
{
    PregameResult<MatchRecord> CreateAndLaunchMatch(EnterMatchCommand command,
        ImmutableArray<PlayerId> botPlayerIds, GameRuleSet? explicitRuleSet = null);
}

public interface IMatchScopeReader
{
    IReadOnlyGameScope? TryGetMatchScope(MatchId matchId);
    IReadOnlyGameScope? TryGetGameScopeById(string gameId);
}

public sealed class MatchInitialization(TimeSpan timeout)
{
    private readonly ConcurrentDictionary<MatchId, TaskCompletionSource<bool>> _pending = new();

    public int? Dispatch(MatchId id, Func<MessageDispatchResult> send)
    {
        TaskCompletionSource<bool> confirmation = new(TaskCreationOptions.RunContinuationsAsynchronously);
        if (!_pending.TryAdd(id, confirmation)) return null;

        try
        {
            var result = send();
            return result.IsEnqueued && confirmation.Task.Wait(timeout) && confirmation.Task.Result
                ? result.ThreadId : null;
        }
        finally
        {
            _pending.TryRemove(id, out _);
        }
    }

    public ICommand Confirm(MatchId id, ICommand initialization) =>
        new ConfirmInitialization(_pending, id, initialization);

    private sealed class ConfirmInitialization(
        ConcurrentDictionary<MatchId, TaskCompletionSource<bool>> pending, MatchId id, ICommand command) : ICommand
    {
        public void Execute()
        {
            if (!pending.TryGetValue(id, out var signal)) return;
            var completed = false;
            try
            {
                command.Execute();
                completed = true;
            }
            finally
            {
                signal.TrySetResult(completed);
            }
        }
    }
}
