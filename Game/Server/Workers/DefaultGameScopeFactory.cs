namespace GameServer.Workers;

using GameServer.Games;

public sealed class DefaultGameScopeFactory : IGameScopeFactory
{
    public IScope Create() => new Scope();
}
