using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Auth.Infrastructure;
using GameServer.Endpoint;
using GameServer.Games;
using GameServer.Games.Pipeline;
using GameServer.Messaging;
using GameServer.Resharding;
using GameServer.Routing;
using GameServer.Workers;
using Game.Tests.Server.Messaging;
using GameActor = GameServer.Games.Game;

namespace Game.Tests.Server.Auth;

public class GameItemOwnershipTests
{
    private const string DefaultPassword = "StrongPassword123";
    private static readonly DateTimeOffset BaseTimestamp = new(2026, 12, 25, 20, 0, 0, TimeSpan.Zero);

    [Fact]
    public void CreateGameItemPipeline_AssignsNormalizedOwnerAndPreservesItAcrossSnapshots()
    {
        Scope scope = new();
        GameItemCreationSpecification specification = new(
            "ship-1",
            "Ship",
            new Vector([1, 2]),
            new Vector([3, 4]),
            "  Pilot_One  ");

        new CreateGameItemPipeline(scope, specification).Build().Execute();

        IReadOnlyGameItem item = scope.GetItem("ship-1");
        Assert.Equal("pilot_one", item.GetProperty(GameItemProperty.Owner));
        Assert.True(GameItemOwnershipPolicy.IsOwnedBy(item, PlayerId.Parse("pilot_one")));
        Assert.False(GameItemOwnershipPolicy.IsOwnedBy(item, PlayerId.Parse("pilot_two")));

        GameSnapshotService snapshotService = new();
        GameActor game = new("game-owner-snap", GamePriority.Normal, scope);
        GameActor restored = snapshotService.RestoreGame(snapshotService.CaptureSnapshot(game));

        Assert.True(GameItemOwnershipPolicy.IsOwnedBy(restored.Scope.GetItem("ship-1"), PlayerId.Parse("pilot_one")));
    }

    [Fact]
    public void GameItemOwnershipPolicy_RejectsUnownedAndForeignItems()
    {
        Scope scope = new();
        new CreateGameItemPipeline(
            scope,
            new GameItemCreationSpecification("unowned", "Ship", new Vector([0, 0]), new Vector([1, 0])))
            .Build()
            .Execute();
        new CreateGameItemPipeline(
            scope,
            new GameItemCreationSpecification("alice-ship", "Ship", new Vector([0, 0]), new Vector([1, 0]), "alice"))
            .Build()
            .Execute();

        PlayerId alice = PlayerId.Parse("alice");
        PlayerId bob = PlayerId.Parse("bob");

        Assert.True(GameItemOwnershipPolicy.TryReadOwner(scope.GetItem("unowned")).IsNone);
        Assert.Equal(
            AuthErrorCode.ForbiddenItemAccess,
            GameItemOwnershipPolicy.AuthorizeControl(scope.GetItem("unowned"), alice).Failure.ErrorCode);
        Assert.Equal(
            AuthErrorCode.ForbiddenItemAccess,
            GameItemOwnershipPolicy.AuthorizeControl(scope.GetItem("alice-ship"), bob).Failure.ErrorCode);
        Assert.True(GameItemOwnershipPolicy.AuthorizeControl(scope.GetItem("alice-ship"), alice).IsSuccess);
        Assert.Throws<UnauthorizedAccessException>(() =>
            GameItemOwnershipPolicy.EnsureCanControl(scope.GetItem("alice-ship"), bob));
    }

    [Fact]
    public void JsonServerCommandDeserializer_EnforcesOwnershipForAuthenticatedCreateAndMove()
    {
        JsonServerCommandDeserializer deserializer = new(new FixedTimeProvider(BaseTimestamp));
        GameActor game = new("game-1", GamePriority.Normal, new Scope());

        InboundMessage aliceCreate = new(
            0,
            game.GameId,
            "token",
            ServerCommandNames.CreateItem,
            """{"itemId":"ship-a","type":"Ship","position":[0,0],"speed":[5,2]}""")
        {
            AuthenticatedPlayerId = "alice"
        };
        deserializer.Deserialize(aliceCreate, game).Execute();
        Assert.Equal("alice", game.Scope.GetItem("ship-a").GetProperty(GameItemProperty.Owner));

        InboundMessage spoofedCreate = aliceCreate with
        {
            CommandArguments = """{"itemId":"ship-spoof","type":"Ship","position":[0,0],"speed":[1,1],"owner":"bob"}"""
        };
        Assert.Throws<UnauthorizedAccessException>(() => deserializer.Deserialize(spoofedCreate, game));

        InboundMessage bobMoveAliceShip = new(
            0,
            game.GameId,
            "token",
            ServerCommandNames.Move,
            """{"itemId":"ship-a"}""")
        {
            AuthenticatedPlayerId = "bob"
        };
        Assert.Throws<UnauthorizedAccessException>(() => deserializer.Deserialize(bobMoveAliceShip, game).Execute());
        Assert.Equal(new Vector([0, 0]), game.Scope.GetItem("ship-a").GetProperty(GameItemProperty.Position));

        InboundMessage aliceMoveOwnShip = bobMoveAliceShip with { AuthenticatedPlayerId = "alice" };
        deserializer.Deserialize(aliceMoveOwnShip, game).Execute();
        Assert.Equal(new Vector([5, 2]), game.Scope.GetItem("ship-a").GetProperty(GameItemProperty.Position));
    }

