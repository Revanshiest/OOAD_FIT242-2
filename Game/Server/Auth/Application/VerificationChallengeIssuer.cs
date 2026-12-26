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
    IVerificationDelivery delivery,
    ISecureSecretGenerator secretGenerator,
    ISecretHasher secretHasher,
    TimeProvider timeProvider,
    VerificationSettings configuration,
    IAuthTransaction transactions)
{
    private readonly IVerificationChallengeRepository _challengeRepository =
        challengeRepository ?? throw new ArgumentNullException(nameof(challengeRepository));
    private readonly IVerificationDelivery _delivery =
        delivery ?? throw new ArgumentNullException(nameof(delivery));
    private readonly ISecureSecretGenerator _secretGenerator =
        secretGenerator ?? throw new ArgumentNullException(nameof(secretGenerator));
    private readonly ISecretHasher _secretHasher =
        secretHasher ?? throw new ArgumentNullException(nameof(secretHasher));
    private readonly TimeProvider _timeProvider =
        timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
    private readonly VerificationSettings _configuration =
        (configuration ?? throw new ArgumentNullException(nameof(configuration))).Validate();

    public Task<AuthResult<VerificationChallengeIssuedResult>> IssueAsync(
        IssueChallengeRequest request,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        DateTimeOffset currentUtc = _timeProvider.GetUtcNow();
        cancellationToken.ThrowIfCancellationRequested();
        var reservation = transactions.Execute(() =>
            EnsureCooldownElapsed(request, currentUtc).Map(_ => Reserve(request, currentUtc)));
        return reservation.BindAsync(pending => DeliverAsync(pending, cancellationToken));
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

    private sealed record Reservation(VerificationChallenge Challenge, VerificationNotice Message);

    private Reservation Reserve(IssueChallengeRequest request, DateTimeOffset currentUtc)
    {
        var challengeId = VerificationChallengeId.New();
        var expiresAt = currentUtc + _configuration.TimeToLive;
        string code = _secretGenerator.GenerateNumericCode(_configuration.CodeLength);
        var hash = _secretHasher.HashVerificationCode(new(challengeId, request.PlayerId, code));
        VerificationChallenge challenge = new(challengeId, request.FlowType, request.PlayerId, request.Email,
            request.PendingPasswordHash, hash, currentUtc, expiresAt, 0, _configuration.MaximumAttempts,
            new DeliveringChallengeState());
        _challengeRepository.Save(challenge);
        return new(challenge, new(challengeId, request.PlayerId, request.FlowType, expiresAt, code));
    }

    private async Task<AuthResult<VerificationChallengeIssuedResult>> DeliverAsync(
        Reservation pending, CancellationToken cancellationToken)
    {
        var challenge = pending.Challenge;
        var delivery = await _delivery.DeliverAsync(pending.Message, cancellationToken).ConfigureAwait(false);
        if (delivery.IsFailure)
        {
            if (delivery.Failure.ErrorCode != AuthErrorCode.DeliveryUnconfirmed)
            {
                _challengeRepository.RemoveReservation(challenge.ChallengeId);
            }
            return AuthResult<VerificationChallengeIssuedResult>.Fail(delivery.Failure);
        }

        var ready = challenge with { LifecycleState = new PendingChallengeState() };
        return _challengeRepository.TryUpdate(challenge, ready)
            ? AuthResult<VerificationChallengeIssuedResult>.Success(
                new(challenge.ChallengeId, challenge.PlayerId, challenge.FlowType, challenge.ExpiresAtUtc, _configuration.CodeLength))
            : AuthResult<VerificationChallengeIssuedResult>.Fail(AuthErrorCode.ChallengeExpired, "Verification is no longer available.");
    }
}
