using GameServer.Auth.Domain;
using GameServer.Auth.Infrastructure;
using GameServer.Auth.Infrastructure.Sqlite;
using GameServer.Auth.Ports;

namespace Game.Tests.Server.Auth;

public sealed class SessionStorageTests : IDisposable
{
    private readonly string _database = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.sqlite");

    [Fact]
    public void MemorySessionUpdatesAreConditional() => AssertConditionalWrite(new InMemoryPlayerSessionRepository());

    [Fact]
    public void PersistentSessionUpdatesAreConditional() =>
        AssertConditionalWrite(new SqlitePlayerSessionRepository(new SqliteAuthDatabase(_database)));

    private static void AssertConditionalWrite(IPlayerSessionRepository repository)
    {
        var issued = DateTimeOffset.UtcNow;
        var original = new PlayerSession(SessionId.New(), PlayerId.Parse("pilot"), [1, 2, 3], issued,
            issued.AddMinutes(2), new ActiveSessionState());
        repository.Save(original);
        var renewed = original with { ExpiresAtUtc = issued.AddHours(1) };

        Assert.True(repository.TryUpdate(original, renewed));
        Assert.False(repository.TryUpdate(original, original.Revoke()));
        Assert.Equal(renewed.ExpiresAtUtc, repository.FindByTokenHash(original.TokenHash)
            .Match(session => session.ExpiresAtUtc, () => throw new InvalidOperationException()));
        Assert.False(repository.TryUpdate(renewed, renewed with { PlayerId = PlayerId.Parse("another") }));
    }

    public void Dispose() => File.Delete(_database);
}
