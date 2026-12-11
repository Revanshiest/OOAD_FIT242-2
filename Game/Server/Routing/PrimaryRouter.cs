using global::Game.IoC;
using GameServer.Messaging;
using GameServer.Resharding;

namespace GameServer.Routing;

public sealed class PrimaryRouter : IRouter, IMessageRouter
{
    private readonly IReshardingTable _reshardingTable;
    private readonly List<IMessageQueueWriter<InboundMessage>?> _writersByThreadId;
    private readonly GeneratedRouterDispatcher _hashDispatcher;
    private readonly object _syncLock = new();

    public PrimaryRouter(
        IReadOnlyList<IMessageQueueWriter<InboundMessage>> writersByThreadId,
        IReshardingTable reshardingTable)
    {
        ArgumentNullException.ThrowIfNull(writersByThreadId);
        ArgumentNullException.ThrowIfNull(reshardingTable);

        if (writersByThreadId.Count == 0)
        {
            throw new ArgumentException("At least one worker writer is required.", nameof(writersByThreadId));
        }

        _writersByThreadId = writersByThreadId.Cast<IMessageQueueWriter<InboundMessage>?>().ToList();
        _reshardingTable = reshardingTable;
        _hashDispatcher = new GeneratedRouterDispatcher(writersByThreadId);
    }

    public static PrimaryRouter Create(IReadOnlyList<IMessageQueueWriter<InboundMessage>> writersByThreadId, int threadCount)
    {
        return OptionalIocDependency.Resolve<PrimaryRouter>(
            GameServer.IoC.RegisterIoCDependencyServerRouter.CreateRouterKey, writersByThreadId, threadCount)
            ?? new PrimaryRouter(writersByThreadId, new ReshardingTable(threadCount));
    }

    public IReshardingTable ReshardingTable => _reshardingTable;

    public int WorkerCount => _hashDispatcher.WriterCount;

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
            if (isValidThread)
            {
                _writersByThreadId[threadId] = null;

                UpdateActiveWriters();
                _reshardingTable.RemoveRoutesForThread(threadId);
            }
        }
    }

    private void UpdateActiveWriters()
    {
        var activeTargets = _writersByThreadId
            .Select((writer, threadId) => writer is null ? null : new RouteTarget(threadId, writer))
            .OfType<RouteTarget>()
            .ToArray();

        _hashDispatcher.UpdateTargets(activeTargets);
    }

    public RouteTarget ResolveTarget(int routingKey, string gameId)
    {
        lock (_syncLock)
        {
            return _hashDispatcher.Dispatch(routingKey, _reshardingTable.ResolveRoute(gameId) ?? -1);
        }
    }

    public MessageDispatchResult TryDispatch(InboundMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        ArgumentException.ThrowIfNullOrWhiteSpace(message.GameId);
        lock (_syncLock)
        {
            var target = ResolveTarget(message.RoutingKey, message.GameId);
            var isEnqueued = target.Writer.TryWrite(message);
            if (isEnqueued)
            {
                _reshardingTable.GetOrAddRoute(message.GameId, target.ThreadId);
            }

            return new MessageDispatchResult(target.ThreadId, isEnqueued);
        }
    }
}
