namespace GameServer.Resharding;

using System.Text.Json;
using Game = GameServer.Games.Game;

public interface ISnapshotCommandCodec
{
    Type CommandType { get; }

    string Name { get; }

    void WriteArguments(Utf8JsonWriter writer, ICommand command);

    ICommand ReadArguments(JsonElement arguments, Game game);
}

public sealed class SnapshotCommandCodec<TCommand>(
    string name,
    Action<Utf8JsonWriter, TCommand> writeArguments,
    Func<JsonElement, Game, TCommand> readArguments) : ISnapshotCommandCodec where TCommand : ICommand
{
    public Type CommandType => typeof(TCommand);

    public string Name { get; } = name;

    public void WriteArguments(Utf8JsonWriter writer, ICommand command) => writeArguments(writer, (TCommand)command);

    public ICommand ReadArguments(JsonElement arguments, Game game) => readArguments(arguments, game);
}
