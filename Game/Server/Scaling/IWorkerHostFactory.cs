namespace GameServer.Scaling;

using GameServer.Messaging;
using GameServer.Resharding;
using GameServer.Workers;

public interface IWorkerHostFactory
{
    WorkerCell CreateWorkerCell(int threadId, WorkerHostConfiguration configuration);
}
