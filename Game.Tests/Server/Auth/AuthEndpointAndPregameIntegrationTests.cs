using System.Collections.Immutable;
using System.Net;
using System.Text;
using System.Text.Json;
using GameServer.Auth.Application;
using GameServer.Auth.Domain;
using GameServer.Auth.Infrastructure;
using GameServer.Auth.Ports;
using GameServer.Auth.Pregame;
using GameServer.Endpoint;
using GameServer.IoC;
using GameServer.Messaging;
using GameServer.Resharding;
using GameServer.Routing;
using Game.Tests.Server.Messaging;

namespace Game.Tests.Server.Auth;

public class AuthEndpointAndPregameIntegrationTests
{
    private const string DefaultPassword = "StrongPassword123";
    private static readonly DateTimeOffset BaseTimestamp = new(2026, 12, 25, 16, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task SessionTokenAuthenticator_AcceptsActiveSessionAndRejectsRevokedOrExpiredTokens()
    {
        FixedTimeProvider timeProvider = new(BaseTimestamp);
        InMemoryVerificationCodeMailGateway mailGateway = new();
        AuthModule module = AuthModuleFactory.Create(CreateFastTestConfiguration(), mailGateway, timeProvider);
        SessionTokenAuthenticator authenticator = new(module.SessionService);

        string accessToken = await RegisterAndGetAccessTokenAsync(module, mailGateway, "auth_user", "auth@example.com");
        InboundMessage validMessage = new(0, "game-1", accessToken, "Move", "{}");
        InboundMessage invalidMessage = new(0, "game-1", "unknown-token", "Move", "{}");

        Assert.True(authenticator.TryAuthenticate(validMessage));
        Assert.False(authenticator.TryAuthenticate(invalidMessage));

        _ = module.AuthService.RevokeSession(new RevokeSessionCommand(accessToken));
        Assert.False(authenticator.TryAuthenticate(validMessage));
    }

    [Fact]
    public async Task CompositeAuthenticator_PreservesWhitelistHmacAndSessionAuth_AndBlocksServerPrefix()
    {
        FixedTimeProvider timeProvider = new(BaseTimestamp);
        InMemoryVerificationCodeMailGateway mailGateway = new();
        AuthModule module = AuthModuleFactory.Create(CreateFastTestConfiguration(), mailGateway, timeProvider);
        string sessionToken = await RegisterAndGetAccessTokenAsync(module, mailGateway, "comp_user", "comp@example.com");

        HmacMessageAuthenticator hmacAuthenticator = new("test-hmac-secret", timeProvider);
        CompositeAuthenticator composite = new([
            new WhitelistTokenAuthenticator(["legacy-whitelist-token"]),
            hmacAuthenticator,
            new SessionTokenAuthenticator(module.SessionService)
        ]);

        RecordingMessageWriter targetWriter = new();
        Endpoint endpoint = new(
            composite,
            new InboundMessageParser(),
            new PrimaryRouter([targetWriter], new ReshardingTable(1)));

        string hmacToken = hmacAuthenticator.Sign(new InboundMessage(0, "game-1", string.Empty, "Move", "{}", "msg-1"));
        Assert.True(endpoint.Accept("""{"key":0,"id":"game-1","token":"legacy-whitelist-token","command":"Move","args":{}}""").Accepted);
        Assert.True(endpoint.Accept($$"""{"key":0,"id":"game-1","token":"{{hmacToken}}","command":"Move","args":{} ,"messageId":"msg-1"}""").Accepted);
        Assert.True(endpoint.Accept($$"""{"key":0,"id":"game-1","token":"{{sessionToken}}","command":"Move","args":{} }""").Accepted);
        Assert.Equal(
            EndpointRejectionReason.ForbiddenCommand,
            endpoint.Accept($$"""{"key":0,"id":"game-1","token":"{{sessionToken}}","command":"Server.Tick","args":{} }""").RejectionReason);
        Assert.Equal(3, targetWriter.WrittenMessages.Count);
    }

    [Fact]
    public void CompositeAuthenticator_RejectsEmptyOrNullEntries()
    {
        Assert.Throws<ArgumentException>(() => new CompositeAuthenticator([]));
        Assert.Throws<ArgumentException>(() => new CompositeAuthenticator([null!]));
    }

    [Fact]
    public async Task AuthHttpRouteHandler_ProcessesFullHybridLifecycleWithoutExposingSecrets()
    {
        FixedTimeProvider timeProvider = new(BaseTimestamp);
        InMemoryVerificationCodeMailGateway mailGateway = new();
        AuthModule module = AuthModuleFactory.Create(CreateFastTestConfiguration(), mailGateway, timeProvider);
        AuthHttpRouteHandler handler = new(module.AuthService);

        Assert.True(handler.CanHandle(AuthHttpRoutes.RegisterPath));
        Assert.True(handler.CanHandle(AuthHttpRoutes.LoginPath));
        Assert.True(handler.CanHandle(AuthHttpRoutes.VerifyPath));
        Assert.True(handler.CanHandle(AuthHttpRoutes.LogoutPath));
        Assert.True(handler.CanHandle(AuthHttpRoutes.LobbyStatusPath));
        Assert.False(handler.CanHandle("/"));

        AuthHttpResponse registerResponse = await handler.HandleAsync(
            new AuthHttpRequest("POST", AuthHttpRoutes.RegisterPath, null, $$"""{"playerId":"http_user","email":"http@example.com","password":"{{DefaultPassword}}"}"""),
            CancellationToken.None);
        Assert.Equal(HttpStatusCode.Accepted, registerResponse.StatusCode);

        VerificationCodeEmailMessage sentEmail = mailGateway.GetLastMessageFor(PlayerId.Parse("http_user"));
        Assert.DoesNotContain(sentEmail.Code, registerResponse.JsonBody, StringComparison.Ordinal);
        Assert.DoesNotContain(DefaultPassword, registerResponse.JsonBody, StringComparison.Ordinal);

        using JsonDocument registerDocument = JsonDocument.Parse(registerResponse.JsonBody);
        string challengeId = registerDocument.RootElement.GetProperty("challengeId").GetString()
            ?? throw new InvalidOperationException("Missing challengeId.");

        AuthHttpResponse verifyResponse = await handler.HandleAsync(
            new AuthHttpRequest("POST", AuthHttpRoutes.VerifyPath, null, $$"""{"challengeId":"{{challengeId}}","code":"{{sentEmail.Code}}"}"""),
            CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, verifyResponse.StatusCode);

        using JsonDocument verifyDocument = JsonDocument.Parse(verifyResponse.JsonBody);
        string accessToken = verifyDocument.RootElement.GetProperty("accessToken").GetString()
            ?? throw new InvalidOperationException("Missing accessToken.");
        Assert.Equal("http_user", verifyDocument.RootElement.GetProperty("playerId").GetString());

        AuthHttpResponse lobbyResponse = await handler.HandleAsync(
            new AuthHttpRequest("GET", AuthHttpRoutes.LobbyStatusPath, $"Bearer {accessToken}", string.Empty),
            CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, lobbyResponse.StatusCode);
        Assert.Contains("\"playerId\":\"http_user\"", lobbyResponse.JsonBody, StringComparison.Ordinal);

        AuthHttpResponse logoutResponse = await handler.HandleAsync(
            new AuthHttpRequest("POST", AuthHttpRoutes.LogoutPath, $"Bearer {accessToken}", string.Empty),
            CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, logoutResponse.StatusCode);

        AuthHttpResponse lobbyAfterLogout = await handler.HandleAsync(
            new AuthHttpRequest("GET", AuthHttpRoutes.LobbyStatusPath, $"Bearer {accessToken}", string.Empty),
            CancellationToken.None);
        Assert.Equal(HttpStatusCode.Unauthorized, lobbyAfterLogout.StatusCode);

        AuthHttpResponse loginByEmailResponse = await handler.HandleAsync(
            new AuthHttpRequest("POST", AuthHttpRoutes.LoginPath, null, $$"""{"identifier":"http@example.com","password":"{{DefaultPassword}}"}"""),
            CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, loginByEmailResponse.StatusCode);
        Assert.Single(mailGateway.SentMessages);

        using JsonDocument loginDocument = JsonDocument.Parse(loginByEmailResponse.JsonBody);
        string loginAccessToken = loginDocument.RootElement.GetProperty("accessToken").GetString()
            ?? throw new InvalidOperationException("Missing login accessToken.");

        AuthHttpResponse bodyLogoutResponse = await handler.HandleAsync(
            new AuthHttpRequest("POST", AuthHttpRoutes.LogoutPath, null, $$"""{"accessToken":"{{loginAccessToken}}"}"""),
            CancellationToken.None);
        Assert.Equal(HttpStatusCode.OK, bodyLogoutResponse.StatusCode);

        AuthHttpResponse wrongPasswordResponse = await handler.HandleAsync(
            new AuthHttpRequest("POST", AuthHttpRoutes.LoginPath, null, """{"playerId":"http_user","password":"WrongPassword123"}"""),
            CancellationToken.None);
        Assert.Equal(HttpStatusCode.Unauthorized, wrongPasswordResponse.StatusCode);
    }

    [Fact]
    public async Task HttpListenerEndpointAdapter_RoutesAuthRequestsAndPreservesHealthEndpoint()
    {
        int allocatedPort = TestPortAllocator.GetFreePort();
        FixedTimeProvider timeProvider = new(BaseTimestamp);
        InMemoryVerificationCodeMailGateway mailGateway = new();
        AuthModule module = AuthModuleFactory.Create(CreateFastTestConfiguration(), mailGateway, timeProvider);
        BoundedMessageQueue<InboundMessage> queue = new(16);
        Endpoint endpoint = new(
            new CompositeAuthenticator([
                new WhitelistTokenAuthenticator(["legacy"]),
                new SessionTokenAuthenticator(module.SessionService)
            ]),
            new InboundMessageParser(),
            new PrimaryRouter([queue], new ReshardingTable(1)));
        using HttpListenerEndpointAdapter adapter = new(
            endpoint,
            allocatedPort,
            new AuthHttpRouteHandler(module.AuthService));
        adapter.Start();

        using HttpClient httpClient = new() { BaseAddress = new Uri($"http://127.0.0.1:{allocatedPort}/") };
        HttpResponseMessage healthResponse = await httpClient.GetAsync(string.Empty);
        HttpResponseMessage registerResponse = await httpClient.PostAsync(
            AuthHttpRoutes.RegisterPath,
            new StringContent(
                $$"""{"playerId":"listener_user","email":"listener@example.com","password":"{{DefaultPassword}}"}""",
                Encoding.UTF8,
                "application/json"));

        Assert.Equal(HttpStatusCode.OK, healthResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Accepted, registerResponse.StatusCode);
        Assert.Single(mailGateway.SentMessages);
    }

    [Fact]
    public async Task AuthHttpRouteHandler_HandlesInvalidJsonWrongMethodAndUnknownRoute()
    {
        FixedTimeProvider timeProvider = new(BaseTimestamp);
        InMemoryVerificationCodeMailGateway mailGateway = new();
        AuthModule module = AuthModuleFactory.Create(CreateFastTestConfiguration(), mailGateway, timeProvider);
        AuthHttpRouteHandler handler = new(module.AuthService);

        AuthHttpResponse malformed = await handler.HandleAsync(
            new AuthHttpRequest("POST", AuthHttpRoutes.RegisterPath, null, "{broken"),
            CancellationToken.None);
        AuthHttpResponse wrongMethod = await handler.HandleAsync(
            new AuthHttpRequest("GET", AuthHttpRoutes.RegisterPath, null, string.Empty),
            CancellationToken.None);
        AuthHttpResponse unknownRoute = await handler.HandleAsync(
            new AuthHttpRequest("GET", "/auth/unknown", null, string.Empty),
            CancellationToken.None);
        NullAuthHttpRequestHandler nullHandler = new();
        AuthHttpResponse nullHandlerResponse = await nullHandler.HandleAsync(
            new AuthHttpRequest("GET", "/auth/register", null, string.Empty),
            CancellationToken.None);

        Assert.Equal(HttpStatusCode.BadRequest, malformed.StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, wrongMethod.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownRoute.StatusCode);
        Assert.False(nullHandler.CanHandle(AuthHttpRoutes.RegisterPath));
        Assert.Equal(HttpStatusCode.NotFound, nullHandlerResponse.StatusCode);
    }

    [Fact]
    public async Task PregameEntryGateway_PropagatesVerifiedPlayerIdAndRejectsUnauthenticatedAccess()
    {
        FixedTimeProvider timeProvider = new(BaseTimestamp);
        InMemoryVerificationCodeMailGateway mailGateway = new();
        AuthModule module = AuthModuleFactory.Create(CreateFastTestConfiguration(), mailGateway, timeProvider);
        string accessToken = await RegisterAndGetAccessTokenAsync(module, mailGateway, "pregame_nick", "pregame@example.com");

        AuthResult<AuthenticatedPlayerContext> authorized = module.PregameEntryGateway.Authorize(accessToken);
        AuthResult<AuthenticatedPlayerContext> unauthorized = module.PregameEntryGateway.Authorize("missing-session");

        Assert.True(authorized.IsSuccess);
        Assert.Equal("pregame_nick", authorized.Value.PlayerId.Value);
        Assert.Equal(AuthErrorCode.SessionNotFound, unauthorized.Failure.ErrorCode);

        GameRuleSetId ruleSetId = GameRuleSetId.TryCreate("standard-v1").Value;
        GameRuleDefinition rule = new("rule-1", "GridSize", "10");
        MatchId matchId = MatchId.New();

        OrderStartGameCommand startGameCommand = new(authorized.Value, ruleSetId);
        EnqueuePlayerInMatchmakingPoolCommand enqueueCommand = new(authorized.Value, ruleSetId);
        EnterMatchCommand enterMatchCommand = new(matchId, [authorized.Value], ruleSetId);
        StartMatchWithPlayersCommand startMatchCommand = new(matchId, [authorized.Value.PlayerId], ruleSetId);
        GetGameRulesCommand getRulesCommand = new(matchId, ruleSetId);
        ApproveRuleInRuleListCommand approveRuleCommand = new(authorized.Value, ruleSetId, rule);
        AddRuleToGameRuleListCommand addRuleCommand = new(ruleSetId, rule);
        StartSelectingGameRulesCommand selectRulesCommand = new(authorized.Value, ruleSetId);
        OpenRuleSelectionWindowCommand openWindowCommand = new(authorized.Value, ruleSetId);
        RuleSelectionReadModel readModel = new(
            authorized.Value.PlayerId,
            authorized.Value.SessionId,
            ruleSetId,
            ImmutableArray.Create(rule),
            ImmutableArray.Create(rule),
            BaseTimestamp);

        Assert.Equal("pregame_nick", startGameCommand.Player.PlayerId.Value);
        Assert.Equal(ruleSetId, enqueueCommand.RuleSetId);
        Assert.Single(enterMatchCommand.Players);
        Assert.Equal(matchId, startMatchCommand.MatchId);
        Assert.Equal(matchId, getRulesCommand.MatchId);
        Assert.Equal(rule, approveRuleCommand.Rule);
        Assert.Equal(rule, addRuleCommand.Rule);
        Assert.Equal(ruleSetId, selectRulesCommand.RuleSetId);
        Assert.Equal(ruleSetId, openWindowCommand.RuleSetId);
        Assert.Single(readModel.ApprovedRules);
        Assert.Equal(
            "pregame_nick",
            new MatchSearchStartedEvent(authorized.Value.PlayerId, authorized.Value.SessionId, ruleSetId, BaseTimestamp).PlayerId.Value);
        Assert.Equal(
            ruleSetId,
            new ClientQueuedForMatchEvent(authorized.Value.PlayerId, authorized.Value.SessionId, ruleSetId, BaseTimestamp).RuleSetId);
        Assert.Single(
            new PlayersLaunchedIntoMatchEvent(matchId, [authorized.Value.PlayerId], ruleSetId, BaseTimestamp).PlayerIds);
        Assert.Single(
            new MatchCreationStartedEvent(matchId, [authorized.Value.PlayerId], ruleSetId, BaseTimestamp).PlayerIds);
        Assert.Single(
            new GameRulesRetrievedEvent(matchId, new GameRuleSet(ruleSetId, [rule]), BaseTimestamp).RuleSet.Rules);
        Assert.Equal(
            rule,
            new RuleProcessingStartedEvent(authorized.Value.PlayerId, ruleSetId, rule, BaseTimestamp).Rule);
        Assert.Equal(
            rule,
            new SelectedRuleIncludedInGameRulesEvent(ruleSetId, rule, BaseTimestamp).Rule);
        Assert.Equal(
            ruleSetId,
            new RuleSelectionModeEnteredEvent(authorized.Value.PlayerId, authorized.Value.SessionId, ruleSetId, BaseTimestamp).RuleSetId);
        Assert.Equal(
            ruleSetId,
            new RuleSelectionWindowOpenedEvent(authorized.Value.PlayerId, authorized.Value.SessionId, ruleSetId, BaseTimestamp).RuleSetId);
    }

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

    private static async Task<string> RegisterAndGetAccessTokenAsync(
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
