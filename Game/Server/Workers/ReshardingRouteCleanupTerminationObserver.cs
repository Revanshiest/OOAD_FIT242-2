namespace GameServer.Workers;

using GameServer.Resharding;

public sealed class ReshardingRouteCleanupTerminationObserver : IGameTerminationObserver
{
    private readonly Action<string> _removeRoute;
    private readonly IReadOnlyDictionary<GameTerminationReason, Action<string>> _routeUpdates =
        new Dictionary<GameTerminationReason, Action<string>>
        {
            [GameTerminationReason.GameTransferred] = _ => { }
        };
    private readonly IGameTerminationObserver _innerObserver;

    public ReshardingRouteCleanupTerminationObserver(
        IReshardingTable reshardingTable,
        IGameTerminationObserver? innerObserver = null)
    {
        ArgumentNullException.ThrowIfNull(reshardingTable);

        _removeRoute = reshardingTable.RemoveRoute;
        _innerObserver = innerObserver ?? new NullGameTerminationObserver();
    }

    public void NotifyGameTerminated(string gameId, GameTerminationReason terminationReason)
    {
        var updateRoute = _routeUpdates.GetValueOrDefault(terminationReason, _removeRoute);
        updateRoute(gameId);
        _innerObserver.NotifyGameTerminated(gameId, terminationReason);
    }
}
