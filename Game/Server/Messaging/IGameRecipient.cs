namespace GameServer.Messaging;

public interface IGameRecipient
{
    string GameId { get; }

    bool TryDeliver(InboundMessage message);
}
