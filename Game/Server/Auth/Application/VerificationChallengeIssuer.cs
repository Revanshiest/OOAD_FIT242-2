using System.Collections.Immutable;
using GameServer.Auth.Domain;
using GameServer.Auth.Ports;

namespace GameServer.Auth.Application;

public sealed record IssueChallengeRequest(
    AuthFlowType FlowType,
    PlayerId PlayerId,
    EmailAddress Email,
    PasswordHash PendingPasswordHash);

public sealed class VerificationChallengeIssuer(
    IVerificationChallengeRepository challengeRepository,
    IVerificationCodeMailGateway mailGateway,
    ISecureSecretGenerator secretGenerator,
    ISecretHasher secretHasher,
    TimeProvider timeProvider,
    AuthConfiguration configuration)
{
    private readonly IVerificationChallengeRepository _challengeRepository =
        challengeRepository ?? throw new ArgumentNullException(nameof(challengeRepository));
    private readonly IVerificationCodeMailGateway _mailGateway =
        mailGateway ?? throw new ArgumentNullException(nameof(mailGateway));
    private readonly ISecureSecretGenerator _secretGenerator =
        secretGenerator ?? throw new ArgumentNullException(nameof(secretGenerator));
    private readonly ISecretHasher _secretHasher =
        secretHasher ?? throw new ArgumentNullException(nameof(secretHasher));
    private readonly TimeProvider _timeProvider =
        timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly AuthConfiguration _configuration =
        (configuration ?? throw new ArgumentNullException(nameof(configuration))).Validate();

    public Task<AuthResult<VerificationChallengeIssuedResult>> IssueAsync(
        IssueChallengeRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        DateTimeOffset currentUtc = _timeProvider.GetUtcNow();
        AuthResult<AuthUnit> cooldownCheck = EnsureCooldownElapsed(request, currentUtc);

        return cooldownCheck.BindAsync(_ => SendAndPersistChallengeAsync(request, currentUtc, cancellationToken));
    }

    private AuthResult<AuthUnit> EnsureCooldownElapsed(IssueChallengeRequest request, DateTimeOffset currentUtc)
    {
        ResendCooldownElapsedSpecification cooldownSpecification = new(currentUtc, _configuration.ResendCooldown);
        bool playerCooldownSatisfied = _challengeRepository
            .FindLatestByPlayerId(request.PlayerId)
            .Match(cooldownSpecification.IsSatisfiedBy, () => true);
        bool emailCooldownSatisfied = _challengeRepository
            .FindLatestByEmail(request.Email)
            .Match(cooldownSpecification.IsSatisfiedBy, () => true);

        return playerCooldownSatisfied && emailCooldownSatisfied
            ? AuthResult<AuthUnit>.Success(new AuthUnit())
            : AuthResult<AuthUnit>.Fail(
                AuthErrorCode.ResendCooldownActive,
                "Verification code resend cooldown is still active.");
    }

    private async Task<AuthResult<VerificationChallengeIssuedResult>> SendAndPersistChallengeAsync(
        IssueChallengeRequest request,
        DateTimeOffset currentUtc,
        CancellationToken cancellationToken)
    {
        VerificationChallengeId challengeId = VerificationChallengeId.New();
        DateTimeOffset expiresAtUtc = currentUtc + _configuration.VerificationCodeTimeToLive;
        string plainCode = _secretGenerator.GenerateNumericCode(_configuration.VerificationCodeLength);
        VerificationCodeEmailMessage emailMessage = new(
            request.Email,
            request.PlayerId,
            plainCode,
            request.FlowType,
            expiresAtUtc);

        AuthResult<AuthUnit> deliveryResult = await _mailGateway
            .SendVerificationCodeAsync(emailMessage, cancellationToken)
            .ConfigureAwait(false);

        return deliveryResult.Map(_ => PersistChallenge(request, challengeId, plainCode, currentUtc, expiresAtUtc));
    }

    private VerificationChallengeIssuedResult PersistChallenge(
        IssueChallengeRequest request,
        VerificationChallengeId challengeId,
        string plainCode,
        DateTimeOffset createdAtUtc,
        DateTimeOffset expiresAtUtc)
    {
        VerificationCodeHashContext hashContext = new(challengeId, request.PlayerId, plainCode);
        ImmutableArray<byte> codeHash = _secretHasher.HashVerificationCode(hashContext);
        VerificationChallenge challenge = new(
            challengeId,
            request.FlowType,
            request.PlayerId,
            request.Email,
            request.PendingPasswordHash,
            codeHash,
            createdAtUtc,
            expiresAtUtc,
            failedAttempts: 0,
            _configuration.MaximumVerificationAttempts,
            new PendingChallengeState());

        _challengeRepository.Save(challenge);
        return new VerificationChallengeIssuedResult(challengeId, request.PlayerId, request.FlowType, expiresAtUtc);
    }
}
