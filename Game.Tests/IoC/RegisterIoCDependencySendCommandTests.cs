using Game.IoC;
using Game.Commands;
using Moq;

namespace Game.Tests;

public class RegisterIoCDependencySendCommandTests : IDisposable
{
    private readonly IoCTestScope _scope = IoCTestScope.Initialize();

    public void Dispose() => _scope.Dispose();

    [Fact]
    public void Execute_Should_Register_SendCommand_Dependency()
    {
        var mockCommand = new Mock<ICommand>();
        var mockReceiver = new Mock<IMessageReceiver>();
        mockReceiver.Setup(r => r.CanAccept(It.IsAny<ICommand>())).Returns(true);

        var commandObject = mockCommand.Object;
        var receiverObject = mockReceiver.Object;

        var registerCmd = new RegisterIoCDependencySendCommand();

        registerCmd.Execute();

        var resolvedCommand = Ioc.Resolve<ICommand>(
            "Commands.Send",
            commandObject,
            receiverObject
        );

        Assert.NotNull(resolvedCommand);
        Assert.IsType<SendCommand>(resolvedCommand);
    }
}
