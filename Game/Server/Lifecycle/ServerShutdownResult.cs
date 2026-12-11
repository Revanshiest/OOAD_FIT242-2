namespace GameServer.Lifecycle;

using GameServer.Endpoint;
using GameServer.Messaging;
using GameServer.Resharding;
using GameServer.Routing;
using GameServer.Scaling;

public sealed record ServerShutdownResult(bool CompletedGracefully, int SavedSnapshotCount);
