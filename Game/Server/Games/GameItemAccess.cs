namespace GameServer.Games;

public static class GameItemAccess
{
    public static IMutableGameItem RequireMutable(this IReadOnlyGameItem item) =>
        item as IMutableGameItem ?? throw new InvalidOperationException("Game item does not support modification.");
}
