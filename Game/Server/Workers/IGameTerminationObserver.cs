namespace GameServer.Workers;

public interface IGameTerminationObserver
{
    void NotifyGameTerminated(string gameId, GameTerminationReason terminationReason);
}
