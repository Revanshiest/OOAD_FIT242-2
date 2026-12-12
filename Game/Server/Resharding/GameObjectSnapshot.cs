using System.Collections.Concurrent;

namespace GameServer.Resharding;

public sealed record GameObjectSnapshot(string ItemId, string SerializedProperties);
