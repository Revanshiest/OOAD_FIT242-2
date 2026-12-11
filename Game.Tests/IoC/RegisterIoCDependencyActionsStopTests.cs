using Game.Commands;
using Game.IoC;

namespace Game.Tests;

public class RegisterIoCDependencyActionsStopTests : IDisposable
{
    private readonly IoCTestScope _scope = IoCTestScope.Initialize();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void Execute_RegistersActionsStop_ResolvesSuccessfully()
    {
        new RegisterIoCDependencyActionsStop().Execute();
        var gameObject = new Dictionary<string, object>();
        var injectable = new CommandInjectableCommand();
        gameObject["repeatableMove"] = injectable;
        var order = new Dictionary<string, object>
        {
            ["GameObject"] = gameObject,
            ["CmdType"] = "Move"
        };

        var actionStop = Ioc.Resolve<ICommand>("Actions.Stop", order);

        Assert.NotNull(actionStop);
        Assert.IsType<StopCommand>(actionStop);
        actionStop.Execute();

        var exception = Record.Exception(() => injectable.Execute());
        Assert.Null(exception);
    }
}
