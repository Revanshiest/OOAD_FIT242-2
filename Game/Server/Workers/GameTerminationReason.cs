namespace GameServer.Workers;

public enum GameTerminationReason
{
    WatchdogAwaitTimeout = 0,
    FloodQueueOverflow = 1,
    GameTransferred = 2
}
