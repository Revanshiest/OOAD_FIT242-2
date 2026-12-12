namespace Game.IoC;

public sealed class CreateMacroCommandStrategy
{
    private readonly string commandSpecification;

    public CreateMacroCommandStrategy(string commandSpecification)
    {
        ArgumentNullException.ThrowIfNull(commandSpecification);

        this.commandSpecification = commandSpecification;
    }

    public ICommand Resolve(object[] arguments)
    {
        var commandNames = Ioc.Resolve<string[]>(commandSpecification);
        return Create(commandNames, arguments, Ioc.Resolve<ICommand>);
    }

    public static ICommand Create(
        IEnumerable<string> commandKeys,
        object[] arguments,
        Func<string, object[], ICommand> createCommand)
    {
        ArgumentNullException.ThrowIfNull(commandKeys);
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(createCommand);

        var commands = commandKeys.Select(key =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(key);
            return createCommand(key, arguments);
        }).ToArray();

        return createCommand(RegisterIoCDependencyMacroCommand.DependencyKey, [commands]);
    }
}
