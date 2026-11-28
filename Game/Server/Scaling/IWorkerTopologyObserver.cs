namespace GameServer.Scaling;

using GameServer.Messaging;

public interface IWorkerTopologyObserver
{
    void WorkerRegistered(int threadId, IMessageQueueWriter<InboundMessage> writer, IReadOnlyCollection<string> gameIds);

    void WorkerUnregistered(int threadId);
}
