namespace Game.Commands;

public class MacroCommand : ICommand
{
    private readonly IReadOnlyList<ICommand> _commands;

    public MacroCommand(ICommand[] commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        _commands = [.. commands];
    }

    public virtual void Execute()
    {
        foreach (var command in _commands)
        {
            command.Execute();
        }
    }
}
