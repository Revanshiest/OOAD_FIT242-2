using System.Collections.Frozen;
using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Application;

public sealed class ConfirmVerificationCodeCommandHandler
{
    private const int MaximumConcurrencyRetries = 16;

    private readonly IPlayerAccountRepository _accountRepository;
    private readonly IVerificationChallengeRepository _challengeRepository;
    private readonly ISecretHasher _secretHasher;
    private readonly IAuthDomainEventPublisher _eventPublisher;
    private readonly EnterLobbyOnAuthPolicy _enterLobbyPolicy;
    private readonly TimeProvider _timeProvider;
    private readonly AuthConfiguration _configuration;
    private readonly FrozenDictionary<AuthFlowType, Func<VerificationChallenge, DateTimeOffset, AuthResult<PlayerAccount>>> _flowHandlers;

    public ConfirmVerificationCodeCommandHandler(
        IPlayerAccountRepository accountRepository,
        IVerificationChallengeRepository challengeRepository,
        ISecretHasher secretHasher,
        IAuthDomainEventPublisher eventPublisher,
        EnterLobbyOnAuthPolicy enterLobbyPolicy,
        TimeProvider timeProvider,
        AuthConfiguration configuration)
    {
        _accountRepository = accountRepository ?? throw new ArgumentNullException(nameof(accountRepository));
        _challengeRepository = challengeRepository ?? throw new ArgumentNullException(nameof(challengeRepository));
        _secretHasher = secretHasher ?? throw new ArgumentNullException(nameof(secretHasher));
        _eventPublisher = eventPublisher ?? throw new ArgumentNullException(nameof(eventPublisher));
        _enterLobbyPolicy = enterLobbyPolicy ?? throw new ArgumentNullException(nameof(enterLobbyPolicy));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _configuration = (configuration ?? throw new ArgumentNullException(nameof(configuration))).Validate();

        _flowHandlers = new Dictionary<AuthFlowType, Func<VerificationChallenge, DateTimeOffset, AuthResult<PlayerAccount>>>
        {
            [AuthFlowType.Registration] = CompleteRegistrationFlow,
            [AuthFlowType.Login] = CompleteLoginFlow
        }.ToFrozenDictionary();
    }

    public AuthResult<AuthenticationCompletedResult> Handle(ConfirmVerificationCodeCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        return VerificationCodeFormat
            .NormalizeAndValidate(command.RawCode, _configuration.VerificationCodeLength)
            .Bind(normalizedCode => ConfirmWithRetry(command.ChallengeId, normalizedCode, MaximumConcurrencyRetries));
    }

    private AuthResult<AuthenticationCompletedResult> ConfirmWithRetry(
        VerificationChallengeId challengeId,
        string normalizedCode,
        int remainingRetries)
    {
        DateTimeOffset currentUtc = _timeProvider.GetUtcNow();
        return _challengeRepository.FindById(challengeId).Match(
            challenge => EvaluateChallenge(challenge, normalizedCode, currentUtc, remainingRetries),
            () => AuthResult<AuthenticationCompletedResult>.Fail(
                AuthErrorCode.ChallengeNotFound,
                "Verification challenge was not found."));
    }

    private AuthResult<AuthenticationCompletedResult> EvaluateChallenge(
        VerificationChallenge challenge,
        string normalizedCode,
        DateTimeOffset currentUtc,
        int remainingRetries) =>
        challenge.EnsureCanVerifyAt(currentUtc).Match(
            activeChallenge => VerifyCodeMatch(activeChallenge, normalizedCode, currentUtc, remainingRetries),
            failure => HandleInactiveChallenge(challenge, failure));

    private AuthResult<AuthenticationCompletedResult> HandleInactiveChallenge(
        VerificationChallenge challenge,
        AuthFailure failure)
    {
        _ = failure.ErrorCode == AuthErrorCode.ChallengeExpired
            && _challengeRepository.TryUpdate(challenge, challenge.MarkExpired());
        return AuthResult<AuthenticationCompletedResult>.Fail(failure);
    }

    private AuthResult<AuthenticationCompletedResult> VerifyCodeMatch(
        VerificationChallenge challenge,
        string normalizedCode,
        DateTimeOffset currentUtc,
        int remainingRetries)
    {
        VerificationCodeHashContext hashContext = new(challenge.ChallengeId, challenge.PlayerId, normalizedCode);
        ImmutableArray<byte> candidateHash = _secretHasher.HashVerificationCode(hashContext);
        bool matchesExpectedHash = _secretHasher.FixedTimeEquals(candidateHash.AsSpan(), challenge.CodeHash.AsSpan());

        return matchesExpectedHash
            ? TransitionToVerified(challenge, normalizedCode, currentUtc, remainingRetries)
            : RecordFailedAttempt(challenge, normalizedCode, remainingRetries);
    }

