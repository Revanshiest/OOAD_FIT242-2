namespace GameServer.Games.Pipeline;

public sealed class AssignGameItemTypeCommand(IScope scope, GameItemCreationSpecification specification) : ICommand
{
    public void Execute()
    {
        scope.GetItem(specification.ItemId).RequireMutable().SetProperty(GameItemProperty.DomainType, specification.DomainType);
    }
}
