using GameServer.Auth.Domain;

namespace GameServer.Games.Pipeline;

public sealed class AuthorizedGameItemCommand : ICommand
{
    private readonly IScope _scope;
    private readonly string _itemId;
    private readonly PlayerId _actorPlayerId;
    private readonly ICommand _innerCommand;

    public AuthorizedGameItemCommand(
        IScope scope,
        string itemId,
        PlayerId actorPlayerId,
        ICommand innerCommand)
    {
        _scope = scope ?? throw new ArgumentNullException(nameof(scope));
        _itemId = string.IsNullOrWhiteSpace(itemId)
            ? throw new ArgumentException("Item identifier must not be empty.", nameof(itemId))
            : itemId;
        _actorPlayerId = actorPlayerId;
        _innerCommand = innerCommand ?? throw new ArgumentNullException(nameof(innerCommand));
    }

    public string ItemId => _itemId;

    public PlayerId ActorPlayerId => _actorPlayerId;

    internal ICommand Action => _innerCommand;

    public void Execute()
    {
        IReadOnlyGameItem targetItem = _scope.GetItem(_itemId);
        GameItemOwnershipPolicy.EnsureCanControl(targetItem, _actorPlayerId);
        _innerCommand.Execute();
    }
}
