using System.Collections.Concurrent;

namespace GameServer.Resharding;

public interface ISnapshotStore
{
    void Save(GameSnapshot snapshot);

    int SavedSnapshotCount { get; }

    IReadOnlyList<GameSnapshot> LoadAll();
}
