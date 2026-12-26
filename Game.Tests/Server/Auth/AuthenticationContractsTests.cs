using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Auth.Infrastructure;
using GameServer.Auth.Infrastructure.Sqlite;
using GameServer.Auth.Ports;
using Microsoft.Data.Sqlite;
using Moq;

namespace Game.Tests.Server.Auth;

public sealed class AuthenticationContractsTests : IDisposable
{
    private readonly string _database = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.sqlite");

    private AuthConfiguration Settings => new()
    {
        StoragePath = _database,
        PasswordHashIterations = PasswordHash.MinimumIterations
    };

    [Fact]
    public void MemoryProfileRequiresNoMailServerOrDatabase()
    {
        var gateway = new Mock<IVerificationCodeMailGateway>(MockBehavior.Strict);
        var settings = Settings with { StoragePath = "", SmtpPort = 0 };
        var module = AuthModuleFactory.Create(settings, gateway.Object, TimeProvider.System);

        Assert.True(module.AuthService.ValidateSession(new ValidateSessionCommand("")).IsFailure);
        gateway.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task RejectedLobbyWriteLeavesConfirmationRetryableAndPublishesNoAdmission()
    {
        var gateway = new InMemoryVerificationCodeMailGateway();
        var observer = new Mock<IAuthDomainEventHandler<PlayerAuthenticatedOnRegistrationEvent>>();
        var events = new AuthDomainEventBus().Subscribe(observer.Object);
        var module = AuthModuleFactory.CreatePersistent(Settings, gateway, TimeProvider.System, events);
        var result = await module.AuthService.CreateAccountAsync(
            new CreateAccountCommand("player", "pilot@example.org", "StrongPassword123"), CancellationToken.None);
        var confirmation = new ConfirmVerificationCodeCommand(result.Value.ChallengeId,
            gateway.GetLastMessageFor(result.Value.PlayerId).Code);
        var database = new SqliteAuthDatabase(_database);
        database.ExecuteNonQuery("CREATE TRIGGER reject_lobby BEFORE INSERT ON lobby_entries BEGIN SELECT RAISE(ABORT,'write failed'); END;", _ => { });

        Assert.Throws<SqliteException>(() => module.AuthService.ConfirmVerificationCode(confirmation));

        Assert.False(module.AccountRepository.ExistsByPlayerId(result.Value.PlayerId));
        observer.VerifyNoOtherCalls();
        database.ExecuteNonQuery("DROP TRIGGER reject_lobby;", _ => { });
        var retry = module.AuthService.ConfirmVerificationCode(confirmation);
        Assert.True(retry.IsSuccess);
        Assert.True(module.AuthService.GetLobbyStatus(retry.Value.Session.AccessToken).IsSuccess);
        observer.Verify(action => action.Handle(It.IsAny<PlayerAuthenticatedOnRegistrationEvent>()), Times.Once);
    }

    public void Dispose() => File.Delete(_database);
}
