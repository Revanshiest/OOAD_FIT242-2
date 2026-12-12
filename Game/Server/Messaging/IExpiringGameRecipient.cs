namespace GameServer.Messaging;

public interface IExpiringGameRecipient : IGameRecipient
{
    bool HasExpired(DateTimeOffset currentTime);
}
