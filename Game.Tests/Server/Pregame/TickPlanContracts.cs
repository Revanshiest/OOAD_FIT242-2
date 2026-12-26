using GameServer.Auth.Pregame;
using GameServer.Combat;
using GameServer.Games;
using GameServer.Pregame;
using Moq;

namespace Game.Tests.Server.Pregame;

public sealed class TickPlanContracts
{
    [Fact]
    public void RegisteredOperationsRunInOrderBeforeResultIsDetermined()
    {
        Scope scope = new();
        MatchId id = MatchId.New();
        new InitializeMatchCommand(scope, new(id, new(1200, 800, 20, 16, 3, 15, 28, 20, 48, 5, 22, 8, 30, 20), [], [])).Execute();
        List<int> order = [];
        var first = new Mock<ICommand>();
        var next = new Mock<ICommand>();
        first.Setup(operation => operation.Execute()).Callback(() => order.Add(1));
        next.Setup(operation => operation.Execute()).Callback(() => order.Add(2));
        var plan = CombatPlan.Duel() with
        {
            Steps = [_ => first.Object, _ => next.Object],
            Victory = frame =>
            {
                order.Add(3);
                return new MatchOutcome(["alpha", "bravo"], "result");
            }
        };
        MatchCompletionEvent? result = null;
        AdvanceMatchTickCommand command = new(scope, id, 30, 20, value => result = value, plan);

        command.Execute();
        command.Execute();

        Assert.Equal([1, 2, 3], order);
        Assert.NotNull(result);
        Assert.Equal(new[] { "alpha", "bravo" }, result.WinnerPlayerIds.ToArray());
        Assert.Null(result.WinnerPlayerId);
        Assert.Equal(1, result.FinalTick);
    }
}
