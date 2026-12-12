namespace GameServer.Workers;

using GameServer.Messaging;
using Game = GameServer.Games.Game;

public interface ISecondaryRouter
{
    IReadOnlyCollection<IGameRecipient> Recipients { get; }

    IGameRecipient? FindRecipient(string gameId);

    Game? FindLocalGame(string gameId);

    IEnumerable<Game> LocalGames { get; }

    void RegisterGame(Game game);

    void RegisterRecipient(string gameId, IGameRecipient recipient);

    void RemoveRecipient(string gameId);

    bool RouteMessage(InboundMessage message);
}
