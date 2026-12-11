namespace GameServer.Messaging;

public static class ServerCommandNames
{
    private const string ControlPrefix = "Server.";

    public const string CreateItem = "CreateItem";
    public const string Move = "Move";
    public const string Suspend = "Suspend";
    public const string Resume = "Resume";
    public const string TickMarker = ControlPrefix + "Tick";
    public const string MigrateOut = ControlPrefix + "MigrateOut";
    public const string MigrateIn = ControlPrefix + "MigrateIn";

    internal static bool HasReservedPrefix(string name) =>
        name.StartsWith(ControlPrefix, StringComparison.Ordinal);
}
