namespace GameServer.Endpoint;

public static class PregameHttpRoutes
{
    public const string MatchmakingJoinPath = "/matchmaking/join";
    public const string MatchmakingTrainingPath = "/matchmaking/training";
    public const string MatchmakingCancelPath = "/matchmaking/cancel";
    public const string MatchmakingStatusPath = "/matchmaking/status";

    public const string LobbyCreatePath = "/lobbies/create";
    public const string LobbyJoinPath = "/lobbies/join";
    public const string LobbyClosePath = "/lobbies/close";

    public const string RulesPresetsPath = "/rules/presets";
    public const string RulesReplacePath = "/rules/replace";
    public const string RulesSelectPath = "/rules/select";
    public const string RulesApprovePath = "/rules/approve";
    public const string RulesUnapprovePath = "/rules/unapprove";
    public const string RulesReadModelPath = "/rules/read-model";

    public const string MatchesPrefix = "/matches/";
    public const string SnapshotSuffix = "/snapshot";
    public const string ForfeitSuffix = "/forfeit";

    public const string ServerStatsPath = "/server/stats";
}
