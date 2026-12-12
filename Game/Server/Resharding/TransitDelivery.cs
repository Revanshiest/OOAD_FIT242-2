namespace GameServer.Resharding;

using GameServer.Messaging;

internal static class TransitDelivery
{
    public static void Deliver(this ITransitOverflowSink overflow, InboundMessage message, IMessageQueueWriter<InboundMessage> target)
    {
        if (!target.TryWrite(message))
        {
            overflow.Overflow(message, target);
        }
    }
}
