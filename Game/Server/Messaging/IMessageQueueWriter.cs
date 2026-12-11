namespace GameServer.Messaging;

public interface IMessageQueueWriter<TMessage> : INonBlockingMessageWriter<TMessage>, IBlockingMessageWriter<TMessage>
{
}
