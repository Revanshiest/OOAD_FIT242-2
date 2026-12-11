namespace GameServer.Workers;

using GameServer.Games;
using Game = GameServer.Games.Game;

public interface IGameFactory
{
    Game Create(string gameId);
}
