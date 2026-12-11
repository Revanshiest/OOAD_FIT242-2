using System.Linq.Expressions;
using GameServer.Messaging;

namespace GameServer.Routing;

public sealed record RouteTarget(int ThreadId, INonBlockingMessageWriter<InboundMessage> Writer);
