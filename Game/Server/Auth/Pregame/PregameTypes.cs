using System.Collections.Immutable;
using GameServer.Auth.Domain;

namespace GameServer.Auth.Pregame;

public sealed record AuthenticatedPlayerContext(
    PlayerId PlayerId,
    SessionId SessionId,
    DateTimeOffset SessionExpiresAtUtc)
{
    public static AuthenticatedPlayerContext FromSession(PlayerSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        return new AuthenticatedPlayerContext(session.PlayerId, session.SessionId, session.ExpiresAtUtc);
    }
}

public readonly record struct MatchId(Guid Value)
{
    public static MatchId New() => new(Guid.NewGuid());

    public override string ToString() => Value.ToString("D");
}

public readonly record struct GameRuleSetId(string Value)
{
    public static AuthResult<GameRuleSetId> TryCreate(string? rawValue)
    {
        string normalizedValue = (rawValue ?? string.Empty).Trim();
        return string.IsNullOrEmpty(normalizedValue)
            ? AuthResult<GameRuleSetId>.Fail(
                AuthErrorCode.InvalidPlayerId,
                "Rule set identifier must not be empty.")
            : AuthResult<GameRuleSetId>.Success(new GameRuleSetId(normalizedValue));
    }

    public override string ToString() => Value ?? string.Empty;
}

public sealed record GameRuleDefinition(string RuleId, string Name, string Value);

public sealed record GameRuleSet(
    GameRuleSetId RuleSetId,
    ImmutableArray<GameRuleDefinition> Rules)
{
    public string Version { get; init; } = string.Empty;
}