    [Fact]
    public async Task Endpoint_StampsServerSidePlayerIdAndRejectsForeignControlViaAdmissionRule()
    {
        FixedTimeProvider timeProvider = new(BaseTimestamp);
        InMemoryVerificationCodeMailGateway mailGateway = new();
        AuthConfiguration configuration = AuthConfiguration.CreateDefault() with
        {
            PasswordHashIterations = PasswordHash.MinimumIterations
        };
        AuthModule module = AuthModuleFactory.Create(configuration, mailGateway, timeProvider);
        string aliceToken = await RegisterPlayerTokenAsync(module, mailGateway, "alice", "alice@example.com");
        string bobToken = await RegisterPlayerTokenAsync(module, mailGateway, "bob", "bob@example.com");

        Scope liveScope = new();
        new CreateGameItemPipeline(
            liveScope,
            new GameItemCreationSpecification("ship-alice", "Ship", new Vector([1, 1]), new Vector([2, 0]), "alice"))
            .Build()
            .Execute();

        RecordingMessageWriter targetWriter = new();
        GameItemOwnershipAdmissionRule ownershipRule = new(gameId => gameId == "game-1" ? liveScope : null);
        Endpoint endpoint = new(
            new CompositeAuthenticator([
                new WhitelistTokenAuthenticator(["legacy"]),
                new SessionTokenAuthenticator(module.SessionService)
            ]),
            new InboundMessageParser(),
            new PrimaryRouter([targetWriter], new ReshardingTable(1)),
            new PermissiveRateLimiter(),
            timeProvider,
            [ownershipRule.Evaluate]);

        EndpointResponse aliceMove = endpoint.Accept(
            $$"""{"key":0,"id":"game-1","token":"{{aliceToken}}","command":"Move","args":{"itemId":"ship-alice"},"authenticatedPlayerId":"bob"}""");
        EndpointResponse bobMove = endpoint.Accept(
            $$"""{"key":0,"id":"game-1","token":"{{bobToken}}","command":"Move","args":{"itemId":"ship-alice"} }""");
        EndpointResponse spoofCreate = endpoint.Accept(
            $$"""{"key":0,"id":"game-1","token":"{{bobToken}}","command":"CreateItem","args":{"itemId":"ship-x","type":"Ship","position":[0,0],"speed":[0,0],"owner":"alice"} }""");
        EndpointResponse legacyMove = endpoint.Accept(
            """{"key":0,"id":"game-1","token":"legacy","command":"Move","args":{"itemId":"ship-alice"}}""");

        Assert.True(aliceMove.Accepted);
        Assert.Equal("alice", targetWriter.WrittenMessages[0].AuthenticatedPlayerId);
        Assert.Equal(EndpointRejectionReason.ForbiddenCommand, bobMove.RejectionReason);
        Assert.Equal(EndpointRejectionReason.ForbiddenCommand, spoofCreate.RejectionReason);
        Assert.True(legacyMove.Accepted);
        Assert.Null(targetWriter.WrittenMessages[1].AuthenticatedPlayerId);
    }

    private static async Task<string> RegisterPlayerTokenAsync(
        AuthModule module,
        InMemoryVerificationCodeMailGateway mailGateway,
        string playerId,
        string email)
    {
        AuthResult<VerificationChallengeIssuedResult> issue = await module.AuthService.CreateAccountAsync(
            new CreateAccountCommand(playerId, email, DefaultPassword),
            CancellationToken.None);
        string code = mailGateway.GetLastMessageFor(issue.Value.PlayerId).Code;
        return module.AuthService
            .ConfirmVerificationCode(new ConfirmVerificationCodeCommand(issue.Value.ChallengeId, code))
            .Value
            .Session
            .AccessToken;
    }
}
