using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Infrastructure;

internal sealed record AuthData(
    ImmutableDictionary<PlayerId, PlayerAccount> Accounts,
    ImmutableDictionary<EmailAddress, PlayerId> Emails,
    ImmutableDictionary<VerificationChallengeId, VerificationChallenge> Challenges,
    ImmutableDictionary<SessionId, PlayerSession> Sessions,
    ImmutableDictionary<string, SessionId> Tokens,
    ImmutableDictionary<SessionId, LobbyEntry> Lobby);

internal sealed class MemoryAuthDatabase : IAuthTransaction
{
    private readonly object _gate = new();
    private AuthData _data = new(ImmutableDictionary<PlayerId, PlayerAccount>.Empty,
        ImmutableDictionary<EmailAddress, PlayerId>.Empty,
        ImmutableDictionary<VerificationChallengeId, VerificationChallenge>.Empty,
        ImmutableDictionary<SessionId, PlayerSession>.Empty,
        ImmutableDictionary<string, SessionId>.Empty,
        ImmutableDictionary<SessionId, LobbyEntry>.Empty);

    public TResult Execute<TResult>(Func<TResult> operation)
    {
        lock (_gate)
        {
            var before = _data;
            try
            {
                return operation();
            }
            catch
            {
                _data = before;
                throw;
            }
        }
    }

    public TResult Read<TResult>(Func<AuthData, TResult> query)
    {
        lock (_gate)
        {
            return query(_data);
        }
    }

    public void Write(Func<AuthData, AuthData> change)
    {
        lock (_gate)
        {
            _data = change(_data);
        }
    }

    public bool TryWrite(Func<AuthData, bool> condition, Func<AuthData, AuthData> change)
    {
        lock (_gate)
        {
            if (!condition(_data))
            {
                return false;
            }

            _data = change(_data);
            return true;
        }
    }

    public static Option<T> Optional<T>(T? value) where T : class =>
        value is null ? Option<T>.None : Option<T>.Some(value);
}
