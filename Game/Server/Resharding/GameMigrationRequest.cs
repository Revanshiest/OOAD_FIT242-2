namespace GameServer.Resharding;

using System.Text.Json;
using GameServer.Messaging;

public sealed record GameMigrationRequest(string GameId, int SourceThreadId, int TargetThreadId);
