using System.Net;
using System.Text.Json;
using GameServer.Auth.Pregame;
using GameServer.Combat;
using GameServer.Endpoint;
using GameServer.Games;
using GameServer.IoC;
using GameServer.Pregame;

namespace Game.Tests.Server.Pregame;

public sealed class PregameHttpAndOwnershipTests
{
    [Theory]
    [InlineData("POST", "/matchmaking/join")]
    [InlineData("POST", "/matchmaking/training")]
    [InlineData("POST", "/matchmaking/cancel")]
    [InlineData("GET", "/matchmaking/status")]
    [InlineData("POST", "/lobbies/create")]
    [InlineData("POST", "/lobbies/join")]
    [InlineData("POST", "/lobbies/close")]
    [InlineData("GET", "/rules/presets")]
    [InlineData("POST", "/rules/select")]
    [InlineData("POST", "/rules/approve")]
    [InlineData("POST", "/rules/unapprove")]
    [InlineData("GET", "/rules/read-model")]
    [InlineData("GET", "/matches/00000000-0000-0000-0000-000000000001/snapshot")]
    [InlineData("POST", "/matches/00000000-0000-0000-0000-000000000001/forfeit")]
    [InlineData("GET", "/server/stats")]
    public async Task PregameRoutes_RejectUnauthenticatedRequestsWith401(string method, string path)
    {
        using PregameTestHarness harness = new();
        Assert.True(harness.PregameHttpHandler.CanHandle(path));

        AuthHttpResponse response = await harness.PregameHttpHandler.HandleAsync(
            new AuthHttpRequest(method, path, null, "{}"),
            CancellationToken.None);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PregameHttpRoutes_ExecuteFullMatchmakingLobbyRulesSnapshotAndStatsFlow()
    {
        using PregameTestHarness harness = new();
        var (playerOne, tokenOne) = await harness.RegisterAndAuthenticateAsync("pilot_one", "one@example.com");
        var (_, tokenTwo) = await harness.RegisterAndAuthenticateAsync("pilot_two", "two@example.com");
        var (_, tokenThree) = await harness.RegisterAndAuthenticateAsync("observer_three", "three@example.com");

        AuthHttpResponse presetsResponse = await SendAuthenticatedAsync(harness, "GET", "/rules/presets", tokenOne);
        Assert.Equal(HttpStatusCode.OK, presetsResponse.StatusCode);

        AuthHttpResponse selectResponse = await SendAuthenticatedAsync(
            harness, "POST", "/rules/select", tokenOne, """{"ruleSetId":"classic-duel"}""");
        Assert.Equal(HttpStatusCode.OK, selectResponse.StatusCode);

        AuthHttpResponse approveByIdResponse = await SendAuthenticatedAsync(
            harness, "POST", "/rules/approve", tokenOne, """{"ruleSetId":"classic-duel","ruleId":"projectile-damage"}""");
        Assert.Equal(HttpStatusCode.OK, approveByIdResponse.StatusCode);

        AuthHttpResponse approveByObjectResponse = await SendAuthenticatedAsync(
            harness,
            "POST",
            "/rules/approve",
            tokenOne,
            """{"ruleSetId":"classic-duel","rule":{"ruleId":"fire-cooldown","name":"Quick Fire","value":"3"}}""");
        Assert.Equal(HttpStatusCode.OK, approveByObjectResponse.StatusCode);

        AuthHttpResponse readModelResponse = await SendAuthenticatedAsync(
            harness, "GET", "/rules/read-model", tokenOne, "", "?ruleSetId=classic-duel");
        Assert.Equal(HttpStatusCode.OK, readModelResponse.StatusCode);

        AuthHttpResponse unapprovePersonalResponse = await SendAuthenticatedAsync(
            harness, "POST", "/rules/unapprove", tokenOne, """{"ruleSetId":"classic-duel","ruleId":"fire-cooldown"}""");
        Assert.Equal(HttpStatusCode.OK, unapprovePersonalResponse.StatusCode);

        AuthHttpResponse wrongMethodResponse = await SendAuthenticatedAsync(harness, "GET", "/matchmaking/join", tokenOne);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, wrongMethodResponse.StatusCode);

        AuthHttpResponse createLobbyResponse = await SendAuthenticatedAsync(
            harness, "POST", "/lobbies/create", tokenOne, """{"ruleSetId":"classic-duel"}""");
        Assert.Equal(HttpStatusCode.Created, createLobbyResponse.StatusCode);
        using JsonDocument lobbyDoc = JsonDocument.Parse(createLobbyResponse.JsonBody);
        string inviteCode = lobbyDoc.RootElement.GetProperty("inviteCode").GetString()!;

        AuthHttpResponse lobbyApproveResponse = await SendAuthenticatedAsync(
            harness,
            "POST",
            "/rules/approve",
            tokenOne,
            JsonSerializer.Serialize(new { ruleSetId = "classic-duel", inviteCode, ruleId = "fire-cooldown" }));
        Assert.Equal(HttpStatusCode.OK, lobbyApproveResponse.StatusCode);
        Assert.Contains("fire-cooldown", lobbyApproveResponse.JsonBody);

        AuthHttpResponse lobbyReadModelResponse = await SendAuthenticatedAsync(
            harness, "GET", "/rules/read-model", tokenTwo, "", $"?inviteCode={inviteCode}");
        Assert.Equal(HttpStatusCode.OK, lobbyReadModelResponse.StatusCode);
        Assert.Contains("fire-cooldown", lobbyReadModelResponse.JsonBody);

        AuthHttpResponse lobbyUnapproveResponse = await SendAuthenticatedAsync(
            harness,
            "POST",
            "/rules/unapprove",
            tokenOne,
            JsonSerializer.Serialize(new { ruleSetId = "classic-duel", inviteCode, ruleId = "fire-cooldown" }));
        Assert.Equal(HttpStatusCode.OK, lobbyUnapproveResponse.StatusCode);
        Assert.Contains("\"approvedRules\":[]", lobbyUnapproveResponse.JsonBody);

        AuthHttpResponse joinLobbyResponse = await SendAuthenticatedAsync(
            harness, "POST", "/lobbies/join", tokenTwo, JsonSerializer.Serialize(new { inviteCode }));
        Assert.Equal(HttpStatusCode.OK, joinLobbyResponse.StatusCode);
        using JsonDocument joinDoc = JsonDocument.Parse(joinLobbyResponse.JsonBody);
        string matchId = joinDoc.RootElement.GetProperty("matchId").GetString()!;

        bool ready = ConditionWaiter.WaitUntil(() =>
            harness.MatchCreationPort.TryGetMatchScope(new MatchId(Guid.Parse(matchId))) is not null);
        Assert.True(ready);

        AuthHttpResponse snapshotOwnerResponse = await SendAuthenticatedAsync(
            harness, "GET", $"/matches/{matchId}/snapshot", tokenOne);
        Assert.Equal(HttpStatusCode.OK, snapshotOwnerResponse.StatusCode);
        Assert.Contains("ship-1", snapshotOwnerResponse.JsonBody);
        Assert.Equal("no-store", snapshotOwnerResponse.Headers?["Cache-Control"]);

        AuthHttpResponse snapshotOutsiderResponse = await SendAuthenticatedAsync(
            harness, "GET", $"/matches/{matchId}/snapshot", tokenThree);
        Assert.Equal(HttpStatusCode.Forbidden, snapshotOutsiderResponse.StatusCode);

        AuthHttpResponse invalidSnapshotResponse = await SendAuthenticatedAsync(
            harness, "GET", "/matches/not-a-guid/snapshot", tokenOne);
        Assert.Equal(HttpStatusCode.NotFound, invalidSnapshotResponse.StatusCode);

        AuthHttpResponse statsResponse = await SendAuthenticatedAsync(harness, "GET", "/server/stats", tokenOne);
        Assert.Equal(HttpStatusCode.OK, statsResponse.StatusCode);
        Assert.Contains("workers", statsResponse.JsonBody);

        AuthHttpResponse forfeitOutsiderResponse = await SendAuthenticatedAsync(
            harness, "POST", $"/matches/{matchId}/forfeit", tokenThree);
        Assert.Equal(HttpStatusCode.Forbidden, forfeitOutsiderResponse.StatusCode);

        AuthHttpResponse forfeitOwnerResponse = await SendAuthenticatedAsync(
            harness, "POST", $"/matches/{matchId}/forfeit", tokenOne);
        Assert.Equal(HttpStatusCode.OK, forfeitOwnerResponse.StatusCode);

        AuthHttpResponse statusAfterResponse = await SendAuthenticatedAsync(harness, "GET", "/matchmaking/status", tokenOne);
        Assert.Equal(HttpStatusCode.OK, statusAfterResponse.StatusCode);

        AuthHttpResponse closeLobbyResponse = await SendAuthenticatedAsync(
            harness, "POST", "/lobbies/create", tokenThree, """{"ruleSetId":"rapid-skirmish"}""");
        using JsonDocument closeDoc = JsonDocument.Parse(closeLobbyResponse.JsonBody);
        string closeCode = closeDoc.RootElement.GetProperty("inviteCode").GetString()!;
        Assert.Equal(
            HttpStatusCode.OK,
            (await SendAuthenticatedAsync(harness, "POST", "/lobbies/close", tokenThree, JsonSerializer.Serialize(new { inviteCode = closeCode }))).StatusCode);

        AuthHttpResponse trainingResponse = await SendAuthenticatedAsync(
            harness, "POST", "/matchmaking/training", tokenThree, """{"ruleSetId":"classic-duel"}""");
        Assert.Equal(HttpStatusCode.OK, trainingResponse.StatusCode);
        Assert.Contains("\"isBotMatch\":true", trainingResponse.JsonBody);

        AuthHttpResponse joinQueueResponse = await SendAuthenticatedAsync(
            harness, "POST", "/matchmaking/join", tokenOne, """{"ruleSetId":"classic-duel"}""");
        Assert.True(joinQueueResponse.StatusCode is HttpStatusCode.OK or HttpStatusCode.Conflict);
        _ = await SendAuthenticatedAsync(harness, "POST", "/matchmaking/cancel", tokenOne);
    }

