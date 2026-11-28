using System.Linq.Expressions;
using Game.IoC;
using GameServer.Messaging;
using GameServer.Resharding;
using GameServer.Scaling;

namespace GameServer.Routing;

public sealed class PrimaryRouter : IRouter, IWorkerTopologyObserver
{
    private static readonly Func<IReshardingTable, string, int, int> RouteCacher = CompileRouteCacher();

    private readonly IReshardingTable _reshardingTable;
    private readonly List<IMessageQueueWriter<InboundMessage>?> _writersByThreadId;
    private readonly GeneratedRouterDispatcher _hashDispatcher;
    private readonly Func<int, string, int, RouteTarget> _dispatch;
    private readonly object _syncLock = new();

    public PrimaryRouter(IReshardingTable reshardingTable)
    {
        ArgumentNullException.ThrowIfNull(reshardingTable);
        _writersByThreadId = [];
        _reshardingTable = reshardingTable;
        _hashDispatcher = new GeneratedRouterDispatcher();
        _dispatch = _hashDispatcher.DispatchGame;
    }

    public PrimaryRouter(
        IReadOnlyList<IMessageQueueWriter<InboundMessage>> writersByThreadId,
        IReshardingTable reshardingTable)
    {
        ArgumentNullException.ThrowIfNull(writersByThreadId);
        ArgumentNullException.ThrowIfNull(reshardingTable);

        _ = writersByThreadId.Count > 0
            ? 0
            : throw new ArgumentException("At least one worker writer is required.", nameof(writersByThreadId));

        _writersByThreadId = writersByThreadId.Cast<IMessageQueueWriter<InboundMessage>?>().ToList();
        _reshardingTable = reshardingTable;
        _hashDispatcher = new GeneratedRouterDispatcher(writersByThreadId);
        _dispatch = (routingKey, _, overrideThreadId) => _hashDispatcher.Dispatch(routingKey, overrideThreadId);
    }

    public static PrimaryRouter Create(IReadOnlyList<IMessageQueueWriter<InboundMessage>> writersByThreadId, int threadCount)
    {
        try
        {
            return Ioc.Resolve<PrimaryRouter>(GameServer.IoC.RegisterIoCDependencyServerRouter.CreateRouterKey, writersByThreadId, threadCount);
        }
        catch
        {
            return new PrimaryRouter(writersByThreadId, new ReshardingTable(threadCount));
        }
    }

    public IReshardingTable ReshardingTable => _reshardingTable;

    public int WorkerCount => _hashDispatcher.WriterCount;

    void IWorkerTopologyObserver.WorkerRegistered(
        int threadId,
        IMessageQueueWriter<InboundMessage> writer,
        IReadOnlyCollection<string> gameIds)
    {
        lock (_syncLock)
        {
            RegisterWorker(threadId, writer);
            foreach (var gameId in gameIds)
            {
                _reshardingTable.GetOrAddRoute(gameId, threadId);
            }
        }
    }

    void IWorkerTopologyObserver.WorkerUnregistered(int threadId) => UnregisterWorker(threadId);

    public void RegisterWorker(int threadId, IMessageQueueWriter<InboundMessage> writer)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(threadId);
        ArgumentNullException.ThrowIfNull(writer);

        lock (_syncLock)
        {
            while (_writersByThreadId.Count <= threadId)
            {
                _writersByThreadId.Add(null);
            }

            _writersByThreadId[threadId] = writer;

            _reshardingTable.UpdateThreadCount(_writersByThreadId.Count);
            UpdateActiveWriters();
        }
    }

    public void UnregisterWorker(int threadId)
    {
        lock (_syncLock)
        {
            var isValidThread = threadId >= 0 && threadId < _writersByThreadId.Count;
            while (isValidThread)
            {
                _writersByThreadId[threadId] = null;

                UpdateActiveWriters();
                _reshardingTable.RemoveRoutesForThread(threadId);
                break;
            }
        }
    }

    private void UpdateActiveWriters()
    {
        var activeTargets = _writersByThreadId
            .Select((writer, threadId) => (writer, threadId))
            .Where(entry => entry.writer is not null)
            .Select(entry => new RouteTarget(entry.threadId, entry.writer!))
            .ToArray();
        _hashDispatcher.UpdateTargets(activeTargets);
    }

    public RouteTarget ResolveTarget(int routingKey, string gameId)
    {
        lock (_syncLock)
        {
            var overrideId = _reshardingTable.ResolveRoute(gameId) ?? -1;
            var target = _dispatch(routingKey, gameId, overrideId);
            var chosenThreadId = RouteCacher(_reshardingTable, gameId, target.ThreadId);
            return _dispatch(routingKey, gameId, chosenThreadId);
        }
    }

    private static Func<IReshardingTable, string, int, int> CompileRouteCacher()
    {
        var tableParam = Expression.Parameter(typeof(IReshardingTable), "table");
        var gameIdParam = Expression.Parameter(typeof(string), "gameId");
        var threadIdParam = Expression.Parameter(typeof(int), "threadId");

        var isNullOrWhiteSpaceMethod = typeof(string).GetMethod(
            nameof(string.IsNullOrWhiteSpace),
            [typeof(string)])!;
        var isInvalidId = Expression.Call(isNullOrWhiteSpaceMethod, gameIdParam);

        var setRouteMethod = typeof(IReshardingTable).GetMethod(
            nameof(IReshardingTable.GetOrAddRoute),
            [typeof(string), typeof(int)])!;
        var callSetRoute = Expression.Call(tableParam, setRouteMethod, gameIdParam, threadIdParam);

        var body = Expression.Condition(isInvalidId, threadIdParam, callSetRoute);
        return Expression.Lambda<Func<IReshardingTable, string, int, int>>(body, tableParam, gameIdParam, threadIdParam).Compile();
    }
}
