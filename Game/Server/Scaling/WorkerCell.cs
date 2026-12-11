namespace GameServer.Scaling;

using GameServer.Messaging;
using GameServer.Resharding;
using GameServer.Workers;

public sealed record WorkerCell(
    IWorkerThreadHost WorkerHost,
    IGameScheduler Scheduler,
    BoundedMessageQueue<InboundMessage> InputQueue);
