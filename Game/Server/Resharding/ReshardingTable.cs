using System.Collections.Concurrent;

namespace GameServer.Resharding;

public sealed class ReshardingTable : IReshardingTable
{
    private int _threadCount;
    private readonly ConcurrentDictionary<string, int> _threadIdByGameId = new();

    public ReshardingTable(int threadCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(threadCount, 1, nameof(threadCount));
        _threadCount = threadCount;
    }

    public int ThreadCount => Volatile.Read(ref _threadCount);

    public void UpdateThreadCount(int threadCount)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(threadCount, 1, nameof(threadCount));
        Interlocked.Exchange(ref _threadCount, threadCount);
    }

    public void SetRoute(string gameId, int threadId)
    {
        global::Game.ArgumentValidation.RequireNonBlank(gameId, "Game ID cannot be null or whitespace.");

        var currentThreadCount = Volatile.Read(ref _threadCount);
        ArgumentOutOfRangeException.ThrowIfNegative(threadId, nameof(threadId));
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(threadId, currentThreadCount, nameof(threadId));

        _threadIdByGameId[gameId] = threadId;
    }

    public void RemoveRoute(string gameId)
    {
        global::Game.ArgumentValidation.RequireNonBlank(gameId, "Game ID cannot be null or whitespace.");

        _threadIdByGameId.TryRemove(gameId, out _);
    }

    public int GetOrAddRoute(string gameId, int threadId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(gameId);
        ArgumentOutOfRangeException.ThrowIfNegative(threadId);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(threadId, ThreadCount);
        return _threadIdByGameId.GetOrAdd(gameId, threadId);
    }

    public void RemoveRoutesForThread(int threadId)
    {
        var routesToRemove = _threadIdByGameId
            .Where(pair => pair.Value == threadId)
            .ToList();

        foreach (var route in routesToRemove)
        {
            _threadIdByGameId.TryRemove(route);
        }
    }

    public int? ResolveRoute(string gameId)
    {
        return !string.IsNullOrWhiteSpace(gameId) && _threadIdByGameId.TryGetValue(gameId, out var threadId)
            ? threadId
            : null;
    }

    public IReadOnlyDictionary<string, int> Snapshot()
    {
        return _threadIdByGameId.ToDictionary(pair => pair.Key, pair => pair.Value);
    }
}
