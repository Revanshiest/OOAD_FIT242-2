using GameServer.Auth.Pregame;
using GameServer.Pregame;

namespace Game.Tests.Server.Pregame;

public sealed class MatchLaunchContracts
{
    private readonly GameRuleSetId _classic = new(DefaultRuleCatalog.ClassicDuelId);
    private readonly AuthenticatedPlayerContext _first = PregameTestHarness.CreatePlayerContext("alpha");
    private readonly AuthenticatedPlayerContext _second = PregameTestHarness.CreatePlayerContext("bravo");

    [Fact]
    public void UnavailableWorkerDoesNotDiscardQueuedPlayers()
    {
        using PregameTestHarness harness = new();
        harness.WorkerPool.StopAll();
        var pool = harness.MatchmakingPool;
        Assert.True(pool.StartSearch(new(_first, _classic)).IsSuccess);

        Assert.True(pool.StartSearch(new(_second, _classic)).IsFailure);
        Assert.Equal(2, pool.TotalQueuedPlayerCount);
        Assert.Equal(1, pool.GetStatus(_first).QueuePosition);
        Assert.Equal(2, pool.GetStatus(_second).QueuePosition);
        Assert.Empty(harness.MatchRegistry.GetActiveMatches());
    }

    [Fact]
    public async Task ConcurrentTrainingRequestsHaveOneConfirmedMatchWithShips()
    {
        using PregameTestHarness harness = new();
        var results = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => Task.Run(() =>
            harness.MatchmakingPool.StartBotTrainingMatch(_first, _classic))));
        Assert.Single(results, result => result.IsSuccess);
        var match = Assert.Single(harness.MatchRegistry.GetActiveMatches());
        var scope = harness.MatchCreationPort.TryGetMatchScope(match.MatchId);
        Assert.NotNull(scope);
        Assert.All(match.Participants, participant => Assert.True(scope.Contains(participant.ShipId)));
    }

    [Fact]
    public void FailedLobbyLaunchPreservesTheQueueAndInvitation()
    {
        using PregameTestHarness harness = new();
        var lobby = harness.LobbyService.CreateLobby(_first, _classic)
            .Match(value => value, failure => throw new InvalidOperationException(failure.Message));
        Assert.True(harness.MatchmakingPool.StartSearch(new(_second, _classic)).IsSuccess);
        harness.WorkerPool.StopAll();

        Assert.True(harness.LobbyService.JoinLobby(_second, lobby.InviteCode).IsFailure);
        Assert.Equal(1, harness.MatchmakingPool.GetStatus(_second).QueuePosition);
        Assert.Equal(PrivateLobbyStatus.Open, harness.LobbyService.GetLobby(lobby.InviteCode)
            .Match(value => value.Status, () => throw new InvalidOperationException()));
    }

    [Fact]
    public void PlayerCannotStartAnotherMatchDuringTraining()
    {
        using PregameTestHarness harness = new();
        var pool = harness.MatchmakingPool;
        Assert.True(pool.StartBotTrainingMatch(_first, _classic).IsSuccess);

        Assert.True(pool.StartBotTrainingMatch(_first, _classic).IsFailure);
        Assert.True(pool.StartSearch(new(_first, _classic)).IsFailure);
        Assert.Single(harness.MatchRegistry.GetActiveMatches());
    }
}
