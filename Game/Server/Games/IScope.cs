namespace GameServer.Games;

public interface IScope : IReadOnlyGameScope
{
    void Register(string itemId, IReadOnlyGameItem item);

    void Unregister(string itemId);

    object? IocScope { get; }
}
