namespace GameServer.Resharding;

using GameServer.Messaging;

public interface ITransitResolver
{
    IMessageQueueWriter<InboundMessage> ResolveWriter(int threadId);
}
