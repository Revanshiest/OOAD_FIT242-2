namespace GameServer.Routing;

using GameServer.Messaging;

public sealed record MessageDispatchResult(int ThreadId, bool IsEnqueued);
