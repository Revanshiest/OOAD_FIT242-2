namespace GameServer.Messaging;

public interface IGameRateLimiter
{
    bool TryAdmit(string gameId, DateTimeOffset currentTime);
}
