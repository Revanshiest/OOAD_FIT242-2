namespace GameServer.Games;

public interface IReadOnlyGameItem
{
    IReadOnlyCollection<string> PropertyNames { get; }

    object GetProperty(string propertyName);
}
