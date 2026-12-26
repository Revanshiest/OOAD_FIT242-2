using GameServer.Auth.Pregame;
using GameServer.Combat;
using GameServer.Pregame;
using Moq;

namespace Game.Tests.Server.Pregame;

public sealed class RulePropagationTests
{
    [Fact]
    public async Task TickOperationReadsTheSettingsFrozenAtLaunch()
    {
        TaskCompletionSource<string?> received = new(TaskCreationOptions.RunContinuationsAsynchronously);
        var step = new Mock<ICommand>();
        var plan = CombatPlan.Duel() with
        {
            Steps = [frame =>
            {
                step.Setup(operation => operation.Execute()).Callback(() => received.TrySetResult(frame.ReadRule("ship-health")));
                return step.Object;
            }]
        };
        using PregameTestHarness harness = new(mode: MatchMode.Duel() with { Combat = plan });
        var player = PregameTestHarness.CreatePlayerContext("tester");
        GameRuleSetId id = new("classic-duel");
        Assert.True(harness.RuleCatalog.ReplaceSelection(player, id, [new("ship-health", "", "147")]).IsSuccess);
        var matchId = harness.MatchmakingPool.StartBotTrainingMatch(player, id)
            .Match(status => status.MatchId!.Value, failure => throw new InvalidOperationException(failure.Message));
        Assert.True(harness.RuleCatalog.ReplaceSelection(player, id, []).IsSuccess);
        Assert.True(harness.MatchRegistry.IsParticipant(matchId, player.PlayerId));
        Assert.Equal(1, harness.TickCoordinator.ExecuteSingleTick());
        Assert.Equal("147", await received.Task.WaitAsync(TimeSpan.FromSeconds(3)));
        step.Verify(operation => operation.Execute(), Times.Once);
    }
}