    [Fact]
    public async Task EndpointOwnershipAdmission_BlocksCommandsTargetingOpponentOrBotShip()
    {
        using PregameTestHarness harness = new();
        var (playerOne, tokenOne) = await harness.RegisterAndAuthenticateAsync("owner_alpha", "alpha@example.com");
        var (_, tokenTwo) = await harness.RegisterAndAuthenticateAsync("owner_bravo", "bravo@example.com");

        var waiting = harness.MatchmakingPool
            .StartSearch(new OrderStartGameCommand(playerOne, new GameRuleSetId(DefaultRuleCatalog.ClassicDuelId)))
            .Match(status => status, failure => throw new InvalidOperationException(failure.Message));
        Assert.Equal("Queued", waiting.State);
        Assert.Null(waiting.MatchId);
        Assert.Equal(1, harness.MatchmakingPool.TotalQueuedPlayerCount);
        Assert.Empty(harness.MatchRegistry.GetActiveMatches());
        AuthenticatedPlayerContext playerTwo = PregameTestHarness.CreatePlayerContext("owner_bravo");
        MatchId activeMatchId = harness.MatchmakingPool
            .StartSearch(new OrderStartGameCommand(playerTwo, new GameRuleSetId(DefaultRuleCatalog.ClassicDuelId)))
            .Match(status => status.MatchId!.Value, failure => throw new InvalidOperationException(failure.Message));

        bool spawned = ConditionWaiter.WaitUntil(() =>
        {
            IReadOnlyGameScope? scope = harness.MatchCreationPort.TryGetMatchScope(activeMatchId);
            return scope is not null && scope.Contains("ship-1") && scope.Contains("ship-2");
        });
        Assert.True(spawned);

        string ownRotate = JsonSerializer.Serialize(new
        {
            key = 0,
            id = activeMatchId.ToString(),
            token = tokenOne,
            command = CombatCommandNames.Rotate,
            args = new { itemId = "ship-1", deltaDegrees = 15 }
        });
        Assert.True(harness.Endpoint.Accept(ownRotate).Accepted);

        string enemyRotate = JsonSerializer.Serialize(new
        {
            key = 0,
            id = activeMatchId.ToString(),
            token = tokenOne,
            command = CombatCommandNames.Rotate,
            args = new { itemId = "ship-2", deltaDegrees = 15 }
        });
        Assert.Equal(EndpointRejectionReason.ForbiddenCommand, harness.Endpoint.Accept(enemyRotate).RejectionReason);

        string enemyFire = JsonSerializer.Serialize(new
        {
            key = 0,
            id = activeMatchId.ToString(),
            token = tokenOne,
            command = CombatCommandNames.Fire,
            args = new { itemId = "ship-2" }
        });
        Assert.Equal(EndpointRejectionReason.ForbiddenCommand, harness.Endpoint.Accept(enemyFire).RejectionReason);

        string spoofCreate = JsonSerializer.Serialize(new
        {
            key = 0,
            id = activeMatchId.ToString(),
            token = tokenOne,
            command = "CreateItem",
            args = new { itemId = "spoof-ship", type = "Ship", position = new[] { 10, 10 }, speed = new[] { 0, 0 }, owner = "owner_bravo" }
        });
        Assert.Equal(EndpointRejectionReason.ForbiddenCommand, harness.Endpoint.Accept(spoofCreate).RejectionReason);
        Assert.NotNull(tokenTwo);
    }

