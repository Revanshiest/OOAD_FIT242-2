using Game.IoC;

namespace Game.Tests;

internal static class PropertyBagRegistrations
{
    public static void RegisterReadable(string propertyName) =>
        Register($"Properties.{propertyName}", arguments => GetTarget(arguments)[propertyName]);

    public static void RegisterWritable(string propertyName) =>
        Register($"Properties.{propertyName}.Set", arguments =>
            new SetPropertyCommand(GetTarget(arguments), propertyName, StrategyArguments.Get<object>(arguments, 1)));

    public static void Register(string key, Func<object[], object> factory) =>
        Ioc.Resolve<ICommand>("IoC.Register", key, factory).Execute();

    public static IDictionary<string, object> GetTarget(object[] arguments) =>
        StrategyArguments.Get<IDictionary<string, object>>(arguments, 0);

    private sealed class SetPropertyCommand(IDictionary<string, object> target, string name, object value) : ICommand
    {
        public void Execute() => target[name] = value;
    }
}
