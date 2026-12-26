using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Auth.Infrastructure;
using GameServer.Auth.Ports;
using Moq;

namespace Game.Tests.Server.Auth;

public sealed class IndependentAuthenticationTests
{
    [Fact]
    public void SuccessfulProofIssuesIndependentSessionsWithoutMailOrAccountLookup()
    {
        var proof = new Mock<IIdentityVerification<LoginAccountCommand>>(MockBehavior.Strict);
        var input = new LoginAccountCommand("pilot", "opaque");
        var identity = new VerifiedIdentity(PlayerId.Parse("pilot"), AuthFlowType.Login, DateTimeOffset.UtcNow, _ => { });
        proof.Setup(strategy => strategy.Verify(input)).Returns(AuthResult<VerifiedIdentity>.Success(identity));
        var transport = new Mock<IVerificationCodeMailGateway>(MockBehavior.Strict);
        var profile = new AuthProfile(new AuthConfiguration(), AuthStorage.InMemory(), transport.Object,
            TimeProvider.System, new AuthDomainEventBus())
        { Login = proof.Object };
        var service = AuthModuleFactory.Build(profile).AuthService;

        var first = service.LoginAccount(input).Value;
        var second = service.LoginAccount(input).Value;

        Assert.NotEqual(first.Session.SessionId, second.Session.SessionId);
        Assert.Equal(first.Session.SessionId, service.GetLobbyStatus(first.Session.AccessToken).Value.SessionId);
        Assert.Equal(second.Session.SessionId, service.GetLobbyStatus(second.Session.AccessToken).Value.SessionId);
        transport.VerifyNoOtherCalls();
    }

    [Fact]
    public async Task UnknownDeliveryFailureDoesNotExposeDetailsOrRepeatAnUncertainSend()
    {
        var delivery = new Mock<IVerificationDelivery>();
        delivery.Setup(channel => channel.DeliverAsync(It.IsAny<VerificationNotice>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ApplicationException("sensitive provider response"));
        var profile = new AuthProfile(new() { PasswordHashIterations = PasswordHash.MinimumIterations },
            AuthStorage.InMemory(), delivery.Object, TimeProvider.System, new AuthDomainEventBus());
        var service = AuthModuleFactory.Build(profile).AuthService;
        var request = new CreateAccountCommand("pilot", "pilot@example.org", "StrongPassword123");

        var first = await service.CreateAccountAsync(request, default);
        var retry = await service.CreateAccountAsync(request, default);

        Assert.True(first.IsFailure);
        Assert.DoesNotContain("sensitive", first.Failure.Message);
        Assert.Equal(AuthErrorCode.ResendCooldownActive, retry.Failure.ErrorCode);
        delivery.Verify(channel => channel.DeliverAsync(It.IsAny<VerificationNotice>(), It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task ConcurrentRequestsReserveCooldownBeforeCallingTransport()
    {
        var pending = new TaskCompletionSource<AuthResult<AuthUnit>>(TaskCreationOptions.RunContinuationsAsynchronously);
        var transport = new Mock<IVerificationCodeMailGateway>();
        transport.Setup(gateway => gateway.SendVerificationCodeAsync(It.IsAny<VerificationCodeEmailMessage>(),
            It.IsAny<CancellationToken>())).Returns(pending.Task);
        var module = AuthModuleFactory.Create(new() { PasswordHashIterations = PasswordHash.MinimumIterations },
            transport.Object, TimeProvider.System);
        var request = new CreateAccountCommand("pilot", "pilot@example.org", "StrongPassword123");

        var first = module.AuthService.CreateAccountAsync(request, CancellationToken.None);
        var second = module.AuthService.CreateAccountAsync(request, CancellationToken.None);
        pending.SetResult(AuthResult<AuthUnit>.Success(new AuthUnit()));

        Assert.True((await first).IsSuccess);
        Assert.Equal(AuthErrorCode.ResendCooldownActive, (await second).Failure.ErrorCode);
        transport.Verify(gateway => gateway.SendVerificationCodeAsync(It.IsAny<VerificationCodeEmailMessage>(),
            It.IsAny<CancellationToken>()), Times.Once);
    }
}