    private AuthResult<AuthenticationCompletedResult> RecordFailedAttempt(
        VerificationChallenge challenge,
        string normalizedCode,
        int remainingRetries)
    {
        VerificationChallenge updatedChallenge = challenge.RegisterFailedAttempt();
        bool updatedAtomically = _challengeRepository.TryUpdate(challenge, updatedChallenge);

        return updatedAtomically
            ? updatedChallenge.LifecycleState.Status == ChallengeLifecycleStatus.Exhausted
                ? AuthResult<AuthenticationCompletedResult>.Fail(
                    AuthErrorCode.ChallengeAttemptsExhausted,
                    "Verification attempt limit has been exceeded.")
                : AuthResult<AuthenticationCompletedResult>.Fail(
                    AuthErrorCode.InvalidVerificationCode,
                    "Verification code does not match.")
            : RetryOnConflict(challenge.ChallengeId, normalizedCode, remainingRetries);
    }

    private AuthResult<AuthenticationCompletedResult> TransitionToVerified(
        VerificationChallenge challenge,
        string normalizedCode,
        DateTimeOffset currentUtc,
        int remainingRetries) =>
        challenge.MarkVerified().Bind(verifiedChallenge =>
        {
            bool claimedAtomically = _challengeRepository.TryUpdate(challenge, verifiedChallenge);
            return claimedAtomically
                ? CompleteAuthenticatedFlow(verifiedChallenge, currentUtc)
                : RetryOnConflict(challenge.ChallengeId, normalizedCode, remainingRetries);
        });

    private AuthResult<AuthenticationCompletedResult> RetryOnConflict(
        VerificationChallengeId challengeId,
        string normalizedCode,
        int remainingRetries) =>
        remainingRetries > 1
            ? ConfirmWithRetry(challengeId, normalizedCode, remainingRetries - 1)
            : AuthResult<AuthenticationCompletedResult>.Fail(
                AuthErrorCode.ChallengeAlreadyUsed,
                "Verification challenge state changed concurrently.");

    private AuthResult<AuthenticationCompletedResult> CompleteAuthenticatedFlow(
        VerificationChallenge verifiedChallenge,
        DateTimeOffset currentUtc)
    {
        Func<VerificationChallenge, DateTimeOffset, AuthResult<PlayerAccount>> flowHandler =
            _flowHandlers.GetValueOrDefault(verifiedChallenge.FlowType)
            ?? throw new InvalidOperationException($"Unsupported flow type: {verifiedChallenge.FlowType}.");

        return flowHandler(verifiedChallenge, currentUtc).Bind(_ =>
            _enterLobbyPolicy.TakeLatestAdmission(verifiedChallenge.PlayerId).Match(
                admission => AuthResult<AuthenticationCompletedResult>.Success(
                    new AuthenticationCompletedResult(
                        admission.Session,
                        admission.LobbyEntry,
                        verifiedChallenge.FlowType)),
                () => AuthResult<AuthenticationCompletedResult>.Fail(
                    AuthErrorCode.SessionNotFound,
                    "Lobby session was not issued by authentication policy.")));
    }

    private AuthResult<PlayerAccount> CompleteRegistrationFlow(
        VerificationChallenge verifiedChallenge,
        DateTimeOffset currentUtc)
    {
        PlayerAccount pendingAccount = PlayerAccount.CreatePending(
            verifiedChallenge.PlayerId,
            verifiedChallenge.Email,
            verifiedChallenge.PendingPasswordHash,
            currentUtc);

        return pendingAccount.Activate()
            .Bind(_accountRepository.TryCreate)
            .Map(createdAccount =>
            {
                _eventPublisher.Publish(
                    new PlayerAuthenticatedOnRegistrationEvent(
                        createdAccount.PlayerId,
                        createdAccount.Email,
                        currentUtc));
                return createdAccount;
            });
    }

    private AuthResult<PlayerAccount> CompleteLoginFlow(
        VerificationChallenge verifiedChallenge,
        DateTimeOffset currentUtc) =>
        _accountRepository.FindByPlayerId(verifiedChallenge.PlayerId).Match(
            existingAccount =>
            {
                _eventPublisher.Publish(
                    new PlayerAuthorizedOnLoginEvent(
                        existingAccount.PlayerId,
                        existingAccount.Email,
                        currentUtc));
                return AuthResult<PlayerAccount>.Success(existingAccount);
            },
            () => AuthResult<PlayerAccount>.Fail(
                AuthErrorCode.AccountNotFound,
                "Player account was not found."));
}
