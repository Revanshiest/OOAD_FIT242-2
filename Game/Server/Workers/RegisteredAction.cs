using System.Text.Json;
using System.Text.Json.Nodes;
using GameServer.Messaging;
using GameActor = GameServer.Games.Game;

namespace GameServer.Workers;

internal sealed class RegisteredAction(string name, JsonElement arguments, ICommand action) : ICommand
{
    public ICommand Action { get; } = action;

    public void Execute() => Action.Execute();

    public JsonObject Capture() => new()
    {
        ["operation"] = name,
        ["arguments"] = JsonSerializer.SerializeToNode(arguments)
    };

    public static RegisteredAction Restore(JsonElement data, GameActor game, IServerCommandDeserializer? decoder)
    {
        string operation = data.GetProperty("operation").GetString() ?? throw new JsonException("Missing operation.");
        var message = new InboundMessage(0, game.GameId, string.Empty, operation, data.GetProperty("arguments").GetRawText());
        return decoder?.Deserialize(message, game) as RegisteredAction
            ?? throw new InvalidOperationException($"Unknown transferable operation: {operation}.");
    }
}
