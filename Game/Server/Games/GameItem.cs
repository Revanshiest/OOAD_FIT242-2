namespace GameServer.Games;

public sealed class GameItem : IGameItem
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, object> _properties = new();

    public IReadOnlyCollection<string> PropertyNames => _properties.Keys.ToArray();

    public object GetProperty(string propertyName)
    {
        global::Game.ArgumentValidation.RequireNonBlank(propertyName, "Property name cannot be null or whitespace.");

        return _properties.TryGetValue(propertyName, out var propertyValue)
            ? propertyValue
            : throw new KeyNotFoundException($"Property '{propertyName}' is not present on the game item.");
    }

    public void SetProperty(string propertyName, object propertyValue)
    {
        global::Game.ArgumentValidation.RequireNonBlank(propertyName, "Property name cannot be null or whitespace.");
        ArgumentNullException.ThrowIfNull(propertyValue);

        _properties[propertyName] = propertyValue;
    }
}
