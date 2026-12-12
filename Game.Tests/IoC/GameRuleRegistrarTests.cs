using Game.IoC;

namespace Game.Tests;

public sealed class GameRuleRegistrarTests
{
    private const string RuleKey = "Rules.Action";
    private const string ModeKey = "Game.Mode";

    [Fact]
    public void RegisterRules_CapturesTheConfiguredSequence()
    {
        using var scope = IoCTestScope.Initialize();
        new RegisterIoCDependencyMacroCommand().Execute();

        var recordedSteps = new List<string>();
        PropertyBagRegistrations.Register("Steps.Original", _ => new CallbackCommand(() => recordedSteps.Add("Original")));
        string[] commandKeys = ["Steps.Original"];
        new GameRuleRegistrar().RegisterRules(new Dictionary<string, IReadOnlyList<string>> { [RuleKey] = commandKeys });
        commandKeys[0] = "Steps.Unknown";

        Ioc.Resolve<ICommand>(RuleKey).Execute();

        Assert.Equal(new[] { "Original" }, recordedSteps);
    }

    [Fact]
    public void Execute_UsesTheOriginatingRuleScopeAndRestoresTheCaller()
    {
        using var parentScope = IoCTestScope.Initialize();
        new RegisterIoCDependencyMacroCommand().Execute();
        var recordedSteps = new List<string>();

        ICommand firstRule;
        using (IoCTestScope.Initialize())
        {
            ConfigureRule("First", "Steps.First", recordedSteps);
            firstRule = Ioc.Resolve<ICommand>(RuleKey);
        }

        using var secondScope = IoCTestScope.Initialize();
        ConfigureRule("Second", "Steps.Second", recordedSteps);
        var secondRule = Ioc.Resolve<ICommand>(RuleKey);

        firstRule.Execute();
        secondRule.Execute();

        Assert.Equal(new[] { "First", "Second" }, recordedSteps);
        Assert.Equal("Second", Ioc.Resolve<string>(ModeKey));
    }

    [Fact]
    public void Execute_RestoresTheCallerWhenAnElementThrows()
    {
        using var callerScope = IoCTestScope.Initialize();
        new RegisterIoCDependencyMacroCommand().Execute();
        var previousScope = Ioc.Resolve<object>("IoC.Scope.Current");

        ICommand failingRule;
        using (IoCTestScope.Initialize())
        {
            PropertyBagRegistrations.Register("Steps.Fail", _ => new CallbackCommand(
                () => throw new InvalidOperationException("Rule step failed.")));
            new GameRuleRegistrar().RegisterRules(new Dictionary<string, IReadOnlyList<string>> { [RuleKey] = ["Steps.Fail"] });
            failingRule = Ioc.Resolve<ICommand>(RuleKey);
        }

        Assert.Throws<InvalidOperationException>(failingRule.Execute);
        Assert.Same(previousScope, Ioc.Resolve<object>("IoC.Scope.Current"));
    }

    private static void ConfigureRule(string mode, string commandKey, List<string> recordedSteps)
    {
        PropertyBagRegistrations.Register(ModeKey, _ => mode);
        PropertyBagRegistrations.Register(commandKey, _ => new CallbackCommand(() => recordedSteps.Add(Ioc.Resolve<string>(ModeKey))));
        new GameRuleRegistrar().RegisterRules(new Dictionary<string, IReadOnlyList<string>> { [RuleKey] = [commandKey] });
    }

    private sealed class CallbackCommand(Action action) : ICommand
    {
        public void Execute() => action();
    }
}
