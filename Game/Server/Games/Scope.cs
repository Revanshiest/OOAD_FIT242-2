namespace GameServer.Games;

public sealed class Scope : IScope
{
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, IReadOnlyGameItem> _itemsById = new();
    private readonly object? _iocScope;

    public Scope(object? iocScope = null)
    {
        if (iocScope is not null and not Dictionary<string, Func<object[], object>>)
        {
            throw new ArgumentException("IoC scope has an unsupported type.", nameof(iocScope));
        }

        _iocScope = iocScope ?? global::Game.IoC.OptionalIocDependency.Resolve<object>("IoC.Scope.Create");
    }

    public object? IocScope => _iocScope;

    public IReadOnlyCollection<string> ItemIds => _itemsById.Keys.ToArray();

    public IReadOnlyGameItem GetItem(string itemId)
    {
        global::Game.ArgumentValidation.RequireNonBlank(itemId, "Item ID cannot be null or whitespace.");

        return _itemsById.TryGetValue(itemId, out var item)
            ? item
            : throw new KeyNotFoundException($"Item with id '{itemId}' is not present in the scope.");
    }

    public void Register(string itemId, IReadOnlyGameItem item)
    {
        global::Game.ArgumentValidation.RequireNonBlank(itemId, "Item ID cannot be null or whitespace.");
        ArgumentNullException.ThrowIfNull(item);

        if (!_itemsById.TryAdd(itemId, item))
        {
            throw new InvalidOperationException($"Item with id '{itemId}' already exists in the scope.");
        }
    }

    public void Unregister(string itemId)
    {
        global::Game.ArgumentValidation.RequireNonBlank(itemId, "Item ID cannot be null or whitespace.");

        if (!_itemsById.TryRemove(itemId, out _))
        {
            throw new KeyNotFoundException($"Item with id '{itemId}' is not present in the scope.");
        }
    }

    public bool Contains(string itemId)
    {
        global::Game.ArgumentValidation.RequireNonBlank(itemId, "Item ID cannot be null or whitespace.");

        return _itemsById.ContainsKey(itemId);
    }
}
