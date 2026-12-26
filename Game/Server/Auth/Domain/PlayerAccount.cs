namespace GameServer.Auth.Domain;

public sealed record PlayerAccount(
    PlayerId PlayerId,
    EmailAddress Email,
    PasswordHash PasswordHash,
    DateTimeOffset CreatedAtUtc,
    IAccountLifecycleState LifecycleState)
{
    public static PlayerAccount CreatePending(
        PlayerId playerId,
        EmailAddress email,
        PasswordHash passwordHash,
        DateTimeOffset createdAtUtc) =>
        new(
            playerId,
            email,
            passwordHash ?? throw new ArgumentNullException(nameof(passwordHash)),
            createdAtUtc,
            new PendingVerificationAccountState());

    public AuthResult<PlayerAccount> Activate() =>
        LifecycleState.Activate().Map(nextState => this with { LifecycleState = nextState });
}