    [Fact]
    public async Task AllInterfacesBindingAcceptsRequestsThroughPublishedLoopbackAddress()
    {
        using PregameTestHarness harness = new();
        var port = TestPortAllocator.GetFreePort();
        using HttpListenerEndpointAdapter adapter =
            new(harness.Endpoint, port, harness.CompositeHttpHandler, IPAddress.Any.ToString());
        adapter.Start();

        using HttpClient client = new();
        using var response = await client.GetAsync($"http://127.0.0.1:{port}/");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("running", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public void HttpListenerAndIoCRegistration_SupportBindAddressValidationAndAllPregameKeys()
    {
        using PregameTestHarness harness = new();
        Assert.Throws<ArgumentException>(() =>
            new HttpListenerEndpointAdapter(harness.Endpoint, TestPortAllocator.GetFreePort(), harness.CompositeHttpHandler, "not-an-ip"));

        using HttpListenerEndpointAdapter localhostAdapter =
            new(harness.Endpoint, TestPortAllocator.GetFreePort(), harness.CompositeHttpHandler, "localhost");
        Assert.Equal("localhost", localhostAdapter.BindAddress);

        using IoCTestScope testScope = IoCTestScope.Initialize();
        new RegisterIoCDependencyPregame(
            harness.AuthModule.PregameEntryGateway,
            harness.WorkerPool,
            harness.PrimaryRouter,
            new GameServer.Workers.JsonServerCommandDeserializer(harness.TimeProvider),
            harness.Configuration,
            harness.EventBus,
            harness.TimeProvider).Execute();

        Assert.NotNull(Ioc.Resolve<MatchmakingPool>(RegisterIoCDependencyPregame.PoolKey));
        Assert.NotNull(Ioc.Resolve<PrivateLobbyService>(RegisterIoCDependencyPregame.PrivateLobbyServiceKey));
        Assert.NotNull(Ioc.Resolve<DefaultRuleCatalog>(RegisterIoCDependencyPregame.RuleCatalogKey));
        Assert.NotNull(Ioc.Resolve<IRuleApprovalPort>(RegisterIoCDependencyPregame.RuleApprovalPortKey));
        Assert.NotNull(Ioc.Resolve<IPregameRuleSelectionReadModelQuery>(RegisterIoCDependencyPregame.RuleReadModelQueryKey));
        Assert.NotNull(Ioc.Resolve<MatchRegistry>(RegisterIoCDependencyPregame.MatchRegistryKey));
        Assert.NotNull(Ioc.Resolve<WorkerMatchLauncher>(RegisterIoCDependencyPregame.MatchCreationPortKey));
        Assert.NotNull(Ioc.Resolve<MatchTickCoordinator>(RegisterIoCDependencyPregame.TickCoordinatorKey));
        Assert.NotNull(Ioc.Resolve<PregameHttpRouteHandler>(RegisterIoCDependencyPregame.HttpHandlerKey));
    }

    private static Task<AuthHttpResponse> SendAuthenticatedAsync(
        PregameTestHarness harness,
        string method,
        string path,
        string accessToken,
        string body = "{}",
        string? queryString = null) =>
        harness.CompositeHttpHandler.HandleAsync(
            new AuthHttpRequest(method, path, $"Bearer {accessToken}", body, queryString),
            CancellationToken.None);
}
