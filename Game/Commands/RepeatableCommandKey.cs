namespace Game.Commands;

internal static class RepeatableCommandKey
{
    public static string For(string commandName) => $"repeatable{commandName}";
}
