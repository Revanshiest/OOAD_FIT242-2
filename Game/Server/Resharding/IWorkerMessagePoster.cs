namespace GameServer.Resharding;

using System.Text.Json;
using GameServer.Messaging;

public interface IWorkerMessagePoster
{
    bool TryPost(int threadId, InboundMessage message);
}
