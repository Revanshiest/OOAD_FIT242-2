namespace GameServer.Workers;

public sealed class NullGameTerminationObserver : IGameTerminationObserver
{
    public void NotifyGameTerminated(string gameId, GameTerminationReason terminationReason)
    {
    }
}
