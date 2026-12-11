namespace GameServer.Routing;

using GameServer.Messaging;

public interface IMessageRouter
{
    MessageDispatchResult TryDispatch(InboundMessage message);
}
