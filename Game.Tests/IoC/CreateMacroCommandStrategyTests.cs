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
}
