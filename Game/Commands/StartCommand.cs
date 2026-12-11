namespace Game.Commands;

public sealed class StartCommand : ICommand
{
    private readonly IDictionary<string, object> _gameObject;
    private readonly string _commandType;

    public StartCommand(IDictionary<string, object> gameObject, string commandType)
    {
        ArgumentNullException.ThrowIfNull(gameObject);
        ArgumentException.ThrowIfNullOrWhiteSpace(commandType);
        _gameObject = gameObject;
        _commandType = commandType;
    }

    public void Execute()
    {
        var baseCommand = Ioc.Resolve<ICommand>($"Commands.{_commandType}", _gameObject);
        var commandInjectable = Ioc.Resolve<IRepeatableCommand>("Commands.CommandInjectable");
        var messageReceiver = Ioc.Resolve<IMessageReceiver>("Game.CommandsReceiver");
        var initialSendCommand = new SendCommand(commandInjectable, messageReceiver);
        var repeatableCommand = Ioc.Resolve<ICommand>($"Macro.{_commandType}", baseCommand, initialSendCommand);

        commandInjectable.Inject(repeatableCommand);
        var key = RepeatableCommandKey.For(_commandType);
        var rollback = PrepareRollback(key);
        _gameObject[key] = commandInjectable;
        try
        {
            new SendCommand(repeatableCommand, messageReceiver).Execute();
        }
        catch
        {
            if (_gameObject.TryGetValue(key, out var registered) && ReferenceEquals(registered, commandInjectable))
            {
                rollback();
            }

            throw;
        }
    }

    private Action PrepareRollback(string key)
    {
        if (!_gameObject.TryGetValue(key, out var previousCommand))
        {
            return () => _gameObject.Remove(key);
        }

        ArgumentNullException.ThrowIfNull(previousCommand);
        return () => _gameObject[key] = previousCommand;
    }
}
