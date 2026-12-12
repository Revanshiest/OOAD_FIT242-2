namespace GameServer.Messaging;

public interface IGameRecipient
{
    string GameId { get; }

    bool RouteMessage(InboundMessage message, Func<bool> deliverLocally) => deliverLocally();
}
