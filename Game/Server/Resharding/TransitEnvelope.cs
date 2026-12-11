namespace GameServer.Resharding;

using GameServer.Messaging;

public sealed record TransitEnvelope(InboundMessage Message, IMessageQueueWriter<InboundMessage> TargetWriter);
