using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Application;

public sealed class LoginAccountCommandHandler(
    IPlayerAccountRepository accountRepository,
    IPasswordHasher passwordHasher,
    TimeProvider timeProvider) : IIdentityVerification<LoginAccountCommand>
{
    private const char EmailMarker = '@';

    private static readonly AuthFailure InvalidCredentialsFailure = AuthFailure.Create(
        AuthErrorCode.InvalidCredentials,
        "Account identifier or password is invalid.");

    private readonly IPlayerAccountRepository _accountRepository =
        accountRepository ?? throw new ArgumentNullException(nameof(accountRepository));
    private readonly IPasswordHasher _passwordHasher =
        passwordHasher ?? throw new ArgumentNullException(nameof(passwordHasher));
    private readonly TimeProvider _timeProvider =
        timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

    public AuthResult<VerifiedIdentity> Verify(LoginAccountCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        string normalizedIdentifier = (command.RawIdentifier ?? string.Empty).Trim();
        string rawPassword = command.RawPassword ?? string.Empty;

        return ResolveAccount(normalizedIdentifier).Match(
            account => VerifyPasswordAndAuthorize(account, rawPassword),
            () => RejectWithDummyVerification(rawPassword));
    }

    private Option<PlayerAccount> ResolveAccount(string normalizedIdentifier) =>
        normalizedIdentifier.Contains(EmailMarker, StringComparison.Ordinal)
            ? EmailAddress.TryCreate(normalizedIdentifier).Match(
                _accountRepository.FindByEmail,
                _ => Option<PlayerAccount>.None)
            : PlayerId.TryCreate(normalizedIdentifier).Match(
                _accountRepository.FindByPlayerId,
                _ => Option<PlayerAccount>.None);

    private AuthResult<VerifiedIdentity> RejectWithDummyVerification(string rawPassword)
    {
        _ = _passwordHasher.VerifyAgainstDummy(rawPassword);
        return AuthResult<VerifiedIdentity>.Fail(InvalidCredentialsFailure);
    }

    private AuthResult<VerifiedIdentity> VerifyPasswordAndAuthorize(
        PlayerAccount account,
        string rawPassword)
    {
        bool passwordMatches = _passwordHasher.Verify(rawPassword, account.PasswordHash);
        return passwordMatches
            ? CompleteLogin(account)
            : AuthResult<VerifiedIdentity>.Fail(InvalidCredentialsFailure);
    }

    private AuthResult<VerifiedIdentity> CompleteLogin(PlayerAccount account)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        return AuthResult<VerifiedIdentity>.Success(new(account.PlayerId, AuthFlowType.Login, now,
            events => events.Publish(new PlayerAuthorizedOnLoginEvent(account.PlayerId, account.Email, now))));
    }
}
