namespace GameServer.Scaling;

using GameServer.Messaging;
using GameServer.Resharding;
using GameServer.Workers;

public sealed record WorkerHostConfiguration(
    GameWorkerSettings Settings,
    TimeProvider TimeProvider,
    IGameTerminationObserver TerminationObserver,
    IServerCommandDeserializer CommandDeserializer,
    IGameFactory GameFactory,
    GameWorkerSupportServices Services);
