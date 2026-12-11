using System.Collections.Concurrent;

namespace GameServer.Resharding;

public interface ISnapshotCodec
{
    string Serialize(GameSnapshot snapshot);

    GameSnapshot Deserialize(string payload);
}
