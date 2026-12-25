namespace GameServer.Auth.Domain;

public readonly record struct VerificationChallengeId(Guid Value)
{
    public static VerificationChallengeId New() => new(Guid.NewGuid());

    public static AuthResult<VerificationChallengeId> TryParse(string? rawValue) =>
        Guid.TryParse(rawValue, out Guid parsedIdentifier) && parsedIdentifier != Guid.Empty
            ? AuthResult<VerificationChallengeId>.Success(new VerificationChallengeId(parsedIdentifier))
            : AuthResult<VerificationChallengeId>.Fail(
                AuthErrorCode.ChallengeNotFound,
                "Verification challenge identifier must be a non-empty GUID.");

    public override string ToString() => Value.ToString("D");
}
