namespace GameServer.Workers;

using GameServer.Messaging;
using Game = GameServer.Games.Game;

public interface ISecondaryRouter
{
    bool CanRegisterGame { get; }

    IReadOnlyCollection<IGameRecipient> Recipients { get; }

    IEnumerable<Game> LocalGames { get; }

    IGameRecipient? FindRecipient(string gameId);

    void RegisterGame(Game game);

    void RegisterRecipient(string gameId, IGameRecipient recipient);

    void RemoveRecipient(string gameId);

    bool RouteMessage(
        InboundMessage message,
        bool isWorkerSealedByTick,
        IReadOnlyDictionary<string, int> migratingTargetByGameId);
}

