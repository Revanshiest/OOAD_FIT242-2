using System.Collections.Concurrent;

namespace GameServer.Resharding;

public sealed class InMemorySnapshotStore : ISnapshotStore
{
    private readonly ConcurrentDictionary<string, GameSnapshot> _snapshotsByGameId = new();

    public int SavedSnapshotCount => _snapshotsByGameId.Count;

    public void Save(GameSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);

        _snapshotsByGameId[snapshot.GameId] = snapshot;
    }

    public IReadOnlyList<GameSnapshot> LoadAll()
    {
        return _snapshotsByGameId.Values.ToList();
    }
}
