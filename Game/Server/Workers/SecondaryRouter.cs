namespace GameServer.Workers;

using GameServer.Games;
using GameServer.Messaging;
using GameServer.Resharding;

public sealed class SecondaryRouter : ISecondaryRouter
{
    private static readonly TimeSpan EvictionDuration = TimeSpan.FromSeconds(10);
    private readonly Dictionary<string, IGameRecipient> _recipientsById = new();
    private readonly Dictionary<string, DateTimeOffset> _evictedSpammersUntil = new();
    private readonly IGameScheduler _scheduler;
    private readonly IServerCommandDeserializer _commandDeserializer;
    private readonly IGameFactory _gameFactory;
    private readonly GameWorkerSettings _settings;
    private readonly GameWorkerSupportServices _supportServices;

    public SecondaryRouter(
        IGameScheduler scheduler,
        IServerCommandDeserializer commandDeserializer,
        IGameFactory gameFactory,
        GameWorkerSettings settings,
        GameWorkerSupportServices supportServices)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        ArgumentNullException.ThrowIfNull(commandDeserializer);
        ArgumentNullException.ThrowIfNull(gameFactory);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(supportServices);

        _scheduler = scheduler;
        _commandDeserializer = commandDeserializer;
        _gameFactory = gameFactory;
        _settings = settings;
        _supportServices = supportServices;
    }

    public IReadOnlyCollection<IGameRecipient> Recipients => _recipientsById.Values;

    public IEnumerable<Game> LocalGames => _recipientsById.Values.OfType<LocalGameRecipient>().Select(recipient => recipient.Game);

    public bool CanRegisterGame => _scheduler.RegisteredGameCount < _settings.MaxActiveGames;

    public IGameRecipient? FindRecipient(string gameId)
    {
        return _recipientsById.GetValueOrDefault(gameId);
    }

    public void RegisterRecipient(string gameId, IGameRecipient recipient)
    {
        ArgumentNullException.ThrowIfNull(recipient);
        _recipientsById[gameId] = recipient;
    }

    public void RegisterGame(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);
        RegisterRecipient(game.GameId,
            new LocalGameRecipient(game, _commandDeserializer, _scheduler, _settings.MaxQueueLengthPerGame, EvictSpammer));
    }

    public void RemoveRecipient(string gameId)
    {
        _recipientsById.Remove(gameId);
    }

    public bool RouteMessage(
        InboundMessage message,
        bool isWorkerSealedByTick,
        IReadOnlyDictionary<string, int> migratingTargetByGameId)
    {
        ArgumentNullException.ThrowIfNull(message);

        return !isWorkerSealedByTick && CheckCooldownAndRoute(message, migratingTargetByGameId);
    }

    private bool CheckCooldownAndRoute(InboundMessage message, IReadOnlyDictionary<string, int> migratingTargetByGameId)
    {
        var hasCooldown = _evictedSpammersUntil.TryGetValue(message.GameId, out var cooldownUntil);
        var isCoolingDown = hasCooldown && DateTimeOffset.UtcNow < cooldownUntil;
        var isCooldownExpired = hasCooldown && !isCoolingDown;

        _ = isCooldownExpired && _evictedSpammersUntil.Remove(message.GameId);

        return !isCoolingDown && DispatchToRecipient(message, migratingTargetByGameId);
    }

    private bool DispatchToRecipient(InboundMessage message, IReadOnlyDictionary<string, int> migratingTargetByGameId)
    {
        if (migratingTargetByGameId.TryGetValue(message.GameId, out var targetThreadId)
            && _scheduler.FindGame(message.GameId) is { CommandQueue.IsSealedByTickMarker: true }
            && message.CommandName != ServerCommandNames.Resume)
        {
            return WriteOrOverflow(message, targetThreadId);
        }

        var recipient = FindRecipient(message.GameId);
        if (recipient is null && message.CommandName != ServerCommandNames.Resume && CreateGameWithinLimit(message.GameId) is not null)
        {
            recipient = FindRecipient(message.GameId);
        }

        return recipient?.TryDeliver(message) == true;
    }

    private void EvictSpammer(string gameId)
    {
        _scheduler.Unregister(gameId, GameTerminationReason.FloodQueueOverflow);
        _recipientsById.Remove(gameId);
        _evictedSpammersUntil[gameId] = DateTimeOffset.UtcNow.Add(EvictionDuration);
    }

    private bool WriteOrOverflow(InboundMessage message, int targetThreadId)
    {
        var targetWriter = _supportServices.TransitResolver.ResolveWriter(targetThreadId);
        var written = targetWriter.TryWrite(message);
        _ = !written && OverflowTransit(message, targetWriter);
        return true;
    }

    private bool OverflowTransit(InboundMessage message, IMessageQueueWriter<InboundMessage> targetWriter)
    {
        _supportServices.OverflowSink.Overflow(message, targetWriter);
        return true;
    }

    public Game? CreateGameWithinLimit(string gameId)
    {
        return CanRegisterGame
            ? CreateAndRegisterGame(gameId)
            : null;
    }

    private Game CreateAndRegisterGame(string gameId)
    {
        var createdGame = _gameFactory.Create(gameId);
        _scheduler.Register(createdGame);
        RegisterGame(createdGame);
        return createdGame;
    }
}
