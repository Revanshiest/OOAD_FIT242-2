namespace GameServer.Games.Pipeline;

using global::Game.Commands;

public sealed class CreateGameItemMacroCommand : MacroCommand
{
    public GameItemCreationSpecification Specification { get; }

    public IReadOnlyList<string> RuleSteps { get; }

    internal CreateGameItemMacroCommand(
        GameItemCreationSpecification specification,
        IReadOnlyList<string> ruleSteps,
        ICommand[] commands)
        : base(commands)
    {
        Specification = specification ?? throw new ArgumentNullException(nameof(specification));
        RuleSteps = ruleSteps;
    }
}
