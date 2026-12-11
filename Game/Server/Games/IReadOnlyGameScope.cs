namespace GameServer.Games;

public interface IReadOnlyGameScope
{
    IReadOnlyGameItem GetItem(string itemId);

    bool Contains(string itemId);

    IReadOnlyCollection<string> ItemIds { get; }
}
