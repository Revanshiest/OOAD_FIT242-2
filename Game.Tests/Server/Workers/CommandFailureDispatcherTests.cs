using GameServer.Workers;

namespace Game.Tests.Server.Workers;

public sealed class CommandFailureDispatcherTests
{
    [Fact]
    public void Handle_PrefersSpecificCommandAndExceptionContracts()
    {
        var dispatcher = new CommandFailureDispatcher();
        var commands = new List<string>();
        dispatcher.Register<ICommand, Exception>((_, _) => commands.Add("fallback"));
        dispatcher.Register<ITestCommand, InvalidOperationException>((_, _) => commands.Add("contract"));
        dispatcher.Register<FailedCommand, Exception>((_, _) => commands.Add("command"));
        dispatcher.Register<FailedCommand, ArgumentException>((_, _) => commands.Add("argument"));

        dispatcher.Handle(new FailedCommand(), new ArgumentOutOfRangeException());
        dispatcher.Handle(new TestCommand(), new InvalidOperationException());
        dispatcher.Handle(new TestCommand(), new ApplicationException());

        Assert.Equal(["argument", "contract", "fallback"], commands);
    }

    [Fact]
    public void FailingHandlerDoesNotInterruptTheNextDispatch()
    {
        var dispatcher = new CommandFailureDispatcher();
        var handled = false;
        dispatcher.Register<ICommand, Exception>((_, _) => handled = true);
        dispatcher.Register<FailedCommand, Exception>((_, _) => throw new ApplicationException());
        dispatcher.Handle(new FailedCommand(), new Exception());
        dispatcher.Handle(new TestCommand(), new Exception());
        Assert.True(handled);
    }

    private interface ITestCommand : ICommand;

    private sealed class FailedCommand : ITestCommand
    {
        public void Execute() => throw new ArgumentOutOfRangeException();
    }

    private sealed class TestCommand : ITestCommand
    {
        public void Execute() => throw new InvalidOperationException();
    }
}
