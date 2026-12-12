using Game.IoC;
using Moq;

namespace Game.Tests;

public class RegisterIoCDependencyActionsStartTests : IDisposable
{
    private readonly IoCTestScope _scope = IoCTestScope.Initialize();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void Execute_RegistersActionsStart_ResolvesSuccessfully()
    {
        new RegisterIoCDependencyActionsStart().Execute();
        var mockOrder = new Mock<IDictionary<string, object>>();

        var actionStart = Ioc.Resolve<ICommand>("Actions.Start", mockOrder.Object, "Move");

        Assert.NotNull(actionStart);
        Assert.IsAssignableFrom<ICommand>(actionStart);
    }
}
