using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Auth.Infrastructure;
using GameServer.Auth.Ports;
using GameServer.Auth.Pregame;
using GameServer.Endpoint;
using GameServer.IoC;
using GameServer.Messaging;
using Game.Tests.Server.Messaging;

namespace Game.Tests.Server.Auth;

public sealed class AuthWiringTests
{
    private static readonly DateTimeOffset BaseTimestamp = DateTimeOffset.UnixEpoch;

    [Fact]
    public void RegisterIoCDependencyAuth_RegistersAllAuthKeysWithoutBreakingContainer()
    {
        using IoCTestScope testScope = IoCTestScope.Initialize();
        InMemoryVerificationCodeMailGateway mailGateway = new();
        FixedTimeProvider timeProvider = new(BaseTimestamp);

        new RegisterIoCDependencyAuth(CreateFastTestConfiguration(), mailGateway, timeProvider).Execute();

        AuthConfiguration configuration = Ioc.Resolve<AuthConfiguration>(RegisterIoCDependencyAuth.ConfigurationKey);
        AuthApplicationService service = Ioc.Resolve<AuthApplicationService>(RegisterIoCDependencyAuth.ServiceKey);
        IAuthenticator sessionAuthenticator = Ioc.Resolve<IAuthenticator>(RegisterIoCDependencyAuth.SessionAuthenticatorKey);
        IPregameEntryGateway pregameGateway = Ioc.Resolve<IPregameEntryGateway>(RegisterIoCDependencyAuth.PregameEntryGatewayKey);
        IAuthHttpRequestHandler httpHandler = Ioc.Resolve<IAuthHttpRequestHandler>(RegisterIoCDependencyAuth.HttpHandlerKey);
        IAuthenticator compositeAuthenticator = Ioc.Resolve<IAuthenticator>(
            RegisterIoCDependencyAuth.CompositeAuthenticatorKey,
            new IAuthenticator[] { new WhitelistTokenAuthenticator(["token-a"]) });

        Assert.Equal(AuthConfiguration.DefaultSmtpPort, configuration.SmtpPort);
        Assert.NotNull(service);
        Assert.NotNull(sessionAuthenticator);
        Assert.NotNull(pregameGateway);
        Assert.NotNull(httpHandler);
        Assert.True(compositeAuthenticator.TryAuthenticate(new InboundMessage(0, "game-1", "token-a", "Move", "{}")));
    }

    [Fact]
    public async Task MailpitSmtpVerificationCodeMailGateway_ReturnsFailureWhenEndpointIsUnreachable()
    {
        int unusedPort = TestPortAllocator.GetFreePort();
        AuthConfiguration configuration = CreateFastTestConfiguration() with
        {
            SmtpHost = "127.0.0.1",
            SmtpPort = unusedPort,
            SmtpTimeout = TimeSpan.FromSeconds(1)
        };
        MailpitSmtpVerificationCodeMailGateway gateway = new(configuration);
        VerificationCodeEmailMessage message = new(
            EmailAddress.Parse("unreachable@example.com"),
            PlayerId.Parse("smtp_user"),
            "123456",
            AuthFlowType.Registration,
            BaseTimestamp.AddMinutes(5));

        AuthResult<AuthUnit> result = await gateway.SendVerificationCodeAsync(message, CancellationToken.None);

        Assert.True(result.IsFailure);
        Assert.Contains(result.Failure.ErrorCode, new[] { AuthErrorCode.MailDeliveryFailed, AuthErrorCode.MailDeliveryTimedOut });
        Assert.DoesNotContain("123456", result.Failure.Message, StringComparison.Ordinal);
    }

    private static AuthConfiguration CreateFastTestConfiguration() =>
        AuthConfiguration.CreateDefault() with { PasswordHashIterations = PasswordHash.MinimumIterations };
}
