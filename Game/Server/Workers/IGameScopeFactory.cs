namespace GameServer.Workers;

using GameServer.Games;

public interface IGameScopeFactory
{
    IScope Create();
}
