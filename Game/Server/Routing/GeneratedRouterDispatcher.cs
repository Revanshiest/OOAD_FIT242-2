using System.Linq.Expressions;
using GameServer.Messaging;

namespace GameServer.Routing;

public sealed record RouteTarget(int ThreadId, INonBlockingMessageWriter<InboundMessage> Writer);

public sealed class GeneratedRouterDispatcher
{
    private volatile DispatchState _state;

    internal GeneratedRouterDispatcher()
    {
        _state = EmptyState();
    }

    public GeneratedRouterDispatcher(IReadOnlyList<INonBlockingMessageWriter<InboundMessage>> targetWriters)
    {
        ArgumentNullException.ThrowIfNull(targetWriters);

        _ = targetWriters.Count > 0
            ? 0
            : throw new ArgumentException("At least one target writer is required.", nameof(targetWriters));

        _state = CreateDispatchState(targetWriters);
    }

    public int WriterCount => _state.Targets.Length;

    public RouteTarget Dispatch(int routingKey)
    {
        return _state.CompiledDispatch(routingKey);
    }

    public RouteTarget Dispatch(int routingKey, int overrideThreadId)
    {
        return _state.CompiledRouteDispatch(routingKey, overrideThreadId);
    }

    internal RouteTarget DispatchGame(int routingKey, string gameId, int overrideThreadId)
    {
        var state = _state;
        return state.TargetsById.GetValueOrDefault(overrideThreadId)
            ?? (string.IsNullOrWhiteSpace(gameId) ? state.CompiledDispatch(routingKey) : RendezvousWorkerPlacement.Select(gameId, state.Targets));
    }

    public void UpdateWriters(IReadOnlyList<INonBlockingMessageWriter<InboundMessage>> targetWriters)
    {
        ArgumentNullException.ThrowIfNull(targetWriters);

        _ = targetWriters.Count > 0
            ? 0
            : throw new ArgumentException("At least one target writer is required.", nameof(targetWriters));

        _state = CreateDispatchState(targetWriters);
    }

    public void UpdateTargets(IReadOnlyList<RouteTarget> targets)
    {
        ArgumentNullException.ThrowIfNull(targets);
        var targetArray = targets.ToArray();
        if (targetArray.Length == 0)
        {
            _state = EmptyState();
            return;
        }

        _state = CreateDispatchState(targetArray);
    }

    private static DispatchState EmptyState() => new([], new Dictionary<int, RouteTarget>(), _ => throw new NoWorkersAvailableException(),
        (_, _) => throw new NoWorkersAvailableException());

    private static DispatchState CreateDispatchState(IReadOnlyList<INonBlockingMessageWriter<InboundMessage>> targetWriters)
    {
        var targets = targetWriters.Select((writer, index) => new RouteTarget(index, writer)).ToArray();

        return CreateDispatchState(targets);
    }

    private static DispatchState CreateDispatchState(RouteTarget[] targets)
    {

        var compiledDispatch = CompileDispatchDelegate(targets);
        var targetsById = targets.ToDictionary(target => target.ThreadId);
        var compiledRouteDispatch = CompileRouteDispatchDelegate(targets, targetsById);
        return new DispatchState(targets, targetsById, compiledDispatch, compiledRouteDispatch);
    }

    private static Func<int, RouteTarget> CompileDispatchDelegate(
        RouteTarget[] targetTable)
    {
        var targetTableExpression = Expression.Constant(targetTable, typeof(RouteTarget[]));
        var routingKeyExpression = Expression.Parameter(typeof(int), "routingKey");
        var modulusConstantExpression = Expression.Constant(targetTable.Length, typeof(int));

        var moduloExpression = Expression.Modulo(routingKeyExpression, modulusConstantExpression);
        var offsetExpression = Expression.Add(moduloExpression, modulusConstantExpression);
        var positiveIndexExpression = Expression.Modulo(offsetExpression, modulusConstantExpression);

        var arrayAccessExpression = Expression.ArrayIndex(targetTableExpression, positiveIndexExpression);
        var lambdaExpression = Expression.Lambda<Func<int, RouteTarget>>(arrayAccessExpression, routingKeyExpression);

        return lambdaExpression.Compile();
    }

    private static Func<int, int, RouteTarget> CompileRouteDispatchDelegate(
        RouteTarget[] targetTable,
        Dictionary<int, RouteTarget> targetsById)
    {
        var targetTableExpression = Expression.Constant(targetTable, typeof(RouteTarget[]));
        var targetsByIdExpression = Expression.Constant(targetsById);
        var routingKeyExpression = Expression.Parameter(typeof(int), "routingKey");
        var overrideThreadIdExpression = Expression.Parameter(typeof(int), "overrideThreadId");
        var modulusConstantExpression = Expression.Constant(targetTable.Length, typeof(int));

        var moduloExpression = Expression.Modulo(routingKeyExpression, modulusConstantExpression);
        var offsetExpression = Expression.Add(moduloExpression, modulusConstantExpression);
        var positiveIndexExpression = Expression.Modulo(offsetExpression, modulusConstantExpression);

        var hashTargetAccess = Expression.ArrayIndex(targetTableExpression, positiveIndexExpression);
        var overrideTarget = Expression.Variable(typeof(RouteTarget), "overrideTarget");
        var isOverrideValid = Expression.Call(targetsByIdExpression,
            typeof(Dictionary<int, RouteTarget>).GetMethod(nameof(Dictionary<int, RouteTarget>.TryGetValue))!,
            overrideThreadIdExpression, overrideTarget);

        var resolvedTargetExpression = Expression.Block([overrideTarget], Expression.Condition(
            isOverrideValid,
            overrideTarget,
            hashTargetAccess
        ));

        var lambdaExpression = Expression.Lambda<Func<int, int, RouteTarget>>(
            resolvedTargetExpression,
            routingKeyExpression,
            overrideThreadIdExpression);

        return lambdaExpression.Compile();
    }

    private sealed record DispatchState(
        RouteTarget[] Targets,
        IReadOnlyDictionary<int, RouteTarget> TargetsById,
        Func<int, RouteTarget> CompiledDispatch,
        Func<int, int, RouteTarget> CompiledRouteDispatch);
}
