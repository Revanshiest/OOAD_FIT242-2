namespace GameServer.Routing;

internal static class RendezvousWorkerPlacement
{
    public static RouteTarget Select(string gameId, RouteTarget[] candidates)
    {
        var gameHash = HashGameId(gameId);
        return candidates.MaxBy(candidate => Score(gameHash, candidate.ThreadId)) ?? throw new NoWorkersAvailableException();
    }

    private static ulong HashGameId(string gameId)
    {
        const ulong offset = 14695981039346656037;
        const ulong prime = 1099511628211;
        return gameId.Aggregate(offset, (hash, character) => unchecked((hash ^ character) * prime));
    }

    private static ulong Score(ulong gameHash, int threadId)
    {
        const ulong goldenRatio = 0x9E3779B97F4A7C15;
        const ulong firstMultiplier = 0xBF58476D1CE4E5B9;
        const ulong secondMultiplier = 0x94D049BB133111EB;
        var seed = unchecked(gameHash + goldenRatio * ((uint)threadId + 1UL));
        var firstMix = unchecked((seed ^ (seed >> 30)) * firstMultiplier);
        var secondMix = unchecked((firstMix ^ (firstMix >> 27)) * secondMultiplier);
        return secondMix ^ (secondMix >> 31);
    }
}
