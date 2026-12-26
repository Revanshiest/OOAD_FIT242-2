using Game.Tests.Server.Messaging;
using GameServer.Auth.Domain;
using GameServer.Endpoint;
using GameServer.Messaging;
using GameServer.Resharding;
using GameServer.Routing;
using Moq;

namespace Game.Tests.Server.Auth;

public sealed class AdmissionContracts
{
    [Fact]
    public void IdentityBelongsToTheFirstSuccessfulAuthenticationOnly()
    {
        var later = new Mock<IAuthenticator>();
        var identity = later.As<IPlayerIdentityResolver>();
        identity.Setup(resolver => resolver.ResolvePlayerId(It.IsAny<InboundMessage>()))
            .Returns(Option<PlayerId>.Some(PlayerId.Parse("unrelated")));
        var writer = new RecordingMessageWriter();
        var auth = new CompositeAuthenticator([new WhitelistTokenAuthenticator(["legacy"]), later.Object]);
        var endpoint = new Endpoint(auth, new InboundMessageParser(),
            new PrimaryRouter([writer], new ReshardingTable(1)));

        var result = endpoint.Accept("""{"key":0,"id":"game","token":"legacy","command":"Move","args":{}}""");

        Assert.True(result.Accepted);
        Assert.Null(Assert.Single(writer.WrittenMessages).AuthenticatedPlayerId);
        identity.VerifyNoOtherCalls();
    }

    [Fact]
    public void UnknownCommandHasNoImplicitPlayerPermission()
    {
        var policy = new GameItemOwnershipAdmissionRule(_ => null);
        var command = new InboundMessage(0, "battle", "", "UnknownAction", "{}") { AuthenticatedPlayerId = "alice" };

        Assert.Equal(EndpointRejectionReason.ForbiddenCommand, policy.Evaluate(command));
    }
}
