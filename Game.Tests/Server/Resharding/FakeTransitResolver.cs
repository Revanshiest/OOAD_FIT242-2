using GameServer.Messaging;
using GameServer.Resharding;

namespace Game.Tests.Server.Resharding;

public sealed class FakeTransitResolver(IReadOnlyDictionary<int, IMessageQueueWriter<InboundMessage>> writersByThreadId) : ITransitResolver
{
    public IMessageQueueWriter<InboundMessage> ResolveWriter(int threadId)
    {
        return writersByThreadId[threadId];
    }
}
