using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Application;

public sealed class LoginAccountCommandHandler(
    IPlayerAccountRepository accountRepository,
    IPasswordHasher passwordHasher,
    IAuthDomainEventPublisher eventPublisher,
    EnterLobbyOnAuthPolicy enterLobbyPolicy,
    TimeProvider timeProvider)
{
    private const char EmailMarker = '@';

    private static readonly AuthFailure InvalidCredentialsFailure = AuthFailure.Create(
        AuthErrorCode.InvalidCredentials,
        "Account identifier or password is invalid.");

    private readonly IPlayerAccountRepository _accountRepository =
        accountRepository ?? throw new ArgumentNullException(nameof(accountRepository));
    private readonly IPasswordHasher _passwordHasher =
        passwordHasher ?? throw new ArgumentNullException(nameof(passwordHasher));
    private readonly IAuthDomainEventPublisher _eventPublisher =
        eventPublisher ?? throw new ArgumentNullException(nameof(eventPublisher));
    private readonly EnterLobbyOnAuthPolicy _enterLobbyPolicy =
        enterLobbyPolicy ?? throw new ArgumentNullException(nameof(enterLobbyPolicy));
    private readonly TimeProvider _timeProvider =
        timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));

    public AuthResult<AuthenticationCompletedResult> Handle(LoginAccountCommand command)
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

    private AuthResult<AuthenticationCompletedResult> RejectWithDummyVerification(string rawPassword)
    {
        _ = _passwordHasher.VerifyAgainstDummy(rawPassword);
        return AuthResult<AuthenticationCompletedResult>.Fail(InvalidCredentialsFailure);
    }

    private AuthResult<AuthenticationCompletedResult> VerifyPasswordAndAuthorize(
        PlayerAccount account,
        string rawPassword)
    {
        bool passwordMatches = _passwordHasher.Verify(rawPassword, account.PasswordHash);
        return passwordMatches
            ? CompleteLogin(account)
            : AuthResult<AuthenticationCompletedResult>.Fail(InvalidCredentialsFailure);
    }

    private AuthResult<AuthenticationCompletedResult> CompleteLogin(PlayerAccount account)
    {
        DateTimeOffset currentUtc = _timeProvider.GetUtcNow();
        _eventPublisher.Publish(
            new PlayerAuthorizedOnLoginEvent(account.PlayerId, account.Email, currentUtc));

        return _enterLobbyPolicy.TakeLatestAdmission(account.PlayerId).Match(
            admission => AuthResult<AuthenticationCompletedResult>.Success(
                new AuthenticationCompletedResult(
                    admission.Session,
                    admission.LobbyEntry,
                    AuthFlowType.Login)),
            () => AuthResult<AuthenticationCompletedResult>.Fail(
                AuthErrorCode.SessionNotFound,
                "Lobby session was not issued by authentication policy."));
    }
}
