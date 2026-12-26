using GameServer.Auth.Infrastructure.Sqlite;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Infrastructure;

public sealed record AuthStorage(
    IPlayerAccountRepository Accounts,
    IVerificationChallengeRepository Challenges,
    IPlayerSessionRepository Sessions,
    ILobbyEntryRepository Lobby,
    IAuthTransaction Transactions)
{
    public static AuthStorage Persistent(string path)
    {
        SqliteAuthDatabase database = new(path);
        return new(new SqlitePlayerAccountRepository(database), new SqliteVerificationChallengeRepository(database),
            new SqlitePlayerSessionRepository(database), new SqliteLobbyEntryRepository(database), database);
    }

    public static AuthStorage InMemory()
    {
        MemoryAuthDatabase database = new();
        return new(new InMemoryPlayerAccountRepository(database), new InMemoryVerificationChallengeRepository(database),
            new InMemoryPlayerSessionRepository(database), new InMemoryLobbyEntryRepository(database), database);
    }
}
