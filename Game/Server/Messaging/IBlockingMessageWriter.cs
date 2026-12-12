namespace GameServer.Messaging;

public interface IBlockingMessageWriter<in TMessage>
{
    void WriteBlocking(TMessage message);
}
