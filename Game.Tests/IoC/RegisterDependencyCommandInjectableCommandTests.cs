using Game.Commands;
using Game.IoC;

namespace Game.Tests;

public class RegisterDependencyCommandInjectableCommandTests : IDisposable
{
    private readonly IoCTestScope _scope = IoCTestScope.Initialize();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void Execute_RegistersDependency_ResolvesAsAllRequiredTypes()
    {
        new RegisterDependencyCommandInjectableCommand().Execute();

        var asCommand = Ioc.Resolve<ICommand>("Commands.CommandInjectable");
        var asInjectable = Ioc.Resolve<ICommandInjectable>("Commands.CommandInjectable");
        var asConcrete = Ioc.Resolve<CommandInjectableCommand>("Commands.CommandInjectable");

        Assert.IsType<CommandInjectableCommand>(asCommand);
        Assert.IsType<CommandInjectableCommand>(asInjectable);
        Assert.IsType<CommandInjectableCommand>(asConcrete);
    }
}
