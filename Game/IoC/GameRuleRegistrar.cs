using System.Collections.Immutable;

namespace Game.IoC;

public sealed class GameRuleRegistrar
{
    public static ICommand Compile<T>(IEnumerable<Func<T, ICommand>> factories, T context) =>
        new global::Game.Commands.MacroCommand(factories.Select(create => create(context)).ToArray());

    public void RegisterRules(IReadOnlyDictionary<string, IReadOnlyList<string>> rules)
    {
        ArgumentNullException.ThrowIfNull(rules);

        var scope = Ioc.Resolve<object>("IoC.Scope.Current");
        RegisterFactories(rules.Select(rule =>
        {
            var commandKeys = rule.Value.ToImmutableArray();
            Func<object[], object> factory = arguments => CreateRule(scope, commandKeys, arguments);
            return (rule.Key, factory);
        }));
    }

    internal void RegisterSpecifications(IReadOnlyDictionary<string, string> specifications) =>
        RegisterFactories(specifications.Select(specification =>
        {
            var strategy = new CreateMacroCommandStrategy(specification.Value);
            Func<object[], object> factory = strategy.Resolve;
            return (specification.Key, factory);
        }));

    private static void RegisterFactories(IEnumerable<(string Key, Func<object[], object> Factory)> factories)
    {
        var registrations = factories.Select(registration =>
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(registration.Key);
            return registration;
        }).ToArray();

        Array.ForEach(registrations, item => Ioc.Resolve<ICommand>("IoC.Register", item.Key, item.Factory).Execute());
    }

    private static ICommand CreateRule(object scope, ImmutableArray<string> commandKeys, object[] arguments)
    {
        using var activeScope = ActivateScope(scope);
        var command = CreateMacroCommandStrategy.Create(commandKeys, arguments, Ioc.Resolve<ICommand>);
        return new ScopedRuleCommand(scope, command);
    }

    private static ScopeRestoration? ActivateScope(object scope)
    {
        var previousScope = Ioc.Resolve<object>("IoC.Scope.Current");
        if (ReferenceEquals(previousScope, scope))
        {
            return null;
        }

        var restore = Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", previousScope);
        try
        {
            Ioc.Resolve<ICommand>("IoC.Scope.Current.Set", scope).Execute();
            return new ScopeRestoration(restore);
        }
        catch
        {
            restore.Execute();
            throw;
        }
    }

    private sealed class ScopedRuleCommand(object scope, ICommand command) : ICommand
    {
        public void Execute()
        {
            using var activeScope = ActivateScope(scope);
            command.Execute();
        }
    }

    private sealed class ScopeRestoration(ICommand restore) : IDisposable
    {
        public void Dispose() => restore.Execute();
    }
}
