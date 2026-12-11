namespace GameServer.Games;

public interface IMutableGameItem : IReadOnlyGameItem
{
    void SetProperty(string propertyName, object propertyValue);
}
