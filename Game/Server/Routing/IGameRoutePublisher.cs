namespace GameServer.Routing;

public interface IGameRoutePublisher
{
    void PublishRoute(string gameId, int threadId);
}
