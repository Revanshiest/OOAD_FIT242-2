using GameServer.Auth.Domain;
using GameServer.Auth.Pregame;
using GameServer.Combat;
using GameServer.Games;
using GameServer.Games.Pipeline;
using GameServer.Pregame;

namespace Game.Tests.Server.Pregame;

public sealed class MatchmakingAndLobbyTests
{
    [Fact]
    public void StartSearch_PairsTwoPlayersWithSameRuleSetAndSpawnsOwnedShips()
    {
        using PregameTestHarness harness = new();
        AuthenticatedPlayerContext playerOne = PregameTestHarness.CreatePlayerContext("alpha_one");
        AuthenticatedPlayerContext playerTwo = PregameTestHarness.CreatePlayerContext("bravo_two");
        GameRuleSetId ruleSetId = new(DefaultRuleCatalog.ClassicDuelId);

        PregameResult<MatchmakingSearchStatus> firstResult =
            harness.MatchmakingPool.StartSearch(new OrderStartGameCommand(playerOne, ruleSetId));
        PregameResult<MatchmakingSearchStatus> secondResult =
            harness.MatchmakingPool.StartSearch(new OrderStartGameCommand(playerTwo, ruleSetId));

        Assert.True(firstResult.IsSuccess);
        Assert.Equal("Queued", firstResult.Match(status => status.State, _ => string.Empty));
        Assert.Equal(1, firstResult.Match(status => status.QueuePosition, _ => 0));

        Assert.True(secondResult.IsSuccess);
        MatchId? matchId = secondResult.Match(status => status.MatchId, _ => null);
        Assert.NotNull(matchId);
        Assert.False(secondResult.Match(status => status.IsBotMatch, _ => true));
        Assert.Equal(0, harness.MatchmakingPool.TotalQueuedPlayerCount);

        bool initialized = ConditionWaiter.WaitUntil(() =>
        {
            IReadOnlyGameScope? scope = harness.MatchCreationPort.TryGetMatchScope(matchId.Value);
            return scope is not null && scope.Contains("ship-1") && scope.Contains("ship-2");
        });

        Assert.True(initialized);
        IReadOnlyGameScope matchScope = harness.MatchCreationPort.TryGetMatchScope(matchId.Value)!;
        Assert.Equal(playerOne.PlayerId.Value, matchScope.GetItem("ship-1").GetProperty(GameItemProperty.Owner));
        Assert.Equal(playerTwo.PlayerId.Value, matchScope.GetItem("ship-2").GetProperty(GameItemProperty.Owner));
        Assert.True(matchScope.Contains(CombatItemProperties.MatchMetaItemId));
    }

    [Fact]
    public void StartSearch_DoesNotPairPlayersWithDifferentRuleSets()
    {
        using PregameTestHarness harness = new();
        AuthenticatedPlayerContext playerOne = PregameTestHarness.CreatePlayerContext("alpha_one");
        AuthenticatedPlayerContext playerTwo = PregameTestHarness.CreatePlayerContext("bravo_two");

        PregameResult<MatchmakingSearchStatus> firstResult = harness.MatchmakingPool.StartSearch(
            new OrderStartGameCommand(playerOne, new GameRuleSetId(DefaultRuleCatalog.ClassicDuelId)));
        PregameResult<MatchmakingSearchStatus> secondResult = harness.MatchmakingPool.StartSearch(
            new OrderStartGameCommand(playerTwo, new GameRuleSetId(DefaultRuleCatalog.RapidSkirmishId)));

        Assert.Equal("Queued", firstResult.Match(status => status.State, _ => string.Empty));
        Assert.Equal("Queued", secondResult.Match(status => status.State, _ => string.Empty));
        Assert.Equal(2, harness.MatchmakingPool.TotalQueuedPlayerCount);
    }

    [Fact]
    public void StartSearch_HandlesDuplicateCancelUnknownRuleSetAndActiveMatch()
    {
        using PregameTestHarness harness = new();
        AuthenticatedPlayerContext playerOne = PregameTestHarness.CreatePlayerContext("alpha_one");
        GameRuleSetId classic = new(DefaultRuleCatalog.ClassicDuelId);

        Assert.Equal(
            PregameErrorCode.RuleSetNotFound,
            harness.MatchmakingPool
                .StartSearch(new OrderStartGameCommand(playerOne, new GameRuleSetId("missing-preset")))
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));

