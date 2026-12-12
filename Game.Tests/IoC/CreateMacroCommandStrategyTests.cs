using Game.Commands;
using Game.IoC;
using Moq;

namespace Game.Tests;

public class CreateMacroCommandStrategyTests : IDisposable
{
    private readonly IoCTestScope _scope = IoCTestScope.Initialize();

    public void Dispose() => _scope.Dispose();

    public CreateMacroCommandStrategyTests()
    {

        Ioc.Resolve<ICommand>("IoC.Register", "Commands.Macro",
            (object[] args) => new MacroCommand((ICommand[])args[0])).Execute();
    }

    [Fact]
    public void TestSpecsMacroCommandBuildsAndExecutes()
    {
        var cmd1 = new Mock<ICommand>();
        var cmd2 = new Mock<ICommand>();
        var cmd3 = new Mock<ICommand>();

        Ioc.Resolve<ICommand>("IoC.Register", "Specs.Test",
            (object[] args) => new string[] { "A", "B" }).Execute();

        Ioc.Resolve<ICommand>("IoC.Register", "A",
            (object[] args) => cmd1.Object).Execute();
        Ioc.Resolve<ICommand>("IoC.Register", "B",
            (object[] args) => cmd2.Object).Execute();
        Ioc.Resolve<ICommand>("IoC.Register", "C",
            (object[] args) => cmd3.Object).Execute();

        var macro = new CreateMacroCommandStrategy("Specs.Test").Resolve(Array.Empty<object>());
        macro.Execute();

        cmd1.Verify(c => c.Execute(), Times.Once);
        cmd2.Verify(c => c.Execute(), Times.Once);
        cmd3.Verify(c => c.Execute(), Times.Never);
    }

    [Fact]
    public void Resolve_Should_ThrowException_When_SpecificationNotFound()
    {
        var strategy = new CreateMacroCommandStrategy("NonExistent");

        Assert.Throws<Exception>(() => strategy.Resolve(Array.Empty<object>()));
    }

    [Fact]
    public void OneOfCommandsIsNotResolved()
    {
        Ioc.Resolve<ICommand>("IoC.Register", "Specs.Test",
            (object[] args) => new[] { "A", "B" }).Execute();

        Ioc.Resolve<ICommand>("IoC.Register", "A",
            (object[] args) => new Mock<ICommand>().Object).Execute();

        var strategy = new CreateMacroCommandStrategy("Test");

        Assert.Throws<Exception>(() => strategy.Resolve(Array.Empty<object>()));
    }

    [Fact]
    public void Create_ExecutesCommandsInDeclarationOrderWithTheSuppliedArguments()
    {
        object[] arguments = ["ship-1", 4];
        var executionOrder = new List<string>();
        var receivedArguments = new List<object[]>();
        var first = new Mock<ICommand>();
        first.Setup(command => command.Execute()).Callback(() => executionOrder.Add("First"));
        var second = new Mock<ICommand>();
        second.Setup(command => command.Execute()).Callback(() => executionOrder.Add("Second"));
        PropertyBagRegistrations.Register("Steps.First", received =>
        {
            receivedArguments.Add(received);
            return first.Object;
        });
        PropertyBagRegistrations.Register("Steps.Second", received =>
        {
            receivedArguments.Add(received);
            return second.Object;
        });

        var macro = CreateMacroCommandStrategy.Create(["Steps.First", "Steps.Second"], arguments, Ioc.Resolve<ICommand>);
        Assert.Empty(executionOrder);
        macro.Execute();

        Assert.Equal(new[] { "First", "Second" }, executionOrder);
        Assert.Equal(2, receivedArguments.Count);
        Assert.All(receivedArguments, received => Assert.Equal(arguments, received));
    }

    [Fact]
    public void Create_RejectsUnknownKeyBeforeExecutingAnyStep()
    {
        var registeredStep = new Mock<ICommand>(MockBehavior.Strict);
        PropertyBagRegistrations.Register("Steps.Registered", _ => registeredStep.Object);

        Assert.ThrowsAny<Exception>(() => CreateMacroCommandStrategy.Create(
            ["Steps.Registered", "Steps.Unknown"], [], Ioc.Resolve<ICommand>));

        registeredStep.Verify(command => command.Execute(), Times.Never);
    }

    [Fact]
    public void Create_WithEmptySequenceReturnsAnExecutableMacroCommand()
    {
        var command = CreateMacroCommandStrategy.Create([], [], Ioc.Resolve<ICommand>);

        var macro = Assert.IsType<MacroCommand>(command);
        macro.Execute();
    }
}
