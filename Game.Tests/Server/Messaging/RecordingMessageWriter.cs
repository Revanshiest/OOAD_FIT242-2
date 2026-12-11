using System.Collections.Concurrent;
using GameServer.Messaging;

namespace Game.Tests.Server.Messaging;

public sealed class RecordingMessageWriter : IMessageQueueWriter<InboundMessage>
{
    private readonly ConcurrentQueue<InboundMessage> _messages = new();

    public IReadOnlyList<InboundMessage> WrittenMessages => _messages.ToArray();

    public bool TryWrite(InboundMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        _messages.Enqueue(message);
        return true;
    }

    public void WriteBlocking(InboundMessage message)
    {
        TryWrite(message);
    }
}
