namespace GameServer.Workers;

public sealed class CommandFailureDispatcher : ICommandFailureHandler
{
    private readonly object _sync = new();
    private readonly Dictionary<Type, Dictionary<Type, Action<ICommand, Exception>>> _handlers = new();

    public void Register<TCommand, TException>(Action<TCommand, TException> handler)
        where TCommand : ICommand
        where TException : Exception
    {
        ArgumentNullException.ThrowIfNull(handler);
        lock (_sync)
        {
            if (!_handlers.TryGetValue(typeof(TCommand), out var byException))
            {
                byException = new Dictionary<Type, Action<ICommand, Exception>>();
                _handlers.Add(typeof(TCommand), byException);
            }

            byException[typeof(TException)] = (command, exception) => handler((TCommand)command, (TException)exception);
        }
    }

    public void Handle(ICommand command, Exception exception)
    {
        ArgumentNullException.ThrowIfNull(command);
        ArgumentNullException.ThrowIfNull(exception);
        var handler = FindHandler(command.GetType(), exception.GetType());
        if (handler is null)
        {
            global::Game.OperationFailures.Record("command.execute", exception, command.GetType().FullName);
            return;
        }

        handler(command, exception);
    }

    private Action<ICommand, Exception>? FindHandler(Type commandType, Type exceptionType)
    {
        lock (_sync)
        {
            foreach (var registeredCommand in EnumerateCommandContracts(commandType))
            {
                if (!_handlers.TryGetValue(registeredCommand, out var byException))
                {
                    continue;
                }

                var match = EnumerateTypeHierarchy(exceptionType).FirstOrDefault(byException.ContainsKey);
                if (match is not null)
                {
                    return byException[match];
                }
            }

            return null;
        }
    }

    private static IEnumerable<Type> EnumerateCommandContracts(Type commandType) =>
        EnumerateTypeHierarchy(commandType)
            .Concat(commandType.GetInterfaces()
                .Where(type => type != typeof(ICommand) && typeof(ICommand).IsAssignableFrom(type))
                .OrderByDescending(type => type.GetInterfaces().Length)
                .ThenBy(type => type.FullName, StringComparer.Ordinal))
            .Append(typeof(ICommand));

    private static IEnumerable<Type> EnumerateTypeHierarchy(Type type)
    {
        Type? current = type;
        while (current is not null)
        {
            yield return current;
            current = current.BaseType;
        }
    }
}
