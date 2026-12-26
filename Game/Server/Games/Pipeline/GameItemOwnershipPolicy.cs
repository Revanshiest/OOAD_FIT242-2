using GameServer.Auth.Domain;

namespace GameServer.Games.Pipeline;

public static class GameItemOwnershipPolicy
{
    private static readonly AuthFailure ForbiddenItemAccessFailure = AuthFailure.Create(
        AuthErrorCode.ForbiddenItemAccess,
        "Player does not own the target game item.");

    public static Option<PlayerId> TryReadOwner(IReadOnlyGameItem item)
    {
        ArgumentNullException.ThrowIfNull(item);

        bool hasOwnerProperty = item.PropertyNames.Contains(GameItemProperty.Owner, StringComparer.Ordinal);
        return hasOwnerProperty
            ? ParseOwnerValue(item.GetProperty(GameItemProperty.Owner))
            : Option<PlayerId>.None;
    }

    public static bool IsOwnedBy(IReadOnlyGameItem item, PlayerId actorPlayerId) =>
        TryReadOwner(item).Match(
            ownerPlayerId => ownerPlayerId == actorPlayerId,
            () => false);

    public static AuthResult<AuthUnit> AuthorizeControl(IReadOnlyGameItem item, PlayerId actorPlayerId) =>
        IsOwnedBy(item, actorPlayerId)
            ? AuthResult<AuthUnit>.Success(new AuthUnit())
            : AuthResult<AuthUnit>.Fail(ForbiddenItemAccessFailure);

    public static void EnsureCanControl(IReadOnlyGameItem item, PlayerId actorPlayerId)
    {
        _ = AuthorizeControl(item, actorPlayerId).Match(
            unit => unit,
            failure => throw new UnauthorizedAccessException(failure.Message));
    }

    public static string ResolveCreationOwner(string actorPlayerId, string? requestedOwnerPlayerId)
    {
        PlayerId normalizedActor = PlayerId.Parse(actorPlayerId);
        bool hasExplicitOwner = !string.IsNullOrWhiteSpace(requestedOwnerPlayerId);

        return hasExplicitOwner
            ? ValidateExplicitOwnerMatchesActor(normalizedActor, requestedOwnerPlayerId)
            : normalizedActor.Value;
    }

    private static string ValidateExplicitOwnerMatchesActor(PlayerId normalizedActor, string? requestedOwnerPlayerId)
    {
        PlayerId normalizedRequestedOwner = PlayerId
            .TryCreate(requestedOwnerPlayerId)
            .Match(
                playerId => playerId,
                _ => throw new UnauthorizedAccessException(ForbiddenItemAccessFailure.Message));

        return normalizedRequestedOwner == normalizedActor
            ? normalizedActor.Value
            : throw new UnauthorizedAccessException(ForbiddenItemAccessFailure.Message);
    }

    private static Option<PlayerId> ParseOwnerValue(object rawOwnerValue) =>
        rawOwnerValue is string rawOwnerText
            ? PlayerId.TryCreate(rawOwnerText).Match(
                Option<PlayerId>.Some,
                _ => Option<PlayerId>.None)
            : Option<PlayerId>.None;
}
