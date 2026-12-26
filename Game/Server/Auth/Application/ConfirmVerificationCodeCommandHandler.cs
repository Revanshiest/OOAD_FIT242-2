using System.Collections.Frozen;
using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Application;

public sealed class ConfirmVerificationCodeCommandHandler : IIdentityVerification<ConfirmVerificationCodeCommand>
{
    private const int MaximumConcurrencyRetries = 16;

    private readonly IPlayerAccountRepository _accountRepository;
    private readonly IVerificationChallengeRepository _challengeRepository;
    private readonly ISecretHasher _secretHasher;
    private readonly TimeProvider _timeProvider;
    private readonly VerificationSettings _configuration;
    private readonly FrozenDictionary<AuthFlowType, Func<VerificationChallenge, DateTimeOffset, AuthResult<VerifiedIdentity>>> _flowHandlers;

    public ConfirmVerificationCodeCommandHandler(
        IPlayerAccountRepository accountRepository,
        IVerificationChallengeRepository challengeRepository,
        ISecretHasher secretHasher,
        TimeProvider timeProvider,
        VerificationSettings configuration)
    {
        _accountRepository = accountRepository ?? throw new ArgumentNullException(nameof(accountRepository));
        _challengeRepository = challengeRepository ?? throw new ArgumentNullException(nameof(challengeRepository));
        _secretHasher = secretHasher ?? throw new ArgumentNullException(nameof(secretHasher));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _configuration = (configuration ?? throw new ArgumentNullException(nameof(configuration))).Validate();

        _flowHandlers = new Dictionary<AuthFlowType, Func<VerificationChallenge, DateTimeOffset, AuthResult<VerifiedIdentity>>>
        {
            [AuthFlowType.Registration] = CompleteRegistrationFlow,
            [AuthFlowType.Login] = CompleteLoginFlow
        }.ToFrozenDictionary();
    }

    public AuthResult<VerifiedIdentity> Verify(ConfirmVerificationCodeCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);

        return VerificationCodeFormat
            .NormalizeAndValidate(command.RawCode, _configuration.CodeLength)
            .Bind(normalizedCode => ConfirmWithRetry(command.ChallengeId, normalizedCode, MaximumConcurrencyRetries));
    }

    private AuthResult<VerifiedIdentity> ConfirmWithRetry(
        VerificationChallengeId challengeId,
        string normalizedCode,
        int remainingRetries)
    {
        DateTimeOffset currentUtc = _timeProvider.GetUtcNow();
        return _challengeRepository.FindById(challengeId).Match(
            challenge => EvaluateChallenge(challenge, normalizedCode, currentUtc, remainingRetries),
            () => AuthResult<VerifiedIdentity>.Fail(
                AuthErrorCode.ChallengeNotFound,
                "Verification challenge was not found."));
    }

    private AuthResult<VerifiedIdentity> EvaluateChallenge(
        VerificationChallenge challenge,
        string normalizedCode,
        DateTimeOffset currentUtc,
        int remainingRetries) =>
        challenge.EnsureCanVerifyAt(currentUtc).Match(
            activeChallenge => VerifyCodeMatch(activeChallenge, normalizedCode, currentUtc, remainingRetries),
            failure => HandleInactiveChallenge(challenge, failure));

    private AuthResult<VerifiedIdentity> HandleInactiveChallenge(
        VerificationChallenge challenge,
        AuthFailure failure)
    {
        _ = failure.ErrorCode == AuthErrorCode.ChallengeExpired
            && _challengeRepository.TryUpdate(challenge, challenge.MarkExpired());
        return AuthResult<VerifiedIdentity>.Fail(failure);
    }

    private AuthResult<VerifiedIdentity> VerifyCodeMatch(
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

    private AuthResult<VerifiedIdentity> RecordFailedAttempt(
        VerificationChallenge challenge,
        string normalizedCode,
        int remainingRetries)
    {
        VerificationChallenge updatedChallenge = challenge.RegisterFailedAttempt();
        bool updatedAtomically = _challengeRepository.TryUpdate(challenge, updatedChallenge);

        return updatedAtomically
            ? updatedChallenge.LifecycleState.Status == ChallengeLifecycleStatus.Exhausted
                ? AuthResult<VerifiedIdentity>.Fail(
                    AuthErrorCode.ChallengeAttemptsExhausted,
                    "Verification attempt limit has been exceeded.")
                : AuthResult<VerifiedIdentity>.Fail(
                    AuthErrorCode.InvalidVerificationCode,
                    "Verification code does not match.")
            : RetryOnConflict(challenge.ChallengeId, normalizedCode, remainingRetries);
    }

    private AuthResult<VerifiedIdentity> TransitionToVerified(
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

    private AuthResult<VerifiedIdentity> RetryOnConflict(
        VerificationChallengeId challengeId,
        string normalizedCode,
        int remainingRetries) =>
        remainingRetries > 1
            ? ConfirmWithRetry(challengeId, normalizedCode, remainingRetries - 1)
            : AuthResult<VerifiedIdentity>.Fail(
                AuthErrorCode.ChallengeAlreadyUsed,
                "Verification challenge state changed concurrently.");

    private AuthResult<VerifiedIdentity> CompleteAuthenticatedFlow(
        VerificationChallenge verifiedChallenge,
        DateTimeOffset currentUtc)
    {
        Func<VerificationChallenge, DateTimeOffset, AuthResult<VerifiedIdentity>> flowHandler =
            _flowHandlers.GetValueOrDefault(verifiedChallenge.FlowType)
            ?? throw new InvalidOperationException($"Unsupported flow type: {verifiedChallenge.FlowType}.");

        return flowHandler(verifiedChallenge, currentUtc);
    }

    private AuthResult<VerifiedIdentity> CompleteRegistrationFlow(VerificationChallenge challenge, DateTimeOffset now) =>
        PlayerAccount.CreatePending(challenge.PlayerId, challenge.Email, challenge.PendingPasswordHash, now)
            .Activate().Bind(_accountRepository.TryCreate)
            .Map(account => new VerifiedIdentity(account.PlayerId, challenge.FlowType, now,
                events => events.Publish(new PlayerAuthenticatedOnRegistrationEvent(account.PlayerId, account.Email, now))));

    private AuthResult<VerifiedIdentity> CompleteLoginFlow(VerificationChallenge challenge, DateTimeOffset now) =>
        _accountRepository.FindByPlayerId(challenge.PlayerId).Match(
            account => AuthResult<VerifiedIdentity>.Success(new(account.PlayerId, challenge.FlowType, now,
                events => events.Publish(new PlayerAuthorizedOnLoginEvent(account.PlayerId, account.Email, now)))),
            () => AuthResult<VerifiedIdentity>.Fail(AuthErrorCode.AccountNotFound, "Player account was not found."));
}
