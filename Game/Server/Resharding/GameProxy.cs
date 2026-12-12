namespace GameServer.Resharding;

using GameServer.Messaging;

public sealed class GameProxy : IExpiringGameRecipient
{
    private static readonly TimeSpan Retention = TimeSpan.FromSeconds(5);

    private readonly string _gameId;
    private readonly IMessageQueueWriter<InboundMessage> _targetWriter;
    private readonly ITransitOverflowSink _overflowSink;
    private readonly DateTimeOffset _createdAt;

    public GameProxy(
        string gameId,
        IMessageQueueWriter<InboundMessage> targetWriter,
        ITransitOverflowSink overflowSink,
        DateTimeOffset createdAt = default)
    {
        global::Game.ArgumentValidation.RequireNonBlank(gameId, "Game ID cannot be null or whitespace.");
        ArgumentNullException.ThrowIfNull(targetWriter);
        ArgumentNullException.ThrowIfNull(overflowSink);

        _gameId = gameId;
        _targetWriter = targetWriter;
        _overflowSink = overflowSink;
        _createdAt = createdAt == default ? DateTimeOffset.UtcNow : createdAt;
    }

    public string GameId => _gameId;

    public DateTimeOffset CreatedAt => _createdAt;

    public TimeSpan Age(DateTimeOffset currentTime) => currentTime - _createdAt;

    public bool HasExpired(DateTimeOffset currentTime) => Age(currentTime) > Retention;

    bool IGameRecipient.RouteMessage(InboundMessage message, Func<bool> deliverLocally) => Forward(message);

    public bool Forward(InboundMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);

        _overflowSink.Deliver(message with { IsForwardedFromMigration = true }, _targetWriter);
        return true;
    }
}
