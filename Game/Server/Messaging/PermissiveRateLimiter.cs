namespace GameServer.Messaging;

public sealed class PermissiveRateLimiter : IGameRateLimiter
{
    public bool TryAdmit(string gameId, DateTimeOffset currentTime)
    {
        return true;
    }
}
