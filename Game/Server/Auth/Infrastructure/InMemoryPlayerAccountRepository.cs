using GameServer.Auth.Domain;
using GameServer.Auth.Ports;
using static GameServer.Auth.Infrastructure.MemoryAuthDatabase;

namespace GameServer.Auth.Infrastructure;

public sealed class InMemoryPlayerAccountRepository : IPlayerAccountRepository
{
    private readonly MemoryAuthDatabase _database;

    public InMemoryPlayerAccountRepository() : this(new MemoryAuthDatabase())
    {
    }

    internal InMemoryPlayerAccountRepository(MemoryAuthDatabase database) => _database = database;

    public AuthResult<PlayerAccount> TryCreate(PlayerAccount account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return _database.Execute(() => Insert(account));
    }

    private AuthResult<PlayerAccount> Insert(PlayerAccount account)
    {
        if (ExistsByPlayerId(account.PlayerId))
        {
            return AuthResult<PlayerAccount>.Fail(AuthErrorCode.PlayerIdAlreadyExists, "Player identifier is already registered.");
        }

        if (ExistsByEmail(account.Email))
        {
            return AuthResult<PlayerAccount>.Fail(AuthErrorCode.EmailAlreadyExists, "Email address is already registered.");
        }

        _database.Write(data => data with
        {
            Accounts = data.Accounts.Add(account.PlayerId, account),
            Emails = data.Emails.Add(account.Email, account.PlayerId)
        });
        return AuthResult<PlayerAccount>.Success(account);
    }

    public Option<PlayerAccount> FindByPlayerId(PlayerId playerId) =>
        _database.Read(data => Optional(data.Accounts.GetValueOrDefault(playerId)));

    public Option<PlayerAccount> FindByEmail(EmailAddress email) =>
        _database.Read(data => data.Emails.TryGetValue(email, out var player)
            ? Optional(data.Accounts.GetValueOrDefault(player)) : Option<PlayerAccount>.None);

    public bool ExistsByPlayerId(PlayerId playerId) => _database.Read(data => data.Accounts.ContainsKey(playerId));

    public bool ExistsByEmail(EmailAddress email) => _database.Read(data => data.Emails.ContainsKey(email));
}
