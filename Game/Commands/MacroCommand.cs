namespace Game.Commands;

public class MacroCommand : ICommand
{
    private readonly ICommand[] _commands;

    public MacroCommand(ICommand[] commands)
    {
        ArgumentNullException.ThrowIfNull(commands);
        _commands = [.. commands];
    }

    public virtual void Execute()
    {
        Array.ForEach(_commands, command => command.Execute());
    }
}
