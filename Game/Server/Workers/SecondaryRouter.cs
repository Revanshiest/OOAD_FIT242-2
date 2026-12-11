using System.Collections;

namespace GameServer.Workers;

using GameServer.Games;
using GameServer.Messaging;

public sealed class SecondaryRouter : ISecondaryRouter
{
    private static readonly TimeSpan EvictionDuration = TimeSpan.FromSeconds(10);
    private readonly Dictionary<string, RecipientRegistration> _recipientsById = new();
    private readonly RecipientView _recipients;
    private readonly Dictionary<string, DateTimeOffset> _evictedSpammersUntil = new();
    private readonly IGameScheduler _scheduler;
    private readonly IServerCommandDeserializer _commandDeserializer;
    private readonly IGameFactory _gameFactory;
    private readonly GameWorkerSettings _settings;
    private readonly TimeProvider _timeProvider;

    public SecondaryRouter(
        IGameScheduler scheduler,
        IServerCommandDeserializer commandDeserializer,
        IGameFactory gameFactory,
        GameWorkerSettings settings,
        TimeProvider? timeProvider = null)
    {
        ArgumentNullException.ThrowIfNull(scheduler);
        ArgumentNullException.ThrowIfNull(commandDeserializer);
        ArgumentNullException.ThrowIfNull(gameFactory);
        ArgumentNullException.ThrowIfNull(settings);

        _scheduler = scheduler;
        _commandDeserializer = commandDeserializer;
        _gameFactory = gameFactory;
        _settings = settings;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _recipients = new RecipientView(_recipientsById);
    }

    public IReadOnlyCollection<IGameRecipient> Recipients => _recipients;

    public IEnumerable<Game> LocalGames => _recipientsById.Values
        .Select(registration => registration.LocalGame)
        .OfType<Game>();

    public Game? FindLocalGame(string gameId) => _recipientsById.GetValueOrDefault(gameId)?.LocalGame;

    public IGameRecipient? FindRecipient(string gameId)
    {
        return _recipientsById.GetValueOrDefault(gameId)?.Recipient;
    }

    public void RegisterRecipient(string gameId, IGameRecipient recipient)
    {
        ArgumentNullException.ThrowIfNull(recipient);
        _recipientsById[gameId] = new RecipientRegistration(recipient, null);
    }

    public void RegisterGame(Game game)
    {
        ArgumentNullException.ThrowIfNull(game);
        _recipientsById[game.GameId] = new RecipientRegistration(game, game);
    }

    public void RemoveRecipient(string gameId)
    {
        _recipientsById.Remove(gameId);
    }

    public bool RouteMessage(InboundMessage message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.IsForwardedFromMigration)
        {
            return RouteTransferredMessage(message);
        }

        if (_evictedSpammersUntil.TryGetValue(message.GameId, out var cooldownUntil))
        {
            if (_timeProvider.GetUtcNow() < cooldownUntil)
            {
                return false;
            }

            _evictedSpammersUntil.Remove(message.GameId);
        }

        var registration = _recipientsById.GetValueOrDefault(message.GameId);
        bool DeliverLocally() => RouteToTargetGame(message, registration?.LocalGame);
        return registration?.Recipient.RouteMessage(message, DeliverLocally) ?? DeliverLocally();
    }

    private bool RouteTransferredMessage(InboundMessage message)
    {
        var registration = _recipientsById.GetValueOrDefault(message.GameId);
        return registration?.Recipient.RouteMessage(message, () =>
        {
            var game = registration.LocalGame ?? throw new InvalidOperationException("The forwarded game is not registered locally.");
            var command = Deserialize(message, game);
            game.CommandQueue.EnqueueTransferred(command);
            _scheduler.NotifyCommandsQueued(game);
            return true;
        }) ?? false;
    }

    private bool RouteToTargetGame(InboundMessage message, Game? game)
    {
        return game is null
            ? RouteToNewGame(message)
            : game.CommandQueue.AcceptClientCommand(() => DeserializeAndEnqueue(message, game));
    }

    private bool EvictSpammer(Game targetGame)
    {
        _scheduler.Unregister(targetGame.GameId, GameTerminationReason.FloodQueueOverflow);
        _recipientsById.Remove(targetGame.GameId);
        _evictedSpammersUntil[targetGame.GameId] = _timeProvider.GetUtcNow().Add(EvictionDuration);
        return false;
    }

    private bool DeserializeAndEnqueue(InboundMessage message, Game targetGame)
    {
        if (targetGame.CommandQueue.Count >= _settings.MaxQueueLengthPerGame)
        {
            return EvictSpammer(targetGame);
        }

        targetGame.CommandQueue.Enqueue(Deserialize(message, targetGame));
        _scheduler.NotifyCommandsQueued(targetGame);
        return true;
    }

    private ICommand Deserialize(InboundMessage message, Game targetGame)
    {
        using var scope = GameExecutionScope.Enter(targetGame.Scope.IocScope);
        return _commandDeserializer.Deserialize(message, targetGame);
    }

    private bool RouteToNewGame(InboundMessage message)
    {
        if (_scheduler.RegisteredGameCount >= _settings.MaxActiveGames)
        {
            return false;
        }

        var game = _gameFactory.Create(message.GameId);
        game.CommandQueue.Enqueue(Deserialize(message, game));
        _scheduler.Register(game);
        RegisterGame(game);
        return true;
    }

    private sealed record RecipientRegistration(IGameRecipient Recipient, Game? LocalGame);

    private sealed class RecipientView(Dictionary<string, RecipientRegistration> registrations)
        : IReadOnlyCollection<IGameRecipient>
    {
        public int Count => registrations.Count;

        public IEnumerator<IGameRecipient> GetEnumerator() =>
            registrations.Values.Select(registration => registration.Recipient).GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
