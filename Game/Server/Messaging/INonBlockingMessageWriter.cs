namespace GameServer.Messaging;

public interface INonBlockingMessageWriter<in TMessage>
{
    bool TryWrite(TMessage message);
}
