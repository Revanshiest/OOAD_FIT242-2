using Game.IoC;
using Game.Commands;
using Moq;

namespace Game.Tests;

public class RegisterIoCDependencyRotateCommandTests : IDisposable
{
    private readonly IoCTestScope _scope = IoCTestScope.Initialize();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void Execute_Should_Throw_When_No_Arguments_Provided()
    {
        var registerCmd = new RegisterIoCDependencyRotateCommand();
        registerCmd.Execute();

        Assert.Throws<ArgumentException>(() =>
        {
            Ioc.Resolve<ICommand>("Commands.Rotate");
        });
    }

    [Fact]
    public void Execute_Should_Register_RotateCommand_Dependency()
    {
        var mockGameObject = new Mock<object>().Object;
        var mockRotatableObject = new Mock<IRotatable>().Object;
        Ioc.Resolve<ICommand>(
            "IoC.Register",
            "Adapters.IRotatable",
            (object[] _) => mockRotatableObject
        ).Execute();

        var registerCmd = new RegisterIoCDependencyRotateCommand();

        registerCmd.Execute();

        var resolvedCommand = Ioc.Resolve<ICommand>("Commands.Rotate", mockGameObject);

        Assert.NotNull(resolvedCommand);
        Assert.IsType<RotateCommand>(resolvedCommand);
    }
}