        Assert.Equal(
            PregameErrorCode.PlayerNotQueued,
            harness.MatchmakingPool.CancelSearch(playerOne)
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));

        _ = harness.MatchmakingPool.StartSearch(new OrderStartGameCommand(playerOne, classic));
        Assert.Equal(
            PregameErrorCode.PlayerAlreadyQueued,
            harness.MatchmakingPool.StartSearch(new OrderStartGameCommand(playerOne, classic))
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));
        Assert.Throws<InvalidOperationException>(() =>
            harness.MatchmakingPool.Enqueue(new EnqueuePlayerInMatchmakingPoolCommand(playerOne, classic)));

        Assert.True(harness.MatchmakingPool.CancelSearch(playerOne).IsSuccess);
        Assert.Equal("Idle", harness.MatchmakingPool.GetStatus(playerOne).State);

        PregameResult<MatchmakingSearchStatus> botMatch =
            harness.MatchmakingPool.StartBotTrainingMatch(playerOne, classic);
        Assert.True(botMatch.IsSuccess);
        Assert.True(botMatch.Match(status => status.IsBotMatch, _ => false));

        Assert.Equal(
            PregameErrorCode.PlayerAlreadyInMatch,
            harness.MatchmakingPool.StartSearch(new OrderStartGameCommand(playerOne, classic))
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));
        Assert.Equal(
            PregameErrorCode.RuleSetNotFound,
            harness.MatchmakingPool.StartBotTrainingMatch(playerOne, new GameRuleSetId("missing-preset"))
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));
    }

    [Fact]
    public void ProcessBotFallbacks_LaunchesBotMatchOnlyAfterTimeout()
    {
        using PregameTestHarness harness = new();
        AuthenticatedPlayerContext playerOne = PregameTestHarness.CreatePlayerContext("solo_pilot");
        GameRuleSetId classic = new(DefaultRuleCatalog.ClassicDuelId);

        _ = harness.MatchmakingPool.StartSearch(new OrderStartGameCommand(playerOne, classic));
        harness.TimeProvider.Advance(TimeSpan.FromSeconds(10));
        Assert.False(harness.MatchmakingPool.GetStatus(playerOne).FallbackToBotEligible);
        Assert.Empty(harness.MatchmakingPool.ProcessBotFallbacks());

        harness.TimeProvider.Advance(TimeSpan.FromSeconds(10));
        Assert.True(harness.MatchmakingPool.GetStatus(playerOne).FallbackToBotEligible);
        var launched = harness.MatchmakingPool.ProcessBotFallbacks();
        Assert.Single(launched);
        Assert.True(launched[0].IncludesBot);
        Assert.Equal(0, harness.MatchmakingPool.TotalQueuedPlayerCount);
    }

    [Fact]
    public void PrivateLobbyService_CoversCreateJoinExpireCloseAndValidation()
    {
        using PregameTestHarness harness = new();
        AuthenticatedPlayerContext host = PregameTestHarness.CreatePlayerContext("host_player");
        AuthenticatedPlayerContext guest = PregameTestHarness.CreatePlayerContext("guest_player");
        AuthenticatedPlayerContext stranger = PregameTestHarness.CreatePlayerContext("stranger_one");
        GameRuleSetId classic = new(DefaultRuleCatalog.ClassicDuelId);

        Assert.Equal(
            PregameErrorCode.RuleSetNotFound,
            harness.LobbyService.CreateLobby(host, new GameRuleSetId("unknown"))
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));

        PrivateLobby lobby = harness.LobbyService.CreateLobby(host, classic)
            .Match(created => created, failure => throw new InvalidOperationException(failure.Message));
        Assert.Equal(6, lobby.InviteCode.Length);
        Assert.True(harness.LobbyService.GetLobby(lobby.InviteCode).IsSome);

        Assert.Equal(
            PregameErrorCode.InvalidInviteCode,
            harness.LobbyService.JoinLobby(guest, "AB")
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));
        Assert.Equal(
            PregameErrorCode.LobbyNotFound,
            harness.LobbyService.JoinLobby(guest, "ZZZZZZ")
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));
        Assert.Equal(
            PregameErrorCode.CannotJoinOwnLobby,
            harness.LobbyService.JoinLobby(host, lobby.InviteCode)
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));
        Assert.Equal(
            PregameErrorCode.NotLobbyOwner,
            harness.LobbyService.CloseLobby(stranger, lobby.InviteCode)
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));

        _ = harness.MatchmakingPool.StartSearch(new OrderStartGameCommand(host, classic));
        PregameResult<PrivateLobbyJoinResult> joinResult = harness.LobbyService
            .JoinLobby(guest, $"  {lobby.InviteCode.ToLowerInvariant()} ");
        Assert.True(joinResult.IsSuccess);
        Assert.Equal(0, harness.MatchmakingPool.TotalQueuedPlayerCount);
        Assert.Equal(
            PregameErrorCode.LobbyAlreadyMatched,
            harness.LobbyService.JoinLobby(stranger, lobby.InviteCode)
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));

        PrivateLobby lobbyToClose = harness.LobbyService.CreateLobby(host, classic)
            .Match(created => created, failure => throw new InvalidOperationException(failure.Message));
        Assert.True(harness.LobbyService.CloseLobby(host, lobbyToClose.InviteCode).IsSuccess);
        Assert.Equal(
            PregameErrorCode.LobbyClosed,
            harness.LobbyService.JoinLobby(guest, lobbyToClose.InviteCode)
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));

        PrivateLobby expiringLobby = harness.LobbyService.CreateLobby(host, classic)
            .Match(created => created, failure => throw new InvalidOperationException(failure.Message));
        harness.TimeProvider.Advance(harness.Configuration.PrivateLobbyTimeToLive + TimeSpan.FromSeconds(1));
        Assert.Equal(
            PregameErrorCode.LobbyExpired,
            harness.LobbyService.JoinLobby(guest, expiringLobby.InviteCode)
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));
        Assert.Equal(
            PregameErrorCode.LobbyExpired,
            harness.LobbyService.JoinLobby(guest, expiringLobby.InviteCode)
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));
    }

    [Fact]
    public void RuleCatalogAndPolicy_SupportSelectionApprovalReadModelAndPairEvaluation()
    {
        using PregameTestHarness harness = new();
        AuthenticatedPlayerContext player = PregameTestHarness.CreatePlayerContext("rule_captain");
        GameRuleSetId classic = new(DefaultRuleCatalog.ClassicDuelId);

        Assert.Equal(3, harness.RuleCatalog.GetPresets().Length);
        Assert.True(harness.RuleCatalog.GetReadModel(player, classic).IsSome);
        Assert.True(harness.RuleCatalog.GetReadModel(player, new GameRuleSetId("missing")).IsNone);

        PregameResult<RuleSelectionReadModel> selected =
            harness.RuleCatalog.SelectRuleSet(new StartSelectingGameRulesCommand(player, classic));
        Assert.True(selected.IsSuccess);
        Assert.Equal(
            PregameErrorCode.RuleSetNotFound,
            harness.RuleCatalog.SelectRuleSet(new StartSelectingGameRulesCommand(player, new GameRuleSetId("missing")))
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));

        GameRuleDefinition heavyTorpedoes = new(DefaultRuleCatalog.ProjectileDamageRuleId, "Heavy Torpedoes", "40");
        PregameResult<RuleSelectionReadModel> approved =
            harness.RuleCatalog.ApproveRuleForPlayer(new ApproveRuleInRuleListCommand(player, classic, heavyTorpedoes));
        Assert.True(approved.IsSuccess);
        Assert.Contains(
            approved.Match(model => model.ApprovedRules, _ => []),
            rule => rule.RuleId == DefaultRuleCatalog.ProjectileDamageRuleId && rule.Value == "40");
        Assert.Equal(40, DefaultRuleCatalog.ReadIntRule(harness.RuleCatalog.BuildRuleSetForPlayer(classic, player.PlayerId), DefaultRuleCatalog.ProjectileDamageRuleId, 0));

        Assert.Equal(
            PregameErrorCode.InvalidRule,
            harness.RuleCatalog.ApproveRuleForPlayer(new ApproveRuleInRuleListCommand(player, classic, new GameRuleDefinition("", "", "")))
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));

        Assert.True(harness.LaunchPolicy.Evaluate(classic, []).IsNone);
        Assert.True(harness.LaunchPolicy.Evaluate(classic, [player]).IsNone);
        Assert.True(harness.LaunchPolicy.Evaluate(classic, [player, player]).IsNone);
        Assert.True(harness.LaunchPolicy.Evaluate(classic, [player, PregameTestHarness.CreatePlayerContext("second_one")]).IsSome);
    }

    [Fact]
    public void PrivateLobbyRules_AreScopedToLobbyAndSupportRemoval()
    {
        using PregameTestHarness harness = new();
        AuthenticatedPlayerContext host = PregameTestHarness.CreatePlayerContext("lobby_host");
        AuthenticatedPlayerContext guest = PregameTestHarness.CreatePlayerContext("lobby_guest");
        AuthenticatedPlayerContext otherHost = PregameTestHarness.CreatePlayerContext("other_host");
        GameRuleSetId classic = new(DefaultRuleCatalog.ClassicDuelId);

        PrivateLobby firstLobby = harness.LobbyService.CreateLobby(host, classic)
            .Match(created => created, failure => throw new InvalidOperationException(failure.Message));
        PrivateLobby secondLobby = harness.LobbyService.CreateLobby(otherHost, classic)
            .Match(created => created, failure => throw new InvalidOperationException(failure.Message));

        GameRuleDefinition heavyTorpedoes = new(DefaultRuleCatalog.ProjectileDamageRuleId, "Heavy Torpedoes", "45");
        Assert.True(harness.LobbyService.ApproveLobbyRule(host, firstLobby.InviteCode, heavyTorpedoes).IsSuccess);
        Assert.Equal(
            PregameErrorCode.NotLobbyOwner,
            harness.LobbyService.ApproveLobbyRule(guest, firstLobby.InviteCode, heavyTorpedoes)
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));
        Assert.Equal(
            PregameErrorCode.NotLobbyOwner,
            harness.LobbyService.RemoveLobbyRule(guest, firstLobby.InviteCode, heavyTorpedoes.RuleId)
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));

        RuleSelectionReadModel secondLobbyModel = harness.LobbyService.GetLobbyRulesReadModel(otherHost, secondLobby.InviteCode)
            .Match(model => model, failure => throw new InvalidOperationException(failure.Message));
        Assert.Empty(secondLobbyModel.ApprovedRules);

        RuleSelectionReadModel otherPlayerPersonalModel = harness.RuleCatalog.GetReadModel(guest, classic)
            .GetValueOrDefault(null!);
        Assert.Empty(otherPlayerPersonalModel.ApprovedRules);

        GameRuleDefinition rapidReload = new(DefaultRuleCatalog.FireCooldownRuleId, "Rapid Reload", "2");
        Assert.True(harness.LobbyService.ApproveLobbyRule(host, firstLobby.InviteCode, rapidReload).IsSuccess);
        RuleSelectionReadModel afterRemove = harness.LobbyService.RemoveLobbyRule(host, firstLobby.InviteCode, heavyTorpedoes.RuleId)
            .Match(model => model, failure => throw new InvalidOperationException(failure.Message));
        Assert.DoesNotContain(afterRemove.ApprovedRules, rule => rule.RuleId == heavyTorpedoes.RuleId);
        Assert.Contains(afterRemove.ApprovedRules, rule => rule.RuleId == rapidReload.RuleId);

        MatchRecord launchedMatch = harness.LobbyService.JoinLobby(guest, firstLobby.InviteCode)
            .Match(result => Assert.IsType<MatchRecord>(result.Match), failure => throw new InvalidOperationException(failure.Message));
        Assert.Equal(2, DefaultRuleCatalog.ReadIntRule(launchedMatch.RuleSet, DefaultRuleCatalog.FireCooldownRuleId, 0));
        Assert.Equal(20, DefaultRuleCatalog.ReadIntRule(launchedMatch.RuleSet, DefaultRuleCatalog.ProjectileDamageRuleId, 0));

        Assert.Equal(
            PregameErrorCode.LobbyAlreadyMatched,
            harness.LobbyService.ApproveLobbyRule(host, firstLobby.InviteCode, heavyTorpedoes)
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));

        Assert.True(harness.RuleCatalog.ApproveRuleForPlayer(new ApproveRuleInRuleListCommand(otherHost, classic, heavyTorpedoes)).IsSuccess);
        RuleSelectionReadModel personalAfterRemove = harness.RuleCatalog
            .RemoveApprovedRuleForPlayer(otherHost, classic, heavyTorpedoes.RuleId)
            .Match(model => model, failure => throw new InvalidOperationException(failure.Message));
        Assert.Empty(personalAfterRemove.ApprovedRules);
        Assert.Equal(
            PregameErrorCode.InvalidRule,
            harness.RuleCatalog.RemoveApprovedRuleForPlayer(otherHost, classic, "")
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));
    }

    [Fact]
    public void MatchRegistryAndCreationPort_HandleNoWorkersAndCompletionLifecycle()
    {
        using PregameTestHarness harness = new();
        AuthenticatedPlayerContext playerOne = PregameTestHarness.CreatePlayerContext("one_pilot");
        AuthenticatedPlayerContext playerTwo = PregameTestHarness.CreatePlayerContext("two_pilot");
        GameRuleSetId classic = new(DefaultRuleCatalog.ClassicDuelId);

        var waiting = harness.MatchmakingPool
            .StartSearch(new OrderStartGameCommand(playerOne, classic))
            .Match(status => status, failure => throw new InvalidOperationException(failure.Message));
        Assert.Equal("Queued", waiting.State);
        Assert.Null(waiting.MatchId);
        Assert.Equal(1, harness.MatchmakingPool.TotalQueuedPlayerCount);
        Assert.Empty(harness.MatchRegistry.GetActiveMatches());

        MatchId activeMatchId = harness.MatchmakingPool
            .StartSearch(new OrderStartGameCommand(playerTwo, classic))
            .Match(status => status.MatchId!.Value, _ => throw new InvalidOperationException("Expected match."));

        Assert.True(harness.MatchRegistry.IsParticipant(activeMatchId, playerOne.PlayerId));
        Assert.False(harness.MatchRegistry.IsParticipant(activeMatchId, PlayerId.Parse("outsider")));
        Assert.Equal("ship-1", harness.MatchRegistry.GetParticipantShipId(activeMatchId, playerOne.PlayerId).GetValueOrDefault(string.Empty));
        harness.MatchRegistry.UpdateMatchTick(activeMatchId, 7);
        Assert.Equal(7, harness.MatchRegistry.TryGetMatch(activeMatchId).GetValueOrDefault(null!).CurrentTick);
        Assert.True(harness.MatchRegistry.FindLatestMatchForPlayer(playerOne.PlayerId).IsSome);

        _ = harness.MatchRegistry.CompleteMatch(activeMatchId, playerOne.PlayerId.Value, "ShipDestroyed", harness.TimeProvider.GetUtcNow());
        Assert.True(harness.MatchRegistry.FindActiveMatchForPlayer(playerOne.PlayerId).IsNone);
        Assert.True(harness.MatchRegistry.CompleteMatch(activeMatchId, "ignored", "ignored", harness.TimeProvider.GetUtcNow()).IsSome);
        Assert.Equal(playerOne.PlayerId.Value, harness.MatchRegistry.TryGetMatch(activeMatchId).GetValueOrDefault(null!).WinnerPlayerId);

        harness.WorkerPool.StopAll();
        Assert.Equal(
            PregameErrorCode.NoWorkersAvailable,
            harness.MatchCreationPort.CreateAndLaunchMatch(new EnterMatchCommand(MatchId.New(), [playerOne, playerTwo], classic), [])
                .Match(_ => PregameErrorCode.Unauthorized, failure => failure.ErrorCode));
    }
}
