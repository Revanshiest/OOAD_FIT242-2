namespace Game.IoC;

using Game.Commands;

public sealed class CreateMacroCommandStrategy
{
    private static readonly MacroCommandFactory<object[]> StepFactory = new(
        (name, arguments) => Ioc.Resolve<ICommand>(name, arguments));
    private readonly string _commandSpecification;

    public CreateMacroCommandStrategy(string commandSpecification)
    {
        ArgumentNullException.ThrowIfNull(commandSpecification);

        _commandSpecification = commandSpecification;
    }

    public ICommand Resolve(object[] arguments)
    {
        var commandNames = Ioc.Resolve<string[]>(_commandSpecification);
        var commands = StepFactory.ResolveSteps(commandNames, arguments);

        return Ioc.Resolve<ICommand>("Commands.Macro", new object[] { commands });
    }
}
