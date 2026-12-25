using System.Collections.Concurrent;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Infrastructure;

public sealed class InMemoryPlayerAccountRepository : IPlayerAccountRepository
{
    private readonly ConcurrentDictionary<PlayerId, PlayerAccount> _accountsByPlayerId = new();
    private readonly ConcurrentDictionary<EmailAddress, PlayerId> _playerIdsByEmail = new();

    public AuthResult<PlayerAccount> TryCreate(PlayerAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);

        bool reservedPlayerId = _accountsByPlayerId.TryAdd(account.PlayerId, account);
        return reservedPlayerId
            ? ReserveEmailOrRollback(account)
            : AuthResult<PlayerAccount>.Fail(
                AuthErrorCode.PlayerIdAlreadyExists,
                "Player identifier is already registered.");
    }

    public Option<PlayerAccount> FindByPlayerId(PlayerId playerId) =>
        _accountsByPlayerId.TryGetValue(playerId, out PlayerAccount? account)
            ? Option<PlayerAccount>.Some(account)
            : Option<PlayerAccount>.None;

    public Option<PlayerAccount> FindByEmail(EmailAddress email) =>
        _playerIdsByEmail.TryGetValue(email, out PlayerId playerId)
            ? FindByPlayerId(playerId)
            : Option<PlayerAccount>.None;

    public bool ExistsByPlayerId(PlayerId playerId) => _accountsByPlayerId.ContainsKey(playerId);

    public bool ExistsByEmail(EmailAddress email) => _playerIdsByEmail.ContainsKey(email);

    private AuthResult<PlayerAccount> ReserveEmailOrRollback(PlayerAccount account)
    {
        bool reservedEmail = _playerIdsByEmail.TryAdd(account.Email, account.PlayerId);
        return reservedEmail
            ? AuthResult<PlayerAccount>.Success(account)
            : RollbackAndFailDuplicateEmail(account.PlayerId);
    }

    private AuthResult<PlayerAccount> RollbackAndFailDuplicateEmail(PlayerId playerId)
    {
        _accountsByPlayerId.TryRemove(playerId, out _);
        return AuthResult<PlayerAccount>.Fail(
            AuthErrorCode.EmailAlreadyExists,
            "Email address is already registered.");
    }
}
