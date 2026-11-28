namespace Game.Commands;

public sealed class MacroCommandFactory<TContext>(Func<string, TContext, ICommand> resolveStep)
{
    private readonly Func<string, TContext, ICommand> _resolveStep = resolveStep ?? throw new ArgumentNullException(nameof(resolveStep));

    public MacroCommand Create(IEnumerable<string> orderedStepNames, TContext context)
    {
        return new MacroCommand(ResolveSteps(orderedStepNames, context));
    }

    internal ICommand[] ResolveSteps(IEnumerable<string> orderedStepNames, TContext context)
    {
        ArgumentNullException.ThrowIfNull(orderedStepNames);
        return orderedStepNames.Select(stepName => ResolveStep(stepName, context)).ToArray();
    }

    private ICommand ResolveStep(string stepName, TContext context)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(stepName);
        return _resolveStep(stepName, context);
    }
}
