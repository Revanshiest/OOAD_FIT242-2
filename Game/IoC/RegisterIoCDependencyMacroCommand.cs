using Game.Commands;

namespace Game.IoC;

public sealed class RegisterIoCDependencyMacroCommand : ICommand
{
    internal const string DependencyKey = "Commands.Macro";

    public void Execute()
    {
        Func<object[], object> strategy = args => new MacroCommand(StrategyArguments.Get<ICommand[]>(args, 0));

        Ioc.Resolve<ICommand>("IoC.Register", DependencyKey, strategy).Execute();
    }
}
