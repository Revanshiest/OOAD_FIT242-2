namespace GameServer.Games.Pipeline;

using global::Game.Commands;
using GameServer.Games;

public sealed class CreateGameItemMacroCommand : MacroCommand
{
    private readonly IScope _scope;

    public GameItemCreationSpecification Specification { get; }

    public CreateGameItemMacroCommand(IScope scope, GameItemCreationSpecification specification)
        : base(
        [
            new CreateGameItemCommand(scope, specification),
            new AssignGameItemTypeCommand(scope, specification),
            new SetGameItemPositionCommand(scope, specification),
            new SetGameItemVelocityCommand(scope, specification)
        ])
    {
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
        Specification = specification ?? throw new ArgumentNullException(nameof(specification));
    }

    public override void Execute()
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(Specification.ItemId);
        ArgumentException.ThrowIfNullOrWhiteSpace(Specification.DomainType);
        ArgumentNullException.ThrowIfNull(Specification.Position);
        ArgumentNullException.ThrowIfNull(Specification.Speed);

        var itemAlreadyExists = _scope.Contains(Specification.ItemId);
        try
        {
            base.Execute();
        }
        catch
        {
            if (!itemAlreadyExists && _scope.Contains(Specification.ItemId))
            {
                _scope.Unregister(Specification.ItemId);
            }
            throw;
        }
    }
}
