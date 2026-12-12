namespace GameServer.Resharding;

using GameServer.Messaging;

public interface ITransitOverflowSink
{
    void Overflow(InboundMessage message, IMessageQueueWriter<InboundMessage> targetWriter);
}
