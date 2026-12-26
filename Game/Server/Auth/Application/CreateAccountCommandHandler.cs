using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Application;

public sealed class CreateAccountCommandHandler(
    IPlayerAccountRepository accountRepository,
    IPasswordHasher passwordHasher,
    VerificationChallengeIssuer challengeIssuer)
{
    private readonly IPlayerAccountRepository _accountRepository =
        accountRepository ?? throw new ArgumentNullException(nameof(accountRepository));
    private readonly IPasswordHasher _passwordHasher =
        passwordHasher ?? throw new ArgumentNullException(nameof(passwordHasher));
    private readonly VerificationChallengeIssuer _challengeIssuer =
        challengeIssuer ?? throw new ArgumentNullException(nameof(challengeIssuer));

    public Task<AuthResult<VerificationChallengeIssuedResult>> HandleAsync(
        CreateAccountCommand command,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(command);

        AuthResult<IssueChallengeRequest> validatedRequest = PlayerId
            .TryCreate(command.RawPlayerId)
            .Bind(playerId => EmailAddress
                .TryCreate(command.RawEmail)
                .Bind(email => PlayerPassword
                    .TryCreate(command.RawPassword)
                    .Bind(password => BuildUniqueChallengeRequest(playerId, email, password))));

        return validatedRequest.BindAsync(request => _challengeIssuer.IssueAsync(request, cancellationToken));
    }

    private AuthResult<IssueChallengeRequest> BuildUniqueChallengeRequest(
        PlayerId playerId,
        EmailAddress email,
        PlayerPassword password) =>
        _accountRepository.ExistsByPlayerId(playerId)
            ? AuthResult<IssueChallengeRequest>.Fail(
                AuthErrorCode.PlayerIdAlreadyExists,
                "Player identifier is already registered.")
            : _accountRepository.ExistsByEmail(email)
                ? AuthResult<IssueChallengeRequest>.Fail(
                    AuthErrorCode.EmailAlreadyExists,
                    "Email address is already registered.")
                : AuthResult<IssueChallengeRequest>.Success(
                    new IssueChallengeRequest(
                        AuthFlowType.Registration,
                        playerId,
                        email,
                        _passwordHasher.Hash(password)));
}
