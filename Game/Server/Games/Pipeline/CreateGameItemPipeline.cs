namespace GameServer.Games.Pipeline;

using System.Collections.Frozen;
using global::Game.Commands;
using GameServer.Games.Rules;

public sealed class CreateGameItemPipeline(IScope scope, GameItemCreationSpecification specification)
{
    private sealed record StepContext(IScope Scope, GameItemCreationSpecification Specification);

    private static readonly FrozenDictionary<string, Func<StepContext, ICommand>> StepFactories =
        new Dictionary<string, Func<StepContext, ICommand>>
        {
            [GameRuleTemplates.CreateEmptyItem] = context => new CreateGameItemCommand(context.Scope, context.Specification),
            [GameRuleTemplates.AssignItemType] = context => new AssignGameItemTypeCommand(context.Scope, context.Specification),
            [GameRuleTemplates.SetItemPosition] = context => new SetGameItemPositionCommand(context.Scope, context.Specification),
            [GameRuleTemplates.SetItemVelocity] = context => new SetGameItemVelocityCommand(context.Scope, context.Specification)
        }.ToFrozenDictionary(StringComparer.Ordinal);

    private static readonly MacroCommandFactory<StepContext> Factory = new(
        (name, context) => StepFactories.TryGetValue(name, out var factory)
            ? factory(context)
            : throw new ArgumentException($"Unknown item creation step '{name}'.", "orderedStepNames"));

    public CreateGameItemMacroCommand Build() => Build(GameRuleTemplates.CreateItem);

    public CreateGameItemMacroCommand Build(IEnumerable<string> orderedStepNames)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(specification);
        ArgumentNullException.ThrowIfNull(orderedStepNames);

        var steps = Array.AsReadOnly(orderedStepNames.ToArray());
        if (steps.Count == 0 || steps[0] != GameRuleTemplates.CreateEmptyItem
            || steps.Distinct(StringComparer.Ordinal).Count() != steps.Count)
        {
            throw new ArgumentException("An item creation rule must start by creating the item and may use each step once.", nameof(orderedStepNames));
        }

        var commands = Factory.ResolveSteps(steps, new StepContext(scope, specification));
        return new CreateGameItemMacroCommand(specification, steps, commands);
    }
}
