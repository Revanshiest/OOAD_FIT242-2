using GameServer.Auth.Domain;

namespace GameServer.Games.Pipeline;

public sealed class AssignGameItemOwnerCommand : ICommand
{
    private readonly IScope _scope;
    private readonly GameItemCreationSpecification _specification;

    public AssignGameItemOwnerCommand(IScope scope, GameItemCreationSpecification specification)
    {
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
        _specification = specification ?? throw new ArgumentNullException(nameof(specification));
    }

    public void Execute()
    {
        PlayerId normalizedOwner = PlayerId.Parse(
            _specification.OwnerPlayerId
            ?? throw new ArgumentException("Owner player identifier must be specified.", nameof(_specification)));

        IReadOnlyGameItem item = _scope.GetItem(_specification.ItemId);
        item.RequireMutable().SetProperty(GameItemProperty.Owner, normalizedOwner.Value);
    }
}
